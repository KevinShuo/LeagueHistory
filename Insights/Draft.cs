using League.Models;
using League.PrimaryElection;
using Newtonsoft.Json.Linq;

namespace League.Insights;

// Keep only public pick information. No player identifiers survive the snapshot.
internal sealed record DraftState(int Queue, string Lane, int Self, int[] Allies, int[] Enemies, int[] Bans)
{
    public static readonly DraftState Empty = new(0, "未知", 0, [], [], []);
    public string[] EnemyRoles { get; init; } = [];

    public static DraftState Read(JObject session, string? account)
    {
        static int Number(JToken? value) => int.TryParse(value?.ToString(), out int n) ? n : -1;
        static int Pick(JObject member) => Number(member["championId"]) is > 0 and int pick
            ? pick : Math.Max(0, Number(member["championPickIntent"]));
        var team = (session["myTeam"] as JArray)?.OfType<JObject>().ToArray() ?? [];
        var enemies = (session["theirTeam"] as JArray ?? []).OfType<JObject>().Where(m => Pick(m) > 0).ToArray();
        int cell = Number(session["localPlayerCellId"]);
        var self = team.FirstOrDefault(x => cell >= 0 && Number(x["cellId"]) == cell) ??
            team.FirstOrDefault(x => Game.Known(account) && x["puuid"]?.ToString() == account);
        var bans = session["bans"] as JObject;
        var blocked = new[] { "myTeamBans", "theirTeamBans" }
            .SelectMany(k => (bans?[k] as JArray ?? []).Select(Number))
            .Concat((session["actions"] as JArray ?? []).OfType<JArray>().SelectMany(round => round.OfType<JObject>())
                .Where(a => a["type"]?.ToString() == "ban" && a["completed"]?.ToString() == "True")
                .Select(a => Number(a["championId"])));
        return new(Math.Max(0, Number(session["queueId"])), Game.Lane(self?["assignedPosition"]?.ToString()),
            self == null ? 0 : Pick(self), team.Where(x => x != self).Select(Pick).Where(id => id > 0).ToArray(),
            enemies.Select(Pick).ToArray(), blocked.Where(id => id > 0).Distinct().ToArray())
            { EnemyRoles = enemies.Select(m => Game.Lane(m["assignedPosition"]?.ToString())).ToArray() };
    }
}

internal record DraftRow(string Title, string Stat, string Reason, string Confidence = "", string Evidence = "",
    string Version = "");
internal record DraftPool(int Tried, int Regular, int Available, string Practice)
{
    public string Summary => $"英雄池   使用过 {Tried} 名    ·    常用 {Regular} 名（≥5 场）   ·    排除禁用和他人预选后剩 {Available} 名常用英雄";
}
internal record DraftPlan(string Context, string Status, string[] Allies, string[] Enemies, string[] Traits,
    int[] Ours, int[] Theirs, string Advice, DraftRow[] Picks, DraftRow[] Counters, DraftRow[] Bans,
    string CounterSource, string BanSource, DraftRow[] Partners, string PartnerSource, DraftPool Pool,
    string OurProfile, string TheirProfile)
{
    public string Brief => (Picks.Length > 0 ? $"推荐 {string.Join(" / ", Picks.Select(p => p.Title))}" : Advice)
        + (Bans.Length > 0 ? $"    禁用参考 {Bans[0].Title}" : "");
}

internal static class Draft
{
    private static readonly string[] Indicators = ["前期", "后期", "开团", "控制", "保护", "持续输出"];
    private record Matchup(int Pick, int Opponent, bool Win);
    private record Result(int Count, int Wins)
    {
        public string Summary => $"{Count} 场 {Wins} 胜 {Count - Wins} 负" + (Count >= 3 ? $" · {100d * Wins / Count:F0}%" : " · 样本少");
        public double Offset => (Wins - Count * .5) / (Count + 6);
        public string Trend => Count < 3 ? "待观察" : Wins * 2 > Count ? "占优" : Wins * 2 < Count ? "吃力" : "持平";
        public static Result From(IEnumerable<Matchup> rows) => new(rows.Count(), rows.Count(r => r.Win));
    }

    private static string Confidence(int count) => count switch
    {
        0 => "仅熟练度",
        < 5 => "样本少",
        < 10 => "样本有限",
        _ => "样本较多"
    };

    private static string Profile(Dictionary<string, int> team) =>
        string.Join("    ", new[] { "前排", "物理", "魔法" }.Select(key => $"{key} {(team[key] > 0 ? team[key] : "–")}"));

    public static DraftPlan Analyze(DraftState state, IEnumerable<Game> history,
        IEnumerable<ChampionMasteryInfo> mastery, Func<int, Champion?>? lookup = null)
    {
        // A refreshed card can supply matchup data missing in an older archive row.
        var games = history.Where(g => g.Id > 0 && g.Queue > 0 && g.ChampionId > 0).GroupBy(g => g.Id)
            .Select(rows => rows.OrderByDescending(g => g.Role is not ("" or "未知"))
                .ThenByDescending(g => g.Peers.Any(p => !p.Ally && p.Role == g.Role && p.ChampionId > 0))
                .ThenByDescending(g => !string.IsNullOrWhiteSpace(g.Patch)).First()).ToArray();
        int queue = state.Queue > 0 ? state.Queue : games.GroupBy(g => g.Queue).MaxBy(g => g.Count())?.Key ?? 0;
        var mode = games.Where(g => g.Queue == queue).OrderByDescending(g => g.At).Take(200).ToArray();
        bool assigned = state.Lane is not ("" or "未知");
        var lane = mode.Where(g => !assigned || g.Role == state.Lane).ToArray();
        // A personal observation only. A missing version on the latest game
        // cannot establish that an older game still represents this patch.
        string? patch = assigned ? lane.FirstOrDefault()?.Patch : null;
        var skills = mastery.Where(m => m.ChampionId > 0 && (m.ChampionLevel > 0 || m.ChampionPoints > 0))
            .DistinctBy(m => m.ChampionId).ToDictionary(m => m.ChampionId);
        string Name(int id)
        {
            string? name = lookup?.Invoke(id)?.Name;
            if (string.IsNullOrWhiteSpace(name)) name = skills.GetValueOrDefault(id)?.ChampionName;
            if (string.IsNullOrWhiteSpace(name)) name = mode.FirstOrDefault(g => g.ChampionId == id)?.Hero;
            if (string.IsNullOrWhiteSpace(name)) name = mode.SelectMany(g => g.Peers).FirstOrDefault(p => p.ChampionId == id)?.Hero;
            return string.IsNullOrWhiteSpace(name) ? $"#{id}" : name;
        }

        var friends = state.Allies.Prepend(state.Self).Where(id => id > 0).ToArray();
        var us = Scouting.Composition(friends, lookup);
        var them = Scouting.Composition(state.Enemies, lookup);
        var core = Scouting.Composition(state.Allies, lookup);
        var unavailable = state.Bans.Concat(state.Enemies).Concat(state.Allies).ToHashSet();
        var exact = state.Enemies.Where((_, i) => assigned && i < state.EnemyRoles.Length &&
            state.EnemyRoles[i] == state.Lane).ToArray();
        var opponents = exact.Length > 0 ? exact : state.Enemies.Where((_, i) => !assigned ||
            i >= state.EnemyRoles.Length || state.EnemyRoles[i] is "未知" or "").ToArray();
        var duels = lane.Where(g => g.Role is not ("" or "未知"))
            .Select(g => (Game: g, Opponents: g.Peers.Where(p => !p.Ally && p.Role == g.Role && p.ChampionId > 0).ToArray()))
            .Where(x => x.Opponents.Length == 1)
            .Select(x => new Matchup(x.Game.ChampionId, x.Opponents[0].ChampionId, x.Game.Win)).ToArray();
        var pairings = lane.SelectMany(g => g.Peers.Where(p => p.Ally && p.ChampionId > 0)
            .DistinctBy(p => p.ChampionId).Select(p => new Matchup(g.ChampionId, p.ChampionId, g.Win))).ToArray();
        // One match can feature several of today's allies. Weight its outcome once.
        var together = lane.Where(g => g.Peers.Any(p => p.Ally && state.Allies.Contains(p.ChampionId)))
            .GroupBy(g => g.ChampionId).ToDictionary(g => g.Key, g => new Result(g.Count(), g.Count(m => m.Win)));

        // Only a recent lane sample, or an observed lane plus cumulative mastery,
        // supports a role-specific suggestion. Shrink small samples towards neutral.
        var seen = mode.SelectMany(g => g.Peers).Where(p => p.Role == state.Lane).Select(p => p.ChampionId).ToHashSet();
        var position = state.Lane switch
        {
            "中路" => ChampionPosition.Mid, "上路" => ChampionPosition.Top, "下路" => ChampionPosition.ADC,
            "打野" => ChampionPosition.Jungle, "辅助" => ChampionPosition.Support, _ => ChampionPosition.All
        };
        var pool = lane.Select(g => g.ChampionId).Union(skills.Keys.Where(c => !assigned || seen.Contains(c) ||
                ChampionPositionMapper.GetPositionsByChampionName(Name(c)).Contains(position)))
            .Where(id => !unavailable.Contains(id)).ToArray();
        var choices = pool.Select(id =>
        {
            var recent = lane.Where(g => g.ChampionId == id).Take(20).ToArray();
            int n = recent.Length, wins = recent.Count(g => g.Win);
            var skill = skills.GetValueOrDefault(id);
            double familiarity = Math.Min(n, 10) + Math.Min(10, Math.Log10(1 + (double)(skill?.ChampionPoints ?? 0)) * 2);
            double form = (recent.Sum(g => Scouting.Single(g) - 50) / 4d + 24 * (wins - n * .5)) / (n + 6);
            var added = Scouting.Abilities(id, lookup).Where(t => state.Allies.Length > 0 && core[t] == 0).ToArray();
            bool protect = them["开团"] > 0 && added.Contains("保护");
            bool balance = (core["物理"] >= 2 && added.Contains("魔法")) || (core["魔法"] >= 2 && added.Contains("物理"));
            var matchup = Result.From(duels.Where(d => d.Pick == id && opponents.Contains(d.Opponent)));
            var pairing = together.GetValueOrDefault(id) ?? new Result(0, 0);
            var samePatch = recent.Where(g => !string.IsNullOrWhiteSpace(patch) && g.Patch == patch).ToArray();
            var version = new Result(samePatch.Length, samePatch.Count(g => g.Win));
            double versionAdjustment = version.Count >= 3 ? version.Offset * 4 : 0;
            double score = familiarity + form + 2 * Math.Min(added.Length, 3) + (protect ? 4 : 0) +
                (balance ? 4 : 0) + matchup.Offset * 24 + pairing.Offset * 12 + versionAdjustment;
            string stat = n > 0 ? $"{n} 场 {wins} 胜 · KDA {recent.Average(g => g.Kda):F1}" : "无近期分路样本";
            if (skill != null) stat += $" · 熟练 {skill.ChampionLevel} 级";
            string reason = protect ? "保护后排" : balance ? "平衡伤害" :
                added.Length > 0 ? $"补{added[0]}" : n >= 5 ? $"胜率 {wins * 100d / n:F0}%" :
                skill != null ? "累计熟练" : "近期用过";
            if (matchup.Count > 0) reason += $" · 对位 {matchup.Wins}/{matchup.Count}";
            if (pairing.Count > 0) reason += $" · 配合 {pairing.Wins}/{pairing.Count}";
            var evidence = new List<string> { $"{Name(id)}    {stat}    {Confidence(n)}" };
            if (added.Length > 0) evidence.Add($"队友尚未确认的能力    {string.Join("、", added)}");
            if (matchup.Count > 0) evidence.Add($"与对方已亮英雄对位    {matchup.Summary}");
            if (pairing.Count > 0) evidence.Add($"与我方已亮英雄同队    {pairing.Summary}");
            if (n < 5) evidence.Add("同分路样本不足 5 场，胜负参考价值有限");
            string recorded = version.Count > 0 ? $"最近记录版本 {patch} · {version.Count} 场 {version.Wins} 胜" : "";
            if (recorded.Length > 0) evidence.Add(recorded + (version.Count < 3 ? "（不足 3 场，不计权重）" : "（低权重）"));
            return (id, n, wins, score, row: new DraftRow(Name(id), stat, reason, Confidence(n), string.Join("\n", evidence), recorded));
        }).OrderByDescending(x => x.score).ThenBy(x => x.id).ToArray();

        var focus = state.Self > 0 ? state.Self : choices.FirstOrDefault().id;
        bool knownEnemy = opponents.Length > 0;
        var counters = duels.Where(d => knownEnemy
                ? opponents.Contains(d.Opponent) && (d.Pick == state.Self || !unavailable.Contains(d.Pick))
                : d.Pick == focus && !unavailable.Contains(d.Opponent))
            .GroupBy(d => (d.Pick, d.Opponent))
            .Select(g => (g.Key.Pick, g.Key.Opponent, result: Result.From(g)))
            .OrderByDescending(x => x.Pick == focus).ThenByDescending(x => x.result.Count >= 3)
            .ThenByDescending(x => knownEnemy ? x.result.Offset : x.result.Count)
            .Take(3).Select(x => new DraftRow($"{Name(x.Pick)} 对 {Name(x.Opponent)}",
                x.result.Summary, $"个人对位 · {x.result.Trend}", Confidence(x.result.Count))).ToArray();

        bool knownAlly = state.Allies.Length > 0;
        var partners = pairings.Where(d => knownAlly
                ? state.Allies.Contains(d.Opponent) && (d.Pick == state.Self || !unavailable.Contains(d.Pick))
                : d.Pick == focus)
            .GroupBy(d => (d.Pick, d.Opponent))
            .Select(g => (g.Key.Pick, g.Key.Opponent, result: Result.From(g)))
            .OrderByDescending(x => x.Pick == focus).ThenByDescending(x => x.result.Count)
            .ThenByDescending(x => x.result.Offset).Take(3)
            .Select(x => new DraftRow($"{Name(x.Pick)} + {Name(x.Opponent)}", x.result.Summary,
                $"历史同队 · {x.result.Trend}", Confidence(x.result.Count))).ToArray();

        var bans = duels.Where(d => !unavailable.Contains(d.Opponent) && d.Opponent != state.Self)
            .GroupBy(d => d.Opponent).Select(g =>
            {
                var own = Result.From(g.Where(d => d.Pick == state.Self));
                var overall = Result.From(g);
                var focusStats = own.Count >= 2 ? own : overall;
                var reason = own.Count >= 2 ? $"{Name(state.Self)} 对位 · 共遇 {overall.Count} 场" : "分路常见对位";
                var score = Math.Log(1 + overall.Count) - focusStats.Offset * 10 + Math.Min(3, own.Count);
                return (score, overall.Count, focusStats, row: new DraftRow(Name(g.Key), focusStats.Summary, reason,
                    Confidence(focusStats.Count)));
            })
            .Where(x => x.Count >= 2 && x.focusStats.Wins * 2 < x.focusStats.Count)
            .OrderByDescending(x => x.score).Take(3).Select(x => x.row).ToArray();

        string modeLabel = queue > 0 ? GameMod.GetModeName(queue) : "模式待定";
        if (queue > 0 && state.Queue <= 0) modeLabel += "（常玩）";
        string context = $"{modeLabel}   ·   {(assigned ? state.Lane : "全部分路")}   ·   {lane.Length} 场";
        string status = (state.Self > 0 ? $"当前 {Name(state.Self)}" : "尚未预选") + $"   ·   已禁 {state.Bans.Length}";
        var played = lane.GroupBy(g => g.ChampionId).ToArray();
        var regular = played.Where(g => g.Count() >= 5).ToArray();
        int available = regular.Count(g => !unavailable.Contains(g.Key));
        var backup = choices.FirstOrDefault(c => c.n < 5);
        var weak = choices.Where(c => c.n >= 5 && c.wins * 2 < c.n)
            .OrderBy(c => (double)c.wins / c.n).FirstOrDefault();
        string practice = available < 2 && backup.id > 0
            ? $"备选偏少，建议练习{Name(backup.id)}，再打 {5 - backup.n} 场后复查表现" :
            weak.id > 0 ? $"建议复盘{Name(weak.id)}的 {weak.n - weak.wins} 场失利，优先检查对位和团战" :
            lane.Length == 0 ? "暂无该分路战绩，切换分路或同步近期战绩后再评估" :
            available < 2 ? "可用的常用英雄偏少，建议再练一名同分路英雄应对禁选" :
            $"建议轮换练习{string.Join("、", choices.Where(c => c.n >= 5).Take(2).Select(c => Name(c.id)))}，熟悉不同对位";
        var depth = new DraftPool(played.Length, regular.Length, available, practice);
        string advice = friends.Length == 0 ? "等待选人，英雄特征将随预选更新" :
            them["开团"] >= 2 && us["保护"] == 0 ? "对方有多名开团英雄，优先确认后排保护" :
            us["物理"] >= 2 && us["魔法"] == 0 ? "我方物理输出较集中，考虑补充魔法伤害" :
            us["魔法"] >= 2 && us["物理"] == 0 ? "我方魔法输出较集中，考虑补充物理伤害" :
            us["前排"] == 0 ? "前排能力待确认，留意谁能承受第一轮伤害" :
            us["开团"] == 0 ? "主动开团待确认，留意先手与控制衔接" :
            them["后期"] >= 2 ? "对方有多名后期英雄，考虑提前争夺地图资源" :
            "已识别前排与开团，留意保护和持续输出";
        return new(context, status, friends.Select(Name).ToArray(), state.Enemies.Select(Name).ToArray(),
            Indicators, Indicators.Select(key => us[key]).ToArray(), Indicators.Select(key => them[key]).ToArray(), advice,
            choices.Take(3).Select(x => x.row).ToArray(), counters, bans,
            knownEnemy ? exact.Length == 1 ? "对方同分路" : "可能对位" : "历史常见对手",
            state.Self > 0 ? "优先当前英雄" : "常见对手", partners, knownAlly ? "我方已亮英雄" : "历史常见队友",
            depth, Profile(us), Profile(them));
    }
}
