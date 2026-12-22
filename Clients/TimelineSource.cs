using League.Insights;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace League.Clients;

// Only an authenticated, match-scoped LCU response may omit game and account ids.
// A file must independently prove both. Only the parsed timeline reaches the archive.
internal static class TimelineSource
{
    private const int Limit = 12 * 1024 * 1024;

    internal static async Task<Timeline> FromClient(HttpClient client, Game game, string account, CancellationToken token)
    {
        if (!Game.Known(account) || account != game.OwnerId || game.Id <= 0)
            throw new InvalidDataException("档案与登录账号不符，请同步战绩。");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        using var response = await client.GetAsync($"/lol-match-history/v1/game-timelines/{game.Id}",
            HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        await response.Content.LoadIntoBufferAsync(Limit, timeout.Token).ConfigureAwait(false);
        var text = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
        return await Task.Run(() => Parse(text, game, true), token).ConfigureAwait(false);
    }

    internal static Task<Timeline> FromFile(string path, Game game, CancellationToken token) => Task.Run(() =>
    {
        using var file = File.OpenRead(path);
        if (file.Length > Limit) throw new InvalidDataException("时间线 JSON 最大为 12 MB。");
        using var input = new StreamReader(file);
        return Parse(input.ReadToEnd(), game, false);
    }, token);

    private static Timeline Parse(string text, Game game, bool fromClient)
    {
        var json = JObject.Parse(text, new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
        return Timeline.Read(game, json, fromClient);
    }
}
