using League.Controls;

namespace League.Insights;

internal sealed class HeroLab : Form
{
    private readonly Archive archive;
    private readonly Profile profile;
    private readonly Game[] games;
    private readonly DeskTabs tabs = new() { Dock = DockStyle.Fill };
    private readonly MetricGrid[] tables;
    private readonly DeskPicker heroes, queues, lanes, metric;
    private readonly Label summary, footer;
    private readonly HeroGrowthChart graph;
    private readonly TextBox transactions;
    private readonly CheckBox groupRoutes = new();
    private readonly Button adopt = new();
    private readonly Label planText = new();
    private PracticePlan? proposal;
    private Func<bool>? profileAvailable;
    private HeroOrder[] orders = [];
    private HeroStats? report;
    private CancellationTokenSource? loading;
    private event Action<Game>? OpenMatch;
    private int U(int n) => LogicalToDeviceUnits(n);

    private sealed record Mode(int Queue, string Name)
    {
        public override string ToString() => Name;
    }

    internal static void Show(FormMain owner, Archive archive, Profile profile, ArchiveData data, int heroId = 0)
    {
        using var view = new HeroLab(archive, profile, data.Games, heroId, owner.NightMode);
        bool live = owner.Live(profile);
        view.profileAvailable = () => !live || owner.Live(profile);
        using var timer = new System.Windows.Forms.Timer { Interval = 500 };
        timer.Tick += (_, _) => { if (live && !owner.Live(profile)) view.Close(); };
        view.OpenMatch += game =>
        {
            if (!live || owner.Live(profile))
                Review.Show(owner,game,view.games,owner.Live(profile),archive,profile);
        };
        timer.Start();
        view.ShowDialog(owner);
    }

    internal HeroLab(Archive archive, Profile profile, IEnumerable<Game> source, int heroId, bool dark)
    {
        this.archive = archive;
        this.profile = profile;
        games = HeroStats.Owned(profile,source).OrderByDescending(g => g.At).ToArray();
        Text = $"英雄生涯    ·    英雄研究中心    ·    {profile.Label}";
        AutoScaleMode = AutoScaleMode.None;
        ShowInTaskbar = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Studio.Background(dark);
        ForeColor = Studio.Ink(dark);
        Padding = new Padding(U(16));
        var screen = Screen.FromControl(this).WorkingArea;
        MinimumSize = new Size(Math.Min(U(696),screen.Width),Math.Min(U(508),screen.Height));
        ClientSize = new Size(Math.Min(U(955),screen.Width-U(36)),Math.Min(U(664),screen.Height-U(58)));
        Shown += (_, _) => { ThemeDrawing.Caption(this,dark); PresentTab(); };
        FormClosed += (_, _) => loading?.Cancel();
        var filters = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true };
        DeskPicker Filter(string name, int width)
        {
            var picker = new DeskPicker(U(width)) { AccessibleName = name, BackColor = Studio.Sheet(dark), Height = U(34) };
            filters.Controls.Add(picker);
            return picker;
        }
        heroes = Filter("英雄",214);
        queues = Filter("模式",166);
        lanes = Filter("分路",132);
        metric = Filter("成长指标",148);
        metric.Items.AddRange(["成长 · 胜率","成长 · KDA"]);
        metric.SelectedIndex = 0;
        summary = new Label { Dock = DockStyle.Top, Height = U(63), ForeColor = Studio.Accent(dark),
            TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false };
        graph = new HeroGrowthChart(dark) { Dock = DockStyle.Top, Height = U(175) };
        footer = new Label { Dock = DockStyle.Bottom, Height = U(46), ForeColor = Studio.Muted(dark),
            TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false };
        tabs.ForeColor = ForeColor;
        string[] sections = ["高光纪录", "个人对位", "队友协同", "出装路线", "符文对照", "版本与时段", "周期与训练"];
        tables = sections.Select(section =>
        {
            var page = new TabPage(section) { BackColor = BackColor };
            var table = new MetricGrid { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None,
                FullRowSelect = true, MultiSelect = false, View = View.Details, HideSelection = false,
                BackColor = Studio.Sheet(dark), ForeColor = ForeColor, AccessibleName = section, ShowItemToolTips = true };
            table.Columns.Add(section,U(202));
            table.Columns.Add("记录与样本",U(326));
            table.Columns.Add("最近一局或纪录局    ·    双击复盘",U(275));
            table.SizeChanged += (_, _) =>
                table.Columns[1].Width = Math.Max(U(286),table.ClientSize.Width-U(477));
            table.ItemActivate += (_, _) =>
            {
                if (table.SelectedItems.Count == 1 && table.SelectedItems[0].Tag is Game game) OpenMatch?.Invoke(game);
            };
            page.Controls.Add(table);
            tabs.TabPages.Add(page);
            return table;
        }).ToArray();
        transactions = new TextBox { Dock = DockStyle.Bottom, Height = U(80), Multiline = true, ReadOnly = true,
            BackColor = BackColor, ForeColor = ForeColor, BorderStyle = BorderStyle.None, ScrollBars = ScrollBars.Vertical,
            AccessibleName = "本人装备交易明细" };
        tabs.TabPages[3].Controls.Add(transactions);
        groupRoutes.Text = "合并同分路前三次有效购买相同的路线";
        groupRoutes.Dock = DockStyle.Top;
        groupRoutes.Height = U(32);
        groupRoutes.CheckedChanged += (_,_) => ShowOrders();
        tabs.TabPages[3].Controls.Add(groupRoutes);
        tables[3].SelectedIndexChanged += (_, _) =>
            transactions.Text = tables[3].SelectedItems.Count == 0 ? "" : tables[3].SelectedItems[0].ToolTipText;
        foreach (int index in new[] { 1, 4, 5 })
        {
            var detail = new TextBox { Dock=DockStyle.Bottom, Height=U(54), Multiline=true, ReadOnly=true,
                BackColor=BackColor, ForeColor=ForeColor, BorderStyle=BorderStyle.None, ScrollBars=ScrollBars.Vertical,
                AccessibleName=sections[index]+"证据" };
            tabs.TabPages[index].Controls.Add(detail);
            var table = tables[index];
            table.SelectedIndexChanged += (_,_) => detail.Text = table.SelectedItems.Count == 0
                ? "" : table.SelectedItems[0].ToolTipText;
        }
        var training = new Panel { Dock=DockStyle.Bottom,Height=U(66) };
        planText.Dock = DockStyle.Fill;
        planText.TextAlign = ContentAlignment.MiddleLeft;
        planText.UseMnemonic = false;
        planText.AutoEllipsis = true;
        adopt.Text = "加入七天训练";
        adopt.Name = "heroTraining";
        adopt.FlatStyle = FlatStyle.Flat;
        adopt.ForeColor = Studio.Accent(dark);
        adopt.Dock = DockStyle.Right;
        adopt.Width = U(126);
        adopt.Click += (_,_) => Adopt();
        training.Controls.AddRange([planText,adopt]);
        tabs.TabPages[6].Controls.Add(training);
        Controls.AddRange([tabs,footer,graph,summary,filters]);
        SizeChanged += (_,_) => graph.Visible = ClientSize.Height >= U(594);
        graph.Visible = ClientSize.Height >= U(594);
        heroes.Items.AddRange(Career.Heroes(games));
        heroes.Enabled = heroes.Items.Count > 0;
        heroes.SelectedIndex = Math.Max(0,heroes.Items.FindIndex(h => h is CareerHero hero && hero.Id == heroId));
        if (!heroes.Enabled) heroes.Text = "暂无英雄记录";
        heroes.SelectionChangeCommitted += (_, _) => ChangeHero();
        queues.SelectionChangeCommitted += (_, _) => ChangeQueue();
        lanes.SelectionChangeCommitted += (_, _) => RefreshStats();
        metric.SelectionChangeCommitted += (_, _) => graph.Display(report?.Growth ?? [],metric.SelectedIndex == 1);
        tabs.SelectedIndexChanged += (_, _) => PresentTab();
        ChangeHero();
    }

    private void ChangeHero()
    {
        queues.Items.Clear();
        if (heroes.SelectedItem is CareerHero hero)
            queues.Items.AddRange(hero.Games.GroupBy(g => g.Queue).OrderByDescending(g => g.Count())
                .Select(group => new Mode(group.Key, group.First().Mode)));
        queues.SelectedIndex = 0;
        queues.Enabled = queues.Items.Count > 0;
        if (!queues.Enabled) queues.Text = "暂无模式";
        ChangeQueue();
    }

    private void ChangeQueue()
    {
        lanes.Items.Clear();
        lanes.Items.Add("全部分路");
        if (heroes.SelectedItem is CareerHero hero && queues.SelectedItem is Mode mode)
            lanes.Items.AddRange(hero.Games.Where(g => g.Queue == mode.Queue && g.Role is not ("" or "未知"))
                .Select(g => g.Role).Distinct());
        lanes.SelectedIndex = 0;
        RefreshStats();
    }

    private void RefreshStats()
    {
        loading?.Cancel();
        foreach (var table in tables) table.Items.Clear();
        foreach (TabPage page in tabs.TabPages)
            foreach (var detail in page.Controls.OfType<TextBox>()) detail.Clear();
        orders = [];
        groupRoutes.Enabled = adopt.Enabled = false;
        proposal = null;
        planText.Text = "";
        footer.Text = "";
        report = null;
        if (heroes.SelectedItem is not CareerHero hero || queues.SelectedItem is not Mode mode)
        {
            summary.Text = "此档案暂无对局，更新战绩后可查看英雄生涯。";
            graph.Display([],false);
            return;
        }
        report = HeroStats.Analyze(profile,games,hero.Id,mode.Queue,lanes.SelectedIndex == 0 ? null : lanes.Text);
        var rows = report.Matches;
        graph.Display(report.Growth,metric.SelectedIndex == 1);
        if (rows.Length == 0) { summary.Text = "当前筛选没有记录"; return; }
        var growth = new GrowthReport(hero.Name,rows[0].At,rows[^1].At,rows);
        summary.Text = $"{hero.Name}    {rows.Length} 场    ·    {growth.Result}    ·    {growth.Start:yyyy.MM.dd} – {growth.End:yyyy.MM.dd}\n" +
            growth.Detail + $"    参团 {rows.Average(x => x.Participation)?.ToString("P0") ?? "—"}";
        foreach (var best in report.Bests) Add(0,best.Name,best.Value,best.Match);
        void Groups(int index, HeroSample[] groups, string prefix = "")
        {
            foreach (var group in groups) Add(index,prefix + group.Name,group.Evidence,group.Games[^1]);
        }
        void Comparisons(int index,IEnumerable<HeroComparison> comparisons)
        {
            foreach (var row in comparisons)
            {
                var sample = row.Sample;
                Add(index,sample.Name,sample.Evidence,sample.Games[^1],row.Describe());
            }
        }
        Comparisons(1,HeroStats.Compare(report.Duels,"同分路其他对位"));
        Groups(2,report.Partners);
        Comparisons(4,HeroStats.Compare(report.Runes,"同分路其他基石"));
        Comparisons(5,report.Versions());
        Groups(5,report.Lanes,"位置    ");
        Groups(5,report.Times());
        Groups(6,report.Cycles().ToArray());
        Groups(6,report.Growth,"第 ");
        proposal = Trainer.Propose(rows.Where(g => HeroStats.KnownLane(g.Role)),DateTime.Now,hero.Id);
        adopt.Enabled = proposal != null;
        planText.Text = proposal is {} plan
            ? $"{plan.Role} · {plan.Objective}    基线 {plan.Format(plan.Baseline)}（{plan.Samples} 场）\r\n{plan.Practice}"
            : "暂无训练建议。同分路最近两组各需至少 5 场有效指标，且出现回落。";
        PresentTab();
    }

    private void Adopt()
    {
        if (proposal is not {} plan || profileAvailable?.Invoke() == false) return;
        try
        {
            plan = plan with { Started=DateTime.Now };
            if (Training.HasSevenDays(archive.Training(profile.Key),plan) &&
                Notice.Show(this,"已有同一英雄、分路和指标的七天计划，归档并重新开始？","替换计划",
                    MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            if (profileAvailable?.Invoke() == false) return;
            Training.Adopt(archive,profile,plan);
            planText.Text = $"已加入私人教练 · {plan.Role} · {plan.Objective}。后续 7 天跟踪此英雄、模式和分路。";
            adopt.Enabled = false;
        }
        catch (Exception error)
        {
            Infrastructure.AppEvents.Failed("hero.training",error);
            planText.Text = "计划未保存，请检查本地档案后重试。";
        }
    }

    private void Add(int index, string name, string value, Game game, string? detail = null)
    {
        string when = $"{game.At:yyyy.MM.dd HH:mm}    {(game.Win ? "胜" : "负")}    {game.Kills}/{game.Deaths}/{game.Assists}";
        tables[index].Items.Add(new ListViewItem(new[] { name,value,when }) { Tag = game, ToolTipText = detail ?? $"{name}    {value}" });
    }

    private async void PresentTab()
    {
        loading?.Cancel();
        if (report is not { } stats || stats.Matches.Length == 0 || tabs.SelectedIndex < 0) return;
        string Count(HeroSample[] rows) => $"{rows.Sum(g => g.Count)}/{stats.Matches.Length} 场";
        if (tabs.SelectedIndex != 3)
        {
            var current = tables[tabs.SelectedIndex];
            if (current.Items.Count > 0 && current.SelectedItems.Count == 0) current.Items[0].Selected = true;
            footer.Text = tabs.SelectedIndex switch
            {
                0 => "纪录取当前筛选内有数据的场次。双击任一行打开复盘。",
                1 => $"对位可识别 {Count(stats.Duels)}。仅统计分路明确且唯一的对手，整局胜负不能证明英雄克制。",
                2 => "每场每名队友英雄只计一次。整局胜负反映历史搭配，无法证明协同效果。",
                4 => $"基石符文可识别 {Count(stats.Runes)}。选中一行与同分路其他基石对照，缺失记录不计入。",
                5 => $"版本可识别 {Count(stats.Patches)}。同分路对照上一记录版本。开局按本地时间，时长另计。",
                _ => "按筛选后时间顺序统计连胜与连败。强弱期按完整十场组胜率比较，尾组仅展示。"
            } + "\n仅统计本地同模式记录，少于 5 场的分组样本少。";
            return;
        }
        using var pending = new CancellationTokenSource();
        loading = pending;
        orders = [];
        groupRoutes.Enabled = false;
        tables[3].Items.Clear();
        transactions.Clear();
        footer.Text = "正在读取本地时间线…";
        try
        {
            var loaded = await Task.Run(() => stats.Orders(archive, profile, pending.Token));
            if (pending.IsCancellationRequested || IsDisposed) return;
            orders = loaded;
            groupRoutes.Enabled = orders.Length > 0;
            ShowOrders();
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is IOException or Microsoft.Data.Sqlite.SqliteException)
        {
            if (!pending.IsCancellationRequested && !IsDisposed) footer.Text = "本地时间线暂时无法读取。";
        }
        finally { if (ReferenceEquals(loading,pending)) loading = null; }
    }

    private void ShowOrders()
    {
        tables[3].Items.Clear();
        transactions.Clear();
        if (report == null) return;
        string Trades(HeroOrder order) => string.Join(Environment.NewLine,order.Events.AsEnumerable());
        if (groupRoutes.Checked)
        {
            var routes = HeroRoute.Group(orders);
            foreach (var route in routes)
            {
                var latest = route.Orders[0];
                var sample = new HeroSample(route.Path,route.Orders.Select(x => x.Match).ToArray());
                Add(3,latest.Match.Role+" · "+route.Path,sample.Evidence,latest.Match,
                    route.Path+"    "+sample.Evidence+"\r\n最近一局\r\n"+Trades(latest));
            }
            footer.Text = $"可合并 {routes.Sum(r => r.Orders.Length)}/{report.Matches.Length} 场 · {routes.Length} 条路线。剔除已撤销购买，保留后来卖出的购买。\n" +
                "不足三次或撤销归属不明的对局仅见逐场明细。少于 5 场仅供查阅。";
        }
        else
        {
            foreach (var order in orders)
            {
                var route = new HeroRoute(HeroRoute.Purchases(order),[order]);
                Add(3,$"{order.Match.Role}   ·   {order.Match.Patch}",route.Items.Length == 0 ? "请核对原始交易" : route.Path,
                    order.Match,Trades(order));
            }
            footer.Text = $"有购买记录 {orders.Length}/{report.Matches.Length} 场。仅使用已保存时间线，终局装备不能还原购买顺序。\n" +
                "展示前三次未撤销购买，选中一局查看完整交易（含卖出和撤销）。";
        }
        if (tables[3].Items.Count > 0) tables[3].Items[0].Selected = true;
    }
}
