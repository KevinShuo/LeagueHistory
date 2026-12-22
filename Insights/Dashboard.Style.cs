using System.Drawing.Drawing2D;

namespace League.Insights;

internal static class Studio
{
    public static Color Background(bool dark) => Controls.ThemeDrawing.Background(dark);
    public static Color Sheet(bool dark) => Controls.ThemeDrawing.Card(dark);
    public static Color Ink(bool dark) => Controls.ThemeDrawing.Text(dark);
    public static Color Muted(bool dark) => Controls.ThemeDrawing.Hint(dark);
    public static Color Accent(bool dark) => dark ? Controls.ThemeDrawing.Gold : Controls.ThemeDrawing.Bronze;
    public static Color Line(bool dark) => Controls.ThemeDrawing.Line(dark);
    public static Color Tint(bool dark) => Controls.ThemeDrawing.Selected(dark);
    public static void Box(Graphics g, Rectangle r, Color fill, Color edge, int radius) =>
        Controls.ThemeDrawing.Box(g,r,fill,radius,edge);
    public static void Write(Graphics g, string text, Font font, Rectangle r, Color color, bool right = false) =>
        TextRenderer.DrawText(g, text, font, r, color, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis |
            TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix |
            (right ? TextFormatFlags.Right : TextFormatFlags.Left));
}

internal sealed class SummaryStrip : Control
{
    private readonly List<(string Title, List<Game> Data)> groups = [];
    public SummaryStrip() { DoubleBuffered = true; ResizeRedraw = true; }
    internal void Set(List<Game> current, List<Game> today, List<Game> week)
    {
        groups.Clear();
        groups.Add(("筛选范围", current));
        groups.Add(("今日", today));
        groups.Add(("本周", week));
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        int U(int n) => LogicalToDeviceUnits(n);
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        bool dark = BackColor.GetBrightness() < .5f;
        using var bold = new Font(Font, FontStyle.Bold);
        using var value = new Font("Segoe UI", Width < U(850) ? 15 : 19, FontStyle.Bold);
        using var small = new Font(Font.FontFamily, 8.5f);
        for (int i = 0; i < groups.Count; i++)
        {
            var (label, a) = groups[i];
            int gap = U(12);
            int w = (Width - 2*gap)/3;
            var card = new Rectangle(i*(w+gap)+1, U(4), w-2, Height-U(9));
            var primary = i == 0;
            var ink = primary ? Color.White : Studio.Ink(dark);
            var soft = primary ? Color.FromArgb(226,208,170) : Studio.Muted(dark);
            var accent = primary ? Color.FromArgb(247,210,135) : Studio.Accent(dark);
            Studio.Box(g, card, primary ? Color.FromArgb(48,39,30) : Studio.Sheet(dark),
                primary ? Color.FromArgb(150,121,73) : Studio.Line(dark), U(3));
            card.Inflate(-U(15),0);
            if (card.Width < U(90)) continue;
            Rectangle At(int y,int h) => new(card.Left, card.Top+U(y), card.Width, U(h));
            int wins = a.Count(x => x.Win);
            double rate = wins / (double)Math.Max(1,a.Count);
            int streak = 0, best = 0;
            foreach (var game in a) { streak = game.Win ? streak+1 : 0; best = Math.Max(streak,best); }
            Studio.Write(g, $"{label}  ·  {a.Count} 场", bold, At(8,21), soft);
            if (card.Width > U(208)) Studio.Write(g, $"{a.Sum(x => x.Seconds)/3600d:0.#} 小时", small, At(8,21), soft,true);
            string percent = a.Count > 0 ? rate.ToString("P0") : "—";
            Studio.Write(g, percent, value, At(29,36), ink);
            if (card.Width > U(153))
                Studio.Write(g, $"{wins} 胜   {a.Count-wins} 负", bold, At(32,31), accent,true);
            var rail = At(68,4);
            using var bar = new SolidBrush(primary ? Color.FromArgb(105,87,59) : Studio.Line(dark));
            g.FillRectangle(bar, rail);
            using var success = new SolidBrush(accent);
            g.FillRectangle(success, rail.X, rail.Y, (float)(rail.Width*rate), rail.Height);
            string detail = a.Count == 0 ? "暂无对局" :
                $"连胜 {a.TakeWhile(x=>x.Win).Count()}    最高 {best}    MVP {a.Count(x=>x.Mvp)}";
            Studio.Write(g, detail, small, At(76,23), soft);
        }
    }
}

internal sealed class DeskTabs : TabControl
{
    private bool sizing;
    public DeskTabs()
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
            ControlStyles.ResizeRedraw, true);
        DrawMode = TabDrawMode.OwnerDrawFixed;
        SizeMode = TabSizeMode.Fixed;
    }
    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        // Setting ItemSize briefly resizes the native tab control by one pixel.
        // At a width boundary that re-enters this handler with a different result.
        if (!sizing && Width > 0)
        {
            int w = Math.Clamp((Width - LogicalToDeviceUnits(14))/7, LogicalToDeviceUnits(72), LogicalToDeviceUnits(114));
            var size = new Size(w, LogicalToDeviceUnits(39));
            if (size == ItemSize) return;
            sizing = true;
            try { ItemSize = size; }
            finally { sizing = false; }
        }
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        bool dark = ForeColor.GetBrightness() > .6;
        g.Clear(Studio.Background(dark));
        using var bold = new Font(Font, FontStyle.Bold);
        using var accent = new SolidBrush(Studio.Accent(dark));
        using var line = new Pen(Studio.Line(dark));
        g.DrawLine(line,0,ItemSize.Height+1,Width,ItemSize.Height+1);
        for (int i=0;i<TabPages.Count;i++)
        {
            var r = GetTabRect(i);
            bool active = i == SelectedIndex;
            TextRenderer.DrawText(g,TabPages[i].Text,active ? bold : Font,r,
                active ? Studio.Accent(dark) : Studio.Muted(dark),
                TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine);
            if (active)
            {
                int inset = LogicalToDeviceUnits(10);
                g.FillRectangle(accent,r.Left+inset,ItemSize.Height-1,r.Width-2*inset,LogicalToDeviceUnits(3));
                if (ShowFocusCues && Focused) ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(r,-3,-4));
            }
        }
    }
}

internal sealed class MetricGrid : ListView
{
    private readonly ImageList spacer = new();
    public MetricGrid()
    {
        DoubleBuffered = true;
        OwnerDraw = true;
        DrawColumnHeader += (_, e) =>
        {
            bool dark = BackColor.GetBrightness()<.5;
            using var bg = new SolidBrush(Studio.Background(dark));
            e.Graphics.FillRectangle(bg,e.Bounds);
            var r=e.Bounds;
            r.Inflate(-LogicalToDeviceUnits(10),0);
            if (r.Width > 0) Studio.Write(e.Graphics, e.Header?.Text ?? "", Font,r,Studio.Muted(dark));
        };
        DrawSubItem += (_, e) =>
        {
            if (e.Item == null || e.SubItem == null) return;
            bool dark = BackColor.GetBrightness() < .5;
            using var bg = new SolidBrush(e.Item.Selected ? Studio.Tint(dark) : BackColor);
            var r = e.Bounds;
            e.Graphics.FillRectangle(bg,r);
            using var pen = new Pen(Studio.Line(dark));
            e.Graphics.DrawLine(pen,r.Left,r.Bottom-1,r.Right,r.Bottom-1);
            var color = ForeColor;
            if (e.Item.Tag is Game game)
            {
                if (e.ColumnIndex == 4) color = game.Win ? (dark ? Color.FromArgb(103,205,195) : Color.Teal) : dark ? Color.LightSalmon : Color.FromArgb(182,69,66);
                if (e.ColumnIndex == 0)
                {
                    using var strip = new SolidBrush(game.Win ? (dark ? Color.FromArgb(103,205,195) : Color.Teal) : Color.FromArgb(222,117,105));
                    e.Graphics.FillRectangle(strip,r.Left,r.Y+7,LogicalToDeviceUnits(3),r.Height-14);
                }
            }
            r.Inflate(-LogicalToDeviceUnits(8),0);
            if (r.Width > 0) Studio.Write(e.Graphics,e.SubItem.Text,Font,r,color);
        };
    }
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        spacer.ImageSize = new Size(1,Math.Min(255,LogicalToDeviceUnits(39)));
        SmallImageList = spacer;
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing) { SmallImageList = null; spacer.Dispose(); }
        base.Dispose(disposing);
    }
}
