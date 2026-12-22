using League.Insights;
using System.Drawing.Imaging;

namespace League.Tests;

internal static class ReviewChecks
{
    public static void Run()
    {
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
