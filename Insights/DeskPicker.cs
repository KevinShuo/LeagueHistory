using System.Drawing.Drawing2D;
using System.ComponentModel;
using System.Globalization;

namespace League.Insights;

// Native month selection and accessible menus with the same closed-state treatment.
internal sealed class DeskPicker : Button
{
    private bool hovered;
    private DateTime date;
    private int selected = -1;
    public readonly List<object> Items = [];
    public object? SelectedItem => selected >= 0 && selected < Items.Count ? Items[selected] : null;
    public event EventHandler? SelectionChangeCommitted;
    public event EventHandler? ValueChanged;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int SelectedIndex
    {
        get => selected;
        set { selected = value; Text = SelectedItem?.ToString() ?? "选择本地账号"; }
    }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public DateTime Value
    {
        get => date;
        set
        {
            if (date == value) return;
            date = value;
            Text = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            ValueChanged?.Invoke(this, EventArgs.Empty);
        }
    }
    public DeskPicker(int width)
    {
        Width = width;
        FlatStyle = FlatStyle.Flat;
        Cursor = Cursors.Hand;
    }
    protected override void OnMouseEnter(EventArgs e) { hovered = true; base.OnMouseEnter(e); Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { hovered = false; base.OnMouseLeave(e); Invalidate(); }
    protected override void OnClick(EventArgs e)
    {
        base.OnClick(e);
        var menu = new ContextMenuStrip { ShowImageMargin = false, BackColor = BackColor,
            ForeColor = ForeColor, Font = Font, MinimumSize = new Size(Width,0) };
        if (date == default)
        {
            if (Items.Count == 0) menu.Items.Add("连接游戏客户端后自动识别账号").Enabled = false;
            for (int i = 0; i < Items.Count; i++)
            {
                int index = i;
                menu.Items.Add(Items[i].ToString(), null, (_, _) =>
                {
                    if (index >= Items.Count || IsDisposed) return;
                    SelectedIndex = index;
                    SelectionChangeCommitted?.Invoke(this, EventArgs.Empty);
                });
            }
        }
        else
        {
            var calendar = new MonthCalendar { MaxSelectionCount = 1, ShowToday = true };
            calendar.SetDate(date);
            calendar.DateSelected += (_, args) => { Value = args.Start; menu.Close(); };
            menu.Items.Add(new ToolStripControlHost(calendar));
        }
        menu.Closed += (_, _) => { if (IsHandleCreated) BeginInvoke(menu.Dispose); else menu.Dispose(); };
        menu.Show(this,0,Height);
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        bool dark = BackColor.GetBrightness() < .5f;
        int D(int n) => LogicalToDeviceUnits(n);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var edge = hovered || Focused ? Studio.Accent(dark) : Studio.Line(dark);
        g.Clear(BackColor);
        using var pen = new Pen(edge);
        g.DrawRectangle(pen,0,0,Width-1,Height-1);
        Studio.Write(g,Text,Font,new Rectangle(D(10),0,Width-D(34),Height),Studio.Ink(dark));
        using var mark = new Pen(Studio.Accent(dark), D(1));
        int x = Width-D(15), y=Height/2;
        g.DrawLines(mark,new Point[] { new(x-D(4),y-D(2)),new(x,y+D(2)),new(x+D(4),y-D(2)) });
    }
}
