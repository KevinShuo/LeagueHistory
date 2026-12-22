namespace League.Insights;

internal sealed class TrainingCalendar : TableLayoutPanel
{
    internal event Action<DateTime>? Selected;
    private readonly bool dark;
    private readonly Button[] cells = new Button[42];

    internal TrainingCalendar(bool dark)
    {
        this.dark = dark;
        AccessibleName = "训练日历";
        BackColor = Studio.Background(dark);
        ColumnCount = RowCount = 7;
        SuspendLayout();
        for (int n = 0; n < 7; n++)
        {
            ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / 7));
            RowStyles.Add(new RowStyle(SizeType.Percent, 100f / 7));
            Controls.Add(new Label { Text = "一二三四五六日"[n].ToString(), Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleCenter, ForeColor = Studio.Muted(dark) }, n, 0);
        }
        for (int n = 0; n < cells.Length; n++)
        {
            var button = new Button
            {
                FlatStyle = FlatStyle.Flat, Dock = DockStyle.Fill, Margin = new Padding(1), TabStop = false,
                BackColor = Studio.Sheet(dark), ForeColor = Studio.Ink(dark), UseVisualStyleBackColor = false
            };
            button.FlatAppearance.BorderSize = 0;
            button.Click += (_, _) => { if (button.Tag is DateTime d) Selected?.Invoke(d); };
            cells[n] = button;
            Controls.Add(button,n % 7,1 + n / 7);
        }
        ResumeLayout();
    }

    internal void Display(PracticePlan? plan, TrainingProgress? progress)
    {
        int offset = plan == null ? 0 : ((int)plan.Started.DayOfWeek + 6) % 7;
        for (int i = 0; i < cells.Length; i++)
        {
            var button = cells[i];
            if (plan == null || i < offset || plan.Started.Date.AddDays(i - offset) >= plan.Until)
            {
                button.Visible = false;
                continue;
            }
            var date = plan.Started.Date.AddDays(i - offset);
            var day = progress?.Days.GetValueOrDefault(date);
            bool met = day != null && plan.Meets(day.Mean);
            button.Visible = true;
            button.Tag = date;
            button.Text = date.Day + (day == null ? "" : met ? " ✓" : " ·");
            button.AccessibleName = date.ToString("MM月dd日") + (day == null ? " 暂无训练" :
                $" {day.Count} 场，均值 {plan.Format(day.Mean)}，{(met ? "已达标" : "未达标")}");
            button.TabStop = true;
            button.Cursor = Cursors.Hand;
            button.BackColor = met ? Studio.Tint(dark) : Studio.Sheet(dark);
            button.ForeColor = day == null ? Studio.Muted(dark) : met ? Studio.Accent(dark) : Studio.Ink(dark);
        }
    }
}
