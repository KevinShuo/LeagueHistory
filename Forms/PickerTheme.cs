using League.Controls;
using League.Models;

namespace League;

internal sealed class PickerTheme
{
    internal bool Night { get; }
    internal Color Paper => ThemeDrawing.Card(Night);
    internal Color Surface => ThemeDrawing.Background(Night);
    internal Color Ink => ThemeDrawing.Text(Night);
    internal Color Secondary => ThemeDrawing.Hint(Night);
    internal Color Gold => Night ? ThemeDrawing.Gold : ThemeDrawing.Bronze;

    public PickerTheme(LeagueConfig config)
    {
        Night = config.Theme switch { "浅色" => false, "系统" => FormMain.SystemDark(), _ => true };
    }

    public void Buttons(IEnumerable<Button> buttons, Button? active)
    {
        foreach (var b in buttons)
        {
            b.UseVisualStyleBackColor = false;
            b.Cursor = Cursors.Hand;
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderColor = b == active ? Gold : ThemeDrawing.Line(Night);
            b.FlatAppearance.MouseOverBackColor = ThemeDrawing.Selected(Night);
            b.FlatAppearance.MouseDownBackColor = ThemeDrawing.GoldLine(Night);
            b.BackColor = b == active ? ThemeDrawing.Selected(Night) : Paper;
            b.ForeColor = b == active ? Gold : Ink;
        }
    }

    public Panel Header(Form form, string title, TextBox search, Button[] buttons)
    {
        form.HandleCreated += (_, _) => ThemeDrawing.Caption(form, Night);
        form.BackColor = Surface;
        form.ForeColor = Ink;
        form.StartPosition = FormStartPosition.CenterParent;
        int D(int n) => form.LogicalToDeviceUnits(n);
        form.MinimumSize = new Size(D(805), D(460));
        var top = new Panel { Dock = DockStyle.Top, BackColor = Paper, Height = D(75) };
        var heading = new Label { Text = title, Font = new Font(form.Font.FontFamily, 15, FontStyle.Bold),
            ForeColor = ThemeDrawing.Title(Night), AutoSize = true };
        heading.Disposed += (_, _) => heading.Font.Dispose();
        top.Controls.Add(heading);
        search.BackColor = Surface;
        search.ForeColor = Ink;
        var field = new ThemeSearchField(search) { BackColor = Surface };
        top.Controls.Add(field);
        Buttons(buttons, buttons[0]);
        top.Controls.AddRange(buttons);
        form.Controls.Add(top);
        void Arrange()
        {
            heading.Location = new Point(D(22), (D(72)-heading.Height)/2);
            int left = heading.Right+D(24);
            int width = Math.Clamp(top.Width-left-D(25+buttons.Length*63), D(185), D(320));
            field.SetBounds(left,D(19),width,D(34));
            int x = field.Right + D(20);
            foreach (var b in buttons)
            {
                b.SetBounds(x,D(19),D(57),D(34));
                x += D(61);
            }
            top.Invalidate();
        }
        top.Resize += (_, _) => Arrange();
        top.Paint += (_, e) =>
        {
            using var rule = new Pen(ThemeDrawing.GoldLine(Night));
            e.Graphics.DrawLine(rule,0,top.Height-1,top.Width,top.Height-1);
        };
        Arrange();
        return top;
    }

    public void List(ListView list, ImageList size)
    {
        list.BorderStyle = BorderStyle.None;
        list.GridLines = false;
        list.HideSelection = false;
        list.OwnerDraw = true;
        list.BackColor = Paper;
        list.ForeColor = Ink;
        list.SmallImageList = size;
        list.DrawItem += (_, e) => e.DrawDefault = false;
        list.DrawColumnHeader += (_, e) =>
        {
            using var brush = new SolidBrush(ThemeDrawing.Selected(Night));
            e.Graphics.FillRectangle(brush,e.Bounds);
            Cell(e.Graphics,e.Bounds,e.Header?.Text,Gold);
        };
        list.DrawSubItem += (_, e) =>
        {
            if (e.Item == null || e.SubItem == null) return;
            var fill = e.Item.Selected ? ThemeDrawing.Selected(Night) : e.ItemIndex % 2 == 0 ? Paper :
                Night ? Color.FromArgb(18,32,46) : Color.FromArgb(250,249,245);
            using var brush = new SolidBrush(fill);
            e.Graphics.FillRectangle(brush,e.Bounds);
            var fg = e.Item.Selected ? Gold : e.ColumnIndex == 1 ? Ink : Secondary;
            Cell(e.Graphics,e.Bounds,e.SubItem.Text,fg);
            if (e.ColumnIndex == 0 && e.Item.Selected)
            {
                using var indicator = new SolidBrush(Gold);
                e.Graphics.FillRectangle(indicator, e.Bounds.X, e.Bounds.Y, list.LogicalToDeviceUnits(3), e.Bounds.Height);
            }
        };

        void Cell(Graphics g, Rectangle rect, string? text, Color color)
        {
            rect.Inflate(-list.LogicalToDeviceUnits(6),0);
            TextRenderer.DrawText(g,text,list.Font,rect,color,TextFormatFlags.VerticalCenter |
                TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        }
        void Widths()
        {
            int width = list.ClientSize.Width - 2;
            if (width <= 0 || list.Columns.Count != 5) return;
            int[] proportions = [10,21,23,24,22];
            for (int i = 0; i<proportions.Length; i++)
                list.Columns[i].Width = width * proportions[i] / 100;
        }
        list.Resize += (_, _) => Widths();
        Widths();
    }
}
