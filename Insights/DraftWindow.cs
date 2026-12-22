using League.Controls;

namespace League.Insights;

// A modeless, read-only view. The session feed is shared with the team cards.
internal sealed class DraftWindow : Form
{
    private readonly System.Windows.Forms.Timer refresh = new() { Interval = 750 };
    private readonly DeskPicker lane = new(110);
    private readonly Button pin = new() { Text = "置顶" };
    private readonly Button fold = new() { Text = "收起" };
    private readonly Button detail = new() { Text = "战术维度" };
    private readonly Button simulate = new() { Text = "离线模拟" };
    private readonly Button analysis = new() { Text = "雷达与回测" };
    private readonly DeskPicker strategy;
    internal DraftOptions Options => (DraftOptions)strategy.Tag!;
    private readonly Sheet sheet = new();
    private readonly Func<string, DraftOptions, DraftPlan> read;
    private readonly Func<bool> active;
    private bool compact;
    private int U(int n) => LogicalToDeviceUnits(n);

    internal DraftWindow(Func<string, DraftPlan> read, Func<bool> active)
        : this((lane, _) => read(lane), active, null) { }

    internal DraftWindow(Func<string, DraftOptions, DraftPlan> read, Func<bool> active, Action? simulator)
    {
        this.read = read;
        this.active = active;
        Text = "联盟视界   ·   智能选人";
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        BackColor = ThemeDrawing.Navy;
        DoubleBuffered = true;
        KeyPreview = true;
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) Close(); };
        lane.Items.AddRange(["自动分路", "上路", "打野", "中路", "下路", "辅助"]);
        lane.SelectedIndex = 0;
        lane.SelectionChangeCommitted += (_, _) => UpdatePlan();
        strategy = DraftOptions.Picker(_ => UpdatePlan());
        simulate.Enabled = simulator != null;
        simulate.Click += (_, _) => simulator?.Invoke();
        analysis.Click += (_, _) => DraftReportWindow.Open(this,sheet.Plan);
        detail.Click += (_, _) =>
        {
            sheet.Tactical = !sheet.Tactical;
            detail.Text = sheet.Tactical ? "基础维度" : "战术维度";
            sheet.Invalidate();
        };
        pin.Click += (_, _) =>
        {
            TopMost = !TopMost;
            pin.Text = TopMost ? "取消置顶" : "置顶";
            pin.BackColor = TopMost ? Studio.Tint(true) : Studio.Sheet(true);
        };
        fold.Click += (_, _) =>
        {
            compact = !compact;
            fold.Text = compact ? "展开" : "收起";
            Fit();
        };
        Controls.AddRange([sheet, lane, pin, fold, detail, simulate, strategy, analysis]);
        foreach (Button button in new Button[] { lane, pin, fold, detail, simulate, strategy, analysis })
        {
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderColor = Studio.Line(true);
            button.Cursor = Cursors.Hand;
            button.ForeColor = ThemeDrawing.Gold;
            button.BackColor = Studio.Sheet(true);
        }
        DpiChanged += (_, _) => BeginInvoke(Fit);
        Shown += (_, _) =>
        {
            ThemeDrawing.Caption(this, true);
            UpdatePlan();
            refresh.Start();
        };
        refresh.Tick += (_, _) => UpdatePlan();
        Disposed += (_, _) => refresh.Dispose();
        Fit();
    }

    private void Fit()
    {
        if (IsDisposed) return;
        var area = Screen.FromControl(this).WorkingArea;
        ClientSize = new Size(Math.Min(U(1120), area.Width - U(20)), Math.Min(U(compact ? 130 : 700), area.Height - U(52)));
        var w = ClientSize.Width;
        analysis.SetBounds(w - U(744), U(16), U(108), U(32));
        strategy.SetBounds(w - U(626), U(16), U(116), U(32));
        detail.SetBounds(w - U(500), U(16), U(88), U(32));
        simulate.SetBounds(w - U(402), U(16), U(88), U(32));
        lane.SetBounds(w - U(304), U(16), U(114), U(32));
        pin.SetBounds(w - U(180), U(16), U(86), U(32));
        fold.SetBounds(w - U(84), U(16), U(64), U(32));
        sheet.SetBounds(0, U(62), w, ClientSize.Height - U(62));
        sheet.ResizeSheet(compact);
        if (Visible && area.IntersectsWith(Bounds))
        {
            Left = Math.Clamp(Left, area.Left, Math.Max(area.Left, area.Right - Width));
            Top = Math.Clamp(Top, area.Top, Math.Max(area.Top, area.Bottom - Height));
        }
        Invalidate();
    }

    internal void UpdatePlan()
    {
        var next = read(lane.Text, Options);
        bool live = active();
        if (ReferenceEquals(next, sheet.Plan) && live == sheet.Live) return;
        sheet.Plan = next;
        sheet.Strategy = strategy.Text;
        sheet.Live = live;
        sheet.ResetPreview();
        foreach (var window in OwnedForms.OfType<DraftReportWindow>()) window.Display(next);
        sheet.AccessibleName = string.Join("。", new[] { next.Context, next.Status, next.Advice, "我方 " + next.OurProfile,
            "对方 " + next.TheirProfile, next.Pool.Summary, next.Pool.Practice }
            .Concat(next.OurCoverage.Counts.Select(x => $"{x.Key} 我方 {x.Value} 对方 {next.TheirCoverage.Counts[x.Key]}"))
            .Concat(next.Picks.Concat(next.Counters).Concat(next.Partners).Concat(next.Bans)
                .Select(x => $"{x.Title} {x.Stat} {x.Reason} {x.Confidence} {x.Version} {x.Preview}" +
                    (x.Fit.HasValue ? $" 适配分 {x.Fit}" : ""))));
        Invalidate(true);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var title = new Font(Font.FontFamily, 15, FontStyle.Bold);
        ThemeDrawing.Icon(e.Graphics, 1, U(22), U(20), U(24), ThemeDrawing.Gold);
        Studio.Write(e.Graphics, "智能选人", title, new Rectangle(U(56), 0, Math.Max(1, analysis.Left - U(65)), U(62)), ThemeDrawing.Title(true));
        Studio.Write(e.Graphics, sheet.Live ? "选人中   /   自动更新" : "备战   /   选人时自动更新", Font,
            new Rectangle(U(170), 0, Math.Max(1, analysis.Left - U(180)), U(62)), Studio.Muted(true));
    }

    private sealed class Sheet : ScrollableControl
    {
        internal DraftPlan? Plan;
        internal bool Live;
        internal bool Tactical;
        internal string Strategy = "";
        private bool compact;
        private readonly ToolTip tip = new() { InitialDelay = 180, ReshowDelay = 80, AutoPopDelay = 12000 };
        private readonly List<(Rectangle Bounds, string Evidence, int Pick)> tips = [];
        private int keyboard = -1, hover = -1;
        private int Current => hover >= 0 ? hover : keyboard;
        private int U(int n) => LogicalToDeviceUnits(n);
        public Sheet()
        {
            DoubleBuffered = ResizeRedraw = AutoScroll = true;
            BackColor = Studio.Background(true);
            SetStyle(ControlStyles.Selectable, true);
            TabStop = true;
            Disposed += (_, _) => tip.Dispose();
            MouseMove += (_, e) =>
            {
                var item = tips.FirstOrDefault(item => item.Bounds.Contains(e.Location));
                var text = item.Evidence ?? "";
                Hover(text.Length > 0 ? item.Pick : -1);
                if (text != tip.GetToolTip(this)) tip.SetToolTip(this, text);
            };
            MouseLeave += (_, _) => Hover(-1);
            MouseDown += (_, _) => Focus();
            Scroll += (_, _) => { Hover(-1); tip.SetToolTip(this, ""); Invalidate(); };
            KeyDown += (_, e) =>
            {
                if (compact || Plan is not { Picks.Length: > 0 } p || e.KeyCode is not (Keys.Down or Keys.Up)) return;
                int count = p.Picks.Length;
                keyboard = e.KeyCode == Keys.Down ? (keyboard + 1) % count :
                    keyboard <= 0 ? count - 1 : keyboard - 1;
                hover = -1;
                tip.SetToolTip(this, "");
                AutoScrollPosition = new Point(0, Math.Min(U(185), Math.Max(0, U(346 + 81 * keyboard) - ClientSize.Height)));
                Preview();
                e.Handled = e.SuppressKeyPress = true;
            };
        }

        protected override bool IsInputKey(Keys keyData) =>
            (!compact && (keyData & Keys.KeyCode) is Keys.Up or Keys.Down) || base.IsInputKey(keyData);

        private void Hover(int index)
        {
            if (hover == index) return;
            hover = index;
            Preview();
        }

        internal void ResetPreview()
        {
            tips.Clear();
            tip.SetToolTip(this, "");
            keyboard = hover = -1;
            Preview();
        }

        private void Preview()
        {
            AccessibleDescription = Plan?.Picks.ElementAtOrDefault(Current)?.Evidence ?? "悬停推荐英雄或按上下键预览选用后的变化";
            Invalidate();
        }

        public void ResizeSheet(bool folded)
        {
            compact = folded;
            ResetPreview();
            AutoScrollPosition = Point.Empty;
            AutoScrollMinSize = compact ? Size.Empty : new Size(U(974), U(630));
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (Plan is not { } p) return;
            var g = e.Graphics;
            tips.Clear();
            int Y(int y) => U(y) + AutoScrollPosition.Y;
            int w = Math.Max(ClientSize.Width, AutoScrollMinSize.Width);
            int left = U(20) + AutoScrollPosition.X, gap = U(12), width = w - U(40);
            var ink = Studio.Ink(true);
            var gold = ThemeDrawing.Gold;
            var muted = Studio.Muted(true);
            var blue = Color.FromArgb(117, 216, 204);
            var red = Color.FromArgb(244, 159, 133);
            using var bold = new Font(Font, FontStyle.Bold);
            using var body = new Font(Font.FontFamily, 9.5f);
            using var name = new Font(Font.FontFamily, 10.5f, FontStyle.Bold);
            using var title = new Font(Font.FontFamily, 12, FontStyle.Bold);
            void Line(string s, int x, int y, int span, int h, Color color, Font font, bool right = false) =>
                Studio.Write(g, s, font, new Rectangle(x, Y(y), span, U(h)), color, right);

            if (compact)
            {
                Line(p.Brief, left, 4, width, 32, gold, title);
                Line(p.Advice, left, 34, width, 26, ink, body);
                return;
            }
            Line(p.Context, left, 4, width / 2, 32, ink, name);
            Line(p.Status, left + width / 2, 4, width / 2, 32, gold, bold, true);
            Studio.Box(g, new Rectangle(left, Y(42), width, U(148)), Studio.Sheet(true), Studio.Line(true), U(4));
            void Team(int y, string label, string[] heroes, string profile, Color tone)
            {
                Line(label, left + gap, y, U(50), 26, tone, bold);
                Line(heroes.Length == 0 ? "等待亮出英雄" : string.Join("    ", heroes),
                    left + U(64), y, width - U(570), 26, ink, body);
                Line(profile, left + width - U(500), y, U(484), 26, tone, body, true);
            }
            Team(48, "我方", p.Allies, p.OurProfile, blue);
            Team(74, "对方", p.Enemies, p.TheirProfile, red);
            var traits = Tactical ? DraftCoverage.Tactical : DraftCoverage.Basic;
            int cell = (width - 2 * gap) / traits.Length;
            for (int i = 0; i < traits.Length; i++)
            {
                int x = left + gap + i * cell;
                Line(traits[i], x, 105, cell - U(10), 24, muted, bold);
                void Rail(int y, int count, Color tone)
                {
                    Line(count == 0 ? "–" : count.ToString(), x, y, U(18), 20, count == 0 ? muted : tone, bold);
                    int block = (cell - U(32)) / 5;
                    for (int slot = 0; slot < 5; slot++)
                    {
                        using var paint = new SolidBrush(count > slot ? tone : Studio.Line(true));
                        g.FillRectangle(paint, x + U(19) + block * slot, Y(y + 8), block - U(2), U(5));
                    }
                }
                Rail(130, p.OurCoverage.Counts[traits[i]], blue);
                Rail(152, p.TheirCoverage.Counts[traits[i]], red);
            }

            if (p.Picks.ElementAtOrDefault(Current) is { } candidate)
            {
                Line(candidate.Preview, left, 192, width, 23, gold, name);
                Line(candidate.Tactic.Length > 0 ? "特征应对参考    " + candidate.Tactic : candidate.Reason,
                    left, 215, width, 20, blue, body);
            }
            else
            {
                Line(p.Advice, left, 194, width - U(260), 38, gold, name);
                if (p.Picks.Length > 0)
                    Line("悬停或按 ↑ ↓ 预览选用后的变化", left + width - U(260), 194, U(260), 38, muted, body, true);
            }
            int col = (width - gap * 3) / 4;
            void Column(int index, string heading, string source, Color color, DraftRow[] rows, string empty, string hint)
            {
                int x = left + index * (col + gap);
                Line(heading, x, 236, col / 2, 28, color, title);
                Line(source, x + col / 2, 236, col / 2, 28, muted, Font, true);
                if (rows.Length == 0)
                {
                    Studio.Box(g, new Rectangle(x, Y(272), col, U(236)), Studio.Sheet(true), Studio.Line(true), U(3));
                    Line(empty, x + gap, 354, col - gap * 2, 30, ink, bold);
                    Line(hint, x + gap, 384, col - gap * 2, 30, muted, Font);
                }
                for (int i = 0; i < rows.Length; i++)
                {
                    var row = rows[i];
                    int y = 272 + i * 81;
                    bool first = i == Math.Max(0, Current) && index == 0;
                    var rect = new Rectangle(x, Y(y), col, U(74));
                    tips.Add((rect, row.Evidence.Length > 0 ? row.Evidence :
                        $"{row.Title}    {row.Confidence}\n{row.Stat}\n{row.Reason}", index == 0 ? i : -1));
                    Studio.Box(g, rect, first ? Studio.Tint(true) : Studio.Sheet(true),
                        first ? Color.FromArgb(145, 114, 65) : Studio.Line(true), U(3));
                    bool version = row.Version.Length > 0;
                    int titleY = y + (version ? 0 : 4);
                    Line(row.Fit.HasValue ? $"{row.Title}  ·  {row.Fit} 分" : row.Title,
                        x + gap, titleY, col - 2 * gap - U(60), 22, color, name);
                    Line(row.Confidence, x + col - gap - U(60), titleY, U(60), 22, muted, Font, true);
                    Line(row.Stat, x + gap, y + (version ? 21 : 28), col - 2 * gap, 18, ink, Font);
                    Line(row.Reason, x + gap, y + (version ? 38 : 48), col - 2 * gap, 18, muted, Font);
                    if (version) Line(row.Version, x + gap, y + 55, col - 2 * gap, 17, gold, Font);
                }
            }
            Column(0, "英雄适配分", Strategy, gold, p.Picks, "暂无可推荐英雄", "可切换分路或同步近期战绩");
            Column(1, "对位分析", p.CounterSource, blue, p.Counters, "暂无相应对位记录", "仅统计分路明确且唯一的对手");
            Column(2, "搭配参考", p.PartnerSource, blue, p.Partners, "暂无同队记录", "按历史英雄组合统计");
            Column(3, "禁用参考", p.BanSource, red, p.Bans, "暂无明显劣势对位", "至少相遇两场且负多胜少");
            Studio.Box(g, new Rectangle(left, Y(518), width, U(56)), Studio.Sheet(true), Studio.Line(true), U(3));
            Line(p.Pool.Summary, left + gap, 520, width - 2 * gap, 25, gold, bold);
            Line(p.Pool.Practice, left + gap, 546, width - 2 * gap, 24, ink, body);
            Line(Tactical ? "上方我方，下方对方。先手按开团能力计数，战术和操作难度取自本地经验标签，不计入覆盖分。横线表示待确认。" :
                "上方我方，下方对方。覆盖分按基础维度前七项已识别类型占比（满分 100）。横线表示待确认，英雄特征仅供参考。",
                left, 579, width, 22, muted, Font);
            Line("本人同模式近 200 场，单英雄表现最多取 20 场。对位与搭配按整局胜场 / 总场数统计，无法单独证明克制或配合效果。悬停查看依据。",
                left, 601, width, 22, muted, Font);
        }
    }
}
