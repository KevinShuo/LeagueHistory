using League.Models;

namespace League.Insights;

internal record OverlayData(string Name, string Recent, string Champion, string History, bool Self,
    string Id = "", IEnumerable<Game>? Matches = null)
{
    internal int HeroId { get; init; }
    internal string Hero { get; init; } = "";
    internal string Lane { get; init; } = "未知";
    internal Action? OpenHistory { get; init; }
    internal Action? OpenSkills { get; init; }
    private string Compact { get; init; } = "";
    private string Streak { get; init; } = "";
    internal string Mastery { get; init; } = "";
    internal string Performance { get; init; } = "";
    internal int Queue { get; init; }
    internal List<Game> RecentGames { get; init; } = [];

    internal static OverlayData Describe(PlayerMatchInfo info, int hero, ArchiveData archive, string? account,
        string heroName = "待选", string lane = "未知", int queue = 0, bool checkHistory = true)
    {
        string id = info.Player.Puuid ?? "";
        bool self = Game.Known(account) && account == id;
        // Archive.Load returns newest first. Only sort the relevant window together with live samples.
        bool InQueue(Game g) => g.Id > 0 && (queue <= 0 || g.Queue == queue);
        var games = info.Samples.Where(InQueue).Concat(self ? archive.Games.Where(InQueue).Take(20) : [])
            .DistinctBy(g => g.Id).OrderByDescending(g => g.At).ThenByDescending(g => g.Id).Take(20).ToList();
        static string Rate(List<Game> sample) => sample.Count == 0 ? "暂无样本" :
            $"{sample.Count} 场 {sample.Count(g => g.Win)} 胜 · KDA {sample.Average(g => g.Kda):0.0}";
        var streak = string.Join(" ", games.Take(5).Select(g => g.Win ? "胜" : "负"));
        var recent = games.Count == 0 ? "近期暂无样本" : $"近 {Rate(games)}   {streak}";
        long points = info.Player.TopMasteries?.Find(m => m.ChampionId == hero)?.ChampionPoints ?? 0;
        string mastery = points <= 0 ? "熟练度未知" : points >= 10000 ? $"熟练度 {points/10000d:0.0}万" : $"熟练度 {points}";
        string performance = hero > 0 ? Rate(games.Where(g => g.ChampionId == hero).ToList()) : "英雄待选";
        var champion = hero > 0 ? $"本局英雄   {performance}   {mastery}" : "英雄待选";
        string rank = queue == 440 ? info.Player.FlexRank : info.Player.SoloRank;
        if (string.IsNullOrWhiteSpace(rank)) rank = "段位未知";
        else if (queue is not (420 or 440)) rank = "单双 " + rank;
        string wins = games.Count == 0 ? "暂无样本" :
            $"{games.Count}场 {games.Count(g => g.Win) * 100d/games.Count:0}%";
        var history = "";
        if (checkHistory && Game.Known(id) && !self)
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
        return new(info.Player.GameName ?? "", recent, champion, history, self,id,
            self ? archive.Games.Concat(info.Samples) : info.Samples)
        {
            HeroId = hero, Hero = heroName, Lane = lane, Mastery = mastery, Performance = performance,
            Queue = queue, RecentGames = games,
            Compact = $"{heroName}   {rank}   {wins}", Streak = streak.Replace(" ", "")
        };
    }

    internal static List<BattleRow>[] Group(List<BattleRow> rows, OverlayPlan? plan = null)
    {
        List<BattleRow>[] groups = [[], [], [], [], []];
        var mode = plan?.Mode ?? OverlayMode.Full;
        bool Details(int index) => plan?.Parts[index].Details ?? true;
        Color gold = Controls.ThemeDrawing.Gold;
        int team = -1;
        foreach (var row in rows)
        {
            if (row.Heading)
            {
                ++team;
                if (mode == OverlayMode.Full && (team < 2 || Details(4))) groups[4].Add(row);
                if (team < 2)
                {
                    var label = mode switch
                    {
                        OverlayMode.Compact => "段位  ·  胜率  ·  近况（左侧最新）",
                        OverlayMode.Matchup => "本局英雄  ·  交手按本方胜负",
                        _ => "近期表现"
                    };
                    groups[team].Add(row with { Text = (team == 0 ? "我方   ·   " : "对方   ·   ") + label });
                }
                continue;
            }
            if (team is < 0 or > 1) continue;
            var p = row.Data;
            if (p == null) { groups[team].Add(row); continue; }
            if (mode == OverlayMode.Compact)
            {
                groups[team].Add(row with { Text = p.Compact + (Details(team) ? "   " + p.Streak : "") });
                continue;
            }
            groups[team].Add(row with { Subtext = Details(team) ? p.Champion : "" });
            if (mode != OverlayMode.Full) continue;
            if (p.Self)
            {
                groups[3].Add(new($"我的战绩  ·  {p.Name}", gold,true,null));
                groups[3].Add(new(p.Recent,Color.WhiteSmoke,false,row.Click));
                if (Details(3)) groups[3].Add(new(p.Champion,Color.WhiteSmoke,false,row.Click));
            }
            if (p.History.Length > 0)
                groups[2].Add(new($"{(team == 0 ? "友" : "敌")}   {p.Name}    {p.History}", team == 0 ? Color.Turquoise : Color.LightSalmon, false,p.OpenHistory ?? row.Click));
        }
        if (mode == OverlayMode.Duel) Duel(groups,Details);
        if (mode == OverlayMode.Matchup) Pair(groups,Details);
        for (int i = 0; i < 2; i++)
            if (groups[i].Count <= 1) groups[i].Add(new("等待客户端提供玩家信息",Color.Silver,false,null));
        if (mode != OverlayMode.Full) return groups;
        for (int side = 0; side < 2 && side < groups[4].Count; side++)
        {
            string phases = PhaseSummary(groups[side].Select(r => r.Data).OfType<OverlayData>());
            groups[4][side] = groups[4][side] with { Subtext = phases };
        }
        // Count each game once even when the two players' sample windows overlap.
        var friends = groups[0].Select(r => r.Data).OfType<OverlayData>().Where(p => !p.Self && Game.Known(p.Id));
        var opponents = groups[1].Select(r => r.Data).OfType<OverlayData>().Where(p => Game.Known(p.Id)).ToArray();
        foreach (var friend in friends.Where(_ => Details(2)))
        foreach (var enemy in opponents)
        {
            var result = HeadToHead(friend,enemy);
            if (result.Length == 0) continue;
            groups[2].Add(new($"{friend.Name}  对  {enemy.Name}    {result}",
                Color.WhiteSmoke,false,null));
        }
        groups[2].Insert(0,new("历史相遇   ·   我的胜负 / 对阵以左方为准",gold,true,null));
        if (groups[2].Count == 1) groups[2].Add(new("暂无已确认的相遇记录",Color.Silver,false,null));
        if (groups[3].Count == 0) groups[3].Add(new("等待识别我的英雄与战绩",gold,true,null));
        groups[4].Insert(0,new("阵容摘要",gold,true,null));
        return groups;
    }

    internal static string PhaseSummary(IEnumerable<OverlayData> team)
    {
        var tags = team.Where(p => p.HeroId > 0).Select(p => DraftCoverage.Abilities(p.HeroId,null)).ToArray();
        string[] phases = ["前期","中期","后期"];
        int known = tags.Count(row => row.Any(phases.Contains));
        if (tags.Length == 0) return "强势期 · 等待选择英雄";
        if (known == 0) return "强势期 · 暂无可用标签";
        return "强势期   " + string.Join("   ",phases.Select(phase => $"{phase} {tags.Count(row => row.Contains(phase))}")) +
            $"   · 已识别 {known}/{tags.Length}";
    }

    internal static (BattleRow? Me,BattleRow? Rival) ResolveDuel(List<BattleRow>[] groups)
    {
        var mine = groups[0].Where(r => r.Data?.Self == true).ToArray();
        var me = mine.Length == 1 ? mine[0] : null;
        string lane = me?.Data?.Lane ?? "";
        bool known = lane is "上路" or "打野" or "中路" or "下路" or "辅助";
        var rivals = groups[1].Where(r => r.Data?.Lane == lane).ToArray();
        var rival = known && rivals.Length == 1 && groups[0].Count(r => r.Data?.Lane == lane) == 1
            ? rivals[0] : null;
        return (me,rival);
    }

    private static void Duel(List<BattleRow>[] groups,Func<int,bool> details)
    {
        var (me,rival) = ResolveDuel(groups);
        for (int side = 0; side < 2; side++)
        {
            var row = side == 0 ? me : rival;
            var group = groups[side];
            group.Clear();
            var color = side == 0 ? Color.Turquoise : Color.LightSalmon;
            string title = side == 0 ? "我的英雄" : "对位英雄";
            if (row?.Data is not { } p)
            {
                group.Add(new(title + "  ·  待确认",color,true,null));
                group.Add(new("等待客户端确认身份和双方分路",Color.Silver,false,null));
                continue;
            }
            group.Add(new($"{title}  ·  {p.Lane}    {p.Hero}    {p.Name}",color,true,row.Click));
            group.Add(new($"{p.Mastery}    {p.Performance}",Color.WhiteSmoke,false,row.Click,p));
            group.Add(new(p.Recent,Color.WhiteSmoke,false,row.Click));
            if (details(side))
            {
                string history = me?.Data is { } a && rival?.Data is { } b ? HeadToHead(a,b) : "";
                group.Add(new(history.Length == 0 ? "暂无已确认的交手记录" : $"我方交手 {history}",
                    Controls.ThemeDrawing.Gold,false,rival?.Data?.OpenHistory));
            }
            if (p.OpenSkills != null) group.Add(new("查看英雄资料与技能  ›",color,false,p.OpenSkills));
        }
    }

    internal static string HeadToHead(OverlayData player, OverlayData other)
    {
        if (!Game.Known(player.Id) || !Game.Known(other.Id) || player.Id == other.Id) return "";
        static IEnumerable<Game> Against(OverlayData a,OverlayData b) =>
            (a.Matches ?? []).Where(g => g.Id > 0 && g.Peers.Any(p => !p.Ally && p.Id == b.Id));
        var encounters = Against(player,other).Select(g => (g.Id,g.Win))
            .Concat(Against(other,player).Select(g => (g.Id,Win: !g.Win))).DistinctBy(g => g.Id).ToList();
        int wins = encounters.Count(g => g.Win);
        return encounters.Count == 0 ? "" : $"{wins}胜{encounters.Count-wins}负";
    }

    private static void Pair(List<BattleRow>[] groups,Func<int,bool> details)
    {
        // Only unique client assignments establish a lane. Keep unknowns visible without guessing an opponent.
        var teams = groups.Take(2).Select(g => g.Where(r => !r.Heading).ToList()).ToArray();
        foreach (var group in groups.Take(2)) group.RemoveAll(r => !r.Heading);
        void Add(int side,BattleRow row,BattleRow? other)
        {
            if (row.Data is not { } p) { groups[side].Add(row); return; }
            string history = other?.Data is { } opponent ? HeadToHead(p,opponent) : "";
            string result = history.Length > 0 ? "交手 " + history : other == null ? "对位待确认" : "暂无交手记录";
            groups[side].Add(row with
            {
                Text = $"{p.Lane}   {p.Hero}   {p.Mastery}   {p.Name}",
                Subtext = p.Performance + (details(side) ? "    " + result : "")
            });
        }
        foreach (var lane in new[] { "上路", "打野", "中路", "下路", "辅助" })
        {
            var slots = teams.Select(t => t.Where(r => r.Data?.Lane == lane).ToList()).ToArray();
            if (slots.Any(t => t.Count != 1)) continue;
            for (int i = 0; i < 2; i++)
            {
                var row = slots[i][0];
                Add(i,row,slots[1-i][0]);
                teams[i].Remove(row);
            }
        }
        for (int i = 0; i < 2; i++)
            foreach (var row in teams[i]) Add(i,row,null);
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
                    i == 3 ? "同队 1胜0负  交手 1胜1负    09/20" : "",i == 1 && team == "我方")
                    {
                        Hero = "示例英雄", Lane = role, Mastery = "熟练度 3.8万", Performance = "6 场 4 胜 · KDA 4.1",
                        Compact = "示例英雄   钻石 III   20场 55%", Streak = "胜负胜胜负"
                    }));
            }
        }
        return list;
    }
}
