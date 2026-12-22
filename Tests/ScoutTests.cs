using League.Insights;
using League.Models;

namespace League.Tests;

internal static class ScoutTests
{
    private static void Check(bool ok, string label)
    {
        if (!ok) throw new InvalidOperationException("Scout " + label);
        Console.WriteLine("PASS " + label);
    }

    private static Game Match(int index) => new()
    {
        Id = 500 + index, At = new DateTime(2026, 12, 20, 22, 0, 0).AddMinutes(-index * 48),
        Queue = 420, Role = "中路", Hero = "安妮", ChampionId = 1, Win = index < 8,
        Kills = 4, Deaths = 3, Assists = 7, Seconds = 2220, GoldDiffAt15 = 400,
        CsMin = 7.8, GoldMin = 400, Participation = .70, DamageShare = .30,
        GoldShare = .23, VisionMin = .7, Objectives = 240,
        Peers =
        [
            new("a", "队友", "李青", true, null, 64, "打野"),
            new("b", "搭档", "金克丝", true, true, 222, "下路"),
            new("c", "对手", "阿狸", false, null, 103, "中路")
        ]
    };

    internal static void Run()
    {
        var draft = new DraftState(420, "中路", 1, [64, 222], [54, 117], []);
        var plan = Draft.Analyze(draft, [], []);
        Check(plan.Traits.SequenceEqual(["前期", "后期", "开团", "控制", "保护", "持续输出"]) &&
            plan.Ours[0] > 0 && plan.Ours[1] > 0 && plan.Ours[5] > 0 &&
            plan.Theirs[2] > 0 && plan.Theirs[3] > 0 && plan.Theirs[4] > 0,
            "both draft teams distinguish early, late, engage, control, peel and sustained damage");
        var history = Enumerable.Range(0, 10).Select(Match).ToList();
        history.AddRange([Match(0), Match(10) with { Queue = 440 }, Match(11) with { Role = "上路" }]);
        var picks = Draft.Analyze(draft, history, []);
        Check(picks.Picks.Single().Reason.Contains("配合 8/10"),
            "multiple matching allies contribute only one win per game in the selected lane and queue");
        var exact = draft with { Enemies = [54, 103], EnemyRoles = ["中路", "未知"] };
        Check(Draft.Analyze(exact, history, []).Counters.Length == 0,
            "a confirmed enemy role takes precedence over unassigned players");
        var otherLane = draft with { Enemies = [103], EnemyRoles = ["上路"] };
        Check(Draft.Analyze(otherLane, history, []).Counters.Length == 0,
            "historical fallback excludes a revealed opponent on another lane");
        Check(picks.Partners.Length == 2 && picks.Partners.All(x => x.Stat.StartsWith("10 场 8 胜")) &&
            picks.Partners.All(x => !x.Title.Contains("阿狸")) && picks.Picks[0].Confidence == "样本较多",
            "pairing history lists each ally and excludes enemies");
        var practice = Draft.Analyze(draft with { Self = 0, Bans = [1] },
            history.Append(Match(14) with { ChampionId = 25, Hero = "莫甘娜" }), []);
        Check(practice.Pool is { Tried: 2, Regular: 1, Available: 0 } &&
            practice.Pool.Practice.Contains("莫甘娜") && practice.Picks.Single().Confidence == "样本少",
            "pool depth excludes unavailable regulars and suggests a playable backup");
        using var view = new DraftWindow(_ => picks, () => true);
        view.UpdatePlan();
        var sheet = view.Controls.OfType<ScrollableControl>().Single();
        Check(sheet.AccessibleName?.Contains("安妮 + 李青") == true && sheet.AccessibleName.Contains("英雄池"),
            "draft screen exposes pairing evidence and practice to assistive technology");
        CheckPatch();

        var info = new PlayerMatchInfo { Samples = history };
        var report = Scouting.Player(info, 1, 420, "中路");
        Check(new[] { "英雄专精", "发挥稳定", "后期胜率高", "参团积极", "发育扎实", "连续作战", "固定搭档" }
            .All(report.Detail.Contains), "scouting identifies supported playstyle, late-game and session tags");
        var interrupted = new PlayerMatchInfo
        {
            Samples = [Match(0), Match(1) with { Queue = 440 }, Match(2), Match(3), Match(4)]
        };
        var shortReport = Scouting.Player(interrupted, 1, 420, "中路");
        Check(!shortReport.Detail.Contains("连续作战") && !shortReport.Detail.Contains("后期胜率高") &&
            !shortReport.Detail.Contains("发挥稳定"), "other queues break sessions and thin samples suppress tags");
        using var host = new FormMain();
        using var card = new Controls.PlayerCardControl { CurrentChampionId = 1, Lane = "中路" };
        host.BindBadge(card, info);
        Check(card.Badge!.Text.Contains("本英雄 11 场") && card.Badge.Text.Contains("英雄专精") &&
            card.Badge.AccessibleDescription?.Contains("六维") == true, "player card leads to the six-axis portrait");
        card.CurrentChampionId = 25;
        host.RefreshBadge(card);
        Check(card.Badge.Text.Contains("本英雄 0 场") && !card.Badge.Text.Contains("英雄专精"),
            "changing champion immediately replaces personal champion evidence");

        var portrait = Portrait.Read(info, 420, "中路");
        Check(portrait.Axes.Length == 6 && portrait.Axes.All(axis => axis.Count == 10 && axis.Score is >= 0 and <= 100) &&
            portrait.Trend.Length == 10 && portrait.Trend[0].Game.Id == 509 && portrait.Trend[^1].Game.Id == 500,
            "radar and chronological trend use the same deduplicated role and queue");
        var partial = new PlayerMatchInfo
        {
            Samples = Enumerable.Range(0, 24).Select(i => Match(i) with
            {
                GoldDiffAt15 = i < 4 ? -100 : null,
                Objectives = null, Role = "辅助", VisionMin = 1.8, GoldMin = 300
            }).ToList()
        };
        var support = Portrait.Read(partial, 420, "辅助");
        Check(support.Axes.Single(x => x.Name == "对线") is { Count: 4, Score: null } &&
            support.Axes.Single(x => x.Name == "资源控制") is { Score: > 0, Count: 24 } &&
            support.Trend.Length == 20 && support.Trend[0].Game.Id == 519,
            "unscored thin lane axis, support vision proxy and recent trend cap");
        var empty = Portrait.Read(partial, 440, "辅助");
        Check(empty.Axes.All(x => x.Count == 0 && !x.Score.HasValue) && empty.Trend.Length == 0,
            "another queue never fills missing radar data or trend points");
        var varied = new PlayerMatchInfo
        {
            Samples = Enumerable.Range(0, 20).Select(i => Match(i) with
            {
                Win = i % 3 != 0, Kills = i < 5 ? 9 : i * 5 % 12, Assists = i * 7 % 11,
                Deaths = i < 5 ? 2 : 2 + i % 6, Participation = i < 5 ? .81 : .34 + i % 5 * .1,
                DamageShare = i < 5 ? .33 : .14 + i % 4 * .04, GoldMin = 320 + i * 37 % 145,
                GoldDiffAt15 = 800 - 80 * i, At = Match(i).At.AddDays(-i / 3)
            }).ToList()
        };
        var trend = Portrait.Read(varied, 420, "中路");
        var rebound = Scouting.Player(varied, 1, 420, "中路");
        Check(rebound.Highlights.Contains("状态回升") && trend.Trend[^1].Score > trend.Trend[0].Score,
            "recent performance increase matches the direction of the plotted trend");
        Capture(rebound, trend, true, "portrait");
        Capture(Scouting.Player(partial, 1, 420, "辅助"), support, false, "portrait-partial");
        Capture(Scouting.Player(partial, 1, 440, "辅助"), empty, true, "portrait-empty");
    }

    private static void CheckPatch()
    {
        var draft = new DraftState(420, "中路", 0, [], [], []);
        var history = Enumerable.Range(0, 10).SelectMany(i =>
        {
            var match = Match(i) with { Win = i >= 5, Patch = i < 5 ? "26.24" : "26.23" };
            return new[] { match, match with { Id = i + 900, ChampionId = 25, Hero = "莫甘娜", Win = i < 5 } };
        }).ToList();
        history.AddRange([Match(-1) with { Queue = 440, Patch = "26.25" }, Match(-2) with { Role = "上路", Patch = "26.25" }]);
        var ranked = Draft.Analyze(draft, history, []);
        Check(ranked.Picks[0].Title == "莫甘娜" && ranked.Picks[0].Evidence.Contains("26.24") &&
            ranked.Picks[0].Evidence.Contains("5 场 5 胜"), "latest recorded patch breaks a tie only within the same role and queue");
        var legacy = Draft.Analyze(draft, history.Select(g => g with { Patch = "" }), []);
        var unknown = Draft.Analyze(draft with { Lane = "未知" }, history.Where(g => g.Role == "中路"), []);
        Check(legacy.Picks[0].Title == "安妮" && legacy.Picks.SequenceEqual(unknown.Picks),
            "missing patch or unassigned role preserves the original recommendation");
        using var window = new DraftWindow(_ => ranked, () => true)
        {
            StartPosition = FormStartPosition.Manual, Location = new Point(-32000, -32000)
        };
        window.Show();
        Application.DoEvents();
        using var image = new Bitmap(window.Width, window.Height);
        window.DrawToBitmap(image, new Rectangle(Point.Empty, image.Size));
        if (Environment.GetEnvironmentVariable("LEAGUE_TEST_IMAGES") is string output)
            image.Save(Path.Combine(output, "draft-patch.png"));
        Check(window.Controls.OfType<ScrollableControl>().Single().AccessibleName?.Contains("26.24") == true,
            "draft recommendation communicates the recorded patch");
        window.Hide();
    }

    private static void Capture(Report report, Portrait sample, bool dark, string name)
    {
        using var dialog = new PortraitWindow("示例玩家", report, sample, "尚无相遇记录", dark)
        {
            StartPosition = FormStartPosition.Manual,
            Location = new Point(-32000, -32000)
        };
        dialog.Show();
        Application.DoEvents();
        using var image = new Bitmap(dialog.Width, dialog.Height);
        dialog.DrawToBitmap(image, new Rectangle(Point.Empty, image.Size));
        if (Environment.GetEnvironmentVariable("LEAGUE_TEST_IMAGES") is string output)
            image.Save(Path.Combine(output, name + ".png"));
        Check(dialog.Controls.OfType<TextBox>().Any(t => t.ReadOnly && t.Text.Contains("尚无相遇记录")) &&
            dialog.Controls.OfType<Button>().Any(b => b.DialogResult == DialogResult.OK) &&
            dialog.Controls.Cast<Control>().Any(c => c.AccessibleName?.Contains("资源控制") == true),
            "portrait renders evidence, axes and note shortcut for " + name);
        dialog.Hide();
    }
}
