using League.Controls;
using System.Drawing.Drawing2D;

namespace League.Insights;

internal sealed class PortraitWindow : Form
{
    internal PortraitWindow(string name, Report report, Portrait sample, string related, bool dark)
    {
        Text = "联盟视界   ·   玩家画像";
        StartPosition = FormStartPosition.CenterParent;
        ShowInTaskbar = MinimizeBox = false;
        AutoScaleMode = AutoScaleMode.None;
        BackColor = Studio.Background(dark);
        ForeColor = Studio.Ink(dark);
        KeyPreview = AutoScroll = true;
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) Close(); };
        var chart = new Charts(name, report, sample, dark) { BackColor = BackColor };
        var body = new Font(Font.FontFamily, 10);
        Disposed += (_, _) => body.Dispose();
        var detail = new TextBox
        {
            ReadOnly = true, Multiline = true, ScrollBars = ScrollBars.Vertical, Font = body,
            BorderStyle = BorderStyle.None, ForeColor = ForeColor, BackColor = Studio.Sheet(dark),
            AccessibleName = "评分依据、常用英雄、分时段表现与相遇记录",
            Text = $"{report.Detail}\n\n{related}\n\n六维换算 · 采用本地参考尺度，超出区间按端点计分\n{string.Join("\n",
                sample.Axes.Select(x => $"{x.Name}   {x.Value}    {x.Count} 场    {x.Rule}"))}".ReplaceLineEndings("\r\n")
        };
        var note = new Button
        {
            Text = "查看相遇记录与私人备注", FlatStyle = FlatStyle.Flat, ForeColor = Studio.Accent(dark),
            DialogResult = DialogResult.OK, Cursor = Cursors.Hand, BackColor = Studio.Tint(dark)
        };
        note.FlatAppearance.BorderColor = Studio.Line(dark);
        Controls.AddRange([chart, detail, note]);

        int D(int n) => LogicalToDeviceUnits(n);
        void Arrange()
        {
            int w = Math.Max(D(880), ClientSize.Width) - D(36);
            int h = Math.Max(D(565), ClientSize.Height);
            chart.SetBounds(D(18), 0, w, D(380));
            detail.SetBounds(D(18), D(380), w, h - D(444));
            note.SetBounds(D(18), h - D(52), w, D(36));
        }
        void Fit()
        {
            var screen = Screen.FromControl(this).WorkingArea;
            ClientSize = new Size(Math.Min(D(976), screen.Width - D(30)), Math.Min(D(670), screen.Height - D(60)));
            Arrange();
        }
        Fit();
        Resize += (_, _) => { if (WindowState != FormWindowState.Minimized) { AutoScrollPosition = Point.Empty; Arrange(); } };
        DpiChanged += (_, _) => BeginInvoke(Fit);
        Shown += (_, _) => { ThemeDrawing.Caption(this, dark); note.Focus(); };
    }

    private sealed class Charts : Control
    {
        private readonly string name;
        private readonly Report report;
        private readonly Portrait sample;
        private readonly bool dark;
        private readonly ToolTip tip = new() { InitialDelay = 150, ReshowDelay = 80, AutoPopDelay = 10000 };
        private readonly List<(Rectangle Bounds, string Text)> hints = [];
        private int D(int n) => LogicalToDeviceUnits(n);
        private Color Gold => Studio.Accent(dark);
        private Color Ink => Studio.Ink(dark);
        private Color Muted => Studio.Muted(dark);
        private Color Win => dark ? Color.FromArgb(107, 217, 196) : Color.Teal;
        private Color Loss => dark ? Color.FromArgb(245, 148, 130) : Color.Firebrick;

        internal Charts(string player, Report report, Portrait sample, bool dark)
        {
            name = player;
            this.report = report;
            this.sample = sample;
            this.dark = dark;
            DoubleBuffered = ResizeRedraw = true;
            AccessibleRole = AccessibleRole.Chart;
            AccessibleName = $"{player}  {report.Score} 分  {report.Highlights}  {sample.Lane}  {sample.Count} 场。"
                + string.Join("。", sample.Axes.Select(a => $"{a.Name} {a.Score?.ToString() ?? "—"}  {a.Value}  {a.Count} 场"))
                + "。单场趋势 " + string.Join("。", sample.Trend.Select(PointDescription));
            MouseMove += (_, e) =>
            {
                var text = hints.FirstOrDefault(h => h.Bounds.Contains(e.Location)).Text ?? "";
                if (tip.GetToolTip(this) != text) tip.SetToolTip(this, text);
            };
            Disposed += (_, _) => tip.Dispose();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            hints.Clear();
            using var title = new Font(Font.FontFamily, 15, FontStyle.Bold);
            using var heading = new Font(Font.FontFamily, 11, FontStyle.Bold);
            using var bold = new Font(Font, FontStyle.Bold);
            void Line(string s, Font f, int x, int y, int w, int h, Color ink, bool right = false) =>
                Studio.Write(g, s, f, new Rectangle(x, D(y), w, D(h)), ink, right);
            int split = Width * 61 / 100;
            int right = split + D(12);
            int span = Width - right - D(1);
            Line(name, title, 0, 5, split - D(240), 44, Gold);
            Line($"综合  {report.Score} 分    ·    {report.Brief}", bold, split - D(238), 5, D(238), 44, Ink, true);
            Line(report.Hero, bold, right, 5, span, 44, Ink, true);
            var summary = report.Highlights.Length > 0 ? report.Highlights : "当前没有达到条件的特征标签";
            Line(summary, bold, 0, 46, Width, 28, report.Highlights.Length > 0 ? Gold : Muted);
            hints.Add((new Rectangle(0, D(46), Width, D(28)), summary));

            Studio.Box(g, new Rectangle(0, D(84), split, D(252)), Studio.Sheet(dark), Studio.Line(dark), D(4));
            Studio.Box(g, new Rectangle(right, D(84), span, D(252)), Studio.Sheet(dark), Studio.Line(dark), D(4));
            Line("六维能力", heading, D(14), 92, D(105), 28, Gold);
            Line($"{sample.Lane}   ·   {sample.Count} 场     /     单项不足 5 场留空", Font, D(120), 92,
                split - D(134), 28, Muted, true);
            Radar(g, split, bold);
            Line("单场表现趋势", heading, right + D(14), 92, D(115), 28, Gold);
            Line($"最近 {sample.Trend.Length} 场", Font, right + D(132), 92, span - D(146), 28, Muted, true);
            Trend(g, right, span, bold);
            Line("同模式表现与评分依据", heading, 0, 340, Width / 2, 36, Gold);
            Line("悬停查看指标尺度和单场数据", Font, Width / 2, 340, Width / 2, 36, Muted, true);
        }

        private void Radar(Graphics g, int width, Font bold)
        {
            int cx = D(120), cy = D(226), radius = D(73);
            PointF At(int i, double factor)
            {
                double angle = i * Math.PI / 3;
                return new((float)(cx + factor * radius * Math.Sin(angle)), (float)(cy - factor * radius * Math.Cos(angle)));
            }
            using var guide = new Pen(Color.FromArgb(85, Muted));
            using var stroke = new Pen(Gold, D(2)) { LineJoin = LineJoin.Round };
            using var fill = new SolidBrush(Color.FromArgb(55, Gold));
            using var marker = new SolidBrush(Gold);
            int[] indices = [0, 1, 2, 3, 4, 5];
            for (int level = 1; level <= 4; level++)
                g.DrawPolygon(guide, indices.Select(i => At(i, level * .25)).ToArray());
            var axes = sample.Axes;
            var dots = indices.Select(i => At(i, (axes[i].Score ?? 0) / 100d)).ToArray();
            if (axes.All(x => x.Score.HasValue)) g.FillPolygon(fill, dots);
            foreach (int i in indices)
            {
                var axis = axes[i];
                g.DrawLine(guide, new PointF(cx, cy), At(i, 1));
                if (axis.Score.HasValue)
                {
                    int next = (i + 1) % 6;
                    if (axes[next].Score.HasValue) g.DrawLine(stroke, dots[i], dots[next]);
                    g.FillEllipse(marker, dots[i].X - D(3), dots[i].Y - D(3), D(6), D(6));
                }
                var point = At(i, i is 0 or 3 ? 1.21 : 1.41);
                var label = new Rectangle((int)point.X - D(30), (int)point.Y - D(10), D(60), D(21));
                TextRenderer.DrawText(g, axis.Name, Font, label, axis.Score.HasValue ? Ink : Muted,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
                var row = new Rectangle(D(240), D(125 + 33 * i), width - D(254), D(31));
                var score = axis.Score?.ToString() ?? "—";
                Studio.Write(g, axis.Name, bold, row, Ink);
                Studio.Write(g, score, bold, row, Gold, true);
                var value = Rectangle.FromLTRB(row.Left + D(58), row.Top, row.Right - D(34), row.Bottom);
                Studio.Write(g, $"{axis.Value}  ·  {axis.Count} 场", Font, value, Muted);
                string text = $"{axis.Name}  {score}    {axis.Value}  ·  {axis.Count} 场\n{axis.Rule}";
                hints.Add((label, text));
                hints.Add((row, text));
            }
        }

        private static string PointDescription(PortraitPoint point)
        {
            var game = point.Game;
            return $"{game.At:MM/dd HH:mm}    {game.Hero}    {(game.Win ? "胜" : "负")}    {point.Score} 分\n" +
                $"{game.Kills} / {game.Deaths} / {game.Assists}    {game.Seconds / 60}:{game.Seconds % 60:00}";
        }

        private void Trend(Graphics g, int x, int width, Font bold)
        {
            var points = sample.Trend;
            var plot = new Rectangle(x + D(42), D(145), width - D(62), D(115));
            if (points.Length == 0)
            {
                Studio.Write(g, "暂无该模式和分路的对局", Font, plot, Muted);
                return;
            }
            int Y(int score) => plot.Bottom - score * plot.Height / 100;
            using var guide = new Pen(Studio.Line(dark));
            for (int n = 0; n <= 100; n += 25)
            {
                g.DrawLine(guide, plot.Left, Y(n), plot.Right, Y(n));
                Studio.Write(g, n.ToString(), Font, new Rectangle(x + D(6), Y(n) - D(10), D(28), D(20)), Muted, true);
            }
            using var line = new Pen(Gold, D(1)) { LineJoin = LineJoin.Round };
            var dots = points.Select((p, i) => new Point(points.Length == 1 ? plot.Left + plot.Width / 2 :
                plot.Left + i * plot.Width / (points.Length - 1), Y(p.Score))).ToArray();
            if (dots.Length > 1) g.DrawLines(line, dots);
            using var win = new SolidBrush(Win);
            using var loss = new SolidBrush(Loss);
            for (int i = 0; i < points.Length; ++i)
            {
                var dot = dots[i];
                g.FillEllipse(points[i].Game.Win ? win : loss, dot.X - D(4), dot.Y - D(4), D(8), D(8));
                hints.Add((new Rectangle(dot.X - D(7), dot.Y - D(10), D(14), D(20)), PointDescription(points[i])));
            }
            var dates = new Rectangle(plot.Left - D(14), D(268), plot.Width + D(24), D(22));
            Studio.Write(g, points[0].Game.At.ToString("MM/dd"), Font, dates, Muted);
            if (points.Length > 1) Studio.Write(g, points[^1].Game.At.ToString("MM/dd") + "  最新", Font, dates, Muted, true);
            int wins = points.Count(p => p.Game.Win);
            var summary = new Rectangle(x + D(16), D(294), width - D(32), D(30));
            Studio.Write(g, $"{wins} 胜", bold, summary, Win);
            summary.X += D(55);
            summary.Width -= D(55);
            Studio.Write(g, $"{points.Length - wins} 负", bold, summary, Loss);
            Studio.Write(g, $"均值 {points.Average(p => p.Score):F1} 分", bold, summary, Ink, true);
        }
    }
}
