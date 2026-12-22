namespace League.Insights;

internal sealed class TimelineView : Panel
{
    public int Second { get; private set; }
    public Timeline Data { get; }
    private readonly ListBox entries;
    private readonly Action<int> locate;
    internal Moment? Selected => entries.SelectedItem as Moment;
    internal void Locate(int second, Moment? moment = null)
    {
        locate(second);
        if (moment != null && moment.Time == second) entries.SelectedItem = moment;
        ReplayRequested?.Invoke(Second);
    }
    internal event Action<int>? ReplayRequested;
    public TimelineView(Timeline data, bool dark, string source, int mapId = 0)
    {
        Data = data;
        Dock = DockStyle.Fill;
        ForeColor = Studio.Ink(dark);
        BackColor = Studio.Background(dark);
        int U(int n) => LogicalToDeviceUnits(n);
        var chart = new TimelineChart(data, dark, mapId) { Dock = DockStyle.Top, Height = U(175) };
        SizeChanged += (_, _) => chart.Height = Math.Clamp(Height - U(310), U(128), U(215));
        var clock = new TimelineSlider(dark)
        {
            Dock = DockStyle.Top, Maximum = data.Duration, Height = U(30),
            AccessibleName = "复盘进度（秒）"
        };
        Label Line(int h, Color color) => new()
        {
            Dock = DockStyle.Top, Height = U(h), ForeColor = color, TextAlign = ContentAlignment.MiddleLeft,
            AutoEllipsis = true, UseMnemonic = false
        };
        var now = Line(26, Studio.Accent(dark));
        var lane = Line(42, ForeColor);
        var options = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true };
        DeskPicker Picker(string title, object[] choices)
        {
            var menu = new DeskPicker(U(122))
            {
                Height = U(30), AccessibleName = title, BackColor = Studio.Sheet(dark), ForeColor = ForeColor
            };
            menu.Items.AddRange(choices);
            menu.SelectedIndex = 0;
            options.Controls.Add(menu);
            return menu;
        }
        var metric = Picker("差值曲线", [.. Enum.GetValues<TimelineMetric>()]);
        var heat = Picker("本人热图", ["死亡热图", "击杀分布", "助攻分布"]);
        var peak = new Button
        {
            Height = U(30), Width = U(303), FlatStyle = FlatStyle.Flat, BackColor = Studio.Tint(dark),
            ForeColor = Studio.Accent(dark), AutoEllipsis = true, Cursor = Cursors.Hand
        };
        peak.FlatAppearance.BorderSize = 0;
        options.Controls.Add(peak);
        void Display(object? sender, EventArgs e)
        {
            var measure = (TimelineMetric)metric.SelectedItem!;
            chart.Display(measure, heat.SelectedIndex switch { 1 => MomentKind.击杀, 2 => MomentKind.助攻, _ => MomentKind.死亡 });
            peak.AccessibleName = measure is TimelineMetric.团队经济差 or TimelineMetric.对位经济差 ?
                "回看最大经济波动" : $"回看最大{measure}波动";
            peak.Enabled = chart.Peak is { Delta: not 0 };
            peak.Text = chart.Peak switch
            {
                null => "缺少连续采样，无法比较波动",
                { Delta: 0 } => "连续采样间差值未变",
                var c => $"回看最大波动    {Timeline.Clock(c.Start)} – {Timeline.Clock(c.End)}    {Timeline.Signed(c.Delta)}"
            };
        }
        Display(null, EventArgs.Empty);
        metric.SelectionChangeCommitted += Display;
        heat.SelectionChangeCommitted += Display;
        var info = Line(30, Studio.Muted(dark));
        info.Dock = DockStyle.None;
        info.Width = U(97);
        info.Text = source;
        options.Controls.Add(info);
        var resources = Line(25, Studio.Accent(dark));
        resources.Text = data.ResourceSummary() + "    ·    点目标定位，上我方、下敌方";
        string Compare(int minute)
        {
            var f = data.Lane(minute);
            if (f == null) return $"{minute}:00     {(data.Duration < minute * 60 ? "对局已结束" : "缺少该时点采样")}";
            string Pair(int? my, int? lead) => (my?.ToString() ?? "—") + $"（{Timeline.Signed(lead)}）";
            return $"{Timeline.Clock(f.Time)}     金币 {Pair(f.Mine.Gold, f.GoldLead)}    补刀 {Pair(f.Mine.Cs, f.CsLead)}    经验 {Pair(f.Mine.Xp, f.XpLead)}" +
                $"    ·    {(data.Opponent == null ? "无明确对位" : "对位差值 · " + data.Opponent)}";
        }
        string comparison = Compare(10) + "\r\n" + Compare(15);
        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true };
        entries = new ListBox
        {
            Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, IntegralHeight = false, HorizontalScrollbar = true,
            BackColor = Studio.Sheet(dark), ForeColor = ForeColor, AccessibleName = "时间线事件"
        };
        entries.DrawMode = DrawMode.OwnerDrawFixed;
        entries.ItemHeight = U(23);
        entries.DrawItem += (_,e) =>
        {
            if (e.Index < 0 || e.Index >= entries.Items.Count) return;
            bool active = e.State.HasFlag(DrawItemState.Selected);
            using var fill = new SolidBrush(active ? Studio.Tint(dark) : entries.BackColor);
            e.Graphics.FillRectangle(fill,e.Bounds);
            var rect = Rectangle.Inflate(e.Bounds,-U(9),0);
            TextRenderer.DrawText(e.Graphics,entries.Items[e.Index]?.ToString(),entries.Font,rect,
                active ? Studio.Accent(dark) : entries.ForeColor,
                TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        };
        var note = Line(24, Studio.Muted(dark));
        note.Dock = DockStyle.Bottom;
        bool selecting = false;
        void Scrub(int t, bool follow)
        {
            chart.Second = Second = clock.Value = Math.Clamp(t, 0, data.Duration);
            var f = data.Frames.LastOrDefault(x => x.Time <= Second);
            string Show(int? n) => n?.ToString() ?? "—";
            now.Text = $"{Timeline.Clock(Second)}    ·    上次采样    金币 {Show(f?.Mine.Gold)}    补刀 {Show(f?.Mine.Cs)}    等级 {Show(f?.Mine.Level)}    对位经济差 {Timeline.Signed(f?.GoldLead)}    补刀差 {Timeline.Signed(f?.CsLead)}";
            chart.Invalidate();
            if (!follow) return;
            selecting = true;
            int i = entries.Items.Count - 1;
            while (i >= 0 && ((Moment)entries.Items[i]!).Time > Second) i--;
            entries.SelectedIndex = i;
            selecting = false;
        }
        void Filter(Button current, IEnumerable<Moment> rows)
        {
            lane.Text = comparison;
            foreach (Button b in bar.Controls)
            {
                b.BackColor = b == current ? Studio.Tint(dark) : BackColor;
                b.ForeColor = b == current ? Studio.Accent(dark) : ForeColor;
            }
            entries.BeginUpdate();
            entries.Items.Clear();
            entries.Items.AddRange(rows.ToArray());
            entries.EndUpdate();
            note.Text = entries.Items.Count == 0 ? "该类别暂无事件记录。" :
                current.Text == "团战" ? "团战估算    ·    双方各 ≥2 人，40 秒内 ≥3 杀，间隔 ≤20 秒，距首杀 ≤3000。关联前 20 秒至结束后 45 秒同范围目标。" :
                current.Text == "死亡" ? "选中一次死亡，再点「死亡前后」回看前后各 30 秒的事件。" :
                $"{entries.Items.Count} 条    ·    点事件或热区定位，左下为原点    ·    差值为我方减敌方，波动按相邻采样计算";
            Scrub(Second, true);
        }
        Button Add(string name, Func<Moment, bool>? predicate = null)
        {
            var b = new Button { FlatStyle = FlatStyle.Flat, AutoSize = true, Text = name, Padding = new Padding(3),
                Cursor = Cursors.Hand, Size = Size.Empty };
            b.FlatAppearance.BorderSize = 0;
            if (predicate != null) b.Click += (_, _) => Filter(b, data.Events.Where(predicate));
            bar.Controls.Add(b);
            return b;
        }
        var all = Add("全部", _ => true);
        locate = second =>
        {
            Filter(all, data.Events);
            Scrub(second, true);
        };
        Add("本人", e => e.Kind is MomentKind.击杀 or MomentKind.死亡 or MomentKind.助攻);
        Add("击杀", e => e.Kind == MomentKind.击杀);
        Add("死亡", e => e.Kind == MomentKind.死亡);
        var window = Add("死亡前后");
        var goals = Add("目标", e => e.Kind == MomentKind.目标);
        foreach (var kind in new[] { MomentKind.出装, MomentKind.团战, MomentKind.经济 })
            Add(kind.ToString(), e => e.Kind == kind);
        window.Click += (_, _) =>
        {
            var around = data.AroundDeath(Second);
            Filter(window, around?.Records ?? []);
            if (around == null)
            {
                note.Text = "时间线没有本人死亡记录，无法回看死亡前后事件。";
                return;
            }
            lane.Text = around.Summary();
            note.Text = $"{Timeline.Clock(around.Start)} – {Timeline.Clock(around.End)}    ·    距当前进度最近的死亡前后各 30 秒，同秒事件只列出。仅说明先后，不推断因果。";
            Scrub(around.Start, true);
            ReplayRequested?.Invoke(Second);
        };
        peak.Click += (_, _) =>
        {
            if (chart.Peak is not { Delta: not 0 } change) return;
            Filter(all, data.Events);
            Scrub(change.Start, true);
            ReplayRequested?.Invoke(Second);
        };
        chart.ResourceSelected += m =>
        {
            Filter(goals, data.Events.Where(e => e.Kind == MomentKind.目标));
            entries.SelectedItem = m;
            Scrub(m.Time, false);
            ReplayRequested?.Invoke(Second);
        };
        entries.SelectedIndexChanged += (_, _) =>
        {
            if (!selecting && entries.SelectedItem is Moment m) Scrub(m.Time, false);
        };
        entries.MouseClick += (_, e) =>
        {
            if (e.Button != MouseButtons.Left || entries.IndexFromPoint(e.Location) is not (>= 0 and var index)) return;
            Scrub(((Moment)entries.Items[index]!).Time, false);
            ReplayRequested?.Invoke(Second);
        };
        entries.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter && entries.SelectedIndex >= 0) ReplayRequested?.Invoke(Second);
        };
        chart.Jump += t => Scrub(t, true);
        chart.Released += () => ReplayRequested?.Invoke(Second);
        clock.Scroll += (_, _) => Scrub(clock.Value, true);
        clock.MouseUp += (_, e) => { if (e.Button == MouseButtons.Left) ReplayRequested?.Invoke(Second); };
        Controls.AddRange([entries, note, bar, resources, lane, now, clock, chart, options]);
        Filter(all, data.Events);
        Scrub(data.Highlights.FirstOrDefault()?.Time ?? 0, true);
    }
}
