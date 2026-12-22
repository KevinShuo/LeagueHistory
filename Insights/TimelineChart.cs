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
    private readonly bool terrain;
    private readonly HashSet<int> swings;
    private readonly Moment[] objectives;
    private Timeline.LeadChange[] changes = [];
    internal Timeline.LeadChange? Peak { get; private set; }
    private bool dragging;
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal int Second { get; set; }
    internal event Action<int>? Jump;
    internal event Action<Moment>? ResourceSelected;
    internal event Action? Released;

    internal void Display(TimelineMetric measure, MomentKind kind)
    {
        metric = measure;
        heat = kind;
        changes = data.Changes(metric).ToArray();
        Peak = changes.MaxBy(c => Math.Abs(c.Delta));
        Locations = data.Events.Where(e => e.Kind == heat && e.Place.HasValue).ToArray();
        AccessibleName = $"{metric}曲线与个人{heat}分布";
        Invalidate();
    }

    internal TimelineChart(Timeline timeline, bool dark, int mapId = 0)
    {
        data = timeline;
        swings = data.Events.Where(e => e.Kind == MomentKind.经济).Select(e => e.Time).ToHashSet();
        objectives = data.Events.Where(e => e.Kind == MomentKind.目标).ToArray();
        extent = data.Events.Any(e => e.Place is { X: > 15000 } or { Y: > 15000 }) ? 20000 : 15000;
        terrain = mapId == 11 && extent == 15000;
        night = dark;
        ResizeRedraw = DoubleBuffered = true;
        BackColor = Studio.Sheet(night);
        Cursor = Cursors.Hand;
        Display(TimelineMetric.团队经济差, MomentKind.死亡);
        MouseDown += (_, e) =>
        {
            if (e.Button != MouseButtons.Left) return;
            if (ResourceTrack.Contains(e.Location))
            {
                int Distance(Moment m)
                {
                    var p = ResourcePoint(m);
                    return (p.X - e.X) * (p.X - e.X) + (p.Y - e.Y) * (p.Y - e.Y);
                }
                var hit = objectives.MinBy(Distance);
                if (hit != null && Distance(hit) <= U(8) * U(8)) ResourceSelected?.Invoke(hit);
                return;
            }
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
    private Rectangle Plot => new(U(64), U(35), Width - Height - U(80), Height - U(82));
    internal Rectangle ResourceTrack => new(Plot.Left, Plot.Bottom + U(24), Plot.Width, U(20));
    private int X(int t) => Plot.Left + (int)(Plot.Width * Math.Clamp(t / (double)Math.Max(1, data.Duration), 0, 1));
    private Rectangle Map => new(Width - Height + U(30), U(34), Height - U(46), Height - U(46));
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
        int Y(int lead) => r.Top + (int)(r.Height * (0.5 - 0.5 * lead / bound));
        if (Peak is { Delta: not 0 } peak)
        {
            using var shade = new SolidBrush(Color.FromArgb(45, accent));
            g.FillRectangle(shade, X(peak.Start), r.Top, Math.Max(1, X(peak.End) - X(peak.Start)), r.Height);
        }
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
        foreach (var c in changes)
            g.DrawLine(curve, X(c.Start), Y(c.Lead - c.Delta), X(c.End), Y(c.Lead));
        if (changes.Length == 0)
            Studio.Write(g, metric != TimelineMetric.团队经济差 && data.Opponent == null ?
                "无明确对位" : "缺少连续采样", Font, r, muted);
        using var dot = new SolidBrush(accent);
        foreach (var frame in data.Frames)
        {
            if (frame.Lead(metric) is not int lead) continue;
            bool major = metric == TimelineMetric.团队经济差 && swings.Contains(frame.Time);
            int radius = U(major || frame.Time == sample?.Time ? 4 : 2);
            g.FillEllipse(dot, X(frame.Time) - radius, Y(lead) - radius, radius * 2, radius * 2);
        }
        g.DrawLine(cursor, X(Second), r.Top, X(Second), r.Bottom);
        DrawResources(g, line);
        DrawMap(g, label);
    }

    private (int X, int Y) ResourcePoint(Moment goal)
    {
        var track = ResourceTrack;
        int offset = goal.AlliedObjective switch { true => -U(4), false => U(4), _ => 0 };
        return (X(goal.Time), track.Top + track.Height / 2 + offset);
    }

    private void DrawResources(Graphics g, Pen line)
    {
        var track = ResourceTrack;
        int center = track.Top + track.Height / 2;
        Studio.Write(g, "目标", Font, new(0, track.Top, track.Left - U(7), track.Height), Studio.Muted(night), true);
        if (objectives.Length == 0)
        {
            Studio.Write(g, "无资源事件记录", Font, track, Studio.Muted(night));
            return;
        }
        g.DrawLine(line, track.Left, center, track.Right, center);
        using var allied = new SolidBrush(night ? Color.Turquoise : Color.Teal);
        using var enemy = new SolidBrush(night ? Color.LightCoral : Color.Firebrick);
        using var unknown = new SolidBrush(Studio.Muted(night));
        using var ring = new Pen(Studio.Ink(night));
        foreach (var goal in objectives)
        {
            var (x, y) = ResourcePoint(goal);
            var brush = goal.AlliedObjective switch { true => allied, false => enemy, _ => unknown };
            int radius = U(3);
            g.FillEllipse(brush, x - radius, y - radius, radius * 2, radius * 2);
            if (goal.Time == Second)
                g.DrawEllipse(ring, x - U(5), y - U(5), U(10), U(10));
        }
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

    private void DrawMap(Graphics g, Font label)
    {
        var map = Map;
        int side = map.Width;
        Studio.Write(g, $"{heat}坐标  {Locations.Length}/{data.Events.Count(e => e.Kind == heat)}", label,
            new(map.Left - U(8), 0, side + U(22), U(30)), Studio.Accent(night));
        TimelineMap.Render(g,map,night,terrain,extent,Locations,heat,Locations.FirstOrDefault(m => m.Time == Second));
        if (Locations.Length == 0)
        {
            Studio.Write(g, "无坐标记录", Font, map, Studio.Muted(night));
            return;
        }
    }
}
