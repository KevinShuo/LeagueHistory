using League.Insights;
using League.Models;
using League.PrimaryElection;
using Newtonsoft.Json.Linq;

namespace League.ChampionSkin;

internal record Chroma(int Id, string Name);
internal record Outfit(int Id, string Name, bool Owned, string Art, List<Chroma> Colors)
{
    public bool Base => Id % 1000 == 0;
    public int Champion => Id / 1000;
}

internal record Hero(int Id, string Name, string Title, string Alias, bool Owned,
    int Level, long Points, Outfit Base, List<Outfit> Skins, List<Game> Games)
{
    public List<ChampionPosition> Lanes { get; } =
        ChampionPositionMapper.GetPositionsByChampionName(Name)
        .Union(ChampionPositionMapper.GetPositionsByChampionName(Title)).ToList();

    public string Mastery => Level == 0 && Points == 0 ? "暂无熟练度" : $"熟练度 {Level} 级   {Points:N0} 分";
    public string Performance => Games.Count == 0 ? "本地暂无对局" :
        $"{Games.Count} 场  {Games.Count(g => g.Win) / (double)Games.Count:P0} 胜率   KDA {(Games.Sum(g => g.Kills + g.Assists) / (double)Math.Max(1, Games.Sum(g => g.Deaths))):0.00}";
}

internal static class Inventory
{
    internal static int Number(JToken? token) => int.TryParse(token?.ToString(), out int n) ? n : 0;
    private static bool Owned(JObject item) => (item["ownership"] as JObject)?["owned"]?.ToString() == "True"
        && item["disabled"]?.ToString() != "True";

    internal static List<Outfit> Skins(int champion, JArray? array) =>
        (array ?? []).OfType<JObject>().Where(s => Number(s["id"]) / 1000 == champion && champion > 0 &&
            (s["championId"] == null || Number(s["championId"]) == champion))
        .Select(s => new Outfit(Number(s["id"]), s["name"]?.ToString() ?? $"#{s["id"]}",
            Owned(s), s["splashPath"]?.ToString() ?? "",
            (s["chromas"] as JArray ?? []).OfType<JObject>()
                .Where(c => Owned(c) && Number(c["id"]) / 1000 == champion && Number(c["id"]) % 1000 > 0)
                .Select(c => new Chroma(Number(c["id"]), c["name"]?.ToString() ?? $"#{c["id"]}"))
                .DistinctBy(c => c.Id).ToList()))
        .DistinctBy(s => s.Id).ToList();

    internal static List<Hero> Read(JArray champions, JArray mastery, IEnumerable<Game> games)
    {
        var matches = games.ToLookup(g => g.ChampionId);
        var scores = mastery.OfType<JObject>().ToLookup(m => Number(m["championId"]));
        var result = new List<Hero>();
        foreach (var row in champions.OfType<JObject>())
        {
            int id = Number(row["id"]);
            if (id is <= 0 or >= 60000) continue;
            var m = scores[id].FirstOrDefault();
            var skins = Skins(id, row["skins"] as JArray);
            result.Add(new(id, row["name"]?.ToString() ?? $"#{id}", row["title"]?.ToString() ?? "",
                row["alias"]?.ToString() ?? "", Owned(row), Number(m?["championLevel"]),
                long.TryParse(m?["championPoints"]?.ToString(), out long points) ? points : 0,
                skins.Find(s => s.Base) ?? new(id * 1000, "原画", Owned(row), row["baseSplashPath"]?.ToString() ?? "", []),
                skins.Where(s => !s.Base).ToList(), matches[id].OrderByDescending(g => g.At).ToList()));
        }
        return result.DistinctBy(h => h.Id).OrderBy(h => h.Name).ToList();
    }

    internal static async Task<long> Account(HttpClient http, string puuid, CancellationToken token)
    {
        var me = JObject.Parse(await http.GetStringAsync("/lol-summoner/v1/current-summoner", token));
        if (me["puuid"]?.ToString() != puuid || !long.TryParse(me["summonerId"]?.ToString(), out var id) || id <= 0)
            throw new InvalidOperationException("账号已切换");
        return id;
    }

    internal static async Task<JArray> Fetch(HttpClient http, long sid, CancellationToken token)
    {
        string root = $"/lol-champions/v1/inventories/{sid}";
        try
        {
            var list = JArray.Parse(await http.GetStringAsync(root + "/champions", token));
            if (list.OfType<JObject>().Any(c => c["skins"] is JArray { Count: > 0 })) return list;
        }
        catch (HttpRequestException) { /* Older clients only expose the two minimal lists. */ }
        var minimal = JArray.Parse(await http.GetStringAsync(root + "/champions-minimal", token));
        var skins = JArray.Parse(await http.GetStringAsync(root + "/skins-minimal", token));
        var lookup = skins.OfType<JObject>().ToLookup(s => Number(s["id"]) / 1000);
        foreach (var c in minimal.OfType<JObject>())
            c["skins"] = new JArray(lookup[Number(c["id"])]);
        return minimal;
    }
}

internal enum Rotation { Fixed, Favorites, All }

internal sealed class Wardrobe
{
    public int Preferred { get; set; }
    public Rotation Rotation { get; set; }
    public HashSet<int> Favorites { get; set; } = [];
    // Missing means original colour, -1 means random owned chroma.
    public Dictionary<int, int> Chromas { get; set; } = [];

    internal int Choose(int champion, IEnumerable<Outfit> inventory)
    {
        var pool = inventory.Where(s => s.Owned && s.Champion == champion &&
            (Rotation switch
            {
                Rotation.Fixed => s.Id == Preferred,
                Rotation.All => !s.Base,
                Rotation.Favorites => !s.Base && Favorites.Contains(s.Id),
                _ => false
            })).ToArray();
        if (pool.Length == 0) return 0;
        var skin = pool[Random.Shared.Next(pool.Length)];
        var color = Chromas.GetValueOrDefault(skin.Id);
        if (color == -1 && skin.Colors.Count > 0)
            return skin.Colors[Random.Shared.Next(skin.Colors.Count)].Id;
        if (skin.Colors.Any(c => c.Id == color)) return color;
        return skin.Base ? 0 : skin.Id;
    }
}

internal sealed class Preset
{
    public List<int>? Priority { get; set; }
    public Dictionary<int, Wardrobe> Heroes { get; set; } = [];
}

internal sealed class CollectionPlans
{
    internal const int Common = -1;
    public Dictionary<int, Preset> Modes { get; set; } = [];

    internal Wardrobe For(int queue, int champion, LeagueConfig config) =>
        Modes.GetValueOrDefault(queue)?.Heroes.GetValueOrDefault(champion) ??
        Modes.GetValueOrDefault(Common)?.Heroes.GetValueOrDefault(champion) ??
        new Wardrobe { Preferred = config.PreferredChampionSkins?.GetValueOrDefault(champion) ?? 0 };

    internal Wardrobe Edit(int queue, int champion, LeagueConfig config)
    {
        var prior = For(queue, champion, config);
        return Plan(queue).Heroes[champion] = new()
        {
            Preferred = prior.Preferred, Rotation = prior.Rotation,
            Favorites = [.. prior.Favorites], Chromas = new(prior.Chromas)
        };
    }

    internal Preset Plan(int queue) => Modes.TryGetValue(queue, out var p) ? p : Modes[queue] = new();

    internal List<int> Order(int queue, LeagueConfig config) =>
        [.. (Modes.GetValueOrDefault(queue)?.Priority ?? Modes.GetValueOrDefault(Common)?.Priority ??
             config.Preliminary?.Heroes?.OrderBy(h => h.Priority).Select(h => h.ChampionId).ToList() ?? [])
             .Where(id => id > 0).Distinct()];

    internal List<PreliminaryHero> Picks(int queue, LeagueConfig config) =>
        Order(queue, config).Select((id, index) => new PreliminaryHero { ChampionId = id, Priority = index + 1 }).ToList();
}
