using System.Drawing.Drawing2D;

namespace League.Insights;

internal sealed class TimelineChart : Control
{
    private readonly Timeline data;
    private readonly bool night;
    private TimelineMetric metric;
    private MomentKind heat;
    internal Moment[] Locations { get; private set; } = [];
    private readonly int extent;
    private readonly HashSet<int> swings;
    private bool dragging;
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal int Second { get; set; }
    internal event Action<int>? Jump;
    internal event Action? Released;

    internal void Display(TimelineMetric measure, MomentKind kind)
    {
        metric = measure;
        heat = kind;
        Locations = data.Events.Where(e => e.Kind == heat && e.Place.HasValue).ToArray();
        AccessibleName = $"{metric}曲线与个人{heat}分布";
        Invalidate();
    }

    internal TimelineChart(Timeline timeline, bool dark)
    {
        data = timeline;
        swings = data.Events.Where(e => e.Kind == MomentKind.经济).Select(e => e.Time).ToHashSet();
        extent = data.Events.Any(e => e.Place is { X: > 15000 } or { Y: > 15000 }) ? 20000 : 15000;
        night = dark;
        ResizeRedraw = DoubleBuffered = true;
        BackColor = Studio.Sheet(night);
        Cursor = Cursors.Hand;
        Display(TimelineMetric.团队经济差, MomentKind.死亡);
        MouseDown += (_, e) =>
        {
            if (e.Button != MouseButtons.Left) return;
            if (Plot.Contains(e.Location))
            {
                dragging = true;
                Scrub(e.X);
                return;
            }
            if (!Map.Contains(e.Location)) return;
            var local = Locations.Where(d => Cell(d.Place!.Value).Contains(e.Location)).ToArray();
            if (local.Length == 0) return;
            Jump?.Invoke((local.FirstOrDefault(d => d.Time > Second) ?? local[0]).Time);
            Released?.Invoke();
        };
        MouseMove += (_, e) => { if (dragging && e.Button == MouseButtons.Left) Scrub(e.X); };
        MouseUp += (_, e) =>
        {
            if (!dragging || e.Button != MouseButtons.Left) return;
            dragging = false;
            Released?.Invoke();
        };
    }

    private int U(int px) => LogicalToDeviceUnits(px);
    private Rectangle Plot => new(U(64), U(35), Width - Height - U(80), Height - U(64));
    private Rectangle Map => new(Width - Height + U(30), U(34), Height - U(46), Height - U(46));
    private Point ToMap(Point p) => new(Map.Left + p.X * Map.Width / extent, Map.Bottom - p.Y * Map.Height / extent);
    private void Scrub(int x)
    {
        var r = Plot;
        if (r.Width > 0)
            Jump?.Invoke((int)Math.Round(Math.Clamp((x - r.Left) / (double)r.Width, 0, 1) * data.Duration));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var r = Plot;
        if (r.Width < U(100) || r.Height < U(20) || data.Duration <= 0) return;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var line = new Pen(Studio.Line(night));
        var accent = Studio.Accent(night);
        var muted = Studio.Muted(night);
        using var curve = new Pen(accent, U(2));
        using var label = new Font(Font, FontStyle.Bold);
        using var cursor = new Pen(night ? Color.Turquoise : Color.Teal, U(1)) { DashStyle = DashStyle.Dash };
        var sample = data.Frames.LastOrDefault(f => f.Time <= Second);
        string snapshot = sample == null ? "缺少采样" : $"采样 {Timeline.Clock(sample.Time)}   {Timeline.Signed(sample.Lead(metric))}";
        Studio.Write(g, $"{metric}    ·    {snapshot}", label, new(U(12), 0, r.Right, U(30)), accent);
        int bound = Math.Max(metric == TimelineMetric.对位补刀差 ? 5 : 100,
            data.Frames.Select(f => Math.Abs(f.Lead(metric) ?? 0)).DefaultIfEmpty().Max());
        int X(int t) => r.Left + (int)(r.Width * Math.Clamp(t / (double)data.Duration, 0, 1));
        int Y(int lead) => r.Top + (int)(r.Height * (0.5 - 0.5 * lead / bound));
        foreach (int val in new[] { bound, 0, -bound })
        {
            int y = Y(val);
            g.DrawLine(line, r.Left, y, r.Right, y);
            Studio.Write(g, Timeline.Signed(val), Font, new(0, y - U(10), r.Left - U(7), U(20)), muted, true);
        }
        for (int i = 0; i <= 4; i++)
        {
            int t = data.Duration * i / 4;
            Studio.Write(g, Timeline.Clock(t), Font, new(X(t) - U(21), r.Bottom, U(50), U(25)), muted);
        }
        bool drawn = false;
        foreach (var (a, b) in data.Frames.Zip(data.Frames.Skip(1)))
        {
            if (a.Lead(metric) is not int left || b.Lead(metric) is not int right || b.Time - a.Time > 90) continue;
            g.DrawLine(curve, X(a.Time), Y(left), X(b.Time), Y(right));
            drawn = true;
        }
        if (!drawn)
            Studio.Write(g, "缺少连续采样", Font, new(r.Left, r.Top, r.Width, r.Height), muted);
        using var dot = new SolidBrush(accent);
        foreach (var frame in data.Frames)
        {
            if (frame.Lead(metric) is not int lead) continue;
            bool major = metric == TimelineMetric.团队经济差 && swings.Contains(frame.Time);
            int radius = U(major || frame.Time == sample?.Time ? 4 : 2);
            g.FillEllipse(dot, X(frame.Time) - radius, Y(lead) - radius, radius * 2, radius * 2);
        }
        g.DrawLine(cursor, X(Second), r.Top, X(Second), r.Bottom);
        DrawMap(g, line, label);
    }

    private const int Cells = 10;
    private Rectangle Cell(Point p)
    {
        int Index(int value) => Math.Clamp(value * Cells / extent, 0, Cells - 1);
        int x = Index(p.X), y = Cells - 1 - Index(p.Y);
        int X(int i) => Map.Left + i * Map.Width / Cells;
        int Y(int i) => Map.Top + i * Map.Height / Cells;
        return Rectangle.FromLTRB(X(x), Y(y), X(x + 1), Y(y + 1));
    }

    private void DrawMap(Graphics g, Pen line, Font label)
    {
        var map = Map;
        int side = map.Width;
        Studio.Write(g, $"{heat}坐标  {Locations.Length}/{data.Events.Count(e => e.Kind == heat)}", label,
            new(map.Left - U(8), 0, side + U(22), U(30)), Studio.Accent(night));
        for (int i = 0; i <= Cells; i++)
        {
            int d = side * i / Cells;
            g.DrawLine(line, map.Left + d, map.Top, map.Left + d, map.Bottom);
            g.DrawLine(line, map.Left, map.Top + d, map.Right, map.Top + d);
        }
        if (Locations.Length == 0)
        {
            Studio.Write(g, "无坐标记录", Font, map, Studio.Muted(night));
            return;
        }
        var groups = Locations.GroupBy(e => Cell(e.Place!.Value)).ToArray();
        var peak = groups.Max(c => c.Count());
        foreach (var cell in groups)
        {
            var color = heat == MomentKind.死亡 ? Color.OrangeRed : Color.Teal;
            using var hot = new SolidBrush(Color.FromArgb(95 + 160 * cell.Count() / peak, color));
            g.FillRectangle(hot, cell.Key);
        }
        foreach (var selected in Locations.Where(d => d.Time == Second))
        {
            var p = ToMap(selected.Place.GetValueOrDefault());
            using var ring = new Pen(Studio.Ink(night), U(2));
            g.DrawEllipse(ring, p.X - U(6), p.Y - U(6), U(12), U(12));
        }
    }
}
