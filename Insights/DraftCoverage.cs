using League.Models;

namespace League.Insights;

// A checklist of roles the revealed champions can fill, not a prediction of a win.
internal sealed class DraftCoverage
{
    internal static readonly string[] Types = ["物理", "魔法", "控制", "前排", "开团", "保护", "持续输出"];
    internal static readonly string[] Basic = [.. Types, "前期", "中期", "后期"];
    internal static readonly string[] Tactical = ["先手", "反手", "爆发", "清线", "推进", "团战", "单带", "后排", "易上手", "高难度"];
    // Conservative, hand-labelled kit characteristics. Missing labels remain unknown.
    // Execution difficulty is a qualitative hint, never a scoring penalty.
    private static readonly Dictionary<string, HashSet<int>> Extra = new()
    {
        ["中期"] = [1,4,7,25,53,54,58,59,64,68,76,80,89,99,103,105,111,117,120,127,134,238,254,412,517],
        ["反手"] = [12,25,26,34,40,44,64,78,79,98,99,117,127,201,223,267,412,497,902],
        ["爆发"] = [1,7,28,38,45,55,63,76,84,91,99,103,105,107,112,121,134,238,245,246,517],
        ["清线"] = [1,4,13,15,18,25,30,34,45,61,63,68,90,99,101,103,112,115,127,134,136,143,163,222,268,910],
        ["推进"] = [15,18,24,51,74,75,83,115,119,222,236,268,420],
        ["团战"] = [1,9,12,14,21,22,25,30,32,34,37,54,57,59,61,63,68,79,85,89,99,112,113,117,120,127,154,222,267,268,497,516],
        ["单带"] = [10,11,23,24,41,67,75,83,86,92,98,114,122,157,164,420,777,887],
        ["后排"] = [13,15,16,18,21,22,29,34,37,40,43,45,51,61,67,69,81,96,99,101,110,112,115,117,119,134,202,222,235,236,267,268,498,523,901],
        ["易上手"] = [1,11,16,21,22,25,32,33,36,45,54,75,86,89,99],
        ["高难度"] = [7,13,39,55,64,67,69,76,84,92,114,119,157,164,238,268,412,429,523]
    };

    internal static string[] Abilities(int id, Func<int, Champion?>? lookup)
    {
        var tags = Scouting.Abilities(id, lookup).ToList();
        if (tags.Contains("开团")) tags.Add("先手");
        foreach (var (label, ids) in Extra)
            if (ids.Contains(id)) tags.Add(label);
        return tags.ToArray();
    }
    internal readonly Dictionary<string, int> Counts;
    internal readonly int Known;
    private readonly int total;
    private readonly string[] pending;

    internal DraftCoverage(IEnumerable<int> champions, Func<int, string[]> abilities)
    {
        var heroes = champions.Where(id => id > 0).Select(abilities).ToArray();
        total = heroes.Length;
        Known = heroes.Count(tags => tags.Any(Types.Contains));
        Counts = Basic.Concat(Tactical).ToDictionary(key => key, key => heroes.Count(tags => tags.Contains(key)));
        pending = Types.Where(key => Counts[key] == 0).ToArray();
    }

    private string Score => Known == 0 ? "待确认" : $"{100d * (Types.Length - pending.Length) / Types.Length:F0}";
    private string Gaps => pending.Length == 0 ? "七项齐全" : $"待确认 {string.Join("、", pending)}";
    internal string Profile => total == 0 ? "未亮英雄" :
        $"覆盖分 {Score}   ·   识别 {Known}/{total}" + (Known == 0 ? "" : $"   ·   {Gaps}");
    internal string Diagnosis => total == 0 ? "暂无可用常用英雄" :
        $"可用常用英雄识别 {Known}/{total}   ·   " + (Known == 0 ? "特征不足" : Gaps);

    internal string Preview(string name, DraftCoverage after, bool identified)
    {
        if (!identified) return $"{name} 特征不足，无法估算选用后的变化";
        var changes = Types.Where(key => Counts[key] == 0 && after.Counts[key] > 0).Select(key => "补" + key)
            .Concat(Types.Where(key => Counts[key] > 0 && after.Counts[key] == 0).Select(key => "失去" + key));
        return $"选用 {name}    覆盖分 {Score} → {after.Score}    {string.Join("、", changes.DefaultIfEmpty("覆盖类型不变"))}";
    }
}
