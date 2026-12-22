namespace League.Insights;

internal sealed class TimelineView : Panel
{
    public int Second { get; private set; }
    public Timeline Data { get; }
    internal event Action<int>? ReplayRequested;
    public TimelineView(Timeline data, bool dark, string source)
    {
        Data = data;
        Dock = DockStyle.Fill;
        ForeColor = Studio.Ink(dark);
        BackColor = Studio.Background(dark);
        int U(int n) => LogicalToDeviceUnits(n);
        var chart = new TimelineChart(data, dark) { Dock = DockStyle.Top, Height = U(175) };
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
        var heat = Picker("本人热图", ["死亡热图", "击杀热图"]);
        void Display(object? sender, EventArgs e) => chart.Display((TimelineMetric)metric.SelectedItem!,
            heat.SelectedIndex == 0 ? MomentKind.死亡 : MomentKind.击杀);
        metric.SelectionChangeCommitted += Display;
        heat.SelectionChangeCommitted += Display;
        var info = Line(30, Studio.Muted(dark));
        info.Dock = DockStyle.None;
        info.Width = U(397);
        info.Text = $"{source}    ·    差值为我方减敌方，点热区定位，左下为原点";
        options.Controls.Add(info);
        var resources = Line(25, Studio.Accent(dark));
        resources.Text = data.ResourceSummary();
        string Compare(int minute)
        {
            var f = data.Lane(minute);
            if (f == null) return $"{minute}:00     {(data.Duration < minute * 60 ? "对局已结束" : "缺少该时点采样")}";
            string Pair(int? my, int? lead) => (my?.ToString() ?? "—") + $"（{Timeline.Signed(lead)}）";
            return $"{Timeline.Clock(f.Time)}     金币 {Pair(f.Mine.Gold, f.GoldLead)}    补刀 {Pair(f.Mine.Cs, f.CsLead)}    经验 {Pair(f.Mine.Xp, f.XpLead)}" +
                $"    ·    {(data.Opponent == null ? "无明确对位" : "对位差值 · " + data.Opponent)}";
        }
        lane.Text = Compare(10) + "\r\n" + Compare(15);
        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true };
        var entries = new ListBox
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
        void Filter(Button current, Func<Moment, bool> predicate)
        {
            foreach (Button b in bar.Controls)
            {
                b.BackColor = b == current ? Studio.Tint(dark) : BackColor;
                b.ForeColor = b == current ? Studio.Accent(dark) : ForeColor;
            }
            entries.BeginUpdate();
            entries.Items.Clear();
            entries.Items.AddRange(data.Events.Where(predicate).ToArray());
            entries.EndUpdate();
            note.Text = entries.Items.Count == 0 ? "该类别暂无事件记录。" :
                current.Text == "团战" ? "团战估算    ·    双方各 ≥2 人，40 秒内 ≥3 杀，间隔 ≤20 秒，距首杀 ≤3000。关联前 20 秒至结束后 45 秒同范围目标。" :
                $"{entries.Items.Count} 条    ·    点击事件定位    ·    目标含史诗野怪和建筑，团战及附近目标按时空距离估算";
            Scrub(Second, true);
        }
        void Add(string name, Func<Moment, bool> predicate)
        {
            var b = new Button { FlatStyle = FlatStyle.Flat, AutoSize = true, Text = name, Padding = new Padding(3),
                Cursor = Cursors.Hand, Size = Size.Empty };
            b.FlatAppearance.BorderSize = 0;
            b.Click += (_, _) => Filter(b, predicate);
            bar.Controls.Add(b);
        }
        Add("全部", _ => true);
        Add("本人", e => e.Kind is MomentKind.击杀 or MomentKind.死亡 or MomentKind.助攻);
        foreach (var kind in new[] { MomentKind.击杀, MomentKind.死亡, MomentKind.目标, MomentKind.出装, MomentKind.团战, MomentKind.经济 })
            Add(kind.ToString(), e => e.Kind == kind);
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
        Filter((Button)bar.Controls[0], _ => true);
        Scrub(data.Highlights.FirstOrDefault()?.Time ?? 0, true);
    }
}
