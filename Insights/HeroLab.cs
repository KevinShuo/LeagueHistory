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
        Text = $"英雄生涯    ·    {profile.Label}";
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
        string[] sections = ["高光纪录", "个人对位", "队友协同", "出装顺序", "基石符文", "版本与位置", "成长明细"];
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
        tables[3].SelectedIndexChanged += (_, _) =>
            transactions.Text = tables[3].SelectedItems.Count == 0 ? "" : tables[3].SelectedItems[0].ToolTipText;
        Controls.AddRange([tabs,footer,graph,summary,filters]);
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
        transactions.Clear();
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
        Groups(1,report.Duels);
        Groups(2,report.Partners);
        Groups(4,report.Runes);
        Groups(5,report.Patches,"版本    ");
        Groups(5,report.Lanes,"位置    ");
        Groups(6,report.Growth,"第 ");
        PresentTab();
    }

    private void Add(int index, string name, string value, Game game, string? detail = null)
    {
        string when = $"{game.At:yyyy.MM.dd HH:mm}    {(game.Win ? "胜" : "负")}    {game.Kills}/{game.Deaths}/{game.Assists}";
        tables[index].Items.Add(new ListViewItem(new[] { name,value,when }) { Tag = game, ToolTipText = detail ?? $"{name}    {value}" });
    }

    private async void PresentTab()
    {
        loading?.Cancel();
        if (report is not { } stats || stats.Matches.Length == 0) return;
        string Count(HeroSample[] rows) => $"{rows.Sum(g => g.Count)}/{stats.Matches.Length} 场";
        if (tabs.SelectedIndex != 3)
        {
            footer.Text = tabs.SelectedIndex switch
            {
                0 => "纪录取当前筛选内有数据的场次。双击任一行打开复盘。",
                1 => $"对位可识别 {Count(stats.Duels)}。仅统计分路明确且唯一的对手，整局胜负不能证明英雄克制。",
                2 => "每场每名队友英雄只计一次。整局胜负反映历史搭配，无法证明协同效果。",
                4 => $"基石符文可识别 {Count(stats.Runes)}。缺失符文不计入，记录无法还原完整符文页。",
                5 => $"版本可识别 {Count(stats.Patches)}。版本和分路分别统计，样本可能重叠。",
                _ => "从最早一局连续分组，最后不足十局的部分以空心点显示。"
            } + "\n仅统计本地同模式记录，少于 5 场的分组样本少。";
            return;
        }
        using var pending = new CancellationTokenSource();
        loading = pending;
        tables[3].Items.Clear();
        transactions.Clear();
        footer.Text = "正在读取本地时间线…";
        try
        {
            var orders = await Task.Run(() => stats.Orders(archive, profile, pending.Token));
            if (pending.IsCancellationRequested || IsDisposed) return;
            foreach (var order in orders)
            {
                string Item(Moment m) => FormMain.Globals.resLoading?.GetItemById(m.Item ?? 0)?.Name ?? $"#{m.Item}";
                var first = order.Events.Where(e => e.Caption == "购买").Take(3).Select(Item);
                Add(3,$"{order.Match.Role}   ·   {order.Match.Patch}",string.Join(" → ",first),
                    order.Match,string.Join(Environment.NewLine, order.Events.AsEnumerable()));
            }
            if (orders.Length > 0) tables[3].Items[0].Selected = true;
            footer.Text = $"有购买记录 {orders.Length}/{stats.Matches.Length} 场。仅使用已保存时间线，终局装备不能还原购买顺序。\n" +
                "表中列出最早三次购买，选中一局查看完整交易（含卖出和撤销）。";
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is IOException or Microsoft.Data.Sqlite.SqliteException)
        {
            if (!pending.IsCancellationRequested && !IsDisposed) footer.Text = "本地时间线暂时无法读取。";
        }
        finally { if (ReferenceEquals(loading,pending)) loading = null; }
    }
}
