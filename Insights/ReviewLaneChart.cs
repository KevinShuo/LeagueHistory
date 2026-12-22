using System.Drawing.Drawing2D;

namespace League.Insights;

internal sealed class ReviewLaneChart : Control
{
    private readonly bool night;
    private int minute;
    private bool active;
    internal LaneSample[] Samples { get; private set; } = [];
    internal event Action<int>? Jump;
    private int U(int n) => LogicalToDeviceUnits(n);
    internal Rectangle Plot => new(U(59),U(40),Width-U(96),Height-U(72));

    internal ReviewLaneChart(bool dark)
    {
        night = dark;
        Name = "LaneComparison";
        AccessibleName = "同英雄同模式同分路对位经济差逐分钟对照";
        DoubleBuffered = ResizeRedraw = true;
        BackColor = Studio.Sheet(night);
        Dock = DockStyle.Top;
        Height = U(171);
    }

    internal void Display(LaneSample[] rows, bool playback)
    {
        Samples = rows;
        active = playback;
        var focus = rows.Where(s => s.Mean.HasValue && s.Current.HasValue).MinBy(s => Math.Abs(s.Minute - 15))
            ?? rows.Where(s => s.Mean.HasValue || s.Current.HasValue).MinBy(s => Math.Abs(s.Minute - 15));
        minute = focus?.Minute ?? 0;
        Cursor = active ? Cursors.Hand : Cursors.Default;
        Invalidate();
    }

    private int At(int x) => (int)Math.Round((x - Plot.Left) * (Samples.Length - 1d) / Plot.Width);

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!Plot.Contains(e.Location) || Samples.Length == 0) return;
        int hovered = At(e.X);
        if (hovered == minute) return;
        minute = hovered;
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (active && e.Button == MouseButtons.Left && Plot.Contains(e.Location) && Samples.Length > 0)
            Jump?.Invoke(At(e.X) * 60);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var r = Plot;
        if (r.Width <= 0 || r.Height <= 0 || Samples.Length == 0) return;
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var muted = Studio.Muted(night);
        var gold = Studio.Accent(night);
        var teal = night ? Color.Turquoise : Color.Teal;
        using var bold = new Font(Font,FontStyle.Bold);
        var focus = Samples[minute];
        Studio.Write(g,$"对位经济差    {minute:00}:00",bold,new(U(12),0,U(145),U(30)),Studio.Ink(night));
        Studio.Write(g,$"本局 {Timeline.Signed(focus.Current)}",bold,new(U(157),0,U(113),U(30)),gold);
        Studio.Write(g,$"同路均值 {Timeline.Signed(focus.Mean)}（{focus.Count} 场）",bold,
            new(U(270),0,U(206),U(30)),teal);
        Studio.Write(g,active ? "滑动查看样本，点击回看本局" : "请先读取本局时间线",
            Font,new(U(476),0,Math.Max(0,Width-U(490)),U(30)),muted,true);
        int bound = Math.Max(100,Samples.Max(s => Math.Max(Math.Abs(s.Current ?? 0),Math.Abs(s.Mean ?? 0))));
        int X(int m) => r.Left + r.Width*m/Math.Max(1,Samples.Length-1);
        int Y(int n) => r.Top + (int)(r.Height*(0.5 - n*0.5/bound));
        using var line = new Pen(Studio.Line(night));
        foreach (var v in new[] {bound,0,-bound})
        {
            g.DrawLine(line,r.Left,Y(v),r.Right,Y(v));
            Studio.Write(g,Timeline.Signed(v),Font,new(0,Y(v)-U(10),r.Left-U(6),U(20)),muted,true);
        }
        int step = Math.Max(1, (int)Math.Ceiling((Samples.Length - 1)/6d));
        for (int m = 0; m < Samples.Length; m += step)
            Studio.Write(g,$"{m:00}:00",Font,new(X(m)-U(17),r.Bottom,U(52),U(29)),muted);

        using var cursor = new Pen(muted) { DashStyle=DashStyle.Dot };
        g.DrawLine(cursor,X(minute),r.Top,X(minute),r.Bottom);
        void Curve(Func<LaneSample,int?> read, Color color, DashStyle style)
        {
            using var pen = new Pen(color,U(2)) { DashStyle = style };
            using var dot = new SolidBrush(color);
            Point? previous = null;
            foreach (var row in Samples)
            {
                if (read(row) is not int value) { previous = null; continue; }
                var point = new Point(X(row.Minute),Y(value));
                if (previous is Point p) g.DrawLine(pen,p,point);
                int radius = row.Minute == minute ? U(4) : U(2);
                g.FillEllipse(dot,point.X-radius,point.Y-radius,2*radius,2*radius);
                previous = point;
            }
        }
        Curve(s => s.Mean,teal,DashStyle.Dash);
        Curve(s => s.Current,gold,DashStyle.Solid);
        if (!Samples.Any(s => s.Count > 0))
            Studio.Write(g,"暂无同路历史时间线采样，保留结算对照",Font,new(r.Left,r.Top,r.Width,U(25)),muted);
    }
}
