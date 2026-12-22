namespace League.Insights;

internal sealed record PostGameTarget(long Id, DateTime Ended, HashSet<long> Known)
{
    internal Game? Find(IEnumerable<Game> games)
    {
        if (Id > 0) return games.FirstOrDefault(g => g.Id == Id);
        var matches = games.Where(g => g.Id > 0 && !Known.Contains(g.Id) &&
            Math.Abs((g.At.AddSeconds(g.Seconds) - Ended).TotalMinutes) <= 10)
            .DistinctBy(g => g.Id).Take(2).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    internal async Task<Game?> WaitAsync(Func<IReadOnlyList<Game>> local,
        Func<CancellationToken,Task<IReadOnlyList<Game>>> refresh, CancellationToken token,
        Func<TimeSpan,CancellationToken,Task>? pause = null)
    {
        pause ??= Task.Delay;
        foreach (int seconds in new[] { 3, 5, 8, 13, 21, 30, 40 })
        {
            token.ThrowIfCancellationRequested();
            if (Find(local()) is { } saved) return saved;
            await pause(TimeSpan.FromSeconds(seconds), token);
            token.ThrowIfCancellationRequested();
            if (Find(local()) is { } synced) return synced;
            try
            {
                var rows = await refresh(token);
                token.ThrowIfCancellationRequested();
                if (Find(rows) is { } game) return game;
            }
            catch (Exception e) when (!token.IsCancellationRequested &&
                e is HttpRequestException or OperationCanceledException or Newtonsoft.Json.JsonException or IOException)
            {
                System.Diagnostics.Trace.WriteLine("赛后同步重试 " + e.GetType().Name);
            }
        }
        return null;
    }
}
