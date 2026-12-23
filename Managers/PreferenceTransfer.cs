using System.Text.Json;
using System.Text.Json.Serialization;
using League.Controls;
using League.Insights;
using League.Models;

namespace League.Managers;

// Only these settings travel between computers. Never serialize LeagueConfig to the portable file.
internal sealed record PreferenceTransfer(
    string Format, int Version, string Theme, string AccentColor, int ArtworkBrightness, int ReadingScale,
    bool EnableMotion, bool CompactRail, string HomeModules, string[] HomeCards, string SearchShortcut,
    bool FilterByGameMode, int CardMatchHistoryCount, string HotkeyChampSelect, string HotkeyMyTeam,
    string HotkeyFullTeam, string HotkeyChatShow, string HotkeyChatHide, string HotkeyChatCalibrate,
    int RecentWidthPercent = 61)
{
    private const string DocumentType = "LeagueHistory.Preferences";
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true, MaxDepth = 4, RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true, AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    private static PreferenceTransfer Capture(LeagueConfig c) => new(
        DocumentType, 1, c.Theme, c.AccentColor, c.ArtworkBrightness, c.ReadingScale,
        c.EnableMotion, c.CompactRail, c.HomeModules, c.HomeCards, c.SearchShortcut,
        c.FilterByGameMode, c.CardMatchHistoryCount, c.HotkeyChampSelect, c.HotkeyMyTeam,
        c.HotkeyFullTeam, c.HotkeyChatShow, c.HotkeyChatHide, c.HotkeyChatCalibrate,c.RecentWidthPercent);

    private static bool ValidKey(string? text)
    {
        if (text is not { Length: > 0 and <= 32 }) return false;
        string key = text;
        foreach (var prefix in new[] { "Ctrl+", "Shift+", "Alt+" })
            if (key.StartsWith(prefix, StringComparison.Ordinal)) key = key[prefix.Length..];
        if (!Enum.TryParse<Keys>(key, out var code) || code.ToString() != key) return false;
        return code is >= Keys.F1 and <= Keys.F24 ||
            (text.StartsWith("Ctrl+", StringComparison.Ordinal) || text.Contains("Alt+", StringComparison.Ordinal)) &&
            code is >= Keys.A and <= Keys.Z or >= Keys.D0 and <= Keys.D9 or >= Keys.NumPad0 and <= Keys.NumPad9;
    }

    private void Validate()
    {
        if (Format != DocumentType || Version != 1)
            throw new InvalidDataException("请选择联盟视界便携偏好 v1 文件。");
        if (Theme is not ("系统" or "深色" or "浅色") || !ThemeDrawing.Palettes.Contains(AccentColor) ||
            ArtworkBrightness is < 0 or > 100 || ReadingScale is < 90 or > 115 || RecentWidthPercent is < 45 or > 70 ||
            CardMatchHistoryCount is not (10 or 20 or 30 or 50))
            throw new InvalidDataException("主题、阅读尺寸、亮度或战绩场数超出可选范围。");
        if (HomeModules is not { Length: <= 32 } || string.Join(",", FormMain.ModulesFor(HomeModules)) != HomeModules ||
            HomeCards is not { Length: <= 4 } || !HomeCards.All(HomeModel.Cards.Contains) ||
            HomeCards.Distinct().Count() != HomeCards.Length)
            throw new InvalidDataException("首页模块或指标卡片无效，请检查是否有重复项或全部隐藏。");
        string[] keys = [HotkeyChampSelect, HotkeyMyTeam, HotkeyFullTeam, HotkeyChatShow, HotkeyChatHide, HotkeyChatCalibrate];
        if (SearchShortcut is not ("K" or "J" or "G" or "F" or "P") || !keys.All(ValidKey) ||
            keys.Append("Ctrl+" + SearchShortcut).Distinct().Count() != keys.Length + 1)
            throw new InvalidDataException("快捷键冲突或不支持。可迁移 F1 至 F24 组合键，或含 Ctrl、Alt 的字母和数字组合键。");
    }

    internal static PreferenceTransfer Read(string path)
    {
        using var file = File.OpenRead(path);
        if (file.Length is <= 0 or > 65536) throw new InvalidDataException("请选择 64 KB 以内的偏好文件。");
        try
        {
            var preferences = JsonSerializer.Deserialize<PreferenceTransfer>(file, Options) ?? throw new JsonException();
            preferences.Validate();
            return preferences;
        }
        catch (JsonException) { throw new InvalidDataException("文件格式错误，含有重复、缺失或不支持的字段。"); }
    }

    internal static void Export(LeagueConfig config, string path)
    {
        var preferences = Capture(config);
        preferences.Validate();
        if (!Path.GetExtension(path).Equals(".json", StringComparison.OrdinalIgnoreCase) ||
            Path.GetFileName(path).Equals("LeagueConfig.json", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("请选择单独的 .json 文件，不能覆盖程序配置。");
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(file, preferences, Options);
                file.Flush(flushToDisk: true);
            }
            File.Move(temp, path, overwrite: true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    private void CopyTo(LeagueConfig config)
    {
        config.Theme = Theme;
        config.AccentColor = AccentColor;
        config.ArtworkBrightness = ArtworkBrightness;
        config.ReadingScale = ReadingScale;
        config.EnableMotion = EnableMotion;
        config.CompactRail = CompactRail;
        config.HomeModules = HomeModules;
        config.HomeCards = HomeCards;
        config.RecentWidthPercent = RecentWidthPercent;
        config.SearchShortcut = SearchShortcut;
        config.FilterByGameMode = FilterByGameMode;
        config.CardMatchHistoryCount = CardMatchHistoryCount;
        config.HotkeyChampSelect = HotkeyChampSelect;
        config.HotkeyMyTeam = HotkeyMyTeam;
        config.HotkeyFullTeam = HotkeyFullTeam;
        config.HotkeyChatShow = HotkeyChatShow;
        config.HotkeyChatHide = HotkeyChatHide;
        config.HotkeyChatCalibrate = HotkeyChatCalibrate;
    }

    internal void Apply(LeagueConfig config, string? path = null)
    {
        Validate();
        var previous = Capture(config);
        try
        {
            CopyTo(config);
            if (path == null) LeagueConfigManager.Save(config);
            else LeagueConfigManager.Save(config, path);
        }
        catch
        {
            previous.CopyTo(config);
            throw;
        }
    }

    internal List<string> Changes(LeagueConfig c)
    {
        static string Modules(string? value) => string.Join("、", FormMain.ModulesFor(value).Select(key =>
            (key.StartsWith('-') ? "隐藏" : "") + (key.TrimStart('-') switch
            {
                "banner" => "账号与段位", "metrics" => "战绩概览", _ => "近期对局"
            })));
        static string Cards(string[]? values) => values is { Length: > 0 }
            ? string.Join("、", values.Where(HomeModel.Cards.Contains)) : "默认";
        static string State(bool enabled) => enabled ? "开启" : "关闭";
        var changes = new List<string>();
        void Diff(string title, string oldValue, string newValue)
        {
            if (oldValue != newValue) changes.Add($"{title}    {oldValue}  →  {newValue}");
        }
        // Put actions which can send messages or take screenshots before visual changes.
        Diff("选人发送", c.HotkeyChampSelect, HotkeyChampSelect);
        Diff("局内发送我方", c.HotkeyMyTeam, HotkeyMyTeam);
        Diff("局内发送全队", c.HotkeyFullTeam, HotkeyFullTeam);
        Diff("显示并识别聊天", c.HotkeyChatShow, HotkeyChatShow);
        Diff("隐藏悬浮窗", c.HotkeyChatHide, HotkeyChatHide);
        Diff("校准聊天区域", c.HotkeyChatCalibrate, HotkeyChatCalibrate);
        Diff("搜索", "Ctrl+" + c.SearchShortcut, "Ctrl+" + SearchShortcut);
        Diff("主题", c.Theme, Theme);
        Diff("强调色", c.AccentColor, AccentColor);
        Diff("原画亮度", $"{c.ArtworkBrightness}%", $"{ArtworkBrightness}%");
        Diff("阅读缩放", $"{c.ReadingScale}%", $"{ReadingScale}%");
        Diff("切换动画", State(c.EnableMotion), State(EnableMotion));
        Diff("折叠导航", State(c.CompactRail), State(CompactRail));
        Diff("首页模块", Modules(c.HomeModules), Modules(HomeModules));
        Diff("近期对局栏宽", $"{c.RecentWidthPercent}%", $"{RecentWidthPercent}%");
        Diff("指标卡片", Cards(c.HomeCards), Cards(HomeCards));
        Diff("仅查当前模式", State(c.FilterByGameMode), State(FilterByGameMode));
        Diff("近期战绩场数", c.CardMatchHistoryCount.ToString(), CardMatchHistoryCount.ToString());
        return changes;
    }
}
