using System.Drawing.Drawing2D;

namespace League.Insights;

/// <summary>按本地日期聚合，空白日期保持断线。分路和时段使用整个筛选范围。</summary>
internal sealed class Trends : Control
{
    private static readonly string[] Lanes = ["上路", "打野", "中路", "下路", "辅助"];
    private readonly ToolTip _tip = new() { InitialDelay = 120, ReshowDelay = 80 };
    private readonly List<(Rectangle Area, string Detail)> _tips = [];
    private Dictionary<DateTime, Sample> _daily = [];
    private Dictionary<string, Sample> _roles = [];
    private Dictionary<int, Sample> _hours = [];
    private List<RankPoint> _ranks = [];
    private DateTime _end = DateTime.Today;
    private int _days = 30;
    private Rectangle _switch;
    private string? _lastTip;

    private readonly record struct Sample(int Count, int Wins)
    {
        public double Rate => Count == 0 ? 0 : (double)Wins / Count;
        public string Label => Count == 0 ? "无样本" : $"{Wins} 胜 {Count - Wins} 负 · {Rate:P0}";
        public string Percent => Count == 0 ? "—" : Rate.ToString("P0");
    }

    public Trends()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        TabStop = true;
        AccessibleName = "胜率与胜点趋势、分路胜率、开局时段。按空格切换近 7 天或 30 天。";
    }

    internal void UpdateData(List<Game> games, List<RankPoint> ranks, DateTime end)
    {
        _end = end.Date;
        var valid = games.Where(g => g.At.Date <= _end).ToArray();
        Dictionary<TKey, Sample> Summarize<TKey>(Func<Game, TKey> key) where TKey : notnull =>
            valid.GroupBy(key).ToDictionary(g => g.Key, g => new Sample(g.Count(), g.Count(x => x.Win)));
        _daily = Summarize(g => g.At.Date);
        _roles = Summarize(g => g.Role);
        _hours = Summarize(g => g.At.Hour);
        _ranks = ranks.Where(p => p.At.Date <= _end && p.Queue is 420 or 440)
            .GroupBy(p => (p.Queue, p.At.Date)).Select(group => group.OrderBy(p => p.At).Last())
            .OrderBy(p => p.At).ToList();
        _lastTip = null;
        _tip.SetToolTip(this, null);
        Invalidate();
    }

    private bool Dark => BackColor.GetBrightness() < .5f;
    private Color Canvas => Dark ? Color.FromArgb(9, 15, 24) : Color.FromArgb(246, 244, 238);
    private Color Paper => Dark ? Color.FromArgb(16, 28, 41) : Color.White;
    private Color Ink => Dark ? Color.FromArgb(242, 223, 177) : Color.FromArgb(25, 42, 62);
    private Color Muted => Dark ? Color.FromArgb(162, 172, 184) : Color.FromArgb(92, 111, 134);
    private Color Rule => Dark ? Color.FromArgb(66, 56, 38) : Color.FromArgb(228, 235, 242);
    private Color Gold => Dark ? Color.FromArgb(215, 182, 117) : Color.FromArgb(134, 93, 32);
    private Color Blue => Dark ? Color.FromArgb(132, 175, 255) : Color.FromArgb(62, 102, 191);
    private DateTime Start => _end.AddDays(1 - _days);
    private float _scale;
    private int Px(float n) => Math.Max(1, (int)Math.Round(n * _scale));

    private void TextAt(Graphics g, string text, Rectangle box, Color color, bool bold = false,
        TextFormatFlags align = TextFormatFlags.HorizontalCenter, float size = 12)
    {
        using var font = new Font("Microsoft YaHei UI", Px(size), bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
        TextRenderer.DrawText(g, text, font, box, color, TextFormatFlags.VerticalCenter |
            TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis |
            TextFormatFlags.NoPrefix | align);
    }

    private static void Rounded(Graphics g, RectangleF box, float radius, Color color, Color? stroke = null)
    {
        if (box.Width <= 0 || box.Height <= 0) return;
        float d = Math.Min(radius * 2, Math.Min(box.Width, box.Height));
        using var path = new GraphicsPath();
        path.AddArc(box.X, box.Y, d, d, 180, 90);
        path.AddArc(box.Right - d, box.Y, d, d, 270, 90);
        path.AddArc(box.Right - d, box.Bottom - d, d, d, 0, 90);
        path.AddArc(box.X, box.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        using var fill = new SolidBrush(color);
        g.FillPath(fill, path);
        if (stroke.HasValue)
        {
            using var pen = new Pen(stroke.Value);
            g.DrawPath(pen, path);
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        _tips.Clear();
        _switch = Rectangle.Empty;
        var g = e.Graphics;
        g.Clear(Canvas);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        _scale = Math.Clamp(Math.Min(Width / 736f, Height / 368f), .78f, Math.Max(1, DeviceDpi / 96f));
        int gap = Px(12);
        int w = (Width - gap - 4) / 2, h = (Height - gap - 4) / 2;
        if (w < Px(284) || h < Px(130))
        {
            TextAt(g, "放大窗口查看趋势", ClientRectangle, Muted);
            return;
        }

        Rectangle Card(int i, string title, string note)
        {
            var card = new Rectangle(2 + i % 2 * (w + gap), 1 + i / 2 * (h + gap), w, h);
            Rounded(g, card, Px(4), Paper, Rule);
            card.Inflate(-Px(17), -Px(10));
            var head = new Rectangle(card.Left, card.Top, card.Width, Px(25));
            TextAt(g, title, head, Ink, true, TextFormatFlags.Left, 14);
            if (i == 0)
            {
                _switch = new Rectangle(card.Right - Px(92), head.Y, Px(92), head.Height);
                Rounded(g, _switch, Px(7), Canvas);
                foreach (int days in new[] { 7, 30 })
                {
                    var part = new Rectangle(_switch.Left + (days == 7 ? 0 : _switch.Width / 2),
                        head.Top, _switch.Width / 2, head.Height);
                    part.Inflate(-Px(2), -Px(2));
                    if (days == _days) Rounded(g, part, Px(5), Paper, Rule);
                    TextAt(g, $"{days} 天", part, days == _days ? Gold : Muted, days == _days);
                }
                _tips.Add((_switch, "调整胜率和排位趋势的时间窗口，数据来自当前筛选范围。"));
            }
            else TextAt(g, note, head, Muted, align: TextFormatFlags.Right);
            return Rectangle.FromLTRB(card.X, head.Bottom + Px(6), card.Right, card.Bottom);
        }

        Plot(g, Card(0, "每日胜率", ""), false);
        Plot(g, Card(1, "段位与胜点", $"近 {_days} 天"), true);
        int known = Lanes.Sum(k => _roles.GetValueOrDefault(k).Count);
        Radar(g, Card(2, "分路胜率", known > 0 ? $"已识别 {known} 场" : "暂无分路记录"));
        Hours(g, Card(3, "开局时段", "本地时间"));
    }

    private void Grid(Graphics g, Rectangle plot, int steps)
    {
        using var line = new Pen(Rule) { DashPattern = [4, 4] };
        for (int i = 0; i <= steps; i++)
        {
            int y = plot.Top + plot.Height * i / steps;
            g.DrawLine(line, plot.Left, y, plot.Right, y);
        }
    }

    private void Empty(Graphics g, Rectangle box, string title, string help)
    {
        int h = Math.Min(box.Height, Px(63));
        var area = new Rectangle(box.Left + box.Width / 8, box.Top + (box.Height - h) / 2, box.Width * 3 / 4, h);
        Rounded(g, area, Px(10), Paper);
        if (h < Px(40))
        {
            TextAt(g, title, area, Muted);
            return;
        }
        TextAt(g, title, new(area.X, area.Y, area.Width, h / 2), Ink, true, size: 13);
        TextAt(g, help, new(area.X, area.Y + h / 2, area.Width, h / 2), Muted);
    }

    private void Plot(Graphics g, Rectangle box, bool ranked)
    {
        var points = _ranks.Where(p => p.At.Date >= Start).ToArray();
        var days = _daily.Where(p => p.Key >= Start).OrderBy(p => p.Key).ToArray();
        bool empty = ranked ? points.Length == 0 : days.Length == 0;
        var plot = Rectangle.FromLTRB(box.Left + Px(ranked ? 5 : 43), box.Top + Px(empty ? 9 : 30),
            box.Right - Px(9), box.Bottom - Px(24));
        int X(DateTime d) => plot.Left + plot.Width * (d.Date - Start).Days / (_days - 1);
        int steps = plot.Height > Px(108) ? 4 : 2;
        Grid(g, plot, steps);
        if (!ranked)
        {
            for (int i = 0; i <= steps; i++)
            {
                int y = plot.Top + i * plot.Height / steps;
                TextAt(g, $"{100 - 100 * i / steps}%", new(box.X, y - Px(9), Px(36), Px(18)),
                    Muted, align: TextFormatFlags.Left, size: 11);
            }
        }
        int ticks = plot.Width >= Px(365) ? (_days == 7 ? 6 : 5) : 3;
        for (int i = 0; i <= ticks; i++)
        {
            DateTime when = Start.AddDays(Math.Round(i * (_days - 1.0) / ticks));
            int left = Math.Clamp(X(when) - Px(18), box.Left, box.Right - Px(37));
            TextAt(g, when.ToString("MM/dd"), new(left, box.Bottom - Px(16), Px(37), Px(16)), Muted, size: 11);
        }
        if (empty)
        {
            Empty(g, plot, ranked ? "暂无排位记录" : "暂无对局",
                ranked ? "同步排位数据后显示段位变化" : "尝试扩大日期范围或切换模式");
            return;
        }

        int lo = ranked ? points.Min(p => p.Points) : 0;
        int spread = ranked ? points.Max(p => p.Points) - lo : 100;
        int pad = ranked ? Math.Max(5, spread / 10) : 0;
        float Y(double value) => plot.Bottom - (float)(plot.Height * (value - lo + pad) / (spread + 2 * pad));
        void Series(IEnumerable<(DateTime Date, double Value, string Hint)> entries, Color color)
        {
            using var line = new Pen(color, 1.9f * _scale) { LineJoin = LineJoin.Round };
            using var gradient = new LinearGradientBrush(plot, Color.FromArgb(54, color), Color.FromArgb(2, color), 90f);
            using var dot = new SolidBrush(color);
            using var rim = new Pen(Paper, 1.2f * _scale);
            var runs = entries.Select((v, i) => (v, i)).GroupBy(p => p.v.Date.Date.AddDays(-p.i));
            foreach (var run in runs)
            {
                var nodes = run.Select(n => new PointF(X(n.v.Date), Y(n.v.Value))).ToArray();
                if (nodes.Length > 1)
                {
                    if (!ranked)
                    {
                        PointF[] polygon = [new(nodes[0].X, plot.Bottom), ..nodes, new(nodes[^1].X, plot.Bottom)];
                        g.FillPolygon(gradient, polygon);
                    }
                    g.DrawLines(line, nodes);
                }
                foreach (var p in nodes)
                {
                    float r = (nodes.Length == 1 || _days == 7 ? 3.8f : 2.8f) * _scale;
                    g.FillEllipse(dot, p.X - r, p.Y - r, 2 * r, 2 * r);
                    g.DrawEllipse(rim, p.X - r, p.Y - r, 2 * r, 2 * r);
                }
            }
            foreach (var item in entries)
                _tips.Add((new(X(item.Date) - Px(7), (int)Y(item.Value) - Px(7), Px(14), Px(14)), item.Hint));
        }

        if (ranked)
        {
            int col = 0;
            var queues = points.GroupBy(p => p.Queue).OrderBy(q => q.Key).ToArray();
            foreach (var queue in queues)
            {
                var color = queue.Key == 420 ? Gold : Blue;
                var label = new Rectangle(box.Left + col++ * box.Width / queues.Length, box.Top,
                    box.Width / queues.Length, Px(20));
                TextAt(g, queue.Last().Label, label, color, true, TextFormatFlags.Left);
                _tips.Add((label, $"{queue.Last().At:MM/dd HH:mm}  {queue.Last().Label}，每日取最后一次快照。"));
                Series(queue.Select(p => (p.At, (double)p.Points, $"{p.At:MM/dd HH:mm}  {p.Label}")), color);
            }
        }
        else
        {
            var summary = new Sample(days.Sum(p => p.Value.Count), days.Sum(p => p.Value.Wins));
            var info = new Rectangle(box.X, box.Y, box.Width, Px(20));
            TextAt(g, summary.Percent, info, Gold, true, TextFormatFlags.Left, 15);
            info.X += Px(54);
            info.Width -= Px(54);
            TextAt(g, $"{summary.Wins} 胜  {summary.Count - summary.Wins} 负    ·    {days.Length} 天有对局",
                info, Muted, align: TextFormatFlags.Left);
            Series(days.Select(p => (p.Key, p.Value.Rate * 100, $"{p.Key:MM/dd}  {p.Value.Label}")), Gold);
        }
    }

    private void Radar(Graphics g, Rectangle box)
    {
        int cx = box.Left + box.Width / 4;
        int cy = box.Top + box.Height / 2 + Px(5);
        double radius = Math.Min((box.Height - Px(30)) / 1.90, box.Width / 4 - Px(32));
        PointF At(int i, double factor)
        {
            double a = i * 2 * Math.PI / Lanes.Length;
            return new((float)(cx + radius * factor * Math.Sin(a)), (float)(cy - radius * factor * Math.Cos(a)));
        }
        var axes = Enumerable.Range(0, Lanes.Length).ToArray();
        using var guide = new Pen(Color.FromArgb(75, Muted));
        using var outline = new Pen(Gold, 1.7f * _scale) { LineJoin = LineJoin.Round };
        using var fill = new SolidBrush(Color.FromArgb(46, Gold));
        using var dot = new SolidBrush(Gold);
        using var rim = new Pen(Paper, _scale);
        foreach (double factor in new[] { .25, .5, .75, 1 })
            g.DrawPolygon(guide, axes.Select(i => At(i, factor)).ToArray());

        var values = new List<PointF>();
        foreach (int i in axes)
        {
            PointF end = At(i, 1);
            g.DrawLine(guide, new Point(cx, cy), end);
            var sample = _roles.GetValueOrDefault(Lanes[i]);
            int dx = i switch { 1 or 2 => Px(3), 3 or 4 => -Px(32), _ => -Px(15) };
            var label = new Rectangle((int)end.X + dx, (int)end.Y - Px(i == 0 ? 19 : 9), Px(30), Px(18));
            TextAt(g, Lanes[i], label, Muted, size: 11);
            string tip = $"{Lanes[i]}  {sample.Label}，外圈为 100%。";
            _tips.Add((label, tip));
            int x = box.Left + box.Width / 2 + Px(9);
            var row = new Rectangle(x, box.Top + box.Height * i / 5, box.Right - x, box.Height / 5);
            _tips.Add((row, tip));
            TextAt(g, Lanes[i], row, Ink, align: TextFormatFlags.Left);
            TextAt(g, sample.Percent, row, sample.Count > 0 ? Gold : Muted, true, TextFormatFlags.Right);
            int y = row.Top + row.Height / 2;
            if (row.Width > Px(154))
                TextAt(g, $"{sample.Count} 场", new(row.Left + Px(32), row.Top, Px(42), row.Height),
                    Muted, align: TextFormatFlags.Left, size: 11);
            var track = new Rectangle(row.Left + Px(row.Width > Px(154) ? 81 : 36), y - Px(2), 0, Px(5));
            track.Width = row.Right - Px(45) - track.Left;
            Rounded(g, track, Px(3), Rule);
            if (sample.Count == 0) continue;
            track.Width = (int)(track.Width * sample.Rate);
            Rounded(g, track, Px(3), Gold);
            values.Add(At(i, sample.Rate));
        }
        if (values.Count == Lanes.Length)
        {
            g.FillPolygon(fill, values.ToArray());
            g.DrawPolygon(outline, values.ToArray());
        }
        else
        {
            foreach (var p in values) g.DrawLine(outline, new Point(cx, cy), p);
        }
        foreach (var p in values)
        {
            float r = 3 * _scale;
            g.FillEllipse(dot, p.X - r, p.Y - r, 2 * r, 2 * r);
            g.DrawEllipse(rim, p.X - r, p.Y - r, 2 * r, 2 * r);
        }
    }

    private void Hours(Graphics g, Rectangle box)
    {
        var plot = Rectangle.FromLTRB(box.Left, box.Top + Px(25), box.Right, box.Bottom - Px(22));
        Grid(g, plot, 3);
        int max = _hours.Values.Select(p => p.Count).DefaultIfEmpty().Max();
        int first = _hours.Where(pair => pair.Value.Count == max).Select(pair => pair.Key).DefaultIfEmpty().Min();
        if (max > 0)
        {
            var line = new Rectangle(box.X, box.Y, box.Width, Px(18));
            TextAt(g, $"高峰 {first:00}:00 – {first:00}:59", line, Gold, true, TextFormatFlags.Left);
            TextAt(g, $"{max} 场", line, Muted, align: TextFormatFlags.Right);
        }
        for (int i = 0; i < 24; i++)
        {
            var sample = _hours.GetValueOrDefault(i);
            int left = box.Left + box.Width * i / 24, right = box.Left + box.Width * (i + 1) / 24;
            int width = Math.Max(2, (int)((right - left) * .63));
            int center = (left + right) / 2;
            int height = (int)(plot.Height * (sample.Count / (double)Math.Max(max, 1)));
            Color fill = sample.Count == max ? Gold : Color.FromArgb(Dark ? 155 : 120, Gold);
            Rounded(g, new(center - width / 2, plot.Top, width, plot.Height), Px(5), Canvas);
            if (sample.Count > 0)
            {
                height = Math.Max(height, Px(3));
                Rounded(g, new(center - width / 2, plot.Bottom - height, width, height), Px(5), fill);
            }
            if (i % 3 == 0)
                TextAt(g, $"{i:00}", new(center - Px(11), plot.Bottom + Px(5), Px(22), Px(16)), Muted, size: 11);
            _tips.Add((new Rectangle(left, plot.Y, right - left, plot.Height),
                $"{i:00}:00–{i:00}:59   {sample.Count} 场   {sample.Label}"));
        }
        if (max == 0) Empty(g, plot, "暂无开局时间", "同步战绩后可查看常玩时段");
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Cursor = _switch.Contains(e.Location) ? Cursors.Hand : Cursors.Default;
        var text = _tips.Find(x => x.Area.Contains(e.Location)).Detail;
        if (text == _lastTip) return;
        _lastTip = text;
        _tip.SetToolTip(this, text);
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button == MouseButtons.Left && _switch.Contains(e.Location) &&
            (e.X < _switch.Left + _switch.Width / 2) != (_days == 7)) ToggleDays();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode != Keys.Space) return;
        e.Handled = true;
        ToggleDays();
    }

    private void ToggleDays()
    {
        _days = _days == 7 ? 30 : 7;
        _tip.SetToolTip(this, null);
        _lastTip = null;
        Invalidate();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _tip.Dispose();
        base.Dispose(disposing);
    }
}
