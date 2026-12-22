using League.Models;

namespace League.Insights;

internal record Report(string Score, string Lane, string Brief, string Detail, string Highlights = "", string Hero = "");
internal static class Scouting
{
    private static double Clamp(double x) => Math.Clamp(x, 0, 100);
    private static double Rate(Game[] games) => games.Count(g => g.Win) * 100d / games.Length;
    private static int Weighted(List<(string Name, double Score, int Weight)> parts) =>
        (int)Math.Round(parts.Sum(x => x.Score * x.Weight) / parts.Sum(x => x.Weight));

    private static List<(string Name, double Score, int Weight)> Metrics(Game[] games, string lane)
    {
        List<(string, double, int)> parts = [];
        void Add(string label, double? value, int weight)
        {
            if (value is double n && double.IsFinite(n)) parts.Add((label, Clamp(n), weight));
        }
        Add("KDA", games.Average(g => Clamp(g.Kda * 16 + 18)), 15);
        Add("参团", games.Average(g => g.Participation) * 115, lane == "辅助" ? 22 : 15);
        Add("伤害转化", games.Average(g => g.GoldShare > 0 ? g.DamageShare / g.GoldShare : null) * 65,
            lane == "辅助" ? 4 : lane == "下路" ? 22 : 15);
        Add("发育", games.Average(g => g.GoldMin) / 6, lane == "辅助" ? 4 : lane == "下路" ? 16 : 10);
        if (lane == "辅助") Add("视野", games.Average(g => g.VisionMin) * 38, 18);
        if (lane == "打野") Add("目标伤害", games.Average(g => g.Objectives) / 9, 15);
        return parts;
    }

    public static int Single(Game g) => Weighted(Metrics([g], g.Role));

    internal static (Game[] All, Game[] Mode) Samples(PlayerMatchInfo info, int queue)
    {
        var all = info.Samples.Where(g => g.Id > 0 && g.Queue > 0 && g.ChampionId > 0)
            .DistinctBy(g => g.Id).OrderByDescending(g => g.At).ThenByDescending(g => g.Id).ToArray();
        var mode = queue > 0 ? queue : all.GroupBy(g => g.Queue).MaxBy(g => g.Count())?.Key ?? 0;
        return (all, all.Where(g => g.Queue == mode).ToArray());
    }

    public static Report Player(PlayerMatchInfo info, int champion, int queue, string assigned)
    {
        var (all, a) = Samples(info, queue);
        string masteryList = string.Join("、", (info.Player.TopMasteries ?? []).OrderByDescending(m => m.ChampionPoints)
            .Take(5).Select(m => $"{m.ChampionName} {m.ChampionLevel} 级（{m.ChampionPoints:N0} 点）"));
        if (masteryList.Length > 0) masteryList = $"\n累计熟练度 · {masteryList}";
        if (a.Length == 0) return new("—", assigned, "暂无同模式样本", "未获取到有效的同模式对局。" + masteryList);
        var roles = a.Where(g => g.Role is not ("" or "未知")).GroupBy(g => g.Role).OrderByDescending(g => g.Count()).ToList();
        var main = roles.FirstOrDefault()?.Key ?? "未知";
        var lane = assigned is "" or "未知" ? main : assigned;
        var h = a.Where(g => g.ChampionId == champion).ToArray();
        var mastery = info.Player.TopMasteries?.Find(m => m.ChampionId == champion);
        var parts = Metrics(a, lane);
        parts.Add(("胜率", Rate(a), 20));
        if (h.Length >= 3) parts.Add(("英雄胜率", Rate(h), 15));
        var recent = a.Take(5).ToArray();
        if (a.Length >= 10) parts.Add(("状态", recent.Average(Single), 10));
        string score = a.Length < 5 ? "—" : Weighted(parts).ToString();
        var pool = a.GroupBy(g => g.ChampionId).OrderByDescending(g => g.Count()).ToArray();
        var tags = new List<string>
        {
            $"\n英雄池 · {pool.Length} 名  " + string.Join("、", pool.Take(5).Select(x => $"{x.First().Hero} {x.Count()} 场 {Rate(x.ToArray()):F0}%")) + masteryList,
            "常用位置 · " + (roles.Count == 0 ? "分路未知" : string.Join("、", roles.Take(3).Select(x => $"{x.Key} {x.Count()} 场"))),
            $"\n近期状态 · {a[^1].At:yyyy.MM.dd} – {a[0].At:yyyy.MM.dd}  同模式 {a.Length} 场",
            $"最新 {recent.Length} 场  " + string.Join("  ", recent.Select(g => g.Win ? "胜" : "负")) + "（左侧最新）"
        };
        List<string> highlights = [];
        void Mark(string label, string reason)
        {
            highlights.Add(label);
            tags.Add($"{label} · {reason}");
        }
        int run = a.TakeWhile(g => g.Win == a[0].Win).Count();
        if (run >= 2) Mark($"{run} 连{(a[0].Win ? "胜" : "败")}", "同模式最近连续 ≥2 场");
        if (a.Length >= 5)
        {
            if (a.Length >= 10)
            {
                double diff = recent.Average(Single) - a.Skip(5).Average(Single);
                string change = $"近 5 场表现较此前 {a.Length - 5} 场 {diff:+0.0;-0.0;0} 分";
                if (Math.Abs(diff) >= 5) Mark(diff > 0 ? "状态回升" : "状态回落", change + "（变化 ≥5 分）");
                else tags.Add(change);
            }
            var avg = a.Average(Single);
            double sigma = Math.Sqrt(a.Average(g => Math.Pow(Single(g) - avg, 2)));
            tags.Add($"稳定性 · 单场表现均值 {avg:F1} 分，标准差 {sigma:F1} 分（越小越稳定）");
            tags.Add("\n打法特征 · 同模式至少 5 场");
            if (h.Length >= 5 && h.Length * 3 >= a.Length && Rate(h) >= 60)
                Mark("英雄专精", $"{h[0].Hero} {h.Length}/{a.Length} 场，胜率 {Rate(h):F0}%（≥5 场、占比 ≥1/3 且胜率 ≥60%）");
            if (champion > 0 && h.Length <= 1) Mark("近期少用", $"本英雄 {h.Length} 场（≤1 场）");
            if (main != "未知" && lane != main && (roles.Count == 1 || roles[0].Count() > roles[1].Count()))
                Mark("非常用分路", $"常玩{main}，共 {roles[0].Count()} 场");
            if (pool.Count(x => x.Count() >= 2) >= 4) Mark("英雄池广", "至少 4 名英雄各 ≥2 场");
            if (sigma <= 10) Mark("发挥稳定", "单场表现标准差 ≤10 分");
            if (sigma >= 20) Mark("表现波动", "单场表现标准差 ≥20 分");
            var late = a.Where(g => g.Seconds >= 35 * 60).ToArray();
            if (late.Length >= 5)
            {
                string result = $"≥35 分钟共 {late.Length} 场，胜率 {Rate(late):F0}%";
                if (Rate(late) >= 60) Mark("后期胜率高", result + "（≥5 场、胜率 ≥60%）");
                else tags.Add(result);
            }
            void Style(string label, string tag, Func<Game, double?> stat, double threshold, string format, string unit = "")
            {
                var values = a.Select(stat).OfType<double>().Where(double.IsFinite).ToArray();
                if (values.Length < 5) return;
                var mean = values.Average();
                string value = $"{label} {mean.ToString(format)}{unit} · {values.Length} 场";
                if (mean >= threshold) Mark(tag, $"{value}（≥{threshold.ToString(format)}{unit}）");
                else tags.Add(value);
            }
            Style("输出占比", "输出突出", g => g.DamageShare, .28, "P0");
            Style("发育", "发育扎实", g => g.CsMin, 7, "F1", " 刀/分");
            Style("参团", "参团积极", g => g.Participation, .65, "P0");
            Style("视野", "视野活跃", g => g.VisionMin, 1.5, "F1", " 分/分钟");
        }
        tags.AddRange(History(a, all, highlights));
        var hero = champion <= 0 ? "待选" : h.Length == 0 ? "本英雄 0 场" :
            $"本英雄 {h.Length} 场 {Rate(h):F0}% · KDA {h.Average(g => g.Kda):F1}";
        var brief = $"{a.Length}场 {Rate(a):F0}% · KDA {a.Average(g => g.Kda):F1}";
        var rank = a[0].Queue switch { 420 => info.Player.SoloRank, 440 => info.Player.FlexRank, _ => "" };
        var detail = $"{a[0].Mode}  {rank}  {lane}  {brief}\n{hero}  {mastery?.TooltipText}\n" +
            (a.Length < 5 ? "不足 5 场，暂不评分" : $"参考分 {score} · 分项得分（权重）\n" +
            string.Join("  ", parts.Select(p => $"{p.Name} {p.Score:F0}({p.Weight})"))) +
            "\n" + string.Join("\n", tags) + "\n" + info.Behavior.BehaviorSummary;
        return new(score, lane, brief, detail.Trim(), string.Join("   ·   ", highlights), hero);
    }

    private static IEnumerable<string> History(Game[] games, Game[] all, List<string> highlights)
    {
        var behind = games.Where(g => g.GoldDiffAt15 < 0).ToArray();
        int known = games.Count(g => g.GoldDiffAt15.HasValue);
        yield return known == 0 ? "逆风表现 · 缺少 15 分钟对位经济差" :
            $"逆风表现 · 有记录 {known} 场，15 分钟对位落后 {behind.Length} 场，其中翻盘 {behind.Count(g => g.Win)} 场";
        yield return "\n开局时段 · 本地时间，少于 5 场只列胜负";
        string Outcome(Game[] sample) => $"{sample.Length} 场 {sample.Count(g => g.Win)} 胜" +
            (sample.Length >= 5 ? $"  {Rate(sample):F0}%" : "");
        foreach (var slot in games.GroupBy(g => g.At.Hour / 6).OrderBy(s => s.Key))
            yield return $"{slot.Key * 6:00}–{slot.Key * 6 + 6:00} 时  {Outcome(slot.ToArray())}";

        // Check adjacent games before filtering by queue, so another mode breaks the session.
        var later = new List<Game>();
        int sequence = 1;
        for (int i = all.Length - 2; i >= 0; i--)
        {
            var gap = (all[i].At - all[i + 1].At).TotalSeconds - all[i + 1].Seconds;
            sequence = all[i].Queue == all[i + 1].Queue && all[i + 1].Seconds > 0 &&
                gap is >= 0 and <= 1800 ? sequence + 1 : 1;
            if (all[i].Queue == games[0].Queue && sequence >= 3) later.Add(all[i]);
        }
        yield return $"连续游戏 · 同模式间隔 ≤30 分钟，第 3 局起共 {Outcome(later.ToArray())}";
        if (sequence >= 3 && all[0].Queue == games[0].Queue)
        {
            highlights.Add("连续作战");
            yield return $"连续作战 · 最近连续 {sequence} 局（同模式、局间 ≤30 分钟且 ≥3 局）";
        }
        var peers = games.SelectMany(g => g.Peers).Where(p => Game.Known(p.Id)).GroupBy(p => p.Id)
            .Where(g => g.Count() >= 2).OrderByDescending(g => g.Count()).Take(3);
        foreach (var p in peers)
        {
            int party = p.Count(x => x.Ally && x.Party == true);
            if (party >= 3 && !highlights.Contains("固定搭档")) highlights.Add("固定搭档");
            yield return $"历史相遇 · {p.First().Name}  同队 {p.Count(x => x.Ally)} 场  对手 {p.Count(x => !x.Ally)} 场" +
                (party > 0 ? $"  确认组队 {party} 场" : "") + (party >= 3 ? "（固定搭档 ≥3 场）" : "");
        }
    }

    // Conservative hints only. Unlisted champions are never counted as lacking a trait.
    private static readonly Dictionary<string, HashSet<int>> Traits = new()
    {
        ["前期"] = [2,5,7,51,53,58,59,60,64,76,80,89,91,104,111,119,122,126,133,236,421,429,555],
        ["持续输出"] = [10,11,13,15,17,18,22,23,24,29,30,34,51,67,69,75,81,96,104,110,112,114,119,157,222,236,268,429,498,523,777,895],
        ["前排"] = [12,14,20,31,32,36,44,54,57,78,79,89,98,106,111,113,154,201,223,516,897,33],
        ["开团"] = [12,32,53,54,57,59,89,111,113,154,254,412,497,516,120],
        ["保护"] = [12,16,25,26,37,40,43,44,78,98,99,117,201,223,235,267,350,412,427,497,552,888,902],
        ["后期"] = [10,13,15,18,29,30,38,45,67,69,75,96,112,114,136,222,235,268,523,895,901],
        ["控制"] = [1,12,14,20,22,25,26,31,32,33,34,37,40,44,45,53,54,57,59,64,78,79,80,89,98,99,103,111,113,117,120,127,134,143,154,201,235,254,267,412,497,516,518],
        ["物理"] = [15,18,21,22,23,24,51,64,67,81,86,92,104,110,119,122,157,202,222,236,238,254,360,498,523,777],
        ["魔法"] = [1,7,9,13,17,25,27,30,34,38,45,55,63,68,69,76,79,85,99,101,103,105,112,115,127,134,143,163,245,268,517,518,711,910]
    };
    public static string RelativeRank(PlayerMatchInfo subject, IEnumerable<PlayerMatchInfo> group, int queue)
    {
        if (queue is not (420 or 440)) return "";
        string Tier(PlayerMatchInfo i) => (queue == 420 ? i.Player.SoloRank : i.Player.FlexRank)?.Split(' ', '(')[0] ?? "";
        string tier = Tier(subject);
        if (tier is "" or "未定级" or "未知") return "";
        var peers = group.Where(i => i.Player.Puuid != subject.Player.Puuid && Tier(i) == tier)
            .DistinctBy(i => i.Player.Puuid).Select(i => i.Samples.Where(g => g.Queue == queue).ToArray())
            .Where(g => g.Length >= 5).ToList();
        var own = subject.Samples.Where(g => g.Queue == queue).ToArray();
        if (own.Length < 5 || peers.Count < 2) return "本场同段位可比样本不足";
        return $"本局其他{tier}玩家 {peers.Count} 人  ·  近期平均胜率 {peers.Average(Rate):F0}%  ·  差值 {Rate(own)-peers.Average(Rate):+0;-0;0} 个百分点";
    }

    internal static string[] Abilities(int id, Func<int, Champion?>? lookup)
    {
        var roles = lookup?.Invoke(id)?.Roles;
        bool Has(string label)
        {
            if (Traits[label].Contains(id)) return true;
            bool Role(string name) => roles?.Contains(name, StringComparer.OrdinalIgnoreCase) == true;
            return label switch
            {
                "前排" => Role("tank"),
                "持续输出" => Role("marksman"),
                "魔法" => Role("mage") && !Traits["物理"].Contains(id),
                "物理" => Role("marksman") && !Traits["魔法"].Contains(id),
                _ => false
            };
        }
        return Traits.Keys.Where(Has).ToArray();
    }

    internal static Dictionary<string,int> Composition(IEnumerable<int> champions, Func<int, Champion?>? lookup)
    {
        var tags = champions.Where(c => c > 0).SelectMany(id => Abilities(id,lookup)).ToList();
        return Traits.Keys.ToDictionary(label => label, label => tags.Count(s => s == label));
    }

    public static string Lineup(IEnumerable<int> champions, Func<int, Champion?>? lookup = null)
    {
        var selected = champions.Where(c => c > 0).ToArray();
        var facts = Composition(selected,lookup).Select(t => (t.Key, Count:t.Value)).ToArray();
        var missing = facts.Where(f => f.Count == 0).Select(f => f.Key);
        return $"已选 {selected.Length} · " + string.Join("  ", facts.Where(f => f.Count > 0).Select(f => f.Key + f.Count)) +
            (missing.Any() ? "  待确认 " + string.Join("/", missing) : "");
    }
}
