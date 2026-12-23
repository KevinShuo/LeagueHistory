namespace League.Insights;

internal sealed record HeroRoute(int[] Items, HeroOrder[] Orders)
{
    internal string Path => string.Join(" → ", Items.Select(id =>
        FormMain.Globals.resLoading?.GetItemById(id)?.Name ?? $"#{id}"));

    // Undo only the immediately preceding matching transaction. If attribution is
    // ambiguous, the original events remain reviewable but no route is inferred.
    internal static int[] Purchases(HeroOrder order)
    {
        var trades = new List<Moment>();
        foreach (var e in order.Events)
        {
            if (e.Item is not > 0) return [];
            if (e.Caption is "购买" or "卖出") trades.Add(e);
            else if (e.Caption == "撤销交易" && trades.Count > 0 && trades[^1].Item == e.Item)
                trades.RemoveAt(trades.Count-1);
            else return [];
        }
        return trades.Where(e => e.Caption == "购买").Take(3).Select(e => e.Item!.Value).ToArray();
    }

    internal static HeroRoute[] Group(HeroOrder[] orders) => orders.Select(o => (Order:o, Items:Purchases(o)))
        .Where(x => x.Items.Length == 3)
        .GroupBy(x => (x.Order.Match.Role, x.Items[0], x.Items[1], x.Items[2]))
        .Select(g => new HeroRoute(g.First().Items, g.Select(x => x.Order).ToArray()))
        .OrderByDescending(g => g.Orders.Length).ToArray();
}

internal sealed record HeroComparison(HeroSample Sample, string Reference, int Count, int Wins)
{
    internal double? Difference => Sample.Count >= 5 && Count >= 5 ? Sample.Rate - Wins*100d/Count : null;
    internal string Describe()
    {
        var leads = Sample.Games.Where(g => g.Seconds >= 900 && g.GoldDiffAt15 is double d && double.IsFinite(d))
            .Select(g => g.GoldDiffAt15!.Value).ToArray();
        string gold = leads.Length == 0 ? "—" : $"{leads.Average():+0;-0;0}（{leads.Length} 场）";
        string contrast = Difference is double delta
            ? $"胜率差 {delta:+0.#;-0.#;0} 个百分点" : "对照不足（两组各需 5 场）";
        return $"{Sample.Name}    {Sample.Evidence}    ·    15 分钟平均经济差 {gold}\r\n" +
            $"{Reference}    {Count} 场 {Wins} 胜    ·    {contrast}";
    }
}

internal sealed partial record HeroStats
{
    internal static bool KnownLane(string lane) => lane is "上路" or "打野" or "中路" or "下路" or "辅助";

    // Each input partition is exclusive within a lane. Never include an unknown
    // opponent or a missing keystone in the baseline.
    internal static IEnumerable<HeroComparison> Compare(HeroSample[] samples, string reference)
    {
        var totals = samples.GroupBy(s => s.Games[0].Role)
            .ToDictionary(g => g.Key, g => (Count:g.Sum(s => s.Count), Wins:g.Sum(s => s.Wins)));
        foreach (var sample in samples)
        {
            var lane = sample.Games[0].Role;
            var total = totals[lane];
            yield return KnownLane(lane)
                ? new(sample,reference,total.Count-sample.Count,total.Wins-sample.Wins)
                : new(sample,"分路未知",0,0);
        }
    }

    internal IEnumerable<HeroComparison> Versions()
    {
        foreach (var lane in Lanes)
        {
            var patches = lane.Games.Where(g => !string.IsNullOrWhiteSpace(g.Patch)).GroupBy(g => g.Patch)
                .Select(g => new HeroSample($"{g.Key} · {lane.Name}",g.ToArray())).ToArray();
            for (int i = patches.Length-1; i >= 0; i--)
            {
                var previous = i > 0 && KnownLane(lane.Name) ? patches[i-1] : null;
                yield return new(patches[i],previous == null ? "无同分路前版" : $"上一记录版本 {previous.Name}",
                    previous?.Count ?? 0,previous?.Wins ?? 0);
            }
        }
    }

    internal HeroSample[] Times() => [
        ..Matches.Where(g => g.At != default).GroupBy(g => g.At.Hour/6).OrderBy(g => g.Key)
            .Select(g => new HeroSample($"开局 {g.Key*6:00}–{g.Key*6+5:00} 时",g.ToArray())),
        ..Matches.Where(g => g.Seconds is >= 300 and <= 21600)
            .GroupBy(g => g.Seconds switch { <1200 => 0, <1800 => 1, _ => 2 }).OrderBy(g => g.Key)
            .Select(g => new HeroSample(g.Key switch { 0 => "不足 20 分钟", 1 => "20 至不足 30 分钟", _ => "30 分钟以上" },g.ToArray()))
    ];

    internal IEnumerable<HeroSample> Cycles()
    {
        if (Matches.Length == 0) yield break;
        var blocks = Growth.Where(s => s.Count == 10).OrderBy(s => s.Wins).ToArray();
        if (blocks.Length >= 2 && blocks[0].Wins < blocks[^1].Wins)
        {
            yield return blocks[^1] with { Name = "较强期 · 第 " + blocks[^1].Name + " 场" };
            yield return blocks[0] with { Name = "较弱期 · 第 " + blocks[0].Name + " 场" };
        }
        HeroSample? wins = null, losses = null;
        int start = 0;
        for (int end = 1; end <= Matches.Length; end++)
        {
            bool win = Matches[start].Win;
            if (end < Matches.Length && win == Matches[end].Win) continue;
            string label = end-start == 1 ? $"第 {end} 场{(win ? "胜" : "负")}" :
                $"{end-start} 连{(win ? "胜" : "败")} · 第 {start+1}–{end} 场";
            var run = new HeroSample(label,Matches[start..end]);
            if (end == Matches.Length) yield return run with { Name = "当前 " + run.Name };
            if (win && run.Count >= (wins?.Count ?? 0)) wins = run;
            if (!win && run.Count >= (losses?.Count ?? 0)) losses = run;
            start = end;
        }
        if (wins is { Count: >= 2 }) yield return wins with { Name = "最长 " + wins.Name };
        if (losses is { Count: >= 2 }) yield return losses with { Name = "最长 " + losses.Name };
    }
}
