namespace League.Insights;

internal static partial class SocialLab
{
    internal sealed record Pairing(Encounter[] Games)
    {
        private Encounter Latest => Games[0];
        internal int Wins => Games.Count(g => g.Game.Win);
        internal int Days => Games.Select(g => g.Game.At.Date).Distinct().Count();
        internal bool Recommend => Games.Length >= 5 && Days >= 2 && 2*Wins > Games.Length;
        internal string Name => $"{Latest.Game.Hero}（{Latest.Game.Role}） + {Latest.Peer.Hero}（{Latest.Peer.Role}）";
        public override string ToString() => $"{Name} · {Games.Length} 场 {Wins} 胜 · {Days} 天";

        internal static Pairing[] Find(List<Encounter> duos) => duos
            .Where(e => e.Duo && e.Game.At != default && e.Game.ChampionId > 0 && e.Peer.ChampionId > 0 &&
                e.Game.ChampionId != e.Peer.ChampionId &&
                HeroStats.KnownLane(e.Game.Role) && HeroStats.KnownLane(e.Peer.Role) && e.Game.Role != e.Peer.Role)
            .GroupBy(e => (e.Game.ChampionId,e.Game.Role,Partner:e.Peer.ChampionId,PartnerLane:e.Peer.Role))
            .Select(g => new Pairing(g.ToArray())).Where(p => p.Recommend)
            .OrderByDescending(p => p.Games.Length).ThenByDescending(p => p.Wins).ToArray();
    }

    internal sealed record DuoWindow(Game[] Games)
    {
        internal int Count => Games.Length;
        internal int Wins => Games.Count(g => g.Win);
        internal double Kda => Games.Average(g => g.Kda);
        internal string Summary => Count == 0 ? "暂无样本" :
            $"{Count} 场 {Wins} 胜 · {(Count < 5 ? "样本少" : $"{100d*Wins/Count:0}%")} · 我的 KDA {Kda:0.00}";
        internal string Change(DuoWindow prior)
        {
            if (Count < 5 || prior.Count < 5) return "两组各满 5 场后显示变化";
            double diff = 100d*Wins/Count - 100d*prior.Wins/prior.Count;
            return $"胜率 {diff:+0.#;-0.#;0} 个百分点 · 我的 KDA {Kda-prior.Kda:+0.00;-0.00;0.00}";
        }
    }

    internal sealed record Chemistry(DuoWindow Total,DuoWindow Recent,DuoWindow Prior,int LastMonth,int PreviousMonth)
    {
        internal static Chemistry Measure(Person person,DateTime through)
        {
            // Analyze orders encounters newest first, breaking time ties by game ID.
            var games = person.Duos.Select(e => e.Game).ToArray();
            var dated = games.Where(g => g.At != default && g.At <= through).ToArray();
            int Count(int start) => dated.Count(g =>
                (through.Date-g.At.Date).Days >= start && (through.Date-g.At.Date).Days < start+30);
            return new(new(games),new(dated.Take(5).ToArray()),new(dated.Skip(5).Take(5).ToArray()),Count(0),Count(30));
        }
    }

    internal static IEnumerable<string> Relationship(Person person,Report report)
    {
        if (person.History.Count == 0) yield break;
        var dates = person.History.Where(e => e.Game.At != default).Select(e => e.Game.At.Date).ToArray();
        if (dates.Length != 0)
            yield return $"首次相遇 {dates[^1]:yyyy-MM-dd} · 最近 {dates[0]:yyyy-MM-dd} · 共 {dates.Distinct().Count()} 天";
        if (person.Duos.Count == 0)
        {
            yield return "没有确认双排记录，普通同队与对手不参与默契分析。";
            yield break;
        }
        var study = Chemistry.Measure(person,report.Through);
        yield return $"双排默契 · 仅确认搭档 · {study.Total.Summary}";
        yield return $"截至档案 {report.Through:yyyy-MM-dd} · 近 30 天 {study.LastMonth} 场 · 前 30 天 {study.PreviousMonth} 场";
        yield return $"最近 5 场内    {study.Recent.Summary}";
        yield return $"此前 5 场内    {study.Prior.Summary}";
        yield return study.Recent.Change(study.Prior);
        yield return "";
        yield return "组合推荐 · 同英雄与分路搭配，至少 5 场、2 天且胜率过半";
        if (person.Suggestions.Length == 0) yield return "暂无符合条件的组合";
        foreach (var pair in person.Suggestions)
        {
            yield return pair.ToString();
            var hero = pair.Games[0].Game;
            var baseline = new DuoWindow(report.Solo.Where(g => g.ChampionId == hero.ChampionId && g.Role == hero.Role).ToArray());
            var paired = new DuoWindow(pair.Games.Select(g => g.Game).ToArray());
            yield return $"对比我同英雄同分路单排（{baseline.Count} 场） · {paired.Change(baseline)}";
        }
        yield return "以上仅为个人历史，不能证明搭档带来胜率提升。";
    }
}
