using League.Models;

namespace League.Insights;

// Each block of five slots is in lane order: our picks, their picks, our bans, their bans.
internal sealed record DraftPreset(string Name, int[] Slots, int Lane, int A, int B, DraftOptions Options)
{
    internal static readonly string[] Lanes = ["上路", "打野", "中路", "下路", "辅助"];
    internal bool Valid => !string.IsNullOrWhiteSpace(Name) && Name.Length <= 32 &&
        Slots is { Length: 20 } && Lane is >= 0 and < 5 && Slots.All(n => n >= 0) && A >= 0 && B >= 0 &&
        Slots.Where(n => n != 0).Distinct().Count() == Slots.Count(n => n != 0) &&
        Options != null && Enum.IsDefined(Options.Strategy) &&
        (Options.Strategy != DraftStrategy.自定义 || Options.Custom is { Valid: true });

    internal DraftState Snapshot()
    {
        var ours = Enumerable.Range(0, 5).Where(i => i != Lane && Slots[i] > 0).ToArray();
        var theirs = Enumerable.Range(5, 5).Where(i => Slots[i] > 0).ToArray();
        return new(420, Lanes[Lane], Slots[Lane], ours.Select(i => Slots[i]).ToArray(),
            theirs.Select(i => Slots[i]).ToArray(), Slots.Skip(10).Where(n => n > 0).ToArray())
        {
            AllyRoles = ours.Select(i => Lanes[i]).ToArray(),
            EnemyRoles = theirs.Select(i => Lanes[i - 5]).ToArray()
        };
    }

    // Starter roster lets a first-time user experiment without downloading client resources.
    // Already loaded resources take precedence, followed by names recorded in the selected archive.
    internal static Champion[] Roster(IEnumerable<Champion> resources, IEnumerable<Game> history, DraftPreset[] presets)
    {
        Dictionary<int, string> starter = new()
        {
            [1]="安妮", [7]="乐芙兰", [10]="凯尔", [11]="易", [12]="阿利斯塔", [13]="瑞兹", [14]="赛恩",
            [15]="希维尔", [16]="索拉卡", [18]="崔丝塔娜", [21]="厄运小姐", [22]="艾希", [23]="泰达米尔",
            [24]="贾克斯", [25]="莫甘娜", [26]="基兰", [29]="图奇", [30]="卡尔萨斯", [31]="科加斯",
            [32]="阿木木", [33]="拉莫斯", [34]="艾尼维亚", [36]="蒙多", [37]="娑娜", [40]="迦娜",
            [43]="卡尔玛", [44]="塔里克", [45]="维迦", [51]="凯特琳", [53]="布里茨", [54]="墨菲特",
            [55]="卡特琳娜", [57]="茂凯", [58]="雷克顿", [59]="嘉文四世", [61]="奥莉安娜", [63]="布兰德",
            [64]="李青", [67]="薇恩", [68]="兰博", [69]="卡西奥佩娅", [75]="内瑟斯", [76]="奈德丽",
            [78]="波比", [79]="古拉加斯", [80]="潘森", [81]="伊泽瑞尔", [86]="盖伦", [89]="蕾欧娜",
            [92]="锐雯", [96]="克格莫", [98]="慎", [99]="拉克丝", [101]="泽拉斯", [103]="阿狸",
            [104]="格雷福斯", [105]="菲兹", [110]="韦鲁斯", [111]="诺提勒斯", [112]="维克托", [113]="瑟庄妮",
            [114]="菲奥娜", [115]="吉格斯", [117]="璐璐", [119]="德莱文", [120]="赫卡里姆", [122]="德莱厄斯",
            [127]="丽桑卓", [134]="辛德拉", [143]="婕拉", [154]="扎克", [157]="亚索", [201]="布隆",
            [202]="烬", [222]="金克丝", [236]="卢锡安", [238]="劫", [254]="蔚", [267]="娜美", [268]="阿兹尔",
            [412]="锤石", [497]="洛", [498]="霞", [516]="奥恩", [523]="厄斐琉斯", [777]="永恩"
        };
        var recorded = history.Select(g => new Champion { Id = g.ChampionId, Name = g.Hero })
            .Concat(history.SelectMany(g => g.Peers).Select(p => new Champion { Id = p.ChampionId, Name = p.Hero }));
        var restored = presets.SelectMany(p => p.Slots.Append(p.A).Append(p.B))
            .Select(id => new Champion { Id = id, Name = $"#{id}" });
        return resources.Concat(recorded).Concat(starter.Select(p => new Champion { Id = p.Key, Name = p.Value }))
            .Concat(restored).Where(c => c.Id > 0 && !string.IsNullOrWhiteSpace(c.Name))
            .DistinctBy(c => c.Id).OrderBy(c => c.Name).Prepend(new() { Name = "未选择" }).ToArray();
    }
}
