namespace League.Insights;

internal sealed class ReviewVisual : Panel
{
    private readonly TimelineMap map;
    private readonly Label summary, detail, hint, foot;
    private readonly ListBox rows;
    private readonly FlowLayoutPanel options;
    private readonly Button open;
    private readonly bool dark;
    private Timeline? data;
    private Button selected;
    private bool loading;
    private int U(int n) => LogicalToDeviceUnits(n);

    internal event Action<Moment,bool>? Locate;

    internal ReviewVisual(int mapId, bool dark)
    {
        this.dark = dark;
        Dock = DockStyle.Fill;
        ForeColor = Studio.Ink(dark);
        BackColor = Studio.Background(dark);
        options = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true };
        Button Mode(string name,string text,MomentKind kind)
        {
            var b = new Button
            {
                Name = name, Text = text, Tag = kind, AutoSize = true, Height = U(30), Width = U(82),
                FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand, Padding = new Padding(2)
            };
            b.FlatAppearance.BorderSize = 0;
            b.Click += (_,_) => { selected = b; RefreshRows(); };
            options.Controls.Add(b);
            return b;
        }
        selected = Mode("MapDeaths","死亡热力",MomentKind.死亡);
        Mode("MapKills","击杀分布",MomentKind.击杀);
        Mode("MapAssists","助攻分布",MomentKind.助攻);
        Mode("MapResources","关键资源",MomentKind.目标);
        Mode("MapFights","团战收益",MomentKind.团战);
        Mode("MapCandidates","重大失误候选",MomentKind.死亡);
        Label Line(int h, Color color) => new()
        {
            Dock = DockStyle.Top, Height = U(h), TextAlign = ContentAlignment.MiddleLeft,
            AutoEllipsis = true, UseMnemonic = false, ForeColor = color
        };
        map = new TimelineMap(mapId,dark) { Dock = DockStyle.Left };
        var side = new Panel { Dock = DockStyle.Fill, Padding = new Padding(U(14),0,0,0) };
        summary = Line(32,Studio.Accent(dark));
        hint = Line(46,Studio.Muted(dark));
        detail = Line(75,ForeColor);
        detail.Dock = DockStyle.Bottom;
        foot = Line(30,Studio.Muted(dark));
        foot.Dock = DockStyle.Bottom;
        rows = new ListBox
        {
            Name = "MapEvents", AccessibleName = "地图事件", Dock = DockStyle.Fill, BorderStyle = BorderStyle.None,
            IntegralHeight = false, HorizontalScrollbar = true, SelectionMode = SelectionMode.One,
            BackColor = Studio.Sheet(dark), ForeColor = ForeColor, ItemHeight = U(29), DrawMode = DrawMode.OwnerDrawFixed
        };
        rows.DrawItem += (_,e) =>
        {
            if (e.Index < 0 || e.Index >= rows.Items.Count) return;
            bool active = e.State.HasFlag(DrawItemState.Selected);
            using var bg = new SolidBrush(active ? Studio.Tint(dark) : rows.BackColor);
            e.Graphics.FillRectangle(bg,e.Bounds);
            var clip = (TimelineClip)rows.Items[e.Index];
            Studio.Write(e.Graphics,clip.ToString(),rows.Font,Rectangle.Inflate(e.Bounds,-U(7),0),
                active ? Studio.Accent(dark) : ForeColor);
        };
        var actions = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true };
        open = Review.ActionButton(actions,"在时间线回看");
        open.Name = "MapOpen";
        void Jump(bool playback)
        {
            if (rows.SelectedItem is TimelineClip clip) Locate?.Invoke(clip.Event,playback);
        }
        open.Click += (_,_) => Jump(true);
        map.Picked += m =>
        {
            rows.SelectedIndex = rows.Items.Cast<TimelineClip>().ToList().FindIndex(c => ReferenceEquals(c.Event,m));
            Jump(false);
        };
        rows.SelectedIndexChanged += (_,_) => { if (!loading) Describe(); };
        rows.MouseClick += (_,e) => { if (e.Button == MouseButtons.Left && rows.IndexFromPoint(e.Location) >= 0) Jump(false); };
        rows.KeyDown += (_,e) => { if (e.KeyCode == Keys.Enter) Jump(true); };
        side.Controls.AddRange([rows,detail,actions,hint,summary]);
        Controls.AddRange([side,map,foot,options]);
        void Fit() => map.Width = Math.Max(0,Math.Min(Height-options.Height-foot.Height,Width-U(321)));
        SizeChanged += (_,_) => Fit();
        options.SizeChanged += (_,_) => Fit();
        Display(null);
    }

    internal void Display(Timeline? source)
    {
        data = source;
        RefreshRows();
    }

    private void Describe()
    {
        var clip = rows.SelectedItem as TimelineClip;
        map.Highlight(clip?.Event);
        open.Enabled = clip != null;
        if (clip == null)
        {
            detail.Text = data == null ? "请先到「比赛时间线」读取或导入本局数据。" :
                selected.Name == "MapCandidates" ? "未找到符合条件的片段。缺少经济采样时无法筛选。" : "该类别没有事件记录。";
            return;
        }
        var m = clip.Event;
        string position = m.Place is Point p ? $"坐标 ({p.X}, {p.Y})" : "无坐标，可按时间回看";
        detail.Text = $"{Timeline.Clock(m.Time)}    {position}\r\n" +
            (m.Kind == MomentKind.团战 ? $"至 {Timeline.Clock(m.End ?? m.Time)}    {(m.Involved == true ? "有本人记录" : "未见本人记录")}" : m.Caption)
            + (m.Kind is MomentKind.团战 or MomentKind.目标 || selected.Name == "MapCandidates" ? "\r\n"+clip.Economics : "");
    }

    private void RefreshRows()
    {
        var kind = (MomentKind)selected.Tag!;
        foreach (Button b in options.Controls)
        {
            b.BackColor = b == selected ? Studio.Tint(dark) : BackColor;
            b.ForeColor = b == selected ? Studio.Accent(dark) : ForeColor;
        }
        TimelineClip[] clips = data == null ? [] : selected.Name switch
        {
            "MapCandidates" => TimelineStudy.Candidates(data).ToArray(),
            "MapFights" => TimelineStudy.Fights(data).ToArray(),
            "MapResources" => ReviewReport.Resources(data).Select(x =>
                new TimelineClip(x.Goal,x.Before?.Time,x.After?.Time,x.Change)).ToArray(),
            _ => data.Events.Where(e => e.Kind == kind).Select(e => new TimelineClip(e)).ToArray()
        };
        map.Display(data,kind,clips.Select(c => c.Event).ToArray());
        summary.Text = $"{selected.Text}    ·    {clips.Length} 条记录    ·    {map.Locations.Length} 条有坐标";
        hint.Text = selected.Name switch
        {
            "MapCandidates" => "本人死亡前后团队经济差下降 ≥ 1,000。仅提示复查，不能据此判定个人责任。",
            "MapFights" => "按击杀时间与位置估算团战，标记首个击杀点。同期经济差变化含其他收支。",
            "MapResources" => "青色为我方，橙色为敌方，灰色为未知。前后经济变化不能单独归因于该目标。",
            "MapDeaths" => "热区由死亡点叠加，重合越多颜色越深。点击同一点可轮流查看记录。",
            _ => "标记本人参与的击杀事件，坐标为受害者死亡位置，无法推算本人站位。"
        };
        foot.Text = (map.HasTerrain ? "峡谷示意图，地形仅供参考" : "地图未知或范围不适用，仅显示坐标网格") +
            "    ·    左下为原点    ·    点击地图或列表定位，播放本局录像后联动";
        loading = true;
        rows.BeginUpdate();
        rows.Items.Clear();
        rows.Items.AddRange(clips);
        if (clips.Length > 0) rows.SelectedIndex = 0;
        rows.EndUpdate();
        loading = false;
        Describe();
    }
}
