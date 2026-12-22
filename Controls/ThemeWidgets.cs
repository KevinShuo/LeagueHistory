namespace League.Controls;

internal sealed class ThemeCard : GroupBox
{
    public ThemeCard()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        bool dark = BackColor.GetBrightness() < .5f;
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? ThemeDrawing.Background(dark));
        int D(int x) => LogicalToDeviceUnits(x);
        ThemeDrawing.Box(g, ClientRectangle, BackColor, D(4), ThemeDrawing.Line(dark));
        using var separator = new Pen(ThemeDrawing.Line(dark));
        g.DrawLine(separator, D(20), D(46), Width-D(20), D(46));
        using var title = new Font(Font.FontFamily, Font.Size + 1, FontStyle.Bold);
        ThemeDrawing.Box(g, new Rectangle(D(21), D(19), D(3), D(15)),
            dark ? ThemeDrawing.Gold : ThemeDrawing.Bronze, D(1));
        TextRenderer.DrawText(g, Text, title, new Rectangle(D(33), D(10), Width-D(46), D(32)),
            ThemeDrawing.Title(dark), TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }
}

internal sealed class ThemeSearchField : Panel
{
    private readonly TextBox input;
    private int D(int n) => LogicalToDeviceUnits(n);
    public ThemeSearchField(TextBox input)
    {
        this.input = input;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        input.BorderStyle = BorderStyle.None;
        input.Enter += (_, _) => Invalidate();
        input.Leave += (_, _) => Invalidate();
        Controls.Add(input);
        var hint = new Label { AutoSize = false, TextAlign = ContentAlignment.MiddleLeft, Cursor = Cursors.IBeam,
            Text = input.PlaceholderText, TabStop = false };
        Controls.Add(hint);
        hint.BringToFront();
        void UpdateHint()
        {
            bool show = input.TextLength == 0 && !input.Focused;
            hint.Visible = show;
            input.Width = show ? 1 : Math.Max(1, Width-D(45));
            hint.ForeColor = ThemeDrawing.Hint(BackColor.GetBrightness() < .5f);
        }
        input.TextChanged += (_, _) => UpdateHint();
        input.GotFocus += (_, _) => UpdateHint();
        input.LostFocus += (_, _) => UpdateHint();
        void FitHint() => hint.SetBounds(D(35), input.Top, Math.Max(1,Width-D(45)), input.PreferredHeight);
        input.LocationChanged += (_, _) => FitHint();
        Resize += (_, _) => FitHint();
        FitHint();
        hint.MouseDown += (_, _) => input.Focus();
        BackColorChanged += (_, _) => UpdateHint();
        UpdateHint();
        Cursor = Cursors.IBeam;
        MouseDown += (_, _) => input.Focus();
    }

    protected override void OnLayout(LayoutEventArgs levent)
    {
        base.OnLayout(levent);
        if (input == null) return;
        input.SetBounds(D(35), (Height-input.PreferredHeight)/2, input.TextLength == 0 && !input.Focused ? 1 : Math.Max(1,Width-D(45)), input.PreferredHeight);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var dark = BackColor.GetBrightness() < .5f;
        e.Graphics.Clear(Parent?.BackColor ?? BackColor);
        var accent = dark ? ThemeDrawing.Gold : ThemeDrawing.Bronze;
        ThemeDrawing.Box(e.Graphics, ClientRectangle, BackColor, D(8), ContainsFocus ? accent : ThemeDrawing.Line(dark));
        ThemeDrawing.Icon(e.Graphics, 4, D(11), (Height-D(16))/2, D(16), ContainsFocus ? accent : ThemeDrawing.Hint(dark));
    }
}

internal sealed class ThemeNavButton(int icon) : Button
{
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal bool Active { get; set; }
    private bool hover;
    protected override void OnMouseEnter(EventArgs e) { hover = true; base.OnMouseEnter(e); Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { hover = false; base.OnMouseLeave(e); Invalidate(); }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        int D(int n) => LogicalToDeviceUnits(n);
        bool dark = BackColor.GetBrightness() < .5f;
        g.Clear(BackColor);
        if (Active || hover)
            ThemeDrawing.Box(g, ClientRectangle, Active ? ThemeDrawing.Selected(dark) : ThemeDrawing.Background(dark), D(3), Active ? ThemeDrawing.GoldLine(dark) : null);
        Color fg = Active ? dark ? ThemeDrawing.Gold : ThemeDrawing.Bronze : ThemeDrawing.Hint(dark);
        ThemeDrawing.Icon(g, icon, D(13), (Height-D(18))/2, D(18), fg);
        using var font = new Font(Font, Active ? FontStyle.Bold : FontStyle.Regular);
        TextRenderer.DrawText(g, Text, font, new Rectangle(D(43),0,Width-D(45),Height), fg,
            TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
        if (Focused && ShowFocusCues)
            ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle,-D(3),-D(3)));
    }
}

// Keep the original ComboBox as the single source of truth for config and reset events.
internal sealed class ThemeChoices : FlowLayoutPanel
{
    private readonly ComboBox source;
    private readonly List<Button> choices = new();

    internal static ThemeChoices Accents(ComboBox source, int dpi)
    {
        var row = new ThemeChoices(source, 74, 34, swatches: true);
        row.ResizeAccents(dpi);
        row.DpiChangedAfterParent += (_, _) => row.ResizeAccents(row.DeviceDpi);
        return row;
    }

    // Recompute from logical units so fractional-scale monitor changes never accumulate rounding.
    internal void ResizeAccents(int dpi)
    {
        int ScalePx(int n) => (n * dpi + 48) / 96;
        SuspendLayout();
        foreach (var button in choices)
        {
            button.Size = new Size(ScalePx(74), ScalePx(34));
            button.Margin = new Padding(0, 0, ScalePx(3), 0);
        }
        ResumeLayout(true);
    }

    public ThemeChoices(ComboBox source, int itemWidth, int itemHeight, bool swatches = false)
    {
        this.source = source;
        source.Visible = false;
        Controls.Add(source);
        WrapContents = false;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        for (int i=0; i<source.Items.Count; i++)
        {
            var index = i;
            Button choice = swatches ? new Swatch() : new Button();
            choice.Text = source.Items[i]?.ToString();
            choice.AutoSize = false;
            choice.Size = new Size(itemWidth, itemHeight);
            choice.Cursor = Cursors.Hand;
            choice.Margin = new Padding(0,0,2,0);
            choice.FlatStyle = FlatStyle.Flat;
            choice.AccessibleName = source.AccessibleName + " " + source.Items[i];
            choice.Click += (_, _) => source.SelectedIndex = index;
            Controls.Add(choice);
            choices.Add(choice);
        }
        source.SelectedIndexChanged += (_, _) => UpdateButtons();
        source.EnabledChanged += (_, _) => UpdateButtons();
        UpdateButtons();
    }

    internal void UpdateButtons()
    {
        bool dark = BackColor.GetBrightness() < .5f;
        var accent = dark ? ThemeDrawing.Gold : ThemeDrawing.Bronze;
        for (int i=0; i<choices.Count; i++)
        {
            var b = choices[i];
            b.Enabled = source.Enabled;
            bool active = i==source.SelectedIndex;
            b.AccessibleDescription = active ? "已选中" : "未选中";
            b.BackColor = active ? ThemeDrawing.Selected(dark) : ThemeDrawing.Background(dark);
            b.ForeColor = active ? accent : ThemeDrawing.Hint(dark);
            b.FlatAppearance.BorderColor = active ? accent : ThemeDrawing.Line(dark);
            b.FlatAppearance.MouseOverBackColor = ThemeDrawing.Selected(dark);
        }
    }

    private sealed class Swatch : Button
    {
        protected override void OnPaint(PaintEventArgs e)
        {
            var dark = BackColor.GetBrightness() < .5f;
            int D(int n) => LogicalToDeviceUnits(n);
            bool hover = Enabled && ClientRectangle.Contains(PointToClient(Cursor.Position));
            var g = e.Graphics;
            g.Clear(Parent?.BackColor ?? BackColor);
            ThemeDrawing.Box(g, ClientRectangle, hover ? FlatAppearance.MouseOverBackColor : BackColor,
                D(4), FlatAppearance.BorderColor);
            using var dot = new SolidBrush(ThemeDrawing.Accent(dark, Text));
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.FillEllipse(dot, D(9), (Height - D(10))/2, D(10), D(10));
            TextRenderer.DrawText(g, Text, Font, new Rectangle(D(20),0, Math.Max(1, Width-D(24)), Height),
                ForeColor, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
            if (Focused && ShowFocusCues)
                ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle, -D(3), -D(3)), ForeColor, BackColor);
        }
    }
}
