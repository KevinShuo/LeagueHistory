using League.Models;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace League.Insights;

internal enum CoachPeriod { 本周, 上周, 最近20场 }
internal enum CoachStat { 每30分钟死亡, 参团率, 分均视野分, 分均补刀 }

internal sealed record CoachMetric(CoachStat Stat, double Mean, int Samples, double? Previous, int PreviousSamples)
{
    // Compare changes on a relative scale only within one queue and role.
    internal double? Change => Samples >= 3 && PreviousSamples >= 3 && Previous is > 0
        ? (Mean - Previous) / Previous * (Stat == CoachStat.每30分钟死亡 ? -1 : 1) : null;

    internal string Describe()
    {
        string Format(double n) => Stat == CoachStat.参团率 ? $"{n:P1}" : $"{n:0.##}";
        string baseline = Previous is double n ? $"{Format(n)}（{PreviousSamples} 场）" : "—";
        return $"{Stat}    {Format(Mean)}（{Samples} 场）    ·    上期 {baseline}";
    }

    internal string Practice => Stat switch
    {
        CoachStat.每30分钟死亡 => "进河道或交位移前，确认对方露头人数和退路。每局回看第一次阵亡前 10 秒，标记当时能否安全撤回。",
        CoachStat.参团率 => "队友准备抱团时，先比较双方到场人数，再决定支援或提示撤退。赛后选一波没赶上的交锋，核对出发时机。",
        CoachStat.分均视野分 => "准备争夺资源时，与队友同行布置入口视野。赛后记录一次未探明路线的进场，并对照参团率。",
        _ => "回城前先看下一波兵线或野区刷新，规划一条兼顾发育和支援的路线。赛后同时检查补刀和参团率。"
    };
}

internal sealed record CoachGroup(int Queue, string Role, int Count, int Wins, int PreviousCount,
    int PreviousWins, CoachMetric[] Metrics)
{
    public override string ToString() => $"{GameMod.GetModeName(Queue)}  ·  {Role}  ·  {Count} 场";
    internal bool CanAnalyze => Count >= 2 && Metrics.Any(m => m.Samples >= 2);
}

internal sealed record CoachReport(GrowthReport Summary, CoachGroup[] Groups);

internal static partial class Coach
{
    private static string Lane(string role) => role is "上路" or "打野" or "中路" or "下路" or "辅助" ? role : "未知";

    internal static CoachReport Build(IReadOnlyList<Game> games, DateTime date, CoachPeriod period)
    {
        var day = date.Date;
        if (games.Select(g => g.OwnerId).Where(Game.Known).Distinct().Skip(1).Any())
            return new(new("请选择单一账号", day, day, []), []);
        var all = games.Where(g => g.At.Date <= day && g.Id > 0 && g.Seconds is >= 300 and <= 21600)
            .OrderByDescending(g => g.At).DistinctBy(g => g.Id).ToArray();
        Game[] previous;
        GrowthReport summary;
        if (period == CoachPeriod.最近20场)
        {
            var latest = all.Take(20).ToArray();
            previous = all.Skip(20).Take(20).ToArray();
            summary = new("最近 20 场", latest.LastOrDefault()?.At.Date ?? day, latest.FirstOrDefault()?.At.Date ?? day, latest);
        }
        else
        {
            var week = Growth.Period(all, day, 1, null);
            summary = period == CoachPeriod.上周
                ? Growth.Period(all, week.Start.AddDays(-1), 1, null) with { Title = "上周" } : week;
            previous = Growth.Period(all, summary.Start.AddDays(-1), 1, null).Games;
        }
        var baseline = previous.ToLookup(g => (g.Queue, Role: Lane(g.Role)));
        var groups = summary.Games.GroupBy(g => (g.Queue, Role: Lane(g.Role)))
            .Select(group => Compare(group.Key.Queue, group.Key.Role, group.ToArray(), baseline[group.Key].ToArray()))
            .OrderByDescending(g => g.Count).ToArray();
        return new(summary, groups);
    }

    internal static CoachGroup Compare(int queue, string role, Game[] games, Game[] previous)
    {
        var metrics = new List<CoachMetric>();
        void Add(CoachStat stat)
        {
            double[] Valid(Game[] rows) => rows.Select(g => Read(stat,g)).OfType<double>().ToArray();
            var values = Valid(games);
            if (values.Length == 0) return;
            var prior = Valid(previous);
            metrics.Add(new(stat, values.Average(), values.Length, prior.Length > 0 ? prior.Average() : null, prior.Length));
        }
        Add(CoachStat.每30分钟死亡);
        Add(CoachStat.参团率);
        Add(CoachStat.分均视野分);
        if (role is not ("辅助" or "未知")) Add(CoachStat.分均补刀);
        return new(queue, role, games.Length, games.Count(g => g.Win), previous.Length, previous.Count(g => g.Win), [.. metrics]);
    }

    internal static double? Read(CoachStat stat, Game game)
    {
        double? value = stat switch
        {
            CoachStat.每30分钟死亡 when game.Seconds > 0 => 1800d * game.Deaths / game.Seconds,
            CoachStat.参团率 when game.Participation <= 1 => game.Participation,
            CoachStat.分均视野分 => game.VisionMin,
            CoachStat.分均补刀 => game.CsMin,
            _ => null
        };
        return value is >= 0 and < double.PositiveInfinity ? value : null;
    }

    internal static CoachMetric? Focus(CoachGroup group) =>
        group.Metrics.Where(m => m.Change < 0).MinBy(m => m.Change)
        ?? group.Metrics.FirstOrDefault(m => m.Stat == CoachStat.参团率 && m.Samples >= 2)
        ?? group.Metrics.FirstOrDefault();

    internal static string Local(CoachGroup group)
    {
        var valid = group.Metrics.Where(m => m.Change != null).ToArray();
        var focus = Focus(group);
        if (focus == null) return "暂无可核对的训练指标。";
        var strength = valid.Where(m => m != focus && m.Change > 0).MaxBy(m => m.Change);
        var context = valid.Length == 0 ? "可比样本不足，仅提供练习建议。" :
            strength != null ? $"相对亮点    {strength.Describe()}" : "本期没有其他明确提升的可比指标。";
        return $"{context}\r\n{Practice(focus)}";
    }

    private static string Practice(CoachMetric focus) =>
        $"接下来 3 场    ·    {focus.Stat}\r\n{focus.Practice}\r\n完成后再对照本期的{focus.Stat}。";

    internal static string Request(CoachGroup group)
    {
        if (!group.CanAnalyze) throw new InvalidDataException("至少需要同模式、同分路两场数据。");
        var data = new
        {
            模式编号 = group.Queue, 分路 = Lane(group.Role), 本期场次 = group.Count, 本期胜场 = group.Wins,
            上期场次 = group.PreviousCount, 上期胜场 = group.PreviousWins,
            指标 = group.Metrics.Select((m, i) => new
            {
                i, 名称 = m.Stat.ToString(), 本期均值 = m.Mean, 本期样本 = m.Samples, 上期均值 = m.Previous, 上期样本 = m.PreviousSamples
            })
        };
        const string prompt = """
            你是英雄联盟多局教练。按同模式同分路的两期汇总，挑选最值得练习的指标。
            参团率是 0 到 1 的比例，每 30 分钟死亡越低越好。不要推测单局事件或因果。
            只返回 JSON 对象。focus 必须是本期至少 2 场样本的指标 i。
            strength 仅能选与 focus 不同、两期样本均至少 3 场且改善的指标 i，否则填 null。
            """;
        return ReviewAnalysis.ChatRequest(prompt, JsonConvert.SerializeObject(data));
    }

    internal static string Explain(CoachGroup group, string response) => Selection(group,response).Text;

    internal static (CoachStat Stat,string Text) Selection(CoachGroup group, string response)
    {
        var result = JObject.Parse(response, new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
        CoachMetric? Selected(string name) => result[name]?.Type == JTokenType.Integer &&
            int.TryParse(result[name]?.ToString(), out int i) && i >= 0 && i < group.Metrics.Length ? group.Metrics[i] : null;
        if (Selected("focus") is not { Samples: >= 2 } focus) throw new InvalidDataException();
        var strength = Selected("strength");
        var positive = strength != focus && strength?.Change > 0 ? $"相对亮点    {strength.Describe()}\r\n" : "";
        return (focus.Stat,$"{positive}{Practice(focus)}");
    }
}
