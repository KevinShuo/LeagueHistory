using League.Insights;
using League.Clients;
using Newtonsoft.Json.Linq;

namespace League.Tests;

internal static class TimelineChecks
{
    private sealed class LocalSource(string content) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            if (request.RequestUri?.AbsolutePath != "/lol-match-history/v1/game-timelines/987654321" ||
                request.Method != HttpMethod.Get) throw new InvalidOperationException("意外的客户端路径");
            return Task.FromResult(new HttpResponseMessage { Content = new StringContent(content) });
        }
    }

    internal static void Run()
    {
        static void Check(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException("时间线检查失败 " + message);
        }
        var summary = JObject.Parse("""
            {"gameId":987654321,"platformId":"NA1","gameCreation":1712000000000,"gameDuration":1200,
             "participants":[
              {"participantId":1,"puuid":"PRIVATE_SELF","teamId":100,"championId":1,"teamPosition":"TOP","kills":1,
              "deaths":1,"assists":1,"win":true,"goldDiffAt15":120},
              {"participantId":2,"puuid":"B","teamId":100,"championId":2},
              {"participantId":3,"puuid":"C","teamId":200,"championName":"PRIVATE_HERO","championId":3,"individualPosition":"TOP"},
              {"participantId":4,"puuid":"D","teamId":200,"championId":4}]}
            """);
        var game = Game.Read(new JArray(summary), "PRIVATE_SELF").Single();
        Check(game.GoldDiffAt15 == 120 && game.Peers[1].Role == "上路" && game.Peers[1].ChampionId == 3, "参赛标识与分路");
        var json = JObject.Parse("""
            {"metadata":{"matchId":"NA1_987654321","participants":["PRIVATE_SELF","B","C","D"]},
             "info":{"gameId":987654321,"participants":[{"participantId":1,"puuid":"PRIVATE_SELF"}],
             "frames":[
              {"timestamp":600001,"participantFrames":{"1":{"totalGold":2500,"xp":900,"minionsKilled":30,"jungleMinionsKilled":2},
              "2":{"totalGold":2500},"3":{"totalGold":2000,"xp":800,"minionsKilled":28,"jungleMinionsKilled":0},"4":{"totalGold":2000}}},
              {"timestamp":660001,"participantFrames":{"1":{"totalGold":2600},"2":{"totalGold":2600},"3":{"totalGold":2800},"4":{"totalGold":3000}},
              "events":[
               {"timestamp":602000,"type":"CHAMPION_KILL","killerId":3,"victimId":1,"position":{"x":1200,"y":1800}},
               {"timestamp":603000,"type":"CHAMPION_KILL","killerId":2,"victimId":4,"position":{"x":1400,"y":1800}},
               {"timestamp":609000,"type":"CHAMPION_KILL","killerId":2,"victimId":3,"position":{"x":1700,"y":1800}},
               {"timestamp":620000,"type":"ELITE_MONSTER_KILL","killerTeamId":100,"monsterType":"BARON_NASHOR"},
               {"timestamp":630000,"type":"BUILDING_KILL","buildingType":"TOWER_BUILDING","teamId":200},
               {"timestamp":631000,"type":"ITEM_PURCHASED","itemId":1234,"participantId":1},
               {"timestamp":632000,"type":"ITEM_PURCHASED","itemId":1234,"participantId":2}]},
              {"timestamp":900200,"participantFrames":{"1":{"totalGold":4500},"3":{"totalGold":4380}}}]}}
            """);
        var data = Timeline.Read(game, json);
        Check(data.Lane(10) is { TeamLead: 1000, GoldLead: 500, CsLead: 4, XpLead: 100 } &&
            data.Lane(15) is { TeamLead: null, CsLead: null, GoldLead: 120 }, "完整与缺失采样");
        Check(data.Events.Single(e => e.Kind == MomentKind.经济).Swing == -1600 &&
            data.Events.Single(e => e.Kind == MomentKind.团战) is { Kills: 2, Losses: 1, End: 609 } &&
            data.Events.Single(e => e.Kind == MomentKind.死亡).Place == new Point(1200, 1800) &&
            data.Events.Single(e => e.Kind == MomentKind.出装).Item == 1234 &&
            data.Events.Count(e => e.Kind == MomentKind.目标) == 2, "关键片段");
        var metrics = ReviewAnalysis.Compare(game, []);
        var body = ReviewAnalysis.Request(game, metrics, data.Highlights);
        Check(!body.Contains("PRIVATE") && !body.Contains("987654321") && body.Contains("团队经济差变化"), "匿名片段");
        var answer = ReviewAnalysis.Explain("""{"focus":4,"moment":0,"text":"虚构"}""", metrics, data.Highlights);
        Check(answer.Contains("10:02") && !answer.Contains("虚构"), "只允许选择真实片段");
        var framesOnly = new JObject { ["frames"] = json["info"]!["frames"]!.DeepClone() };
        Check(Timeline.Read(game, framesOnly, true).Frames.Count == 3, "客户端帧格式");
        using var mock = new HttpClient(new LocalSource(framesOnly.ToString())) { BaseAddress = new Uri("https://localhost/") };
        var clientResult = TimelineSource.FromClient(mock, game, game.OwnerId, CancellationToken.None).GetAwaiter().GetResult();
        Check(clientResult.Events.SequenceEqual(data.Events), "客户端按对局读取");
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, json.ToString());
            var imported = TimelineSource.FromFile(path, game, CancellationToken.None).GetAwaiter().GetResult();
            Check(imported.Frames.SequenceEqual(data.Frames), "本地 JSON 导入");
        }
        finally { File.Delete(path); }
        static bool Invalid(Game game, JObject input)
        {
            try { Timeline.Read(game, input); }
            catch (InvalidDataException) { return true; }
            return false;
        }
        Check(Invalid(game with { Id = 12 }, json) && Invalid(game with { OwnerId = "OTHER" }, json) &&
            Invalid(game with { Platform = "EUW1" }, json) && Invalid(game, framesOnly), "拒绝错局、大区、账号或无标识文件");
        var preview = Timeline.Read(game with { Peers = game.Peers.Select(p => p with { Hero = "示例英雄" }).ToList() },
            JObject.Parse(json.ToString().Replace("PRIVATE_HERO","示例英雄")));
        using var view = new TimelineView(preview, true, "本地样例");
        view.Size = view.LogicalToDeviceUnits(new Size(900, 520));
        using var bitmap = new Bitmap(view.Width, view.Height);
        view.DrawToBitmap(bitmap, view.ClientRectangle);
        if (Environment.GetEnvironmentVariable("LEAGUE_TEST_IMAGES") is string output)
            bitmap.Save(Path.Combine(output,"timeline.png"));
        Check(view.Controls.OfType<ListBox>().Single().Height > 60, "事件列表可见");
        using var offline = new LcuSession();
        Check(!offline.AttachExistingClient(null) && offline.Client == null &&
            offline.GetGameSession().GetAwaiter().GetResult() == null &&
            offline.DownloadReplayAsync(game.Id).GetAwaiter().GetResult() == ReplayDownloadResult.Failed &&
            !offline.PlayReplayAsync(game.Id).GetAwaiter().GetResult(), "未连接的客户端不可播放录像");
    }
}
