using Newtonsoft.Json.Linq;

namespace League.Insights;

// Queue membership is evidence only if both the account and match can be identified.
internal record Roster(long Match, string[] Members)
{
    public static string[] Capture(JObject lobby, string self)
    {
        if (lobby["members"] is not JArray rows || rows.Count is < 1 or > 5) return [];
        var ids = rows.OfType<JObject>().Select(x => x.Value<string>("puuid") ?? "").Where(Game.Known).Distinct().ToArray();
        return ids.Length == rows.Count && ids.Contains(self) ? ids : [];
    }

    public Game Attach(Game game)
    {
        if (Match <= 0 || game.Id != Match || game.Queue != 420 || Members.Length is not (1 or 2) ||
            game.Peers.Count(p => p.Ally && Members.Contains(p.Id)) != Members.Length - 1) return game;
        return game with
        {
            Peers = game.Peers.Select(p => p.Ally ? p with { Party = Members.Contains(p.Id) } : p).ToList()
        };
    }
}
