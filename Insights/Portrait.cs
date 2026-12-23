using League.Models;

namespace League.Insights;

internal record PortraitAxis(string Name, int Count, int? Score, string Value, string Rule);
internal record PortraitPoint(Game Game, int Score);
internal record Portrait(string Lane, int Count, PortraitAxis[] Axes, PortraitPoint[] Trend)
{
    internal static Portrait Read(PlayerMatchInfo info, int queue, string lane)
        => FromSamples(Scouting.Samples(info, queue).Mode,lane);

    internal static Portrait FromSamples(Game[] games, string lane)
    {
        if (lane is "" or "未知") lane = "全部分路";
        if (lane != "全部分路") games = games.Where(g => g.Role == lane).ToArray();
        // Local display scales, not population percentiles. The endpoints and
        // measurements are shown verbatim alongside each axis.
        var (income, damage, deaths, participation, resource) = lane switch
        {
            "辅助" => (340, .20, 4.0, .85, 2.5),
            "打野" => (460, .30, 3.5, .80, 1200d),
            "下路" => (520, .38, 3.0, .75, 750d),
            "中路" => (500, .35, 3.0, .75, 550d),
            "上路" => (480, .32, 3.5, .70, 650d),
            _ => (480, .32, 3.5, .75, 650d)
        };

        PortraitAxis Axis(string name, Func<Game, double?> metric, string description, string format,
            double low, double high)
        {
            var values = games.Select(metric).OfType<double>().Where(double.IsFinite).ToArray();
            double? mean = values.Length > 0 ? values.Average() : null;
            int? score = values.Length < 5 ? null :
                (int)Math.Round(100 * Math.Clamp((mean!.Value - low) / (high - low), 0, 1));
            string rule = $"按有效场次均值换算，{low.ToString(format)} 对应 0 分，{high.ToString(format)} 对应 100 分";
            return new(name, values.Length, score, $"{description}  {mean?.ToString(format) ?? "—"}", rule);
        }
        PortraitAxis[] axes =
        [
            Axis("对线", g => g.Seconds >= 900 ? g.GoldDiffAt15 : null, "15 分钟经济差", "+0;-0;0", -1000, 1000),
            Axis("发育", g => g.GoldMin, "分均金币", "F0", 0, income),
            Axis("输出", g => g.DamageShare, "伤害占比", "P0", 0, damage),
            Axis("生存", g => g.Seconds > 0 ? g.Deaths * 600d / g.Seconds : null, "每 10 分钟死亡", "F1", deaths, 0),
            Axis("团战", g => g.Participation, "参团率", "P0", 0, participation),
            lane == "辅助" ? Axis("资源控制", g => g.VisionMin, "分均视野", "F1", 0, resource)
                : Axis("资源控制", g => g.Objectives, "分均目标伤害", "F0", 0, resource)
        ];
        var trend = games.Take(20).Reverse().Select(g => new PortraitPoint(g, Scouting.Single(g))).ToArray();
        return new(lane, games.Length, axes, trend);
    }
}
