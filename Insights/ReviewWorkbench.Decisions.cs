namespace League.Insights;

internal sealed partial class ReviewWorkbench
{
    private ListBox decisions = null!;
    private Button seekDecision = null!, classifyDecision = null!;
    private string overview = "";

    private void BuildDecisions(TabPage page)
    {
        var actions = Bar();
        decisions = List("ReviewDecisions", "阶段总览与可回看片段");
        var body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
        body.ColumnStyles.Add(new(SizeType.Percent, 39));
        body.ColumnStyles.Add(new(SizeType.Percent, 61));
        body.Controls.Add(decisions, 0, 0);
        body.Controls.Add(phases, 1, 0);
        page.Controls.AddRange([body, actions]);
        Add(actions,"ReviewOverview","阶段总览",()=>decisions.SelectedIndex=0);
        void Seek()
        {
            if (decisions.SelectedItem is not ReviewDecision row || Timeline == null) return;
            Tabs.SelectedTab = Playback;
            Timeline.Locate(row.Start,row.Source);
        }
        decisions.DoubleClick += (_,_) => Seek();
        seekDecision = Add(actions,"ReviewSeek","定位片段",Seek);
        classifyDecision = Add(actions,"ReviewClassify","手动归因",()=>
        {
            if (decisions.SelectedItem is not ReviewDecision {Source: {Kind:MomentKind.死亡} death}) return;
            deaths.SelectedIndex = deaths.Items.IndexOf(death);
            Tabs.SelectedTab = Marks;
        });
        decisions.SelectedIndexChanged += (_,_) =>
        {
            var row = decisions.SelectedItem as ReviewDecision;
            seekDecision.Enabled = row != null;
            classifyDecision.Enabled = writable && row?.Source?.Kind == MomentKind.死亡;
            phases.Text = row == null ? overview : $"{row}\r\n\r\n{row.Detail}\r\n\r\n{ReviewDecisions.Caution}";
        };
    }

    private void ShowDecisions(LaneSample[] samples)
    {
        var selected = decisions.SelectedItem as ReviewDecision;
        var rows = ReviewDecisions.Build(game,Timeline?.Data,samples);
        overview = ReviewReport.Phases(game,Timeline?.Data);
        if (rows.Length > 0)
            overview = "选择片段查看依据，双击定位。死亡、资源及团战各列前 100 条。\r\n\r\n" + overview;
        decisions.BeginUpdate();
        decisions.Items.Clear();
        decisions.Items.Add($"阶段总览    ·    {rows.Length} 个片段");
        decisions.Items.AddRange(rows);
        decisions.SelectedIndex = Array.FindIndex(rows,r => selected != null && selected.Category == r.Category &&
            selected.Start == r.Start && selected.Source == r.Source) + 1;
        decisions.EndUpdate();
    }
}
