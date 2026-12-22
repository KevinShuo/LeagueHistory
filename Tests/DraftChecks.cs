using League.Insights;
using League.Models;
using Newtonsoft.Json.Linq;

namespace League.Tests;

internal static class DraftChecks
{
    private static void Check(bool condition, string label)
    {
        if (!condition) throw new InvalidOperationException("Draft: " + label);
        Console.WriteLine("PASS " + label);
    }

    internal static void Run()
    {
        var sample = JObject.Parse("""
            {"queueId":420,"localPlayerCellId":0,
            "myTeam":[{"cellId":0,"assignedPosition":"MIDDLE","championPickIntent":1},
                      {"cellId":1,"championId":22},{"cellId":3,"championPickIntent":64}],
            "theirTeam":[{"championId":54},{"championId":103},{"championId":89}],
            "bans":{"myTeamBans":[-1,45],"theirTeamBans":[0,157]},
            "actions":[[{"type":"ban","completed":true,"championId":101},{"type":"ban","completed":false,"championId":34}]]}
            """);
        var snapshot = DraftState.Read(sample, null);
        Check(snapshot.Self == 1 && snapshot.Lane == "中路" && snapshot.Allies.SequenceEqual([22,64]) &&
            snapshot.Bans.SequenceEqual([45,157,101]), "draft intents, local cell, enemy picks and bans");
        var names = new Dictionary<int, string>
        {
            [1] = "安妮", [22] = "艾希", [25] = "莫甘娜", [45] = "维迦", [54] = "墨菲特", [64] = "李青",
            [89] = "蕾欧娜", [99] = "拉克丝", [101] = "泽拉斯", [103] = "阿狸", [112] = "维克托",
            [7] = "乐芙兰", [157] = "亚索", [238] = "劫", [55] = "卡特琳娜"
        };
        Champion? Lookup(int id) => new() { Id = id, Name = names.GetValueOrDefault(id, "?") };
        List<Game> games = [];
        void Add(int id, int vs, int count, int wins)
        {
            for (int i = 0; i < count; i++)
                games.Add(new Game
                {
                    Id = games.Count + 1, ChampionId = id, Hero = names[id], Role = "中路", Queue = 420,
                    At = new DateTime(2026, 12, 20, 20, 0, 0).AddMinutes(-games.Count * 40), Seconds = 1800,
                    Win = i < wins, Deaths = 5, Kills = i % 8 + 3, Assists = i % 5 + 4, GoldDiffAt15 = i == 0 ? -300 : null,
                    Peers = [new Peer("rival", "常见对手", names[vs], false, null, vs, "中路"),
                        new Peer("ally", "常见队友", "李青", true, null, 64, "中路"),
                        new Peer("other", "其他分路", "艾希", false, null, 22, "下路")]
                });
        }
        Add(1,103,5,3);
        Add(1,238,6,1);
        Add(25,103,7,5);
        Add(25,7,4,1);
        Add(99,103,4,2);
        Add(99,55,5,2);
        Add(1,157,3,0);
        Add(45,103,7,7);
        Add(22,103,3,0);
        Add(103,1,4,4);
        games.Add(games[0] with { Id = 100, Queue = 440 });
        games.Add(games[0] with { Id = 101, Role = "上路" });
        games.Add(games[0]);
        ChampionMasteryInfo[] skills = [new() { ChampionName = "莫甘娜", ChampionId = 25, ChampionLevel = 21, ChampionPoints = 210000 }];
        var plan = Draft.Analyze(snapshot, games, skills, Lookup);
        Check(plan.Picks.Length == 3 && plan.Picks[0].Title == "莫甘娜" && plan.Picks[0].Stat.Contains("21 级") &&
            plan.Picks.All(x => x.Title is "安妮" or "莫甘娜" or "拉克丝") && plan.Advice.Contains("保护"),
            "lane, mastery, roster gaps and excluded picks");
        Check(plan.Counters.First().Stat.StartsWith("5 场 3 胜") && plan.Bans.First().Title == "劫" &&
            plan.Bans.Length == 3 && plan.Bans.All(x => x.Title != "亚索"),
            "personal matchups exclude other lanes, queues, allies, duplicates and bans");
        sample["myTeam"]![0]!["championId"] = 25;
        sample["theirTeam"]![1]!["championId"] = 238;
        var changed = Draft.Analyze(DraftState.Read(sample,null), games, skills, Lookup);
        Check(changed.Counters.First().Title.Contains("劫") && changed.Bans.All(x => x.Title != "劫") &&
            changed.Advice != plan.Advice, "draft recomputes after changes on both sides");
        sample["theirTeam"]![1]!["assignedPosition"] = "TOP";
        var offLane = Draft.Analyze(DraftState.Read(sample, null), games, skills, Lookup);
        Check(offLane.Counters.All(x => !x.Title.Contains("劫")),
            "known enemy on another lane excluded from matchup");
        var missing = DraftState.Read(JObject.Parse("""{"myTeam":[{"championId":1}]}"""), "");
        Check(missing.Self == 0 && missing.Allies.SequenceEqual([1]), "no invented local player when identity is missing");
        var fallback = Draft.Analyze(snapshot, [], [new ChampionMasteryInfo
            { ChampionId = 25, ChampionName = "堕落天使", ChampionLevel = 10, ChampionPoints = 50000 }]);
        Check(fallback.Picks.Single().Stat.Contains("无近期"), "mastery-only recommendation distinguishes missing form");
        var empty = Draft.Analyze(DraftState.Empty, [], []);
        Check(empty.Bans.Length == 0 && empty.Counters.Length == 0 && empty.Picks.Length == 0,
            "empty history has no invented matchups");
        var legacy = games[0] with { Peers = [new Peer("rival", "对手", "阿狸", false, null)] };
        var ambiguous = games[0] with { Id = 102, Peers = [games[0].Peers[0], new Peer("second", "同路", "阿狸", false, null, 103, "中路")] };
        Check(Draft.Analyze(snapshot, [legacy, ambiguous], skills, Lookup).Counters.Length == 0 &&
            Draft.Analyze(snapshot, [legacy, games[0]], skills, Lookup).Counters.Single().Stat.StartsWith("1 场"),
            "unknown or ambiguous role excluded and refreshed matchup preferred");
        var info = new PlayerMatchInfo { Samples = games, Player = new() { TopMasteries = skills.ToList() } };
        var bio = Scouting.Player(info, 25, 420, "中路").Detail;
        Check(new[] { "英雄池", "标准差", "翻盘", "连续游戏", "历史相遇", "连胜", "常用位置", "开局时段" }
            .All(bio.Contains) && !bio.Contains("固定搭档"), "profile evidence, session, streak and party distinction");
        info.Samples = [games[0] with { GoldDiffAt15 = null }];
        Check(Scouting.Player(info, 1, 420, "中路").Detail.Contains("缺少 15 分钟"), "no comeback without evidence");
        ParserChecks();

        using var view = new DraftWindow(_ => plan, () => true) { StartPosition = FormStartPosition.Manual,
            Location = new Point(-32000, -32000) };
        view.Show();
        Application.DoEvents();
        using var image = new Bitmap(view.Width, view.Height);
        view.DrawToBitmap(image, new Rectangle(Point.Empty, image.Size));
        if (Environment.GetEnvironmentVariable("LEAGUE_TEST_IMAGES") is string output)
            image.Save(Path.Combine(output, "draft.png"));
        var fold = view.Controls.OfType<Button>().Single(b => b.Text == "收起");
        int tall = view.Height;
        fold.PerformClick();
        Check(view.Height < tall && fold.Text == "展开", "draft collapse");
        view.Location = new Point(-32000, -32000);
        fold.PerformClick();
        Check(view.Height == tall, "draft expand");
        view.Hide();
    }

    private static void ParserChecks()
    {
        var data = JObject.Parse("""
            {"json":{"info":{"gameId":91,"queueId":420,"gameDuration":1800,
                "participants":[{"puuid":"target","riotIdGameName":"旧名字","teamId":100,"championId":1,
                    "kills":3,"deaths":1,"assists":7,"win":true,"goldEarned":9100}]}}}
            """);
        var parser = new Parsers.MatchParserSgp();
        Panel? Parse(string id, string name) =>
            parser.ParseGameToPanelFromSgpAsync(data, id, name, "", 1).GetAwaiter().GetResult();
        using var missing = Parse("", "");
        using var wrong = Parse("another", "旧名字");
        Check(missing == null && wrong == null, "missing or mismatched accounts never use the first participant");
        using var panel = Parse("target", "新名字");
        Check(panel is Controls.MatchListPanel { MatchInfo: { GameId: 91, Kills: 3, DamageText: "—" } match }
            && !match.GoldText.Contains('|') && match.BlueTeam.Single().IsSelf && data["json"] != null,
            "renamed player, incomplete match, missing metrics and preserved input");
    }
}
