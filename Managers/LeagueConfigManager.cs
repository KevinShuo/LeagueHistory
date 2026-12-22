using League.Models;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System.Security.Cryptography;
using System.Text;

namespace League.Managers;

public static class LeagueConfigManager
{
    private const string ConfigPath = "LeagueConfig.json";
    private const string Marker = "dpapi:v1:";
    private static readonly string[] Secrets =
    [
        nameof(LeagueConfig.DeepSeekApiKey),
        nameof(LeagueConfig.DeepSeekWebToken),
        nameof(LeagueConfig.DeepSeekWebCookie)
    ];

    private static readonly object Gate = new();
    private static readonly HashSet<string> Notices = new();

    public static string? TakeNotice()
    {
        lock (Gate)
        {
            if (Notices.Count == 0) return null;
            var text = string.Join(Environment.NewLine, Notices);
            Notices.Clear();
            return text;
        }
    }

    public static LeagueConfig Load() => Load(ConfigPath);

    public static LeagueConfig Load(string path)
    {
        lock (Gate)
        {
            string backupPath = path + ".bak";
            var primary = Read(path);
            var backup = Read(backupPath);
            var json = primary ?? backup;
            if (json is null)
            {
                if (File.Exists(path) || File.Exists(backupPath))
                    Notices.Add("配置和备份均无法读取，本次使用默认设置。");
                return new LeagueConfig();
            }

            if (primary is null)
                Notices.Add("配置缺失或损坏，已从最近一次有效备份恢复。");

            var config = json.ToObject<LeagueConfig>()!;
            bool migration = false;
            string Decode(string? value)
            {
                if (string.IsNullOrEmpty(value)) return "";
                if (!value.StartsWith(Marker, StringComparison.Ordinal))
                {
                    migration = true;
                    return value;
                }
                try
                {
                    byte[] bytes = ProtectedData.Unprotect(Convert.FromBase64String(value[Marker.Length..]),
                        null, DataProtectionScope.CurrentUser);
                    try { return Encoding.UTF8.GetString(bytes); }
                    finally { CryptographicOperations.ZeroMemory(bytes); }
                }
                catch (Exception ex) when (ex is CryptographicException or FormatException)
                {
                    Notices.Add("部分 DeepSeek 凭据无法在当前 Windows 账户解密，请重新登录或填写密钥。");
                    return "";
                }
            }

            config.DeepSeekWebToken = Decode(config.DeepSeekWebToken);
            config.DeepSeekWebCookie = Decode(config.DeepSeekWebCookie);
            config.DeepSeekApiKey = Decode(config.DeepSeekApiKey);
            bool legacyBackup = backup != null && Secrets.Any(k =>
                backup[k]?.ToString() is { Length: > 0 } s && !s.StartsWith(Marker, StringComparison.Ordinal));

            if (primary is null || migration || legacyBackup || (backup is null && File.Exists(backupPath)))
            {
                try { Save(config, path); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
                {
                    Notices.Add("无法写回配置，请检查目录写入权限。旧版配置可能仍含明文凭据。");
                }
            }
            return config;
        }
    }

    private static JObject? Read(string path)
    {
        if (!File.Exists(path)) return null;
        try
        {
            var config = JsonConvert.DeserializeObject<LeagueConfig>(File.ReadAllText(path));
            return config == null ? null : JObject.FromObject(config);
        }
        catch (JsonException) { return null; }
    }

    private static string Encode(string value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        byte[] bytes = Encoding.UTF8.GetBytes(value);
        try
        {
            return Marker + Convert.ToBase64String(
                ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser));
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    public static void Save(LeagueConfig config) => Save(config, ConfigPath);

    public static void Save(LeagueConfig config, string path)
    {
        ArgumentNullException.ThrowIfNull(config);
        lock (Gate)
        {
            // 只操作副本，界面和网络请求继续使用内存中的原始值。
            var next = JObject.FromObject(config);
            foreach (var key in Secrets)
                next[key] = Encode(next[key]?.ToString() ?? "");

            // 备份保留上次有效设置。同步凭据可避免恢复配置时复活已清除的登录信息。
            var previous = Read(path) ?? Read(path + ".bak") ?? next;
            foreach (var key in Secrets) previous[key] = next[key]?.DeepClone();
            Replace(path + ".bak", previous);
            Replace(path, next);
        }
    }

    private static void Replace(string path, JObject json)
    {
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                file.Write(Encoding.UTF8.GetBytes(json.ToString(Formatting.Indented)));
                file.Flush(flushToDisk: true);
            }
            if (Read(temp) is null) throw new InvalidDataException("配置校验失败。");
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }
}
