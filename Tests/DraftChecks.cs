using League.Insights;
using League.Models;
using Newtonsoft.Json.Linq;

namespace League.Tests;

internal static class DraftChecks
{
    private static void Check(bool condition, string label)
    {
        if (!condition) throw new InvalidOperationException("Draft: " + label);
        Console.WriteLine("PASS " + label);
    }

    internal static void Run()
    {
        var sample = JObject.Parse("""
            {"queueId":420,"localPlayerCellId":0,
            "myTeam":[{"cellId":0,"assignedPosition":"MIDDLE","championPickIntent":1},
                      {"cellId":1,"championId":22},{"cellId":3,"championPickIntent":64}],
            "theirTeam":[{"championId":54},{"championId":103},{"championId":89}],
            "bans":{"myTeamBans":[-1,45],"theirTeamBans":[0,157]},
            "actions":[[{"type":"ban","completed":true,"championId":101},{"type":"ban","completed":false,"championId":34}]]}
            """);
        var snapshot = DraftState.Read(sample, null);
        Check(snapshot.Self == 1 && snapshot.Lane == "中路" && snapshot.Allies.SequenceEqual([22,64]) &&
            snapshot.Bans.SequenceEqual([45,157,101]), "draft intents, local cell, enemy picks and bans");
        var names = new Dictionary<int, string>
        {
            [1] = "安妮", [22] = "艾希", [25] = "莫甘娜", [45] = "维迦", [54] = "墨菲特", [64] = "李青",
            [89] = "蕾欧娜", [99] = "拉克丝", [101] = "泽拉斯", [103] = "阿狸", [112] = "维克托",
            [7] = "乐芙兰", [157] = "亚索", [238] = "劫", [55] = "卡特琳娜"
        };
        Champion? Lookup(int id) => new() { Id = id, Name = names.GetValueOrDefault(id, "?") };
        List<Game> games = [];
        void Add(int id, int vs, int count, int wins)
        {
            for (int i = 0; i < count; i++)
                games.Add(new Game
                {
                    Id = games.Count + 1, ChampionId = id, Hero = names[id], Role = "中路", Queue = 420,
                    At = new DateTime(2026, 12, 20, 20, 0, 0).AddMinutes(-games.Count * 40), Seconds = 1800,
                    Win = i < wins, Deaths = 5, Kills = i % 8 + 3, Assists = i % 5 + 4, GoldDiffAt15 = i == 0 ? -300 : null,
                    Peers = [new Peer("rival", "常见对手", names[vs], false, null, vs, "中路"),
                        new Peer("ally", "常见队友", "李青", true, null, 64, "中路"),
                        new Peer("other", "其他分路", "艾希", false, null, 22, "下路")]
                });
        }
        Add(1,103,5,3);
        Add(1,238,6,1);
        Add(25,103,7,5);
        Add(25,7,4,1);
        Add(99,103,4,2);
        Add(99,55,5,2);
        Add(1,157,3,0);
        Add(45,103,7,7);
        Add(22,103,3,0);
        Add(103,1,4,4);
        games.Add(games[0] with { Id = 100, Queue = 440 });
        games.Add(games[0] with { Id = 101, Role = "上路" });
        games.Add(games[0]);
        ChampionMasteryInfo[] skills = [new() { ChampionName = "莫甘娜", ChampionId = 25, ChampionLevel = 21, ChampionPoints = 210000 }];
        var plan = Draft.Analyze(snapshot, games, skills, Lookup);
        Check(plan.Picks.Length == 3 && plan.Picks[0].Title == "莫甘娜" && plan.Picks[0].Stat.Contains("21 级") &&
            plan.Picks.All(x => x.Title is "安妮" or "莫甘娜" or "拉克丝") && plan.Advice.Contains("保护"),
            "lane, mastery, roster gaps and excluded picks");
        Check(plan.Counters.First().Stat.StartsWith("5 场 3 胜") && plan.Bans.First().Title == "劫" &&
            plan.Bans.Length == 3 && plan.Bans.All(x => x.Title != "亚索"),
            "personal matchups exclude other lanes, queues, allies, duplicates and bans");
        sample["myTeam"]![0]!["championId"] = 25;
        sample["theirTeam"]![1]!["championId"] = 238;
        var changed = Draft.Analyze(DraftState.Read(sample,null), games, skills, Lookup);
        Check(changed.Counters.First().Title.Contains("劫") && changed.Bans.All(x => x.Title != "劫") &&
            changed.Advice != plan.Advice, "draft recomputes after changes on both sides");
        sample["theirTeam"]![1]!["assignedPosition"] = "TOP";
        var offLane = Draft.Analyze(DraftState.Read(sample, null), games, skills, Lookup);
        Check(offLane.Counters.All(x => !x.Title.Contains("劫")),
            "known enemy on another lane excluded from matchup");
        var missing = DraftState.Read(JObject.Parse("""{"myTeam":[{"championId":1}]}"""), "");
        Check(missing.Self == 0 && missing.Allies.SequenceEqual([1]), "no invented local player when identity is missing");
        var fallback = Draft.Analyze(snapshot, [], [new ChampionMasteryInfo
            { ChampionId = 25, ChampionName = "堕落天使", ChampionLevel = 10, ChampionPoints = 50000 }]);
        Check(fallback.Picks.Single().Stat.Contains("无近期"), "mastery-only recommendation distinguishes missing form");
        var empty = Draft.Analyze(DraftState.Empty, [], []);
        Check(empty.Bans.Length == 0 && empty.Counters.Length == 0 && empty.Picks.Length == 0,
            "empty history has no invented matchups");
        var legacy = games[0] with { Peers = [new Peer("rival", "对手", "阿狸", false, null)] };
        var ambiguous = games[0] with { Id = 102, Peers = [games[0].Peers[0], new Peer("second", "同路", "阿狸", false, null, 103, "中路")] };
        Check(Draft.Analyze(snapshot, [legacy, ambiguous], skills, Lookup).Counters.Length == 0 &&
            Draft.Analyze(snapshot, [legacy, games[0]], skills, Lookup).Counters.Single().Stat.StartsWith("1 场"),
            "unknown or ambiguous role excluded and refreshed matchup preferred");
        var info = new PlayerMatchInfo { Samples = games, Player = new() { TopMasteries = skills.ToList() } };
        var bio = Scouting.Player(info, 25, 420, "中路").Detail;
        Check(new[] { "英雄池", "标准差", "翻盘", "连续游戏", "历史相遇", "连胜", "常用位置", "开局时段" }
            .All(bio.Contains) && !bio.Contains("固定搭档"), "profile evidence, session, streak and party distinction");
        info.Samples = [games[0] with { GoldDiffAt15 = null }];
        Check(Scouting.Player(info, 1, 420, "中路").Detail.Contains("缺少 15 分钟"), "no comeback without evidence");
        ParserChecks();
        CheckCoverageAndPairs(games[0], Lookup);
        var expanded = Draft.Analyze(new(420, "中路", 1, [54, 25, 114, 222], [99999], []), [], [], Lookup);
        Check(new[] { "物理", "魔法", "前期", "中期", "后期", "先手", "反手", "爆发", "持续输出",
                "清线", "推进", "团战", "单带", "前排", "后排", "保护", "高难度", "易上手" }
            .All(key => expanded.OurCoverage.Counts.ContainsKey(key) && expanded.TheirCoverage.Counts[key] == 0)
            && expanded.OurCoverage.Counts["单带"] == 1 && expanded.OurCoverage.Counts["先手"] > 0,
            "extended traits include tactical options and difficulty without assigning unknown champions");
        Strategies(games[0], Lookup);
        InsightsChecks(plan, games[0], Lookup);
        Scenarios(games,Lookup);
        Simulator(games);

        bool opened = false;
        using var view = new DraftWindow((_, _) => plan, () => true, () => opened = true) { StartPosition = FormStartPosition.Manual,
            Location = new Point(-32000, -32000) };
        view.Show();
        Application.DoEvents();
        using var image = new Bitmap(view.Width, view.Height);
        view.DrawToBitmap(image, new Rectangle(Point.Empty, image.Size));
        if (Environment.GetEnvironmentVariable("LEAGUE_TEST_IMAGES") is string output)
            image.Save(Path.Combine(output, "draft.png"));
        var sheet = view.Controls.OfType<ScrollableControl>().Single();
        view.Controls.OfType<Button>().Single(b => b.Text == "离线模拟").PerformClick();
        Check(opened, "live draft provides a direct simulator button");
        view.Controls.OfType<Button>().Single(b => b.Text == "雷达与回测").PerformClick();
        var report = view.OwnedForms.OfType<DraftReportWindow>().Single();
        Check(sheet.AccessibleName!.Contains("适配分") && report.Visible, "live draft opens its own analysis report");
        report.Close();
        var toggle = view.Controls.OfType<Button>().Single(b => b.Text == "战术维度");
        toggle.PerformClick();
        Check(toggle.Text == "基础维度" && sheet.AccessibleName!.Contains("高难度") && sheet.AccessibleName.Contains("反手"),
            "tactical comparison is available from the live draft");
        if (Environment.GetEnvironmentVariable("LEAGUE_TEST_IMAGES") is string tacticalOutput)
        {
            view.DrawToBitmap(image, new Rectangle(Point.Empty, image.Size));
            image.Save(Path.Combine(tacticalOutput, "draft-tactical.png"));
        }
        toggle.PerformClick();
        void Input(string method, EventArgs args) =>
            typeof(Control).GetMethod(method, System.Reflection.BindingFlags.Instance |
                System.Reflection.BindingFlags.NonPublic)!.Invoke(sheet, [args]);
        Input("OnKeyDown", new KeyEventArgs(Keys.Down));
        Check(sheet.AccessibleDescription?.Contains(plan.Picks[0].Title) == true &&
            sheet.AccessibleDescription.Contains("保护"), "keyboard previews the first pick and its change");
        if (Environment.GetEnvironmentVariable("LEAGUE_TEST_IMAGES") is string previewOutput)
        {
            view.DrawToBitmap(image, new Rectangle(Point.Empty, image.Size));
            image.Save(Path.Combine(previewOutput, "draft-preview.png"));
        }
        Input("OnKeyDown", new KeyEventArgs(Keys.Down));
        Check(sheet.AccessibleDescription?.Contains(plan.Picks[1].Title) == true,
            "keyboard advances to the next candidate");
        Input("OnMouseMove", new MouseEventArgs(MouseButtons.None, 0,
            sheet.LogicalToDeviceUnits(80), sheet.LogicalToDeviceUnits(300) + sheet.AutoScrollPosition.Y, 0));
        Check(sheet.AccessibleDescription?.Contains(plan.Picks[0].Title) == true,
            "pointer previews the hovered recommendation");
        Input("OnMouseLeave", EventArgs.Empty);
        Check(sheet.AccessibleDescription?.Contains(plan.Picks[1].Title) == true,
            "leaving a recommendation restores keyboard selection");
        plan = empty;
        view.UpdatePlan();
        Check(sheet.AccessibleDescription?.Contains("拉克丝") == false && sheet.AccessibleName?.Contains("莫甘娜") == false,
            "a refreshed draft clears stale recommendations and previews");
        var fold = view.Controls.OfType<Button>().Single(b => b.Text == "收起");
        int tall = view.Height;
        fold.PerformClick();
        Check(view.Height < tall && fold.Text == "展开", "draft collapse");
        view.Location = new Point(-32000, -32000);
        fold.PerformClick();
        Check(view.Height == tall, "draft expand");
        view.Hide();
    }

    private static void InsightsChecks(DraftPlan plan, Game sample, Func<int,Champion?> lookup)
    {
        Check(plan.Picks.All(x => x.Fit is >= 0 and <= 100 && x.Evidence.Contains("适配分") &&
            x.Evidence.Contains("配合")) && plan.Picks.First().Fit >= plan.Picks.Last().Fit,
            "ranked picks expose bounded fit and source contributions");
        var pool = plan.Detail.Pool;
        Check(pool.Single(h => h.Id == 1).Games == 14 && !pool.Single(h => h.Id == 45).Available &&
            pool.Single(h => h.Id == 25).Mastery == 21 && pool.All(h => h.Id != 64),
            "automatic pool keeps blocked personal picks but never invents allies as owned champions");
        Check(plan.Detail.Duels.Single(d => d.Pick == 1 && d.Other == 103) is { Count:5, Wins:3 } &&
            plan.Detail.Duels.All(d => d.Other != 22) && plan.Detail.Best is { Pick:25, Other:64, Count:11 },
            "matrix uses unique historical lane duels and best partner has supported positive results");
        var state = new DraftState(420, "中路", 0, [], [], []);
        var starts = new DateTime(2026,10,1);
        var games = Enumerable.Range(0,48).Select(i =>
        {
            int id = i % 3 == 2 ? new[] { 99,45,112,7 }[i/12] : i%3 == 0 ? 1 : 25;
            bool win = id is 1 or 25;
            return sample with { Id = i + 1, At = starts.AddHours(i), ChampionId = id, Hero = lookup(id)!.Name,
                Win = win, Kills = win ? 12 : 0, Assists = win ? 8 : 0, Deaths = win ? 1 : 10,
                Peers = [sample.Peers[0],sample.Peers[1] with { Role = "打野" }] };
        }).ToArray();
        var source = games.Append(games[0]).Append(games[0] with { Id = 500, Queue = 440 })
            .Append(games[0] with { Id = 501, Role = "上路" }).Reverse();
        var adapted = Draft.Analyze(state, source, [], lookup, new(DraftStrategy.个人自适应));
        var replay = adapted.Detail.Backtest;
        Check(replay.Trials.Length == 46 && replay.Trials[0].History == 2 && !replay.Trials[0].Matched &&
            !replay.Trials[0].TopThree && replay.Trials[0].Actual == 99 &&
            replay.Trials[0].Experience == 5 && replay.Trials[0].Performance == 5,
            "walk-forward replay includes unseen actual choices, no duplicate, queue or lane contamination");
        Check(replay.Performance.Weight > 5 && replay.Experience.Weight > 5 &&
            adapted.Picks[0].Evidence.Contains("自适应") && replay.Trials[^1].Performance > 5,
            "prior actual wins adjust only supported signals with bounded transparent weights");
        var altered = games.Select((g,i) => i < 32 ? g : g with
        {
            Win = !g.Win, Kills = 1000, ChampionId = 112, Peers = [], Patch = "future"
        });
        var future = Draft.Analyze(state, altered, [new() { ChampionId = 112, ChampionPoints = 999999 }], lookup);
        var before = replay.Trials.Single(t => t.Id == 33);
        var after = future.Detail.Backtest.Trials.Single(t => t.Id == 33);
        Check(before.First == after.First && before.Baseline == after.Baseline && before.Experience == after.Experience &&
            before.Performance == after.Performance && replay.Trials.Take(30).SequenceEqual(future.Detail.Backtest.Trials.Take(30)),
            "current outcome, future games and today's mastery cannot alter a historical recommendation");
        var overlapping = games.Take(3).Append(games[3] with { At = games[2].At })
            .Append(games[4] with { At = games[2].At.AddMinutes(2) });
        var tiny = Draft.Analyze(state, overlapping, [], lookup).Detail.Backtest;
        var asOf = Draft.Analyze(state,games,[],lookup,at: starts.AddHours(4).AddMinutes(5));
        Check(asOf.Detail.Pool.Sum(h => h.Games) == 4 && asOf.Detail.Backtest.Trials.Length == 2,
            "as-of recommendations ignore games still running and all later events");
        Check(tiny.Trials.All(t => t.History == 2) && tiny.Performance.Weight == 5 &&
            Draft.Analyze(state with { Lane = "未知" }, games, [], lookup).Detail.Backtest.Trials.Length == 0,
            "overlapping matches never train each other and missing lanes suppress calibration");

        using var view = new DraftReportWindow(plan) { StartPosition = FormStartPosition.Manual,
            Location = new Point(-32000, -32000) };
        view.Show();
        Application.DoEvents();
        var tabs = view.Controls.OfType<TabControl>().Single();
        Check(view.Controls.Find("radar",true).Single().AccessibleName!.Contains("前排"),
            "radar includes an accessible team comparison");
        void Capture(string file)
        {
            Application.DoEvents();
            if (Environment.GetEnvironmentVariable("LEAGUE_TEST_IMAGES") is not string output) return;
            using var image = new Bitmap(view.Width,view.Height);
            view.DrawToBitmap(image,new Rectangle(Point.Empty,image.Size));
            image.Save(Path.Combine(output,file));
        }
        Capture("draft-radar.png");
        tabs.SelectedIndex = 1;
        var matrix = tabs.SelectedTab!.Controls.OfType<ListView>().Single(v => v.AccessibleName == "个人克制矩阵");
        Check(matrix.Items.Cast<ListViewItem>().Any(row => row.Text == "安妮" && row.SubItems[1].Text.Contains("3/5")),
            "matrix renders real matchup rows");
        Capture("draft-matrix.png");
        view.Display(adapted);
        tabs.SelectedIndex = 2;
        Check(tabs.SelectedTab!.Controls.OfType<ListView>().Single().Items.Count == 46,
            "walk-forward tab lists the evaluated decisions");
        Capture("draft-replay.png");
        view.Display(Draft.Analyze(DraftState.Empty, [], []));
        Check(tabs.SelectedTab.Controls.OfType<ListView>().Single().Items.Count == 0, "clearing a profile clears the open backtest");
        view.Close();
    }

    private static void Scenarios(List<Game> history,Func<int,Champion?> lookup)
    {
        var state = new DraftState(420,"中路",1,[64],[103,54],[45])
            { EnemyRoles=["中路","上路"],AllyRoles=["未知"] };
        DraftPlan Read(DraftState input) => Draft.Analyze(input,history,[],lookup);
        var plan = Read(state);
        DraftScenario Pick(DraftPlan source, int hero=1) => source.Detail.Pool.Single(p=>p.Id==hero).Candidate!.Scenario!;
        var first = Pick(plan);
        Check(first.FormGames==14 && first.DuelGames==5 && first.PartnerGames==14,"推演分别记录表现、唯一对位和同队样本");
        Check(first.Points.Duel>0 && first.Points.Partner<0,"对位与同队贡献各自保留方向");
        Check(plan.Picks.All(p=>p.Scenario!.Points.Score==p.Fit),"候选展示与推演分项使用同一合计");
        Check(plan.Detail.Pool.Single(p=>p.Id==45).Blocked=="已禁用","英雄池区分禁用");
        Check(plan.Detail.Pool.Single(p=>p.Id==103).Blocked=="对方已亮","英雄池区分对方选用");
        Check(Read(state with {Allies=[22]}).Detail.Pool.Single(p=>p.Id==22).Blocked=="队友已亮","英雄池区分队友选用");
        Check(plan.Detail.Reserve(1) is { Games:>=5, Available:true } backup && backup.Id!=1,"后备优先其他有五场的可用候选");
        var solo = Read(state with { Bans=[45,25,99,22] });
        Check(solo.Detail.Reserve(1)==null && solo.Detail.Replacement(solo.Detail.Pool.First()).Contains("暂无其他"),
            "仅剩一名可用英雄不推荐自身作为后备");
        Check(plan.Detail.Threats.Single(t=>t.Threat=="开团").Enemies.SequenceEqual(["墨菲特"]),"开团威胁可追溯对方英雄");
        Check(first.Pending.Contains("开团") && !Pick(plan,25).Pending.Contains("开团"),"更换保护英雄减少未确认的开团应对");
        Check(Pick(plan,25).Added.Contains("保护"),"替换侧重新增能力");
        Check(Pick(Read(state with {Self=25})).Lost.Contains("保护"),"替换提示原有保护消失");
        var maybe = Read(state with {EnemyRoles=["未知","上路"]});
        Check(Pick(maybe).Points.Duel < first.Points.Duel && Pick(maybe).Points.Duel>0,"单一可能对位降低倍率");
        var unknown = Read(state with {EnemyRoles=[]});
        Check(Pick(unknown).Points.Duel==0 && unknown.Counters.Length>0,"多个未分路敌人只展示历史记录");
        var conflict = Read(state with {EnemyRoles=["中路","中路"]});
        Check(Pick(conflict).DuelGames==0 && conflict.Detail.DuelRule.Contains("冲突"),"重复敌方位置不得叠加对位依据");
        Check(Pick(Read(state with {AllyRoles=["中路"]})).DuelGames==0,"我方分路冲突时停用对位贡献");
        Check(Pick(Read(state with {Lane="未知"})).DuelGames==0,"本人分路待确认时不混合对位贡献");
        var blank = Read(state with {Enemies=[]});
        Check(blank.Detail.Threats.Length==0 && Pick(blank).Pending=="—","撤销预选后清除威胁");
        var capped = Draft.Analyze(state,Enumerable.Range(1,45).Select(i=>history[0] with {Id=i}),[],lookup);
        Check(Pick(capped) is { FormGames:20, DuelGames:45 },"单英雄近期窗口和历史对位窗口独立");
        Check(capped.Detail.Backtest.Audit.Contains("尚未改变"),"单候选不制造自适应决策变化");
        var only = Draft.Analyze(state with {Lane="未知"},[],[new(){ChampionId=25,ChampionPoints=130}],lookup);
        Check(only.Detail.Pool.Single().Tier=="仅熟练度","仅积分缺等级不误作训练计划");

        using var view=new DraftReportWindow(plan) { StartPosition=FormStartPosition.Manual,Location=new(-32000,-32000) };
        view.Show();
        var tabs=view.Controls.OfType<TabControl>().Single();
        tabs.SelectedIndex=3;
        Application.DoEvents();
        var list=tabs.SelectedTab!.Controls.OfType<ListView>().Single();
        var detail=tabs.SelectedTab.Controls.OfType<TextBox>().Single();
        Check(list.Items.Count==plan.Detail.Pool.Count(h=>h.Available),"推演表只允许可用候选");
        list.Items.Cast<ListViewItem>().Single(i=>i.Text=="安妮").Selected=true;
        Check(detail.Text.Contains("安妮") && detail.Text.Contains("备选"),"选择候选显示针对性的后备和推演");
        DevelopmentChecks.Capture(view,"draft-scenarios");
        view.Display(blank);
        Check(!detail.Text.Contains("墨菲特"),"推演窗口随上一轮敌方预选撤销而更新");
        view.Display(Draft.Analyze(DraftState.Empty,[],[]));
        Check(list.Items.Count==0 && !detail.Text.Contains("安妮"),"清空档案后无旧候选或说明残留");
    }

    private static void Strategies(Game game, Func<int, Champion?> lookup)
    {
        var state = new DraftState(420, "中路", 0, [64], [103], []);
        var now = new DateTime(2026, 12, 22, 18, 0, 0);
        var practice = new PracticePlan(420, "中路", 25, now.AddHours(-1), CoachStat.参团率, .5, .53, 5);
        var games = Enumerable.Range(1, 12).Select(i => game with
        {
            Id = i, Win = i % 2 == 0, ChampionId = i <= 6 ? 1 : 25,
            Peers = [game.Peers[0] with { ChampionId = (i <= 6) == (i % 2 == 0) ? 103 : 7 },
                game.Peers[1] with { ChampionId = (i <= 6) == (i % 2 == 0) ? 22 : 64 }]
        }).ToArray();
        DraftRow Pick(DraftStrategy strategy, DraftWeights? weights = null, PracticePlan? goal = null) =>
            Draft.Analyze(state, games, [], lookup, new(strategy, weights), goal == null ? [] : [goal], now).Picks[0];
        Check(Pick(DraftStrategy.克制对位).Title == "安妮" && Pick(DraftStrategy.队友配合).Title == "莫甘娜" &&
            Pick(DraftStrategy.补全阵容).Title == "莫甘娜" && Pick(DraftStrategy.稳健上分).Title == "安妮",
            "opposing duel and ally records respond to strategy without changing the sample");
        Check(Pick(DraftStrategy.自定义, new(0, 10, 0, 0, 0)).Title == "安妮" &&
            Pick(DraftStrategy.自定义, new(0, 0, 0, 10, 0)).Title == "莫甘娜" &&
            !new DraftWeights(0,0,0,0,0).Valid, "custom weights isolate individual sources and reject empty weights");
        Check(Pick(DraftStrategy.英雄练习, goal: practice).Reason.Contains("训练计划") &&
            !Pick(DraftStrategy.英雄练习, goal: practice with { Role = "上路" }).Evidence.Contains("训练计划") &&
            !Pick(DraftStrategy.英雄练习, goal: practice with { Queue = 440 }).Evidence.Contains("训练计划") &&
            !Pick(DraftStrategy.英雄练习, goal: practice with { Started = now.AddDays(-8) }).Evidence.Contains("训练计划"),
            "practice only promotes an active matching hero, lane and queue");
        var month = practice with { Period = TrainingPeriod.本月, Started = now.AddDays(-15) };
        var trainingOnly = Draft.Analyze(state, [], [], lookup, new(DraftStrategy.英雄练习), [practice], now);
        Check(trainingOnly.Picks is [{ Title: "莫甘娜", Confidence: "仅计划" }] &&
            Draft.Analyze(state with { Bans = [25] }, [], [], lookup, new(DraftStrategy.英雄练习), [practice], now).Picks.Length == 0,
            "valid plan can suggest a hero outside the recent pool, respecting bans and missing mastery");
        Check(Pick(DraftStrategy.英雄练习, goal: month).Reason.Contains("本月") &&
            !Pick(DraftStrategy.英雄练习, goal: month with { Stopped = now.AddDays(-1) }).Reason.Contains("训练计划"),
            "practice respects longer monthly plans and early closure");
        var shallow = Draft.Analyze(state with { Allies = [], Enemies = [] }, games.Take(7), [], lookup,
            new(DraftStrategy.英雄练习));
        Check(shallow.Picks[0].Title == "莫甘娜" && shallow.Picks[0].Reason.Contains("英雄池"),
            "practice surfaces a shallow backup when no scoped plan exists");
    }

    private static void Simulator(List<Game> games)
    {
        var path = Directory.CreateTempSubdirectory("draft-test-");
        try
        {
            var db = new Archive(path.FullName);
            var profile = new Profile("test/first", "模拟档案");
            db.Write(profile, games);
            using var view = new DraftSimulator(db, profile, games, []) {
                StartPosition = FormStartPosition.Manual, Location = new Point(-32000,-32000) };
            view.Show();
            Application.DoEvents();
            T Find<T>(string name) where T : Control => (T)view.Controls.Find(name, true).Single();
            void Set(string name, int id)
            {
                var box = Find<ComboBox>(name);
                box.SelectedItem = box.Items.Cast<Champion>().Single(c => c.Id == id);
            }
            Set("slot0", 54);
            Set("slot5", 22);
            Set("slot10", 7);
            Set("slot15", 45);
            Set("candidateA", 25);
            Set("candidateB", 45);
            Check(Find<Label>("comparisonA").Text.Contains("保护") && Find<Label>("comparisonB").Text.Contains("禁用"),
                "offline comparison calculates the new coverage and rejects bans");
            Set("candidateB", 1);
            Find<Button>("analysis").PerformClick();
            var report = view.OwnedForms.OfType<DraftReportWindow>().Single();
            Check(report.Visible && Find<Label>("comparisonA").Text.Contains("适配"),
                "offline simulator reports candidate fit and opens its own radar");
            report.Close();
            Set("slot9", 54);
            Check(Find<ComboBox>("slot9").SelectedIndex == 0, "duplicate manual picks do not enter the draft");
            Find<TextBox>("presetName").Text = "中路备战";
            Find<Button>("save").PerformClick();
            var saved = new Archive(path.FullName).Drafts(profile.Key).Single();
            Check(saved.Snapshot().Bans.SequenceEqual([7,45]) && saved.Snapshot().Enemies.SequenceEqual([22]) &&
                saved.Snapshot().EnemyRoles.SequenceEqual(["上路"]) && db.Drafts("test/second").Length == 0,
                "named drafts preserve both sides and lanes across restart, isolated by profile");
            Find<Button>("clear").PerformClick();
            Check(Find<ComboBox>("slot0").SelectedIndex == 0, "reset clears draft selections");
            Find<Button>("load").PerformClick();
            Check(Find<Label>("comparisonA").Text.Contains("保护") && Find<Label>("comparisonB").Text.Contains("爆发"),
                "loading a preset restores both comparisons");
            if (Environment.GetEnvironmentVariable("LEAGUE_TEST_IMAGES") is string output)
            {
                using var image = new Bitmap(view.Width, view.Height);
                view.DrawToBitmap(image, new Rectangle(Point.Empty, image.Size));
                image.Save(Path.Combine(output, "draft-simulator.png"));
            }
            view.Close();
            db.Clear(profile.Key);
            Check(db.Drafts(profile.Key).Length == 0, "clearing profile also clears its offline plans");
        }
        finally { path.Delete(true); }
    }

    private static void CheckCoverageAndPairs(Game game, Func<int, Champion?> lookup)
    {
        var state = DraftState.Read(JObject.Parse("""
            {"queueId":420,"localPlayerCellId":0,
             "myTeam":[{"cellId":0,"assignedPosition":"MIDDLE","championId":22},
                       {"cellId":1,"assignedPosition":"TOP"},
                       {"cellId":2,"assignedPosition":"JUNGLE","championPickIntent":64}],
             "theirTeam":[{"championId":54},{"championId":99999}]}
            """), null);
        var partial = Draft.Analyze(state, [game], [], lookup);
        Check(partial.OurProfile.Contains("43") && partial.TheirProfile.Contains("1/2") &&
            Draft.Analyze(state with { Enemies = [99999] }, [], [], lookup).TheirProfile.Contains("待确认"),
            "score covers three of seven traits and separates unrecognized heroes from missing traits");
        Check(partial.Picks.Single().Evidence.Contains("43 → 43") && partial.Picks.Single().Evidence.Contains("失去持续输出"),
            "preview replaces the current pick and reports gains and losses even if the score is unchanged");
        var full = Draft.Analyze(state with { Self = 25, Allies = [22, 54] }, [], [], lookup);
        Check(full.OurProfile.Contains("100"), "physical, magic, control, frontline, engage, peel and DPS cover all seven traits");

        var options = new[] { game, game with { Id = 999, ChampionId = 25, Hero = "莫甘娜" } };
        var danger = state with { Self = 0, Allies = [], Enemies = [54] };
        var protective = Draft.Analyze(danger, options, [], lookup);
        Check(protective.Picks[0].Title == "莫甘娜" && protective.Picks[0].Evidence.Contains("开团") &&
            protective.Picks[0].Evidence.Contains("保护") && protective.Counters.Length == 0 &&
            Draft.Analyze(danger with { Enemies = [] }, options, [], lookup).Picks[0].Title == "安妮",
            "revealed engage favors peel without inventing personal matchups");
        var engage = Draft.Analyze(danger with { Enemies = [22] },
            [game with { ChampionId = 54, Hero = "墨菲特" }], [], lookup);
        var sustained = Draft.Analyze(danger, [game with { ChampionId = 22, Hero = "艾希" }], [], lookup);
        Check(protective.Picks[0].Tactic.Contains("墨菲特") &&
            engage.Picks[0].Tactic.Contains("艾希") && engage.Picks[0].Tactic.Contains("先手") &&
            sustained.Picks[0].Tactic.Contains("墨菲特") && sustained.Picks[0].Tactic.Contains("持续输出"),
            "trait responses identify the actual enemy showing engage, sustained damage or frontline");

        var samples = Enumerable.Range(0, 6).Select(i => game with
        {
            Id = i + 1, Win = i < 4, Peers = [
                new("ally", "搭档", "李青", true, null, 64, i == 5 ? "上路" : "打野"),
                new("other", "队友", "艾希", true, null, 22, "下路")]
        }).ToList();
        var duo = Draft.Analyze(state with { Self = 1 }, samples, [], lookup);
        Check(duo.Partners.Single().Reason.Contains("中野") && duo.Partners.Single().Stat.StartsWith("5 场 4 胜") &&
            duo.Picks.Single().Reason.Contains("配合 4/5"), "mid jungle duo excludes a different revealed lane in both display and ranking");
        Check(duo.Pool.Summary.Contains("前排") && !duo.Pool.Summary.Contains("魔法"),
            "regular pool distinguishes absent types from supported damage");
        var bottom = Draft.Analyze(new(420, "下路", 22, [], [], []), samples.Select(g => g with
        {
            Role = "下路", ChampionId = 22, Hero = "艾希",
            Peers = [new("a", "搭档", "莫甘娜", true, null, 25, "辅助"), g.Peers[0]]
        }), [], lookup);
        Check(bottom.Partners.First().Reason.Contains("下辅") && bottom.Partners.First().Title.Contains("莫甘娜"),
            "bottom carry prioritizes the support pairing when no ally has picked yet");
    }

    private static void ParserChecks()
    {
        var data = JObject.Parse("""
            {"json":{"info":{"gameId":91,"queueId":420,"gameDuration":1800,
                "participants":[{"puuid":"target","riotIdGameName":"旧名字","teamId":100,"championId":1,
                    "kills":3,"deaths":1,"assists":7,"win":true,"goldEarned":9100}]}}}
            """);
        var parser = new Parsers.MatchParserSgp();
        Panel? Parse(string id, string name) =>
            parser.ParseGameToPanelFromSgpAsync(data, id, name, "", 1).GetAwaiter().GetResult();
        using var missing = Parse("", "");
        using var wrong = Parse("another", "旧名字");
        Check(missing == null && wrong == null, "missing or mismatched accounts never use the first participant");
        using var panel = Parse("target", "新名字");
        Check(panel is Controls.MatchListPanel { MatchInfo: { GameId: 91, Kills: 3, DamageText: "—" } match }
            && !match.GoldText.Contains('|') && match.BlueTeam.Single().IsSelf && data["json"] != null,
            "renamed player, incomplete match, missing metrics and preserved input");
    }
}
