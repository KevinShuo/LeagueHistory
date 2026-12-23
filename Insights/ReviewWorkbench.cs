namespace League.Insights;

internal sealed partial class ReviewWorkbench : Panel
{
    private readonly Game game;
    private readonly bool night;
    private readonly Archive? archive;
    private readonly Profile? profile;
    private ReviewJournal journal;
    private readonly TextBox phases;
    private readonly Label emptyTimeline;
    private readonly ReviewVisual visual;
    private readonly ReviewLaneChart comparison;
    private readonly Game[] previous;
    private IReadOnlyDictionary<long,Timeline> history = new Dictionary<long,Timeline>();
    private bool writable;
    internal DeskTabs Tabs { get; } = new() { Dock = DockStyle.Fill };
    internal TabPage Summary { get; }
    internal TabPage Playback { get; }
    internal TabPage Visual { get; }
    internal TabPage HistoryPage { get; }
    internal TabPage Notes { get; }
    internal TabPage Marks { get; }
    internal TimelineView? Timeline { get; private set; }
    internal event Action<string>? Message;
    internal bool HasArchive => writable;
    private int U(int n) => LogicalToDeviceUnits(n);

    internal ReviewWorkbench(Game current, IReadOnlyList<Game> games, Archive? db, Profile? account, bool dark)
    {
        game = current;
        night = dark;
        archive = db;
        profile = account;
        Dock = DockStyle.Fill;
        BackColor = Studio.Background(night);
        Tabs.ForeColor = ForeColor = Studio.Ink(night);
        Controls.Add(Tabs);
        TabPage Page(string title)
        {
            var page = new TabPage(title) { BackColor = BackColor, ForeColor = ForeColor, Padding = new Padding(U(6)) };
            Tabs.TabPages.Add(page);
            return page;
        }
        Summary = Page("结算报告");
        Playback = Page("比赛时间线");
        emptyTimeline = Hint("暂未读取时间线。可从已连接的客户端读取，或导入本局的 Match-v5 时间线 JSON。");
        emptyTimeline.Dock = DockStyle.Fill;
        emptyTimeline.TextAlign = ContentAlignment.MiddleCenter;
        Playback.Controls.Add(emptyTimeline);
        Visual = Page("地图复盘");
        visual = new ReviewVisual(current.MapId,night);
        Visual.Controls.Add(visual);
        visual.Locate += (moment, playback) =>
        {
            if (playback) Tabs.SelectedTab = Playback;
            Timeline?.Locate(moment.Time,moment);
        };
        phases = new TextBox
        {
            Multiline = true, ReadOnly = true, Dock = DockStyle.Fill, BorderStyle = BorderStyle.None,
            BackColor = BackColor, ForeColor = ForeColor, ScrollBars = ScrollBars.Vertical,
            Text = ReviewReport.Phases(game, null), AccessibleName = "对线、顺逆风和资源分析"
        };
        BuildDecisions(Page("阶段分析"));
        HistoryPage = Page("同英雄对照");
        previous = ReviewReport.History(game, games);
        comparison = new ReviewLaneChart(night);
        comparison.Jump += t =>
        {
            Tabs.SelectedTab = Playback;
            Timeline?.Locate(t);
        };
        History(HistoryPage, previous);
        SetHistory(history);
        Marks = Page("书签与收藏");
        Notes = Page("笔记与待办");
        journal = ReviewJournal.Empty(game.Id);
        PracticePlan[] plans = [];
        if (db != null && account != null)
        {
            try
            {
                journal = db.ReadReview(account, game);
                plans = db.Training(account.Key).Active;
                writable = true;
            }
            catch (Exception) { writable = false; }
        }
        BuildMarkers();
        BuildNotes(plans, games);
        RefreshJournal();
        if (!writable)
        {
            foreach (var page in new[] { Notes, Marks })
            {
                foreach (Control c in page.Controls) c.Enabled = false;
                page.Controls.Add(Hint("档案不可用，私人复盘已暂停。请核对账号和档案后重新打开。"));
            }
        }
    }

    private Label Hint(string text) => new()
    {
        Text = text, AutoEllipsis = true, Dock = DockStyle.Top, Height = U(32),
        TextAlign = ContentAlignment.MiddleLeft, ForeColor = Studio.Muted(night), UseMnemonic = false
    };

    internal void SetHistory(IReadOnlyDictionary<long,Timeline> cache)
    {
        history = cache;
        var samples = TimelineStudy.Compare(game,Timeline?.Data,previous,cache);
        comparison.Display(samples,Timeline != null);
        ShowDecisions(samples);
    }

    private void History(TabPage page, Game[] rows)
    {
        var grid = new MetricGrid
        {
            Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = false,
            BorderStyle = BorderStyle.None, BackColor = Studio.Sheet(night), ForeColor = ForeColor,
            AccessibleName = "同英雄同模式历史对照", HideSelection = false
        };
        int[] widths = [143, 58, 62, 90, 55, 68, 83, 83, 80];
        for (int i = 0; i < widths.Length; i++) grid.Columns.Add(ReviewReport.Headers[i], U(widths[i]));
        foreach (var g in rows.Prepend(game))
            grid.Items.Add(new ListViewItem(ReviewReport.Columns(g)) { Tag = g });
        grid.Items[0].Selected = true;
        page.Controls.Add(grid);
        page.Controls.Add(comparison);
        page.Controls.Add(Hint(rows.Length == 0 ? "仅显示本局。暂无此前同英雄、同模式的可比战绩。" :
            $"{game.Hero}    ·    同模式此前 {rows.Length} 场（最多 20）。曲线只取同路时间线，表格含各分路，首行为本局，15 分差取结算。"));
    }

    internal void Attach(TimelineView? view)
    {
        if (view != null && !view.Data.Matches(game)) throw new InvalidDataException("时间线与本局不匹配。");
        Timeline?.Dispose();
        Timeline = view;
        emptyTimeline.Visible = view == null;
        if (view != null) Playback.Controls.Add(view);
        visual.Display(view?.Data);
        SetHistory(history);
        deaths.Items.Clear();
        if (view != null)
            deaths.Items.AddRange(view.Data.Events.Where(e => e.Kind == MomentKind.死亡).ToArray());
        if (deaths.Items.Count > 0) deaths.SelectedIndex = 0;
        else deaths.Text = "暂无死亡记录";
        deaths.Enabled = assignCause.Enabled = deaths.Items.Count > 0;
        deathHint.Text = deaths.Enabled ? "死亡原因由本人手动选择，可在列表中移除分类。" :
            "缺少本人死亡记录，暂不可分类。可手动添加时间书签。";
    }

    private void RefreshJournal()
    {
        static void Fill(ListBox list, object[] rows)
        {
            int prior = list.SelectedIndex;
            list.BeginUpdate();
            list.Items.Clear();
            list.Items.AddRange(rows);
            if (rows.Length > 0) list.SelectedIndex = Math.Clamp(prior, 0, rows.Length - 1);
            list.EndUpdate();
        }
        Fill(tasks, journal.Tasks);
        Fill(marks, journal.Marks);
    }

    private ReviewJournal Draft => journal with { Note = note.Text, Plan = (plans.SelectedItem as PlanChoice)?.Key };
    internal bool Dirty => writable && Draft != journal;
    internal bool Save() => Commit(journal);

    private bool Commit(ReviewJournal updated)
    {
        if (!writable || archive == null || profile == null) return false;
        var row = updated with { Note = Draft.Note, Plan = Draft.Plan };
        if (!row.Valid(game))
        {
            Message?.Invoke("请检查书签时间和记录长度。每局最多 500 条标记、200 条待办。");
            return false;
        }
        try { archive.StoreReview(profile, game, row); }
        catch (Exception)
        {
            Message?.Invoke("私人复盘未保存，请检查档案和写入权限。");
            return false;
        }
        journal = row;
        RefreshJournal();
        Message?.Invoke("已保存到本局私人复盘。AI、分享长图和导出报告均不包含私人记录。");
        return true;
    }

    private Button Add(Control row, string name, string title, Action clicked)
    {
        var button = Review.ActionButton(row, title);
        button.Name = name;
        button.Click += (_, _) => clicked();
        return button;
    }

    private static FlowLayoutPanel Bar() => new() { AutoSize = true, Dock = DockStyle.Top };
    private ListBox List(string name, string label) => new()
    {
        Name = name, AccessibleName = label, IntegralHeight = false, BorderStyle = BorderStyle.None,
        HorizontalScrollbar = true, BackColor = Studio.Sheet(night), ForeColor = ForeColor,
        Dock = DockStyle.Fill
    };
    private DeskPicker Choice(string name, string label, int width) => new(U(width))
    {
        Name = name, AccessibleName = label, Height = U(30),
        Margin = new Padding(U(3),U(3),U(3),U(3)), BackColor = Studio.Sheet(night), ForeColor = ForeColor
    };
    private TextBox Field(string name, string label, int width, int length) => new()
    {
        Name = name, AccessibleName = label, PlaceholderText = label, MaxLength = length, Width = U(width),
        Margin = new Padding(U(3),U(8),U(3),0), BackColor = Studio.Sheet(night), ForeColor = ForeColor,
        BorderStyle = BorderStyle.FixedSingle
    };
}
