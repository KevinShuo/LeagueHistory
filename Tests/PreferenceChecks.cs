using League.Managers;
using League.Models;
using Newtonsoft.Json.Linq;

namespace League.Tests;

internal static class PreferenceChecks
{
    private static void Check(bool ok, string name)
    {
        if (!ok) throw new InvalidOperationException(name);
    }

    private static void Reject(Action action)
    {
        try { action(); }
        catch (InvalidDataException) { return; }
        throw new InvalidOperationException("Accepted an invalid preference document");
    }

    public static void Run()
    {
        var dir = Directory.CreateTempSubdirectory("LeaguePreferences-test-");
        string path = Path.Combine(dir.FullName, "sample.json");
        string portable = Path.Combine(dir.FullName, "portable.json");
        try
        {
            var source = new LeagueConfig
            {
                Theme = "浅色", AccentColor = "松绿", ArtworkBrightness = 0, ReadingScale = 115,
                HomeModules = "recent,-metrics,banner", HomeCards = ["分均补刀", "本周对局"],
                FilterByGameMode = true, CardMatchHistoryCount = 50, SearchShortcut = "J",
                CompactRail = true, EnableMotion = false, HotkeyFullTeam = "Ctrl+Shift+F12",
                EnableAutoAcceptQueue = true, EnablePreliminaryInNormal = true, EnableAutoSkinSelect = true,
                DeepSeekApiKey = "secret-key", DeepSeekWebCookie = "secret-cookie", DeepSeekWebToken = "secret-token",
                CustomSendContent = @"secret-user C:\secret\file", LocalArtwork = true, LogRetentionDays = 1
            };
            PreferenceTransfer.Export(source, portable);
            string json = File.ReadAllText(portable);
            Check(!new[] { "secret", "DeepSeek", "Preliminary", "Auto", "CustomSendContent", "LocalArtwork",
                "LogRetentionDays", "ChatRegion", "Analysis", "SavedModels", "dpapi:" }.Any(json.Contains), "export allowlist");
            var incoming = PreferenceTransfer.Read(portable);
            var local = new LeagueConfig { DeepSeekApiKey = "local-key", DeepSeekWebCookie = "local-cookie",
                DeepSeekWebToken = "local-token", CustomSendContent = "local-content", EnableSkipHonor = true };
            LeagueConfigManager.Save(local, path);
            var changes = incoming.Changes(local);
            Check(changes.Any(s => s.Contains("松绿")) && changes.Any(s => s.Contains("Ctrl+Shift+F12")) &&
                  changes.Any(s => s.Contains("分均补刀")) && local.Theme == "深色", "preview has no side effects");
            using var window = new PreferenceDialog(local, true, p => p.Apply(local, path))
            {
                StartPosition = FormStartPosition.Manual, Location = new Point(-32000, -32000)
            };
            window.Show();
            Application.DoEvents();
            Check(!window.ApplyButton.Enabled, "no import before preview");
            window.Preview(portable);
            Application.DoEvents();
            Check(window.ApplyButton.Enabled && local.Theme == "深色", "review before approval");
            if (Environment.GetEnvironmentVariable("LEAGUE_TEST_IMAGES") is string output)
            {
                using var image = new Bitmap(window.Width, window.Height);
                window.DrawToBitmap(image, new Rectangle(Point.Empty, image.Size));
                image.Save(Path.Combine(output, "preferences.png"));
            }
            void Invalid(Action<JObject> change)
            {
                var doc = JObject.Parse(json);
                change(doc);
                File.WriteAllText(portable, doc.ToString());
                Reject(() => PreferenceTransfer.Read(portable));
            }
            Invalid(d => d["Version"] = 2);
            window.Preview(portable);
            Check(!window.ApplyButton.Enabled, "bad preview clears prior pending import");
            window.Close();
            Invalid(d => d["Format"] = "other");
            Invalid(d => d["DeepSeekApiKey"] = "secret");
            Invalid(d => d["EnableAutoAcceptQueue"] = true);
            Invalid(d => d["Theme"] = "invalid");
            Invalid(d => d["AccentColor"] = null);
            Invalid(d => d.Remove("CompactRail"));
            Invalid(d => d["FilterByGameMode"] = 1);
            Invalid(d => d["CardMatchHistoryCount"] = 40);
            Invalid(d => d["ReadingScale"] = 116);
            Invalid(d => d["ArtworkBrightness"] = -1);
            Invalid(d => d["HomeModules"] = "-banner,-metrics,-recent");
            Invalid(d => d["HomeModules"] = "recent,metrics,-recent");
            Invalid(d => d["HomeCards"] = new JArray("参团率", "参团率"));
            Invalid(d => d["HomeCards"] = new JArray("secret"));
            Invalid(d => d["HotkeyChatHide"] = "Ctrl+J");
            Invalid(d => d["HotkeyChampSelect"] = "F9");
            Invalid(d => d["HotkeyChampSelect"] = "X");
            Invalid(d => d["HotkeyChampSelect"] = "Ctrl+999");
            File.WriteAllText(portable, "{\"Version\":1," + json[1..]);
            Reject(() => PreferenceTransfer.Read(portable));
            File.WriteAllText(portable, json + new string(' ', 65536));
            Reject(() => PreferenceTransfer.Read(portable));
            source.HotkeyMyTeam = "secret";
            Reject(() => PreferenceTransfer.Export(source, portable));
            Check(!File.ReadAllText(portable).Contains("secret"), "invalid local fields excluded");
            using (var locked = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                try { incoming.Apply(local, path); throw new InvalidOperationException("Expected locked-file failure"); }
                catch (IOException) { }
                Check(local.Theme == "深色" && local.HomeCards.Length == 0 && local.DeepSeekApiKey == "local-key",
                    "failed save preserves live preferences");
            }
            Check(LeagueConfigManager.Load(path).Theme == "深色", "failed save preserves primary");
            incoming.Apply(local, path);
            var stored = LeagueConfigManager.Load(path);
            Check(local.Theme == "浅色" && local.CompactRail && !local.EnableMotion &&
                  stored.HomeCards.SequenceEqual(source.HomeCards) && stored.HomeModules == source.HomeModules &&
                  stored.FilterByGameMode && stored.CardMatchHistoryCount == 50 &&
                  stored.HotkeyFullTeam == "Ctrl+Shift+F12" && incoming.Changes(stored).Count == 0, "portable round trip");
            Check(stored.DeepSeekApiKey == "local-key" && stored.DeepSeekWebToken == "local-token" &&
                  stored.DeepSeekWebCookie == "local-cookie" && stored.CustomSendContent == "local-content" &&
                  stored.EnableSkipHonor && !stored.EnableAutoAcceptQueue && !stored.EnableAutoSkinSelect &&
                  !stored.EnablePreliminaryInNormal && !stored.LocalArtwork && stored.LogRetentionDays == 7,
                  "local secrets and automation preserved");
            Check(!File.ReadAllText(path).Contains("local-key") && !File.ReadAllText(path + ".bak").Contains("local-key") &&
                  LeagueConfigManager.Load(path + ".bak").Theme == "深色", "encrypted previous settings");
            Console.WriteLine("PASS portable preferences, strict validation, preview, DPAPI and failed save");
        }
        finally { dir.Delete(recursive: true); }
    }
}
