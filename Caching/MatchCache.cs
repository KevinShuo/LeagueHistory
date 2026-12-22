using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace League.Caching;

public static class MatchCache
{
    private static readonly Dictionary<(string Player,string Mode,int Start,int Count),string> Pages = [];
    private static readonly object Gate = new();

    public static void Add(string puuid,string? tag,int begIndex,int pageSize,JArray games)
    {
        string json = games.ToString(Formatting.None);
        var key = (puuid,tag ?? "",begIndex,pageSize);
        lock (Gate)
        {
            Pages[key] = json;
            var same = Pages.Keys.Where(k => k.Player == puuid && k.Mode == key.Item2).ToArray();
            if (same.Length > 5) Pages.Remove(same.First(k => k != key));
            while (Pages.Count > 60 || Pages.Values.Sum(s => (long)s.Length) > 24*1024*1024)
                Pages.Remove(Pages.Keys.First());
        }
    }

    public static JArray? Get(string puuid,string? tag,int begIndex,int pageSize)
    {
        string? json;
        lock (Gate) json = Pages.GetValueOrDefault((puuid,tag ?? "",begIndex,pageSize));
        return json == null ? null : JArray.Parse(json);
    }

    public static void ClearPlayer(string puuid)
    {
        lock (Gate)
            foreach (var key in Pages.Keys.Where(k => k.Player == puuid).ToArray()) Pages.Remove(key);
    }

    public static void ClearAll()
    {
        lock (Gate) Pages.Clear();
    }
}
