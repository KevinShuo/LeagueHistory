using League.Insights;
using System.Drawing.Imaging;

namespace League.Tests;

internal static class ReviewChecks
{
    public static void Run()
    {
        static void Check(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException("复盘检查失败 " + message);
        }
        var game = new Game
        {
            Id = 984561237, At = new DateTime(2026, 10, 12, 1, 2, 3), Queue = 420, Seconds = 1902,
            Win = true, Kills = 9, Deaths = 2, Assists = 6, ChampionId = 43, Hero = "Karma", Role = "辅助",
            Participation = .75, DamageShare = .19, GoldShare = .13, VisionMin = 2,
            Peers = [new("PRIVATE_ID", "PRIVATE_NAME", "PRIVATE_HERO", true, false)]
        };
        var prior = Enumerable.Range(1, 41).Select(i => game with
        {
            Id = i, At = game.At.AddDays(-i), Deaths = i, Win = i % 2 == 0,
            Participation = i % 2 == 0 ? .4 : null
        }).ToList();
        List<Game> games = [game, prior[0], .. prior,
            game with { Id = 57, At = game.At.AddHours(1) },
            game with { Id = 58, At = game.At.AddHours(-1), Role = "中路" },
            game with { Id = 59, At = game.At.AddHours(-1), Queue = 450 }];
        var metrics = ReviewAnalysis.Compare(game, games);
        var deaths = metrics.Single(x => x.Name == "死亡次数");
        Check(deaths.Samples == 20 && deaths.Mean == 10.5, "只对比此前同模式同分路的 20 局");
        Check(metrics.Single(x => x.Name == "参团率").Samples == 10, "排除缺失值");
        Check(metrics.Single(x => x.Name == "分均补刀").Mean == null, "不可将未知当成 0");
        Check(Review.Summary(game, games).Contains("31:42"), "时长展示");
        Check(!Review.Summary(game, []).Contains("均值 0"), "首局无伪造均值");
        var body = ReviewAnalysis.Request(game, metrics);
        Check(new[] { "PRIVATE", "984561237", "Karma", "2026-10" }.All(x => !body.Contains(x)), "网络请求脱敏");
        var choice = ReviewAnalysis.Explain("""{"strength":4,"focus":2,"text":"第18分钟丢龙"}""", metrics);
        Check(choice.Contains("死亡次数") && choice.Contains("参团率") && !choice.Contains("丢龙"), "模型只能选择可验证的指标");
        bool rejected = false;
        try { ReviewAnalysis.Explain("""{"focus":3}""", metrics); }
        catch (InvalidDataException) { rejected = true; }
        Check(rejected, "拒绝无数据的建议");
        var one = new ReviewArt([game], "单局战报");
        var recent = new ReviewArt(prior, "近期战绩");
        var year = new ReviewArt(games, "年度总结");
        Check(one.Pages == 1 && recent.Pages == 2 && year.Pages == 1, "长图分页");
        foreach (var art in new[] { one, recent, year })
        {
            for (int i = 0; i < art.Pages; i++)
            {
                using var image = art.Render(i);
                using var stream = new MemoryStream();
                image.Save(stream, ImageFormat.Png);
                stream.Position = 0;
                using var decoded = new Bitmap(stream);
                Check(decoded.Width == 1080 && decoded.Height == image.Height, "PNG 无损导出");
            }
        }
    }
}
