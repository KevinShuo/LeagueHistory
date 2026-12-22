using League.Models;

namespace League.Insights;

internal sealed record OverlayBoardStyle(string? Monitor=null,Rectangle Bounds=default,
    int Alpha=96,int FontSize=10,int Split=46)
{
    internal OverlayBoardStyle Fit(Rectangle area,Size minimum)
    {
        int width = Math.Clamp(Bounds.Width,Math.Min(area.Width,minimum.Width),area.Width);
        int height = Math.Clamp(Bounds.Height,Math.Min(area.Height,minimum.Height),area.Height);
        return this with
        {
            Bounds = new(Math.Clamp(Bounds.Left,area.Left,area.Right-width),
                Math.Clamp(Bounds.Top,area.Top,area.Bottom-height),width,height),
            Alpha = Math.Clamp(Alpha,50,100), FontSize = Math.Clamp(FontSize,9,16), Split = Math.Clamp(Split,30,70)
        };
    }
}

internal sealed record OverlaySide(OverlayData Player,Portrait? Radar,string Pool,string Form);

internal sealed record OverlayComparison(OverlaySide? Mine,OverlaySide? Rival,string History,string[] Phases)
{
    internal static OverlayComparison Read(List<BattleRow> rows)
    {
        List<BattleRow>[] teams = [[],[]];
        int side = -1;
        foreach (var row in rows)
        {
            if (row.Heading) side++;
            else if (side is 0 or 1 && row.Data != null) teams[side].Add(row);
        }
        var (left,right) = OverlayData.ResolveDuel(teams);
        var me = left?.Data;
        var enemy = right?.Data;
        string history = me != null && enemy != null ? OverlayData.HeadToHead(me,enemy) : "";
        return new(ReadSide(me),ReadSide(enemy),
            history.Length > 0 ? "历史交手  ·  我方 "+history : "暂无已确认交手",
            teams.Select(team => OverlayData.PhaseSummary(team.Select(r => r.Data!))).ToArray());
    }

    private static OverlaySide? ReadSide(OverlayData? player)
    {
        if (player == null) return null;
        if (player.Queue <= 0) return new(player,null,"模式待确认","模式待确认");
        var info = new PlayerMatchInfo { Samples=player.RecentGames };
        using var icons = info.HeroIcons;
        var recent = info.Samples.Where(g => g.ChampionId>0 && g.Queue==player.Queue).ToArray();
        var heroes = recent.GroupBy(g => g.ChampionId).OrderByDescending(g => g.Count()).Take(3)
            .Select(g => $"{FormMain.Globals.resLoading.GetChampionById(g.Key)?.Name ?? g.First().Hero} {g.Count()}");
        string form = string.Join(" ",recent.Take(5).Select(g => g.Win ? "胜" : "负"));
        return new(player, player.Lane is "" or "未知" ? null : Portrait.Read(info,player.Queue,player.Lane),
            string.Join("  ·  ",heroes.DefaultIfEmpty("暂无样本")),
            recent.Length == 0 ? "暂无样本" : $"{recent.Length} 场  {recent.Count(g => g.Win)*100d/recent.Length:0}%    {form}");
    }
}
