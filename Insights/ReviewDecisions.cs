namespace League.Insights;

internal sealed record ReviewDecision(string Category, int Start, string Title, string Detail, Moment? Source = null)
{
    public override string ToString() => $"{Timeline.Clock(Start)}   {Category}   {Title}";
}

internal static class ReviewDecisions
{
    internal const string Caution = "同期经济变化包含其他事件。附近指距事件坐标不超过 3000，不能据此判断决策原因、责任或视野。";

    private static bool Nearby(Moment a, Moment b) =>
        a.Place is Point p && b.Place is Point q &&
        (long)(p.X-q.X)*(p.X-q.X) + (long)(p.Y-q.Y)*(p.Y-q.Y) <= 9_000_000;

    private static string Participation(Moment m) => m.Involved switch
    {
        true => "有本人记录",
        false => "未见本人记录",
        null => "本人参与未知"
    };

    internal static ReviewDecision[] Build(Game game, Timeline? data, IEnumerable<LaneSample> comparison)
    {
        if (data == null || !data.Matches(game)) return [];
        var result = new List<ReviewDecision>();
        var objectives = ReviewReport.Resources(data).Where(r => r.Goal.Time <= game.Seconds).ToArray();
        var fights = TimelineStudy.Fights(data).Where(f => f.Event.Time <= game.Seconds).ToArray();
        var deaths = TimelineStudy.Deaths(data).Where(d => d.Event.Time <= game.Seconds).ToArray();
        foreach (var sample in comparison.Where(s => s.Minute is 10 or 15 && s.Current.HasValue))
        {
            if (sample.Minute * 60 > game.Seconds || data.Lane(sample.Minute) is not { GoldLead: int lead } lane) continue;
            string history = sample.Count >= 5 && sample.Mean.HasValue
                ? $"同英雄同路同模式历史 {sample.Count} 场均值 {Timeline.Signed(sample.Mean)}，较均值 {Timeline.Signed(lead-sample.Mean)}。"
                : $"同英雄同路同模式历史仅 {sample.Count} 个有效时点，未满 5 场不作评价。";
            var from = data.Lane(10);
            string change = sample.Minute == 15 && from?.GoldLead is int start
                ? $"\r\n10 至 15 分钟经济差变化 {Timeline.Signed(lead-start)}。结合兵线和回城记录核对补给时机。"
                : "\r\n结合兵线、支援与回城时机核对对位差距。";
            result.Add(new("对线", lane.Time, $"对位经济 {Timeline.Signed(lead)}",
                $"本人减同路对手    补刀差 {Timeline.Signed(lane.CsLead)}    经验差 {Timeline.Signed(lane.XpLead)}\r\n{history}{change}"));
        }

        foreach (var c in data.Changes(TimelineMetric.团队经济差).Where(c => c.End <= game.Seconds && c.Delta != 0)
            .OrderByDescending(c => Math.Abs(c.Delta)).Take(5))
        {
            int before = c.Lead - c.Delta;
            var turn = (before, c.Lead) switch
            {
                (<0, >0) => "反超", (>0, <0) => "被反超", _ => "波动"
            };
            int kills = deaths.Count(x => x.Event.Time > c.Start && x.Event.Time <= c.End);
            int battles = fights.Count(f => f.Event.Time <= c.End && (f.Event.End ?? f.Event.Time) > c.Start);
            int goals = objectives.Count(x => x.Goal.Time > c.Start && x.Goal.Time <= c.End);
            result.Add(new("经济", c.Start, $"{turn} {Timeline.Signed(c.Delta)}",
                $"团队经济差    {Timeline.Clock(c.Start)} {Timeline.Signed(before)} → {Timeline.Clock(c.End)} {Timeline.Signed(c.Lead)}\r\n" +
                $"区间内记录    本人死亡 {kills} 次    资源 {goals} 项    重叠估算团战 {battles} 场\r\n取相邻采样变化绝对值前五。核对该时段的兵线、资源和击杀交换。"));
        }

        // Limit the interactive list for malformed imports. Normal timelines have far fewer events.
        foreach (var clip in deaths.Take(100))
        {
            var d = clip.Event;
            var fight = fights.FirstOrDefault(f => f.Event.Time <= d.Time && f.Event.End >= d.Time && Nearby(d,f.Event));
            var target = objectives.Where(r => Math.Abs(r.Goal.Time-d.Time) <= 30 && Nearby(d,r.Goal))
                .MinBy(r => Math.Abs(r.Goal.Time-d.Time));
            string context = fight == null ? "未匹配到同位置范围的估算团战。" :
                $"附近估算团战    {fight}。核对进场顺序和退场时机。";
            string goal = target == null ? "前后 30 秒未匹配到有坐标的附近资源。" :
                $"附近目标    {Timeline.Clock(target.Goal.Time)} {target.Goal.Caption}。核对争夺和撤退路线。";
            result.Add(new("死亡", d.Time, clip.GoldChange <= -1000 ? "同期经济大幅回落" :
                fight != null ? "团战范围内" : target != null ? "资源附近" : "回看现场",
                $"{clip.Economics}\r\n{context}\r\n{goal}\r\n" +
                (d.Place == null ? "死亡坐标缺失，无法核对位置。\r\n" : "") +
                "回看前 10 秒，确认退路和队友距离后再手动分类。", d));
        }
        foreach (var r in objectives.Take(100))
        {
            var goal = r.Goal;
            var other = goal.AlliedObjective is bool side
                ? objectives.Where(x => x.Goal.AlliedObjective == !side && Math.Abs(x.Goal.Time-goal.Time) <= 30)
                    .MinBy(x => Math.Abs(x.Goal.Time-goal.Time)) : null;
            string exchange = other == null ? "未找到前后 30 秒内归属相反的资源记录。" :
                $"同期另一方获得    {Timeline.Clock(other.Goal.Time)} {other.Goal.Caption}。核对两处资源取舍。";
            result.Add(new("资源", goal.Time, goal.Caption,
                $"{r}\r\n{Participation(goal)}    ·    {exchange}\r\n回看争夺前的站位与集合时机，核对是否有安全的交换机会。", goal));
        }
        foreach (var clip in fights.Take(100))
        {
            var f = clip.Event;
            int count = objectives.Count(r => r.Goal.Time >= (f.End ?? f.Time) && r.Goal.Time <= (f.End ?? f.Time)+45 && Nearby(r.Goal,f));
            string question = clip.NetKills switch
            {
                > 0 when clip.GoldChange < 0 => "净击杀占优但同期经济差回落，检查其他区域的资源交换。",
                < 0 => "净击杀落后，核对进场次序、人数和退路。",
                _ => "回看团战前的集合时机与团后的资源选择。"
            };
            result.Add(new("团战", f.Time, $"净击杀 {Timeline.Signed(clip.NetKills)}",
                $"估算团战    {clip}    ·    {Participation(f)}\r\n{clip.Economics}\r\n" +
                $"结束后 45 秒内附近有坐标的资源记录 {count} 项。{question}", f));
        }
        return result.OrderBy(x => x.Start).ToArray();
    }
}
