

namespace League.Insights;

internal sealed partial class Dashboard : UserControl
{
    private readonly FormMain host;
    private readonly Archive db;
    private Profile? profile;
    private ArchiveData data = ArchiveData.Empty;
    private List<Game> games = [];
    private readonly DeskPicker accounts = new(182), modes = new(135);
    private readonly DeskPicker from = new(125) { Value = DateTime.Today.AddDays(-29), AccessibleName = "开始日期" },
        to = new(125) { Value = DateTime.Today, AccessibleName = "结束日期" };
    private readonly DeskTabs tabs = new() { Dock = DockStyle.Fill };
    private readonly SummaryStrip totals = new() { Dock = DockStyle.Top };
    private readonly Label heading = new() { Dock = DockStyle.Left, AutoSize = false, TextAlign = ContentAlignment.MiddleLeft, Text = "数据中心" };
    private readonly Label hint = new() { Dock = DockStyle.Bottom, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
    private readonly Trends chart = new() { Dock = DockStyle.Fill };
    private readonly TextBox search = new() { PlaceholderText = "搜索昵称、标记或备注" };
    private readonly ListView matches = Grid(), heroes = Grid(), duos = Grid(), people = Grid(), lineup = Grid();
    private readonly YearBook annual = new();
    private readonly Button sync;
    private Game? latestReport;
    private PostGameTarget? pendingReport;
    private bool reportDelayed;
    private bool updating;
    private bool favoritesOnly;
    internal Profile? SelectedProfile => profile;
    internal ArchiveData Selection => data;
    internal void FindPlayer(string name) { Jump(4); search.Text=name; }
    internal int Section => tabs.SelectedIndex;
    internal void Jump(int index) { tabs.SelectedIndex = index; }
    internal event Action? SelectionChanged;
    private void ToggleFavorite()
    {
        if (profile == null || Selected(matches) is not Game game) { hint.Text = "请先选中一场对局。"; return; }
        try
        {
            var prefs = db.Training(profile.Key).Toggle(game.Id);
            db.Write(profile,goals: prefs);
            Render();
            hint.Text = prefs.Starred(game.Id) ? "已收藏此对局。" : "已移出收藏。";
        }
        catch (Exception e) { Infrastructure.AppEvents.Failed("favorite",e); hint.Text = "收藏保存失败。"; }
    }

    private static ListView Grid() => new MetricGrid() { Dock = DockStyle.Fill, View = View.Details,
        FullRowSelect = true, MultiSelect = false, HideSelection = false, BorderStyle = BorderStyle.None, ShowItemToolTips = true };
    private int ScalePx(int n) => host.LogicalToDeviceUnits(n);

    private static Button Command(string name, Action action)
    {
        var b = new Button { AutoSize = true, Text = name, FlatStyle = FlatStyle.Flat, Padding = new Padding(7, 3, 7, 3) };
        b.FlatAppearance.BorderSize = 0;
        b.Click += (_, _) => action();
        return b;
    }

    private FlowLayoutPanel Bar(params Control[] cells)
    {
        var panel = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(0, ScalePx(4), 0, ScalePx(4)) };
        foreach (var c in cells)
        {
            if (c is not Button || c is DeskPicker) c.Width = ScalePx(c.Width);
            if (c is DeskPicker) c.Height = ScalePx(30);
            c.Margin = new Padding(3, ScalePx(c is Button ? 2 : 6), 3, 3);
            panel.Controls.Add(c);
        }
        return panel;
    }
    private void Page(string name, Control content, FlowLayoutPanel? bar = null)
    {
        var page = new TabPage(name) { Padding = new Padding(0,ScalePx(8),0,0) };
        page.Controls.Add(content);
        if (bar != null) page.Controls.Add(bar);
        tabs.TabPages.Add(page);
    }
    private void Columns(ListView grid, params (string Title,int Size)[] cols)
    {
        foreach (var c in cols) grid.Columns.Add(c.Title, ScalePx(c.Size));
    }

    public Dashboard(FormMain owner, Archive archive)
    {
        host = owner;
        db = archive;
        AutoScaleMode = AutoScaleMode.None;
        Padding = new Padding(ScalePx(20),ScalePx(6),ScalePx(20),ScalePx(2));
        Dock = DockStyle.Fill;
        totals.Height = ScalePx(114);
        hint.Height = ScalePx(34);
        tabs.Padding = new Point(ScalePx(14), ScalePx(9));
        search.Width = 260;
        Columns(matches, ("对局时间",148),("模式",125),("英雄",120),("分路",70),("胜负",66),("K / D / A",105),
            ("表现",70),("时长",78),("参团",76),("输出占比",90));
        Columns(heroes, ("英雄",155),("场次",80),("胜率",85),("均场 KDA",115),("平均参团",115),("分均补刀",110),("平均表现",110));
        Columns(duos, ("搭档",158),("确认组队",95),("胜率",82),("较确认单排",117),("共同出场最多",224),("最近合作",150));
        Columns(people, ("玩家",145),("标记",114),("同队胜/负",102),("对手胜/负",102),("最近相遇",136),("私人备注",340));
        Columns(lineup, ("当前阵容与选人分析 · 双击查看详情",1020));
        Page("概览与趋势", chart, Bar(Command("能力分析",()=>host.OpenLab("ability")),Command("私人教练",()=>host.OpenLab("coach")),Command("档案管理",host.StorageTools)));
        Page("对局与复盘", matches, Bar(Command("复盘 / 录像", OpenMatch), Command("多局教练", () => Coach.Show(host, data.Games)),
            Command("收藏 / 移除", ToggleFavorite), Command("收藏 / 全部", () => { favoritesOnly = !favoritesOnly; Render(); }), Command("分享筛选战绩", () => Share(games, "近期战绩"))));
        Page("英雄表现", heroes,Bar(Command("英雄生涯",()=>host.OpenLab("hero",Selected(heroes) is int id ? id : 0))));
        heroes.DoubleClick+=(_,_)=>host.OpenLab("hero",Selected(heroes) is int id ? id : 0);
        Page("双排搭档", duos, Bar(Command("社交分析",()=>host.OpenLab("social")), new Label { AutoSize = true, Text = "仅统计明确组队的单双排。队伍字段缺失时不推测组队关系。" }));
        Page("相遇与备注", people, Bar(search, Command("查看 / 编辑", EditPerson), Command("黑名单", () => search.Text = "避免组队"), Command("全部", () => search.Clear())));
        BuildCareer();
        Page("当前阵容", lineup, Bar(Command("智能选人", host.ShowDraft), Command("实战助手", host.ShowBattleIntel), Command("刷新阵容", Teams), Command("战绩悬浮窗", ConfigureOverlay)));
        sync = Command("更新近期", () => Sync(false));
        older = Command("补齐历史", () => Sync(true));
        clearProfile = Command("清除档案", Forget);
        Disposed += (_, _) => { background?.Cancel(); syncing?.Cancel(); };
        sync.EnabledChanged += (_,_) => Palette();
        foreach (var action in new[] { sync, older, clearProfile }) action.Paint += (_,e) =>
        {
            if (action.Enabled) return;
            using var fill = new SolidBrush(action.BackColor);
            var bounds = Rectangle.Inflate(action.ClientRectangle,-1,-1);
            e.Graphics.FillRectangle(fill,bounds);
            TextRenderer.DrawText(e.Graphics,action.Text,action.Font,bounds,Studio.Muted(host.NightMode),
                TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);
        };
        Controls.Add(tabs);
        Controls.Add(totals);
        filters = Bar(modes, from, new Label { Text = "至", AutoSize = true, Padding = new Padding(0,3,0,0) }, to,
            Command("近 7 天", () => Period(7)), Command("近 30 天", () => Period(30)), Command("全部日期", () => Period(0)), coverage);
        Controls.Add(filters);
        var header = new Panel { Dock = DockStyle.Top, Height = ScalePx(52) };
        var actions = Bar(accounts, sync, older, clearProfile);
        actions.WrapContents = false;
        actions.Dock = DockStyle.Right;
        heading.Font = new Font("Microsoft YaHei UI", 15, FontStyle.Bold);
        heading.Width = ScalePx(142);
        header.Controls.Add(actions);
        header.Controls.Add(heading);
        Controls.Add(header);
        Controls.Add(hint);
        hint.Click += (_,_) =>
        {
            if (reportDelayed && pendingReport != null && syncing == null && profile != null && host.Live(profile))
            {
                Sync(false);
                return;
            }
            if (hint.Cursor == Cursors.Hand && latestReport is { } game && profile != null && host.Live(profile))
            {
                latestReport = null;
                Render();
                Review.Show(host, game, data.Games, true, db, profile);
            }
        };
        matches.DoubleClick += (_, _) => OpenMatch();
        people.DoubleClick += (_, _) => EditPerson();
        lineup.DoubleClick += (_, _) => (Selected(lineup) as Action)?.Invoke();
        search.TextChanged += (_, _) => Contacts();
        tabs.SelectedIndexChanged += (_, _) => { Render(); SelectionChanged?.Invoke(); };
        accounts.SelectionChangeCommitted += (_, _) => SelectProfile(accounts.SelectedItem as Profile);
        modes.SelectionChangeCommitted += (_, _) => Render();
        from.ValueChanged += (_, _) => Render();
        to.ValueChanged += (_, _) => Render();
        VisibleChanged += (_, _) => { if (Visible) Render(); };
        Switch(null);
    }

    internal void Palette()
    {
        var dark = host.NightMode;
        var background = Studio.Background(dark);
        void PaintTree(Control c)
        {
            c.BackColor = c is ListView or ComboBox or TextBox or DateTimePicker ? Studio.Sheet(dark) : background;
            c.ForeColor = Studio.Ink(dark);
            if (c is Button button)
            {
                bool primary = (button == sync && button.Enabled) || button.Text is "复盘 / 录像" or "查看 / 编辑" or "战绩悬浮窗"
                    || button.Tag is CareerPage page && page == careerPage;
                button.BackColor = primary ? Color.FromArgb(135,95,42) : Studio.Sheet(dark);
                button.ForeColor = primary ? Color.White : Studio.Muted(dark);
                button.Cursor = Cursors.Hand;
                button.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(157,115,58) : Studio.Tint(dark);
                button.FlatAppearance.BorderSize = button is DeskPicker ? 0 : 1;
                button.FlatAppearance.BorderColor = primary ? Studio.Accent(dark) : Studio.Line(dark);
            }
            if (c is ListView or Button) return;
            foreach (Control child in c.Controls) PaintTree(child);
        }
        PaintTree(this);
        heading.ForeColor = dark ? Color.FromArgb(242,223,177) : Studio.Accent(false);
        hint.ForeColor = Studio.Muted(dark);
        tabs.Invalidate();
        chart.Invalidate();
        career?.Palette(dark);
    }

    private CancellationTokenSource? background;
    internal Task Completion { get; private set; }=Task.CompletedTask;
    private async Task CompleteProfile(Profile p)
    {
        using var operation=background=new CancellationTokenSource();
        bool Current()=> !operation.IsCancellationRequested && !IsDisposed && !Disposing && ReferenceEquals(profile,p);
        try
        {
            var loaded=await Task.Run(()=>db.Load(p.Key,operation.Token),operation.Token);
            if (!Current() || !data.Partial) return;
            var updated=Archive.FinishView(loaded,data);
            host.UpdateLive(p,updated);
            Receive(p,updated);
        }
        catch(OperationCanceledException) when(operation.IsCancellationRequested) { }
        catch(Exception ex)
        {
            Infrastructure.AppEvents.Failed("profile.complete",ex);
            if(Current()) hint.Text="完整档案载入失败，目前仅显示近期对局。重新选择账号可重试。";
        }
        finally { if(ReferenceEquals(background,operation)) background=null; }
    }

    public void Switch(Profile? next)
    {
        accounts.Items.Clear();
        var all = db.Accounts();
        if (next != null)
        {
            all.RemoveAll(a => a.Key == next.Key);
            all.Insert(0, next);
        }
        accounts.Items.AddRange(all.ToArray());
        accounts.SelectedIndex = next == null ? -1 : 0;
        SelectProfile(next);
    }

    private void SelectProfile(Profile? p)
    {
        background?.Cancel();
        syncing?.Cancel();
        career?.Reset();
        annual.ShowYear(DateTime.Today.Year, [], "", "");
        annualPage = 0;
        year = null;
        point = new();
        coverage.Text = "";
        syncMessage = null;
        search.Clear();
        latestReport = null;
        pendingReport = null;
        reportDelayed = false;
        profile = p;
        favoritesOnly = false;
        try
        {
            data = p == null ? ArchiveData.Empty : db.FirstView(p.Key);
            point = p == null ? new() : db.SyncPoint(p.Key);
        }
        catch (Exception)
        {
            profile = null;
            data = ArchiveData.Empty;
            Render();
            SelectionChanged?.Invoke();
            hint.Text = "档案读取失败，请检查文件权限。";
            return;
        }
        Modes();
        Render();
        Completion=data.Partial && p!=null ? CompleteProfile(p) : Task.CompletedTask;
        SelectionChanged?.Invoke();
    }

    internal void Receive(Profile p, ArchiveData current)
    {
        if (profile?.Key != p.Key) return;
        data = current;
        if (pendingReport?.Find(data.Games) is { } found && host.Live(p))
        {
            latestReport = found;
            pendingReport = null;
            reportDelayed = false;
        }
        Modes();
        if (Visible) Render();
        SelectionChanged?.Invoke();
    }

    private record Filter(int Queue, string Title)
    {
        public override string ToString() => Title;
    }
    private int Queue => (modes.SelectedItem as Filter)?.Queue ?? -1;
    private void Modes()
    {
        int q = Queue;
        modes.Items.Clear();
        modes.Items.Add(new Filter(-1, "全部模式"));
        foreach (var g in data.Games.DistinctBy(x => x.Queue))
            modes.Items.Add(new Filter(g.Queue, g.Mode));
        modes.SelectedIndex = Math.Max(0, modes.Items.OfType<Filter>().ToList().FindIndex(f => f.Queue == q));
    }

    private void Period(int days)
    {
        updating = true;
        to.Value = DateTime.Today;
        from.Value = days > 0 ? DateTime.Today.AddDays(1 - days) : data.Games.LastOrDefault()?.At.Date ?? DateTime.Today;
        updating = false;
        Render();
    }

    private void Forget()
    {
        if (profile is not { } p || League.Controls.Notice.Show(host,
            $"清除「{p.Label}」的本地对局、备注、胜点、收藏及个人偏好？之后查询的新对局仍会保存。",
            "清除档案", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        try { db.Clear(p.Key); }
        catch (Exception) { hint.Text = "未能清除档案，请检查数据库文件权限。"; return; }
        host.CloseDraftSimulator();
        host.UpdateLive(p, ArchiveData.Empty);
        Switch(host.Live(p) ? p : db.Accounts().FirstOrDefault());
    }

    private void ConfigureOverlay()
    {
        if (profile == null || !host.Live(profile)) { hint.Text = "请先连接客户端并选择当前账号。"; return; }
        var p = profile;
        if (BattleWindow.Edit(host, data.Layout, host.BattleRows) is not Layout layout || !host.Live(p)) return;
        try { db.Write(p, layout: layout); }
        catch (Exception) { hint.Text = "未能保存悬浮窗设置，请检查数据库文件权限。"; return; }
        data = data with { Layout = layout };
        host.UpdateLive(p, data);
        Render();
    }

    private static ListViewItem Row(ListView grid, object? tag, params string[] columns)
    {
        var row = new ListViewItem(columns) { Tag = tag };
        grid.Items.Add(row);
        return row;
    }
    private static object? Selected(ListView grid) => grid.SelectedItems.Count > 0 ? grid.SelectedItems[0].Tag : null;
    private static string Record(IEnumerable<Game> list)
    {
        var a = list.ToList();
        int wins = a.Count(g => g.Win);
        int streak = 0, best = 0;
        foreach (var g in a) { streak = g.Win ? streak + 1 : 0; best = Math.Max(best, streak); }
        return a.Count == 0 ? "暂无比赛" :
            $"{wins} 胜 {a.Count - wins} 负  ·  {wins * 100d / a.Count:F0}%  ·  {a.Sum(g => g.Seconds) / 3600d:F1} 小时  ·  连胜 {a.TakeWhile(g => g.Win).Count()} / 最高 {best}  ·  MVP {a.Count(x => x.Mvp)}";
    }
    private bool InMode(Game g) => Queue < 0 || g.Queue == Queue;

    private void Render()
    {
        if (updating || IsDisposed) return;
        tabs.Invalidate();
        var today = DateTime.Today;
        var monday = today.AddDays(-((int)today.DayOfWeek + 6) % 7);
        var source = data.Games.Where(InMode).ToList();
        games = source.Where(g => g.At.Date >= from.Value.Date && g.At.Date <= to.Value.Date).ToList();
        UpdateSyncControls();
        bool inCareer = tabs.SelectedIndex == 5;
        totals.Visible = !inCareer;
        foreach (Control c in filters.Controls)
            if (c != modes) c.Visible = c == coverage ? inCareer : !inCareer;
        totals.Set(games, source.Where(g => g.At.Date == today).ToList(), source.Where(g => g.At >= monday).ToList());
        hint.Text = profile == null ? "请连接游戏客户端，或选择本地档案。" :
            from.Value.Date > to.Value.Date ? "开始日期不能晚于结束日期。" :
            $"本地 {data.Games.Count} 场  ·  筛选 {games.Count} 场  ·  MVP 为获胜队唯一最高 KDA  ·  " +
            (data.Layout.Enabled ? "按住 " + data.Layout.Shortcut + " 查看战绩" : "在「当前阵容」开启悬浮窗");
        if(data.Partial) hint.Text="正在载入完整档案，当前仅展示近期对局…";
        hint.Cursor = Cursors.Default;
        switch (tabs.SelectedIndex)
        {
            case 0:
                chart.UpdateData(games, data.Ranks.Where(r => (Queue < 0 || Queue == r.Queue) &&
                    r.At.Date >= from.Value.Date && r.At.Date <= to.Value.Date).ToList(), to.Value.Date);
                break;
            case 1:
                matches.BeginUpdate();
                matches.Items.Clear();
                Goals goals = new();
                try { if (profile != null) goals = db.Training(profile.Key); }
                catch (Exception e) { Infrastructure.AppEvents.Failed("favorite.read",e); }
                if (favoritesOnly) hint.Text = "仅显示当前筛选范围内的收藏，点击「收藏 / 全部」恢复。";
                foreach (var g in games.Where(g => !favoritesOnly || goals.Starred(g.Id)))
                    Row(matches, g, (goals.Starred(g.Id) ? "★ " : "") + g.At.ToString("yyyy-MM-dd HH:mm"), g.Mode, g.Hero, g.Role, g.Win ? "胜" : "负",
                        $"{g.Kills} / {g.Deaths} / {g.Assists}", Scouting.Single(g).ToString(),
                        $"{g.Seconds/60}:{g.Seconds%60:00}", g.Participation?.ToString("P0") ?? "—", g.DamageShare?.ToString("P0") ?? "—");
                matches.EndUpdate();
                break;
            case 2:
                heroes.Items.Clear();
                foreach (var h in games.GroupBy(g => g.Hero).OrderByDescending(h => h.Average(g => g.Win ? 1d : 0)).ThenByDescending(h => h.Count()))
                    Row(heroes, h.First().ChampionId, h.Key, $"{h.Count()}", $"{h.Average(g => g.Win ? 1d : 0):P0}", $"{h.Average(g => g.Kda):F1}",
                        h.Average(g => g.Participation)?.ToString("P0") ?? "—", h.Average(g => g.CsMin)?.ToString("F1") ?? "—",
                        $"{h.Average(Scouting.Single):F0}");
                break;
            case 3: Partners(); break;
            case 4: Contacts(); break;
            case 5: RenderCareer(source); break;
            case 6: Teams(); break;
        }
        if (syncing == null && latestReport != null)
        {
            hint.Text = $"新战报   ·   {latestReport.Hero}    {TrainingResult(latestReport)}    ›    点击查看复盘";
            hint.Cursor = Cursors.Hand;
        }
        else if (syncing == null && pendingReport != null)
        {
            hint.Text = reportDelayed ? "结算尚未到达    ·    点击补查近期战绩" : "正在等待本局结算…";
            if (reportDelayed) hint.Cursor = Cursors.Hand;
        }
        else if (syncMessage != null && (inCareer || syncing != null))
        {
            hint.Text = syncMessage;
            hint.Cursor = Cursors.Default;
        }
    }

    private void Teams()
    {
        lineup.Items.Clear();
        if (profile == null || !host.Live(profile)) { Row(lineup, null, "请选择已连接的账号。"); return; }
        foreach (var row in host.BattleRows()) Row(lineup, row.Click, row.Text);
        Row(lineup, null, "阵容提示依据本地部分英雄标签，未覆盖的能力标为待确认。选人变更后可刷新。");
    }

    private void Share(List<Game> list, string title)
    {
        if (list.Count == 0) { hint.Text = "当前范围没有可分享的战绩。"; return; }
        Review.Share(host, list, title);
    }
    private void OpenMatch()
    {
        if (Selected(matches) is Game g) Review.Show(host, g, data.Games, profile != null && host.Live(profile), db, profile);
        else hint.Text = "请先选中一场对局。";
    }
    private string TrainingResult(Game game)
    {
        if(profile!=null)
        {
            try
            {
                string outcome=Trainer.CheckGame(game,db.Training(profile.Key));
                if(outcome.Length>0)return outcome;
            }
            catch(Exception ex){Infrastructure.AppEvents.Failed("coach.result",ex);}
        }
        return Review.Summary(game,data.Games).Split('\n')[0].Trim();
    }

    internal void CancelReport()
    {
        if (pendingReport == null) return;
        pendingReport = null;
        reportDelayed = false;
        Render();
    }

    internal void AwaitReport(PostGameTarget target)
    {
        if (profile == null || !host.Live(profile)) return;
        latestReport = null;
        reportDelayed = false;
        pendingReport = target;
        Render();
    }

    internal void FinishReport(PostGameTarget target, Game? game)
    {
        if (profile == null || !host.Live(profile) || pendingReport != target) return;
        latestReport = game;
        reportDelayed = game == null;
        if (game != null) pendingReport = null;
        Render();
    }

    private static IEnumerable<IGrouping<string, (Game G, Peer P)>> Parties(IEnumerable<Game> items) =>
        items.Where(g => g.Queue == 420).SelectMany(g => g.Peers.Where(p => p.Ally && p.Party == true)
            .Select(p => (G: g, P: p))).GroupBy(x => x.P.Id).OrderByDescending(x => x.Count());

    private void Partners()
    {
        duos.Items.Clear();
        var solo = games.Where(g => g.Queue == 420 && g.Peers.Count(p => p.Ally && p.Party == false) == 4).ToList();
        foreach (var pair in Parties(games))
        {
            var win = pair.Average(x => x.G.Win ? 1d : 0);
            var combo = pair.GroupBy(x => $"{x.G.Hero} + {x.P.Hero}").MaxBy(x => x.Count())!;
            string delta = solo.Count >= 5 && pair.Count() >= 5 ?
                $"{100 * (win - solo.Average(x => x.Win ? 1d : 0)):+0.0;-0.0;0} 个百分点" : "样本不足";
            Row(duos, null, pair.First().P.Name, $"{pair.Count()}", $"{win:P0}", delta, combo.Key, $"{pair.First().G.At:yyyy-MM-dd HH:mm}");
        }
        if (duos.Items.Count == 0) hint.Text = "暂无确认双排数据，多次同队可在「相遇与备注」查看。";
    }

}
