using League.Controls;
using League.Models;

namespace League.Insights;

internal sealed class AbilityDesk : Form
{
    private sealed record Option(int Id,string Label) { public override string ToString()=>Label; }
    private readonly FormMain host;
    private readonly Archive archive;
    private readonly Profile profile;
    private readonly Game[] games;
    private readonly SeasonMark[] seasons;
    private readonly ComboBox period=new(),lane=new(),queue=new(),champion=new(),compare=new();
    private readonly Label status=new(){AutoEllipsis=true,Dock=DockStyle.Top,TextAlign=ContentAlignment.MiddleLeft};
    private readonly ListView grid=new MetricGrid {Dock=DockStyle.Fill,View=View.Details,FullRowSelect=true,
        MultiSelect=false,HideSelection=false,BorderStyle=BorderStyle.None};
    private readonly ListBox evidence=new(){Dock=DockStyle.Fill,HorizontalScrollbar=true,BorderStyle=BorderStyle.None};
    private readonly TextBox digest=new(){Dock=DockStyle.Fill,Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical,BorderStyle=BorderStyle.None};
    private readonly Panel chart=new CurvePanel {Dock=DockStyle.Fill};
    private sealed class CurvePanel:Panel {internal CurvePanel()=>DoubleBuffered=true;}
    private readonly Button apply;
    private PracticePlan? suggestion;
    private Game[] current=[];
    private int generation;
    internal Exception? LoadFailure {get;private set;}
    private int D(int px)=>LogicalToDeviceUnits(px);
    private AbilityValue? Selected=>grid.SelectedItems.Count==0?null:grid.SelectedItems[0].Tag as AbilityValue;

    internal AbilityDesk(FormMain host,Archive archive,Profile profile,ArchiveData data)
    {
        this.host=host;this.archive=archive;this.profile=profile;
        games=data.Games.Where(g=>profile.Key.EndsWith("/"+g.OwnerId,StringComparison.Ordinal) &&
            g.Id>0 && g.Seconds is >=300 and <=21600 && g.At<=DateTime.Now).DistinctBy(g=>g.Id).OrderByDescending(g=>g.At).ToArray();
        seasons=archive.Seasons(profile.Key).OrderByDescending(s=>s.Start).ToArray();
        Text="能力分析与训练总结    /    "+profile.Label;
        StartPosition=FormStartPosition.CenterParent;
        ShowInTaskbar=false;
        var screen=Screen.FromControl(host).WorkingArea;
        ClientSize=new(Math.Min(D(1120),screen.Width-40),Math.Min(D(790),screen.Height-80));
        MinimumSize=new(Math.Min(D(810),screen.Width),Math.Min(D(600),screen.Height));
        BackColor=Studio.Background(host.NightMode);ForeColor=Studio.Ink(host.NightMode);
        ThemeDrawing.Caption(this,host.NightMode);
        Padding=new Padding(D(14));
        var tools=new FlowLayoutPanel {Dock=DockStyle.Top,AutoSize=true};
        var body=new TableLayoutPanel {Dock=DockStyle.Fill,RowCount=2,ColumnCount=2};
        body.ColumnStyles.Add(new(SizeType.Percent,65));body.ColumnStyles.Add(new(SizeType.Percent,35));
        body.RowStyles.Add(new(SizeType.Percent,62));body.RowStyles.Add(new(SizeType.Percent,38));
        var right=new Panel{Dock=DockStyle.Fill};
        var footer=new FlowLayoutPanel {Dock=DockStyle.Bottom,AutoSize=true};
        apply=Review.ActionButton(footer,"采纳七天建议");
        apply.Click+=(_,_)=>Adopt();
        Review.ActionButton(footer,"私人教练").Click+=(_,_)=>{Training.Show(host,archive,profile,data);RefreshReport();};
        right.Controls.AddRange([digest,footer]);
        body.Controls.Add(grid,0,0);body.Controls.Add(right,1,0);body.Controls.Add(chart,0,1);
        var detail=new Panel {Dock=DockStyle.Fill};
        detail.Controls.AddRange([evidence,new Label{Text="当前指标的有效对局  ·  双击复盘",Dock=DockStyle.Top,Height=D(28)}]);
        body.Controls.Add(detail,1,1);
        status.Height=D(48);status.ForeColor=Studio.Accent(host.NightMode);
        Controls.AddRange([body,status,tools]);
        foreach(Control c in new Control[]{grid,digest,chart,evidence,period,lane,queue,champion,compare})
        {c.BackColor=Studio.Sheet(host.NightMode);c.ForeColor=ForeColor;}
        foreach(var (label,w) in new[]{("能力",84),("指标",145),("本期",93),("对照",93),("样本",91),("变化",144)})
            grid.Columns.Add(label,D(w));
        void List(ComboBox box,object[] options,int width)
        {
            box.DropDownStyle=ComboBoxStyle.DropDownList;box.Width=D(width);
            box.Items.AddRange(options);box.SelectedIndex=0;
            box.SelectedIndexChanged+=(_,_)=>RefreshReport();
            tools.Controls.Add(box);
        }
        List(period,["最近 20 场","最近 50 场","近 30 天","本月","全部历史",..seasons.Select(s=>"赛季 · "+s.Name)],156);
        List(queue,[new Option(0,"全部模式"),..games.DistinctBy(g=>g.Queue).Select(g=>new Option(g.Queue,g.Mode))],147);
        List(lane,["全部分路",..games.Select(g=>g.Role).Distinct()],113);
        var heroes=games.Where(g=>g.ChampionId>0).DistinctBy(g=>g.ChampionId).Select(g=>new Option(g.ChampionId,g.Hero)).ToArray();
        List(champion,[new Option(0,"全部英雄"),..heroes],126);
        List(compare,[new Option(0,"对照 · 上期"),..heroes.Select(h=>new Option(h.Id,"对照 · "+h.Label)),
            ..new[]{"上路","打野","中路","下路","辅助"}.Select((s,i)=>new Option(-i-1,"对照 · "+s))],160);
        var radar=Review.ActionButton(tools,"长期能力雷达");
        radar.Name="OpenAbilityRadar";
        radar.Click+=async (_,_)=>
        {
            int q=((Option)queue.SelectedItem!).Id,h=((Option)champion.SelectedItem!).Id;
            string role=lane.SelectedIndex==0?"":lane.Text;
            string scope=$"全部历史 · {queue.Text} · {lane.Text} · {champion.Text}";
            radar.Enabled=false;
            try
            {
                var history=await Task.Run(()=>AbilityHistory.Build(games.Where(g=>(q==0||g.Queue==q) &&
                    (h==0||g.ChampionId==h) && (role==""||g.Role==role)),seasons,DateTime.Now));
                if(IsDisposed || Disposing)return;
                using var window=new AbilityRadar(history,host.NightMode,scope,
                    (owner,g)=>Review.Show(host,g,games,host.Live(profile),archive,profile,owner));
                window.ShowDialog(this);
            }
            catch(Exception ex)
            {
                Infrastructure.AppEvents.Failed("ability.history",ex);
                if(!IsDisposed)status.Text="无法读取长期能力数据，请检查本地档案。";
            }
            finally { if(!IsDisposed) radar.Enabled=true; }
        };
        grid.SelectedIndexChanged+=(_,_)=>ShowMetric();
        chart.Paint+=(_,e)=>DrawCurve(e.Graphics);
        evidence.DoubleClick+=(_,_)=>
        {
            if(evidence.SelectedItem is Match item) Review.Show(host,item.Game,games,host.Live(profile),archive,profile,this);
        };
        Shown+=(_,_)=>RefreshReport();
    }

    private sealed record Match(Game Game)
    {
        public override string ToString()=>$"{Game.At:MM-dd HH:mm}    {Game.Hero}   {Game.Role}    {(Game.Win?"胜":"负")}   {Game.Kills}/{Game.Deaths}/{Game.Assists}";
    }

    private async void RefreshReport()
    {
        int ticket=++generation;
        try
        {
            int q=((Option)queue.SelectedItem!).Id,hero=((Option)champion.SelectedItem!).Id,mode=period.SelectedIndex;
            var alternative=(Option)compare.SelectedItem!;
            string role=lane.SelectedIndex==0?"":lane.Text;
            Game[] Filter(int h,string r)=>games.Where(g=>(q==0||g.Queue==q) && (r==""||g.Role==r) &&
                (h==0||g.ChampionId==h)).ToArray();
            var scope=Filter(hero,role);
            var other=alternative.Id==0?scope:Filter(alternative.Id>0?alternative.Id:hero,
                alternative.Id<0?alternative.Label.Split(' ')[^1]:role);
            var today=DateTime.Today;
            var month=new DateTime(today.Year,today.Month,1);
            DateTime start=mode switch{2=>today.AddDays(-29),3=>month,>=5=>seasons[mode-5].Start,_=>DateTime.MinValue};
            DateTime end=mode>5?seasons[mode-6].Start:today.AddDays(1);
            var priorStart=mode switch {2=>start.AddDays(-30),3=>start.AddMonths(-1),
                >=5 when mode-4<seasons.Length=>seasons[mode-4].Start,_=>DateTime.MinValue};
            int n=mode==0?20:50;
            Game[] Window(Game[] set)=>mode<2 ? set.Take(n).ToArray() : set.Where(g=>g.At>=start && g.At<end).ToArray();
            current=Window(scope);
            var previous=alternative.Id!=0?Window(other):mode<2?scope.Skip(n).Take(n).ToArray():
                other.Where(g=>g.At>=priorStart && g.At<start).ToArray();
            status.Text="正在汇总对局与已保存的时间线…";
            grid.Items.Clear();evidence.Items.Clear();digest.Clear();apply.Enabled=false;
            var sample=current;
            var result=await Task.Run(()=>
            {
                var timeline=archive.ReadTimelines(profile,sample.Take(100).Concat(previous.Take(100)));
                return (Report:AbilityReport.Evaluate(sample,previous,timeline),Count:timeline.Count);
            });
            if(IsDisposed || ticket!=generation) return;
            status.Text=$"本期 {sample.Length} 场   /   对照 {previous.Length} 场   ·   两组各满 5 个有效样本显示变化   ·   时间线 {result.Count} 份（各取最近 100 场）\r\n"+
                "选指标看曲线和原局。场均统计跳过缺失值，KDA 标准差越低越稳定。跨分路和英雄对照受样本构成影响。";
            grid.BeginUpdate();
            foreach(var m in result.Report.Metrics)
                grid.Items.Add(new ListViewItem([m.Area,m.Name,m.Display(m.Current),m.Display(m.Prior),$"{m.N} / {m.PriorN}",m.Trend]){Tag=m});
            grid.EndUpdate();
            int first=Array.FindIndex(result.Report.Metrics,m=>m.Current.HasValue && m.Games.Length>0);
            var item=grid.Items[Math.Max(0,first)];
            item.Selected=true;
            item.EnsureVisible();
            ShowMetric();
            var goals=archive.Training(profile.Key);
            var now=DateTime.Now;
            suggestion=Trainer.Propose(scope,now,hero);
            apply.Enabled=suggestion!=null;
            string proposal=suggestion==null?"同模式同分路的可比样本不足或无明确回落。":
                $"{GameMod.GetModeName(suggestion.Queue)} · {suggestion.Role}   {suggestion.Objective}\r\n{suggestion.Practice}";
            digest.Text="近期薄弱项    /    当前筛选最近两组，最多各 20 场\r\n"+proposal+
                "\r\n\r\n全档案训练总结\r\n"+Trainer.Digest(games,goals,now,false)+"\r\n\r\n"+Trainer.Digest(games,goals,now,true);
        }
        catch(Exception ex)
        {
            LoadFailure=ex;
            Infrastructure.AppEvents.Failed("ability.read",ex);
            if(!IsDisposed && ticket==generation) status.Text="无法读取能力资料，请检查本地档案。";
        }
    }

    private void Adopt()
    {
        if(suggestion==null) return;
        try
        {
            var goals=archive.Training(profile.Key);
            if(Training.HasSevenDays(goals,suggestion) && Notice.Show(this,"已有同指标的七天计划，归档后重新开始？","替换计划",
                MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
            Training.Adopt(archive,profile,suggestion with {Started=DateTime.Now});
            status.Text="已加入私人教练。后续对局按相同模式、分路与英雄范围跟踪。";
            apply.Enabled=false;
        }
        catch(Exception ex){Infrastructure.AppEvents.Failed("ability.adopt",ex);status.Text="计划未保存，请检查档案权限。";}
    }

    private void ShowMetric()
    {
        chart.Invalidate();
        evidence.Items.Clear();
        if(Selected is not {} item)return;
        var ids=item.Games.ToHashSet();
        evidence.BeginUpdate();
        foreach(var game in current.Where(g=>ids.Contains(g.Id)))evidence.Items.Add(new Match(game));
        evidence.EndUpdate();
    }

    private void DrawCurve(Graphics g)
    {
        if(Selected is not {} row)return;
        var valid=row.Curve.OfType<double>().ToArray();
        var plot=Rectangle.Inflate(chart.ClientRectangle,-D(28),-D(45));
        if(plot.Width<1||plot.Height<1)return;
        var title=valid.Length==0?"此指标暂无有效样本":$"{row.Name}    /    两组去重后最近 200 场，按时间每 10 场一组，尾组可不足 10 场";
        TextRenderer.DrawText(g,title,Font,new Point(D(10),D(8)),ForeColor);
        if(valid.Length==0)return;
        g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        double min=valid.Min(),span=valid.Max()-min;
        using var pen=new Pen(Studio.Accent(host.NightMode),D(2));
        Point? last=null;
        for(int i=0;i<row.Curve.Length;i++)
        {
            if(row.Curve[i] is not double v){last=null;continue;}
            var point=new Point(plot.Left+i*plot.Width/Math.Max(1,row.Curve.Length-1),
                plot.Bottom-(int)(plot.Height*(span==0?.5:(v-min)/span)));
            if(last!=null) g.DrawLine(pen,last.Value,point);
            g.DrawEllipse(pen,point.X-D(3),point.Y-D(3),D(6),D(6));
            if(i==0 || i==row.Curve.Length-1 || row.Curve.Length<=6)
            {
                string value=row.Display(v);
                int width=TextRenderer.MeasureText(g,value,Font).Width;
                int left=Math.Clamp(point.X-width/2,0,Math.Max(0,chart.ClientSize.Width-width));
                TextRenderer.DrawText(g,value,Font,new Point(left,point.Y+D(4)),ForeColor);
            }
            last=point;
        }
    }
}
