namespace League.Insights;

internal sealed record OverlayProfile(bool Ally, OverlayData Player, Portrait? Portrait, int HeroGames,
    int HeroWins, string Pool, double? Trend, Action? Open)
{
    internal string Side => !Ally ? "敌" : Player.Self ? "我" : "友";
    internal string Sample => Player.HeroId <= 0 ? "待选" : HeroGames == 0 ? "—" : $"{HeroWins}/{HeroGames}";
    internal string Change => Trend?.ToString("+0.0;-0.0;0") ?? "—";
    internal string Explanation => Portrait == null ? "等待客户端确认模式及分路。" :
        $"{Player.Lane} · {Player.Hero}    同路 {Portrait.Count} 场    {Player.Mastery}    最近常用    {Pool}" +
        Environment.NewLine + string.Join(Environment.NewLine, Portrait.Axes.Select(axis =>
            $"{axis.Name}    {axis.Value}    {axis.Count} 场    {axis.Rule}"));

    internal static OverlayProfile Read(bool ally, OverlayData data, Action? open)
    {
        // Keep the same rolling mode window as the cards before applying the assigned lane filter.
        var recent = data.RecentGames.Where(g => g.Id > 0 && g.ChampionId > 0 && g.Queue == data.Queue)
            .DistinctBy(g => g.Id).OrderByDescending(g => g.At).ThenByDescending(g => g.Id).Take(20).ToArray();
        Portrait? portrait = data.Queue > 0 && DraftPreset.Lanes.Contains(data.Lane)
            ? Insights.Portrait.FromSamples(recent,data.Lane) : null;
        var sample = portrait?.Trend.Reverse().ToArray() ?? [];
        var hero = sample.Where(p => p.Game.ChampionId == data.HeroId).ToArray();
        string pool = string.Join("、",sample.GroupBy(x => x.Game.ChampionId).OrderByDescending(g => g.Count())
            .Take(3).Select(g => $"{g.First().Game.Hero} {g.Count()} 场").DefaultIfEmpty("无记录"));
        double? trend = sample.Length >= 10
            ? sample.Take(5).Average(g => g.Score) - sample.Skip(5).Take(5).Average(g => g.Score) : null;
        return new(ally,data,portrait,hero.Length,hero.Count(p => p.Game.Win),pool,trend,open);
    }
}

internal sealed record OverlayLane(string Lane, OverlayProfile? Ally, OverlayProfile? Enemy,
    string State, string Evidence, string Response, int? Gap = null)
{
    internal static OverlayLane Read(string lane, OverlayProfile[] team)
    {
        var group = team.Where(p => p.Player.Lane == lane).ToArray();
        var ours = group.Where(p => p.Ally).ToArray();
        var theirs = group.Where(p => !p.Ally).ToArray();
        var a = ours.Length == 1 ? ours[0] : null;
        var b = theirs.Length == 1 ? theirs[0] : null;
        OverlayLane Pending(string why) => new(lane,a,b,why,"—","—");
        if (ours.Length > 1 || theirs.Length > 1) return Pending("分路冲突");
        if (a == null || b == null) return Pending("分路待确认");
        if (a.Player.Queue <= 0 || a.Player.Queue != b.Player.Queue) return Pending("模式待确认");
        if (Game.Known(a.Player.Id) && a.Player.Id == b.Player.Id) return Pending("身份冲突");
        if (a.Portrait == null || b.Portrait == null) return Pending("缺少画像");
        var axes = a.Portrait.Axes.Zip(b.Portrait.Axes)
            .Where(x => x.First.Score.HasValue && x.Second.Score.HasValue)
            .Select(x => (Ours:x.First, Enemy:x.Second, Gap:x.Second.Score!.Value-x.First.Score!.Value))
            .OrderByDescending(x => x.Gap).ToArray();
        if (axes.Length == 0) return Pending("可比样本不足");
        var (mine,other,gap) = axes[0];
        string action = other.Name switch
        {
            "对线" => "留意兵线位置，提前布置河道视野",
            "发育" => "及时回防兵线，减少漏接资源",
            "输出" => "先确认输出位，再安排侧翼和保护",
            "生存" => "追击前确认退路，避免深入无视野区域",
            "团战" => "提前报点，等队友到齐再接团",
            _ => lane == "辅助" ? "结伴排眼，提前争夺河道视野" : "资源刷新前先处理兵线，提前落位"
        };
        string evidence = $"{other.Name}    {mine.Score} / {other.Score} 分    {mine.Count} / {other.Count} 场";
        return new(lane,a,b,gap >= 15 ? $"关注{other.Name} +{gap}" : "未达提示线",
            evidence,gap >= 15 ? action : "按实际局势判断",gap);
    }
}

internal sealed record OverlayThreat(OverlayProfile[] Profiles, OverlayLane[] Lanes, DraftPressure[] Threats)
{
    internal static OverlayThreat Read(IEnumerable<BattleRow> rows)
    {
        List<OverlayProfile> players = [];
        int side = -1;
        foreach (var row in rows)
        {
            if (row.Heading) { side++; continue; }
            if (side is 0 or 1 && row.Data is { } data) players.Add(OverlayProfile.Read(side == 0,data,row.Click));
        }
        var group = players.ToArray();
        var lanes = DraftPreset.Lanes.Select(lane => OverlayLane.Read(lane,group)).ToArray();
        IEnumerable<int> Heroes(bool ally) => group.Where(p => p.Ally == ally).Select(p => p.Player.HeroId);
        string Name(int id) => group.First(p => p.Player.HeroId == id).Player.Hero;
        var threats = DraftPressure.Read(Heroes(true),Heroes(false),id => DraftCoverage.Abilities(id,null),Name);
        return new(group,lanes,threats);
    }
}
