namespace League.Insights;

internal sealed class TimelineSlider : Control
{
    private readonly bool dark;
    private int value;
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal int Maximum { get; init; }
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal int Value
    {
        get => value;
        set { this.value = Math.Clamp(value,0,Maximum); Invalidate(); }
    }
    internal event EventHandler? Scroll;

    internal TimelineSlider(bool night)
    {
        dark = night;
        DoubleBuffered = ResizeRedraw = TabStop = true;
        AccessibleRole = AccessibleRole.Slider;
        Cursor = Cursors.Hand;
    }

    private int Radius => LogicalToDeviceUnits(6);
    private void Seek(int seconds)
    {
        Value = seconds;
        AccessibleDescription = Timeline.Clock(Value);
        Scroll?.Invoke(this,EventArgs.Empty);
    }

    private void Drag(int x) => Seek((int)Math.Round((x-Radius)*(double)Maximum/Math.Max(1,Width-2*Radius)));
    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        Focus();
        Capture = true;
        Drag(e.X);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (Capture && e.Button == MouseButtons.Left) Drag(e.X);
    }
    protected override void OnMouseUp(MouseEventArgs e)
    {
        Capture = false;
        base.OnMouseUp(e);
    }
    protected override bool IsInputKey(Keys keys) =>
        keys is Keys.Left or Keys.Right or Keys.Home or Keys.End or Keys.PageUp or Keys.PageDown || base.IsInputKey(keys);
    protected override void OnKeyDown(KeyEventArgs e)
    {
        Seek(e.KeyCode switch
        {
            Keys.Left => Value-1, Keys.Right => Value+1, Keys.Home => 0, Keys.End => Maximum,
            Keys.PageUp => Value+10, Keys.PageDown => Value-10, _ => Value
        });
        base.OnKeyDown(e);
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        int r = Radius, y = Height/2, x = r + (Width-r*2)*Value/Math.Max(1,Maximum);
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using var track = new Pen(Studio.Line(dark),LogicalToDeviceUnits(3));
        g.DrawLine(track,r,y,Width-r,y);
        track.Color = Studio.Accent(dark);
        g.DrawLine(track,r,y,x,y);
        using var dot = new SolidBrush(track.Color);
        g.FillEllipse(dot,x-r,y-r,2*r,2*r);
        if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g,ClientRectangle);
    }
}
