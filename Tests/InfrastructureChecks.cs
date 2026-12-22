using League.Infrastructure;
using League.Managers;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Drawing.Imaging;

namespace League.Tests;

internal static class InfrastructureChecks
{
    private static void Check(bool result,string name)
    {
        if (!result) throw new InvalidOperationException(name);
        Console.WriteLine("PASS " + name);
    }

    private sealed class Images : HttpMessageHandler
    {
        internal int Calls;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req,CancellationToken token)
        {
            Interlocked.Increment(ref Calls);
            await Task.Delay(40,token).ConfigureAwait(false);
            using var bmp = new Bitmap(5,5);
            using var data = new MemoryStream();
            bmp.Save(data,ImageFormat.Png);
            return new() { Content = new ByteArrayContent(data.ToArray()) };
        }
    }

    internal static void Run()
    {
        var dir = Directory.CreateTempSubdirectory("league-infra-");
        try
        {
            using var handler = new Images();
            using var http = new HttpClient(handler) { BaseAddress = new("https://localhost/") };
            var images = new ImageCacheService(http,dir.FullName);
            Task<Image?> Icon() => images.GetOrDownloadImageAsync("/lol-game-data/assets/v1/1.png","champion","1.png");
            var icons = Task.WhenAll(Enumerable.Range(0,10).Select(_ => Icon())).GetAwaiter().GetResult();
            foreach (var image in icons) image?.Dispose();
            using var again = Icon().GetAwaiter().GetResult();
            Check(handler.Calls == 1 && again?.Width == 5 && icons.Distinct().Count() == 10,"request merging and independent images");
            Check(images.CachedBytes == new FileInfo(Path.Combine(dir.FullName,"champion","1.png")).Length,
                "merged icon requests count once against memory limit");
            var store = new ReleaseStore(dir.FullName);
            static bool Invalid(Action run)
            {
                try { run(); return false; }
                catch (InvalidDataException) { return true; }
            }
            static string Digest(Stream content)
            {
                content.Position = 0;
                string hash = Convert.ToHexString(SHA256.HashData(content));
                content.Position = 0;
                return hash;
            }
            var version = typeof(FormMain).Assembly.GetName().Version!;
            Check(Models.VersionInfo.GetLocalVersion() == version.ToString(3) &&
                Models.VersionInfo.DisplayVersion.StartsWith(version.ToString(3),StringComparison.Ordinal),
                "update version and about window use the built assembly");
            Check(Models.VersionInfo.IsUpgrade(Version.Parse(version.ToString(3))) == Models.VersionInfo.DisplayVersion.Contains('-')
                && !Models.VersionInfo.IsUpgrade(new Version(0,0,1)), "stable release can replace a preview with the same version");
            using var bad = new MemoryStream();
            using (var zip = new ZipArchive(bad,ZipArchiveMode.Create,true))
            {
                using var entry = zip.CreateEntry("../LeagueConfig.json").Open();
                entry.WriteByte(1);
            }
            string digest = Digest(bad);
            Check(Invalid(() => store.Stage(bad,digest,version)),"update rejects unexpected files");
            if (Environment.GetEnvironmentVariable("LEAGUE_TEST_PACKAGE") is string file)
            {
                using var package = File.OpenRead(file);
                if (Environment.GetEnvironmentVariable("LEAGUE_TEST_SIGNED") == "1")
                {
                    var signature = File.ReadAllText(file+".sig");
                    Check(Publisher.Verify(Publisher.Key,signature,version,Digest(package)),
                        "signed package verified by the embedded publisher key");
                }
                Check(Invalid(() => store.Stage(package,digest,version)),"package hash mismatch");
                var staged = store.Stage(package,Digest(package),version);
                var path = Path.Combine(dir.FullName,"active-release.json");
                Check(!store.Activate(staged,true,_ => false) && !File.Exists(path),"failed activation retains current version");
                Check(store.Activate(staged,true,File.Exists) && File.Exists(path),"verified self-contained release and activation pointer");
                var testExe = store.Resolve(staged);
                File.AppendAllText(testExe,"damaged");
                Check(Invalid(() => store.Resolve(staged)),"modified staged file rejected");
            }
        }
        finally { dir.Delete(true); }
    }
}
