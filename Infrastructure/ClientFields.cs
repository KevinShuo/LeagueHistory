using League.Insights;
using Newtonsoft.Json.Linq;

namespace League.Infrastructure;

internal static class ClientFields
{
    internal static JArray? History(JToken? response)=>response switch
    {
        JArray rows=>rows,
        JObject obj=>obj["games"] as JArray ?? (obj["games"] as JObject)?["games"] as JArray,
        _=>null
    };

    internal static int[] Priority(JArray team,string? self,string? lane)
    {
        int Rank(int index)
        {
            if(team[index] is not JObject row) return 4;
            var id=row.Value<string>("puuid");
            if(Game.Known(self) && self==id) return 0;
            if(!Game.Known(id) && !long.TryParse(row["summonerId"]?.ToString(),out _)) return 4;
            string role=Game.Lane((string?)(row["assignedPosition"] ?? row["teamPosition"] ?? row["individualPosition"]));
            if(role!="未知" && role==lane) return 1;
            return Game.Known(id)?2:3;
        }
        return Enumerable.Range(0,team.Count).OrderBy(Rank).ToArray();
    }
}
