using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace League.Insights;

internal record FrameStats(int? Gold, int? Cs, int? Xp, int? Level);
internal enum TimelineMetric { 团队经济差, 对位经济差, 对位补刀差, 对位经验差 }
internal record TimelineFrame(int Time, FrameStats Mine, int? TeamLead, FrameStats? Opponent)
{
    [JsonIgnore] public int? GoldLead => Mine.Gold - Opponent?.Gold;
    [JsonIgnore] public int? CsLead => Mine.Cs - Opponent?.Cs;
    [JsonIgnore] public int? XpLead => Mine.Xp - Opponent?.Xp;
    internal int? Lead(TimelineMetric metric) => metric switch
    {
        TimelineMetric.对位补刀差 => CsLead,
        TimelineMetric.对位经济差 => GoldLead,
        TimelineMetric.对位经验差 => XpLead,
        _ => TeamLead
    };
}

internal enum MomentKind { 击杀, 死亡, 助攻, 交锋, 目标, 出装, 团战, 经济 }
internal record Moment(int Time, MomentKind Kind, string Caption, Point? Place = null,
    int? Swing = null, int? Kills = null, int? Losses = null, int? Item = null, int? End = null,
    bool? AlliedObjective = null, bool? Involved = null)
{
    public override string ToString() => $"{Timeline.Clock(Time)}    {Kind}     {Caption}" +
        (Item is int item ? $"  {FormMain.Globals.resLoading?.GetItemById(item)?.Name ?? $"#{item}"}" : "");
}

[JsonObject(MemberSerialization.OptIn)]
internal sealed partial class Timeline
{
    private sealed record MatchKey(long Id, string Owner, string Platform, int Participant, int Team, int Duration);
    private static MatchKey Key(Game g) => new(g.Id, g.OwnerId, g.Platform, g.ParticipantId, g.TeamId, g.Seconds);
    [JsonProperty] private MatchKey Match { get; init; } = null!;
    [JsonProperty] internal List<TimelineFrame> Frames { get; } = [];
    [JsonProperty] internal List<Moment> Events { get; } = [];
    [JsonProperty] internal string? Opponent { get; private init; }
    internal int Duration => Match.Duration;
    internal bool Matches(Game game) => Match == Key(game);
    internal bool ValidCache()
    {
        static bool Bounded(FrameStats s) => s.Gold is not (< 0 or > 1000000) && s.Cs is not (< 0 or > 2000000) &&
            s.Xp is not (< 0 or > 1000000) && s.Level is not (< 0 or > 1000000);
        return Frames.Count <= 1500 && Events.Count <= 30000 && Events.Count + Frames.Count > 0 &&
            Frames.All(f => f?.Mine != null && f.Time >= 0 && f.Time <= Duration + 15 && Bounded(f.Mine) &&
                (f.Opponent == null || Bounded(f.Opponent)) && f.TeamLead is not (< -100000000 or > 100000000)) &&
            Events.All(e => e != null && e.Time >= 0 && e.Time <= Duration + 15 && Enum.IsDefined(e.Kind) &&
                e.Place is not ({ X: < 0 or > 20000 } or { Y: < 0 or > 20000 }));
    }
    internal TimelineFrame? Lane(int minute) => Frames.Where(f => Math.Abs(f.Time - minute * 60) <= 3)
        .MinBy(f => Math.Abs(f.Time - minute * 60));
    internal static string Clock(int t) => $"{t / 60:00}:{t % 60:00}";
    internal static string Signed(int? n) => n?.ToString("+0;-0;0") ?? "—";
    internal Moment[] Highlights => Events.Where(e => e.Kind is MomentKind.死亡 or MomentKind.经济 or MomentKind.团战)
        .GroupBy(e => e.Kind).SelectMany(g => g.Take(8)).OrderBy(e => e.Time).ToArray();

    private static int? Num(JToken? t) => t?.Type is JTokenType.Integer or JTokenType.String &&
        int.TryParse(t.ToString(), out var n) && n is >= 0 and <= 100000000 ? n : null;

    private static int ResolveSelf(Game game, JObject root, JObject info, bool fromClient)
    {
        if (!Game.Known(game.OwnerId)) throw new InvalidDataException("旧档案缺少账号标识，请重新同步此局。");
        var meta = root["metadata"] as JObject;
        var match = meta?["matchId"]?.ToString();
        var id = info["gameId"]?.ToString();
        string expected = game.Id.ToString();
        if ((!fromClient && match == null && id == null) || (id != null && id != expected) ||
            (match != null && (match.Split('_')[^1] != expected ||
            (game.Platform.Length > 0 && !match.Equals($"{game.Platform}_{expected}", StringComparison.OrdinalIgnoreCase)))))
            throw new InvalidDataException("对局编号或大区不符，请选择本局的时间线。");

        var participants = (info["participants"] as JArray)?.OfType<JObject>().ToArray();
        int self = game.ParticipantId;
        if (participants != null)
        {
            var me = participants.Where(p => p["puuid"]?.ToString() == game.OwnerId).ToArray();
            if (me.Length != 1 || Num(me[0]["participantId"]) is not (> 0 and <= 100) ||
                participants.Count(p => Num(p["participantId"]) == Num(me[0]["participantId"])) != 1 ||
                (self > 0 && self != Num(me[0]["participantId"])))
                throw new InvalidDataException("时间线中的账号或参赛位置与档案不符。");
            self = Num(me[0]["participantId"])!.Value;
        }
        if (meta?["participants"] is JArray ids)
        {
            int[] places = ids.Select((p, i) => p.ToString() == game.OwnerId ? i + 1 : 0).Where(i => i > 0).ToArray();
            if (places.Length != 1 || (self > 0 && places[0] != self))
                throw new InvalidDataException("时间线参与者与档案不符。");
            self = places[0];
        }
        else if (!fromClient && participants == null)
            throw new InvalidDataException("时间线缺少参与者，无法验证账号。");
        if (self is <= 0 or > 100) throw new InvalidDataException("缺少本人参赛编号，请重新同步或导入 Match-v5 时间线。");
        return self;
    }

    internal static Timeline Read(Game game, JObject root, bool fromClient = false)
    {
        var info = root["info"] as JObject ?? root;
        int self = ResolveSelf(game, root, info, fromClient);
        if (info["frames"] is not JArray { Count: > 0 and <= 1500 } rows)
            throw new InvalidDataException("未找到有效的时间线帧。");
        var ids = ((root["metadata"] as JObject)?["participants"] as JArray)?.Values<string>().ToList();
        if (ids != null && game.Peers.Any(p => p.ParticipantId > 0 && p.ParticipantId <= ids.Count &&
            Game.Known(ids[p.ParticipantId - 1]) && p.Id != ids[p.ParticipantId - 1]))
            throw new InvalidDataException("时间线参赛编号与档案不符，无法确认对位。");
        var roster = game.Peers.Select(p => p.ParticipantId <= 0 && ids != null
                ? p with { ParticipantId = ids.IndexOf(p.Id) + 1 } : p)
            .Where(p => p.ParticipantId is > 0 and <= 100)
            .Append(new Peer(game.OwnerId, "", game.Hero, true, null, game.ChampionId, game.Role, self, game.TeamId))
            .GroupBy(p => p.ParticipantId).Where(g => g.Count() == 1).ToDictionary(g => g.Key, g => g.First());
        if (!roster.ContainsKey(self)) throw new InvalidDataException("参赛编号重复，请重新同步。");
        bool twoTeams = roster.Count == game.PlayerCount && roster.Values.Select(p => p.TeamId).Distinct().Count() == 2 &&
            roster.Values.All(p => p.TeamId > 0);
        var opponents = roster.Values.Where(p => !p.Ally && p.Role == game.Role && game.Role is not ("" or "未知")).ToArray();
        var opponent = opponents.Length == 1 ? opponents[0] : null;
        var data = new Timeline { Opponent = opponent?.Hero, Match = Key(game) };
        var kills = new List<Kill>();
        int last = -1, eventCount = 0;
        foreach (var row in rows.OfType<JObject>())
        {
            if (Num(row["timestamp"]) is not int ms || ms < last || ms > (game.Seconds + 15) * 1000)
                throw new InvalidDataException("帧时间与本局不符。");
            last = ms;
            if (row["participantFrames"] is JObject players)
            {
                FrameStats? ReadPlayer(int pid)
                {
                    if (players[pid.ToString()] is not JObject p ||
                        (p["participantId"] != null && Num(p["participantId"]) != pid)) return null;
                    int? Stat(string key) => Num(p[key]) is int v and <= 1000000 ? v : null;
                    return new(Stat("totalGold"), Stat("minionsKilled") + Stat("jungleMinionsKilled"), Stat("xp"), Stat("level"));
                }
                if (ReadPlayer(self) is { } mine)
                {
                    int? lead = null;
                    if (twoTeams && players.Count == roster.Count)
                    {
                        lead = 0;
                        foreach (var (pid, person) in roster)
                            lead += (person.Ally ? 1 : -1) * ReadPlayer(pid)?.Gold;
                    }
                    data.Frames.Add(new(ms / 1000, mine, lead, opponent == null ? null : ReadPlayer(opponent.ParticipantId)));
                }
            }
            if (row["events"] is not JArray events) continue;
            eventCount += events.Count;
            if (eventCount > 20000) throw new InvalidDataException("时间线事件过多。");
            foreach (var e in events.OfType<JObject>())
            {
                if (Num(e["timestamp"]) is not int stamp || stamp > (game.Seconds + 15) * 1000) continue;
                if (e["gameId"] != null && e["gameId"]!.ToString() != game.Id.ToString())
                    throw new InvalidDataException("事件中的对局编号与档案不符。");
                data.AddEvent(stamp / 1000, e, self, roster, kills);
            }
        }
        if (data.Frames.Count + data.Events.Count == 0) throw new InvalidDataException("本局没有可分析的时间线。");
        data.AddSwings();
        data.AddFights(kills.OrderBy(k => k.Time), roster, self);
        // Preserve purchase/sale/undo order when several events share a second.
        var ordered = data.Events.OrderBy(e => e.Time).ToArray();
        data.Events.Clear();
        data.Events.AddRange(ordered);
        return data;
    }
}
