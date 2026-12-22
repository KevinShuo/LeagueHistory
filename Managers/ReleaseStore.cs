using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace League.Managers;

// Install versions side by side. Only commit the pointer after the new UI is ready.
internal sealed record ReleasePointer(string Folder, Dictionary<string,string> Files);

internal sealed class ReleaseStore(string root)
{
    private const long MaxExpanded = 512L * 1024 * 1024;
    private string Pointer => Path.Combine(root,"active-release.json");
    private string Releases => Path.Combine(root,"Releases");

    internal static string Root
    {
        get
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            return dir.Parent?.Name == "Releases" && Guid.TryParseExact(dir.Name,"N",out _)
                ? dir.Parent.Parent!.FullName : dir.FullName;
        }
    }

    private static bool Allowed(string name)
    {
        if (name is "League.exe" or "createdump.exe" or "League.deps.json" or "League.runtimeconfig.json"
            or "runtimes/win-x64/native/WebView2Loader.dll") return true;
        var parts = name.Split('/');
        if (parts.Length == 2)
        {
            if (parts[0] is not ("cs" or "de" or "es" or "fr" or "it" or "ja" or "ko" or "pl" or "pt-BR" or "ru" or "tr" or "zh-Hans" or "zh-Hant")
                || !parts[1].EndsWith(".resources.dll",StringComparison.OrdinalIgnoreCase)) return false;
        }
        else if (parts.Length != 1) return false;
        string file = parts[^1];
        return file.EndsWith(".dll",StringComparison.OrdinalIgnoreCase) && char.IsAsciiLetterOrDigit(file[0]) &&
            file.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_');
    }

    private static string Digest(Stream stream) => Convert.ToHexString(SHA256.HashData(stream));
    private static string HashFile(string file)
    {
        using var input = File.OpenRead(file);
        return Digest(input);
    }

    internal ReleasePointer Stage(Stream source,string sha256,Version version)
    {
        if (sha256.Length != 64 || !Digest(source).Equals(sha256,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("更新包校验失败");
        source.Position = 0;
        using var zip = new ZipArchive(source,ZipArchiveMode.Read,true);
        long size = 0;
        var files = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in zip.Entries)
        {
            if (!Allowed(item.FullName) || !files.TryAdd(item.FullName,"") ||
                item.Length <= 0 || item.Length > MaxExpanded-size || files.Count > 1000)
                throw new InvalidDataException("更新包文件清单异常");
            size += item.Length;
        }
        foreach (string name in new[]{"League.exe","League.dll","League.runtimeconfig.json","League.deps.json","coreclr.dll"})
            if (!files.ContainsKey(name)) throw new InvalidDataException("需要完整的 Windows 自包含更新包");

        var id = Guid.NewGuid().ToString("N");
        var path = Path.Combine(Releases,id);
        Directory.CreateDirectory(path);
        foreach (var entry in zip.Entries)
        {
            var target = Path.Combine(path,entry.FullName);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            entry.ExtractToFile(target,false);
            files[entry.FullName] = HashFile(target);
        }
        var assembly = System.Reflection.AssemblyName.GetAssemblyName(Path.Combine(path,"League.dll"));
        if (assembly.Name != "League" || assembly.Version?.ToString(3) != version.ToString(3))
            throw new InvalidDataException("更新版本不匹配");
        File.WriteAllText(Path.Combine(path,"version.txt"),version.ToString());
        return new(id,files);
    }

    internal void Commit(ReleasePointer release)
    {
        var file = Pointer+"."+Guid.NewGuid().ToString("N")+".tmp";
        File.WriteAllText(file,JsonSerializer.Serialize(release));
        File.Move(file,Pointer,true);
    }

    internal string Resolve(ReleasePointer release)
    {
        if (!Guid.TryParseExact(release.Folder,"N",out _) || !release.Files.ContainsKey("League.exe") ||
            !release.Files.ContainsKey("League.dll")) throw new InvalidDataException();
        var path = Path.Combine(Releases,release.Folder);
        foreach (var pair in release.Files)
        {
            if (!Allowed(pair.Key) || HashFile(Path.Combine(path,pair.Key)) != pair.Value)
                throw new InvalidDataException("本地版本校验失败");
        }
        return Path.Combine(path,"League.exe");
    }

    internal bool Activate(ReleasePointer release,bool remember,Func<string,bool>? start = null)
    {
        if (!(start ?? Launch)(Resolve(release))) return false;
        if (remember) Commit(release);
        return true;
    }

    private static bool Launch(string exe)
    {
        var key = "LeagueReady-" + Guid.NewGuid().ToString("N");
        using var ready = new EventWaitHandle(false,EventResetMode.ManualReset,key);
        var launch = new ProcessStartInfo(exe) { WorkingDirectory = Environment.CurrentDirectory, UseShellExecute = false };
        launch.Environment["LEAGUE_READY"] = key;
        using var next = Process.Start(launch) ?? throw new InvalidOperationException();
        for (int i = 0;i < 120 && !next.HasExited;i++)
        {
            if (!ready.WaitOne(250)) continue;
            return true;
        }
        // Leave the existing version active. A slow child closes itself if the listener has gone.
        return false;
    }

    internal bool HasActivation => File.Exists(Pointer);
    internal bool Disable()
    {
        if (!HasActivation) return false;
        File.Move(Pointer,Pointer+".failed",true);
        return true;
    }

    internal static bool Redirect()
    {
        if (!Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory).Equals(Path.TrimEndingDirectorySeparator(Root),
            StringComparison.OrdinalIgnoreCase)) return false;
        var store = new ReleaseStore(Root);
        if (!File.Exists(store.Pointer)) return false;
        try
        {
            var release = JsonSerializer.Deserialize<ReleasePointer>(File.ReadAllText(store.Pointer));
            if (release != null && store.Activate(release,false)) return true;
        }
        catch (Exception e) { Infrastructure.AppEvents.Failed("update.rollback",e); }
        try { store.Disable(); }
        catch (Exception e) { Infrastructure.AppEvents.Failed("update.pointer",e); }
        MessageBox.Show("新版未能通过校验或启动，已回到原安装版本。","联盟视界");
        return false;
    }

    internal static bool Ready()
    {
        string? key = Environment.GetEnvironmentVariable("LEAGUE_READY");
        if (key == null) return true;
        Environment.SetEnvironmentVariable("LEAGUE_READY",null);
        if (!key.StartsWith("LeagueReady-",StringComparison.Ordinal) || !Guid.TryParseExact(key[12..],"N",out _)) return false;
        if (!EventWaitHandle.TryOpenExisting(key,out var ready)) return false;
        using (ready) return ready.Set();
    }
}
