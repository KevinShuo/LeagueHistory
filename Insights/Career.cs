namespace League.Insights;

internal sealed record SeasonMark(DateTime Start, string Name);
internal sealed record CareerSeason(string Name, DateTime Start, DateTime End, Game[] Games, RankPoint[] Peaks)
{
    public string Dates => $"{Start:yyyy.MM.dd} – {End:yyyy.MM.dd}";
    public string Peak => string.Join("    ", Peaks.Select(p => p.Label).DefaultIfEmpty("暂无段位快照"));
    public string Summary => new GrowthReport(Name, Start, End, Games).Result;
    public string Detail => Games.Length == 0 ? "无对局" :
        $"KDA {Games.Average(g => g.Kda):F2}    常用 {Games.GroupBy(g => g.ChampionId).MaxBy(a => a.Count())!.First().Hero}";
    public string ChampionStats => Games.Length == 0 ? "无对局" :
        $"KDA {Games.Average(g => g.Kda):F2}    参团 {Games.Average(g => g.Participation)?.ToString("P0") ?? "—"}    " +
        $"分均补刀 {Games.Average(g => g.CsMin)?.ToString("F1") ?? "—"}";
}

internal sealed record CareerHero(int Id, string Name, Game[] Games)
{
    public override string ToString() => $"{Name}   ·   {Games.Length} 场";
}

internal sealed record PersonalBest(string Name, string Value, Game Match)
{
    public string Detail => $"{Match.Hero}    {Match.At:yyyy.MM.dd}    ›";
}

internal sealed record CareerBadge(string Name, string Rule, int Value, int Target)
{
    public bool Unlocked => Value >= Target;
    public string State => Unlocked ? "已达成" : $"{Value} / {Target}";
    public double Percent => Math.Min(100, Value * 100d / Target);
}

internal sealed record CareerDay(DateTime Date, Game[] Games);

internal static class Career
{
    // The archive does not carry reliable official season IDs. Cut only at user-defined local dates.
    internal static CareerSeason[] Seasons(IEnumerable<Game> games, IEnumerable<RankPoint> ranks,
        IEnumerable<SeasonMark> marks, DateTime through)
    {
        var last = through.Date;
        var matches = games.Where(g => g.At.Date <= last).OrderByDescending(g => g.At).ToArray();
        var snapshots = ranks.Where(r => r.At.Date <= last).ToArray();
        var dates = matches.Select(g => g.At.Date).Concat(snapshots.Select(r => r.At.Date)).ToArray();
        var starts = marks.Where(s => s.Start.Date <= last).DistinctBy(s => s.Start.Date).OrderBy(s => s.Start).ToList();
        bool years = starts.Count == 0;
        if (years)
            starts.AddRange(dates.Select(d => d.Year).Distinct().Order().Select(y => new SeasonMark(new(y, 1, 1), $"{y} 自然年")));
        else if (dates.Length > 0 && dates.Min() < starts[0].Start.Date)
            starts.Insert(0, new(dates.Min(), "更早的记录"));

        var result = new List<CareerSeason>();
        for (int i = starts.Count - 1; i >= 0; i--)
        {
            var start = starts[i].Start.Date;
            var end = years && start.Year < last.Year ? new DateTime(start.Year, 12, 31) :
                i == starts.Count - 1 ? last : starts[i + 1].Start.Date.AddDays(-1);
            bool Contains(DateTime at) => at.Date >= start && at.Date <= end;
            var peaks = snapshots.Where(p => Contains(p.At)).GroupBy(p => p.Queue).OrderBy(q => q.Key)
                .Select(q => q.MaxBy(p => p.Points)!).ToArray();
            result.Add(new(starts[i].Name, start, end, matches.Where(g => Contains(g.At)).ToArray(), peaks));
        }
        return result.ToArray();
    }

    internal static CareerHero[] Heroes(IEnumerable<Game> games) =>
        games.Where(g => g.ChampionId > 0).OrderByDescending(g => g.At).GroupBy(g => g.ChampionId)
            .OrderByDescending(group => group.Count()).Select(group => new CareerHero(group.Key, group.First().Hero, group.ToArray())).ToArray();

    internal static PersonalBest[] Records(IReadOnlyList<Game> games)
    {
        List<PersonalBest> best = [];
        void Add(string title, Func<Game, double?> select, string format = "0")
        {
            if (games.MaxBy(select) is Game game && select(game) is double value)
                best.Add(new(title, value.ToString(format), game));
        }
        Add("单场最多击杀", g => g.Kills);
        Add("单场最多助攻", g => g.Assists);
        Add("最高英雄伤害", g => g.ChampionDamage, "N0");
        Add("最高 KDA", g => g.Kda, "0.00");
        Add("最高参团率", g => g.Participation, "P1");
        Add("最高输出占比", g => g.DamageShare, "P1");
        Add("最高分均补刀", g => g.CsMin, "0.0");
        Add("最高分均经济", g => g.GoldMin);
        Add("最高分均视野", g => g.VisionMin, "0.00");
        Add("最长对局", g => g.Seconds / 60d, "0.0 分钟");
        return best.ToArray();
    }

    internal static CareerBadge[] Badges(IEnumerable<Game> games)
    {
        var ordered = games.OrderBy(g => g.At).ToArray();
        var report = new GrowthReport("", default, default, ordered);
        var champions = ordered.Where(g => g.ChampionId > 0).GroupBy(g => g.ChampionId).ToArray();
        List<CareerBadge> badges = [
            new("三连胜", "连续赢下 3 场", report.Run(true), 3),
            new("全身而退", "零死亡获胜 5 场", ordered.Count(g => g.Win && g.Deaths == 0), 5),
            new("助攻好手", "单局 20 次助攻", ordered.Select(g => g.Assists).DefaultIfEmpty().Max(), 20),
            new("百战历练", "累计完成 100 场", ordered.Length, 100),
            new("胜方之星", "累计 10 次本地 MVP", ordered.Count(g => g.Mvp), 10)
        ];
        if (champions.Length > 0)
        {
            badges.Add(new("英雄池", "使用 10 位不同英雄", champions.Length, 10));
            badges.Add(new("单英雄百场", "同一英雄累计 100 场", champions.Max(c => c.Count()), 100));
        }
        if (ordered.Any(g => g.PentaKills != null))
            badges.Add(new("五杀", "取得至少 1 次五杀", ordered.Sum(g => g.PentaKills ?? 0), 1));
        return badges.ToArray();
    }

    internal static CareerDay[] Month(IEnumerable<Game> games, DateTime month)
    {
        var first = new DateTime(month.Year, month.Month, 1);
        var monday = first.AddDays(-((int)first.DayOfWeek + 6) % 7);
        var lookup = games.Where(g => g.At.Year == month.Year && g.At.Month == month.Month)
            .OrderByDescending(g => g.At).ToLookup(g => g.At.Date);
        return Enumerable.Range(0, 42).Select(i => monday.AddDays(i))
            .Select(date => new CareerDay(date, lookup[date].ToArray())).ToArray();
    }
}
