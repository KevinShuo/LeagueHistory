using System.Diagnostics;
using System.Text.Json;

namespace League.Infrastructure;

internal static class AppEvents
{
    internal static string DirectoryPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LeagueHistory");

    // Only method names and system metadata. No source paths, arguments or exception messages.
    internal static void Failed(string operation, Exception error)
    {
        var report = JsonSerializer.Serialize(new
        {
            at = DateTimeOffset.UtcNow, operation, exception = error.GetType().Name, code = error.HResult,
            version = typeof(AppEvents).Assembly.GetName().Version?.ToString(),
            runtime = Environment.Version.ToString(), os = Environment.OSVersion.Version.ToString(),
            frames = new StackTrace(error, false).GetFrames().Take(16)
                .Select(f => f.GetMethod()).Where(m => m != null).Select(m => m!.DeclaringType?.FullName + "." + m.Name)
        });
        Trace.WriteLine(report);
        if (!operation.StartsWith("app.",StringComparison.Ordinal)) return;
        try
        {
            Directory.CreateDirectory(DirectoryPath);
            File.WriteAllText(Path.Combine(DirectoryPath, "last-failure.json"), report);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}

internal sealed class StartupGuard(string root)
{
    private string Marker => Path.Combine(root,"starting.txt");

    internal bool Begin()
    {
        try
        {
            Directory.CreateDirectory(root);
            int count = File.Exists(Marker) && int.TryParse(File.ReadAllText(Marker),out var n) ? n : 0;
            File.WriteAllText(Marker, (Math.Clamp(count,0,2)+1).ToString());
            return count >= 2;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            AppEvents.Failed("startup.marker",e);
            return false;
        }
    }

    internal void Ready()
    {
        try { File.Delete(Marker); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { AppEvents.Failed("startup.clear",e); }
    }
}
