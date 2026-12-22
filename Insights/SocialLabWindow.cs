using League.Controls;
using static League.Insights.SocialLab;

namespace League.Insights;

internal sealed class SocialLabWindow : Form
{
    internal readonly ListView Contacts = new MetricGrid();
    internal readonly TextBox Sidebar = new(), Query = new();
    internal readonly ComboBox Group = new();
    internal readonly CheckBox Remind = new();
    internal readonly Button Save = new();
    internal event Action<Note>? SaveRequested;
    internal event Action<Game>? OpenGame;
    private readonly Label coverage = new();
    private readonly ComboBox filter = new();
    private readonly ListView history = new MetricGrid();
    private readonly SocialGraph graph = new();
    private SocialLab.Report report = new([],[],0,[]);
    private bool filling;
    private Person[] visiblePeople = [];
    private Person? Selected => Contacts.SelectedIndices.Count == 1 ? visiblePeople.ElementAtOrDefault(Contacts.SelectedIndices[0]) : null;

    internal SocialLabWindow(bool dark,Rectangle screen,string account)
    {
        Text = $"社交分析  ·  {account}";
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = MinimizeBox = false;
        BackColor = Studio.Background(dark);
        ForeColor = Studio.Ink(dark);
        ThemeDrawing.Caption(this,dark);
        int D(int n) => LogicalToDeviceUnits(n);
        ClientSize = new(Math.Min(D(1100),screen.Width-32),Math.Min(D(718),screen.Height-70));
        MinimumSize = new(Math.Min(D(830),screen.Width-24),Math.Min(D(550),screen.Height-48));
        var body = new TableLayoutPanel { Dock=DockStyle.Fill, ColumnCount=2,RowCount=5,Padding=new Padding(D(12)) };
        Controls.Add(body);
        body.ColumnStyles.Add(new(SizeType.Percent,58));
        body.ColumnStyles.Add(new(SizeType.Percent,42));
        body.RowStyles.Add(new(SizeType.Absolute,D(76)));
        body.RowStyles.Add(new(SizeType.Absolute,D(43)));
        body.RowStyles.Add(new(SizeType.Percent,43));
        body.RowStyles.Add(new(SizeType.Absolute,D(31)));
        body.RowStyles.Add(new(SizeType.Percent,57));
        void Put(Control c,int column,int row)
        {
            c.Dock=DockStyle.Fill;
            c.BackColor=Studio.Sheet(dark);
            c.ForeColor=ForeColor;
            body.Controls.Add(c,column,row);
        }
        void Caption(Label label,int column,int row,string text)
        {
            Put(label,column,row);
            label.Text = text;
            label.UseMnemonic = false;
            label.AutoEllipsis = true;
            label.TextAlign = ContentAlignment.MiddleLeft;
            label.ForeColor = Studio.Accent(dark);
            label.Padding = new Padding(D(7),0,D(7),0);
        }
        Caption(coverage,0,0,"");
        body.SetColumnSpan(coverage,2);
        var left = new FlowLayoutPanel { WrapContents=false,Padding=new Padding(D(2)) };
        var right = new FlowLayoutPanel { WrapContents=false,Padding=new Padding(D(2)) };
        Put(left,0,1);
        Put(right,1,1);
        left.Controls.AddRange([Query,filter]);
        right.Controls.AddRange([Group,Remind,Save]);
        foreach (var c in new Control[] { Query,filter,Group,Remind,Save })
        {
            c.BackColor = Studio.Background(dark);
            c.ForeColor = ForeColor;
        }
        Query.PlaceholderText = "昵称、曾用名或分组";
        Query.AccessibleName = "搜索人物与分组";
        Query.BorderStyle=BorderStyle.FixedSingle;
        filter.DropDownStyle=ComboBoxStyle.DropDownList;
        filter.FlatStyle=Group.FlatStyle=FlatStyle.Flat;
        filter.AccessibleName = "关系筛选";
        Group.AccessibleName = "自定义分组";
        Group.MaxLength = 40;
        Remind.Text = "重遇提醒";
        Remind.AutoSize = true;
        Save.Text = "保存";
        Save.FlatStyle = FlatStyle.Flat;
        Save.FlatAppearance.BorderColor = Studio.Line(dark);
        Save.Size = new(D(58),D(28));
        Save.ForeColor = Studio.Accent(dark);
        Save.Cursor = Cursors.Hand;
        void SizeFilters()
        {
            Query.Width = Math.Max(D(100),left.Width/2);
            filter.Width = Math.Max(D(88),left.Width-Query.Width-D(20));
            Group.Width = Math.Max(D(72),right.Width-Remind.PreferredSize.Width-Save.Width-D(28));
        }
        left.Resize += (_,_) => SizeFilters();
        right.Resize += (_,_) => SizeFilters();
        Shown += (_,_) => SizeFilters();
        Put(graph,0,2);
        graph.AccessibleName = "同队与对手关系图，点击昵称定位玩家";
        Put(Sidebar,1,2);
        Sidebar.ReadOnly = Sidebar.Multiline = true;
        Sidebar.ScrollBars = ScrollBars.Vertical;
        Sidebar.BorderStyle = BorderStyle.None;
        Sidebar.AccessibleName = "人物详情、双排日期、组合及昵称变化";
        Caption(new(),0,3,"搭档排行  ·  按确认双排场次排序，关系图显示高频敌友");
        Caption(new(),1,3,"人物相遇记录  ·  双击打开对局，胜负按我方统计");
        void Grid(ListView view,int col,params (string Title,int Width)[] fields)
        {
            Put(view,col,4);
            view.View = View.Details;
            view.FullRowSelect = view.ShowItemToolTips = true;
            view.HideSelection = view.MultiSelect = false;
            view.BorderStyle = BorderStyle.None;
            view.HeaderStyle = ColumnHeaderStyle.Nonclickable;
            foreach (var field in fields) view.Columns.Add(field.Title,D(field.Width));
            view.SizeChanged += (_,_) =>
            {
                int total = fields.Sum(f => f.Width);
                if (view.ClientSize.Width < D(100)) return;
                for (int i=0;i<fields.Length;i++)
                    view.Columns[i].Width = Math.Max(D(fields[i].Width),(view.ClientSize.Width-D(21))*fields[i].Width/total);
            };
        }
        Grid(Contacts,0,("玩家",116),("双排",58),("胜率",62),("天数",52),("同队",53),("对手",54),("分组",90),("提醒",54));
        Grid(history,1,("日期",98),("关系",64),("胜负",54),("英雄组合",154));
        Contacts.VirtualMode = true;
        Contacts.RetrieveVirtualItem += (_,e) =>
        {
            var p = visiblePeople[e.ItemIndex];
            string rate = p.Duos.Count == 0 ? "—" : $"{100d*p.Duos.Count(d => d.Game.Win)/p.Duos.Count:0}%";
            e.Item = new ListViewItem([p.Note.Name,$"{p.Duos.Count}",rate,$"{p.Dates.Length}",$"{p.Allies}",
                $"{p.Enemies}",p.Note.Group ?? "",p.Note.Remind ? "开" : ""]) { ToolTipText=p.Note.Name };
        };
        Query.TextChanged += (_,_) => Filter();
        filter.SelectedIndexChanged += (_,_) => Filter();
        Contacts.SelectedIndexChanged += (_,_) => { if (!filling) ShowPerson(); };
        history.ItemActivate += (_,_) =>
        {
            if (history.SelectedItems.Count == 1 && history.SelectedItems[0].Tag is Game game) OpenGame?.Invoke(game);
        };
        graph.Picked += person =>
        {
            int index = Array.FindIndex(visiblePeople,p => ReferenceEquals(p,person));
            if (index >= 0) SelectPerson(index);
        };
        Save.Click += (_,_) =>
        {
            if (Selected is { } person)
                SaveRequested?.Invoke(person.Note with { Group=Group.Text.Trim(),Remind=Remind.Checked });
        };
    }

    private void SelectPerson(int index)
    {
        Contacts.Items[index].Selected = true;
        Contacts.EnsureVisible(index);
    }

    internal void Present(ArchiveData data,string? target=null)
    {
        report = Analyze(data);
        filling = true;
        string selected = filter.Text;
        string[] groups = Groups(data);
        Group.Items.Clear();
        Group.Items.AddRange(groups);
        filter.Items.Clear();
        filter.Items.AddRange(["全部关系","确认双排","曾是队友","曾是对手","重遇提醒",..groups.Select(g => "分组 · "+g)]);
        filter.SelectedIndex = Math.Max(0,filter.Items.IndexOf(selected));
        filling = false;
        int known = report.Solo.Count + report.Duo.Count;
        string Stats(List<Game> games) => games.Count == 0 ? "暂无样本" :
            $"{games.Count} 场 · {games.Count(g => g.Win)*100d/games.Count:0}% 胜率 · 均场 KDA {games.Average(g => g.Kda):0.0}";
        coverage.Text = $"单双排 420     单排  {Stats(report.Solo)}       双排  {Stats(report.Duo)}\r\n" +
            $"可判定 {known}/{known+report.Unknown} 场，排除 {report.Unknown} 场。单排需四位队友均明确未组队，双排需唯一确认搭档。";
        Filter(target);
    }

    private void Filter(string? target=null)
    {
        if (filling) return;
        string query = Query.Text.Trim();
        bool Accept(Person p)
        {
            if (query.Length > 0 && !p.Note.Name.Contains(query,StringComparison.OrdinalIgnoreCase) &&
                !(p.Note.Group ?? "").Contains(query,StringComparison.OrdinalIgnoreCase) &&
                !p.Names.Any(s => s.Contains(query,StringComparison.OrdinalIgnoreCase))) return false;
            return filter.SelectedIndex switch
            {
                1 => p.Duos.Count > 0, 2 => p.Allies > 0, 3 => p.Enemies > 0, 4 => p.Note.Remind,
                >=5 => string.Equals("分组 · "+p.Note.Group,filter.Text,StringComparison.OrdinalIgnoreCase),
                _ => true
            };
        }
        var list = report.People.Where(Accept).ToArray();
        filling = true;
        Contacts.BeginUpdate();
        Contacts.VirtualListSize = 0;
        visiblePeople = list;
        Contacts.VirtualListSize = list.Length;
        Contacts.EndUpdate();
        if (list.Length > 0) SelectPerson(Math.Max(0,Array.FindIndex(list,p => p.Note.Id == target)));
        graph.Set(list);
        filling = false;
        ShowPerson();
    }

    private void ShowPerson()
    {
        var p = Selected;
        Group.Enabled = Remind.Enabled = Save.Enabled = p != null;
        Remind.Checked = p?.Note.Remind == true;
        Group.Text = p?.Note.Group ?? "";
        Sidebar.Text = p?.Details() ?? "未找到相遇记录。请检查昵称、分组或本地战绩。";
        history.BeginUpdate();
        history.Items.Clear();
        if (p != null)
            foreach (var e in p.History)
                history.Items.Add(new ListViewItem([e.Game.At.ToString("yyyy-MM-dd"),e.Duo ? "双排" : e.Peer.Ally ? "队友" : "对手",
                    e.Game.Win ? "胜" : "负",$"{e.Game.Hero} + {e.Peer.Hero}"])
                    { Tag=e.Game,ToolTipText=$"{e.Game.At:yyyy-MM-dd HH:mm}   {e.Game.Mode}   {e.Peer.Name}" });
        history.EndUpdate();
    }
}
