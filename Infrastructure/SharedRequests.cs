using System.Collections.Concurrent;

namespace League.Infrastructure;

// Share in-flight reads only. Failed or completed operations must not become cache entries.
internal sealed class SharedRequests<TKey,TResult> where TKey : notnull
{
    private readonly ConcurrentDictionary<TKey,Lazy<Task<TResult>>> reads = new();

    public async Task<TResult> Get(TKey key,Func<Task<TResult>> read)
    {
        var entry = reads.GetOrAdd(key,_ => new Lazy<Task<TResult>>(read));
        try { return await entry.Value.ConfigureAwait(false); }
        finally { reads.TryRemove(new KeyValuePair<TKey,Lazy<Task<TResult>>>(key,entry)); }
    }
}
