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
        bool? Participation()
        {
            if (killer == self) return true;
            if (e["assistingParticipantIds"] is not JArray assists) return null;
            if (assists.Any(id => Num(id) == self)) return true;
            if (attacker == null || assists.Any(id => Num(id) is not int pid || !roster.ContainsKey(pid))) return null;
            return false;
        }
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
                Events.Add(new(time, MomentKind.目标, $"{Side(allied)}击杀{monster}", point,
                    AlliedObjective: allied, Involved: Participation()));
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
                    AlliedObjective: !destroyed, Involved: Participation()));
                break;
            case "ITEM_PURCHASED" or "ITEM_SOLD" or "ITEM_UNDO" when Num(e["participantId"]) == self:
                var action = type switch { "ITEM_PURCHASED" => "购买", "ITEM_SOLD" => "卖出", _ => "撤销交易" };
                int? item = Num(e["itemId"]);
                if (type == "ITEM_UNDO") item = Num(e["beforeId"]) is int before and > 0 ? before : Num(e["afterId"]);
                if (item > 0 || type == "ITEM_UNDO") Events.Add(new(time, MomentKind.出装, action, Item: item > 0 ? item : null));
                break;
        }
    }

    internal record LeadChange(int Start, int End, int Lead, int Delta);

    internal IEnumerable<LeadChange> Changes(TimelineMetric metric)
    {
        foreach (var (a, b) in Frames.Zip(Frames.Skip(1)))
        {
            if (b.Time - a.Time is < 1 or > 90 || a.Lead(metric) is not int left || b.Lead(metric) is not int right)
                continue;
            yield return new(a.Time, b.Time, right, right - left);
        }
    }

    private void AddSwings()
    {
        foreach (var c in Changes(TimelineMetric.团队经济差).Where(c => c.Delta != 0)
            .OrderByDescending(c => Math.Abs(c.Delta)).Take(3))
            Events.Add(new(c.End, MomentKind.经济,
                $"自 {Clock(c.Start)} 团队经济差变化 {Signed(c.Delta)}    当前 {Signed(c.Lead)}", Swing: c.Delta));
    }

    internal record DeathWindow(int Start, int End, int Death, Moment[] Records)
    {
        internal string Summary()
        {
            string Side(string label, IEnumerable<Moment> actions)
            {
                var rows = actions.ToArray();
                if (rows.Length == 0) return label + "    无相关事件记录";
                var objectives = rows.Where(e => e.Kind == MomentKind.目标).ToArray();
                int unknown = objectives.Count(e => e.AlliedObjective == null);
                return $"{label}    本人 {rows.Count(e => e.Kind == MomentKind.击杀)} 杀 {rows.Count(e => e.Kind == MomentKind.助攻)} 助" +
                    $"    ·    目标  我方 {objectives.Count(e => e.AlliedObjective == true)}  敌方 {objectives.Count(e => e.AlliedObjective == false)}" +
                    (unknown > 0 ? $"  不明 {unknown}" : "") +
                    $"    ·    其他交锋 {rows.Count(e => e.Kind == MomentKind.交锋)}";
            }
            return Side($"{Clock(Death)} 死亡前", Records.Where(e => e.Time < Death)) + "\r\n" +
                Side($"{Clock(Death)} 死亡后", Records.Where(e => e.Time > Death));
        }
    }

    internal DeathWindow? AroundDeath(int second)
    {
        var death = Events.Where(e => e.Kind == MomentKind.死亡).MinBy(e => Math.Abs(e.Time - second));
        if (death == null) return null;
        int start = Math.Max(0, death.Time - 30), end = Math.Min(Duration, death.Time + 30);
        return new(start, end, death.Time, Events.Where(e => e.Time >= start && e.Time <= end &&
            e.Kind is not (MomentKind.团战 or MomentKind.经济)).ToArray());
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
                Place: c[0].Place, Kills: scored, Losses: losses, End: c[^1].Time, Involved: involved));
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
