namespace League.Insights;

internal sealed record HeroSample(string Name, Game[] Games)
{
    public int Count => Games.Length;
    public int Wins => Games.Count(g => g.Win);
    public double Kda => Games.Average(g => g.Kda);
    public double Rate => Wins * 100d / Count;
    public string Evidence => $"{Count} 场   {Wins} 胜 {Count-Wins} 负   " +
        (Count < 5 ? "样本少" : $"{Rate:F0}%") + $"    ·    KDA {Kda:F2}";
}

internal sealed record HeroOrder(Game Match, Moment[] Events);

internal sealed partial record HeroStats(Game[] Matches, PersonalBest[] Bests, HeroSample[] Growth,
    HeroSample[] Duels, HeroSample[] Partners, HeroSample[] Patches, HeroSample[] Lanes, HeroSample[] Runes)
{
    internal static IEnumerable<Game> Owned(Profile profile, IEnumerable<Game> games) => games
        .Where(g => g.Id > 0 && g.ChampionId > 0 && (!Game.Known(g.OwnerId) ||
            profile.Key.EndsWith("/" + g.OwnerId, StringComparison.Ordinal))).DistinctBy(g => g.Id);

    internal static HeroStats Analyze(Profile profile, IEnumerable<Game> history, int id, int queue, string? lane = null)
    {
        var games = Owned(profile, history).Where(g => g.ChampionId == id && g.Queue == queue &&
            (lane == null || lane == g.Role)).OrderBy(g => g.At).ThenBy(g => g.Id).ToArray();
        var bests = Career.Records(games).ToList();
        if (games.MaxBy(g => g.PentaKills) is { PentaKills: > 0 } penta)
            bests.Add(new("单场最多五杀", penta.PentaKills.ToString()!, penta));
        var growth = games.Chunk(10).Select((block, i) => new HeroSample($"{10*i+1}–{10*i+block.Length}", block)).ToArray();
        static HeroSample[] By(IEnumerable<Game> rows, Func<Game,string> key) =>
            rows.GroupBy(key).Select(g => new HeroSample(g.Key, g.ToArray()))
                .OrderByDescending(x => x.Count).ThenByDescending(x => x.Games[^1].At).ToArray();
        HeroSample[] Pairs(bool ally)
        {
            var pairs = games.SelectMany(game =>
            {
                var peers = game.Peers.Where(p => p.Ally == ally &&
                    (ally || (KnownLane(game.Role) && p.Role == game.Role))).ToArray();
                if (!ally && peers.Length != 1) peers = [];
                return peers.Where(p => p.ChampionId > 0).DistinctBy(p => p.ChampionId)
                    .Select(peer => (game,peer));
            });
            return pairs.GroupBy(pair => (pair.peer.ChampionId, pair.game.Role, AllyRole: pair.peer.Role))
                .Select(group =>
                {
                    string name = group.Last().peer.Hero;
                    if (string.IsNullOrWhiteSpace(name)) name = $"#{group.Key.ChampionId}";
                    string roles = ally ? $"{group.Key.Role} + {group.Key.AllyRole}" : group.Key.Role;
                    return new HeroSample($"{name}    ·    {roles}", group.Select(x => x.game).ToArray());
                }).OrderByDescending(x => x.Count >= 5).ThenByDescending(x => x.Rate)
                .ThenByDescending(x => x.Count).ToArray();
        }
        string Rune(Game game)
        {
            string? label = FormMain.Globals.resLoading?.GetRuneById(game.Keystone)?.name;
            return string.IsNullOrWhiteSpace(label) ? $"基石符文 #{game.Keystone}" : $"{label}  #{game.Keystone}";
        }
        return new(games, bests.ToArray(), growth, Pairs(false), Pairs(true),
            By(games.Where(g => !string.IsNullOrWhiteSpace(g.Patch)), g => g.Patch)
                .OrderByDescending(x => x.Games[^1].At).ToArray(),
            By(games, g => string.IsNullOrWhiteSpace(g.Role) ? "未知" : g.Role),
            By(games.Where(g => g.Keystone > 0), g => $"{Rune(g)} · {g.Role}"));
    }

    // A final inventory does not establish purchase order. Keep sales and reversals intact.
    internal HeroOrder[] Orders(Archive archive, Profile profile, CancellationToken token)
    {
        var rows = new List<HeroOrder>();
        foreach (var batch in Matches.Reverse().Chunk(40))
        {
            token.ThrowIfCancellationRequested();
            var lines = archive.ReadTimelines(profile,batch);
            foreach (var game in batch)
            {
                if (!lines.TryGetValue(game.Id,out var line)) continue;
                var events = line.Events.Where(e => e.Kind == MomentKind.出装).OrderBy(e => e.Time).ToArray();
                if (events.Any(e => e.Caption == "购买" && e.Item > 0)) rows.Add(new(game,events));
            }
        }
        return rows.ToArray();
    }
}
