namespace League.Insights;

internal sealed record Goals(int Games = 10, double Deaths = 5, double Farm = 7, int Participation = 55,
    DateTime? Season = null, HashSet<long>? Favorites = null, PracticePlan[]? Plans = null,
    bool CompactAnalysis = false, PracticePlan[]? ArchivedPlans = null)
{
    [Newtonsoft.Json.JsonIgnore]
    public PracticePlan[] Active => Plans ?? [];
    [Newtonsoft.Json.JsonIgnore]
    public PracticePlan[] History => ArchivedPlans ?? [];
    public Goals ArchivePlan(PracticePlan plan, DateTime at)
    {
        if (!Active.Contains(plan)) return this;
        var closed = plan with { Stopped = at < plan.Started ? plan.Started : at };
        return this with
        {
            Plans = Active.Where(p => p != plan).ToArray(),
            ArchivedPlans = [closed, .. History]
        };
    }

    public Goals Adopt(PracticePlan plan)
    {
        var updated = this;
        foreach (var prior in Active.Where(p => p.SameScope(plan) && p.Started != plan.Started))
            updated = updated.ArchivePlan(prior, plan.Started);
        return updated with { Plans = [plan, .. updated.Active.Where(p => !p.SameScope(plan))] };
    }
    public bool Starred(long id) => Favorites?.Contains(id) == true;

    public Goals Toggle(long id)
    {
        var stars = new HashSet<long>(Favorites ?? []);
        if (!stars.Add(id)) stars.Remove(id);
        return this with { Favorites = stars };
    }
}

internal record ProgressLine(string Name, string Value, double Percent, string Target);
internal sealed record TrainingLine(string Name, double? Current, double? Previous, int Samples, int PriorSamples,
    double Goal, bool Lower = false, string Unit = "")
{
    public bool? Improved => Current == null || Previous == null ? null : Lower ? Current < Previous : Current > Previous;
    public string Value => Current == null ? "—" : $"{Current:0.#}{Unit}";
    public string Target => $"目标 {(Lower ? "≤" : "≥")} {Goal:0.#}{Unit}";
    public string Status => Current == null ? "暂无数据" : (Lower ? Current <= Goal : Current >= Goal) ? "已达标" : "未达标";
    public string Change => Improved == null ? "暂无可比数据" : Current == Previous ? "持平" :
        $"{(Improved == true ? "改善" : "回落")}  {Current - Previous:+0.0;-0.0;0}{(Unit == "%" ? " 个百分点" : Unit)}";
    public string Sample => $"有效样本  {Samples} / {PriorSamples} 场";
}

internal record GrowthReport(string Title, DateTime Start, DateTime End, Game[] Games)
{
    public int Wins => Games.Count(g => g.Win);
    public string Result => Games.Length == 0 ? "暂无对局" :
        $"{Wins} 胜  {Games.Length - Wins} 负   ·   {Wins * 100d / Games.Length:F0}%   ·   {Games.Sum(g => (long)g.Seconds)/3600d:F1} 小时";
    public string Detail => Games.Length == 0 ? "此时段没有本地记录" :
        $"KDA  {Games.Average(g => g.Kda):F1}     场均死亡  {Games.Average(g => g.Deaths):F1}     " +
        $"最高连胜  {Run(true)}     最高连败  {Run(false)}     MVP  {Games.Count(g => g.Mvp)}";
    public int Run(bool wins)
    {
        int longest = 0, current = 0;
        foreach (var g in Games) longest = Math.Max(longest, current = g.Win == wins ? current + 1 : 0);
        return longest;
    }
}

internal static class Growth
{
    // Compare Monday through the same weekday. No missing metric contributes a synthetic zero.
    internal static TrainingLine[] Training(IEnumerable<Game> games, DateTime through, Goals goals)
    {
        var monday = through.Date.AddDays(-((int)through.DayOfWeek + 6) % 7);
        Game[] Week(int offset) => games.Where(g => g.At.Date >= monday.AddDays(offset) &&
            g.At.Date <= through.Date.AddDays(offset)).ToArray();
        var current = Week(0);
        var previous = Week(-7);
        TrainingLine Metric(string name, Func<Game, double?> value, double target, bool lower = false, string unit = "") =>
            new(name, current.Average(value), previous.Average(value), current.Count(g => value(g) != null),
                previous.Count(g => value(g) != null), target, lower, unit);
        return [
            new("完成对局", current.Length, previous.Length, current.Length, previous.Length, goals.Games, Unit: " 场"),
            Metric("场均死亡", g => g.Deaths, goals.Deaths, true),
            Metric("分均补刀", g => g.CsMin, goals.Farm),
            Metric("场均参团", g => g.Participation * 100, goals.Participation, unit: "%")
        ];
    }

    internal static GrowthReport Period(IEnumerable<Game> games, DateTime date, int period, DateTime? season)
    {
        DateTime day = date.Date, year = new(day.Year, 1, 1);
        var (title, start) = period switch
        {
            0 => ("今日", day),
            1 => ("本周", day.AddDays(-((int)day.DayOfWeek + 6) % 7)),
            2 => ("本月", new DateTime(day.Year,day.Month,1)),
            3 => ("赛季", season?.Date ?? year),
            _ => ("年度", year)
        };
        return new(title, start, day, games.Where(g => g.At.Date >= start && g.At.Date <= day)
            .OrderByDescending(g => g.At).ToArray());
    }

    internal static ProgressLine[] Progress(Game[] week, Goals goals)
    {
        ProgressLine Line(string name, double? value, double limit, string unit = "", bool lower = false)
        {
            var fraction = value == null ? 0 : lower ? limit / Math.Max(.01,value.Value) : value.Value / Math.Max(.01,limit);
            return new(name, value.HasValue ? $"{value:0.#}{unit}" : "—", Math.Clamp(fraction * 100,0,100),
                $"{(lower ? "≤" : "≥")} {limit:0.#}{unit}");
        }
        return [Line("完成对局",week.Length,goals.Games," 场"), Line("场均死亡",week.Average(g => (double?)g.Deaths),goals.Deaths,"",true),
            Line("分均补刀",week.Average(g => g.CsMin),goals.Farm),Line("场均参团",week.Average(g => g.Participation)*100,goals.Participation,"%")];
    }

    internal static IEnumerable<string> Efficiency(GrowthReport report) =>
        report.Games.Where(g => g.Queue is 420 or 440).GroupBy(g => g.Role)
            .OrderByDescending(group => group.Count()).Select(group =>
            $"{group.Key}    {group.Count()} 场    {group.Average(g => g.Win ? 1d : 0):P0}    净胜 {(group.Count(g => g.Win)*2-group.Count()):+0;-0;0} 场");

    internal static IEnumerable<string> Changes(IEnumerable<RankPoint> ranks)
    {
        RankPoint? previous = null;
        foreach (var row in ranks.OrderBy(r => r.At).GroupBy(r => r.At.Date))
        {
            var first = previous ?? row.First();
            var last = row.Last();
            var changes = new List<string>();
            foreach (var item in row)
            {
                if (previous != null && previous.Label.Split('·')[0] != item.Label.Split('·')[0])
                    changes.Add((item.Points > previous.Points ? "晋级 " : "降级 ") + item.Label.Split('·')[0].Trim());
                previous = item;
            }
            yield return $"{row.Key:yyyy.MM.dd}     {last.Label}     {(last.Points-first.Points):+0;-0;0} 分    {string.Join("  /  ",changes)}";
        }
    }
}
