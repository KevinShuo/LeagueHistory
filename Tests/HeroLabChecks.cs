using League.Insights;
using Newtonsoft.Json.Linq;

namespace League.Tests;

internal static class HeroLabChecks
{
    private static void Check(bool ok, string label)
    {
        if (!ok) throw new InvalidOperationException("HeroLab " + label);
        Console.WriteLine("PASS " + label);
    }

    internal static void Run()
    {
        var profile = new Profile("test/me", "本地档案");
        var ally = new Peer("ally","队友","李青",true,null,64,"打野");
        var rival = new Peer("enemy","对手","阿狸",false,null,103,"中路");
        var games = Enumerable.Range(1,23).Select(i => new Game
        {
            Id = i, Queue = 420, Role = "中路", OwnerId = "me", ParticipantId = 1, Hero = "安妮", ChampionId = 1,
            At = new DateTime(2026,11,1).AddDays(i), Seconds = 1500, Win = i <= 10 || i > 20, Kills = i, Deaths = 2,
            Assists = 5, Patch = i <= 10 ? "16.20" : "16.21", Keystone = i == 1 ? 8112 : 0, Build = "999,888",
            ChampionDamage = i == 9 ? 31415 : null, PentaKills = i == 11 ? 1 : null,
            Peers = i == 1 ? [rival, rival with { ChampionId = 7 }, ally] : [rival, ally, ally]
        }).ToList();
        var first = games[0];
        games.AddRange([first, first with { Id = 30, Queue = 440 }, first with { Id = 31, Role = "上路" },
            first with { Id = 32, ChampionId = 22, Hero = "艾希" }, first with { Id = 33, OwnerId = "elsewhere" }]);
        games.Reverse();
        var report = HeroStats.Analyze(profile, games, 1, 420, "中路");
        Check(report.Matches.Length == 23 && report.Growth.Select(x => x.Count).SequenceEqual([10,10,3]) &&
            report.Growth[0].Wins == 10 && report.Growth[1].Wins == 0 && report.Growth[2].Wins == 3 &&
            report.Growth[2].Kda > report.Growth[1].Kda, "hero growth uses chronological disjoint tens and a labeled partial block");
        Check(report.Duels.Single().Count == 22 && report.Duels.Single().Wins == 12 &&
            report.Partners.Single().Count == 23 && report.Partners[0].Wins == 13,
            "hero duel omits ambiguous roles and duplicate ally contributes once");
        Check(report.Patches.Length == 2 && report.Runes.Single().Count == 1 &&
            report.Runes[0].Evidence.Contains("样本") && report.Bests.Any(b => b.Match.Id == 9) &&
            report.Bests.Any(b => b.Match.Id == 11), "patch, rare rune, damage and pentakill records retain evidence");
        Check(HeroStats.Analyze(profile, games, 1, 420).Lanes.Length == 2 &&
            HeroStats.Analyze(profile, games, 999, 420).Growth.Length == 0, "hero role distributions and empty filter");
        Research(profile,report,first,rival);
        var folder = Directory.CreateTempSubdirectory("hero-stats-");
        try
        {
            var db = new Archive(folder.FullName);
            db.Write(profile, report.Matches);
            var line = Timeline.Read(first,JObject.Parse("""
                {"gameId":1,"participants":[{"participantId":1,"puuid":"me"}],
                "frames":[{"timestamp":60000,"events":[
                    {"type":"ITEM_PURCHASED","participantId":2,"itemId":1004,"timestamp":1000},
                    {"type":"ITEM_PURCHASED","participantId":1,"itemId":1001,"timestamp":3000},
                    {"type":"ITEM_UNDO","participantId":1,"beforeId":1001,"timestamp":3000},
                    {"type":"ITEM_PURCHASED","participantId":1,"itemId":1056,"timestamp":4000},
                    {"type":"ITEM_PURCHASED","participantId":1,"itemId":2003,"timestamp":5000}
                ]}]}
                """));
            db.StoreTimeline(profile, first, line);
            var order = report.Orders(db, profile, default).Single();
            Check(order.Match.Id == 1 && order.Events.Select(e => e.Item).SequenceEqual([1001,1001,1056,2003]) &&
                order.Events[1].Caption.Contains("撤销") && report.Orders(db,new("test/other","其他"),default).Length == 0,
                "purchase order uses owned timeline events including undo, excludes final builds and other participants");
            using var view = new HeroLab(db, profile, games, 1, true) { StartPosition = FormStartPosition.Manual,
                Location = new Point(-32000,-32000) };
            view.Show();
            Application.DoEvents();
            var graph = view.Controls.Find("growth", true).Single();
            Check(graph.AccessibleName?.Contains("1–10") == true, "hero chart exposes ten-game intervals");
            var pages = view.Controls.OfType<TabControl>().Single();
            Check(pages.SelectedIndex == 0 && view.Controls.OfType<Label>().Any(x => x.Text.Contains("纪录")),
                "first tab explains the displayed highlight records");
            if (Environment.GetEnvironmentVariable("LEAGUE_TEST_IMAGES") is string output)
            {
                using var image = new Bitmap(view.Width, view.Height);
                view.DrawToBitmap(image,new Rectangle(Point.Empty,image.Size));
                image.Save(Path.Combine(output,"hero-lab.png"));
            }
            pages.SelectedIndex = 3;
            var details = pages.SelectedTab!.Controls.OfType<TextBox>().Single();
            var until = Environment.TickCount64 + 5000;
            while (details.Text.Length == 0 && Environment.TickCount64 < until)
            {
                Application.DoEvents();
                Thread.Sleep(10);
            }
            Check(details.Text.Contains("撤销") && details.Text.Contains("00:05"),
                "selecting the build tab loads all transactions in time order");
            var merge = pages.SelectedTab.Controls.OfType<CheckBox>().Single();
            merge.Checked = true;
            Check(details.Text.Length == 0 && pages.SelectedTab.Controls.OfType<ListView>().Single().Items.Count == 0,
                "合并出装路线不会把已撤销购买凑进前三件");
            merge.Checked = false;
            Check(details.Text.Contains("撤销"),"逐场与合并路线切换保留原始交易");
            pages.SelectedIndex = 1;
            Check(view.Controls.OfType<Label>().Any(l => l.Text.Contains("22/24")),
                "visible matchup sample discloses coverage of active filters");
            Check(pages.SelectedTab!.Controls.OfType<TextBox>().Single().Text.Contains("同分路其他对位"),
                "选中对位展示经济差和对照口径");
            pages.SelectedIndex = 6;
            Check(!view.Controls.Find("heroTraining",true).Single().Enabled,"指标无回落不推送英雄训练");
            view.Close();
            var practice = Enumerable.Range(0,10).Select(i => first with { Id=100+i, At=DateTime.Today.AddDays(i-10),
                Deaths=i<5 ? 2:4, Seconds=1800 }).ToArray();
            using var study = new HeroLab(db,profile,practice,1,false) { StartPosition=FormStartPosition.Manual,
                Location=new Point(-32000,-32000) };
            study.Show();
            study.Controls.OfType<TabControl>().Single().SelectedIndex = 6;
            Application.DoEvents();
            var save = (Button)study.Controls.Find("heroTraining",true).Single();
            Check(save.Enabled && db.Training(profile.Key).Active.Length == 0,"两期同分路各五局回落，仅展示提议");
            save.PerformClick();
            var adopted = db.Training(profile.Key).Active.Single();
            Check(adopted is { Queue:420,Role:"中路",HeroId:1,Period:TrainingPeriod.未来七天,Samples:5,Baseline:4,Target:3.5 },
                "英雄专项训练保存七天目标和本期基线");
            Check(!save.Enabled && !db.Training("test/other").Active.Any(),"训练保存后防重复且隔离其他档案");
            study.Close();
        }
        finally { folder.Delete(true); }
    }

    private static void Research(Profile profile, HeroStats report, Game first, Peer rival)
    {
        var cycles = report.Cycles().ToArray();
        Check(cycles.Single(s => s.Name.StartsWith("当前")).Games.Select(g => g.Id).SequenceEqual([21L,22L,23L]),
            "当前连胜期按筛选后时间连续计算");
        Check(cycles.Single(s => s.Name.StartsWith("最长 10 连胜")).Games[^1].Id == 10,"历史最长连胜保留末场复盘");
        Check(cycles.Single(s => s.Name.StartsWith("最长 10 连败")).Games[0].Id == 11,"胜负切换切断上个周期");
        Check(cycles.Single(s => s.Name.StartsWith("较强期")).Count == 10 &&
            cycles.Single(s => s.Name.StartsWith("较弱期")).Wins == 0,"强弱期排除尾部不足十场分组");
        HeroStats Study(IEnumerable<Game> games) => HeroStats.Analyze(profile,games,1,420);
        Check(!Study([]).Cycles().Any(),"空记录无虚假周期");
        Check(!Study(report.Matches.Select(g => g with { Win=true })).Cycles().Any(s => s.Name.StartsWith("较")),
            "完整分组胜率相同不标强弱");
        var times = new[] { 0,5,6,11,12,17,18,23 }.Select((h,i) => first with { Id=i+1,
            At=first.At.Date.AddHours(h), Seconds=new[] {299,300,1199,1200,1799,1800,21600,21601}[i] });
        var periods = Study(times).Times();
        Check(periods.Take(4).All(g => g.Count == 2) && periods[3].Games[^1].At.Hour == 23,"本地开局时段覆盖午夜至深夜边界");
        Check(periods[4].Games.Select(g => g.Seconds).SequenceEqual([300,1199]),"短局排除不足五分钟");
        Check(periods[5].Games.Select(g => g.Seconds).SequenceEqual([1200,1799]),"二十分钟归中段且不含三十分钟");
        Check(periods[6].Games.Select(g => g.Seconds).SequenceEqual([1800,21600]),"长局排除时长异常值");
        var rows = report.Matches.Take(10).Select((g,i) => g with { Win=i<5, Keystone=i<5 ? 1:2,
            Patch=i<5 ? "16.9":"16.10", GoldDiffAt15=i==1 ? 300:null,
            Peers=[rival with { ChampionId=i<5 ? 2:3, Hero=i<5 ? "甲":"乙" }] }).ToList();
        var sample = Study([..rows,first with { Id=87,Role="辅助",Keystone=1 },first with { Id=88,Keystone=0 }]);
        var runes = HeroStats.Compare(sample.Runes,"其他基石").ToArray();
        Check(runes.Length == 3 && runes.Single(r => r.Sample.Count == 1).Count == 0,"同一基石不同位置分组对照");
        Check(runes.Single(r => r.Sample.Wins == 5).Difference == 100,"五场门槛排除未知基石且不把本组合算入分母");
        Check(HeroStats.Compare(Study(rows.Take(9)).Runes,"").All(c => c.Difference == null),"对照不足五场不比较胜率");
        Check(HeroStats.Compare(Study(rows).Duels,"").Single(c => c.Wins == 0).Describe().Contains("+300（1 场）"),
            "对位经济差只用真实样本并标注覆盖场次");
        Check(Study(rows).Versions().First() is { Difference:-100, Count:5 } version &&
            version.Reference.Contains("16.9"),"同分路按实际出场顺序对照上一版本");
        Check(Study(rows).Versions().Last().Difference == null,"首个版本无可比基线");
        Moment Buy(int id) => new(1,MomentKind.出装,"购买",Item:id);
        Moment Undo(int id) => Buy(id) with { Caption="撤销交易" };
        var order = new HeroOrder(first,[Buy(1),Buy(2),Undo(2),Buy(3),Buy(3),Buy(4)]);
        Check(HeroRoute.Purchases(order).SequenceEqual([1,3,3]),"出装顺序保留重复有效购买");
        Check(HeroRoute.Purchases(new(first,[Buy(1),Buy(2),Undo(1)])).Length == 0,"无法归属的撤销不生成路线");
        Check(HeroRoute.Purchases(new(first,[Buy(1),Buy(1) with { Caption="卖出" },Undo(1),Buy(2)])).SequenceEqual([1,2]),
            "撤销卖出不会删掉原购买");
        var grouped = HeroRoute.Group([order, order with { Match=rows[1] },order with { Match=rows[2] with { Role="上路" } },
            new(rows[3],[Buy(3),Buy(1),Buy(3)])]);
        Check(grouped.Length == 3 && grouped[0].Orders.Length == 2,"路线以同分路和有序装备编号聚合");
    }
}
