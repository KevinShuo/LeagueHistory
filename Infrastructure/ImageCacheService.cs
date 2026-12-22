namespace League.Infrastructure;

public sealed class ImageCacheService(HttpClient client,string baseCacheDir = "Assets")
{
    public HttpClient _client { get; private set; } = client;
    private readonly SharedRequests<(HttpClient,string),byte[]?> pending = new();
    private readonly SemaphoreSlim slots = new(6);
    private readonly Dictionary<string,(byte[] Bytes,LinkedListNode<string> Node)> memory = new(StringComparer.OrdinalIgnoreCase);

    private long cached;
    private readonly LinkedList<string> recency = new();
    internal long CachedBytes { get { lock (memory) return cached; } }
    internal void ReleaseMemory()
    {
        TrimTo(0);
    }

    internal void TrimTo(long limit)
    {
        lock(memory)
        {
            while(cached>limit && recency.First is {} entry)
            {
                if(memory.Remove(entry.Value,out var old)) cached-=old.Bytes.Length;
                recency.RemoveFirst();
            }
        }
    }

    public void UpdateClient(HttpClient next) => _client = next;

    public async Task<Image?> GetOrDownloadImageAsync(string iconPath,string cacheSubDir,string fileName,int? idForNaming = null)
    {
        string name = idForNaming.HasValue ? $"{idForNaming}.png" : fileName;
        if (string.IsNullOrEmpty(name) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            name is "." or ".." || cacheSubDir is not ("item" or "spell" or "champion" or "runes" or "augments") ||
            !Uri.TryCreate(iconPath,UriKind.Relative,out _) || iconPath.StartsWith("//") || iconPath.Contains('\\')) return null;
        string path = Path.Combine(Application.StartupPath,baseCacheDir,cacheSubDir,name);
        try
        {
            var current = _client;
            var bytes = await pending.Get((current,path),() => Read(current,path,iconPath)).ConfigureAwait(false);
            if (bytes == null) return null;
            using var input = new MemoryStream(bytes);
            using var decoded = Image.FromStream(input);
            return new Bitmap(decoded);
        }
        catch (Exception e) { AppEvents.Failed("image.read",e); return null; }
    }

    private static bool Valid(byte[] bytes)
    {
        if (bytes.Length == 0 || bytes.Length > 8*1024*1024) return false;
        try
        {
            using var stream = new MemoryStream(bytes);
            using var img = Image.FromStream(stream);
            return img.Width <= 4096 && img.Height <= 4096;
        }
        catch (Exception e) when (e is ArgumentException or OutOfMemoryException) { return false; }
    }

    private async Task<byte[]?> Read(HttpClient current,string file,string resource)
    {
        lock (memory)
        {
            if (memory.TryGetValue(file,out var bytes))
            {
                recency.Remove(bytes.Node);
                recency.AddLast(bytes.Node);
                return bytes.Bytes;
            }
        }
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        var token = timeout.Token;
        await slots.WaitAsync(token).ConfigureAwait(false);
        try
        {
            byte[]? data = null;
            try
            {
                var info = new FileInfo(file);
                if (info.Exists && info.Length <= 8*1024*1024 && info.LastWriteTimeUtc > DateTime.UtcNow.AddDays(-30))
                    data = await File.ReadAllBytesAsync(file,token).ConfigureAwait(false);
            }
            catch (IOException) { }
            if (data == null || !Valid(data))
            {
                data = await current.GetByteArrayAsync(resource,token).ConfigureAwait(false);
                if (!Valid(data)) return null;
                var temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                    await File.WriteAllBytesAsync(temp,data,token).ConfigureAwait(false);
                    File.Move(temp,file,true);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { AppEvents.Failed("image.write",e); }
                finally { try { File.Delete(temp); } catch (IOException) { } }
            }
            lock (memory)
            {
                if (memory.TryGetValue(file,out var previous))
                {
                    cached -= previous.Bytes.Length;
                    recency.Remove(previous.Node);
                }
                memory[file] = (data,recency.AddLast(file));
                cached += data.Length;
                TrimTo(24L*1024*1024);
            }
            return data;
        }
        finally { slots.Release(); }
    }
}
