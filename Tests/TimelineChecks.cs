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

    private static void VisualCheck(Game game, JObject source)
    {
        var copy = (JObject)source.DeepClone();
        var events = (JArray)copy["info"]!["frames"]![1]!["events"]!;
        int i = 0;
        foreach (var (x,y) in new[] { (5200,9700),(6800,7200),(7100,7350),(7160,7640),(10500,5200),(12900,3900) })
        {
            events.Add(new JObject { ["type"]="CHAMPION_KILL", ["timestamp"]=(120+75*i++)*1000,
                ["killerId"]=3, ["victimId"]=1, ["position"]=new JObject { ["x"]=x, ["y"]=y } });
        }
        events.Add(JObject.Parse("""{"type":"CHAMPION_KILL","timestamp":555000,"killerId":2,"victimId":3,"assistingParticipantIds":[1],"position":{"x":6400,"y":10600}}"""));
        events.Add(JObject.Parse("""{"type":"CHAMPION_KILL","timestamp":557000,"killerId":2,"victimId":3,"assistingParticipantIds":[1]}"""));
        var test = game with { MapId=11, Hero="示例上单", Participation=.57, CsMin=7.4, GoldMin=410,
            GoldDiffAt15=628, Peers=game.Peers.Select(p=>p with { Hero="示例英雄" }).ToList() };
        var data = Timeline.Read(test,copy);
        using var work = new ReviewWorkbench(test,[test],null,null,true);
        work.Size = work.LogicalToDeviceUnits(new Size(930,545));
        work.CreateControl();
        var view = new TimelineView(data,true,"示例");
        work.Attach(view);
        work.Tabs.SelectedTab = work.Visual;
        int? seek = null;
        view.ReplayRequested += t => seek = t;
        var atlas = work.Controls.Find("ReviewMap",true).OfType<TimelineMap>().Single();
        void Capture(string name)
        {
            if (Environment.GetEnvironmentVariable("LEAGUE_TEST_IMAGES") is not string output) return;
            using var image = new Bitmap(work.Width,work.Height);
            work.DrawToBitmap(image,work.ClientRectangle);
            image.Save(Path.Combine(output,name+".png"));
        }
        Capture("review-map");
        work.Controls.Find("MapAssists",true).OfType<Button>().Single().PerformClick();
        if (atlas.Locations.Single().Time != 555 || atlas.Project(new Point(0,0)).Y <= atlas.Project(new Point(0,15000)).Y)
            throw new InvalidOperationException("助攻仅绘制本人参与且有坐标的事件，左下为原点");
        var point = atlas.Project(new Point(6400,10600));
        typeof(TimelineMap).GetMethod("OnMouseDown",System.Reflection.BindingFlags.Instance |
            System.Reflection.BindingFlags.NonPublic)!.Invoke(atlas,[new MouseEventArgs(MouseButtons.Left,1,point.X,point.Y,0)]);
        if (seek != 555 || view.Second != 555) throw new InvalidOperationException("点击地图按事件秒数定位录像");
        work.Controls.Find("MapFights",true).OfType<Button>().Single().PerformClick();
        Capture("review-fights");
        var prior = test with { Id = 77, At = test.At.AddDays(-1), Kills=6, Deaths=3, Assists=5, Participation=.61, CsMin=6.5, GoldMin=395, GoldDiffAt15=555 };
        var peer = test with { Id = 78, At = test.At.AddDays(-2), Kills=3, Deaths=5, Assists=4, Participation=.43, CsMin=7.8, GoldMin=398, GoldDiffAt15=555, Win=false };
        var fixture = new JObject { ["frames"] = new JArray(Enumerable.Range(0,21).Select(m =>
            new JObject { ["timestamp"] = m * 60000, ["participantFrames"] = new JObject
            {
                ["1"] = new JObject { ["totalGold"] = 500 + m*370 + m%4*60 },
                ["3"] = new JObject { ["totalGold"] = 500 + m*345 + m%3*120 }
            } })) };
        var left = Timeline.Read(prior,fixture,true);
        fixture["frames"]![11]!["participantFrames"]!["1"]!["totalGold"] = 3900;
        var right = Timeline.Read(peer,fixture,true);
        for (int m = 0; m <= 20; m++)
            fixture["frames"]![m]!["participantFrames"]!["1"]!["totalGold"] = 500 + m*380 + (int)(Math.Sin(m*0.6)*250);
        using var compare = new ReviewWorkbench(test,[test,prior,peer],null,null,false);
        compare.Size = compare.LogicalToDeviceUnits(new Size(900,490));
        compare.CreateControl();
        compare.Tabs.SelectedTab = compare.HistoryPage;
        var local = new TimelineView(Timeline.Read(test,fixture,true),false,"示例");
        compare.Attach(local);
        compare.SetHistory(new Dictionary<long,Timeline> { [77] = left, [78] = right });
        var plot = compare.Controls.Find("LaneComparison",true).OfType<ReviewLaneChart>().Single();
        if (plot.Samples.Single(s => s.Minute == 11).Count != 2)
            throw new InvalidOperationException("同英雄对照应逐时点提供真实历史样本数");
        if (Environment.GetEnvironmentVariable("LEAGUE_TEST_IMAGES") is string output)
        {
            using var image = new Bitmap(compare.Width,compare.Height);
            compare.DrawToBitmap(image,compare.ClientRectangle);
            image.Save(Path.Combine(output,"review-comparison.png"));
        }
        int? clicked = null;
        local.ReplayRequested += t => clicked = t;
        typeof(ReviewLaneChart).GetMethod("OnMouseDown",System.Reflection.BindingFlags.Instance |
            System.Reflection.BindingFlags.NonPublic)!.Invoke(plot,[new MouseEventArgs(MouseButtons.Left,1,
                plot.Plot.Left + plot.Plot.Width / 2,plot.Plot.Top + 2,0)]);
        if (clicked != 600 || compare.Tabs.SelectedTab != compare.Playback)
            throw new InvalidOperationException("点击对照曲线回看本局对应分钟");
        work.Attach(null);
        if (atlas.Locations.Length != 0) throw new InvalidOperationException("删除时间线时清空地图数据");
        Console.WriteLine("PASS 地图真实坐标、助攻缺失分母与录像跳转");
    }

    private static void DecisionChecks(Game game, Timeline timeline, JObject source)
    {
        static void Expect(bool ok,string label)=>DevelopmentChecks.Check(ok,"阶段分析 · "+label);
        ReviewDecision[] Read(Timeline? line, int n=5) =>
            ReviewDecisions.Build(game,line,[new(10,500,200,n),new(15,120,300,n)]);
        var rows=Read(timeline);
        Expect(Read(null).Length==0,"缺少时间线保留空片段");
        Expect(ReviewDecisions.Build(game with {OwnerId="other"},timeline,[]).Length==0,"拒用其他账号的时间线");
        Expect(ReviewDecisions.Build(game with {Id=5},timeline,[]).Length==0,"拒用其他对局的采样");
        Expect(rows.Select(r=>r.Start).SequenceEqual(rows.Select(r=>r.Start).Order()),"混合事件按回看秒数排序");
        var turn=rows.Single(r=>r.Category=="经济");
        Expect(turn is {Start:600} && turn.Title.Contains("被反超") && turn.Title.Contains("-1600"),"从真实反超区间起点定位");
        Expect(turn.Detail.Contains("资源 2 项") && turn.Detail.Contains("死亡 1 次"),"区间注明同期目标与死亡");
        var lane=rows.Where(r=>r.Category=="对线").ToArray();
        Expect(lane.Length==2 && lane[0].Detail.Contains("+300"),"五个历史样本允许同路对线评价");
        Expect(Read(timeline,4).First(r=>r.Category=="对线").Detail.Contains("未满 5"),"四个样本不下结论");
        Expect(lane[1].Detail.Contains("-380") && lane[1].Detail.Contains("补刀差 —"),"对线变化保留缺失补刀差");
        var death=rows.Single(r=>r.Category=="死亡");
        Expect(death.Start==602 && death.Title.Contains("大幅回落"),"死亡提示对应真实时点和同期经济回落");
        Expect(death.Detail.Contains("附近估算团战") && death.Detail.Contains("未匹配到有坐标"),"仅关联有空间证据的事件");
        var fight=rows.Single(r=>r.Category=="团战");
        Expect(fight.Start==602 && fight.Detail.Contains("净击杀占优但同期经济差回落"),"团战区分人头与经济变化方向");
        Expect(fight.Detail.Contains("有本人记录"),"团战保留本人参与依据");
        Expect(rows.Where(r=>r.Category=="资源").All(r=>r.Detail.Contains("本人参与未知")),"资源没有助攻信息时保留未知");

        var modified=Timeline.Read(game,source);
        modified.Events.RemoveAll(e=>e.Kind==MomentKind.目标);
        modified.Events.Add(new(632,MomentKind.目标,"我方目标",new(4200,1800),AlliedObjective:true,Involved:true));
        modified.Events.Add(new(662,MomentKind.目标,"敌方目标",new(9000,7000),AlliedObjective:false));
        modified.Events.Add(new(700,MomentKind.目标,"归属未知",new(1400,1500)));
        var linked=Read(modified);
        Expect(linked.Single(r=>r.Category=="死亡").Detail.Contains("附近目标"),"含 30 秒和 3000 距离边界");
        Expect(linked.Single(r=>r.Start==632).Detail.Contains("同期另一方获得"),"相反归属的资源在 30 秒边界提示交换");
        Expect(linked.Single(r=>r.Start==700).Detail.Contains("未找到"),"资源未知阵营不配对");
        Expect(linked.Single(r=>r.Category=="团战").Detail.Contains("资源记录 1 项"),"只统计团后 45 秒内附近有坐标目标");
        modified.Events[modified.Events.Count-3]=modified.Events[^3] with {Place=new(4201,1800)};
        Expect(Read(modified).Single(r=>r.Category=="死亡").Detail.Contains("未匹配到有坐标"),"超过三千距离不关联死亡");
        modified.Events[modified.Events.Count-2]=modified.Events[^2] with {Time=663};
        Expect(Read(modified).Single(r=>r.Start==632).Detail.Contains("未找到"),"超过三十秒不提示资源交换");
        modified.Frames.Insert(1,modified.Frames[0] with {Time=632,TeamLead=null});
        Expect(ReviewReport.Resources(modified).First().Change==null,"目标同秒缺失团队采样时不跨缺口估算");
        Expect(!Read(modified).Any(r=>r.Category=="经济"),"不跨缺失帧生成经济转折");
        modified.Frames.RemoveAt(1);
        modified.Frames[1]=modified.Frames[1] with {TeamLead=0};
        Expect(Read(modified).Single(r=>r.Category=="死亡").Title.Contains("大幅回落"),"负一千恰达回落阈值");
        Expect(Read(modified).Single(r=>r.Category=="经济").Title.Contains("波动"),"扳平不标为反超");
        modified.Frames[1]=modified.Frames[1] with {TeamLead=1};
        Expect(!Read(modified).Single(r=>r.Category=="死亡").Title.Contains("大幅回落"),"负九百九十九未达阈值");
        Expect(!ReviewDecisions.Caution.Contains("PRIVATE") && ReviewDecisions.Caution.Contains("不能据此判断"),"提示局限且不暴露参与者身份");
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
        var objectives = Timeline.Read(game,JObject.Parse("""
            {"frames":[{"timestamp":600000,"events":[
            {"type":"ELITE_MONSTER_KILL","timestamp":1000,"killerId":1},
            {"type":"BUILDING_KILL","timestamp":2000,"killerId":2,"assistingParticipantIds":[1]},
            {"type":"ELITE_MONSTER_KILL","timestamp":3000,"killerId":2,"assistingParticipantIds":[]},
            {"type":"ELITE_MONSTER_KILL","timestamp":4000,"killerId":2},
            {"type":"ELITE_MONSTER_KILL","timestamp":5000,"assistingParticipantIds":[2]},
            {"type":"BUILDING_KILL","timestamp":6000,"killerId":2,"assistingParticipantIds":[null]},
            {"type":"BUILDING_KILL","timestamp":7000,"killerId":0,"assistingParticipantIds":[1]},
            {"type":"ELITE_MONSTER_KILL","timestamp":8000,"killerTeamId":100}
            ]}]}
            """),true);
        Check(objectives.Events.Select(m=>m.Involved).SequenceEqual(new bool?[]{true,true,false,null,null,null,true,null}),
            "本人资源参与仅认击杀者、明确助攻证据，缺字段、缺编号或无效名单不按未参与计算");
        var phase = ReviewReport.Phases(game, data);
        Check(phase.Contains("逆风获胜") == false && phase.Contains("-1600") && phase.Contains("-380") &&
            phase.Contains("10:20") && phase.Contains("10:30"), "对线差变化与资源前后团队差，未达阈值不标记逆转");
        var lost = ReviewReport.Phases(game with { Win = false }, data);
        Check(lost.Contains("顺风失利") && lost.Contains("+1000"), "十分钟后有明确团队领先时识别顺风失利");
        var reversed = Timeline.Read(game, JObject.Parse(json.ToString().Replace("\"totalGold\": 2500", "\"totalGold\": 1000")));
        Check(ReviewReport.Phases(game, reversed).Contains("逆风获胜"), "本人胜利且团队曾明显落后时追溯逆风获胜");
        Check(ReviewReport.Resources(data).All(x => x.Change == -1600), "资源变化取实际前后采样");
        Check(TimelineStudy.Fights(data).Single() is { GoldChange: -1600, NetKills: 1, Start: 600, End: 660 } &&
            TimelineStudy.Candidates(data).Single().Event.Time == 602,
            "团战净击杀和同期经济差分别计算，重大失误候选必须有本人死亡和真实经济采样");
        var previous = game with { Id = 99, At = game.At.AddDays(-1) };
        var sample = Timeline.Read(previous, new JObject { ["frames"] = json["info"]!["frames"]!.DeepClone() }, true);
        var history = TimelineStudy.Compare(game,data,[previous,previous,previous with { Id = 100, Role = "下路" }],
            new Dictionary<long,Timeline> { [99] = sample, [100] = sample });
        Check(history.Single(p => p.Minute == 10) is { Current: 500, Mean: 500, Count: 1 } &&
            history.Single(p => p.Minute == 12) is { Current: null, Mean: null, Count: 0 },
            "历史曲线仅含同英雄同模式同分路的有效逐分钟采样，缺口不补零");
        VisualCheck(game, json);
        DecisionChecks(game,data,json);
        var folder = Directory.CreateTempSubdirectory("League-ReviewTimeline-");
        try
        {
            var archive = new Archive(folder.FullName);
            var profile = new Profile("NA1/" + game.OwnerId,"test");
            archive.Write(profile,[game]);
            archive.StoreTimeline(profile,game,data);
            var timelines = archive.ReadTimelines(profile,[game,game,game with { Id = 9 },game with { OwnerId = "B" }]);
            Check(timelines.Count == 1 && timelines[game.Id].Frames.SequenceEqual(data.Frames) &&
                archive.ReadTimelines(profile,[game with { Platform = "EUW1" }]).Count == 0 &&
                archive.ReadTimelines(new Profile("NA1/B","other"),[game]).Count == 0,
                "批量读时间线仅返回账号、大区和对局均匹配的缓存，缺失跳过，重复只取一次");
            using var work = new ReviewWorkbench(game,[game],archive,profile,false);
            work.Size = work.LogicalToDeviceUnits(new Size(690,400));
            work.CreateControl();
            var attached = new TimelineView(data, false,"本地测试");
            work.Attach(attached);
            attached.Locate(602);
            Check(attached.Second == 602 && work.Timeline == attached, "复盘工作台绑定本局时间线并按秒定位");
            attached.Controls.OfType<ListBox>().Single().SelectedIndex = 0;
            work.Favorite();
            work.Favorite();
            T Find<T>(string name) where T : Control => (T)work.Controls.Find(name,true).Single();
            var cause = Find<DeskPicker>("ReviewCause");
            var decisions=Find<ListBox>("ReviewDecisions");
            work.Tabs.SelectedTab=work.Tabs.TabPages.Cast<TabPage>().Single(t=>t.Text=="阶段分析");
            decisions.SelectedItem=decisions.Items.OfType<ReviewDecision>().Single(d=>d.Category=="经济");
            DevelopmentChecks.Check(!Find<Button>("ReviewClassify").Enabled,"非死亡片段禁用归因");
            Find<Button>("ReviewSeek").PerformClick();
            DevelopmentChecks.Check(work.Tabs.SelectedTab==work.Playback && attached.Second==600,"从阶段分析跳转原局真实波动区间");
            work.Tabs.SelectedTab=work.Tabs.TabPages.Cast<TabPage>().Single(t=>t.Text=="阶段分析");
            decisions.SelectedItem=decisions.Items.OfType<ReviewDecision>().Single(d=>d.Category=="死亡");
            DevelopmentChecks.Capture(work,"review-decisions");
            Find<Button>("ReviewClassify").PerformClick();
            DevelopmentChecks.Check(work.Tabs.SelectedTab==work.Marks && Find<DeskPicker>("ReviewDeaths").SelectedItem is Moment {Time:602} &&
                archive.ReadReview(profile,game).Marks.All(m=>m.Cause==null),"归因入口仅预选对应死亡，等待本人确认");
            cause.SelectedIndex = (int)DeathReason.追击过深;
            Find<Button>("SetDeathCause").PerformClick();
            cause.SelectedIndex = (int)DeathReason.视野不足;
            Find<Button>("SetDeathCause").PerformClick();
            var saved = archive.ReadReview(profile,game);
            Check(saved.Marks.Length == 2 && saved.Marks.All(m => m.Second == 602) &&
                saved.Marks.Single(m => m.Cause.HasValue).Cause == DeathReason.视野不足,
                "重复收藏同一事件去重，修改死亡原因保留原始收藏");
            if (Environment.GetEnvironmentVariable("LEAGUE_TEST_IMAGES") is string images)
            {
                using var screen = new Bitmap(work.Width, work.Height);
                work.DrawToBitmap(screen,work.ClientRectangle);
                screen.Save(Path.Combine(images,"review-bookmarks.png"));
            }
            int? position = null;
            attached.ReplayRequested += second => position = second;
            Find<Button>("LocateMark").PerformClick();
            Check(position == 602 && work.Tabs.SelectedTab == work.Playback, "双向定位收藏并联动录像秒数");
            work.Attach(null);
            DevelopmentChecks.Check(decisions.Items.Count==1 && !Find<Button>("ReviewSeek").Enabled,"卸载时间线清除可定位片段");
            Check(!Find<Button>("SetDeathCause").Enabled && archive.ReadReview(profile,game).Marks.Length == 2,
                "时间线移除后禁用分类但保留私人记录");
        }
        finally { folder.Delete(true); }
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
        var buttons = view.Controls.OfType<FlowLayoutPanel>().SelectMany(c => c.Controls.OfType<Button>()).ToArray();
        var peak = buttons.FirstOrDefault(b => b.AccessibleName == "回看最大经济波动");
        int? seek = null;
        view.ReplayRequested += second => seek = second;
        peak?.PerformClick();
        Check(peak != null && peak.Text.Contains("-1600") && peak.Text.Contains("11:00") &&
            seek == 600 && view.Second == 600, "回看最大团队经济波动从区间起点开始");
        var window = buttons.FirstOrDefault(b => b.Text == "死亡前后");
        window?.PerformClick();
        var records = view.Controls.OfType<ListBox>().Single().Items.Cast<Moment>().ToArray();
        Check(seek == 572 && view.Second == 572 &&
            records.Select(e => e.Time).SequenceEqual([602, 603, 609, 620, 630, 631]),
            "从死亡前 30 秒联动回看，列出范围内原始事件并排除衍生团战");
        Check(view.Controls.OfType<Label>().Any(c => c.Text.Contains("10:02") && c.Text.Contains("我方 2")),
            "死亡分析区分资源归属，并标明本人死亡时间");
        var chart = view.Controls.OfType<TimelineChart>().Single();
        var track = chart.ResourceTrack;
        var hit = new MouseEventArgs(MouseButtons.Left, 1, track.Left + track.Width * 620 / 1200,
            track.Top + track.Height / 2, 0);
        var down = typeof(TimelineChart).GetMethod("OnMouseDown", System.Reflection.BindingFlags.NonPublic |
            System.Reflection.BindingFlags.Instance)!;
        down.Invoke(chart, [hit]);
        Check(seek == 620 && view.Second == 620 && view.Controls.OfType<ListBox>().Single().Items.Count == 2,
            "点击资源时间轴定位精确事件秒数并切换到目标列表");
        down.Invoke(chart, [hit]);
        Check(seek == 620 && view.Second == 620, "重复点击同一资源点不误跳到相邻事件");
        Check(data.Changes(TimelineMetric.对位经济差).Single() is { Start: 600, End: 660, Delta: -700 },
            "对位差单独计算，间断采样不连线");
        var sparse = Timeline.Read(game, JObject.Parse("""
            {"frames":[{"timestamp":1000,"events":[{"timestamp":1000,"type":"CHAMPION_KILL","victimId":1}]},
                {"timestamp":32000,"events":[{"timestamp":31000,"type":"ELITE_MONSTER_KILL","monsterType":"DRAGON"},
                  {"timestamp":32000,"type":"ELITE_MONSTER_KILL","monsterType":"DRAGON"}]}]}
            """), true);
        Check(sparse.AroundDeath(1) is { Start: 0, End: 31, Records.Length: 2 } outcome &&
            outcome.Summary().Contains("不明 1") && !sparse.Changes(TimelineMetric.团队经济差).Any(),
            "首分钟死亡裁切至开局，包含 30 秒边界，未知阵营不分配给双方，缺少采样不估算波动");
        Check(ReviewReport.Resources(sparse).All(r => r.Change == null), "无前后采样不推算资源经济变化");
        Check(!TimelineStudy.Candidates(sparse).Any() && !TimelineStudy.Fights(sparse).Any(),
            "死亡本身不能证明重大失误，不补足缺少的团队经济或团战");
        using var compact = new TimelineView(sparse, false, "本地样例");
        compact.Size = compact.LogicalToDeviceUnits(new Size(690, 400));
        var compactButtons = compact.Controls.OfType<FlowLayoutPanel>().SelectMany(c => c.Controls.OfType<Button>());
        Check(!compactButtons.Single(b => b.AccessibleName == "回看最大经济波动").Enabled &&
            compact.Controls.OfType<ListBox>().Single().Height >= compact.LogicalToDeviceUnits(46),
            "浅色紧凑视图缺少连续采样时禁用回看，保留事件列表");
        using var offline = new LcuSession();
        Check(!offline.AttachExistingClient(null) && offline.Client == null &&
            offline.GetGameSession().GetAwaiter().GetResult() == null &&
            offline.DownloadReplayAsync(game.Id).GetAwaiter().GetResult() == ReplayDownloadResult.Failed &&
            !offline.PlayReplayAsync(game.Id).GetAwaiter().GetResult(), "未连接的客户端不可播放录像");
    }
}
