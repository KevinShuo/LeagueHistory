using League.Insights;
using System.Drawing.Imaging;

namespace League.Tests;

internal static class ReviewChecks
{
    private static void AbilityChecks()
    {
        static void Expect(bool ok,string label)=>DevelopmentChecks.Check(ok,"长期能力 · "+label);
        var now = new DateTime(2026,7,10,12,0,0);
        var rows=Enumerable.Range(0,40).Select(i=>new Game
        {
            Id=500+i,OwnerId="local",Platform="TEST",Queue=420,Role="中路",Seconds=1800,
            ChampionId=1,Hero="示例",At=now.AddDays(-i),Kills=4,Assists=6,Deaths=i<20?8:2,
            DamageShare=i<20?.2:.35,Participation=i<20?.3:.7,VisionMin=1,GoldDiffAt15=i<20?-500:300,
            Objectives=i<20?25:80
        }).ToArray();
        SeasonMark[] marks=[new(now.AddDays(-19).Date,"本赛季"),new(now.AddDays(-39).Date,"上赛季")];
        AbilityHistory[] Analyze(IEnumerable<Game> games)=>AbilityHistory.Build(games,marks,now);
        var route=Analyze(rows.Reverse()).Single();
        Expect(route.Total==40 && route.Current.Games[0].Id==500 && route.Prior.Games[0].Id==520,"乱序历史按最近两组各二十场拆分");
        Expect(route.Current.Games.Intersect(route.Prior.Games).Count()==0,"近期与上期互不重叠");
        Expect(route.Current.Axes.Single(a=>a.Name=="视野").Score==50,"并列百分位取中点");
        Expect(route.Current.Axes.Single(a=>a.Name=="生存").Score==25,"较多死亡的生存分更低");
        Expect(route.Prior.Axes.Single(a=>a.Name=="输出").Score==75,"伤害占比按正向百分位");
        Expect(route.Current.Grade.Contains("低于") && route.Prior.Grade.Contains("高于"),"分级以本人历史为参照");
        Expect(route.Current.Weakness!=null && route.Prior.Weakness==null,"低于四十分才提示短板");
        Expect(route.Current.Change(route.Prior)<-40,"同维度可比较分数变化");
        Expect(route.Current.Spread==0,"KDA 完全一致时标准差为零");
        Expect(route.Best is {Games.Length:10} && route.Best.Games[0].Id==520,"并列最佳完整十场组优先最近一组");
        Expect(route.Seasons.Length==2 && route.Seasons[0].Games.Length==20 && route.Seasons[1].Games.Length==20,"自定赛季边界当日归入新阶段");
        Expect(route.Seasons[0].Change(route.Seasons[1])<0,"两季按相同历史分布衡量变化");
        Expect(AbilityHistory.Build(rows,[],now).Single().Seasons.Single().Name.Contains("自然年"),"无赛季标记回退到自然年");
        Expect(Analyze(rows[..9]).Single().Current.Rating==null,"历史不足十场不评级");
        Expect(Analyze(rows[..10]).Single().Current is {Games.Length:5,Rating:50},"十场可拆分成两组五场");
        Expect(Analyze(rows[..4]).Single().Current.Spread==null,"不足五场不报告稳定性");
        var sparse=Analyze(rows.Select((g,i)=>i<16?g with {VisionMin=null}:g)).Single();
        Expect(sparse.Current.Axes.Single(a=>a.Name=="视野") is {Score:null,Games.Length:4,Mean:1},"四场有效视野保留均值，评分留空");
        Expect(sparse.Current.Change(sparse.Prior)==null,"不同可用维度之间不计算总分变化");
        var shortGame=rows[0] with {Seconds=899};
        var invalid=rows[1] with {VisionMin=double.NaN,DamageShare=1.1,Participation=-.1};
        var report=AbilityReport.Evaluate([shortGame,invalid],[],[]);
        Expect(report.Metrics.Single(m=>m.Name=="15分钟经济差").Games.SequenceEqual([invalid.Id]),"十五分钟之前结束的结算排除对位差");
        Expect(report.Metrics.Single(m=>m.Name=="分均视野分").Games.SequenceEqual([shortGame.Id]),"非有限视野不进入可追溯原局");
        var bad=Analyze([shortGame,invalid,..rows[2..]]).Single();
        Expect(bad.Current.Axes.Where(a=>a.Name is "视野" or "参团" or "输出" or "对线").All(a=>a.Games.Length==19),"缺失和越界指标按各自分母排除");
        Expect(Analyze([..rows,rows[0],rows[0] with {Id=900,At=now.AddMinutes(1)},rows[0] with {Id=901,Seconds=299},
            rows[0] with {Id=902,Role="未知"},rows[0] with {Id=903,Queue=0}]).Single().Total==40,"排除重复、未来、无分路、无模式和过短对局");
        Expect(Analyze([..rows,rows[0] with {OwnerId="other"}]).Length==0,"不同账号禁止混合建模");
        var multi=Analyze([..rows,rows[0] with {Id=910,Role="打野"},rows[0] with {Id=911,Queue=440},rows[0] with {Platform="EU"}]);
        Expect(multi.Length==4 && multi.Skip(1).All(r=>r.Total==1),"分路、模式、大区分别计算");
        Game? opened=null;
        using var desk=new AbilityRadar(multi,true,"离线验证",(_,g)=>opened=g);
        desk.StartPosition=FormStartPosition.Manual;
        desk.Location=new(-32000,-32000);
        desk.Show();
        T Find<T>(string name) where T:Control=>(T)desk.Controls.Find(name,true).Single();
        var axes=Find<ListView>("AbilityAxes");
        var games=Find<ListBox>("AbilityMatches");
        var stages=Find<ComboBox>("AbilityStages");
        Expect(axes.Items.Count==6 && games.Items.Count==20,"雷达默认展示六项指标和有效原局");
        stages.SelectedIndex=2;
        Expect(games.Items.Count==10 && Find<TextBox>("AbilitySummary").Text.Contains(route.Best!.Dates),"切换历史最佳阶段更新日期与十场明细");
        games.SelectedIndex=2;
        typeof(ListBox).GetMethod("OnKeyDown",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic)!
            .Invoke(games,[new KeyEventArgs(Keys.Enter)]);
        Expect(opened==route.Best!.Games[2],"键盘回车准确打开最佳阶段所选原局");
        stages.SelectedIndex=3;
        Expect(axes.Items[0].SubItems[5].Text=="-50","切换赛季显示与上季的分项差");
        DevelopmentChecks.Capture(desk,"ability-radar");
        Find<ComboBox>("AbilityRoutes").SelectedIndex=1;
        Expect(games.Items.Count==1 && axes.Items[0].SubItems[3].Text=="—","切换小样本分路清除旧评分与样本");
        desk.Close();
    }

    public static void Run()
    {
        AbilityChecks();
        static void Check(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException("复盘检查失败 " + message);
        }
        var game = new Game
        {
            Id = 984561237, At = new DateTime(2026, 10, 12, 1, 2, 3), Queue = 420, Seconds = 1902,
            Win = true, Kills = 9, Deaths = 2, Assists = 6, ChampionId = 43, Hero = "Karma", Role = "辅助",
            Participation = .75, DamageShare = .19, GoldShare = .13, VisionMin = 2,
            Peers = [new("PRIVATE_ID", "PRIVATE_NAME", "PRIVATE_HERO", true, false)]
        };
        var prior = Enumerable.Range(1, 41).Select(i => game with
        {
            Id = i, At = game.At.AddDays(-i), Deaths = i, Win = i % 2 == 0,
            Participation = i % 2 == 0 ? .4 : null
        }).ToList();
        List<Game> games = [game, prior[0], .. prior,
            game with { Id = 57, At = game.At.AddHours(1) },
            game with { Id = 58, At = game.At.AddHours(-1), Role = "中路" },
            game with { Id = 59, At = game.At.AddHours(-1), Queue = 450 }];
        var metrics = ReviewAnalysis.Compare(game, games);
        var deaths = metrics.Single(x => x.Name == "死亡次数");
        Check(deaths.Samples == 20 && deaths.Mean == 10.5, "只对比此前同模式同分路的 20 局");
        Check(metrics.Single(x => x.Name == "参团率").Samples == 10, "排除缺失值");
        Check(metrics.Single(x => x.Name == "分均补刀").Mean == null, "不可将未知当成 0");
        Check(Review.Summary(game, games).Contains("31:42"), "时长展示");
        Check(!Review.Summary(game, []).Contains("均值 0"), "首局无伪造均值");
        var current = game with { OwnerId = "SELF", Platform = "NA1", GoldDiffAt15 = 300 };
        var same = current with { Id = 90, At = game.At.AddDays(-1), Deaths = 6, GoldDiffAt15 = -100 };
        var details = Review.Summary(current, [same, same, same with { Id = 91, ChampionId = 1, Deaths = 7 },
            same with { Id = 92, Queue = 450 }, same with { Id = 93, Role = "中路" },
            same with { Id = 94, OwnerId = "other" }, same with { Id = 95, Platform = "EUW1" },
            same with { Id = 96, At = game.At.AddMinutes(1) },
            same with { Id = 97, Deaths = 4, GoldDiffAt15 = null }]);
        var hero = details.Split("同英雄同分路").Skip(1).FirstOrDefault();
        Check(hero != null && hero.Contains("均值 5 ") && hero.Contains("均值 -100 ") && hero.Contains("+400"),
            "专属对照按英雄编号、账号、大区、模式、分路和日期筛选去重，缺失的 15 分钟数据不补零");
        Check(!Review.Summary(current with { Role = "未知" }, [same with { Role = "未知" }]).Contains("+400"),
            "未知分路不推算同路历史");
        Check(Review.Summary(current with { GoldDiffAt15 = null }, [same]).Contains("15 分钟对位经济差    —"),
            "结算缺少 15 分钟差值时标明缺失，不推算本局差值");
        var compared = ReviewReport.History(current, [same, same, same with { Id = 92, Queue = 450 },
            same with { Id = 93, Role = "中路" }, same with { Id = 94, OwnerId = "other" },
            same with { Id = 95, Platform = "EUW1" }, same with { Id = 96, At = game.At.AddMinutes(1) },
            same with { Id = 97, ChampionId = 2 }]);
        Check(compared.Select(g => g.Id).Order().SequenceEqual([90L,93L]), "同英雄逐局对照标明不同分路，排除其他账号、大区、模式和未来");
        var dir = Directory.CreateTempSubdirectory("League-ReviewTest-");
        try
        {
            var archive = new Archive(dir.FullName);
            var p = new Profile("NA1/SELF", "PRIVATE_PROFILE");
            var other = new Profile("EUW1/SELF", "other");
            var plan = new PracticePlan(420, "辅助", 43, current.At, CoachStat.参团率, .55, .6, 10);
            archive.Write(p, [current, same], goals: new Goals().Adopt(plan));
            archive.Write(other, [current with { Platform = "EUW1" }]);
            using var work = new ReviewWorkbench(current, [current, same], archive, p, true);
            work.Size = work.LogicalToDeviceUnits(new Size(850, 535));
            work.CreateControl();
            work.Tabs.SelectedTab = work.Notes;
            T Find<T>(string name) where T : Control => (T)work.Controls.Find(name, true).Single();
            Find<TextBox>("ReviewNote").Text = "PRIVATE_MEMO";
            Find<DeskPicker>("ReviewPlan").SelectedIndex = 1;
            Find<TextBox>("ReviewTask").Text = "PRIVATE_TODO";
            Find<Button>("AddTask").PerformClick();
            work.Tabs.SelectedTab = work.Marks;
            Find<TextBox>("ReviewTime").Text = "31:43";
            Find<Button>("AddMark").PerformClick();
            Check(archive.ReadReview(p, current).Marks.Length == 0, "拒绝超出本局时长的书签");
            Find<TextBox>("ReviewTime").Text = "03:12";
            Find<TextBox>("ReviewLabel").Text = "PRIVATE_BOOKMARK";
            Find<Button>("AddMark").PerformClick();
            var restored = new Archive(dir.FullName).ReadReview(p, current);
            Check(restored is { Note: "PRIVATE_MEMO", Tasks: [{ Done: false, Text: "PRIVATE_TODO" }],
                Marks: [{ Second: 192, Label: "PRIVATE_BOOKMARK" }] } && restored.Plan == ReviewPlan.From(plan)
                && restored.Plan != ReviewPlan.From(plan with { Started = plan.Started.AddDays(7) }),
                "跨页保存书签、私人笔记和待办，训练计划按开始时间和范围精确关联");
            Check(archive.ReviewTasks(p, [current, same]).Count == 1 &&
                archive.ReviewTasks(other, [current with { Platform = "EUW1" }]).Count == 0 &&
                archive.ReadReview(p, same).Note == "", "待办按档案和对局隔离");
            work.Tabs.SelectedTab = work.Notes;
            Find<ListBox>("ReviewTasks").SelectedIndex = 0;
            Find<Button>("ToggleTask").PerformClick();
            Check(archive.ReadReview(p, current).Tasks.Single().Done, "待办标记完成并持久化");
            if (Environment.GetEnvironmentVariable("LEAGUE_TEST_IMAGES") is string output)
            {
                using var screen = new Bitmap(work.Width,work.Height);
                work.DrawToBitmap(screen,work.ClientRectangle);
                screen.Save(Path.Combine(output,"review-notes.png"));
            }
            var file = Path.Combine(dir.FullName, "local.txt");
            ReviewReport.Export(file, current, [current,same], null);
            var saved = File.ReadAllText(file);
            Check(saved.Contains("31:42") && saved.Contains("缺少时间线") && !saved.Contains("PRIVATE") &&
                !saved.Contains("984561237") && !saved.Contains("SELF"), "离线导出保留结算，排除笔记、待办、书签和身份");
            string protectedPath = Path.Combine(dir.FullName,"sample.db");
            File.WriteAllText(protectedPath,"untouched");
            bool refused = false;
            try { ReviewReport.Export(protectedPath,current,[current],null); }
            catch (InvalidDataException) { refused = true; }
            Check(refused && File.ReadAllText(protectedPath) == "untouched", "复盘导出只接受文本文件，防止误写档案");
            archive.Clear(p.Key);
            bool stale = false;
            try { archive.StoreReview(p, current, restored); } catch (InvalidDataException) { stale = true; }
            Check(stale && archive.ReviewTasks(p, [current]).Count == 0, "关闭旧复盘时不可重建已删除的档案");
        }
        finally { dir.Delete(true); }
        var body = ReviewAnalysis.Request(game, metrics);
        Check(new[] { "PRIVATE", "984561237", "Karma", "2026-10" }.All(x => !body.Contains(x)), "网络请求脱敏");
        var choice = ReviewAnalysis.Explain("""{"strength":4,"focus":2,"text":"第18分钟丢龙"}""", metrics);
        Check(choice.Contains("死亡次数") && choice.Contains("参团率") && !choice.Contains("丢龙"), "模型只能选择可验证的指标");
        bool rejected = false;
        try { ReviewAnalysis.Explain("""{"focus":3}""", metrics); }
        catch (InvalidDataException) { rejected = true; }
        Check(rejected, "拒绝无数据的建议");
        var one = new ReviewArt([game], "单局战报");
        var recent = new ReviewArt(prior, "近期战绩");
        var year = new ReviewArt(games, "年度总结");
        Check(one.Pages == 1 && recent.Pages == 2 && year.Pages == 1, "长图分页");
        foreach (var art in new[] { one, recent, year })
        {
            for (int i = 0; i < art.Pages; i++)
            {
                using var image = art.Render(i);
                using var stream = new MemoryStream();
                image.Save(stream, ImageFormat.Png);
                stream.Position = 0;
                using var decoded = new Bitmap(stream);
                Check(decoded.Width == 1080 && decoded.Height == image.Height, "PNG 无损导出");
            }
        }
    }
}
