using League.Controls;

namespace League.Insights;

internal sealed class OverlayThreatWindow : Form
{
    private readonly MetricGrid profiles, lanes, threats;
    private readonly TextBox evidence;
    private readonly Label state;
    private int D(int n) => LogicalToDeviceUnits(n);

    internal static void Open(Form owner,bool dark,List<BattleRow> rows)
    {
        if (owner.OwnedForms.OfType<OverlayThreatWindow>().FirstOrDefault() is { } existing)
        {
            existing.Activate();
            return;
        }
        var view = new OverlayThreatWindow(dark,Screen.FromControl(owner).WorkingArea);
        view.Show(owner);
        view.Present(rows);
    }

    private OverlayThreatWindow(bool dark,Rectangle area)
    {
        Text = "实战助手    ·    十人画像与威胁";
        AutoScaleMode = AutoScaleMode.None;
        ShowInTaskbar = false;
        BackColor = Studio.Background(dark);
        ForeColor = Studio.Ink(dark);
        Padding = new Padding(D(12));
        StartPosition = FormStartPosition.Manual;
        MinimumSize = new(Math.Min(D(740),area.Width),Math.Min(D(480),area.Height));
        Size = new(Math.Min(D(1060),area.Width),Math.Min(D(720),area.Height));
        Location = new(area.Left+(area.Width-Width)/2,area.Top+(area.Height-Height)/2);
        KeyPreview = true;
        KeyDown += (_,e) => { if (e.KeyCode == Keys.Escape) Close(); };
        Shown += (_,_) => ThemeDrawing.Caption(this,dark);
        var tabs = new DeskTabs { Dock = DockStyle.Fill, ForeColor = ForeColor };
        void Page(string title,params Control[] controls)
        {
            var page = new TabPage(title) { BackColor = BackColor };
            page.Controls.AddRange(controls);
            tabs.TabPages.Add(page);
        }
        MetricGrid Grid(string title,params (string Label,int Width)[] fields)
        {
            var grid = new MetricGrid { AccessibleName=title,Dock=DockStyle.Fill,View=View.Details,FullRowSelect=true,
                HideSelection=false,MultiSelect=false,ShowItemToolTips=true,BorderStyle=BorderStyle.None,
                ForeColor=ForeColor,BackColor=Studio.Sheet(dark) };
            // Ten players and seven kit cues fit at the default size. Smaller windows retain scrolling.
            void FitRows()
            {
                if (grid.SmallImageList is { } spacer)
                    spacer.ImageSize = new Size(1,Math.Min(255,Math.Max(grid.Font.Height + D(6),D(30))));
            }
            grid.HandleCreated += (_,_) => grid.BeginInvoke(() => { if (!grid.IsDisposed) FitRows(); });
            grid.DpiChangedAfterParent += (_,_) => FitRows();
            foreach (var (name,width) in fields) grid.Columns.Add(name,D(width));
            grid.Resize += (_,_) =>
            {
                int room = grid.ClientSize.Width - D(20);
                int total = fields.Sum(f => f.Width);
                for (int i=0;i<fields.Length;i++)
                    grid.Columns[i].Width = Math.Max(D(fields[i].Width),room*fields[i].Width/total);
            };
            return grid;
        }
        Label Note(string text,int height) => new() { Dock=DockStyle.Top,Height=D(height),Text=text,
            TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true,ForeColor=Studio.Muted(dark) };
        state = Note("",33);
        state.ForeColor = Studio.Accent(dark);
        profiles = Grid("十人画像",("方",36),("分路",52),("本局英雄",104),("同路",52),("英雄胜/场",90),
            ("近况差",66),("对线",55),("发育",55),("输出",55),("生存",55),("团战",55),("资源",55),("玩家",134));
        evidence = new TextBox { AccessibleName="六维依据",ReadOnly=true,Multiline=true,ScrollBars=ScrollBars.Vertical,
            Dock=DockStyle.Bottom,Height=D(154),BorderStyle=BorderStyle.None,BackColor=BackColor,ForeColor=ForeColor };
        profiles.SelectedIndexChanged += (_,_) =>
        {
            if (profiles.SelectedItems.Count == 1) evidence.Text = profiles.SelectedItems[0].ToolTipText;
        };
        profiles.ItemActivate += (_,_) =>
        {
            if (profiles.SelectedItems.Count == 1 && profiles.SelectedItems[0].Tag is OverlayProfile player)
                player.Open?.Invoke();
        };
        Page("十人画像",profiles,Note("同模式近 20 场内只取本局分路，各维至少 5 场才评分。近况差为最近 5 场与再前 5 场的平均表现分差。\n" +
            "选中查看原始指标。横线表示样本不足或缺失。双击可打开已有的玩家详情。",56),evidence);
        lanes = Grid("五路威胁",("分路",55),("我方",97),("对方",97),("提示",118),("最大分差项 · 我 / 敌",232),("应对参考",293));
        threats = Grid("阵容威胁",("威胁",88),("对方来源",190),("应对",97),("我方来源",176),("应对参考",340));
        var split = new TableLayoutPanel { Dock=DockStyle.Fill,ColumnCount=1,RowCount=2 };
        split.RowStyles.Add(new(SizeType.Percent,48));
        split.RowStyles.Add(new(SizeType.Percent,52));
        split.Controls.Add(lanes,0,0);
        split.Controls.Add(threats,0,1);
        Page("分路与阵容",split,Note("仅比较双方分路唯一、模式一致的六维样本。每项双方各有至少 5 场有效记录，对方高出 ≥15 分时提示。\n" +
            "下表只按已亮英雄的本地标签分析。未识别的应对能力标为待确认。两表均不预测胜负。",56));
        Controls.AddRange([tabs,state]);
    }

    internal void Present(List<BattleRow> rows)
    {
        var report = OverlayThreat.Read(rows);
        string? old = profiles.SelectedItems.Count == 1 ? (profiles.SelectedItems[0].Tag as OverlayProfile)?.Player.Id : null;
        state.Text = $"已显示 {report.Profiles.Length} 人    ·    可比分路 {report.Lanes.Count(l => l.Gap != null)}/5" +
            $"    ·    关注 {report.Lanes.Count(l => l.Gap >= 15)} 路    ·    已识别阵容威胁 {report.Threats.Length} 类";
        evidence.Text = "等待客户端提供本局玩家及分路。";
        foreach (var grid in new[] { profiles,lanes,threats }) { grid.BeginUpdate(); grid.Items.Clear(); }
        try
        {
            foreach (var row in report.Profiles)
            {
                var axes = row.Portrait?.Axes.Select(a => a.Score?.ToString() ?? "—") ?? Enumerable.Repeat("—",6);
                string[] values = [row.Side,row.Player.Lane,row.Player.Hero,row.Portrait?.Count.ToString() ?? "—",
                    row.Sample,row.Change,..axes,row.Player.Name];
                profiles.Items.Add(new ListViewItem(values) { Tag=row,ToolTipText=row.Explanation });
            }
            foreach (var lane in report.Lanes)
                lanes.Items.Add(new ListViewItem(new[] { lane.Lane,lane.Ally?.Player.Hero ?? "—",lane.Enemy?.Player.Hero ?? "—",
                    lane.State,lane.Evidence,lane.Response }));
            foreach (var rule in report.Threats)
                threats.Items.Add(new ListViewItem(new[] { rule.Threat,string.Join("、",rule.Enemies),rule.Answer,
                    rule.Covered ? string.Join("、",rule.Allies) : "待确认",rule.Prompt }) { ToolTipText=rule.Summary });
        }
        finally { foreach (var grid in new[] { profiles,lanes,threats }) grid.EndUpdate(); }
        var items = profiles.Items.Cast<ListViewItem>().ToArray();
        var selected = items.FirstOrDefault(i => Game.Known(old) && ((OverlayProfile)i.Tag!).Player.Id == old)
            ?? items.FirstOrDefault(i => ((OverlayProfile)i.Tag!).Player.Self) ?? items.FirstOrDefault();
        if (selected == null) return;
        selected.Selected = true;
        selected.EnsureVisible();
        evidence.Text = selected.ToolTipText;
    }
}
