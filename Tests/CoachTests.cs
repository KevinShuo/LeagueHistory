using League.Insights;
using Microsoft.Data.Sqlite;
using Newtonsoft.Json.Linq;

namespace League.Tests;

internal static class CoachTests
{
    private static void Check(bool ok, string test)
    {
        if (!ok) throw new InvalidOperationException("复盘教练检查失败 " + test);
        Console.WriteLine("PASS " + test);
    }

    private static readonly Game Match = new()
    {
        Id = 912345678, Queue = 420, Seconds = 1800, Platform = "NA1", ParticipantId = 1,
        OwnerId = "PRIVATE_SELF", TeamId = 100, PlayerCount = 4, At = new DateTime(2026, 12, 21),
        Role = "中路", Hero = "PRIVATE_CHAMPION", ChampionId = 12, Win = true,
        Kills = 6, Deaths = 4, Assists = 4, Participation = .5, CsMin = 7,
        Peers = [new("B", "PRIVATE_NAME", "友方", true, null, 2, "辅助", 2, 100),
                 new("C", "敌一", "对线英雄", false, null, 3, "中路", 3, 200),
                 new("D", "敌二", "敌方", false, null, 4, "辅助", 4, 200)]
    };

    public static void Run()
    {
        var past = Enumerable.Range(1, 25).Select(i => Match with
        {
            Id = i, At = Match.At.AddDays(-i), Deaths = i == 25 ? 0 : 5, Participation = .75
        }).ToArray();
        Game[] games = [.. past, past[0], Match, past[0] with { Id = 26, OwnerId = "another", Deaths = 10 },
            past[0] with { Id = 27, Platform = "EUW1", Deaths = 15 }, past[0] with { Id = 28, Queue = 450 },
            past[0] with { Id = 29, Role = "辅助" }];
        var metric = ReviewAnalysis.Compare(Match, games).Single(m => m.Name == "死亡次数");
        Check(metric.Samples == 20 && metric.Mean == 5, "同账号大区、模式和分路的近 20 场均值");
        Check(metric.Describe().Contains("历史最佳 0"), "死亡历史最佳取全部可比历史最低值");
        TimelineStorage();
        TimelineReview();
        WeeklyCoaching();
    }

    private static void WeeklyCoaching()
    {
        DateTime wednesday = Match.At.AddDays(2);
        Game[] rows = [Match, Match, Match with { Id = 2, At = Match.At.AddDays(1), Seconds = 900, CsMin = null },
            Match with { Id = 3, At = wednesday.AddHours(23), Deaths = 6 },
            Match with { Id = 4, At = Match.At.AddDays(-7), Deaths = 2, Participation = .8 },
            Match with { Id = 5, At = Match.At.AddDays(-2), Deaths = 2, Participation = .8 },
            Match with { Id = 6, At = Match.At.AddTicks(-1), Deaths = 2, Participation = .8 },
            Match with { Id = 7, At = Match.At.AddDays(-8) },
            Match with { Id = 8, At = wednesday.AddDays(1) },
            Match with { Id = 9, Role = "辅助" }, Match with { Id = 10, Queue = 450, Role = "PRIVATE_ROLE" }];
        var report = Coach.Build(rows, wednesday, CoachPeriod.本周);
        var group = report.Groups.First();
        Check(report.Summary.Games.Length == 5 && report.Groups.Length == 3 &&
            group.Count == 3 && group.PreviousCount == 3 &&
            Coach.Build(rows, wednesday, CoachPeriod.上周).Summary.Games.Length == 3,
            "自然周边界、去重、未来日期排除、模式分路分别比较");
        var mortality = group.Metrics.Single(x => x.Stat == CoachStat.每30分钟死亡);
        Check(mortality is { Mean: 6, Previous: 2 } &&
            group.Metrics.Single(m => m.Stat == CoachStat.分均补刀) is { Samples: 2, Mean: 7 },
            "按每场时长折算死亡，缺失补刀不补零");
        var support = report.Groups.Single(g => g.Role == "辅助");
        Check(!support.CanAnalyze && support.Metrics.All(m => m.Stat != CoachStat.分均补刀) &&
            Coach.Local(support).Contains("样本") && Coach.Local(group).Contains("每30分钟死亡"), "离线建议、样本不足与辅助分路保护");
        var body = Coach.Request(group);
        Check(!body.Contains("PRIVATE") && !body.Contains("912345678") && !body.Contains("2026-") &&
            !body.Contains("NA1") && !body.Contains("敌一") && body.Contains("每30分钟死亡"),
            "多局请求仅包含分组统计，不含对局、账号、昵称或日期");
        var answer = Coach.Explain(group, """{"focus":0,"text":"编造事件"}""");
        Check(answer.Contains("每30分钟死亡") && !answer.Contains("编造"), "AI 只能引用真实可练习指标");
        bool rejected = false;
        try { Coach.Explain(group, """{"focus":999}"""); }
        catch (InvalidDataException) { rejected = true; }
        Check(rejected, "多局 AI 拒绝越界指标");
        rejected = false;
        try { Coach.Request(support); }
        catch (InvalidDataException) { rejected = true; }
        Check(rejected, "多局请求在投影前拒绝单局样本");
        var fallback = Coach.Build([Match, Match with { Id = 2, OwnerId = "PRIVATE_OTHER" }],
            wednesday, CoachPeriod.本周);
        Check(!fallback.Groups.Any(g => g.CanAnalyze), "跨账号样本不能组成多局 AI 请求");
        var recent = Coach.Build(Enumerable.Range(1, 44).Select(i => Match with
            { Id = i, At = Match.At.AddDays(-i) }).ToArray(), wednesday, CoachPeriod.最近20场);
        Check(recent.Groups.Single() is { Count: 20, PreviousCount: 20 } &&
            Coach.Build([], wednesday, CoachPeriod.本周).Groups.Length == 0, "最近 20 场对照与空档案");
        using var panel = new CoachPanel(rows, wednesday, true);
        panel.Size = panel.LogicalToDeviceUnits(new Size(750, 525));
        Check(panel.Selected is { Queue: 420, Role: "中路", Count: 3 } && panel.Analyze.Enabled,
            "默认展示本周样本最多的分组");
        using var image = new Bitmap(panel.Width, panel.Height);
        panel.DrawToBitmap(image, panel.ClientRectangle);
        if (Environment.GetEnvironmentVariable("LEAGUE_TEST_IMAGES") is string output)
            image.Save(Path.Combine(output, "coach.png"));
        using var empty = new CoachPanel([], wednesday, false);
        Check(empty.Selected == null && !empty.Analyze.Enabled, "空档案禁用多局请求");
    }

    private static Timeline Sample()
    {
        return Timeline.Read(Match, JObject.Parse("""
            {"metadata":{"matchId":"NA1_912345678","participants":["PRIVATE_SELF","B","C","D"]},
             "unknown":"PRIVATE_RAW","info":{"frames":[
               {"timestamp":600000,"participantFrames":{
                 "1":{"totalGold":2500,"minionsKilled":40,"jungleMinionsKilled":1},"2":{"totalGold":2000},
                 "3":{"totalGold":2800,"minionsKilled":42,"jungleMinionsKilled":2},"4":{"totalGold":2000}}},
               {"timestamp":660000,"participantFrames":{
                 "1":{"totalGold":2900,"minionsKilled":48,"jungleMinionsKilled":2},"2":{"totalGold":2100},
                 "3":{"totalGold":2800,"minionsKilled":46,"jungleMinionsKilled":2},"4":{"totalGold":2100}},
                "events":[
                 {"timestamp":603000,"type":"CHAMPION_KILL","killerId":1,"victimId":4,"position":{"x":1300,"y":1800}},
                 {"timestamp":606000,"type":"CHAMPION_KILL","killerId":3,"victimId":2,"position":{"x":1200,"y":1900}},
                 {"timestamp":614000,"type":"CHAMPION_KILL","killerId":3,"victimId":1,"position":{"x":1700,"y":1800}},
                 {"timestamp":624000,"type":"ELITE_MONSTER_KILL","killerTeamId":200,"monsterType":"DRAGON","position":{"x":1800,"y":1600}},
                 {"timestamp":630000,"type":"BUILDING_KILL","teamId":200,"buildingType":"TOWER_BUILDING","position":{"x":12000,"y":6000}},
                 {"timestamp":633000,"type":"ELITE_MONSTER_KILL","monsterType":"HORDE"}]}]}}
            """));
    }

    private static void TimelineReview()
    {
        var timeline = Sample();
        var fight = timeline.Events.Single(e => e.Kind == MomentKind.团战);
        Check(fight is { Time: 603, End: 614, Kills: 1, Losses: 2, Involved: true } &&
            fight.Caption.Contains("敌方击杀小龙") && !fight.Caption.Contains("防御塔") &&
            !fight.Caption.Contains("巢虫"), "团战只关联时间、位置均接近的资源");
        Check(timeline.Events.Where(e => e.Kind == MomentKind.目标).Select(e => e.AlliedObjective)
            .SequenceEqual(new bool?[] { false, true, null }), "建筑按被摧毁方反推归属，不猜测未知阵营");
        Check(timeline.Frames.Select(f => f.Lead(TimelineMetric.对位补刀差)).SequenceEqual(new int?[] { -3, 2 }) &&
            timeline.Frames.Select(f => f.Lead(TimelineMetric.对位经济差)).SequenceEqual(new int?[] { -300, 100 }),
            "对位补刀差包含野怪，曲线随采样更新");
        bool wrongRoster = false;
        try
        {
            Timeline.Read(Match, JObject.Parse("""
                {"metadata":{"matchId":"NA1_912345678","participants":["PRIVATE_SELF","B","D","C"]},
                 "info":{"frames":[{"timestamp":600000,"participantFrames":{"1":{"totalGold":1000}}}]}}
                """));
        }
        catch (InvalidDataException) { wrongRoster = true; }
        Check(wrongRoster, "拒绝档案对位与时间线参赛顺序冲突的导入");
        using var view = new TimelineView(timeline, true, "本地测试");
        view.Size = view.LogicalToDeviceUnits(new Size(800, 480));
        int? seek = null;
        view.ReplayRequested += t => seek = t;
        var list = view.Controls.OfType<ListBox>().Single();
        list.SelectedIndex = 0;
        Check(seek == null, "仅改变选中项不触发录像跳转");
        var click = typeof(ListBox).GetMethod("OnMouseClick", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        click.Invoke(list, [new MouseEventArgs(MouseButtons.Left, 1, 8, 4, 0)]);
        Check(seek == 603 && view.Second == seek && list.Height > view.LogicalToDeviceUnits(50), "点选事件定位到录像对应秒数");
        var slider = view.Controls.OfType<TimelineSlider>().Single();
        var point = new MouseEventArgs(MouseButtons.Left, 1, slider.Width / 2, 2, 0);
        typeof(TimelineSlider).GetMethod("OnMouseDown", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .Invoke(slider, [point]);
        Check(seek == 603, "拖动进度时不连续发出录像定位请求");
        typeof(TimelineSlider).GetMethod("OnMouseUp", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
            .Invoke(slider, [point]);
        Check(seek == 900 && view.Second == 900, "进度条释放时才定位录像");
        var options = view.Controls.OfType<FlowLayoutPanel>().SelectMany(c => c.Controls.OfType<DeskPicker>()).ToArray();
        options[0].SelectedIndex = (int)TimelineMetric.对位补刀差;
        options[1].SelectedIndex = 1;
        var handler = (EventHandler)typeof(DeskPicker).GetField("SelectionChangeCommitted",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(options[1])!;
        handler(options[1], EventArgs.Empty);
        var chart = view.Controls.OfType<TimelineChart>().Single();
        Check(chart.Locations.Single().Time == 603, "击杀热区只定位本人击杀坐标");
        using var bitmap = new Bitmap(view.Width, view.Height);
        view.DrawToBitmap(bitmap, view.ClientRectangle);
        if (Environment.GetEnvironmentVariable("LEAGUE_TEST_IMAGES") is string output)
            bitmap.Save(Path.Combine(output, "coach-timeline.png"));
    }

    private static void TimelineStorage()
    {
        var data = Sample();
        var root = Directory.CreateTempSubdirectory("LeagueCoach-");
        try
        {
            var db = new Archive(root.FullName);
            var a = new Profile("NA1/PRIVATE_SELF", "A");
            var b = new Profile("NA1/another", "B");
            db.Write(a, [Match]);
            var other = Match with { OwnerId = "another" };
            db.Write(b, [other]);
            db.StoreTimeline(a, Match, data);
            var saved = new Archive(root.FullName).ReadTimeline(a, Match);
            Check(saved != null && saved.Frames.SequenceEqual(data.Frames) && saved.Events.SequenceEqual(data.Events)
                && saved.Opponent == "对线英雄", "重开档案恢复采样、坐标、事件和对位");
            Check(db.ReadTimeline(b, other) == null && db.ReadTimeline(a, other) == null &&
                db.ReadTimeline(a, Match with { Platform = "EUW1" }) == null, "拒绝跨档案、大区与账号复用");
            bool rejected = false;
            try { db.StoreTimeline(b, other, data); }
            catch (InvalidDataException) { rejected = true; }
            Check(rejected, "拒绝将时间线写入同编号的其他账号");
            var second = Timeline.Read(other, JObject.Parse("""
                {"frames":[{"timestamp":600000,"participantFrames":{"1":{"totalGold":1500}}}]}
                """), true);
            db.StoreTimeline(b, other, second);
            db.Backup(true);
            using var copy = new SqliteConnection(new SqliteConnectionStringBuilder
                { DataSource = Path.Combine(root.FullName, "matches.backup.db"), Pooling = false }.ToString());
            copy.Open();
            using var query = copy.CreateCommand();
            query.CommandText = "SELECT payload FROM records WHERE owner='NA1/PRIVATE_SELF' AND kind='timeline'";
            var payload = query.ExecuteScalar() as string;
            Check(payload != null && !payload.Contains("PRIVATE_RAW") && !payload.Contains("PRIVATE_NAME"), "时间线不保留原始 JSON 或玩家昵称");
            db.DeleteTimeline(a, Match);
            Check(query.ExecuteScalar() == null && db.ReadTimeline(a, Match) == null &&
                db.ReadTimeline(b, other)?.Lane(10)?.Mine.Gold == 1500 && db.Load(a.Key).Games.Count == 1, "仅删除本局时间线及其备份");
            db.Clear(b.Key);
            rejected = false;
            try { db.StoreTimeline(b, other, second); }
            catch (InvalidDataException) { rejected = true; }
            Check(rejected && db.ReadTimeline(b, other) == null, "清除档案后延迟写入不能恢复数据");
            db.StoreTimeline(a, Match, data);
            using var main = new SqliteConnection(new SqliteConnectionStringBuilder
                { DataSource = Path.Combine(root.FullName, "matches.db"), Pooling = false }.ToString());
            main.Open();
            using var damage = main.CreateCommand();
            damage.CommandText = "UPDATE records SET payload=json_set(payload, '$.Frames[0].TeamLead',-2147483648) WHERE kind='timeline'";
            damage.ExecuteNonQuery();
            Check(db.ReadTimeline(a, Match) == null && db.Load(a.Key).Games.Count == 1,
                "损坏的缓存不进入绘图，结算数据仍可读");
        }
        finally { root.Delete(true); }
    }
}
