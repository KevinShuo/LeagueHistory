using League.Controls;
using League.Insights;
using System.Runtime.InteropServices;
using System.Windows.Forms.Integration;

namespace League;

public partial class FormMain
{
    private HomeView? _home;
    private string? _cachedProfile;
    private JournalView? _journal;
    private Panel? _rail;
    private bool _compact;
    private Button? _fold;
    private readonly ToolTip _routeNames = new();

    internal int CurrentBackground(ArchiveData data) =>
        _phase == "ChampSelect" && _draftState.Self > 0 ? _draftState.Self : data.Games.FirstOrDefault()?.ChampionId ?? 0;

    private void RailSize(bool compact)
    {
        _compact = compact;
        if (_rail == null || _fold == null) return;
        _rail.Width = Px(compact ? 56 : 136);
        _fold.Text = compact ? "»" : "«";
        _fold.AccessibleName = compact ? "展开导航" : "折叠导航";
        _routeNames.SetToolTip(_fold,_fold.AccessibleName);
        statusStrip1.Padding = new Padding(_rail.Width+Px(14),0,Px(15),0);
        statusStrip1.Invalidate();
    }

    private void Diagnostics()
    {
        using var window = new HealthWindow(this,Infrastructure.AppEvents.DirectoryPath);
        window.ShowDialog(this);
    }

    private void PageFailure(TabPage page,Exception error)
    {
        Infrastructure.AppEvents.Failed("app.page",error);
        foreach (Control item in page.Controls.Cast<Control>().ToArray()) item.Dispose();
        page.Controls.Add(new Label { Dock=DockStyle.Fill, TextAlign=ContentAlignment.MiddleCenter,
            BackColor=Surface,ForeColor=Ink,Text="此页面暂时无法显示。其他功能仍可使用，请打开右上角的诊断窗口。" });
    }
    private bool _career;
    private AssistantView? _assistant;
    internal bool SaveCoachPlan(IReadOnlyList<Game> source, PracticePlan plan)
    {
        if (_archive == null || _dashboard?.SelectedProfile is not { } profile ||
            !ReferenceEquals(_dashboard.Selection.Games,source)) return false;
        try
        {
            _archive.Write(profile,goals:_archive.Training(profile.Key).Adopt(plan));
            RefreshHome();
            return true;
        }
        catch (Exception ex) { Infrastructure.AppEvents.Failed("coach.save",ex); return false; }
    }
    private readonly Dictionary<string,RailButton> _routes = new();
    private readonly System.Windows.Forms.Timer _midnight = new() { Interval = 60000 };
    private DateTime _homeDate = DateTime.Today;
    private readonly Infrastructure.MemoryWatch _memory=new();
    private int _idleMinutes;

    private void ReleaseHidden()
    {
        Globals.resLoading.TrimIconMemory();
        int active=imageTabControl1.SelectedIndex;
        if(active!=4) _home?.Release();
        if(active!=5 && _journal!=null) _journal.Release();
        if(active!=6) _assistant?.Release();
    }

    private void BuildWorkspace()
    {
        BuildTitle();
        var rail = new Panel { Dock = DockStyle.Left, Width = Px(136), BackColor = ThemeDrawing.Navy };
        _rail = rail;
        Disposed += (_,_) => _routeNames.Dispose();
        RailSize(_appConfig.CompactRail);
        DpiChanged += (_,_) => BeginInvoke(() =>
        {
            if (IsDisposed) return;
            var work = Screen.FromControl(this).WorkingArea;
            MinimumSize = new Size(Math.Min(Px(940),work.Width),Math.Min(Px(600),work.Height));
            if (WindowState == FormWindowState.Normal)
            {
                Size = new Size(Math.Min(Width,work.Width),Math.Min(Height,work.Height));
                Location = new Point(Math.Clamp(Left,work.Left,work.Right-Width),Math.Clamp(Top,work.Top,work.Bottom-Height));
            }
            RailSize(_compact);
        });
        panel1.Controls.Add(rail);
        rail.BringToFront();
        imageTabControl1.BringToFront();
        imageTabControl1.Alignment = TabAlignment.Top;
        imageTabControl1.Multiline = false;
        imageTabControl1.ItemSize = new Size(1,1);
        void Link(string id,string name,int icon)
        {
            var b = new RailButton(icon,name) { Name = id, AccessibleName = name, Text = name, FlatStyle = FlatStyle.Flat,
                Cursor = Cursors.Hand, BackColor = ThemeDrawing.Navy, TabIndex = _routes.Count };
            b.Click += (_,_) => Route(id);
            _routeNames.SetToolTip(b,name);
            _routes.Add(id,b);
            rail.Controls.Add(b);
        }
        Link("home","首页概览",11);
        Link("history","战绩查询",0);
        Link("players","对战玩家",1);
        Link("draft","智能选人",6);
        Link("data","数据中心",3);
        Link("growth","成长中心",14);
        Link("assistant","战绩助手",8);
        Link("heroes","英雄图鉴",7);
        Link("skins","皮肤收藏",9);
        Link("review","复盘中心",12);
        Link("people","玩家档案",5);
        Link("settings","功能配置",2);
        Link("about","关于软件",13);
        void Reflow()
        {
            int height = Math.Max(1,Math.Min((rail.Height-Px(24))/_routes.Count,Px(49)));
            int y = Px(8);
            int i = 0;
            foreach (var b in _routes.Values)
            {
                if (++i == _routes.Count-1) y = Math.Max(y+Px(8),rail.Height-2*height-Px(8));
                b.SetBounds(0,y,rail.ClientSize.Width,height);
                y += height;
            }
        }
        rail.Resize += (_,_) => Reflow();
        Reflow();
        imageTabControl1.SelectedIndexChanged += (_,_) => RefreshHome();
        if (_archive != null && _dashboard != null)
        {
            var page = new TabPage("首页概览") { Padding = Padding.Empty };
            try
            {
                _home = new HomeView(this,_archive,Route);
                page.Controls.Add(new ElementHost { Dock = DockStyle.Fill, Child = _home });
            }
            catch (Exception e) { _home = null; PageFailure(page,e); }
            imageTabControl1.TabPages.Add(page);
            imageTabControl1.TabPages.Add(new TabPage("复盘中心") { Padding=Padding.Empty });
            imageTabControl1.TabPages.Add(new TabPage("战绩助手") { Padding=Padding.Empty });
            _dashboard.SelectionChanged += RefreshHome;
            AppearanceChanged += RefreshHome;
            _midnight.Tick += (_,_) =>
            {
                if (_memory.Sample() || WindowState==FormWindowState.Minimized || ++_idleMinutes>=5)
                {
                    ReleaseHidden();
                    _idleMinutes=0;
                }
                if (_homeDate == DateTime.Today) return;
                _homeDate = DateTime.Today;
                RefreshHome();
            };
            _midnight.Start();
            Disposed += (_,_) => _midnight.Dispose();
            imageTabControl1.SelectedTab = page;
        }
        RefreshHome();
    }

    private void RefreshHome()
    {
        if (IsDisposed || Disposing) return;
        string id = imageTabControl1.SelectedIndex switch
        {
            0 => "history",1 => "players",2 => "settings",
            3 => _dashboard?.Section switch { 1 => "review", 4 => "people", _ => "data" },
            5 => "review",
            6 => "assistant",
            _ => _career ? "growth" : "home"
        };
        foreach (var (key,b) in _routes) b.SelectRoute(key == id);
        if (_dashboard == null || _archive == null) return;
        var selected = imageTabControl1.SelectedIndex;
        if (_cachedProfile!=_dashboard.SelectedProfile?.Key)
        {
            _cachedProfile=_dashboard.SelectedProfile?.Key;
            if (selected!=4 && _home!=null)
            {
                _home.Release();
            }
            if (selected!=5) _journal?.Present(null,ArchiveData.Empty);
        }
        if (imageTabControl1.TabPages.Count > 6)
        {
            var page = imageTabControl1.TabPages[6];
            try
            {
                if (selected == 6 && _assistant == null && page.Controls.Count == 0)
                {
                    _assistant = new AssistantView(this,_archive);
                    page.Controls.Add(new ElementHost { Dock=DockStyle.Fill, Child=_assistant });
                }
                if (selected == 6) _assistant?.Present(_dashboard.SelectedProfile,_dashboard.Selection);
                else _assistant?.LeavePage(_dashboard.SelectedProfile);
            }
            catch (Exception e) { _assistant = null; PageFailure(page,e); }
        }
        if (selected == 4)
        {
            try { _home?.Present(_dashboard.SelectedProfile,_dashboard.Selection,_career); }
            catch (Exception e) { _home = null; PageFailure(imageTabControl1.TabPages[4],e); }
        }
        try
        {
            if (selected == 5)
            {
                if (_journal == null)
                {
                    var page = imageTabControl1.TabPages[5];
                    if (page.Controls.Count != 0) return;
                    _journal = new JournalView(this,_archive,Route);
                    page.Controls.Add(new ElementHost { Dock=DockStyle.Fill,Child=_journal });
                }
                _journal.Present(_dashboard.SelectedProfile,_dashboard.Selection);
            }
            else if (_dashboard.SelectedProfile == null)
                _journal?.Present(null,ArchiveData.Empty);
        }
        catch (Exception e)
        {
            _journal = null;
            PageFailure(imageTabControl1.TabPages[5],e);
        }
    }

    internal void OpenJournal(string search)
    {
        Route("journal");
        _journal?.SearchScope(search);
    }

    private void Route(string id)
    {
        try { Navigate(id); }
        catch (Exception e)
        {
            Infrastructure.AppEvents.Failed("app.navigation",e);
            Notice.Show(this,"暂时无法打开此页面，请在右上角查看运行诊断。");
        }
    }

    private void Navigate(string id)
    {
        int previous=imageTabControl1.SelectedIndex;
        switch (id)
        {
            case "home": case "growth": case "switch":
                _career = id == "switch" ? !_career : id == "growth";
                imageTabControl1.SelectedIndex = _home == null ? 3 : 4;
                break;
            case "review": case "journal":
                imageTabControl1.SelectedIndex = imageTabControl1.TabPages.Count > 5 ? 5 : 3;
                return;
            case "career":
                imageTabControl1.SelectedIndex = 3;
                _dashboard?.OpenCareer();
                break;
            case "history": imageTabControl1.SelectedIndex = 0; break;
            case "players": imageTabControl1.SelectedIndex = 1; break;
            case "settings": imageTabControl1.SelectedIndex = 2; break;
            case "assistant": imageTabControl1.SelectedIndex = imageTabControl1.TabPages.Count > 6 ? 6 : 3; return;
            case "draft": ShowDraft(); return;
            case "heroes": case "skins": ShowCollection(id == "skins"); return;
            case "ability": case "coach": OpenLab(id);return;
            case "about": ShowAbout(); return;
            default:
                imageTabControl1.SelectedIndex = 3;
                _dashboard?.Jump(id switch { "tools" => 1, "people" => 4, _ => 0 });
                break;
        }
        if (previous==imageTabControl1.SelectedIndex) RefreshHome();
    }

    private void ShowAbout()
    {
        using var form = new Form { Text = "关于联盟视界", BackColor = Surface,ForeColor = Ink,
            ClientSize = new Size(Px(456),Px(250)), StartPosition = FormStartPosition.CenterParent,
            MaximizeBox = false,MinimizeBox = false,ShowInTaskbar = false,FormBorderStyle = FormBorderStyle.FixedDialog };
        ThemeDrawing.Caption(form,NightMode);
        using var title = new Font(Font.FontFamily,17,FontStyle.Bold);
        form.Controls.Add(new Label { Location = new Point(Px(26),Px(24)),AutoSize = true,Font = title,ForeColor = Accent,
            Text = $"联盟视界    v{Models.VersionInfo.DisplayVersion}" });
        form.Controls.Add(new Label { Bounds = new Rectangle(Px(28),Px(80),Px(400),Px(100)),
            Text = $"Windows 桌面版    ·    .NET {Environment.Version}\r\n\r\n个人战绩、智能选人、训练目标及时间线复盘。\r\n档案和私人备注保存在本机。安装更新前需要确认。" });
        var done = new Button { FlatStyle = FlatStyle.Flat,ForeColor = Accent,BackColor = Paper,Text = "关闭",
            Bounds = new Rectangle(Px(334),Px(190),Px(93),Px(33)),DialogResult = DialogResult.OK };
        form.Controls.Add(done);
        form.AcceptButton = form.CancelButton = done;
        form.ShowDialog(this);
    }

    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr hwnd,int message,IntPtr w,IntPtr l);

    private void BuildTitle()
    {
        FormBorderStyle = FormBorderStyle.None;
        Padding = new Padding(Px(4));
        var screen = Screen.FromControl(this).WorkingArea;
        MinimumSize = new Size(Math.Min(Px(940),screen.Width),Math.Min(Px(600),screen.Height));
        Size = new Size(Math.Min(Width,screen.Width),Math.Min(Height,screen.Height));
        Location = new Point(screen.Left+(screen.Width-Width)/2,screen.Top+(screen.Height-Height)/2);
        var bar = new Panel { Dock = DockStyle.Top,Height = Px(39),BackColor = ThemeDrawing.Navy };
        Controls.Add(bar);
        panel1.BringToFront();
        void Zoom()
        {
            var monitor = Screen.FromControl(this);
            var work = monitor.WorkingArea;
            work.Offset(-monitor.Bounds.X,-monitor.Bounds.Y);
            MaximizedBounds = work;
            WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized;
        }
        bar.MouseDoubleClick += (_,e) => { if (e.Button == MouseButtons.Left) Zoom(); };
        bar.MouseDown += (_,e) =>
        {
            if (e.Button != MouseButtons.Left || e.Clicks != 1) return;
            ReleaseCapture();
            SendMessage(Handle,0xA1,2,IntPtr.Zero);
        };
        bar.Paint += (_,e) =>
        {
            ThemeDrawing.Icon(e.Graphics,9,Px(17),Px(8),Px(23),ThemeDrawing.Gold);
            TextRenderer.DrawText(e.Graphics,"联 盟 视 界",Font,new Rectangle(Px(46),0,Px(105),bar.Height),
                ThemeDrawing.Gold,TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
            TextRenderer.DrawText(e.Graphics,"LEAGUE   /   HISTORY",Font,new Rectangle(Px(159),0,Px(250),bar.Height),
                Color.FromArgb(123,146,166),TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
        };
        Button Caption(string text,string label,Action click)
        {
            var b = new Button { Dock = DockStyle.Right, Width = Px(46), Text = text, AccessibleName = label,
                FlatStyle = FlatStyle.Flat, ForeColor = Color.WhiteSmoke, Cursor = Cursors.Hand };
            b.FlatAppearance.BorderSize = 0;
            b.FlatAppearance.MouseOverBackColor = label == "关闭" ? Color.Firebrick : Color.FromArgb(44,57,69);
            b.Click += (_,_) => click();
            bar.Controls.Add(b);
            b.BringToFront();
            return b;
        }
        Caption("×","关闭",Close);
        var zoom = Caption("□","最大化或还原",Zoom);
        Caption("—","最小化",() => WindowState = FormWindowState.Minimized);
        var health = Caption("诊断","运行诊断",Diagnostics);
        health.Width = Px(65);
        _routeNames.SetToolTip(health,"档案校验、备份与运行状态");
        _searchButton = Caption($"搜索  Ctrl+{Shortcut}","全局搜索",PaletteSearch);
        _searchButton.Width=Px(125);
        RegisterSearch();
        _fold = Caption("«","折叠导航",() => RailSize(!_compact));
        _fold.Name = "ToggleRail";
        SizeChanged += (_,_) => zoom.Text = WindowState == FormWindowState.Maximized ? "❐" : "□";
    }

    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        if (m.Msg != 0x84 || FormBorderStyle != FormBorderStyle.None || WindowState != FormWindowState.Normal) return;
        var pt = PointToClient(new Point((short)(long)m.LParam,(short)((long)m.LParam >> 16)));
        int w = Px(5);
        bool left = pt.X < w, right = pt.X >= Width-w;
        m.Result = pt.Y < w ? left ? 13 : right ? 14 : 12 :
            pt.Y >= Height-w ? left ? 16 : right ? 17 : 15 : left ? 10 : right ? 11 : 1;
    }
}
