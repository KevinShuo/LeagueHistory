using League.Insights;
using Newtonsoft.Json;

namespace League.Tests;

internal static class TrainingChecks
{
    internal static void Run()
    {
        static void Check(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException("训练检查失败 " + message);
            Console.WriteLine("PASS " + message);
        }
        var start = new DateTime(2026,12,29,16,30,0);
        var plan = new PracticePlan(420,"中路",1,start,CoachStat.每30分钟死亡,6,4,10);
        var old = JsonConvert.DeserializeObject<PracticePlan>("""
            {"Queue":420,"Role":"中路","HeroId":1,"Started":"2026-12-29T16:30:00","Stat":0,"Baseline":6,"Target":4,"Samples":10}
            """)!;
        Check(old.Until == new DateTime(2027,1,4) && old.SameScope(plan), "旧版训练计划沿用自然周截止时间");
        var day = plan with { Period = TrainingPeriod.今日 };
        var month = plan with { Period = TrainingPeriod.本月 };
        var week = plan with { Period = TrainingPeriod.未来七天 };
        Check(day.Until == new DateTime(2026,12,30) && month.Until == new DateTime(2027,1,1) &&
            week.Until == new DateTime(2027,1,5,16,30,0), "日、月和连续七天跨年截止边界");
        var participation = plan with { Stat = CoachStat.参团率, Target = .55 };
        var goals = new Goals().Toggle(8).Adopt(day).Adopt(month).Adopt(plan).Adopt(plan).Adopt(participation);
        Check(goals.Active.Length == 4 && goals.History.Length == 0, "同周期多指标并行，相同计划不重复归档");
        goals = goals.Adopt(plan with { Started = start.AddDays(1), Target = 3.5 });
        Check(goals.History.Single().Until == start.AddDays(1) && goals.Active.Length == 4 && goals.Starred(8),
            "替换目标封存旧阶段，保留其它周期和档案偏好");
        var previous = goals.History.Single();
        Game Match(int id, int hours, int deaths) => new()
        {
            Id = id, OwnerId = "sample", Queue = 420, Role = "中路", ChampionId = 1, Hero = "安妮",
            At = start.AddHours(hours), Seconds = 900, Deaths = deaths
        };
        var games = new[] { Match(1,-1,1), Match(2,0,2), Match(2,0,2), Match(3,1,3),
            Match(4,2,1), Match(5,24,1), Match(6,25,1), Match(7,168,1),
            Match(8,26,3) with { Role = "上路" }, Match(9,27,3) with { ChampionId = 2 } };
        var progress = Training.Progress(week,games,start.AddDays(8));
        Check(progress.Samples.Length == 5 && progress.Streak == 3 && progress.Longest == 3 &&
            progress.Days.Count == 2 && progress.Days[start.Date].Mean == 4 &&
            previous.Track(games,start.AddDays(8)).Count == 3, "训练日历分日去重，连续达标按每 30 分钟死亡计算并排除阶段外记录");
        Check(Training.Progress(participation,games,start.AddDays(7)).Samples.Length == 0,
            "缺失参团率不按零计入训练");
        Check(Training.Progress(week,games,start.AddHours(25)) is { DayStreak: 2, LongestDays: 2 } &&
            Training.Progress(week,games,start.AddHours(48)).DayStreak == 0 &&
            Training.Progress(week,[..games,Match(10,72,1)],start.AddHours(73)) is
                { DayStreak: 1, LongestDays: 2, Streak: 4 } &&
            Training.Progress(week,[..games,Match(11,26,6)],start.AddHours(27)).DayStreak == 0,
            "连续达标天数按日均评估，缺失日与未达标日中断，保留连续达标场数");
        var folder = Directory.CreateTempSubdirectory("League-Training-");
        try
        {
            var archive = new Archive(folder.FullName);
            var profile = new Profile("NA/sample","样例");
            archive.Write(profile,games, goals:goals);
            var adopted = Training.Adopt(archive,profile,plan);
            Check(Training.HasSevenDays(adopted, plan) && !Training.HasSevenDays(adopted, participation) &&
                archive.Training(profile.Key).Active.Length == 5 && archive.Training("EU/sample").Active.Length == 0,
                "未来七天建议按指标和周期采纳，跨档案隔离");
            archive.StoreReview(profile,games[1],new(games[1].Id,"私人练习",ReviewPlan.From(week),[],[]));
            var links = archive.LinkedReviews(profile,week);
            Check(links.SetEquals([2L]) && !archive.LinkedReviews(profile,participation).Any(),
                "训练复盘按原计划精确关联");
            using var panel = new TrainingPanel(archive,profile,archive.Load(profile.Key),true);
            panel.Size = panel.LogicalToDeviceUnits(new Size(920,560));
            panel.CreateControl();
            T Find<T>(string name) where T : Control => (T)panel.Controls.Find(name,true).Single();
            Find<DeskPicker>("TrainingMetric").SelectedIndex = 1;
            Find<DeskPicker>("TrainingPeriod").SelectedIndex = 0;
            Find<TextBox>("TrainingTarget").Text = "125";
            Find<Button>("CreateTraining").PerformClick();
            Check(archive.Training(profile.Key).Active.Length == 5,"拒绝超出百分比范围的自定义训练值");
            Find<TextBox>("TrainingTarget").Text = "63.5";
            Find<Button>("CreateTraining").PerformClick();
            Check(archive.Training(profile.Key).Active.Any(p => p is { Target: .635, Period: TrainingPeriod.今日 }),
                "自定义参团率按百分数输入并持久化");
            var from = DateTime.Today.AddDays(-3).AddHours(16);
            var active = plan with { Period = TrainingPeriod.未来七天, Started = from };
            var recent = games.Select(g => g with { Id = g.Id + 100, At = from + (g.At - start) }).ToList();
            archive.Write(profile,recent,goals:new Goals().Adopt(active));
            using var current = new TrainingPanel(archive,profile,new ArchiveData(recent,[],[],new()),false);
            current.Size = current.LogicalToDeviceUnits(new Size(820,500));
            current.CreateControl();
            var calendar = current.Controls.Find("TrainingCalendar",true).OfType<TrainingCalendar>().Single();
            calendar.Controls.OfType<Button>().Single(b => Equals(b.Tag,from.Date)).PerformClick();
            var list = current.Controls.Find("TrainingMatches",true).OfType<ListBox>().Single();
            Check(list.Items.Count == 3,"点训练日历只列当天同范围有效对局");
            Game? selected = null;
            current.ReviewRequested += (match, training) => { if (training == active) selected = match; };
            current.Controls.Find("TrainingReview",true).OfType<Button>().Single().PerformClick();
            Check(selected?.Id == 104,"日历回看将选定对局和训练计划一并交给复盘");
            if (Environment.GetEnvironmentVariable("LEAGUE_TEST_IMAGES") is string output)
            {
                using var image = new Bitmap(current.Width,current.Height);
                current.DrawToBitmap(image,current.ClientRectangle);
                image.Save(Path.Combine(output,"training-panel.png"));
            }
        }
        finally { folder.Delete(true); }
    }
}
