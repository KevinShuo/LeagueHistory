namespace League.Insights;

// The replay sees only completed personal performances. It has no access to the
// tested match's lineup, end-of-game stats, modern mastery or current goals.
internal sealed record DraftObservation(long Id, int Hero, DateTime At, int Seconds, bool Win, int Rating, string Patch)
{
    internal long End => At.Ticks + Seconds * TimeSpan.TicksPerSecond;
    internal static DraftObservation From(Game g) => new(g.Id,g.ChampionId,g.At,g.Seconds,g.Win,Scouting.Single(g),g.Patch);
}

internal readonly record struct DraftForm(int Games, double Performance, int VersionGames, int VersionWins)
{
    internal int Experience => Math.Min(Games,10);
    internal double Score(int experience, int performance) => Experience * experience + Performance * performance;

    // Shared between the live ranker and every walk-forward step. Newest first.
    internal static DraftForm Read(IEnumerable<DraftObservation> rows, string? patch)
    {
        int n = 0, wins = 0, quality = 0, count = 0, sameWins = 0;
        foreach (var row in rows.Take(20))
        {
            n++;
            quality += row.Rating - 50;
            if (row.Win) wins++;
            if (string.IsNullOrWhiteSpace(patch) || row.Patch != patch) continue;
            count++;
            if (row.Win) sameWins++;
        }
        double form = (quality / 4d + 24 * (wins - n * .5)) / (n + 6);
        if (count >= 3) form += 4 * (sameWins - count * .5) / (count + 6);
        return new(n,form,count,sameWins);
    }
}

internal sealed record DraftTrial(long Id, DateTime At, long End, int History, int Actual, bool Win,
    int First, int Baseline, bool TopThree, int Experience, int Performance, DraftForm? Prior)
{
    internal bool Matched => First == Actual;
}

internal readonly record struct DraftCalibration(int High, int HighWins, int Low, int LowWins)
{
    internal bool Ready => High >= 5 && Low >= 5 && High + Low >= 20;
    internal int Weight => !Ready ? 5 : 5 + Math.Clamp((int)Math.Round(10 *
        ((HighWins + 3d) / (High + 6) - (LowWins + 3d) / (Low + 6))), -2, 2);
    internal string Summary(string label) =>
        $"{label}    高组 {HighWins}/{High} 胜    低组 {LowWins}/{Low} 胜    权重 5 → {Weight}" + (Ready ? "" : "（样本少）");

    internal static DraftCalibration Learn(List<DraftTrial> trials, long cutoff, Func<DraftForm,bool> high)
    {
        int a = 0, b = 0, aw = 0, bw = 0;
        foreach (var trial in trials)
        {
            if (trial.End >= cutoff || trial.Prior is not { } prior) continue;
            if (high(prior)) { a++; if (trial.Win) aw++; }
            else { b++; if (trial.Win) bw++; }
        }
        return new(a,aw,b,bw);
    }
}

internal sealed record DraftBacktest(DraftTrial[] Trials, DraftCalibration Experience, DraftCalibration Performance)
{
    // Audit only decisions whose ordering actually changed after learning from earlier games.
    internal string Audit
    {
        get
        {
            var changed = Trials.Where(t => t.First != t.Baseline).ToArray();
            if (changed.Length == 0) return "自适应尚未改变首选。仅用开局前已结束的历史记录校准。";
            var newPick = changed.Count(t => t.Matched);
            var oldPick = changed.Count(t => t.Baseline == t.Actual);
            return $"首选变化 {changed.Length} 局    实选与自适应一致 {newPick} 局    与稳健一致 {oldPick} 局    两者都未选 {changed.Length-newPick-oldPick} 局";
        }
    }

    internal static DraftBacktest Run(DraftObservation[] samples)
    {
        var valid = samples.Where(g => g.At != default && g.Seconds is >= 300 and <= 21600)
            .OrderByDescending(g => g.At).ThenByDescending(g => g.Id).ToArray();
        var trials = new List<DraftTrial>();
        DraftCalibration Experience(long time) => DraftCalibration.Learn(trials,time,x => x.Games >= 5);
        DraftCalibration Performance(long time) => DraftCalibration.Learn(trials,time,x => x.Performance > 0);
        foreach (var target in valid.Reverse())
        {
            var prior = valid.Where(g => g.End < target.At.Ticks).ToArray();
            var candidates = prior.GroupBy(g => g.Hero).OrderBy(group => group.Key).ToArray();
            if (candidates.Length < 2) continue;
            int experience = Experience(target.At.Ticks).Weight;
            int performance = Performance(target.At.Ticks).Weight;
            var forms = candidates.ToDictionary(group => group.Key,group => DraftForm.Read(group,prior[0].Patch));
            var top = forms.OrderByDescending(x => x.Value.Score(experience,performance)).Take(3).Select(x => x.Key).ToArray();
            int baseline = forms.MaxBy(x => x.Value.Score(5,5)).Key;
            trials.Add(new(target.Id,target.At,target.End,prior.Length,target.Hero,target.Win,
                top[0],baseline,top.Contains(target.Hero),experience,performance,
                forms.TryGetValue(target.Hero,out var actual) ? actual : null));
        }
        return new(trials.ToArray(),Experience(long.MaxValue),Performance(long.MaxValue));
    }

    internal string Summary
    {
        get
        {
            int n = Trials.Length;
            if (n == 0) return "暂无可回测的记录。请选择明确分路，至少需要两名有历史样本的候选英雄。";
            int same = Trials.Count(t => t.Matched), wins = Trials.Count(t => t.Matched && t.Win);
            return $"回测 {n} 局    稳健首选与实选一致 {Trials.Count(t => t.Baseline == t.Actual)}/{n}    " +
                $"自适应首选一致 {same}/{n}（{wins} 胜 {same-wins} 负）    前三包含实选 {Trials.Count(t => t.TopThree)}/{n}";
        }
    }
}
