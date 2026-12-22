using League.Models;

namespace League.Insights;

internal record OverlayData(string Name, string Recent, string Champion, string History, bool Self,
    string Id = "", List<Game>? Matches = null)
{
    internal static OverlayData Describe(PlayerMatchInfo info, int hero, ArchiveData archive, string? account)
    {
        string id = info.Player.Puuid ?? "";
        bool self = Game.Known(account) && account == id;
        var games = info.Samples.Concat(self ? archive.Games : [])
            .DistinctBy(g => g.Id).OrderByDescending(g => g.At).Take(20).ToList();
        static string Rate(List<Game> sample) => sample.Count == 0 ? "暂无样本" :
            $"{sample.Count} 场 {sample.Count(g => g.Win)} 胜 · KDA {sample.Average(g => g.Kda):0.0}";
        var streak = string.Join(" ", games.Take(5).Select(g => g.Win ? "胜" : "负"));
        var recent = games.Count == 0 ? "近期暂无样本" : $"近 {Rate(games)}   {streak}";
        var champion = hero > 0 ? $"本局英雄   {Rate(games.Where(g => g.ChampionId == hero).ToList())}" : "英雄待选";
        var history = "";
        if (Game.Known(id) && !self)
        {
            var records = archive.Meetings(id).ToArray();
            if (records.Length > 0)
            {
                string Side(bool ally)
                {
                    var list = records.Where(m => m.Player.Ally == ally).ToArray();
                    return list.Length == 0 ? "" :
                        (ally ? "同队 " : "交手 ") + $"{list.Count(m => m.Game.Win)}胜{list.Count(m => !m.Game.Win)}负";
                }
                history = $"{Side(true)}  {Side(false)}   {records.Max(m => m.Game.At):MM/dd}".Trim();
            }
        }
        return new(info.Player.GameName ?? "", recent, champion, history, self,id,games);
    }

    internal static List<BattleRow>[] Group(List<BattleRow> rows)
    {
        List<BattleRow>[] groups = [[], [], [], [], []];
        Color gold = Controls.ThemeDrawing.Gold;
        int team = -1;
        foreach (var row in rows)
        {
            if (row.Heading)
            {
                groups[4].Add(row);
                if (++team < 2) groups[team].Add(row with { Text = team == 0 ? "我方   ·   近期表现" : "对方   ·   近期表现" });
                continue;
            }
            if (team is < 0 or > 1) continue;
            var p = row.Data;
            groups[team].Add(row);
            if (p == null) continue;
            if (p.Self)
            {
                groups[3].Add(new($"我的战绩  ·  {p.Name}", gold,true,null));
                groups[3].Add(new(p.Recent,Color.WhiteSmoke,false,row.Click));
                groups[3].Add(new(p.Champion,Color.WhiteSmoke,false,row.Click));
            }
            if (p.History.Length > 0)
                groups[2].Add(new($"{(team == 0 ? "友" : "敌")}   {p.Name}    {p.History}", team == 0 ? Color.Turquoise : Color.LightSalmon, false,row.Click));
        }
        for (int i = 0; i < 2; i++)
            if (groups[i].Count <= 1) groups[i].Add(new("等待客户端提供玩家信息",Color.Silver,false,null));
        // Count each game once even when the two players' sample windows overlap.
        var friends = groups[0].Select(r => r.Data).OfType<OverlayData>().Where(p => !p.Self && Game.Known(p.Id));
        var opponents = groups[1].Select(r => r.Data).OfType<OverlayData>().Where(p => Game.Known(p.Id)).ToArray();
        foreach (var friend in friends)
        foreach (var enemy in opponents)
        {
            var encounters = (friend.Matches ?? []).Where(g => g.Peers.Any(p => !p.Ally && p.Id == enemy.Id))
                .Select(g => (g.Id,g.Win)).Concat((enemy.Matches ?? [])
                    .Where(g => g.Peers.Any(p => !p.Ally && p.Id == friend.Id)).Select(g => (g.Id,Win: !g.Win)))
                .DistinctBy(g => g.Id).ToList();
            if (encounters.Count == 0) continue;
            groups[2].Add(new($"{friend.Name}  对  {enemy.Name}    {encounters.Count(g => g.Win)}胜{encounters.Count(g => !g.Win)}负",
                Color.WhiteSmoke,false,null));
        }
        groups[2].Insert(0,new("历史相遇   ·   我的胜负 / 对阵以左方为准",gold,true,null));
        if (groups[2].Count == 1) groups[2].Add(new("暂无已确认的相遇记录",Color.Silver,false,null));
        if (groups[3].Count == 0) groups[3].Add(new("等待识别我的英雄与战绩",gold,true,null));
        groups[4].Insert(0,new("阵容摘要",gold,true,null));
        return groups;
    }

    internal static List<BattleRow> Sample()
    {
        List<BattleRow> list = [];
        foreach (var team in new[] { "我方", "对方" })
        {
            list.Add(new(team + "    示例预览 · 前排 2   远程 3", team == "我方" ? Color.Turquoise : Color.LightSalmon, true, null));
            int i = 0;
            foreach (string role in new[] { "上路", "打野", "中路", "下路", "辅助" })
            {
                string name = "玩家 " + ++i;
                list.Add(new($"  72 分   {role}   英雄 · {name}    20 场 55% · KDA 3.5", Color.WhiteSmoke, false, null,
                    new(name,"近 20 场 11 胜 · KDA 3.5   胜 负 胜 胜 负","本局英雄   6 场 4 胜 · KDA 4.1",
                    i == 3 ? "同队 1胜0负  交手 1胜1负    09/20" : "",i == 1 && team == "我方")));
            }
        }
        return list;
    }
}
