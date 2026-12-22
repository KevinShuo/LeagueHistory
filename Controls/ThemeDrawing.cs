using System.Drawing.Drawing2D;
using Media = System.Windows.Media;

namespace League.Controls;

// Coordinates are logical 24×24 units. Use the same stroke at every monitor scale.
internal static class ThemeDrawing
{
    internal static Color Navy => Color.FromArgb(7, 13, 19);
    private static readonly Dictionary<string, (Color Light, Color Dark)> Colors = new()
    {
        ["鎏金"] = (Color.FromArgb(134, 93, 32), Color.FromArgb(215, 182, 117)),
        ["青玉"] = (Color.FromArgb(13, 107, 106), Color.FromArgb(110, 217, 193)),
        ["冰蓝"] = (Color.FromArgb(51, 87, 154), Color.FromArgb(150, 195, 255)),
        ["丁香"] = (Color.FromArgb(108, 65, 157), Color.FromArgb(205, 173, 255)),
        ["蔷薇"] = (Color.FromArgb(153, 48, 85), Color.FromArgb(254, 163, 194)),
        ["松绿"] = (Color.FromArgb(42, 102, 51), Color.FromArgb(151, 218, 142))
    };
    internal static string[] Palettes => Colors.Keys.ToArray();
    private static string palette = "鎏金";
    internal static string Palette
    {
        get => palette;
        set => palette = value != null && Colors.ContainsKey(value) ? value : "鎏金";
    }
    internal static Color Accent(bool dark, string? name = null)
    {
        var pair = Colors.GetValueOrDefault(name ?? palette, Colors["鎏金"]);
        return dark ? pair.Dark : pair.Light;
    }
    internal static Color Bronze => Accent(false);
    internal static Color Gold => Accent(true);
    private static Color Mix(Color background, Color foreground, int percent)
    {
        int Blend(int a, int b) => (a * (100 - percent) + b * percent + 50) / 100;
        return Color.FromArgb(Blend(background.R, foreground.R), Blend(background.G, foreground.G),
            Blend(background.B, foreground.B));
    }
    internal static Color Background(bool dark) => dark ? Color.FromArgb(9,15,24) : Color.FromArgb(245,244,241);
    internal static Color Card(bool dark) => dark ? Color.FromArgb(16,28,41) : Color.White;
    internal static Color Text(bool dark) => dark ? Color.FromArgb(232,229,219) : Color.FromArgb(29,43,61);
    internal static Color Hint(bool dark) => dark ? Color.FromArgb(162,172,184) : Color.FromArgb(84,104,130);
    internal static Color Line(bool dark) => dark ? Color.FromArgb(49,65,81) : Color.FromArgb(225,219,207);
    internal static Color Selected(bool dark) => palette == "鎏金"
        ? dark ? Color.FromArgb(52,46,34) : Color.FromArgb(248,239,219)
        : Mix(Card(dark), Accent(dark), dark ? 13 : 9);
    internal static Color Title(bool dark) => palette == "鎏金"
        ? dark ? Color.FromArgb(242,223,177) : Color.FromArgb(64,48,26)
        : Mix(Text(dark), Accent(dark), 48);
    internal static Color GoldLine(bool dark) => palette == "鎏金"
        ? dark ? Color.FromArgb(66,56,38) : Color.FromArgb(218,201,169)
        : Mix(Card(dark), Accent(dark), 28);
    internal static Color ActionFill(bool dark, bool hover) =>
        hover ? Mix(Accent(dark), dark ? Color.White : Color.Black, 12) : Accent(dark);

    // WPF pages keep their existing DynamicResource keys and share the WinForms palette.
    internal static void ApplyResources(System.Windows.FrameworkElement view, bool dark)
    {
        void Set(Color color, params ReadOnlySpan<string> keys)
        {
            var rgb = Media.Color.FromRgb(color.R, color.G, color.B);
            var brush = view.Resources[keys[0]] as Media.SolidColorBrush;
            if (brush is not { IsFrozen: true } || brush.Color != rgb)
            {
                brush = new Media.SolidColorBrush(rgb);
                brush.Freeze();
            }
            foreach (string key in keys)
                if (!ReferenceEquals(view.Resources[key], brush)) view.Resources[key] = brush;
        }
        Set(Background(dark), "Base", "CanvasBrush");
        Set(Card(dark), "Surface", "TileBrush");
        Set(Hint(dark), "Muted", "DimBrush", "HintBrush");
        Set(Accent(dark), "Gold", "AccentBrush");
        Set(Text(dark), "Ink", "InkBrush", "Text");
        Set(Line(dark), "Line", "LineBrush");
        Set(Selected(dark), "Tint");
    }

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    public static void Caption(Form form, bool dark)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10,0,19041)) return;
        int enabled = dark ? 1 : 0;
        _ = DwmSetWindowAttribute(form.Handle, 20, ref enabled, sizeof(int));
        if (!OperatingSystem.IsWindowsVersionAtLeast(10,0,22000)) return;
        int bg = ColorTranslator.ToWin32(dark ? Navy : Card(false));
        int fg = ColorTranslator.ToWin32(Title(dark));
        _ = DwmSetWindowAttribute(form.Handle, 35, ref bg, sizeof(int));
        _ = DwmSetWindowAttribute(form.Handle, 36, ref fg, sizeof(int));
    }

    internal static void Box(Graphics g, Rectangle bounds, Color fill, int radius, Color? stroke = null)
    {
        if (bounds.Height < 2 || bounds.Width < 2) return;
        int d = Math.Clamp(Math.Min(radius, 4) * 2, 1, Math.Min(bounds.Width,bounds.Height) - 1);
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = new GraphicsPath();
        path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
        path.AddArc(bounds.Right-d-1, bounds.Y, d, d, 270, 90);
        path.AddArc(bounds.Right-d-1, bounds.Bottom-d-1, d, d, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom-d-1, d, d, 90, 90);
        path.CloseFigure();
        using var b = new SolidBrush(fill);
        g.FillPath(b, path);
        if (stroke is Color edge)
        {
            using var pen = new Pen(edge);
            g.DrawPath(pen, path);
        }
        g.Restore(state);
    }

    internal static void Icon(Graphics g, int id, int x, int y, int size, Color color)
    {
        var state = g.Save();
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TranslateTransform(x, y);
        g.ScaleTransform(size / 24f, size / 24f);
        using var pen = new Pen(color, 1.8f) { StartCap=LineCap.Round, EndCap=LineCap.Round, LineJoin=LineJoin.Round };
        void Lines(params Point[] p) => g.DrawLines(pen,p);
        switch (id)
        {
            case 0: // History
                g.DrawArc(pen,3,3,18,18,218,283);
                Lines(new(2,4),new(2,10),new(8,10));
                Lines(new(12,7),new(12,12),new(16,14));
                break;
            case 1: // Crossed blades
                Lines(new(9,13),new(3,7),new(3,3),new(7,3),new(17,13));
                Lines(new(14,7),new(18,3),new(21,3),new(21,7),new(17,11));
                Lines(new(5,14),new(10,19)); Lines(new(3,21),new(12,12));
                Lines(new(14,19),new(19,14)); Lines(new(13,13),new(21,21));
                break;
            case 2: // Sliders
                foreach (var (cy,cx) in new[]{(5,8),(12,16),(19,10)})
                {
                    g.DrawLine(pen,2,cy,cx-3,cy);
                    g.DrawLine(pen,cx+3,cy,22,cy);
                    g.DrawEllipse(pen,cx-2.5f,cy-2.5f,5,5);
                }
                break;
            case 3:
                Lines(new(3,3),new(3,21),new(22,21));
                g.DrawLine(pen,8,16,8,11);
                g.DrawLine(pen,14,16,14,5);
                g.DrawLine(pen,20,16,20,8);
                break;
            case 4:
                g.DrawEllipse(pen,3,3,13.5f,13.5f);
                g.DrawLine(pen,15,15,21,21);
                break;
            case 5:
                g.DrawRectangle(pen,3,4,18,16);
                g.DrawEllipse(pen,6,8,4,4);
                Lines(new(5,16),new(8,14),new(11,16));
                g.DrawLine(pen,15,10,18,10);
                g.DrawLine(pen,15,14,18,14);
                break;
            case 6:
                Lines(new(14,2),new(4,14),new(11,14),new(10,22),new(20,10),new(13,10),new(14,2));
                break;
            case 7:
                Lines(new(3,5),new(12,2),new(21,5),new(20,15),new(12,22),new(4,15),new(3,5));
                Lines(new(8,10),new(12,15),new(16,10));
                break;
            case 8:
                Lines(new(3,4),new(21,4),new(21,17),new(10,17),new(4,21),new(4,17),new(3,17),new(3,4));
                g.DrawLine(pen,7,9,17,9); g.DrawLine(pen,7,13,13,13);
                break;
            case 9:
                Lines(new(10,3),new(12,9),new(18,12),new(12,14),new(10,21),new(8,14),new(2,12),new(8,9),new(10,3));
                g.DrawLine(pen,19,2,19,8); g.DrawLine(pen,16,5,22,5);
                break;
            case 11:
                Lines(new(2,11),new(12,2),new(22,11));
                Lines(new(5,9),new(5,21),new(10,21),new(10,15),new(14,15),new(14,21),new(19,21),new(19,9));
                break;
            case 12:
                g.DrawEllipse(pen,3,3,18,18);
                Lines(new(10,8),new(16,12),new(10,16),new(10,8));
                break;
            case 13:
                g.DrawEllipse(pen,3,3,18,18);
                g.DrawLine(pen,12,11,12,17); g.DrawLine(pen,12,7,12,7.5f);
                break;
            case 14:
                Lines(new(3,19),new(10,12),new(14,15),new(21,5));
                Lines(new(14,5),new(21,5),new(21,12));
                break;
            case 10:
                g.DrawArc(pen,7,2,10,13,180,180);
                g.DrawRectangle(pen,4,9,16,12); g.DrawLine(pen,12,14,12,17);
                break;
        }
        g.Restore(state);
    }
}
