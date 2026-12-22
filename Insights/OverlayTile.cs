using League.Controls;

namespace League.Insights;

internal sealed class OverlayTile : Form
{
    private bool pass = true;
    private List<BattleRow> content = [];
    private OverlayPart? part;
    private Action<Rectangle,Point,bool>? move;
    private Action? hideAll;
    private Rectangle start;
    private Point anchor;
    private bool resizing;

    internal OverlayTile()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = DoubleBuffered = true;
        StartPosition = FormStartPosition.Manual;
        AutoScaleMode = AutoScaleMode.None;
        SetStyle(ControlStyles.ResizeRedraw,true);
    }

    protected override bool ShowWithoutActivation => true;
    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            const int noActivate = 0x08000000, toolWindow = 0x80, layered = 0x80000, transparent = 0x20;
            cp.ExStyle |= noActivate | toolWindow | layered | (pass ? transparent : 0);
            return cp;
        }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x21) { m.Result = 3; return; }
        base.WndProc(ref m);
    }

    internal void Display(OverlayPart value, List<BattleRow> rows, bool through, Action close,
        Action<Rectangle,Point,bool>? drag)
    {
        bool unchanged = Visible && pass == through && part == value && content.Count == rows.Count &&
            content.Zip(rows).All(pair => pair.First.Text == pair.Second.Text && pair.First.Color == pair.Second.Color &&
                pair.First.Subtext == pair.Second.Subtext && pair.First.Heading == pair.Second.Heading);
        if (pass != through)
        {
            pass = through;
            if (IsHandleCreated) RecreateHandle();
        }
        part = value;
        move = drag;
        hideAll = close;
        content = rows;
        if (unchanged) return;
        BackColor = Color.FromArgb(unchecked((int)0xff000000) | value.Background);
        Opacity = Math.Min(.999,value.Alpha / 100d);
        Bounds = value.Rect;
        if (!Visible) Show();
        Invalidate();
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible) return;
        content = [];
        move = null;
        hideAll = null;
    }

    private Rectangle Grip => new(Width - LogicalToDeviceUnits(25), Height - LogicalToDeviceUnits(25),
        LogicalToDeviceUnits(25),LogicalToDeviceUnits(25));

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (part == null || content.Count == 0) return;
        var g = e.Graphics;
        int h = Height / content.Count;
        bool light = BackColor.GetBrightness() > .57;
        using var tint = new SolidBrush(Color.FromArgb(20,light ? Color.Black : Color.White));
        bool hasDetails = content.Any(r => r.Subtext.Length > 0);
        int size = Math.Clamp(hasDetails ? h / 3 : h * 2 / 3,10,part.FontSize);
        using var font = new Font(part.Typeface,size,GraphicsUnit.Pixel);
        using var sub = new Font(part.Typeface, Math.Max(10,size - 2),GraphicsUnit.Pixel);
        const TextFormatFlags flags = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix |
            TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter;
        for (int i = 0; i < content.Count; i++)
        {
            var row = content[i];
            var area = new Rectangle(0,i*h,Width,h);
            if (row.Heading || i % 2 == 0) g.FillRectangle(tint,area);
            area.Inflate(-10,0);
            bool second = row.Subtext.Length > 0 && h >= font.Height + sub.Height;
            var rect = area with { Height = second ? h - sub.Height : h };
            var color = light ? row.Heading ? ThemeDrawing.Bronze : ThemeDrawing.Navy : row.Color;
            TextRenderer.DrawText(g,row.Text,font,rect,color,
                row.Heading && h >= font.Height*2 ? (flags & ~TextFormatFlags.SingleLine) | TextFormatFlags.WordBreak : flags);
            if (second)
                TextRenderer.DrawText(g,row.Subtext,sub,area with { Y = rect.Bottom, Height = sub.Height },
                    light ? ThemeDrawing.Bronze : ThemeDrawing.Gold,flags);
        }
        using var pen = new Pen(move == null ? ThemeDrawing.GoldLine(!light) : ThemeDrawing.Gold);
        g.DrawRectangle(pen,0,0,Width-1,Height-1);
        if (move != null)
            for (int n = 6; n <= Grip.Width; n += 5) g.DrawLine(pen,Width-n,Height-3,Width-3,Height-n);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (move == null || e.Button != MouseButtons.Left) return;
        start = Bounds;
        anchor = MousePosition;
        resizing = Grip.Contains(e.Location);
        Capture = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (move == null) return;
        Cursor = Grip.Contains(e.Location) ? Cursors.SizeNWSE : Cursors.SizeAll;
        if (Capture && e.Button == MouseButtons.Left)
            move(start,new Point(MousePosition.X - anchor.X,MousePosition.Y - anchor.Y),resizing);
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (pass || move != null || e.Button != MouseButtons.Left || content.Count == 0 || !ClientRectangle.Contains(e.Location)) return;
        int height = Height / content.Count;
        if (height > 0 && content.ElementAtOrDefault(e.Y / height)?.Click is { } click)
        {
            hideAll?.Invoke();
            click();
        }
    }
}
