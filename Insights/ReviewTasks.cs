namespace League.Insights;

internal static partial class Review
{
    internal static void ShowTasks(FormMain owner, Archive archive, Profile profile, IReadOnlyList<Game> games)
    {
        using var dialog = Dialog("联盟视界 · 复盘待办", owner.NightMode);
        League.Controls.ThemeDrawing.Caption(dialog,owner.NightMode);
        int U(int n) => owner.LogicalToDeviceUnits(n);
        var heading = new Label
        {
            Dock = DockStyle.Top, Height = U(40), TextAlign = ContentAlignment.MiddleLeft,
            AutoEllipsis = true, UseMnemonic = false, ForeColor = Studio.Accent(owner.NightMode)
        };
        var actions = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true };
        var open = ActionButton(actions, "打开对应复盘");
        var include = new CheckBox
        {
            Text = "显示已完成", AutoSize = true, Margin = new Padding(U(12), U(10), 0, 0)
        };
        actions.Controls.Add(include);
        var grid = new MetricGrid
        {
            Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = false,
            BorderStyle = BorderStyle.None, BackColor = Studio.Sheet(owner.NightMode), ForeColor = dialog.ForeColor,
            AccessibleName = "档案复盘待办", HideSelection = false, ShowItemToolTips = true
        };
        grid.Columns.Add("对局", U(145));
        grid.Columns.Add("英雄 / 分路", U(147));
        grid.Columns.Add("状态", U(85));
        grid.Columns.Add("待办", U(350));
        grid.SizeChanged += (_, _) => grid.Columns[3].Width = Math.Max(U(240),grid.ClientSize.Width - U(386));
        dialog.Controls.AddRange([grid,heading,actions]);
        void RefreshList()
        {
            grid.Items.Clear();
            open.Enabled = false;
            try
            {
                var rows = archive.ReviewTasks(profile, games);
                int count = rows.Count(x => !x.Task.Done);
                heading.Text = $"{profile.Label}    ·    待复盘 {count} 项，已完成 {rows.Count - count} 项    ·    双击打开本局笔记";
                foreach (var (g, task) in rows.Where(x => include.Checked || !x.Task.Done))
                {
                    string[] cells = [g.At.ToString("yyyy-MM-dd HH:mm"), $"{g.Hero} / {g.Role}",
                        task.Done ? "已完成" : "待复盘", task.Text];
                    grid.Items.Add(new ListViewItem(cells) { Tag = g, ToolTipText = task.Text });
                }
                if (grid.Items.Count > 0) grid.Items[0].Selected = true;
                else heading.Text += "    ·    可在单局「笔记与待办」中添加";
            }
            catch (Exception) { heading.Text = "无法读取待办，请核对档案后重试。"; }
        }
        void Open()
        {
            if (grid.SelectedItems.Count != 1 || grid.SelectedItems[0].Tag is not Game g) return;
            Show(owner,g,games,owner.Live(profile),archive,profile,dialog);
            RefreshList();
        }
        dialog.Shown += (_, _) => RefreshList();
        include.CheckedChanged += (_, _) => RefreshList();
        grid.SelectedIndexChanged += (_, _) => open.Enabled = grid.SelectedItems.Count == 1;
        grid.ItemActivate += (_, _) => Open();
        open.Click += (_, _) => Open();
        dialog.ShowDialog(owner);
    }
}
