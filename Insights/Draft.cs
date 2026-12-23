using League.Models;
using League.PrimaryElection;
using Newtonsoft.Json.Linq;

namespace League.Insights;

// Keep only public pick information. No player identifiers survive the snapshot.
internal sealed record DraftState(int Queue, string Lane, int Self, int[] Allies, int[] Enemies, int[] Bans)
{
    public static readonly DraftState Empty = new(0, "未知", 0, [], [], []);
    public string[] EnemyRoles { get; init; } = [];
    public string[] AllyRoles { get; init; } = [];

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
        var allies = team.Where(x => x != self && Pick(x) > 0).ToArray();
        var bans = session["bans"] as JObject;
        var blocked = new[] { "myTeamBans", "theirTeamBans" }
            .SelectMany(k => (bans?[k] as JArray ?? []).Select(Number))
            .Concat((session["actions"] as JArray ?? []).OfType<JArray>().SelectMany(round => round.OfType<JObject>())
                .Where(a => a["type"]?.ToString() == "ban" && a["completed"]?.ToString() == "True")
                .Select(a => Number(a["championId"])));
        return new(Math.Max(0, Number(session["queueId"])), Game.Lane(self?["assignedPosition"]?.ToString()),
            self == null ? 0 : Pick(self), allies.Select(Pick).ToArray(),
            enemies.Select(Pick).ToArray(), blocked.Where(id => id > 0).Distinct().ToArray())
            {
                AllyRoles = allies.Select(m => Game.Lane(m["assignedPosition"]?.ToString())).ToArray(),
                EnemyRoles = enemies.Select(m => Game.Lane(m["assignedPosition"]?.ToString())).ToArray()
            };
    }
}

internal record DraftRow(string Title, string Stat, string Reason, string Confidence = "", string Evidence = "",
    string Version = "", string Preview = "", string Tactic = "", int? Fit = null, DraftScenario? Scenario = null);
internal record DraftPool(int Tried, int Regular, int Available, string Practice, string Diagnosis)
{
    public string Summary => $"英雄池   用过 {Tried} 名   ·   常用 {Regular} 名（≥5 场）   ·   禁选后可用 {Available} 名    |    {Diagnosis}";
}
internal record DraftPlan(string Context, string Status, string[] Allies, string[] Enemies, string[] Traits,
    int[] Ours, int[] Theirs, string Advice, DraftRow[] Picks, DraftRow[] Counters, DraftRow[] Bans,
    string CounterSource, string BanSource, DraftRow[] Partners, string PartnerSource, DraftPool Pool,
    DraftCoverage OurCoverage, DraftCoverage TheirCoverage, DraftDetail Detail)
{
    public string OurProfile => OurCoverage.Profile;
    public string TheirProfile => TheirCoverage.Profile;
    public string Brief => (Picks.Length > 0 ? $"推荐 {string.Join(" / ", Picks.Select(p => p.Title))}" : Advice)
        + (Bans.Length > 0 ? $"    禁用参考 {Bans[0].Title}" : "");
}

internal static class Draft
{
    private static readonly string[] Indicators = ["前期", "后期", "开团", "控制", "保护", "持续输出"];
    private record Matchup(int Pick, int Opponent, bool Win, string Duo = "");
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

    private static string Duo(string mine, string ally) => (mine, ally) switch
    {
        ("中路", "打野") or ("打野", "中路") => "中野",
        ("下路", "辅助") or ("辅助", "下路") => "下辅",
        ("上路", "打野") or ("打野", "上路") => "上野",
        ("辅助", "打野") or ("打野", "辅助") => "野辅",
        _ => ""
    };

    public static DraftPlan Analyze(DraftState state, IEnumerable<Game> history,
        IEnumerable<ChampionMasteryInfo> mastery, Func<int, Champion?>? lookup = null,
        DraftOptions? options = null, IEnumerable<PracticePlan>? plans = null, DateTime? at = null)
    {
        options ??= new();
        var weights = options.Weights;
        var now = at ?? DateTime.Now;
        // A refreshed card can supply matchup data missing in an older archive row.
        var games = history.Where(g => g.Id > 0 && g.Queue > 0 && g.ChampionId > 0 &&
            (at == null || g.At != default && g.Seconds > 0 && (now-g.At).TotalSeconds > g.Seconds)).GroupBy(g => g.Id)
            .Select(rows => rows.OrderByDescending(g => g.Role is not ("" or "未知"))
                .ThenByDescending(g => g.Peers.Any(p => !p.Ally && p.Role == g.Role && p.ChampionId > 0))
                .ThenByDescending(g => !string.IsNullOrWhiteSpace(g.Patch)).First()).ToArray();
        int queue = state.Queue > 0 ? state.Queue : games.GroupBy(g => g.Queue).MaxBy(g => g.Count())?.Key ?? 0;
        var mode = games.Where(g => g.Queue == queue).OrderByDescending(g => g.At).ThenByDescending(g => g.Id).Take(200).ToArray();
        bool assigned = state.Lane is not ("" or "未知");
        var lane = mode.Where(g => !assigned || g.Role == state.Lane).ToArray();
        var observations = lane.Select(DraftObservation.From).ToArray();
        var replay = new Lazy<DraftBacktest>(() => DraftBacktest.Run(assigned ? observations : []));
        bool adaptive = options.Strategy == DraftStrategy.个人自适应;
        int expWeight = adaptive ? replay.Value.Experience.Weight : weights.Form;
        int formWeight = adaptive ? replay.Value.Performance.Weight : weights.Form;
        double scale = 2.5 / weights.Values.Sum();
        var targets = (plans ?? []).Where(p => weights.Practice > 0 && assigned && p is { HeroId: > 0 } &&
            p.Queue == queue && p.Role == state.Lane && p.Started <= now && p.Until > now).ToArray();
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
        Dictionary<int, string[]> cache = [];
        string[] Abilities(int id) => cache.TryGetValue(id, out var tags) ? tags :
            cache[id] = DraftCoverage.Abilities(id, lookup);
        var ours = new DraftCoverage(friends, Abilities);
        var theirs = new DraftCoverage(state.Enemies, Abilities);
        var us = ours.Counts;
        var them = theirs.Counts;
        var core = new DraftCoverage(state.Allies, Abilities).Counts;
        var threats = DraftPressure.Read(friends,state.Enemies,Abilities,Name);
        var unavailable = state.Bans.Concat(state.Enemies).Concat(state.Allies).ToHashSet();
        var exact = state.Enemies.Where((_, i) => assigned && i < state.EnemyRoles.Length &&
            state.EnemyRoles[i] == state.Lane).ToArray();
        var opponents = exact.Length > 0 ? exact : state.Enemies.Where((_, i) => !assigned ||
            i >= state.EnemyRoles.Length || state.EnemyRoles[i] is "未知" or "").ToArray();
        bool conflict = exact.Length > 1 || assigned && state.AllyRoles.Contains(state.Lane);
        bool single = assigned && !conflict && opponents.Length == 1;
        string duelRule = state.Enemies.Length == 0 ? "尚无对手，对位不计分" :
            !assigned ? "分路待确认，对位不计分" : conflict ? "分路冲突，对位不计分" :
            !single ? "对位未唯一确定，对位不计分" : exact.Length == 1 ? $"同分路 {Name(opponents[0])}" :
                $"可能对位 {Name(opponents[0])}，对位倍率从 24 降至 20";
        var duels = lane.Where(g => g.Role is not ("" or "未知"))
            .Select(g => (Game: g, Opponents: g.Peers.Where(p => !p.Ally && p.Role == g.Role && p.ChampionId > 0).ToArray()))
            .Where(x => x.Opponents.Length == 1)
            .Select(x => new Matchup(x.Game.ChampionId, x.Opponents[0].ChampionId, x.Game.Win)).ToArray();
        bool knownAlly = state.Allies.Length > 0;
        bool MatchesAlly(Peer p)
        {
            if (!p.Ally || p.ChampionId <= 0) return false;
            if (!knownAlly) return !unavailable.Contains(p.ChampionId) && p.ChampionId != state.Self;
            int slot = Array.IndexOf(state.Allies, p.ChampionId);
            return slot >= 0 && (slot >= state.AllyRoles.Length ||
                state.AllyRoles[slot] is "" or "未知" || state.AllyRoles[slot] == p.Role);
        }
        var pairings = lane.SelectMany(g => g.Peers.Where(MatchesAlly)
            .DistinctBy(p => p.ChampionId).Select(p => new Matchup(g.ChampionId, p.ChampionId, g.Win,
                Duo(g.Role, p.Role)))).ToArray();
        // One match can feature several of today's allies. Weight its outcome once.
        var together = lane.Where(g => knownAlly && g.Peers.Any(MatchesAlly))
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
            .Union(targets.Select(p => p.HeroId))
            .ToArray();
        var choices = pool.Where(id => !unavailable.Contains(id)).Select(id =>
        {
            var recent = lane.Where(g => g.ChampionId == id).Take(20).ToArray();
            int n = recent.Length, wins = recent.Count(g => g.Win);
            var skill = skills.GetValueOrDefault(id);
            double familiarity = Math.Min(10, Math.Log10(1 + (double)Math.Max(0,skill?.ChampionPoints ?? 0)) * 2);
            var form = DraftForm.Read(observations.Where(g => g.Hero == id),patch);
            var tags = Abilities(id);
            var added = tags.Where(t => state.Allies.Length > 0 && core[t] == 0 && DraftCoverage.Types.Contains(t)).ToArray();
            bool Responds(string threat, string response) =>
                them[threat] > 0 && core[response] == 0 && tags.Contains(response);
            var (threat, response) = Responds("开团", "保护") ? ("开团", "用保护应对开团") :
                Responds("前排", "持续输出") ? ("前排", "用持续输出处理前排") :
                Responds("持续输出", "开团") ? ("持续输出", "先手限制持续输出") : ("", "");
            string tactic = threat.Length == 0 ? "" : response + "   ·   对方" + threat + "   " +
                string.Join("、", state.Enemies.Where(enemy => Abilities(enemy).Contains(threat)).Select(Name));
            bool balance = (core["物理"] >= 2 && added.Contains("魔法")) || (core["魔法"] >= 2 && added.Contains("物理"));
            var matchup = Result.From(duels.Where(d => single && d.Pick == id && opponents.Contains(d.Opponent)));
            var pairing = together.GetValueOrDefault(id) ?? new Result(0, 0);
            var version = new Result(form.VersionGames,form.VersionWins);
            var target = targets.FirstOrDefault(p => p.HeroId == id);
            double practiceScore = target != null ? 14 : n < 5 ? 6 : 0;
            int answers = threats.Where(t => core[t.Answer] == 0 && tags.Contains(t.Answer))
                .Select(t => t.Answer).Distinct().Count();
            int responsePoints = (tactic.Length > 0 ? 4 : 0) + Math.Clamp(answers - 1,0,2);
            double coverage = 2 * Math.Min(added.Length, 3) + responsePoints + (balance ? 4 : 0);
            var fit = new DraftFit(form.Performance * formWeight * scale,form.Experience * expWeight * scale,
                familiarity * weights.Form * scale, matchup.Offset * (exact.Length == 1 ? 24 : 20) * weights.Duel * scale,
                coverage * weights.Coverage * scale, pairing.Offset * 12 * weights.Partner * scale,
                practiceScore * weights.Practice * scale);
            string stat = n > 0 ? $"{n} 场 {wins} 胜 · KDA {recent.Average(g => g.Kda):F1}" : "无近期分路样本";
            if (skill != null) stat += $" · 熟练 {skill.ChampionLevel} 级";
            string reason = tactic.Length > 0 ? response : balance ? "平衡伤害" :
                added.Length > 0 ? $"补{added[0]}" : n >= 5 ? $"胜率 {wins * 100d / n:F0}%" :
                skill != null ? "累计熟练" : "近期用过";
            if (weights.Practice > 0 && practiceScore > 0) reason = target != null ? $"{target.Period}训练计划" : "扩充英雄池";
            if (matchup.Count > 0) reason += $" · 对位 {matchup.Wins}/{matchup.Count}";
            if (pairing.Count > 0) reason += $" · 配合 {pairing.Wins}/{pairing.Count}";
            string confidence = n == 0 && skill == null ? "仅计划" : Confidence(n);
            var evidence = new List<string> { $"{Name(id)}    {stat}    {confidence}" };
            evidence.Add(fit.Summary);
            evidence.Add($"{options.Strategy}    熟练 / 对位 / 阵容 / 配合 / 练习权重    {string.Join(" / ", weights.Values)}");
            evidence.Add($"表现权重 {formWeight}    场次权重 {expWeight}" +
                (adaptive ? "    按历史实选结果微调，详见回测" : ""));
            if (target != null) evidence.Add($"{target.Period}训练计划    {target.Objective}");
            if (tags.Length > 0) evidence.Add($"本地特征    {string.Join("、", tags)}");
            var after = new DraftCoverage(state.Allies.Append(id), Abilities);
            var scenario = DraftScenario.Create(fit,n,matchup.Count,pairing.Count,ours,after,tags,threats);
            string preview = ours.Preview(Name(id), after, scenario.Known);
            evidence.Add(preview);
            evidence.Add(duelRule + "    表现 / 对位 / 同队场数    " + scenario.Samples);
            evidence.Add($"阵容原始分    补位 {2 * Math.Min(added.Length,3)}    应对 {responsePoints}    伤害平衡 {(balance ? 4 : 0)}");
            if (threats.Length > 0) evidence.Add(scenario.Response);
            if (tactic.Length > 0) evidence.Add($"特征应对参考    {tactic}（未计入个人对位场数）");
            if (added.Length > 0) evidence.Add($"队友尚未确认的能力    {string.Join("、", added)}");
            if (matchup.Count > 0) evidence.Add($"与对方已亮英雄对位    {matchup.Summary}");
            if (pairing.Count > 0) evidence.Add($"与我方已亮英雄同队    {pairing.Summary}");
            if (n < 5) evidence.Add("同分路样本不足 5 场，胜负参考价值有限");
            string recorded = version.Count > 0 ? $"最近记录版本 {patch} · {version.Count} 场 {version.Wins} 胜" : "";
            if (recorded.Length > 0) evidence.Add(recorded + (version.Count < 3 ? "（不足 3 场，不计权重）" : "（低权重）"));
            return (id, n, wins, score: fit.Raw, row: new DraftRow(Name(id), stat, reason, confidence, string.Join("\n", evidence), recorded, preview, tactic, fit.Score, scenario));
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

        var partners = pairings.Where(d => knownAlly
                ? d.Pick == state.Self || !unavailable.Contains(d.Pick)
                : d.Pick == focus)
            .GroupBy(d => (d.Pick, d.Opponent, d.Duo))
            .Select(g => (g.Key.Pick, g.Key.Opponent, g.Key.Duo, result: Result.From(g)))
            .OrderByDescending(x => x.result.Count >= 3).ThenByDescending(x => x.Duo.Length > 0)
            .ThenByDescending(x => x.result.Offset).ThenByDescending(x => x.Pick == focus)
            .ThenByDescending(x => x.result.Count).Take(3)
            .Select(x => new DraftRow($"{Name(x.Pick)} + {Name(x.Opponent)}", x.result.Summary,
                $"{x.Duo}历史同队 · {x.result.Trend}", Confidence(x.result.Count))).ToArray();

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
        var regularPool = new DraftCoverage(regular.Select(g => g.Key).Where(id => !unavailable.Contains(id)), Abilities);
        var depth = new DraftPool(played.Length, regular.Length, available, practice, regularPool.Diagnosis);
        var roster = choices.Select(c => c.id).Concat(pool.Where(unavailable.Contains)).Select(id =>
        {
            var playedHere = lane.Where(g => g.ChampionId == id).ToArray();
            var roles = playedHere.GroupBy(g => g.Role).OrderByDescending(g => g.Count()).Take(2)
                .Select(g => $"{g.Key} {g.Count()}");
            return new DraftMember(id,Name(id),playedHere.Length,playedHere.Count(g => g.Win),
                lane.Take(20).Count(g => g.ChampionId == id),skills.GetValueOrDefault(id)?.ChampionLevel ?? 0,
                !unavailable.Contains(id),string.Join(" / ",roles),choices.FirstOrDefault(c => c.id == id).row)
            {
                HasMastery = skills.ContainsKey(id),
                Blocked = state.Bans.Contains(id) ? "已禁用" : state.Enemies.Contains(id) ? "对方已亮" :
                    state.Allies.Contains(id) ? "队友已亮" : ""
            };
        }).ToArray();
        DraftPair[] Matrix(IEnumerable<Matchup> matches) => matches.Where(d => !unavailable.Contains(d.Pick))
            .GroupBy(d => (d.Pick,d.Opponent,d.Duo))
            .Select(g => new DraftPair(g.Key.Pick,g.Key.Opponent,g.Count(),g.Count(r => r.Win),g.Key.Duo))
            .OrderByDescending(p => p.Count >= 5).ThenByDescending(p => p.Offset)
            .ThenByDescending(p => p.Count).ToArray();
        var rivals = Matrix(duels.Where(d => opponents.Contains(d.Opponent) || !unavailable.Contains(d.Opponent)));
        var teammates = Matrix(pairings);
        var names = pool.Concat(rivals.Select(r => r.Other)).Concat(teammates.Select(t => t.Other))
            .Distinct().ToDictionary(id => id,Name);
        var detail = new DraftDetail(roster,rivals,teammates,names,replay,opponents,options.Strategy)
            { Threats = threats, DuelRule = duelRule };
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
            depth, ours, theirs, detail);
    }
}
