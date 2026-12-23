using League.Controls;
using League.Models;
using Newtonsoft.Json.Linq;

namespace League.Insights;

internal sealed class OverlayIntelWindow : Form
{
    internal readonly ListView Roster = new MetricGrid(), History = new MetricGrid();
    internal readonly Button ReviewGame = new(), CycleLayout = new();
    internal readonly TextBox Skills = new();
    internal event Action<int,string?>? RefreshRequested;
    internal event Action<long>? OpenGame;
    internal event Action<bool>? ChangeLayout;
    internal event Action? OpenBoard;
    private readonly Label summary = new(), heading = new(), meetings = new(), lineup = new();
    private readonly ComboBox heroes = new();
    private readonly Func<HttpClient?> client;
    private ArchiveData archive = ArchiveData.Empty;
    private CancellationTokenSource? loading;
    private bool filling;
    private List<BattleRow> current = [];
    private int D(int size) => LogicalToDeviceUnits(size);

    internal OverlayIntelWindow(bool dark,Rectangle screen,Func<HttpClient?> client)
    {
        this.client = client;
        Text = "实战助手  ·  赛前情报";
        ShowInTaskbar = false;
        BackColor = ThemeDrawing.Background(dark);
        ForeColor = ThemeDrawing.Text(dark);
        StartPosition = FormStartPosition.CenterParent;
        ThemeDrawing.Caption(this,dark);
        ClientSize = new(Math.Min(D(1070),screen.Width-32),Math.Min(D(650),screen.Height-68));
        MinimumSize = new(Math.Min(D(780),screen.Width-24),Math.Min(D(492),screen.Height-48));
        var body = new TableLayoutPanel
        {
            Dock=DockStyle.Fill,ColumnCount=2,RowCount=5,
            Padding=new Padding(D(12))
        };
        Controls.Add(body);
        body.ColumnStyles.Add(new(SizeType.Percent,59));
        body.ColumnStyles.Add(new(SizeType.Percent,41));
        foreach (int height in new[] { 44,34,98,76 }) body.RowStyles.Add(new(SizeType.Absolute,D(height)));
        body.RowStyles.Add(new(SizeType.Percent,100));
        var toolbar = new FlowLayoutPanel { Dock=DockStyle.Fill, WrapContents=false, Margin=Padding.Empty, AutoScroll=true };
        void Button(Button b,string text,Action run)
        {
            b.Text = text;
            b.AutoSize = true;
            b.Padding = new Padding(D(5),D(1),D(5),D(1));
            b.BackColor = ThemeDrawing.Card(dark);
            b.ForeColor = ThemeDrawing.Title(dark);
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderColor = ThemeDrawing.Line(dark);
            b.Cursor = Cursors.Hand;
            b.Click += (_,_) => run();
            toolbar.Controls.Add(b);
        }
        Button(new(),"对位雷达 / 副屏",() => OpenBoard?.Invoke());
        Button(new(),"十人画像与威胁",() => OverlayThreatWindow.Open(this,dark,current));
        Button(CycleLayout,"下一布局",() => ChangeLayout?.Invoke(false));
        Button(new(),"调整与预览",() => ChangeLayout?.Invoke(true));
        Button(new(),"刷新情报",() => Reload());
        Button(ReviewGame,"打开所选对局",OpenSelected);
        ReviewGame.Paint += (_,e) =>
        {
            if (ReviewGame.Enabled) return;
            e.Graphics.Clear(ThemeDrawing.Card(dark));
            TextRenderer.DrawText(e.Graphics,ReviewGame.Text,ReviewGame.Font,ReviewGame.ClientRectangle,
                ThemeDrawing.Hint(dark),TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        };
        body.Controls.Add(toolbar,0,0);
        body.SetColumnSpan(toolbar,2);
        void Label(Label label,int column,int row)
        {
            label.Dock = DockStyle.Fill;
            label.AutoEllipsis = true;
            label.TextAlign = ContentAlignment.MiddleLeft;
            label.Padding = new Padding(D(8),0,D(8),0);
            label.BackColor = ThemeDrawing.Card(dark);
            label.ForeColor = ThemeDrawing.Title(dark);
            body.Controls.Add(label,column,row);
        }
        Label(heading,0,1);
        body.SetColumnSpan(heading,2);
        Label(summary,0,2);
        Label(lineup,0,3);
        lineup.ForeColor = ThemeDrawing.Hint(dark);
        void Grid(ListView list,string name,params (string Label,int Width)[] fields)
        {
            list.AccessibleName = name;
            list.View = View.Details;
            list.FullRowSelect = true;
            list.HideSelection = list.MultiSelect = false;
            list.HeaderStyle = ColumnHeaderStyle.Nonclickable;
            list.BorderStyle = BorderStyle.None;
            list.BackColor = ThemeDrawing.Card(dark);
            list.ForeColor = ForeColor;
            list.Dock = DockStyle.Fill;
            list.ShowItemToolTips = true;
            foreach (var field in fields) list.Columns.Add(field.Label,D(field.Width));
            list.Resize += (_,_) =>
            {
                if (list.ClientSize.Width > D(120))
                    for (int i=0;i<fields.Length;i++)
                        list.Columns[i].Width = Math.Max(D(fields[i].Width),
                            (list.ClientSize.Width-D(20))*fields[i].Width/fields.Sum(f => f.Width));
            };
        }
        Grid(Roster,"赛前情报",("阵营",50),("英雄与分路",125),("熟练度",72),("近期表现",179),("玩家",90));
        body.Controls.Add(Roster,0,4);
        var right = new TableLayoutPanel { Dock=DockStyle.Fill, ColumnCount=1,RowCount=4,Margin=Padding.Empty };
        body.Controls.Add(right,1,2);
        body.SetRowSpan(right,3);
        right.RowStyles.Add(new(SizeType.Absolute,D(36)));
        right.RowStyles.Add(new(SizeType.Percent,60));
        right.RowStyles.Add(new(SizeType.Absolute,D(33)));
        right.RowStyles.Add(new(SizeType.Percent,40));
        heroes.Dock = DockStyle.Fill;
        heroes.AccessibleName = "英雄资料与技能速查";
        heroes.DropDownStyle = ComboBoxStyle.DropDownList;
        heroes.DisplayMember = nameof(Champion.Name);
        heroes.FlatStyle = FlatStyle.Flat;
        heroes.ForeColor = Skills.ForeColor = ForeColor;
        heroes.BackColor = Skills.BackColor = ThemeDrawing.Card(dark);
        right.Controls.Add(heroes,0,0);
        Skills.Dock = DockStyle.Fill;
        Skills.Multiline = Skills.ReadOnly = true;
        Skills.BorderStyle = BorderStyle.None;
        Skills.ScrollBars = ScrollBars.Vertical;
        Skills.AccessibleName = "英雄资料和技能说明";
        right.Controls.Add(Skills,0,1);
        meetings.Dock = DockStyle.Fill;
        meetings.TextAlign = ContentAlignment.MiddleLeft;
        meetings.AutoEllipsis = true;
        right.Controls.Add(meetings,0,2);
        Grid(History,"相遇对局",("时间",125),("关系",52),("英雄",80),("胜负",52),("战绩",76));
        right.Controls.Add(History,0,3);
        History.DoubleClick += (_,_) => OpenSelected();
        History.SelectedIndexChanged += (_,_) => ReviewGame.Enabled = History.SelectedItems.Count == 1;
        Roster.DoubleClick += (_,_) => Selected()?.Click?.Invoke();
        Roster.SelectedIndexChanged += (_,_) => { if (!filling) SelectPlayer(0); };
        heroes.SelectedIndexChanged += (_,_) => { if (!filling) LoadGuide(); };
    }
    internal void Reload(int hero = 0,string? player = null) => RefreshRequested?.Invoke(hero,player);
    internal void Present(List<BattleRow> rows,ArchiveData data,List<Champion> champions,string? account,int hero = 0,string? player = null)
    {
        archive = data;
        current = rows;
        foreach (var view in OwnedForms.OfType<OverlayThreatWindow>()) view.Present(rows);
        filling = true;
        if (player == null && hero == 0 && heroes.SelectedItem is Champion prior) hero = prior.Id;
        player ??= Selected()?.Data?.Id;
        var layout = data.Layout;
        CycleLayout.Enabled = account != null;
        heading.Text = $"{account ?? "未选择档案"}    ·    布局 {layout.Slot+1}    ·    " +
            (layout.Enabled ? $"按住 {layout.Shortcut} 查看，再按 Page Down 切换布局" : "悬浮窗已关闭，可在「调整与预览」中启用");
        var plan = OverlayPlan.Default(0,new Rectangle(0,0,1200,800)) with { Mode=OverlayMode.Duel };
        var sides = OverlayData.Group(rows,plan);
        summary.Text = string.Join("\r\n",sides.Take(2).Select(side => $"{side[0].Text}    {side[1].Text}")) +
            "\r\n" + (sides[0].Count > 3 ? sides[0][3].Text : "分路由客户端确认，不按常用位置推测。");
        lineup.Text = rows.Any(r => r.Data != null)
            ? string.Join("\r\n",rows.Where(r => r.Heading).Take(2).Select(r => r.Text))
            : "进入选人或对局后可查看双方公开情报。现在可调整预览或在右侧选择英雄。";
        Roster.BeginUpdate();
        Roster.Items.Clear();
        int team = -1;
        foreach (var row in rows)
        {
            if (row.Heading) { team++; continue; }
            if (row.Data is not { } p) continue;
            var item = new ListViewItem([p.Self ? "我" : team == 0 ? "友" : "敌",$"{p.Lane} · {p.Hero}",
                p.Mastery.Replace("熟练度","").Trim(),p.Recent,p.Name]) { Tag=row,ToolTipText=$"{p.Recent}\n{p.Champion}\n{p.History}" };
            Roster.Items.Add(item);
        }
        Roster.EndUpdate();
        var items = Roster.Items.Cast<ListViewItem>().ToList();
        var selected = items.FirstOrDefault(i => Game.Known(player) && ((BattleRow)i.Tag!).Data?.Id == player)
            ?? items.FirstOrDefault(i => ((BattleRow)i.Tag!).Data?.Self == true) ?? items.FirstOrDefault();
        if (selected != null) selected.Selected = true;
        heroes.BeginUpdate();
        heroes.Items.Clear();
        heroes.Items.AddRange(champions.Where(c => c.Id > 0).OrderBy(c => c.Name).ToArray());
        heroes.EndUpdate();
        filling = false;
        SelectPlayer(hero);
    }

    private BattleRow? Selected() => Roster.SelectedItems.Count == 1 ? Roster.SelectedItems[0].Tag as BattleRow : null;
    private void SelectPlayer(int hero)
    {
        var p = Selected()?.Data;
        History.Items.Clear();
        ReviewGame.Enabled = false;
        if (p != null && !p.Self)
            foreach (var game in OverlayIntel.Encounters(archive,p.Id))
            {
                var peer = game.Peers.First(peer => peer.Id == p.Id);
                History.Items.Add(new ListViewItem([game.At.ToString("yy/MM/dd HH:mm"),peer.Ally ? "同队" : "对手",
                    game.Hero,game.Win ? "胜" : "负",$"{game.Kills}/{game.Deaths}/{game.Assists}"]) { Tag=game.Id });
            }
        meetings.Text = p == null || p.Self ? "选择其他玩家查看相遇对局" :
            $"与 {p.Name} 相遇 {History.Items.Count} 场  ·  我的战绩";
        if (History.Items.Count > 0) History.Items[0].Selected = true;
        if (hero <= 0) hero = p?.HeroId ?? 0;
        int index = heroes.Items.Cast<Champion>().ToList().FindIndex(c => c.Id == hero);
        if (heroes.SelectedIndex != index) heroes.SelectedIndex = index;
        else LoadGuide();
    }

    private void OpenSelected()
    {
        if (History.SelectedItems.Count == 1 && History.SelectedItems[0].Tag is long id) OpenGame?.Invoke(id);
    }

    private async void LoadGuide()
    {
        loading?.Cancel();
        if (heroes.SelectedItem is not Champion hero)
        {
            Skills.Text = heroes.Items.Count == 0 ? "连接客户端后可速查英雄资料和技能。" : "从上方列表选择英雄，查看资料与技能。";
            return;
        }
        Skills.Text = OverlayIntel.Guide(hero,null);
        if (client() is not { } http) return;
        using var request = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        loading = request;
        try
        {
            string json = await http.GetStringAsync($"/lol-game-data/assets/v1/champions/{hero.Id}.json",request.Token);
            if (!request.IsCancellationRequested && !IsDisposed && heroes.SelectedItem == hero)
                Skills.Text = OverlayIntel.Guide(hero,JObject.Parse(json));
        }
        catch (Exception e) when (e is OperationCanceledException or HttpRequestException or InvalidOperationException or Newtonsoft.Json.JsonException)
        {
            // Keep the local summary if the client disconnects or does not expose these assets.
        }
        finally { if (loading == request) loading = null; }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) loading?.Cancel();
        base.Dispose(disposing);
    }
}
