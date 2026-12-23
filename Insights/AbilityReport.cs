namespace League.Insights;

internal sealed record AbilityValue(string Area,string Name,string Unit,bool Lower,double? Current,int N,double? Prior,int PriorN,
    long[] Games,double?[] Curve)
{
    internal double? Change=>N>=5 && PriorN>=5 ? (Current-Prior)*(Lower ? -1:1) : null;
    internal string Display(double? value)=>value is double n ? $"{n:0.##}{Unit}" : "—";
    internal string Trend=>Change is double delta ? Math.Abs(delta)<.005 ? "持平" :
        (delta>0 ? "改善 " : "回落 ")+Math.Abs(delta).ToString("0.##")+(Unit=="%"?" 个百分点":Unit) : "对照不足";
}

internal sealed record AbilityReport(AbilityValue[] Metrics)
{
    internal static AbilityReport Evaluate(Game[] current,Game[] before,Dictionary<long,Timeline> timelines)
    {
        var metrics=new List<AbilityValue>();
        var all=before.Concat(current).DistinctBy(g=>g.Id).OrderBy(g=>g.At).TakeLast(200).ToArray();
        TimelineFrame? Lane(Game g)=>g.Seconds>=900 && timelines.TryGetValue(g.Id,out var line) && line.Matches(g) ?
            line.Frames.FirstOrDefault(f=>f.Time==900 && f.Opponent!=null) : null;
        IEnumerable<Moment> Events(Game g,MomentKind kind)=>timelines.TryGetValue(g.Id,out var line) && line.Matches(g) ?
            line.Events.Where(e=>e.Kind==kind && e.Time<=g.Seconds) : [];
        double? Participation(Game g,MomentKind kind)
        {
            var known=Events(g,kind).Where(m=>m.Involved.HasValue && (kind!=MomentKind.目标 || m.AlliedObjective==true)).ToArray();
            return known.Length==0?null:known.Average(m=>m.Involved==true ? 100d:0);
        }
        void Add(string area,string name,Func<Game,double?> read,string unit="",bool lower=false,bool spread=false)
        {
            double[] Values(Game[] items)=>items.Select(read).OfType<double>().Where(double.IsFinite).ToArray();
            double? Measure(double[] values)
            {
                if(values.Length==0 || spread && values.Length<3) return null;
                double mean=values.Average();
                return spread?Math.Sqrt(values.Average(x=>(x-mean)*(x-mean))):mean;
            }
            var first=Values(current);
            var prior=Values(before);
            var curve=all.Chunk(10).Select(group=>Measure(Values(group))).ToArray();
            metrics.Add(new(area,name,unit,lower,Measure(first),first.Length,Measure(prior),prior.Length,
                current.Where(g=>read(g) is double x && double.IsFinite(x)).Select(g=>g.Id).ToArray(),curve));
        }
        Add("对线","15分钟经济差",g=>g.Seconds>=900 ? g.GoldDiffAt15??Lane(g)?.GoldLead : null);
        Add("对线","15分钟补刀差",g=>Lane(g)?.CsLead);
        Add("对线","15分钟经验差",g=>Lane(g)?.XpLead);
        Add("生存","每30分钟死亡",g=>Coach.Read(CoachStat.每30分钟死亡,g),"次",true);
        Add("生存","首次死亡时间",g=>Events(g,MomentKind.死亡).MinBy(e=>e.Time)?.Time/60d,"分");
        Add("输出","伤害占比",g=>g.DamageShare*100,"%");
        Add("输出","分均英雄伤害",g=>g.ChampionDamage*60d/g.Seconds);
        Add("团战","参团率",g=>Coach.Read(CoachStat.参团率,g)*100,"%");
        Add("团战","估算团战参与",g=>Participation(g,MomentKind.团战),"%");
        Add("运营","分均经济",g=>g.GoldMin);
        Add("运营","分均目标伤害",g=>g.Objectives);
        Add("运营","己方资源参与",g=>Participation(g,MomentKind.目标),"%");
        Add("视野","分均视野分",g=>g.VisionMin);
        Add("视野","每30分钟插眼",g=>g.WardsPlaced*1800d/g.Seconds);
        Add("视野","每30分钟排眼",g=>g.WardsKilled*1800d/g.Seconds);
        Add("稳定性","KDA 标准差",g=>g.Kda,"",true,true);
        Add("英雄经验","胜率",g=>g.Win ? 100:0,"%");
        Add("英雄经验","场均 KDA",g=>g.Kda);
        return new([..metrics]);
    }
}

internal static class Trainer
{
    internal static PracticePlan? Propose(IEnumerable<Game> games,DateTime now,int hero=0)
    {
        var candidates=games.Where(g=>g.Id>0 && g.Queue>0 && g.Role is not ("" or "未知")
            && g.Seconds is >=300 and <=21600 && g.At<=now && (hero==0 || g.ChampionId==hero))
            .DistinctBy(g=>g.Id).OrderByDescending(g=>g.At).ToArray();
        if(candidates.Select(g=>g.OwnerId).Distinct().Skip(1).Any()) return null;
        var groups=candidates.Take(40).GroupBy(g=>(g.Queue,g.Role)).OrderByDescending(g=>g.Count());
        foreach(var scope in groups)
        {
            var rows=candidates.Where(g=>(g.Queue,g.Role)==scope.Key).Take(40).ToArray();
            int n=Math.Min(20,rows.Length/2);
            if(n<5) continue;
            var group=Coach.Compare(scope.Key.Queue,scope.Key.Role,rows[..n],rows[n..(2*n)]);
            var focus=group.Metrics.Where(m=>m.Samples>=5 && m.PreviousSamples>=5 && m.Change<0).MinBy(m=>m.Change);
            if(focus!=null && PracticePlan.Create(group,hero,now,focus.Stat) is {} plan)
                return plan with {Period=TrainingPeriod.未来七天};
        }
        return null;
    }

    internal static string CheckGame(Game game,Goals goals)
    {
        var results=new List<string>();
        foreach(var plan in goals.Active)
            if(plan.SamplesIn([game],DateTime.Now).FirstOrDefault() is {Game:not null,Value:var value})
                results.Add($"{plan.Stat} {plan.Format(value)} · {(plan.Meets(value)?"单局达标":"单局未达标")}");
        return string.Join("   /   ",results);
    }

    internal static string Digest(IReadOnlyList<Game> games,Goals goals,DateTime now,bool weekly)
    {
        var start=weekly?now.Date.AddDays(-((int)now.DayOfWeek+6)%7):now.Date;
        var sample=games.Where(g=>g.At>=start && g.At<=now).ToArray();
        var lines=new List<string>{$"{(weekly?"本周":"今日")}    {sample.Length} 场  ·  {sample.Count(g=>g.Win)} 胜    {sample.Count(g=>!g.Win)} 负"};
        foreach(var plan in goals.Active.Concat(goals.History).Where(p=>p.Started<=now && p.Until>start))
        {
            var (n,mean)=plan.Track(sample,now);
            if(mean==null) continue;
            var change=plan.Samples>0?$"   较基线 {plan.Format(mean.Value-plan.Baseline)}":"";
            lines.Add($"{plan.Role} · {plan.Objective}    {n} 场均值 {plan.Format(mean.Value)}{change}   "+
                (n<3?"不足 3 场":plan.Meets(mean.Value)?"达标":"未达标"));
        }
        if(lines.Count==1) lines.Add("本期尚无匹配训练目标的有效对局。");
        return string.Join("\r\n",lines);
    }
}
