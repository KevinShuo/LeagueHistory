namespace League.Controls;

// The workspace owns the accessible navigation buttons. Keep the original page indexes
// for game-flow events and use the entire tab area for page content.
public class ImageTabControl : TabControl
{
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal bool NightMode { get; set; }
    public override Rectangle DisplayRectangle => ClientRectangle;

    public ImageTabControl()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
    }

    protected override void OnPaint(PaintEventArgs e) => e.Graphics.Clear(ThemeDrawing.Background(NightMode));
}

internal sealed class RailButton(int icon, string caption) : Button
{
    private bool active;
    internal void SelectRoute(bool selected)
    {
        if (active == selected) return;
        active = selected;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        int D(int v) => LogicalToDeviceUnits(v);
        var g = e.Graphics;
        g.Clear(ThemeDrawing.Navy);
        var hot = ClientRectangle.Contains(PointToClient(Cursor.Position));
        var color = active ? ThemeDrawing.Gold : hot ? Color.White : Color.FromArgb(171,188,201);
        var rect = Rectangle.Inflate(ClientRectangle,-D(7),-D(2));
        if (active || hot) ThemeDrawing.Box(g,rect,active ? Color.FromArgb(47,41,31) : Color.FromArgb(23,34,48),4);
        if (active) ThemeDrawing.Box(g,new(0,Height/4,D(3),Height/2),ThemeDrawing.Gold,1);
        ThemeDrawing.Icon(g,icon,D(19),(Height-D(18))/2,D(18),color);
        if (Width > D(90)) TextRenderer.DrawText(g,caption,Font,new Rectangle(D(48),0,Width-D(50),Height),color,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
        if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g,rect);
    }
}
