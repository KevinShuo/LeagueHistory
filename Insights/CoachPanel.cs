namespace League.Insights;

internal static partial class Coach
{
    internal static void Show(FormMain owner, IReadOnlyList<Game> games, IWin32Window? parent = null)
    {
        using var dialog = Review.Dialog("联盟视界 · 多局教练", owner.NightMode);
        Controls.ThemeDrawing.Caption(dialog, owner.NightMode);
        var screen = Screen.FromControl(owner).WorkingArea;
        var size = owner.LogicalToDeviceUnits(new Size(810, 600));
        var minimum = owner.LogicalToDeviceUnits(new Size(655, 490));
        dialog.MinimumSize = new Size(Math.Min(minimum.Width, screen.Width), Math.Min(minimum.Height, screen.Height));
        dialog.ClientSize = new Size(Math.Min(size.Width, screen.Width - 28), Math.Min(size.Height, screen.Height - 60));
        var panel = new CoachPanel(games, DateTime.Today, owner.NightMode) { Dock = DockStyle.Fill };
        dialog.Controls.Add(panel);
        using var cancellation = new CancellationTokenSource();
        dialog.FormClosing += (_, _) => cancellation.Cancel();
        panel.Analyze.Click += async (_, _) =>
        {
            if (panel.Selected is not { CanAnalyze: true } selected) return;
            string? key = owner.GetAppConfig()?.DeepSeekApiKey?.Trim();
            if (string.IsNullOrEmpty(key))
            {
                League.Controls.Notice.Show(dialog, "请先在“功能配置 → 翻译与 AI”中填写 DeepSeek API Key。", "多局教练");
                return;
            }
            if (League.Controls.Notice.Show(dialog, $"{selected}\r\n\r\n" +
                "向 DeepSeek 官方 API 发送该分组的模式编号、分路、两期场数与胜场、各项均值及样本数，用于选择训练重点。\r\n" +
                "不发送单局明细、身份、日期、截图、时间线或备注。接口按用量计费，是否继续？",
                "确认多局 AI 分析", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2)
                != DialogResult.Yes) return;
            panel.BeginAnalysis();
            string? answer = null, error = null;
            try { answer = await ReviewAnalysis.AnalyzeAsync(key, selected, cancellation.Token); }
            catch (Exception ex) { error = Review.AnalysisFailure(ex); }
            if (!cancellation.IsCancellationRequested && !panel.IsDisposed) panel.EndAnalysis(answer, error);
        };
        dialog.ShowDialog(parent ?? owner);
    }
}

internal sealed class CoachPanel : Panel
{
    private readonly Label status;
    private readonly TextBox advice;
    private readonly FlowLayoutPanel toolbar;
    private readonly DeskPicker groups;
    internal CoachGroup? Selected => groups.SelectedItem as CoachGroup;
    internal Button Analyze { get; }

    internal CoachPanel(IReadOnlyList<Game> games, DateTime day, bool dark)
    {
        int U(int px) => LogicalToDeviceUnits(px);
        ForeColor = Studio.Ink(dark);
        BackColor = Studio.Background(dark);
        Label Line(int h, Color ink) => new()
        {
            Dock = DockStyle.Top, Height = U(h), TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = ink, AutoEllipsis = true, UseMnemonic = false
        };
        var title = Line(38, Studio.Accent(dark));
        var heading = new Font("Microsoft YaHei UI", 12, FontStyle.Bold);
        var body = new Font("Microsoft YaHei UI", 10);
        Disposed += (_, _) => { heading.Dispose(); body.Dispose(); };
        title.Font = heading;
        var detail = Line(28, Studio.Muted(dark));
        toolbar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true };
        var period = new DeskPicker(U(136)) { Height = U(32), BackColor = Studio.Sheet(dark), AccessibleName = "周报范围" };
        period.Items.AddRange([.. Enum.GetValues<CoachPeriod>()]);
        period.SelectedIndex = 0;
        groups = new DeskPicker(U(260)) { Height = U(32), BackColor = Studio.Sheet(dark), AccessibleName = "模式和分路" };
        toolbar.Controls.AddRange([period, groups]);
        Analyze = Review.ActionButton(toolbar, "多局 AI 分析");
        var sample = Line(40, Studio.Accent(dark));
        sample.Font = body;
        var metrics = Line(100, ForeColor);
        metrics.Font = body;
        metrics.BackColor = Studio.Sheet(dark);
        metrics.Padding = new Padding(U(12), 0, U(12), 0);
        var method = Line(32, Studio.Muted(dark));
        advice = new TextBox
        {
            Dock = DockStyle.Fill, ReadOnly = true, Multiline = true, BorderStyle = BorderStyle.None,
            BackColor = BackColor, ForeColor = ForeColor, Font = body, ScrollBars = ScrollBars.Vertical, TabStop = false
        };
        status = Line(32, Studio.Muted(dark));
        status.Dock = DockStyle.Bottom;
        Controls.AddRange([advice, status, method, metrics, sample, toolbar, detail, title]);

        void SelectGroup()
        {
            var selected = Selected;
            Analyze.Enabled = selected?.CanAnalyze == true;
            groups.Enabled = selected != null;
            if (selected == null)
            {
                groups.Text = "无可选分组";
                sample.Text = "本期暂无记录，可切换到上周或最近 20 场。";
                metrics.Text = method.Text = advice.Text = status.Text = "";
                return;
            }
            var prior = selected.PreviousCount > 0 ? $"{selected.PreviousWins} 胜 {selected.PreviousCount - selected.PreviousWins} 负" : "暂无";
            sample.Text = $"当前分组    {selected.Wins} 胜 {selected.Count - selected.Wins} 负    ·    上期 {prior}";
            metrics.Text = string.Join("\r\n", selected.Metrics.Select(m => m.Describe()));
            method.Text = "按场取均值，死亡折算为每 30 分钟。两期各至少 3 场有效样本、上期均值大于零时比较相对变化。";
            advice.Text = "本地训练建议\r\n\r\n" + Coach.Local(selected);
            status.Text = selected.CanAnalyze ? "当前为本地分析。仅在点击并确认后向 DeepSeek 发送本组汇总。" :
                "同模式、同分路至少 2 场可开启多局 AI 分析。";
        }
        void RefreshPeriod()
        {
            var report = Coach.Build(games, day, (CoachPeriod)period.SelectedItem!);
            var s = report.Summary;
            title.Text = $"{s.Title}    ·    {s.Start:yyyy.MM.dd} — {s.End:MM.dd}    ·    {s.Result}";
            detail.Text = $"{s.Detail}    ·    上期为{(period.SelectedItem is CoachPeriod.最近20场 ? "此前 20 场" : "前一个自然周")}";
            groups.Items.Clear();
            groups.Items.AddRange(report.Groups);
            groups.SelectedIndex = report.Groups.Length == 0 ? -1 : 0;
            SelectGroup();
        }
        groups.SelectionChangeCommitted += (_, _) => SelectGroup();
        period.SelectionChangeCommitted += (_, _) => RefreshPeriod();
        RefreshPeriod();
    }

    internal void BeginAnalysis()
    {
        toolbar.Enabled = false;
        status.Text = "正在分析已确认的分组汇总，可关闭窗口取消。";
    }

    internal void EndAnalysis(string? answer, string? error)
    {
        toolbar.Enabled = true;
        if (answer != null && Selected != null)
            advice.Text = "AI 选择的训练重点\r\n" + answer + "\r\n\r\n本地训练建议\r\n" + Coach.Local(Selected);
        status.Text = error ?? "AI 选择指标，统计和练习来自本地。";
    }
}
