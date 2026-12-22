using League.ChampionSkin;
using System.Drawing.Imaging;

namespace League.Caching;

// The UI only borrows an image for the duration of one paint. Loading/decoding runs off the UI thread.
internal sealed class SkinBrowserImageCache(HttpClient http, Action repaint) : IDisposable
{
    internal static string Root => Path.Combine(Application.StartupPath, "Assets", "skins");
    internal const long DiskLimit = 160L << 20;
    private const long MemoryLimit = 56L << 20;
    private readonly Dictionary<int, Bitmap> images = [];
    private readonly LinkedList<int> recent = [];
    private readonly HashSet<int> pending = [];
    private readonly HashSet<int> missing = [];
    private readonly CancellationTokenSource closing = new();
    private readonly SemaphoreSlim slots = new(4);
    private long bytes;
    private static readonly object disk = new();

    internal Bitmap? Get(Outfit skin)
    {
        if (closing.IsCancellationRequested) return null;
        if (images.TryGetValue(skin.Id, out var image))
        {
            recent.Remove(skin.Id);
            recent.AddFirst(skin.Id);
            return image;
        }
        if (pending.Count < 32 && !missing.Contains(skin.Id) && pending.Add(skin.Id))
            _ = Load(skin, closing.Token);
        return null;
    }

    private async Task Load(Outfit skin, CancellationToken token)
    {
        try
        {
            await slots.WaitAsync(token);
            Bitmap? image;
            try { image = await Task.Run(() => Decode(skin, token), token); }
            finally { slots.Release(); }
            if (token.IsCancellationRequested) { image?.Dispose(); return; }
            if (image == null) { missing.Add(skin.Id); return; }
            images[skin.Id] = image;
            recent.AddFirst(skin.Id);
            bytes += image.Width * image.Height * 4L;
            while (bytes > MemoryLimit && recent.Last is { } last)
            {
                var old = images[last.Value];
                bytes -= old.Width * old.Height * 4L;
                images.Remove(last.Value);
                recent.RemoveLast();
                old.Dispose();
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception) { missing.Add(skin.Id); }
        finally
        {
            pending.Remove(skin.Id);
            if (!token.IsCancellationRequested) repaint();
        }
    }

    private async Task<Bitmap?> Decode(Outfit skin, CancellationToken token)
    {
        string path = Path.Combine(Root, $"{skin.Id}.jpg");
        if (File.Exists(path))
        {
            try
            {
                using var src = Image.FromFile(path);
                try { File.SetLastWriteTimeUtc(path, DateTime.UtcNow); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                return Fit(src);
            }
            catch (Exception) { /* Redownload corrupt files. */ }
        }
        string standard = $"/lol-game-data/assets/v1/champion-splashes/{skin.Champion}/{skin.Id}.jpg";
        foreach (string url in new[] { skin.Art, standard }.Distinct())
        {
            if (!url.StartsWith("/lol-game-data/assets/", StringComparison.OrdinalIgnoreCase)) continue;
            token.ThrowIfCancellationRequested();
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(5000);
                var data = await http.GetByteArrayAsync(url, timeout.Token);
                using var stream = new MemoryStream(data);
                using var src = Image.FromStream(stream);
                var image = Fit(src);
                try
                {
                    lock (disk)
                    {
                        Directory.CreateDirectory(Root);
                        image.Save(path, ImageFormat.Jpeg);
                        Trim(Root, DiskLimit);
                    }
                }
                catch (Exception) { /* Read-only installation, keep only the memory copy. */ }
                return image;
            }
            catch (Exception) when (!token.IsCancellationRequested) { }
        }
        var icon = Path.Combine(Application.StartupPath, "Assets", "champion", $"{skin.Champion}.png");
        if (!File.Exists(icon)) return null;
        using var fallback = Image.FromFile(icon);
        return Fit(fallback);
    }

    private static Bitmap Fit(Image src)
    {
        double ratio = Math.Min(1, 592d / Math.Max(src.Width, src.Height));
        return new Bitmap(src, Math.Max(1, (int)(src.Width * ratio)), Math.Max(1, (int)(src.Height * ratio)));
    }

    internal static long Trim(string folder, long limit)
    {
        lock (disk)
        {
            if (!Directory.Exists(folder)) return 0;
            var files = new DirectoryInfo(folder).GetFiles().Where(f =>
                (f.Extension.ToLowerInvariant() is ".jpg" or ".png") &&
                int.TryParse(Path.GetFileNameWithoutExtension(f.Name), out int id) && id > 0)
                .OrderBy(f => f.LastWriteTimeUtc).ToList();
            long size = files.Sum(f => f.Length);
            foreach (var f in files)
            {
                if (size <= limit && limit > 0) break;
                try { long length = f.Length; f.Delete(); size -= length; }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return size;
        }
    }

    public void Dispose()
    {
        closing.Cancel();
        closing.Dispose();
        foreach (var image in images.Values) image.Dispose();
        images.Clear();
    }
}
