namespace League.Insights;

internal sealed class AbilityRadar : Form
{
    private readonly ComboBox routes = new() { Name="AbilityRoutes", AccessibleName="模式与分路" };
    private readonly ComboBox stages = new() { Name="AbilityStages", AccessibleName="近期、最佳与赛季" };
    private readonly ListView axes = new MetricGrid { Name="AbilityAxes", Dock=DockStyle.Fill, View=View.Details,
        BorderStyle=BorderStyle.None, FullRowSelect=true, MultiSelect=false, HideSelection=false };
    private readonly ListBox matches = new() { Name="AbilityMatches", Dock=DockStyle.Fill, HorizontalScrollbar=true,
        BorderStyle=BorderStyle.None, IntegralHeight=false, AccessibleName="所选指标的有效对局" };
    private readonly TextBox summary = new() { Name="AbilitySummary", Dock=DockStyle.Fill, ReadOnly=true,
        Multiline=true, ScrollBars=ScrollBars.Vertical, BorderStyle=BorderStyle.None, AccessibleName="评级与样本说明" };
    private readonly RadarPanel radar = new() { Dock=DockStyle.Fill, AccessibleName="分路能力雷达" };
    private sealed class RadarPanel : Panel { internal RadarPanel() => DoubleBuffered=true; }
    private sealed record Match(Game Game)
    {
        public override string ToString() => $"{Game.At:yyyy.MM.dd HH:mm}    {Game.Hero}    {(Game.Win?"胜":"负")}    {Game.Kills}/{Game.Deaths}/{Game.Assists}";
    }

    private readonly bool dark;
    private AbilityStage? current,prior;
    private int U(int value) => LogicalToDeviceUnits(value);

    internal AbilityRadar(AbilityHistory[] history, bool night, string scope, Action<Form,Game> open)
    {
        dark=night;
        Text="长期能力雷达    /    "+scope;
        StartPosition=FormStartPosition.CenterParent;
        ShowInTaskbar=false;
        BackColor=Studio.Background(night);
        ForeColor=Studio.Ink(night);
        League.Controls.ThemeDrawing.Caption(this,night);
        Padding=new Padding(U(12));
        var screen=Screen.FromPoint(Cursor.Position).WorkingArea;
        ClientSize=new(Math.Min(U(1000),screen.Width-40),Math.Min(U(720),screen.Height-80));
        MinimumSize=new(Math.Min(U(700),screen.Width),Math.Min(U(520),screen.Height));
        var menu = new FlowLayoutPanel { Dock=DockStyle.Top, AutoSize=true };
        foreach (var box in new[]{routes,stages})
        {
            box.Width=U(300);
            box.DropDownStyle=ComboBoxStyle.DropDownList;
            menu.Controls.Add(box);
        }
        var body = new TableLayoutPanel { Dock=DockStyle.Fill, ColumnCount=2, RowCount=2 };
        body.ColumnStyles.Add(new(SizeType.Percent,44));
        body.ColumnStyles.Add(new(SizeType.Percent,56));
        body.RowStyles.Add(new(SizeType.Percent,52));
        body.RowStyles.Add(new(SizeType.Percent,48));
        body.Controls.Add(radar,0,0);
        body.Controls.Add(axes,1,0);
        body.Controls.Add(summary,0,1);
        var evidence = new Panel { Dock=DockStyle.Fill };
        evidence.Controls.AddRange([matches,new Label { Dock=DockStyle.Top, Text="选择指标查看有效原局，双击或按回车复盘",Height=U(28) }]);
        body.Controls.Add(evidence,1,1);
        Controls.AddRange([body,menu]);
        foreach (Control control in new Control[]{routes,stages,axes,summary,matches,radar})
        {
            control.BackColor=Studio.Sheet(night);
            control.ForeColor=ForeColor;
        }
        foreach (var (name,width) in new[]{("指标",124),("均值",72),("场数",52),("评级",60),("上期",60),("变化",66)})
            axes.Columns.Add(name,U(width));
        void FitHeader()
        {
            int used=axes.Columns.Cast<ColumnHeader>().Take(5).Sum(c=>c.Width);
            int width=Math.Max(U(66),axes.ClientSize.Width-used);
            if(axes.Columns[5].Width!=width)axes.Columns[5].Width=width;
        }
        axes.ClientSizeChanged+=(_,_)=>FitHeader();
        Load+=(_,_)=>FitHeader();
        radar.Paint+=(_,e)=>DrawRadar(e.Graphics);
        axes.SelectedIndexChanged+=(_,_)=>ShowGames();
        void Open()
        {
            if (matches.SelectedItem is Match selected) open(this,selected.Game);
        }
        matches.DoubleClick+=(_,_)=>Open();
        matches.KeyDown+=(_,e)=>{if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;Open();}};
        routes.SelectedIndexChanged+=(_,_)=>
        {
            stages.Items.Clear();
            if (routes.SelectedItem is not AbilityHistory row) return;
            stages.Items.Add(row.Current);
            if (row.Prior.Games.Length>0) stages.Items.Add(row.Prior);
            if (row.Best!=null) stages.Items.Add(row.Best);
            stages.Items.AddRange(row.Seasons);
            stages.SelectedIndex=0;
        };
        stages.SelectedIndexChanged+=(_,_)=>DisplayStage();
        routes.Items.AddRange(history);
        if (history.Length>0) routes.SelectedIndex=0;
        else summary.Text="暂无可分析的记录。请选择有已知模式与明确分路的有效对局。";
        Shown+=(_,_)=>ShowGames();
    }

    private static string Score(double? value) => value?.ToString("0.#") ?? "—";
    private static string Delta(double? value) => value?.ToString("+0.#;-0.#;0") ?? "—";

    private void DisplayStage()
    {
        if (routes.SelectedItem is not AbilityHistory route || stages.SelectedItem is not AbilityStage selected) return;
        current=selected;
        int index=Array.IndexOf(route.Seasons,selected);
        prior=selected==route.Current ? route.Prior : index>=0 && index+1<route.Seasons.Length ? route.Seasons[index+1] : null;
        string weakness=selected.Weakness is { } weak ? $"相对短板    {weak.Metric}（{Score(weak.Score)}）" :
            selected.Rating==null ? "不足三项有效评级，暂不分析短板。" : "暂无低于 40 的短板。";
        var best=route.Best;
        summary.Text=$"{selected.Dates}    ·    {selected.Grade}\r\n个人评级 {Score(selected.Rating)}    较上期 {Delta(selected.Change(prior))}\r\n"+
            $"KDA 标准差 {Score(selected.Spread)}    上期 {Score(prior?.Spread)}（越低越稳定）\r\n{weakness}\r\n\r\n"+
            (best==null ? "暂无与近期维度一致的完整十场组。" :
            $"历史最佳十场组    {best.Dates}    {Score(best.Rating)}\r\n本期较最佳 {Delta(selected.Change(best))}")+
            "\r\n\r\n实线为所选阶段，虚线为上期或上一赛季。可在上方切换赛季，未划分时按自然年。\r\n"+
            "同一模式、分路下，每场按本人历史百分位计分，并列取中点，死亡逆向。每项历史满 10 场、阶段满 5 场才评分。至少三项等权平均，维度一致才比较总分。低于 40、达到 60 分别提示偏低、偏高，不代表段位。\r\n"+
            "近期与上期各至多 20 场。最佳按从新到旧每 10 场分组。对线只用满 15 分钟的结算差值。";
        axes.BeginUpdate();
        axes.Items.Clear();
        for (int i=0;i<selected.Axes.Length;i++)
        {
            var a=selected.Axes[i];
            var previous=prior?.Axes[i].Score;
            axes.Items.Add(new ListViewItem([a.Metric,a.Value,a.Games.Length.ToString(),Score(a.Score),Score(previous),Delta(a.Score-previous)]){Tag=a});
        }
        int first=Array.FindIndex(selected.Axes,a=>a.Games.Length>0);
        if(first>=0) axes.Items[first].Selected=true;
        axes.EndUpdate();
        ShowGames();
        radar.Invalidate();
    }

    private void ShowGames()
    {
        matches.BeginUpdate();
        matches.Items.Clear();
        if (axes.SelectedItems.Count>0 && axes.SelectedItems[0].Tag is AbilityAxis axis)
            matches.Items.AddRange(axis.Games.Select(g=>new Match(g)).ToArray());
        matches.EndUpdate();
    }

    private void DrawRadar(Graphics g)
    {
        if(current==null)return;
        g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        int x=radar.Width/2,y=radar.Height/2,r=Math.Min(x-U(52),y-U(32));
        if(r<U(18))return;
        int n=current.Axes.Length;
        Point PointAt(int i,double radius)
        {
            double angle=i*Math.Tau/n-Math.PI/2;
            return new(x+(int)(Math.Cos(angle)*radius),y+(int)(Math.Sin(angle)*radius));
        }
        using var guide=new Pen(Studio.Line(dark));
        foreach(var fraction in new[]{.25,.5,.75,1})
            g.DrawPolygon(guide,Enumerable.Range(0,n).Select(i=>PointAt(i,r*fraction)).ToArray());
        for(int i=0;i<n;i++)
        {
            g.DrawLine(guide,new Point(x,y),PointAt(i,r));
            var p=PointAt(i,r+U(18));
            TextRenderer.DrawText(g,current.Axes[i].Name,Font,new Rectangle(p.X-U(28),p.Y-U(13),U(56),U(26)),ForeColor,
                TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
        }
        void Draw(AbilityStage stage,Color color,bool dashed)
        {
            using var pen=new Pen(color,U(2));
            if(dashed)pen.DashStyle=System.Drawing.Drawing2D.DashStyle.Dash;
            for(int i=0;i<n;i++)
            {
                if(stage.Axes[i].Score is not double value)continue;
                var point=PointAt(i,r*value/100);
                g.DrawEllipse(pen,point.X-U(3),point.Y-U(3),U(6),U(6));
                if(stage.Axes[(i+1)%n].Score is double next)
                    g.DrawLine(pen,point,PointAt((i+1)%n,r*next/100));
            }
        }
        if(prior!=null)Draw(prior,Studio.Muted(dark),true);
        Draw(current,Studio.Accent(dark),false);
    }
}
