using League.Models;

namespace League.Insights;

internal sealed record PracticePlan(int Queue, string Role, int HeroId, DateTime Started, CoachStat Stat,
    double Baseline, double Target, int Samples, TrainingPeriod Period = TrainingPeriod.本周, DateTime? Stopped = null)
{
    internal DateTime Until
    {
        get
        {
            var end = Period switch
            {
                TrainingPeriod.今日 => Started.Date.AddDays(1),
                TrainingPeriod.本月 => new DateTime(Started.Year, Started.Month, 1).AddMonths(1),
                TrainingPeriod.未来七天 => Started.AddDays(7),
                _ => Started.Date.AddDays(7 - ((int)Started.DayOfWeek + 6) % 7)
            };
            return Stopped is DateTime stop && stop < end ? stop : end;
        }
    }
    internal bool SameScope(PracticePlan other) => (Queue, Role, HeroId, Stat, Period) ==
        (other.Queue, other.Role, other.HeroId, other.Stat, other.Period);
    private bool Lower => Stat == CoachStat.每30分钟死亡;
    internal bool Meets(double value) => Lower ? value <= Target : value >= Target;
    internal string Format(double value) => Stat == CoachStat.参团率 ? $"{value:P1}" : $"{value:0.##}";
    internal string Objective => $"{Stat}  {(Lower ? "≤" : "≥")} {Format(Target)}";
    internal string Practice => new CoachMetric(Stat,Baseline,Samples,null,0).Practice;

    internal static PracticePlan? Create(CoachGroup group, int hero, DateTime now, CoachStat? stat = null)
    {
        var metric = stat == null ? Coach.Focus(group) : group.Metrics.FirstOrDefault(m => m.Stat == stat);
        if (group.Role is "" or "未知" || group.Queue <= 0 || metric is not { Samples: >= 2 }) return null;
        return new(group.Queue,group.Role,hero,now,metric.Stat,metric.Mean,Goal(metric.Stat,metric.Mean),metric.Samples);
    }

    private static double Goal(CoachStat stat, double mean)
    {
        var target = stat switch
        {
            CoachStat.每30分钟死亡 => Math.Max(0,mean - .5),
            CoachStat.参团率 => Math.Min(1,mean + .03),
            CoachStat.分均视野分 => mean + .05,
            _ => mean + .2
        };
        return Math.Round(target, stat == CoachStat.参团率 ? 3 : 2);
    }

    internal PracticePlan? Next(IEnumerable<Game> games, DateTime now)
    {
        var (count,mean) = Track(games,now);
        if (count < 3 || mean is not double value) return null;
        return this with { Started=now, Stopped=null, Baseline=value, Samples=count, Target=Goal(Stat,value) };
    }

    internal (int Count,double? Mean) Track(IEnumerable<Game> games, DateTime now)
    {
        var values = SamplesIn(games, now).Select(s => s.Value).ToArray();
        return (values.Length, values.Length > 0 ? values.Average() : null);
    }

    internal IEnumerable<(Game Game, double Value)> SamplesIn(IEnumerable<Game> games, DateTime now)
    {
        var end = Until;
        foreach (var g in games.Where(g => g.Queue == Queue && g.Role == Role && (HeroId == 0 || g.ChampionId == HeroId)
            && g.Id > 0 && g.Seconds is >= 300 and <= 21600 && g.At >= Started && g.At < end && g.At <= now)
            .DistinctBy(g => g.Id))
            if (Coach.Read(Stat,g) is double value) yield return (g,value);
    }

    internal string Describe(IReadOnlyList<Game> games, DateTime now)
    {
        var hero = HeroId == 0 ? "全部英雄" : games.FirstOrDefault(g => g.ChampionId == HeroId)?.Hero ?? $"#{HeroId}";
        var (count,mean) = Track(games,now);
        var outcome = count < 3 ? "满 3 场评估" : (Lower ? mean <= Target : mean >= Target) ? "达标" :
            Samples == 0 ? "未达标" : (Lower ? mean < Baseline : mean > Baseline) ? "已改善" : "尚未改善";
        if (now >= Until) outcome = "已结束 · " + (count < 3 ? "样本不足" : outcome);
        return $"{Period} · {GameMod.GetModeName(Queue)} · {Role} · {hero}    {Objective}    {count} 场 · {outcome}\n" +
            $"{Started:MM.dd HH:mm} 至 {Until:MM.dd HH:mm}    基线 {(Samples > 0 ? Format(Baseline) : "—")}（{Samples} 场）    跟踪均值 {(mean is double v ? Format(v) : "—")}";
    }
}
