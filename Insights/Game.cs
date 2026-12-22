using League.Models;
using Newtonsoft.Json.Linq;

namespace League.Insights;

internal sealed record Peer(string Id, string Name, string Hero, bool Ally, bool? Party,
    int ChampionId = 0, string Role = "未知", int ParticipantId = 0, int TeamId = 0);

internal sealed record Game
{
    public long Id { get; init; }
    public string OwnerId { get; init; } = "";
    public string Platform { get; init; } = "";
    public int ParticipantId { get; init; }
    public int TeamId { get; init; }
    public int MapId { get; init; }
    public int PlayerCount { get; init; }
    public double? GoldDiffAt15 { get; init; }
    public DateTime At { get; init; }
    public int Queue { get; init; }
    public string Mode => GameMod.GetModeName(Queue);
    public int Seconds { get; init; }
    public int ChampionId { get; init; }
    public string Hero { get; init; } = "";
    public string Role { get; init; } = "";
    public int Kills { get; init; }
    public int Deaths { get; init; }
    public int Assists { get; init; }
    public bool Win { get; init; }
    public bool Mvp { get; init; }
    public double Kda => (Kills + Assists) / (double)Math.Max(1, Deaths);
    public double? DamageShare { get; init; }
    public double? GoldShare { get; init; }
    public double? Participation { get; init; }
    public double? CsMin { get; init; }
    public double? GoldMin { get; init; }
    public int? WardsPlaced { get; init; }
    public int? WardsKilled { get; init; }
    public double? VisionMin { get; init; }
    public double? Objectives { get; init; }
    public int? PentaKills { get; init; }
    public int? ChampionDamage { get; init; }
    public string Patch { get; init; } = "";
    public string Build { get; init; } = "";
    public int Keystone { get; init; }
    public List<Peer> Peers { get; init; } = [];

    public static bool Known(string? id) => !string.IsNullOrWhiteSpace(id) &&
        id is not ("0" or "UNKNOWN" or "null") && id != Guid.Empty.ToString() &&
        !id.StartsWith("OBFUSCATED_", StringComparison.OrdinalIgnoreCase) && !id.StartsWith("HIDDEN_", StringComparison.OrdinalIgnoreCase);

    public static List<Game> Read(JArray? data, string id)
    {
        var games = new List<Game>();
        if (!Known(id) || data == null) return games;
        foreach (var row in data.OfType<JObject>())
        {
            try
            {
                var raw = row["json"] as JObject ?? row;
                if (Parse(raw["info"] as JObject ?? raw, id) is Game game)
                    games.Add(game);
            }
            catch (Exception e) when (e is FormatException or OverflowException or ArgumentException
                or InvalidCastException or InvalidOperationException or Newtonsoft.Json.JsonException)
            {
                System.Diagnostics.Trace.WriteLine("跳过异常对局记录 " + e.GetType().Name);
            }
        }
        return games.DistinctBy(x => x.Id).OrderByDescending(x => x.At).ToList();
    }

    private static Game? Parse(JObject g, string id)
    {
        if (g["participants"] is not JArray people) return null;
        var rows = people.OfType<JObject>().ToList();
        var p = rows.Find(r => r.Value<string>("puuid") == id);
        int seconds = g.Value<int?>("gameDuration") ?? g.Value<int>("gameLength");
        long stamp = g.Value<long?>("gameStartTimestamp") ?? g.Value<long>("gameCreation");
        if (p == null || g.Value<long>("gameId") <= 0 || seconds < 300 || seconds > 21600 ||
            stamp <= 0 || p.Value<bool?>("win") is not bool win || p.Value<int>("teamId") <= 0 ||
            p.Value<int>("championId") <= 0 || p.Value<int?>("kills") is not int kills ||
            p.Value<int?>("deaths") is not int deaths || p.Value<int?>("assists") is not int assists ||
            Math.Min(kills, Math.Min(deaths, assists)) < 0) return null;
        bool Ally(JObject r) => r.Value<int>("teamId") == p.Value<int>("teamId");
        var team = rows.Where(Ally).ToArray();
        double? Share(string key, double? value)
        {
            if (team.Length < 2 || team.Any(r => r.Value<double?>(key) == null)) return null;
            var total = team.Sum(r => r.Value<double>(key));
            return total > 0 && value <= total ? value / total : null;
        }
        double? Minute(string key) => p.Value<double?>(key) * 60 / seconds;
        string HeroName(JObject r) => r.Value<string>("championName") ?? $"#{r["championId"]}";
        static string RoleOf(JObject r) => Lane(r.Value<string>("teamPosition")) is { } lane && lane != "未知"
            ? lane : Lane(r.Value<string>("individualPosition"));
        static int Number(JObject r, string key) => int.TryParse(r[key]?.ToString(), out var n) ? n : 0;
        var diff = p["goldDiffAt15"] ?? (p["challenges"] as JObject)?["goldDiffAt15"];
        bool? Party(JObject r)
        {
            var a = p.Value<string>("partyId");
            var b = r.Value<string>("partyId");
            return Ally(r) && Known(a) && Known(b) ? a == b : null;
        }
        static double Rating(JObject r) => (r.Value<double>("kills") + r.Value<double>("assists")) /
            Math.Max(1, r.Value<double>("deaths"));
        var version = g["gameVersion"]?.ToString().Split('.');
        string patch = version is [var major, var minor, ..] && ushort.TryParse(major,out var a) && ushort.TryParse(minor,out var b)
            ? $"{a}.{b}" : "";
        int? NonNegative(string field) => int.TryParse(p[field]?.ToString(), out int n) && n >= 0 ? n : null;
        return new Game
        {
            PentaKills = NonNegative("pentaKills"), ChampionDamage = NonNegative("totalDamageDealtToChampions"),
            WardsPlaced=NonNegative("wardsPlaced"), WardsKilled=NonNegative("wardsKilled"),
            Patch = patch,
            Id = g.Value<long>("gameId"), Queue = g.Value<int>("queueId"), Seconds = seconds,
            OwnerId = id, Platform = g.Value<string>("platformId") ?? "", MapId = Number(g, "mapId"),
            ParticipantId = Number(p, "participantId"), TeamId = p.Value<int>("teamId"), PlayerCount = people.Count,
            GoldDiffAt15 = seconds >= 900 && int.TryParse(diff?.ToString(), out int d) ? d : null,
            At = (stamp < 10000000000 ? DateTimeOffset.FromUnixTimeSeconds(stamp) :
                DateTimeOffset.FromUnixTimeMilliseconds(stamp)).LocalDateTime,
            Hero = HeroName(p), ChampionId = p.Value<int>("championId"),
            Build = string.Join(",",Enumerable.Range(0,7).Select(i => Number(p,$"item{i}")).Where(i => i>0)),
            Keystone = p.SelectToken("perks.styles[0].selections[0]") is JObject rune ? Number(rune,"perk") : Number(p,"perk0"),
            Role = RoleOf(p),
            Win = win, Kills = kills, Deaths = deaths, Assists = assists,
            Mvp = win && team.Length > 1 && team.All(r => r == p ||
                (r["kills"] != null && r["deaths"] != null && r["assists"] != null && Rating(r) < Rating(p))),
            Participation = Share("kills", kills + assists),
            DamageShare = Share("totalDamageDealtToChampions", p.Value<double?>("totalDamageDealtToChampions")),
            GoldShare = Share("goldEarned", p.Value<double?>("goldEarned")),
            GoldMin = Minute("goldEarned"), VisionMin = Minute("visionScore"),
            CsMin = Minute("totalMinionsKilled") + Minute("neutralMinionsKilled"),
            Objectives = Minute("damageDealtToObjectives"),
            Peers = rows.Where(r => r != p && r.Value<int>("teamId") > 0 &&
                Known(r.Value<string>("puuid")) && r.Value<string>("puuid") != id)
                .Select(r => new Peer(r.Value<string>("puuid")!, r.Value<string>("riotIdGameName") ??
                    r.Value<string>("summonerName") ?? "未命名", HeroName(r), Ally(r), Party(r),
                    Number(r, "championId"), RoleOf(r), Number(r, "participantId"), Number(r, "teamId")))
                .DistinctBy(x => x.Id).ToList()
        };
    }

    public static string Lane(string? role) => role?.ToUpperInvariant() switch
    {
        "TOP" => "上路", "JUNGLE" => "打野", "MIDDLE" or "MID" => "中路",
        "BOTTOM" or "BOT" => "下路", "UTILITY" or "SUPPORT" => "辅助", _ => "未知"
    };
}
