using System.Text;

namespace League.Insights;

internal static class ReviewReport
{
    internal static Game[] History(Game game, IReadOnlyList<Game> games) =>
        !Game.Known(game.OwnerId) || game.ChampionId <= 0 ? [] :
        games.Where(g => g.Id != game.Id && g.At < game.At && g.Queue == game.Queue &&
            g.Platform == game.Platform && g.OwnerId == game.OwnerId && g.ChampionId == game.ChampionId)
            .OrderByDescending(g => g.At).DistinctBy(g => g.Id).Take(20).ToArray();

    internal sealed record Resource(Moment Goal, TimelineFrame? Before, TimelineFrame? After)
    {
        internal int? Change => After?.TeamLead - Before?.TeamLead;
        public override string ToString()
        {
            string span = Change == null ? "缺少连续采样" :
                $"{Timeline.Clock(Before!.Time)} {Timeline.Signed(Before.TeamLead)} → " +
                $"{Timeline.Clock(After!.Time)} {Timeline.Signed(After.TeamLead)}    变化 {Timeline.Signed(Change)}";
            return $"{Timeline.Clock(Goal.Time)}    {Goal.Caption}    ·    {span}";
        }
    }

    internal static IEnumerable<Resource> Resources(Timeline data)
    {
        // Require samples strictly on either side. A frame exactly at the event
        // may already include the bounty and cannot serve as the baseline.
        var frames = data.Frames.OrderBy(f => f.Time).ToArray();
        int i = 0;
        foreach (var goal in data.Events.Where(e => e.Kind == MomentKind.目标).OrderBy(e => e.Time))
        {
            while (i < frames.Length && frames[i].Time < goal.Time) i++;
            int j = i;
            while (j < frames.Length && frames[j].Time == goal.Time) j++;
            var before = i == 0 ? null : frames[i - 1];
            var after = j == frames.Length ? null : frames[j];
            bool continuous = before?.TeamLead != null && after?.TeamLead != null &&
                (j == i ? after.Time - before.Time <= 90 : j == i + 1 && frames[i].TeamLead.HasValue &&
                    goal.Time - before.Time <= 90 && after.Time - goal.Time <= 90);
            yield return continuous ? new(goal, before, after) : new(goal, null, null);
        }
    }

    internal static string Phases(Game game, Timeline? data)
    {
        if (data == null || !data.Matches(game))
            return "缺少时间线，无法核对对线过程、资源前后经济和顺逆风变化。\r\n" +
                "可在「比赛时间线」读取或导入本局数据。结算、同英雄对照和笔记仍可使用。";
        string Lane(int minute)
        {
            if (game.Seconds < minute * 60) return $"{minute}:00    比赛已结束";
            var frame = data.Lane(minute);
            if (frame?.Opponent == null) return $"{minute}:00    缺少明确对位或采样";
            return $"{Timeline.Clock(frame.Time)}    经济差 {Timeline.Signed(frame.GoldLead)}    " +
                $"补刀差 {Timeline.Signed(frame.CsLead)}    经验差 {Timeline.Signed(frame.XpLead)}";
        }
        var start = data.Lane(10);
        var end = game.Seconds >= 900 ? data.Lane(15) : null;
        var delta = end?.GoldLead - start?.GoldLead;
        var text = new StringBuilder().AppendLine("对线阶段    ·    本人减同路对手，缺失项显示为 —")
            .AppendLine(Lane(10)).AppendLine(Lane(15))
            .AppendLine($"10 至 15 分钟    经济差变化 {Timeline.Signed(delta)}    补刀差变化 {Timeline.Signed(end?.CsLead - start?.CsLead)}")
            .AppendLine(delta switch
            {
                > 0 => "相对经济改善，可结合补刀和击杀记录复查资源获取。",
                < 0 => "相对经济下滑，可回看回城时机、兵线与支援取舍。",
                0 => "两个时点经济差持平。",
                _ => "缺少可比采样，无法判断对线得失。"
            });
        text.AppendLine().AppendLine("胜负转折    ·    从 10:00 起，以团队经济差 1,000 金币为提示阈值");
        var extreme = data.Frames.Where(f => f.Time >= 600 && f.TeamLead.HasValue)
            .MaxBy(f => game.Win ? -f.TeamLead : f.TeamLead);
        if (extreme == null) text.AppendLine("缺少团队经济采样，无法判断顺逆风。");
        else if ((game.Win ? -extreme.TeamLead : extreme.TeamLead) >= 1000)
        {
            text.AppendLine($"{(game.Win ? "逆风获胜" : "顺风失利")}    {Timeline.Clock(extreme.Time)}    团队经济差 {Timeline.Signed(extreme.TeamLead)}");
            var change = data.Changes(TimelineMetric.团队经济差)
                .Where(c => c.Start >= extreme.Time && (game.Win ? c.Delta > 0 : c.Delta < 0))
                .MaxBy(c => Math.Abs(c.Delta));
            text.AppendLine(change == null ? "该时点后未记录到反向变化，建议结合录像核对。" :
                $"此后最大反向变化    {Timeline.Clock(change.Start)} – {Timeline.Clock(change.End)}    {Timeline.Signed(change.Delta)}");
        }
        else text.AppendLine("已有采样未达到逆转提示阈值。");
        text.AppendLine().AppendLine("资源前后    ·    我方团队经济减敌方")
            .AppendLine("取事件前后最近的连续采样，间隔不超过 90 秒。同期事件可能共用区间，变化不能归因于单项目标。");
        var goals = Resources(data).ToArray();
        if (goals.Length == 0) text.AppendLine("缺少资源事件记录。");
        foreach (var row in goals) text.AppendLine(row.ToString());
        return text.ToString();
    }

    internal static string[] Columns(Game g) =>
    [
        g.At.ToString("yyyy-MM-dd HH:mm"), g.Role, Timeline.Clock(g.Seconds), $"{g.Kills}/{g.Deaths}/{g.Assists}",
        g.Win ? "胜" : "负", g.Participation?.ToString("P1") ?? "—", g.CsMin?.ToString("0.0") ?? "—",
        g.GoldMin?.ToString("0") ?? "—", g.GoldDiffAt15?.ToString("+0;-0;0") ?? "—"
    ];

    internal static readonly string[] Headers = ["日期", "分路", "时长", "击杀/死/助", "胜负", "参团", "分均补刀", "分均经济", "15 分差"];

    // Export only deterministic local analysis. Private annotations and AI output
    // are deliberately not arguments to this projection.
    internal static void Export(string file, Game game, IReadOnlyList<Game> games, Timeline? data)
    {
        if (!string.Equals(Path.GetExtension(file), ".txt", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("请将复盘报告保存为 .txt 文本文件。");
        string stage = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var output = new StreamWriter(stage, false, new UTF8Encoding(true)))
                Write(output, game, games, data);
            File.Move(stage, file, true);
        }
        finally { if (File.Exists(stage)) File.Delete(stage); }
    }

    private static void Write(TextWriter output, Game game, IReadOnlyList<Game> games, Timeline? data)
    {
        output.WriteLine($"联盟视界 · 本地复盘    {game.Hero}    {game.Mode}    {(game.Win ? "胜利" : "失败")}");
        output.WriteLine(Review.Summary(game, games));
        output.WriteLine();
        output.WriteLine(Phases(game, data));
        output.WriteLine();
        output.WriteLine("同英雄同模式    ·    首行为本局，其后为此前至多 20 场");
        output.WriteLine(string.Join("    ", Headers));
        foreach (var g in History(game, games).Prepend(game)) output.WriteLine(string.Join("    ", Columns(g)));
    }
}
