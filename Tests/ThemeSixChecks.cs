using League.Controls;
using Media = System.Windows.Media;

namespace League.Tests;

internal static class ThemeSixChecks
{
    private static void Check(bool pass, string name)
    {
        if (!pass) throw new InvalidOperationException(name);
        Console.WriteLine("PASS " + name);
    }

    internal static void Run()
    {
        var previous = ThemeDrawing.Palette;
        try
        {
            string[] names = ["鎏金","青玉","冰蓝","丁香","蔷薇","松绿"];
            Check(ThemeDrawing.Palettes.SequenceEqual(names), "appearance selector includes the six themes in order");
            ThemeDrawing.Palette = "旧配置";
            Check(ThemeDrawing.Palette == "鎏金", "unknown palette restores default");
            var view = new System.Windows.Controls.Border();
            view.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty,"AccentBrush");
            foreach (bool dark in new[] { false, true })
            {
                var accents = new HashSet<Color>();
                var selections = new HashSet<Color>();
                foreach (string name in names)
                {
                    ThemeDrawing.Palette = name;
                    var accent = dark ? ThemeDrawing.Gold : ThemeDrawing.Bronze;
                    accents.Add(accent);
                    selections.Add(ThemeDrawing.Selected(dark));
                    Check(Contrast(accent, ThemeDrawing.Selected(dark)) >= 4.5 &&
                        Contrast(accent, ThemeDrawing.Card(dark)) >= 4.5 &&
                        Contrast(ThemeDrawing.ActionFill(dark, true), dark ? ThemeDrawing.Navy : Color.White) >= 4.5 &&
                        Contrast(ThemeDrawing.Title(dark), ThemeDrawing.Card(dark)) >= 4.5,
                        $"readable theme {name}, dark={dark}");
                    ThemeDrawing.ApplyResources(view, dark);
                    var brush = (Media.SolidColorBrush)view.Background;
                    ThemeDrawing.ApplyResources(view, dark);
                    Check(brush.IsFrozen && ReferenceEquals(brush, view.Resources["Gold"]) &&
                        ReferenceEquals(view.Resources["Ink"], view.Resources["Text"]) &&
                        ReferenceEquals(view.Resources["CanvasBrush"], view.Resources["Base"]) &&
                        brush.Color == Media.Color.FromRgb(accent.R, accent.G, accent.B),
                        $"WinForms and WPF dynamic palette {name}, dark={dark}");
                }
                Check(accents.Count == names.Length && selections.Count == names.Length, "six distinct accents and selected surfaces");
            }
            CheckSwatches();
        }
        finally { ThemeDrawing.Palette = previous; }
    }

    private static void CheckSwatches()
    {
        using var panel = new Panel();
        var source = new ComboBox { AccessibleName = "强调色" };
        source.Items.AddRange(ThemeDrawing.Palettes);
        source.SelectedIndex = 0;
        using var row = ThemeChoices.Accents(source, 96);
        panel.Controls.Add(row);
        var buttons = row.Controls.OfType<Button>().ToArray();
        buttons.Last().PerformClick();
        Check(source.Text == "松绿" && buttons.Last().AccessibleDescription == "已选中", "last swatch updates the saved combo selection");
        var origin = buttons.Select(b => b.Bounds).ToArray();
        foreach (int dpi in new[] { 120, 144, 168, 192, 144, 96 })
        {
            row.ResizeAccents(dpi);
            Check(buttons.All(b => b.Top == buttons[0].Top && b.Height >= 33*dpi/96) &&
                buttons.Zip(buttons.Skip(1)).All(pair => pair.First.Right < pair.Second.Left) &&
                buttons[^1].Right <= 470 * dpi / 96 && source.SelectedIndex == 5, $"swatches fit the settings card at {dpi} DPI");
        }
        Check(origin.SequenceEqual(buttons.Select(b => b.Bounds)), "mixed-DPI transitions do not accumulate rounding");
        row.ResizeAccents(panel.DeviceDpi);
        foreach (bool dark in new[] { false, true })
        {
            ThemeDrawing.Palette = source.Text;
            row.BackColor = panel.BackColor = ThemeDrawing.Card(dark);
            row.UpdateButtons();
            Check(buttons[^1].BackColor == ThemeDrawing.Selected(dark) &&
                buttons[^1].ForeColor == ThemeDrawing.Accent(dark), "selected swatch follows active light/dark palette");
            panel.ClientSize = row.Size;
            DevelopmentChecks.Capture(panel, dark ? "themes-dark" : "themes-light");
        }
    }

    private static double Contrast(Color first, Color second)
    {
        static double Linear(double n) => n <= .04045 ? n / 12.92 : Math.Pow((n + .055) / 1.055, 2.4);
        static double Light(Color c) => .2126 * Linear(c.R/255d) + .7152 * Linear(c.G/255d) + .0722 * Linear(c.B/255d);
        double a = Light(first), b = Light(second);
        return (Math.Max(a,b) + .05) / (Math.Min(a,b) + .05);
    }
}
