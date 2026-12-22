using League.Managers;
using League.Models;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace League.Tests;

internal static class ConfigChecks
{
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    public static void Run()
    {
        var dir = Directory.CreateTempSubdirectory("LeagueConfig-test-");
        string path = Path.Combine(dir.FullName, "sample.json");
        string backup = path + ".bak";
        const string key = "test-key-do-not-store";
        const string cookie = "test-cookie-do-not-store";
        const string token = "test-token-do-not-store";
        var original = new LeagueConfig
        {
            DeepSeekApiKey = key,
            DeepSeekWebCookie = cookie,
            DeepSeekWebToken = token,
            CardMatchHistoryCount = 30
        };
        try
        {
            File.WriteAllText(path, JsonConvert.SerializeObject(original));
            File.Copy(path, backup);
            var config = LeagueConfigManager.Load(path);
            Check(config.DeepSeekApiKey == key && config.DeepSeekWebToken == token &&
                  config.DeepSeekWebCookie == cookie, "Credential migration");
            config.CardMatchHistoryCount = 50;
            LeagueConfigManager.Save(config, path);
            foreach (var file in new[] {path, backup})
            {
                string text = File.ReadAllText(file);
                Check(!new[] { key, token, cookie }.Any(text.Contains), "Plaintext in configuration");
            }
            var roundtrip = LeagueConfigManager.Load(path);
            Check(roundtrip.CardMatchHistoryCount == 50 && roundtrip.DeepSeekApiKey == key &&
                  roundtrip.DeepSeekWebToken == token && roundtrip.DeepSeekWebCookie == cookie, "DPAPI");
            File.WriteAllText(path, "{");
            var restored = LeagueConfigManager.Load(path);
            Check(restored.CardMatchHistoryCount == 30 && restored.DeepSeekApiKey == key &&
                  LeagueConfigManager.TakeNotice() != null, "Recover valid settings");
            var damaged = JObject.Parse(File.ReadAllText(path));
            damaged["DeepSeekWebToken"] = "dpapi:v1:invalid";
            File.WriteAllText(path, damaged.ToString());
            var partial = LeagueConfigManager.Load(path);
            Check(partial.DeepSeekWebToken == "" && partial.DeepSeekApiKey == key &&
                  partial.CardMatchHistoryCount == 30 && LeagueConfigManager.TakeNotice() != null,
                  "Damaged token must not lose other settings");
            partial.DeepSeekApiKey = "";
            LeagueConfigManager.Save(partial, path);
            File.Delete(path);
            Check(LeagueConfigManager.Load(path).DeepSeekApiKey == "", "Logout must survive backup restore");
            LeagueConfigManager.TakeNotice();
            using (var locked = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                try
                {
                    LeagueConfigManager.Save(original, path);
                    throw new InvalidOperationException("Locked file was replaced");
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            Check(LeagueConfigManager.Load(path).DeepSeekApiKey == "" &&
                  !dir.EnumerateFiles("*.tmp").Any(), "Failed save must leave primary intact");
        }
        finally
        {
            File.Delete(path);
            File.Delete(backup);
            dir.Delete();
        }
    }
}
