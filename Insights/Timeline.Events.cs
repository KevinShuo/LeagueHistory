using Newtonsoft.Json.Linq;

namespace League.Insights;

internal sealed partial class Timeline
{
    private sealed record Kill(int Time, Point Place, bool AlliedDeath, int[] Players);

    private void AddEvent(int time, JObject e, int self, Dictionary<int, Peer> roster, List<Kill> kills)
    {
        var type = e["type"]?.ToString() ?? e["eventType"]?.ToString();
        int killer = Num(e["killerId"]) ?? 0;
        var attacker = roster.GetValueOrDefault(killer);
        var position = e["position"] as JObject;
        Point? point = Num(position?["x"]) is int x and <= 20000 && Num(position?["y"]) is int y and <= 20000
            ? new Point(x, y) : null;
        bool? Ally(int? team) => team is > 0 ? roster.Values.FirstOrDefault(p => p.TeamId == team)?.Ally : null;
        static string Side(bool? ally) => ally switch { true => "我方", false => "敌方", _ => "阵营未知" };
        string Name(int id) => id == self ? "本人" : roster.GetValueOrDefault(id) is Peer peer
            ? $"{(peer.Ally ? "我方" : "敌方")} {peer.Hero}" : id > 0 ? $"参赛者 #{id}" : "非英雄";
        switch (type)
        {
            case "CHAMPION_KILL":
                if (Num(e["victimId"]) is not int victim || victim <= 0) break;
                var assists = (e["assistingParticipantIds"] as JArray)?.Select(Num).OfType<int>().Where(i => i > 0).ToArray() ?? [];
                var kind = victim == self ? MomentKind.死亡 : killer == self ? MomentKind.击杀 :
                    assists.Contains(self) ? MomentKind.助攻 : MomentKind.交锋;
                Events.Add(new(time, kind, $"{Name(killer)}  →  {Name(victim)}", point));
                if (point is Point spot && roster.TryGetValue(victim, out var target) && attacker != null && attacker.Ally != target.Ally)
                    kills.Add(new(time, spot, target.Ally, [killer, victim, .. assists]));
                break;
            case "ELITE_MONSTER_KILL":
                var monster = e["monsterType"]?.ToString() switch
                {
                    "RIFTHERALD" => "峡谷先锋", "BARON_NASHOR" => "纳什男爵", "HORDE" => "虚空巢虫",
                    "ATAKHAN" => "厄塔汗", "DRAGON" => e["monsterSubType"]?.ToString() switch
                    {
                        "ELDER_DRAGON" => "远古巨龙", "AIR_DRAGON" => "云端亚龙", "FIRE_DRAGON" => "炼狱亚龙",
                        "WATER_DRAGON" => "海洋亚龙", "EARTH_DRAGON" => "山脉亚龙", "HEXTECH_DRAGON" => "海克斯科技亚龙",
                        "CHEMTECH_DRAGON" => "炼金科技亚龙", _ => "小龙"
                    }, _ => "史诗野怪"
                };
                bool? allied = Ally(Num(e["killerTeamId"]) ?? attacker?.TeamId);
                Events.Add(new(time, MomentKind.目标, $"{Side(allied)}击杀{monster}", point, AlliedObjective: allied));
                break;
            case "BUILDING_KILL":
                string lane = e["laneType"]?.ToString() switch
                {
                    "TOP_LANE" => "上路", "MID_LANE" => "中路", "BOT_LANE" => "下路", _ => ""
                };
                string structure = e["buildingType"]?.ToString() switch
                {
                    "INHIBITOR_BUILDING" => "水晶", "TOWER_BUILDING" => "防御塔", _ => "建筑"
                };
                bool? destroyed = Ally(Num(e["teamId"]));
                Events.Add(new(time, MomentKind.目标, $"{Side(destroyed)}{lane}{structure}被摧毁", point,
                    AlliedObjective: !destroyed));
                break;
            case "ITEM_PURCHASED" or "ITEM_SOLD" or "ITEM_UNDO" when Num(e["participantId"]) == self:
                var action = type switch { "ITEM_PURCHASED" => "购买", "ITEM_SOLD" => "卖出", _ => "撤销交易" };
                int? item = Num(e["itemId"]);
                if (type == "ITEM_UNDO") item = Num(e["beforeId"]) is int before and > 0 ? before : Num(e["afterId"]);
                if (item > 0 || type == "ITEM_UNDO") Events.Add(new(time, MomentKind.出装, action, Item: item > 0 ? item : null));
                break;
        }
    }

    private void AddSwings()
    {
        var changes = new List<Moment>();
        foreach (var (a, b) in Frames.Zip(Frames.Skip(1)))
        {
            if (b.Time - a.Time is < 1 or > 90 || b.TeamLead - a.TeamLead is not int delta || delta == 0) continue;
            changes.Add(new(b.Time, MomentKind.经济,
                $"自 {Clock(a.Time)} 团队经济差变化 {Signed(delta)}    当前 {Signed(b.TeamLead)}", Swing: delta));
        }
        Events.AddRange(changes.OrderByDescending(e => Math.Abs(e.Swing!.Value)).Take(3));
    }

    // Cluster by both map position and elapsed time, even when another lane is fighting.
    private void AddFights(IEnumerable<Kill> kills, Dictionary<int, Peer> roster, int self)
    {
        static bool Near(Point a, Point b) => Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2) <= 3000 * 3000;
        var clusters = new List<List<Kill>>();
        foreach (var kill in kills)
        {
            var group = clusters.LastOrDefault(c => kill.Time - c[^1].Time <= 20 && kill.Time - c[0].Time <= 40 &&
                Near(c[0].Place, kill.Place));
            if (group == null) clusters.Add([kill]);
            else group.Add(kill);
        }
        var objectives = Events.Where(e => e.Kind == MomentKind.目标 && e.Place.HasValue).OrderBy(e => e.Time).ToList();
        foreach (var c in clusters.Where(c => c.Count >= 3))
        {
            var ids = c.SelectMany(k => k.Players).Distinct().Where(roster.ContainsKey).ToArray();
            if (ids.Count(id => roster[id].Ally) < 2 || ids.Count(id => !roster[id].Ally) < 2) continue;
            int losses = c.Count(k => k.AlliedDeath), scored = c.Count - losses;
            bool involved = ids.Contains(self);
            string me = involved ? "有本人记录" : "未见本人记录";
            // A nearby objective is context, not proof that a fight caused its capture.
            var nearby = objectives.Where(e => e.Time >= c[0].Time - 20 && e.Time <= c[^1].Time + 45 &&
                Near(e.Place!.Value, c[0].Place)).ToList();
            foreach (var objective in nearby) objectives.Remove(objective);
            var detail = nearby.Count == 0 ? "" : "    ·    附近 " +
                string.Join("、", nearby.Take(3).Select(e => $"{Clock(e.Time)} {e.Caption}")) +
                (nearby.Count > 3 ? $" 等 {nearby.Count} 项" : "");
            Events.Add(new(c[0].Time, MomentKind.团战, $"至 {Clock(c[^1].Time)}    我方 {scored} 杀 {losses} 死    {me}（估算）{detail}",
                Kills: scored, Losses: losses, End: c[^1].Time, Involved: involved));
        }
    }

    internal string ResourceSummary()
    {
        var goals = Events.Where(e => e.Kind == MomentKind.目标).ToArray();
        var fights = Events.Where(e => e.Kind == MomentKind.团战).ToArray();
        return $"目标    我方 {goals.Count(e => e.AlliedObjective == true)}    敌方 {goals.Count(e => e.AlliedObjective == false)}" +
            $"    未知 {goals.Count(e => e.AlliedObjective == null)}    ·    估算团战 {fights.Length} 次" +
            $"    含本人记录 {fights.Count(e => e.Involved == true)} 次";
    }
}
