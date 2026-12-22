using League.Caching;
using League.Controls;

namespace League.ChampionSkin;

internal record Entry(Hero Hero, Outfit Skin, string Label, string Detail, string Badge);

internal sealed class Gallery : ScrollableControl
{
    private readonly PickerTheme theme;
    private readonly SkinBrowserImageCache cache;
    private List<Entry> rows = [];
    private readonly Font heading;
    private int selected = -1;
    private int columns = 1, width = 1, height = 1;
    internal event Action<Entry?>? Changed;
    internal Entry? Current => selected < 0 ? null : rows[selected];
    internal string Empty = "正在读取客户端库存…";

    internal Gallery(HttpClient http, PickerTheme theme)
    {
        this.theme = theme;
        cache = new(http, () => Invalidate());
        heading = new Font("Microsoft YaHei UI", 10, FontStyle.Bold);
        BackColor = theme.Surface;
        Dock = DockStyle.Fill;
        DoubleBuffered = AutoScroll = TabStop = true;
        SetStyle(ControlStyles.Selectable | ControlStyles.ResizeRedraw, true);
        Cursor = Cursors.Hand;
        Resize += (_, _) => LayoutCards();
        MouseDown += (_, e) =>
        {
            Focus();
            int index = (e.Y - AutoScrollPosition.Y) / height * columns + e.X / width;
            if (index >= 0 && index < rows.Count && e.X < width * columns) SelectCard(index);
        };
    }

    protected override bool IsInputKey(Keys keyData) => keyData is Keys.Left or Keys.Right or Keys.Down or Keys.Up ||
        base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (rows.Count == 0) return;
        int delta = e.KeyCode switch { Keys.Left => -1, Keys.Right => 1, Keys.Down => columns, Keys.Up => -columns, _ => 0 };
        if (delta == 0) return;
        SelectCard(Math.Clamp(selected + delta, 0, rows.Count - 1));
        e.Handled = true;
    }

    private void SelectCard(int index)
    {
        selected = index;
        int y = index / columns * height;
        if (index >= 0 && y < -AutoScrollPosition.Y) AutoScrollPosition = new(0, y);
        else if (index >= 0 && y + height > ClientSize.Height - AutoScrollPosition.Y)
            AutoScrollPosition = new(0, y + height - ClientSize.Height);
        Changed?.Invoke(Current);
        Invalidate();
    }

    internal void Render(List<Entry> items, bool preserve)
    {
        int? current = preserve ? Current?.Skin.Id : null;
        rows = items;
        selected = -1;
        LayoutCards();
        SelectCard(items.Count == 0 ? -1 : Math.Max(0, items.FindIndex(e => e.Skin.Id == current)));
    }

    private int D(int n) => LogicalToDeviceUnits(n);
    private void LayoutCards()
    {
        int available = Math.Max(1, Width - SystemInformation.VerticalScrollBarWidth - D(4));
        columns = Math.Clamp(available / D(246), 1, 6);
        width = available / columns;
        height = width * 9 / 16 + D(64);
        AutoScrollMinSize = new Size(0, (rows.Count + columns - 1) / columns * height);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g = e.Graphics;
        if (rows.Count == 0)
        {
            TextRenderer.DrawText(g, Empty, Font, ClientRectangle, theme.Secondary,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            return;
        }
        int first = -AutoScrollPosition.Y / height * columns;
        for (int i = first; i < rows.Count; i++)
        {
            int x = i % columns * width + D(6), y = i / columns * height + AutoScrollPosition.Y + D(6);
            if (y > ClientSize.Height) break;
            var item = rows[i];
            var box = new Rectangle(x, y, width - D(12), height - D(12));
            ThemeDrawing.Box(g, box, i == selected ? ThemeDrawing.Selected(theme.Night) : theme.Paper, D(4));
            var art = new Rectangle(x + 1, y + 1, box.Width - 2, box.Height - D(58));
            if (cache.Get(item.Skin) is { } image)
            {
                float scale = Math.Max(art.Width / (float)image.Width, art.Height / (float)image.Height);
                float w = art.Width / scale, h = art.Height / scale;
                g.DrawImage(image, art, (image.Width - w) / 2, (image.Height - h) / 2, w, h, GraphicsUnit.Pixel);
            }
            else TextRenderer.DrawText(g, item.Hero.Alias, heading, art, theme.Secondary,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            if (item.Badge.Length > 0)
            {
                var badge = new Rectangle(x + D(8), y + D(8), TextRenderer.MeasureText(item.Badge, Font).Width + D(14), D(24));
                ThemeDrawing.Box(g, badge, ThemeDrawing.Navy, D(3));
                TextRenderer.DrawText(g, item.Badge, Font, badge, ThemeDrawing.Gold,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
            const TextFormatFlags flags = TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix;
            TextRenderer.DrawText(g, item.Label, heading, new Rectangle(x+D(9), art.Bottom+D(3), box.Width-D(18), D(26)),
                i == selected ? theme.Gold : theme.Ink, flags);
            TextRenderer.DrawText(g, item.Detail, Font, new Rectangle(x+D(9), art.Bottom+D(28), box.Width-D(18), D(22)), theme.Secondary, flags);
            using var pen = new Pen(i == selected ? theme.Gold : ThemeDrawing.Line(theme.Night), i == selected ? D(2) : 1);
            g.DrawRectangle(pen, box);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { cache.Dispose(); heading.Dispose(); }
        base.Dispose(disposing);
    }
}
