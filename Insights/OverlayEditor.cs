using League.Controls;
using MessageBox = League.Controls.Notice;
using Settings = League.Insights.Layout;

namespace League.Insights;

internal sealed partial class BattleWindow
{
    internal static Settings? Edit(FormMain owner, Settings current, Func<List<BattleRow>> rows)
    {
        using var preview = new BattleWindow();
        var area = Screen.FromControl(owner).WorkingArea;
        var plans = OverlayPlan.Resolve(current,area);
        bool dark = owner.NightMode;
        int D(int n) => owner.LogicalToDeviceUnits(n);
        using var dialog = new Form
        {
            Text = "战绩悬浮窗   ·   布局编辑",
            StartPosition = FormStartPosition.CenterParent,
            ShowInTaskbar = false, MinimizeBox = false, TopMost = true,
            BackColor = ThemeDrawing.Card(dark), ForeColor = ThemeDrawing.Text(dark),
            ClientSize = new Size(D(440),Math.Min(D(560),area.Height-D(50))),
            MinimumSize = new Size(D(452),D(360))
        };
        ThemeDrawing.Caption(dialog,dark);
        var body = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoScroll = true,
            FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(D(12)) };
        dialog.Controls.Add(body);
        void Add(string title,params Control[] controls)
        {
            var row = new FlowLayoutPanel { Width = D(391),Height = D(35),WrapContents = false,Margin = Padding.Empty };
            if (title.Length > 0)
                row.Controls.Add(new Label { Text = title,Width = D(90),Height = D(27),
                    TextAlign = ContentAlignment.MiddleLeft, ForeColor = ThemeDrawing.Gold });
            foreach (var c in controls)
            {
                c.Margin = new Padding(D(3));
                row.Controls.Add(c);
            }
            body.Controls.Add(row);
        }
        ComboBox Choices(int width,params string[] options)
        {
            var c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList,Width = D(width),
                FlatStyle = FlatStyle.Flat, BackColor = ThemeDrawing.Background(dark), ForeColor = dialog.ForeColor };
            c.Items.AddRange(options);
            c.SelectedIndex = 0;
            return c;
        }
        Button Button(string name,int w = 90) => new() { Text = name,Width = D(w),Height = D(29),
            ForeColor = ThemeDrawing.Title(dark), FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand };
        CheckBox Check(string name,bool value) => new() { Text = name,AutoSize = true,Checked = value };
        NumericUpDown Number(int min,int max) => new() { Minimum = min,Maximum = max,Width = D(111),
            BackColor = ThemeDrawing.Background(dark), ForeColor = dialog.ForeColor };
        var enabled = Check("启用悬浮窗",current.Enabled);
        var through = Check("实战鼠标穿透",current.Pass);
        var hotkey = new TextBox { Text = current.Shortcut,ReadOnly = true, Width = D(124),
            BackColor = ThemeDrawing.Background(dark), ForeColor = dialog.ForeColor };
        hotkey.KeyDown += (_, e) =>
        {
            e.SuppressKeyPress = true;
            if (Valid(e.KeyCode))
                hotkey.Text = (e.Control ? "Ctrl+" : "") + (e.Shift ? "Shift+" : "") + (e.Alt ? "Alt+" : "") + e.KeyCode;
        };
        var slot = Choices(158,"布局一 · 左右","布局二 · 纵向","布局三 · 精简");
        slot.SelectedIndex = Math.Clamp(current.Slot,0,2);
        var module = Choices(158,OverlayPlan.Names);
        var snap = Check("边缘吸附",true);
        var visible = Check("显示模块",true);
        var x = Number(-32768,32767);
        var y = Number(-32768,32767);
        var width = Number(230,16384);
        var height = Number(80,16384);
        var font = Choices(181,"Microsoft YaHei UI","SimHei","SimSun","KaiTi","Segoe UI");
        var size = Number(10,42);
        var opacity = Number(30,100);
        var background = Button("背景色",111);
        var show = Button("拖拽预览",120);
        var reset = Button("重置本布局",120);
        var save = Button("保存并使用",120);
        var cancel = Button("取消");
        dialog.CancelButton = cancel;
        var avoid = Check("避让上下界面",current.AvoidHud);
        var saver = Check("低功耗",current.LowPower);
        Add("对局中",enabled,through);
        Add("显示选项",avoid,saver);
        Add("按住查看",hotkey,new Label { Text = "点击录入组合键",AutoSize = true });
        Add("当前布局",slot,snap);
        Add("编辑模块",module,visible);
        Add("位置 X / Y",x,y);
        Add("宽 / 高 px",width,height);
        Add("字体",font);
        Add("字号 px",size);
        Add("不透明度 %",opacity,background);
        Add("",show,reset);
        body.Controls.Add(new Label { Width = D(382), Height = D(85),ForeColor = ThemeDrawing.Hint(dark),
            Text = "预览可拖动，右下角缩放。避让在实战预留顶部 5% 和底部 20%。低功耗每 2 秒刷新。\n实战按住快捷键展开，松开隐藏。关闭鼠标穿透可点击玩家查看详情。建议使用无边框模式。" });
        Add("",save,cancel);

        int index = slot.SelectedIndex;
        bool syncing = false, editing = false;
        void Apply()
        {
            syncing = true;
            var plan = plans[index];
            int i = module.SelectedIndex;
            var p = plan.Parts[i];
            plan.Parts[i] = p = p.Within(Screen.FromRectangle(p.Rect).WorkingArea);
            snap.Checked = plan.Snap;
            visible.Checked = p.Visible;
            foreach (var (field,n) in new[] { (x,p.X),(y,p.Y),(width,p.Width),(height,p.Height),(size,p.FontSize),(opacity,p.Alpha) })
                field.Value = Math.Clamp(n,field.Minimum,field.Maximum);
            font.SelectedIndex = Math.Max(0,font.Items.IndexOf(p.Typeface));
            background.BackColor = Color.FromArgb(unchecked((int)0xff000000) | p.Background);
            background.ForeColor = background.BackColor.GetBrightness() > .5 ? Color.Black : Color.White;
            syncing = false;
        }
        void Render()
        {
            if (!editing) { preview.Hide(); return; }
            var sample = rows();
            if (!sample.Any(r => !r.Heading)) sample = OverlayData.Sample();
            preview.PaintTiles(plans[index],sample,false,i =>
            {
                module.SelectedIndex = i;
                Apply();
            });
            dialog.BringToFront();
        }
        void Update(object? sender,EventArgs e)
        {
            if (syncing) return;
            plans[index] = plans[index] with { Snap = snap.Checked };
            plans[index].Parts[module.SelectedIndex] = new((int)x.Value,(int)y.Value,(int)width.Value,(int)height.Value,
                (int)opacity.Value,(int)size.Value,font.Text,background.BackColor.ToArgb() & 0xffffff,visible.Checked);
            Render();
        }
        Apply();
        module.SelectedIndexChanged += (_,_) => Apply();
        slot.SelectedIndexChanged += (_,_) => { index = slot.SelectedIndex; Apply(); Render(); };
        visible.CheckedChanged += Update;
        snap.CheckedChanged += Update;
        font.SelectedIndexChanged += Update;
        foreach (var n in new[] { x,y,width,height,size,opacity }) n.ValueChanged += Update;
        background.Click += (_,_) =>
        {
            using var colors = new ColorDialog { Color = background.BackColor, FullOpen = true };
            if (colors.ShowDialog(dialog) != DialogResult.OK) return;
            background.BackColor = colors.Color;
            Update(null,EventArgs.Empty);
            Apply();
        };
        show.Click += (_,_) =>
        {
            editing = !editing;
            show.Text = editing ? "关闭预览" : "拖拽预览";
            Render();
        };
        reset.Click += (_,_) =>
        {
            plans[index] = OverlayPlan.Default(index,area);
            Apply();
            Render();
        };
        save.Click += (_,_) =>
        {
            preview.Hide();
            editing = false;
            show.Text = "拖拽预览";
            var config = owner.GetAppConfig();
            var keys = Parse(hotkey.Text);
            var other = new[] { config.HotkeyChampSelect, config.HotkeyMyTeam, config.HotkeyFullTeam,
                config.HotkeyChatShow, config.HotkeyChatHide, config.HotkeyChatCalibrate };
            if (enabled.Checked && (keys == Keys.None || keys == (Keys.Alt | Keys.F4) || other.Any(k => Parse(k) == keys)))
            {
                MessageBox.Show(dialog,"快捷键无效或与现有快捷键冲突。");
                return;
            }
            if (enabled.Checked && !plans[index].Parts.Any(p => p.Visible))
            {
                MessageBox.Show(dialog,"请至少显示一个模块。");
                return;
            }
            dialog.DialogResult = DialogResult.OK;
        };
        return dialog.ShowDialog(owner) == DialogResult.OK ? current with { Shortcut = hotkey.Text, Enabled = enabled.Checked,
            Pass = through.Checked, Slot = index, Plans = plans, AvoidHud = avoid.Checked, LowPower = saver.Checked } : null;
    }
}
