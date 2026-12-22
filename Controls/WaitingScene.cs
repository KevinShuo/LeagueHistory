using League.UIHelpers;
using System.Diagnostics;
using System.Drawing.Drawing2D;

namespace League.Controls;

internal sealed class WaitingScene : Panel
{
    internal enum State { Offline, Lobby, Loading, Empty, Error }
    internal record Launcher(string Label, string Path, Action Start);
    internal State Kind { get; }
    private readonly string title;
    private readonly string description;
    private readonly System.Windows.Forms.Timer? shimmer;
    private FormMain? owner;
    private readonly ToolTip tip = new();
    private readonly List<(Button Button, LinkLabel Link)> actions = [];
    private bool Dark => owner?.NightMode == true;
    private Color Card => ThemeDrawing.Card(Dark);
    private Color Accent => Dark ? ThemeDrawing.Gold : ThemeDrawing.Bronze;

    internal WaitingScene(State kind, string message = "")
    {
        Kind = kind;
        if (kind == State.Loading)
        {
            shimmer = new() { Interval = 50 };
            shimmer.Tick += (_,_) => { if (Visible) Invalidate(); };
            VisibleChanged += (_,_) => shimmer.Enabled = Visible && !Disposing;
        }
        Name = "ThemeOwned";
        DoubleBuffered = ResizeRedraw = true;
        Margin = Padding.Empty;
        Dock = kind is State.Empty or State.Error ? DockStyle.None : DockStyle.Fill;
        (title, description) = kind switch
        {
            State.Offline => ("等待连接客户端", "启动并登录英雄联盟后，将自动载入你的战绩。"),
            State.Lobby => ("等待进入对局", "进入英雄选择后，这里会自动显示玩家战绩。"),
            State.Loading => ("正在载入战绩", "正在获取最近的对局记录…"),
            State.Error when message.Contains("未初始化") => ("战绩查询尚未就绪", "请稍后再试。"),
            State.Error => ("暂时无法获取战绩", "请检查客户端连接，或稍后重新查询。"),
            _ when message.Contains("查询上限") => ("已到达查询上限", "最多可查看最近 200 场对局。"),
            _ when message.Contains("没有更多") => ("没有更多对局了", "可以返回上一页查看已有战绩。"),
            _ when message.Contains('【') => ("该模式暂无对局", "试试切换到全部模式。"),
            _ => ("暂无对局记录", "完成一场对局后，再来查看战绩吧。")
        };
        AccessibleName = title;
        AccessibleDescription = description;
    }

    internal static void ShowHistory(FlowLayoutPanel host, string message, bool isError)
    {
        foreach (var child in host.Controls.Cast<Control>().ToArray()) child.Dispose();
        host.Controls.Add(new WaitingScene(isError ? State.Error : State.Empty, message));
    }

    protected override void OnParentChanged(EventArgs e)
    {
        base.OnParentChanged(e);
        if (owner != null) owner.AppearanceChanged -= Palette;
        owner = FindForm() as FormMain;
        if (owner != null) owner.AppearanceChanged += Palette;
        if (Parent is FlowLayoutPanel flow)
        {
            flow.ClientSizeChanged += FitHistory;
            FitHistory(flow, EventArgs.Empty);
        }
        else if (Parent == null && !Disposing && !IsDisposed) Dispose();
        Palette();
    }

    private void FitHistory(object? sender, EventArgs e)
    {
        if (sender is Control host)
            Size = new Size(Math.Max(1, host.ClientSize.Width - host.Padding.Horizontal - 2),
                Math.Max(1, host.ClientSize.Height - host.Padding.Vertical - 2));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            shimmer?.Dispose();
            if (owner != null) owner.AppearanceChanged -= Palette;
            if (Parent is FlowLayoutPanel flow) flow.ClientSizeChanged -= FitHistory;
            tip.Dispose();
        }
        base.Dispose(disposing);
    }

    internal static List<Launcher> FindLaunchers()
    {
        var helper = new LOLHelper();
        List<Launcher> results = [];
        void Add(string name, Func<string> locate, Action open, Action<string> save)
        {
            try
            {
                string path = locate();
                if (!string.IsNullOrEmpty(path)) results.Add(new(name, path, () => { open(); save(path); }));
            }
            catch (Exception e) { Trace.WriteLine($"启动器检测失败 {e.GetType().Name}"); }
        }
        Add("启动国服", helper.GetOfficialLauncherPath, helper.StartOfficialClient, helper.SaveOfficialPath);
        Add("启动 WeGame", helper.GetWeGameLauncherPath, helper.StartWeGameClient, helper.SaveWeGamePath);
        Add("启动外服", helper.GetInternationalLauncherPath, helper.StartInternationalClient, helper.SaveInternationalPath);
        return results;
    }

    internal async void LoadLaunchers(Task<List<Launcher>> discovery)
    {
        var list = await discovery;
        if (IsDisposed || Parent == null) return;
        foreach (var item in list)
        {
            var start = new Button { Text = item.Label, Cursor = Cursors.Hand, FlatStyle = FlatStyle.Flat };
            start.FlatAppearance.BorderSize = 0;
            start.Click += (_, _) => Run(item.Start);
            var folder = new LinkLabel
            {
                Text = "打开目录", TextAlign = ContentAlignment.MiddleCenter, AutoSize = false,
                AccessibleName = item.Label + "所在目录", LinkBehavior = LinkBehavior.HoverUnderline
            };
            folder.LinkClicked += (_, _) => Run(() =>
            {
                if (Path.GetDirectoryName(item.Path) is string dir && Directory.Exists(dir))
                    Process.Start(new ProcessStartInfo(dir) { UseShellExecute = true });
            });
            tip.SetToolTip(folder, item.Path);
            actions.Add((start, folder));
            Controls.AddRange([start, folder]);
        }
        Palette();
        ArrangeActions();
    }

    private void Run(Action action)
    {
        try { action(); }
        catch (Exception) { MessageBox.Show(this, "无法打开启动器或目录，请检查游戏安装路径。"); }
    }

    private void Palette()
    {
        if (IsDisposed || Disposing) return;
        BackColor = ThemeDrawing.Background(Dark);
        foreach (var (start, folder) in actions)
        {
            start.BackColor = ThemeDrawing.Bronze;
            start.ForeColor = Color.White;
            folder.LinkColor = folder.ActiveLinkColor = Accent;
            folder.BackColor = Card;
        }
        Invalidate();
    }

    private float ScaleFactor => Math.Max(.05f, Math.Min(DeviceDpi / 96f, Math.Min(Width / 488f, Height / 448f)));
    private int Y(float offset) => (int)(Height * .5f + (offset - (actions.Count > 0 ? 200 : 167)) * ScaleFactor);

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        ArrangeActions();
    }

    private void ArrangeActions()
    {
        int stride = (int)(148 * ScaleFactor);
        int left = (Width - stride * actions.Count) / 2;
        foreach (var (start, folder) in actions)
        {
            start.SetBounds(left + stride / 20, Y(345), stride * 9 / 10, Y(382) - Y(345));
            folder.SetBounds(left, Y(388), stride, Y(416) - Y(388));
            left += stride;
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var s = ScaleFactor;
        float inset = (Kind is State.Empty or State.Error ? 4 : 12) * s;
        var rect = new RectangleF(inset, inset, Width - inset * 2, Height - inset * 2);
        if (rect.Width < 8 || rect.Height < 8) return;
        var radius = new SizeF(3*s,3*s);
        using var card = new LinearGradientBrush(rect, Card, BackColor, 90);
        using var edge = new Pen(ThemeDrawing.GoldLine(Dark));
        g.FillRoundedRectangle(card, rect, radius);
        g.DrawRoundedRectangle(edge, rect, radius);
        var saved = g.Save();
        g.SetClip(rect);
        g.TranslateTransform(Width/2f,Y(118));
        g.ScaleTransform(s,s);
        using (var golden = new Pen(Color.FromArgb(Dark ? 110 : 80,Accent),1))
        using (var faint = new Pen(Color.FromArgb(33,Accent),1))
        {
            for(int side = -1; side <= 1; side += 2)
            {
                g.DrawLine(golden,side*199,0,side*268,0);
                g.DrawLine(faint,side*280,0,side*800,0);
                int x=side*275;
                g.DrawPolygon(golden,new Point[] {new(x-5,0),new(x,-7),new(x+5,0),new(x,7)});
            }
            g.DrawArc(faint,-157,-157,314,314,204,132);
            for(int i=0;i<=36;i++)
            {
                double angle=Math.PI*(1.14 + i*.72/36);
                var cos=(float)Math.Cos(angle);
                var sin=(float)Math.Sin(angle);
                g.DrawLine(i%6==0 ? golden : faint,cos*150,sin*150,cos*155,sin*155);
            }
        }
        g.Restore(saved);
        if (Kind == State.Loading)
        {
            int w = (int)(400*s), start = (Width-w)/2;
            for (int i = 0; i < 3; i++)
            {
                int y = Y(34 + i*62);
                var fill = ThemeDrawing.Card(Dark);
                ThemeDrawing.Box(g,new(start,y,w,(int)(52*s)),fill,4,ThemeDrawing.Line(Dark));
                var tint = ThemeDrawing.Line(Dark);
                ThemeDrawing.Box(g,new(start+(int)(10*s),y+(int)(10*s),(int)(32*s),(int)(32*s)),tint,4);
                ThemeDrawing.Box(g,new(start+(int)(56*s),y+(int)(12*s),(int)(135*s),(int)(10*s)),tint,3);
                ThemeDrawing.Box(g,new(start+(int)(56*s),y+(int)(30*s),(int)(258*s),(int)(7*s)),tint,3);
            }
            ThemeDrawing.Box(g,new(start+(int)((w-w/4)*(.5+.5*Math.Sin(Environment.TickCount64/440d))),Y(232),w/4,3),Accent,1);
        }
        else WaitingLandscape.Paint(g, new RectangleF((Width - 440*s)/2, Y(0), 440*s, 234*s), Dark);
        using var heading = new Font("Microsoft YaHei UI", 23*s, FontStyle.Bold, GraphicsUnit.Pixel);
        using var detail = new Font("Microsoft YaHei UI", 14*s, GraphicsUnit.Pixel);
        const TextFormatFlags flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix;
        TextRenderer.DrawText(g, title, heading, new Rectangle(0,Y(245),Width,Y(285)-Y(245)),
            ThemeDrawing.Title(Dark), flags);
        TextRenderer.DrawText(g, description, detail, new Rectangle(0,Y(288),Width,Y(320)-Y(288)),
            ThemeDrawing.Hint(Dark), flags);
    }
}
