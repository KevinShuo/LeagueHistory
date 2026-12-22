using System.Drawing.Drawing2D;

namespace League.Insights;

internal sealed class TimelineMap : Control
{
    private readonly bool dark;
    private readonly int mapId;
    private int extent = 15000;
    private Moment? active;
    private MomentKind kind;
    internal Moment[] Locations { get; private set; } = [];
    internal event Action<Moment>? Picked;
    internal bool HasTerrain => mapId == 11 && extent == 15000;
    private int U(int n) => LogicalToDeviceUnits(n);
    private Rectangle Area
    {
        get
        {
            int side = Math.Max(1, Math.Min(Width,Height)-U(16));
            return new((Width-side)/2,(Height-side)/2,side,side);
        }
    }

    internal TimelineMap(int map, bool night)
    {
        mapId = map;
        dark = night;
        Name = "ReviewMap";
        AccessibleName = "事件坐标地图";
        DoubleBuffered = ResizeRedraw = true;
        BackColor = Studio.Sheet(dark);
    }

    internal void Display(Timeline? source, MomentKind filter, Moment[] rows)
    {
        active = null;
        kind = filter;
        extent = source?.Events.Any(e => e.Place is { X: > 15000 } or { Y: > 15000 }) == true ? 20000 : 15000;
        Locations = rows.Where(m => m.Place.HasValue).ToArray();
        Cursor = Locations.Length > 0 ? Cursors.Hand : Cursors.Default;
        Invalidate();
    }

    internal void Highlight(Moment? moment)
    {
        active = moment;
        Invalidate();
    }

    internal Point Project(Point p) => Project(Area,p,extent);

    private static Point Project(Rectangle r, Point p, int extent) =>
        new(r.Left + p.X * (r.Width-1) / extent, r.Bottom-1 - p.Y * (r.Height-1) / extent);

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || Locations.Length == 0) return;
        var nearest = Locations.MinBy(m =>
        {
            var p = Project(m.Place!.Value);
            return (p.X - e.X) * (p.X - e.X) + (p.Y - e.Y) * (p.Y - e.Y);
        })!;
        Point hit = Project(nearest.Place!.Value);
        if (Math.Pow(hit.X-e.X,2) + Math.Pow(hit.Y-e.Y,2) > Math.Pow(U(10),2)) return;
        var samePixel = Locations.Where(m => Project(m.Place!.Value) == hit).ToArray();
        int index = Array.FindIndex(samePixel,m => ReferenceEquals(m,active));
        Picked?.Invoke(samePixel[(index + 1) % samePixel.Length]);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (Area.Width < U(40)) return;
        Render(e.Graphics,Area,dark,HasTerrain,extent,Locations,kind,active);
    }

    internal static void Render(Graphics g, Rectangle bounds, bool dark, bool terrain, int extent,
        Moment[] locations, MomentKind kind, Moment? active)
    {
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.SetClip(bounds,CombineMode.Intersect);
        using var ground = new LinearGradientBrush(bounds, dark ? Color.FromArgb(20,48,53) : Color.FromArgb(213,233,223),
            dark ? Color.FromArgb(14,28,42) : Color.FromArgb(226,233,240),55f);
        g.FillRectangle(ground,bounds);
        if (terrain) DrawTerrain(g,bounds,dark);
        using var grid = new Pen(Color.FromArgb(terrain ? 16 : 42, Studio.Ink(dark)));
        for (int i = 1; i < 10; i++)
        {
            int d = i * bounds.Width / 10;
            g.DrawLine(grid,bounds.Left+d,bounds.Top,bounds.Left+d,bounds.Bottom);
            g.DrawLine(grid,bounds.Left,bounds.Top+d,bounds.Right,bounds.Top+d);
        }
        float scale = bounds.Width / 400f;
        float radius = Math.Max(2,5*scale);
        Color color = kind switch
        {
            MomentKind.死亡 => Color.FromArgb(255,99,68),
            MomentKind.击杀 => Color.FromArgb(30,215,174),
            MomentKind.助攻 => Color.FromArgb(88,164,255),
            _ => Color.FromArgb(248,195,90)
        };
        var points = locations.GroupBy(m => Project(bounds,m.Place!.Value,extent)).ToArray();
        if (kind == MomentKind.死亡)
        {
            float r = 41 * scale;
            foreach (var group in points)
            {
                var p = group.Key;
                using var shape = new GraphicsPath();
                shape.AddEllipse(p.X-r,p.Y-r,r*2,r*2);
                using var glow = new PathGradientBrush(shape)
                {
                    CenterColor = Color.FromArgb(Math.Min(246,150 + group.Count()*23),255,70,27),
                    SurroundColors = [Color.FromArgb(0,255,126,26)]
                };
                g.FillPath(glow,shape);
            }
        }
        using var dot = new SolidBrush(color);
        using var border = new Pen(Color.FromArgb(20,29,39),Math.Max(1,scale*1.6f));
        foreach (var group in points)
        {
            var p = group.Key;
            if (kind == MomentKind.目标)
                dot.Color = group.First().AlliedObjective switch
                {
                    true => Color.Turquoise, false => Color.Coral, null => Color.LightGray
                };
            float r = radius * (group.Count() > 1 ? 1.3f : 1f);
            g.FillEllipse(dot,p.X-r,p.Y-r,2*r,2*r);
            g.DrawEllipse(border,p.X-r,p.Y-r,2*r,2*r);
        }
        if (active?.Place is Point place)
        {
            var p = Project(bounds,place,extent);
            float r = radius*2;
            using var ring = new Pen(dark ? Color.White : Color.Black,Math.Max(1,scale*2));
            g.DrawEllipse(ring,p.X-r,p.Y-r,2*r,2*r);
        }
        g.Restore(state);
    }

    // Original schematic for the three-lane map. Only event markers represent observations.
    private static void DrawTerrain(Graphics g, Rectangle bounds, bool dark)
    {
        var state = g.Save();
        g.TranslateTransform(bounds.Left,bounds.Top);
        g.ScaleTransform(bounds.Width/400f,bounds.Height/400f);
        using var grove = new SolidBrush(dark ? Color.FromArgb(31,69,64) : Color.FromArgb(173,208,187));
        using var edge = new Pen(dark ? Color.FromArgb(43,84,73) : Color.FromArgb(162,195,175),2);
        using var channel = new Pen(dark ? Color.FromArgb(32,83,112) : Color.FromArgb(143,195,218),23) { LineJoin = LineJoin.Round };
        using var stream = new Pen(dark ? Color.FromArgb(54,118,138) : Color.FromArgb(123,172,199),2);
        Point[] river = [new(-8,30),new(72,82),new(125,147),new(164,157),new(236,243),new(275,253),new(328,318),new(408,370)];
        g.DrawCurve(channel,river);
        g.DrawCurve(stream,river);
        using var roadEdge = new Pen(dark ? Color.FromArgb(36,53,55) : Color.FromArgb(173,185,168),16) { LineJoin = LineJoin.Round };
        using var road = new Pen(dark ? Color.FromArgb(103,103,79) : Color.FromArgb(244,231,193),9) { LineJoin = LineJoin.Round };
        using var lane = new Pen(dark ? Color.FromArgb(142,136,98) : Color.FromArgb(212,188,135),1);
        using var baseFill = new SolidBrush(dark ? Color.FromArgb(40,61,73) : Color.FromArgb(207,216,216));
        void Forest(params Point[] points)
        {
            g.FillPolygon(grove,points);
            g.DrawPolygon(edge,points);
        }
        for (int side=0; side<2; side++)
        {
            Forest(new(51,115),new(84,132),new(100,165),new(82,193),new(56,182));
            Forest(new(51,215),new(80,213),new(90,246),new(56,272));
            Forest(new(106,195),new(149,175),new(169,196),new(129,231),new(108,222));
            Forest(new(136,255),new(168,225),new(199,241),new(194,272),new(157,274));
            Forest(new(110,301),new(163,293),new(192,316),new(171,346),new(122,345));
            Forest(new(228,255),new(260,278),new(265,309),new(220,329),new(205,305));
            Forest(new(282,298),new(327,342),new(255,346));
            Point[] outside = [new(37,363),new(30,314),new(30,67),new(38,38),new(67,30),new(314,30),new(363,37)];
            foreach (var pen in new[]{roadEdge,road,lane}) g.DrawLines(pen,outside);
            g.FillPolygon(baseFill,new Point[] {new(0,302),new(71,302),new(98,329),new(98,400),new(0,400)});
            g.TranslateTransform(400,400);
            g.RotateTransform(180);
        }
        foreach (var pen in new[]{roadEdge,road,lane}) g.DrawLine(pen,36,364,364,36);
        using var baseEdge = new Pen(Color.FromArgb(82,176,220),3);
        g.DrawEllipse(baseEdge,22,349,29,29);
        baseEdge.Color = Color.FromArgb(214,110,94);
        g.DrawEllipse(baseEdge,349,22,29,29);
        g.Restore(state);
    }
}
