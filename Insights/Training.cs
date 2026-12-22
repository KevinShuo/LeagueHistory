namespace League.Insights;

internal enum TrainingPeriod { 本周, 今日, 本月, 未来七天 }
internal sealed record TrainingDay(int Count, double Mean);
internal sealed record TrainingProgress((Game Game, double Value)[] Samples,
    Dictionary<DateTime, TrainingDay> Days, int Streak, int Longest, int DayStreak, int LongestDays);

internal static class Training
{
    internal static bool HasSevenDays(Goals goals, PracticePlan plan) =>
        goals.Active.Any(p => p.SameScope(plan with { Period = TrainingPeriod.未来七天 }) && p.Until > plan.Started);

    internal static Goals Adopt(Archive archive, Profile profile, PracticePlan plan)
    {
        var current = archive.Training(profile.Key);
        var next = current.Adopt(plan with { Period = TrainingPeriod.未来七天, Stopped = null });
        archive.Write(profile, goals: next);
        return next;
    }

    internal static TrainingProgress Progress(PracticePlan plan, IEnumerable<Game> games, DateTime through)
    {
        var samples = plan.SamplesIn(games, through).OrderBy(s => s.Game.At).ThenBy(s => s.Game.Id).ToArray();
        var days = samples.GroupBy(s => s.Game.At.Date)
            .ToDictionary(g => g.Key, g => new TrainingDay(g.Count(), g.Average(s => s.Value)));
        int streak = 0, longest = 0;
        foreach (var (_,value) in samples)
        {
            streak = plan.Meets(value) ? streak + 1 : 0;
            longest = Math.Max(longest, streak);
        }
        int dayStreak = 0, longestDays = 0;
        var end = plan.Until;
        for (var date = plan.Started.Date; date < end && date <= through.Date; date = date.AddDays(1))
        {
            dayStreak = days.TryGetValue(date, out var day) && plan.Meets(day.Mean) ? dayStreak + 1 : 0;
            longestDays = Math.Max(longestDays, dayStreak);
        }
        return new(samples, days, streak, longest, dayStreak, longestDays);
    }

    internal static void Show(FormMain owner, Archive archive, Profile profile, ArchiveData data)
    {
        using var dialog = Review.Dialog("联盟视界 · 私人教练", owner.NightMode);
        League.Controls.ThemeDrawing.Caption(dialog,owner.NightMode);
        var screen = Screen.FromControl(owner).WorkingArea;
        var size = owner.LogicalToDeviceUnits(new Size(950, 635));
        var minimum = owner.LogicalToDeviceUnits(new Size(810, 565));
        dialog.MinimumSize = new(Math.Min(minimum.Width, screen.Width), Math.Min(minimum.Height, screen.Height));
        dialog.ClientSize = new(Math.Min(size.Width, screen.Width - 28), Math.Min(size.Height, screen.Height - 60));
        var panel = new TrainingPanel(archive,profile,data,owner.NightMode);
        panel.ReviewRequested += (game, plan) =>
            Review.Show(owner,game,data.Games,owner.Live(profile),archive,profile,dialog,plan);
        dialog.Controls.Add(panel);
        dialog.ShowDialog(owner);
    }
}
