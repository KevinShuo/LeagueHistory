namespace League.Insights;

internal sealed record TimelineClip(Moment Event, int? Start = null, int? End = null, int? GoldChange = null)
{
    internal int? NetKills => Event.Kills - Event.Losses;
    internal string Economics => GoldChange is int change
        ? $"{Timeline.Clock(Start!.Value)} – {Timeline.Clock(End!.Value)}    团队经济差变化 {Timeline.Signed(change)}"
        : "缺少前后连续团队采样，经济变化未知";
    public override string ToString() => $"{Timeline.Clock(Event.Time)}    " + (Event.Kind == MomentKind.团战
        ? $"我方 {Event.Kills} 杀 {Event.Losses} 死    净击杀 {Timeline.Signed(NetKills)}"
        : Event.Caption);
}

internal sealed record LaneSample(int Minute, int? Current, int? Mean, int Count);

internal static class TimelineStudy
{
    // Strictly bracket each action. Reject gaps and incomplete team totals, even
    // when endpoint values happen to be present on both sides.
    private static IEnumerable<TimelineClip> Intervals(Timeline data, MomentKind kind)
    {
        var frames = data.Frames.OrderBy(f => f.Time).ToArray();
        int i = 0;
        foreach (var moment in data.Events.Where(e => e.Kind == kind).OrderBy(e => e.Time))
        {
            int end = moment.End ?? moment.Time;
            while (i < frames.Length && frames[i].Time < moment.Time) i++;
            int j = i;
            while (j < frames.Length && frames[j].Time <= end) j++;
            bool valid = i > 0 && j < frames.Length && end >= moment.Time && end - moment.Time <= 40;
            for (int k = i; valid && k <= j; k++)
                valid = frames[k].Time - frames[k-1].Time is > 0 and <= 90 &&
                    frames[k-1].TeamLead.HasValue && frames[k].TeamLead.HasValue;
            yield return valid ? new(moment,frames[i-1].Time,frames[j].Time,frames[j].TeamLead - frames[i-1].TeamLead)
                : new(moment);
        }
    }

    internal static IEnumerable<TimelineClip> Fights(Timeline data) => Intervals(data, MomentKind.团战);
    internal static IEnumerable<TimelineClip> Deaths(Timeline data) => Intervals(data, MomentKind.死亡);
    internal static IEnumerable<TimelineClip> Candidates(Timeline data) =>
        Deaths(data).Where(x => x.GoldChange <= -1000);

    internal static LaneSample[] Compare(Game current, Timeline? data, IReadOnlyList<Game> games,
        IReadOnlyDictionary<long,Timeline> cache)
    {
        var history = ReviewReport.History(current,games).Where(g => current.Role is not ("" or "未知") &&
                g.Role == current.Role && cache.TryGetValue(g.Id, out var t) && t.Matches(g))
            .Select(g => cache[g.Id]).ToArray();
        var result = new List<LaneSample>();
        for (int minute = 0; minute <= current.Seconds / 60; minute++)
        {
            var values = history.Where(t => minute * 60 <= t.Duration)
                .Select(t => t.Lane(minute)?.GoldLead).OfType<int>().ToArray();
            result.Add(new(minute, data?.Lane(minute)?.GoldLead,
                values.Length == 0 ? null : (int)Math.Round(values.Average()),values.Length));
        }
        return result.ToArray();
    }
}
