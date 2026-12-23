using League.Controls;

namespace League.Insights;

internal sealed class OverlayBoard : Form
{
    internal readonly NumericUpDown Alpha = new(), TextSize = new();
    internal readonly Button Save = new();
    internal readonly SplitContainer Columns = new();
    internal event Action<OverlayBoardStyle>? SaveRequested;
    private readonly OverlayBoardChart radar, comparison;
    private readonly ComboBox displays = new();
    private readonly Label feedback = new();
    private string[] devices = [];
    private bool syncing;
    private List<BattleRow> currentRows = [];
    private int D(int n) => LogicalToDeviceUnits(n);

    internal OverlayBoard(bool dark,OverlayBoardStyle? saved,Screen home)
    {
        Text = "实战助手   ·   对位雷达与阵容";
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.Manual;
        BackColor = Studio.Background(dark);
        ForeColor = Studio.Ink(dark);
        ThemeDrawing.Caption(this,dark);
        var target = Screen.AllScreens.FirstOrDefault(s => s.DeviceName == saved?.Monitor) ??
            (saved == null ? Screen.AllScreens.FirstOrDefault(s => s.DeviceName != home.DeviceName) : null) ?? home;
        var area = target.WorkingArea;
        MinimumSize = new(Math.Min(D(740),area.Width),Math.Min(D(510),area.Height));
        var style = (saved ?? new OverlayBoardStyle(Bounds:Centered(area))).Fit(area,MinimumSize);
        Bounds = style.Bounds;
        var toolbar = new FlowLayoutPanel
        {
            Dock=DockStyle.Top,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,
            Padding=new Padding(D(8),D(4),D(8),D(4))
        };
        void Field(string label,Control input)
        {
            toolbar.Controls.Add(new Label { Text=label,AutoSize=true,Margin=new Padding(D(7),D(8),D(2),0),
                ForeColor=Studio.Muted(dark) });
            input.AccessibleName=label;
            input.BackColor=Studio.Sheet(dark);
            input.ForeColor=ForeColor;
            input.Margin=new Padding(D(2),D(5),D(8),D(2));
            toolbar.Controls.Add(input);
        }
        displays.Width = D(155);
        displays.FlatStyle = FlatStyle.Flat;
        displays.DropDownStyle = ComboBoxStyle.DropDownList;
        Field("屏幕",displays);
        Alpha.Minimum=50;
        Alpha.Maximum=100;
        Alpha.Increment=5;
        TextSize.Minimum=9;
        TextSize.Maximum=16;
        Alpha.Width=TextSize.Width=D(57);
        Field("不透明度 %",Alpha);
        Field("字号 pt",TextSize);
        Save.Text="保存布局";
        Save.AutoSize=true;
        Save.FlatStyle=FlatStyle.Flat;
        Save.ForeColor=Studio.Accent(dark);
        Save.FlatAppearance.BorderColor=Studio.Line(dark);
        Save.Cursor=Cursors.Hand;
        toolbar.Controls.Add(Save);
        var threats = new Button { Text="十人画像与威胁",AutoSize=true,FlatStyle=FlatStyle.Flat,
            ForeColor=Studio.Accent(dark),Cursor=Cursors.Hand };
        threats.FlatAppearance.BorderColor=Studio.Line(dark);
        threats.Click += (_,_) => OverlayThreatWindow.Open(this,dark,currentRows);
        toolbar.Controls.Add(threats);
        feedback.Text="拖动中线调整布局";
        feedback.ForeColor=Studio.Muted(dark);
        feedback.Margin=new Padding(D(10),D(8),0,0);
        feedback.AutoSize=true;
        toolbar.Controls.Add(feedback);

        Columns.Dock=DockStyle.Fill;
        Columns.Padding=new Padding(D(6));
        Columns.SplitterWidth=D(8);
        Columns.BackColor=Studio.Line(dark);
        Controls.AddRange([Columns,toolbar]);
        radar = new(dark,true);
        comparison = new(dark,false);
        Columns.Panel1.Controls.Add(radar);
        Columns.Panel2.Controls.Add(comparison);
        Columns.Panel1MinSize=D(180);
        Columns.Panel2MinSize=D(220);
        Columns.SplitterDistance=Columns.Width*style.Split/100;
        Alpha.ValueChanged += (_,_) => Opacity=(double)Alpha.Value/100;
        TextSize.ValueChanged += (_,_) =>
        {
            radar.SetSize((int)TextSize.Value);
            comparison.SetSize((int)TextSize.Value);
        };
        Alpha.Value=style.Alpha;
        TextSize.Value=style.FontSize;
        radar.SetSize(style.FontSize);
        comparison.SetSize(style.FontSize);
        displays.SelectedIndexChanged += (_,_) =>
        {
            if (syncing || displays.SelectedIndex < 0) return;
            var next = Screen.AllScreens.FirstOrDefault(s => s.DeviceName==devices[displays.SelectedIndex]);
            if (next == null) { RefreshDisplays(); return; }
            WindowState = FormWindowState.Normal;
            Bounds = Centered(next.WorkingArea);
        };
        Shown += (_,_) => RefreshDisplays();
        ResizeEnd += (_,_) => RefreshDisplays();
        displays.DropDown += (_,_) => RefreshDisplays();
        Save.Click += (_,_) =>
        {
            var current = Screen.FromControl(this);
            var normal = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            var updated = new OverlayBoardStyle(current.DeviceName,normal,(int)Alpha.Value,
                (int)TextSize.Value,Columns.SplitterDistance*100/Math.Max(1,Columns.Width));
            SaveRequested?.Invoke(updated.Fit(current.WorkingArea,MinimumSize));
        };
    }

    private Rectangle Centered(Rectangle area)
    {
        int width=Math.Min(area.Width,D(1140)), height=Math.Min(area.Height,D(715));
        return new(area.X+(area.Width-width)/2,area.Y+(area.Height-height)/2,width,height);
    }

    private void RefreshDisplays()
    {
        syncing=true;
        var screens = Screen.AllScreens;
        devices=screens.Select(s => s.DeviceName).ToArray();
        displays.Items.Clear();
        displays.Items.AddRange(screens.Select((s,i) => $"{(s.Primary ? "主屏" : "副屏")} {i+1} · {s.Bounds.Width} × {s.Bounds.Height}").ToArray());
        displays.SelectedIndex=Array.IndexOf(devices,Screen.FromControl(this).DeviceName);
        syncing=false;
    }

    internal void Saved(bool success) => feedback.Text=success ? "已保存本账号布局" : "未保存，请检查档案权限";

    internal void Present(List<BattleRow> rows)
    {
        currentRows = rows;
        foreach (var view in OwnedForms.OfType<OverlayThreatWindow>()) view.Present(rows);
        var data=OverlayComparison.Read(rows);
        Columns.Panel1.AccessibleDescription = data.Rival == null ? "对位待确认" :
            $"{data.Mine?.Player.Hero} 与 {data.Rival.Player.Hero} 六维对比";
        radar.Present(data);
        comparison.Present(data);
    }
}
