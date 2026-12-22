namespace League.Insights;

internal enum DraftStrategy { 稳健上分, 克制对位, 补全阵容, 队友配合, 英雄练习, 自定义, 个人自适应 }

internal sealed record DraftWeights(int Form, int Duel, int Coverage, int Partner, int Practice)
{
    internal int[] Values => [Form, Duel, Coverage, Partner, Practice];
    internal bool Valid => Values.All(n => n is >= 0 and <= 10) && Values.Any(n => n > 0);
}

internal sealed record DraftOptions(DraftStrategy Strategy = DraftStrategy.稳健上分, DraftWeights? Custom = null)
{
    internal DraftWeights Weights => Strategy switch
    {
        DraftStrategy.克制对位 => new(3,10,3,1,0),
        DraftStrategy.补全阵容 => new(3,1,10,1,0),
        DraftStrategy.队友配合 => new(3,1,2,10,0),
        DraftStrategy.英雄练习 => new(1,1,1,1,10),
        DraftStrategy.自定义 when Custom is { Valid: true } => Custom,
        _ => new(5,4,4,4,0)
    };

    internal static DeskPicker Picker(Action<DraftOptions> changed)
    {
        var picker = new DeskPicker(120) { AccessibleName = "推荐策略" };
        picker.Items.AddRange(Enum.GetNames<DraftStrategy>());
        picker.SelectedIndex = 0;
        picker.Tag = new DraftOptions();
        picker.SelectionChangeCommitted += (_, _) =>
        {
            var current = (DraftOptions)picker.Tag!;
            var next = new DraftOptions((DraftStrategy)picker.SelectedIndex);
            if (next.Strategy == DraftStrategy.自定义)
            {
                var weights = Edit(picker, current.Weights);
                if (weights == null) { picker.SelectedIndex = (int)current.Strategy; return; }
                next = next with { Custom = weights };
            }
            picker.Tag = next;
            changed(next);
        };
        return picker;
    }

    private static DraftWeights? Edit(Control owner, DraftWeights current)
    {
        using var dialog = new Form
        {
            Text = "自定义推荐权重", StartPosition = FormStartPosition.CenterParent,
            ShowInTaskbar = false, MinimizeBox = false, MaximizeBox = false, FormBorderStyle = FormBorderStyle.FixedDialog,
            AutoScaleDimensions = new SizeF(96,96), AutoScaleMode = AutoScaleMode.Dpi,
            ClientSize = new Size(340, 296), BackColor = Studio.Sheet(true), ForeColor = Studio.Ink(true)
        };
        string[] names = ["近期表现与熟练度", "个人对位", "阵容补强与应对", "同队表现", "练习计划与英雄池"];
        var inputs = current.Values.Select((value, i) =>
        {
            dialog.Controls.Add(new Label { Text = names[i], AutoSize = true, Left = 22, Top = 55 + i * 35 });
            return new NumericUpDown { AccessibleName = names[i], Minimum = 0, Maximum = 10, Value = value,
                Left = 216, Top = 51 + i * 35, Width = 98 };
        }).ToArray();
        dialog.Controls.Add(new Label { Text = "0 表示不计入排序，至少保留一项。", AutoSize = true, Left = 22, Top = 17 });
        dialog.Controls.AddRange(inputs);
        var apply = new Button { Text = "应用", DialogResult = DialogResult.OK, BackColor = Studio.Tint(true),
            Left = 214, Top = 240, Size = new Size(100, 34) };
        foreach (var input in inputs)
            input.ValueChanged += (_, _) => apply.Enabled = inputs.Any(n => n.Value > 0);
        dialog.Controls.Add(apply);
        dialog.AcceptButton = apply;
        if (dialog.ShowDialog(owner) != DialogResult.OK) return null;
        var v = inputs.Select(n => (int)n.Value).ToArray();
        return new(v[0], v[1], v[2], v[3], v[4]);
    }
}
