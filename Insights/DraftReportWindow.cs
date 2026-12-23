using League.Controls;

namespace League.Insights;

internal sealed class DraftReportWindow : Form
{
    private readonly Label heading, scope, pairing, replay, calibration;
    private readonly DraftRadar radar;
    private readonly TextBox evidence, preview;
    private readonly MetricGrid pool, matrix, partners, trials, scenarios;
    private readonly Label projection;
    private DraftPlan? plan;
    private int U(int n) => LogicalToDeviceUnits(n);

    internal static void Open(Form owner, DraftPlan? plan)
    {
        if (plan == null) return;
        if (owner.OwnedForms.OfType<DraftReportWindow>().FirstOrDefault() is { } existing)
        {
            existing.Display(plan);
            existing.Activate();
            return;
        }
        var report = new DraftReportWindow(plan) { TopMost = owner.TopMost,
            StartPosition = FormStartPosition.Manual, Location = owner.Location };
        report.Show(owner);
    }

    internal DraftReportWindow(DraftPlan initial)
    {
        Text = "联盟视界    ·    选人分析";
        BackColor = Studio.Background(true);
        ForeColor = Studio.Ink(true);
        ShowInTaskbar = false;
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.CenterScreen;
        KeyPreview = true;
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) Close(); };
        Padding = new Padding(U(15));
        var screen = Screen.FromControl(this).WorkingArea;
        MinimumSize = new(Math.Min(U(785),screen.Width),Math.Min(U(510),screen.Height));
        ClientSize = new(Math.Min(U(1000),screen.Width-U(35)), Math.Min(U(665),screen.Height-U(58)));
        Shown += (_,_) => ThemeDrawing.Caption(this,true);
        Label Line(int height, Color color, string text = "") => new()
        {
            Dock = DockStyle.Top, Height = U(height), TextAlign = ContentAlignment.MiddleLeft,
            Text = text, UseMnemonic = false, ForeColor = color, AutoEllipsis = true
        };
        MetricGrid Grid(string title, params (string Name, int Width)[] columns)
        {
            var list = new MetricGrid { AccessibleName = title, Dock = DockStyle.Fill, FullRowSelect = true,
                MultiSelect = false, View = View.Details, HideSelection = false, BorderStyle = BorderStyle.None,
                ShowItemToolTips = true, ForeColor = ForeColor, BackColor = Studio.Sheet(true) };
            foreach (var (label,width) in columns) list.Columns.Add(label,U(width));
            list.SizeChanged += (_,_) => FitColumns(list);
            return list;
        }
        var tabs = new DeskTabs { Dock = DockStyle.Fill, ForeColor = ForeColor };
        void Page(string name, params Control[] controls)
        {
            var page = new TabPage(name) { BackColor = BackColor, Padding = new Padding(0,U(6),0,0) };
            page.Controls.AddRange(controls);
            tabs.TabPages.Add(page);
        }
        heading = Line(34,ThemeDrawing.Gold);
        radar = new DraftRadar { Dock = DockStyle.Left, Width = U(360) };
        pool = Grid("自动识别的英雄池", ("英雄",109),("分层",84),("适配分",70),("胜 / 场",80),("近20场",73),("熟练",66),("位置",94));
        scope = Line(39,Studio.Muted(true));
        evidence = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Bottom,
            Height = U(164), BorderStyle = BorderStyle.None, BackColor = BackColor, ForeColor = ForeColor,
            AccessibleName = "适配分依据" };
        pool.SelectedIndexChanged += (_,_) => evidence.Text = pool.SelectedItems.Count == 1
            ? pool.SelectedItems[0].ToolTipText : "";
        var right = new Panel { Dock = DockStyle.Fill, Padding = new Padding(U(12),0,0,0) };
        right.Controls.AddRange([pool,scope,evidence]);
        var rules = Line(46,Studio.Muted(true),
            "同模式近 200 场。主力 ≥10 场，常用 5–9 场，备选 1–4 场。常用及主力最近 20 场未出现时标为近期少用。\n" +
            "选中一行查看依据。适配分从 50 起算，各项按策略加权后乘以 2.5 / 基础权重总和，合计限制为 0–100。");
        rules.Dock = DockStyle.Bottom;
        Page("雷达与英雄池",right,radar,rules);

        matrix = Grid("个人克制矩阵");
        partners = Grid("同队搭档",("我的英雄",130),("队友英雄",130),("组合",105),("胜 / 场",160),("参考",180));
        partners.Dock = DockStyle.Bottom;
        partners.Height = U(170);
        pairing = Line(36,ThemeDrawing.Gold);
        pairing.Dock = DockStyle.Bottom;
        var matrixHint = Line(52,Studio.Muted(true),
            "个人克制矩阵    每行是我的可用英雄，每列是对手。仅统计分路明确且对手唯一的对局，单元格为胜场 / 总场数。\n" +
            "横线为无样本，* 表示不足 5 场。最佳搭档需至少 5 场且胜多负少。整局胜负无法单独证明克制或配合效果。");
        Page("克制与搭档",matrix,matrixHint,pairing,partners);

        replay = Line(38,ThemeDrawing.Gold);
        calibration = Line(76,ForeColor);
        trials = Grid("逐场回测",("开局",124),("此前场数",82),("稳健首选",125),("自适应首选",128),("实选",110),
            ("实选位置",98),("结果",66),("场次 / 表现权重",139));
        var explanation = Line(90,Studio.Muted(true),
            "仅用本场开始前已结束的同分路对局，至少两名不同候选。不回填当时的阵容、禁选、熟练度和训练计划。\n" +
            "场次高组为此前该英雄至少 5 场，表现高组为此前表现分为正。首次使用不校准，至少 20 场且每组 ≥5 场才调整。\n" +
            "各组各加 3 胜 3 负平滑。权重调整取高低组胜率差 × 10 四舍五入，最多 ±2，其余沿用稳健策略。\n" +
            "仅“个人自适应”策略应用这些权重。表中结果属于实选英雄，未选择的英雄无法得知胜负。");
        explanation.Dock = DockStyle.Bottom;
        Page("历史回测",trials,calibration,replay,explanation);
        projection = Line(50,ThemeDrawing.Gold);
        scenarios = Grid("动态候选对照",("英雄",104),("适配",65),("表现",62),("场次",62),("熟练",62),
            ("对位",62),("阵容",62),("配合",62),("练习",62),("三类场数",120),("替换后变化",204));
        preview = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical,
            Dock = DockStyle.Bottom, Height = U(178), BorderStyle = BorderStyle.None,
            BackColor = Studio.Sheet(true), ForeColor = ForeColor, AccessibleName = "阵容推演依据" };
        var hint = Line(65,Studio.Muted(true),
            "选中候选查看替换结果和禁选后备。后备优先取至少 5 场的最高分可用英雄。三类场数依次为表现、对位、同队。\n" +
            "适配从 50 分起逐项相加，最终限制在 0–100 分。对位和配合各加 3 胜 3 负平滑，同局多个队友只计一次。\n" +
            "对方威胁来自已亮英雄的本地标签。缺项表示尚未识别到应对能力，无法据此预测胜负。");
        hint.Dock = DockStyle.Bottom;
        scenarios.SelectedIndexChanged += (_,_) => ShowProjection();
        Page("阵容推演",scenarios,projection,preview,hint);
        Controls.AddRange([tabs,heading]);
        Display(initial);
    }

    internal void Display(DraftPlan next)
    {
        if (IsDisposed || ReferenceEquals(plan,next)) return;
        plan = next;
        var detail = next.Detail;
        heading.Text = $"{next.Context}    /    {detail.Strategy}    ·    {next.Advice}";
        radar.Display(next);
        scope.Text = $"英雄池识别 {detail.Pool.Length} 名    ·    可用 {detail.Pool.Count(x => x.Available)} 名    ·    适配分不代表胜率";
        int? previous = scenarios.SelectedItems.Count == 1 ? (scenarios.SelectedItems[0].Tag as DraftMember)?.Id : null;
        var grids = new[] { pool,matrix,partners,trials,scenarios };
        foreach (var list in grids) { list.BeginUpdate(); list.Items.Clear(); }
        try
        {
            evidence.Clear();
            foreach (var hero in detail.Pool)
            {
                var item = new ListViewItem(new[] { hero.Name,hero.Tier,hero.Candidate?.Fit?.ToString() ?? "禁选",
                    hero.Games == 0 ? "—" : $"{hero.Wins}/{hero.Games}",hero.Recent.ToString(),
                    hero.Mastery == 0 ? "—" : $"{hero.Mastery}级",hero.Roles }) {
                    ToolTipText = (hero.Candidate?.Evidence ?? detail.Replacement(hero))
                        .ReplaceLineEndings(Environment.NewLine) };
                pool.Items.Add(item);
                static string Points(double n) => n.ToString("+0.0;-0.0;0");
                var pick = hero.Candidate;
                if (pick?.Scenario is not { } scenario) continue;
                var score = scenario.Points;
                scenarios.Items.Add(new ListViewItem(new[] { hero.Name,score.Score.ToString(),Points(score.Form),
                    Points(score.Experience),Points(score.Mastery),Points(score.Duel),Points(score.Coverage),
                    Points(score.Partner),Points(score.Practice),scenario.Samples,scenario.Changes })
                    { Tag = hero, ToolTipText = item.ToolTipText });
            }
            if (pool.Items.Count > 0)
            {
                pool.Items[0].Selected = true;
                evidence.Text = pool.Items[0].ToolTipText;
            }
            else evidence.Text = "暂无个人英雄池记录，请同步战绩或切换分路。";
            var selection = scenarios.Items.Cast<ListViewItem>().FirstOrDefault(i => ((DraftMember)i.Tag!).Id == previous)
                ?? scenarios.Items.Cast<ListViewItem>().FirstOrDefault();
            if (selection != null) selection.Selected = true;
            projection.Text = $"{detail.DuelRule}    ·    可用 {scenarios.Items.Count} 名    ·    已识别威胁 {detail.Threats.Length} 类\n{next.Pool.Practice}";
            ShowProjection();
            ShowMatrix(detail);
            ShowReplay(detail);
        }
        finally { foreach (var list in grids) { list.EndUpdate(); FitColumns(list); } }
    }

    private void ShowProjection()
    {
        if (plan == null) return;
        var detail = plan.Detail;
        var item = scenarios.Items.Cast<ListViewItem>().FirstOrDefault(i => i.Selected);
        var lines = new List<string>();
        if (item?.Tag is DraftMember { Candidate: { Scenario: { } scenario } pick } hero)
        {
            lines.Add($"{hero.Name}    {pick.Stat}    {pick.Confidence}");
            lines.Add(pick.Preview);
            lines.Add(scenario.Response);
            lines.Add(detail.Replacement(hero));
        }
        else lines.Add("暂无可用候选，请同步战绩或检查分路和禁选。");
        lines.Add("当前阵容    ·    对方威胁与我方应对");
        lines.AddRange(detail.Threats.Select(t => t.Summary).DefaultIfEmpty("等待对方亮出可识别的英雄。"));
        preview.Text = string.Join(Environment.NewLine,lines);
    }

    private void FitColumns(MetricGrid list)
    {
        if (list.Columns.Count < 2) return;
        int free = list.ClientSize.Width - list.Columns.Cast<ColumnHeader>().SkipLast(1).Sum(c => c.Width);
        int width = Math.Max(U(list == pool ? 96 : 140),free);
        if (list.Columns[^1].Width != width) list.Columns[^1].Width = width;
    }

    private void ShowMatrix(DraftDetail detail)
    {
        matrix.Columns.Clear();
        matrix.Columns.Add("我的英雄",U(122));
        var rivals = detail.Duels.GroupBy(x => x.Other).OrderByDescending(g => detail.Opponents.Contains(g.Key))
            .ThenByDescending(g => g.Sum(p => p.Count))
            .Select(g => g.Key).ToArray();
        foreach (int id in rivals)
            matrix.Columns.Add(detail.Name(id) + (detail.Opponents.Contains(id) ? "（已亮）" : ""),U(130));
        var cells = detail.Duels.ToDictionary(x => (x.Pick,x.Other));
        if (rivals.Length == 0) matrix.Columns.Add("暂无匹配的个人对位记录",U(300));
        foreach (var hero in detail.Pool.Where(h => h.Available))
        {
            var row = new ListViewItem(hero.Name);
            foreach (int id in rivals) row.SubItems.Add(cells.GetValueOrDefault((hero.Id,id))?.Sample ?? "—");
            matrix.Items.Add(row);
        }
        pairing.Text = detail.Best is { } best
            ? $"最佳搭档    {detail.Name(best.Pick)} + {detail.Name(best.Other)}     {best.Sample}    ·    按平滑胜率排序"
            : "最佳搭档待确认    ·    尚无满足样本和胜场条件的组合";
        foreach (var pair in detail.Partners)
            partners.Items.Add(new ListViewItem(new[] { detail.Name(pair.Pick),detail.Name(pair.Other),
                pair.Duo.Length == 0 ? "同队" : pair.Duo,pair.Sample,pair.Count < 5 ? "样本少" :
                    pair.Wins*2 > pair.Count ? "胜多负少" : pair.Wins*2 == pair.Count ? "持平" : "负多胜少" }));
    }

    private void ShowReplay(DraftDetail detail)
    {
        var result = detail.Backtest;
        replay.Text = result.Summary;
        calibration.Text = string.Join(Environment.NewLine,result.Experience.Summary("场次"),
            result.Performance.Summary("表现"),result.Audit);
        foreach (var row in result.Trials.Reverse())
            trials.Items.Add(new ListViewItem(new[] { $"{row.At:MM.dd HH:mm}",row.History.ToString(),
                detail.Name(row.Baseline),detail.Name(row.First),detail.Name(row.Actual),
                row.Matched ? "首选" : row.TopThree ? "前三" : row.Prior == null ? "首次使用" : "前三之外",
                row.Win ? "胜" : "负",$"{row.Experience} / {row.Performance}" }));
    }
}
