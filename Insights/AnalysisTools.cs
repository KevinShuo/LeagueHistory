using Newtonsoft.Json;

namespace League.Insights;

internal sealed record Exchange(string Question,InsightQuery Query,string Answer);
internal sealed record Conversation(Guid Id,DateTime Updated,Exchange[] Turns)
{
    [JsonIgnore] public bool Valid=>Id!=Guid.Empty && Turns is { Length:>0 and <=30 } &&
        Turns.All(x=>x is {Question.Length:>0 and <=180,Answer.Length:<=4000,Query.Count:>=1 and <=200,
            Query.Days:>=-5 and <=200,Query.Limit:>=0 and <=200,Query.MinSamples:>=0 and <=200,
            Query.Role.Length:<=100} && Enum.IsDefined(x.Query.Topic));
    public override string ToString()=>$"{Updated:MM-dd HH:mm}  ·  {Turns.Length} 轮    {Turns[0].Question}";
}

internal sealed partial class Archive
{
    internal List<Conversation> Conversations(string owner)=>Read<Conversation>(owner,"conversation")
        .Where(c=>c.Valid).OrderByDescending(c=>c.Updated).ToList();

    internal void SaveConversation(Profile profile,Conversation chat)
    {
        if(!chat.Valid) throw new InvalidDataException();
        using var db=Open();
        using var cmd=db.CreateCommand();
        cmd.CommandText="""
            INSERT OR REPLACE INTO records(owner,kind,id,payload)
            SELECT $p,'conversation',$id,$content WHERE EXISTS
            (SELECT 1 FROM records WHERE owner=$p AND kind='profile')
            """;
        cmd.Parameters.AddWithValue("$p",profile.Key);
        cmd.Parameters.AddWithValue("$id",chat.Id.ToString("N"));
        cmd.Parameters.AddWithValue("$content",JsonConvert.SerializeObject(chat));
        if(cmd.ExecuteNonQuery()!=1)throw new InvalidDataException("账号档案已删除。");
    }

    internal void DeleteConversation(Profile profile,Guid id)
    {
        using var db=Open();
        using var cmd=db.CreateCommand();
        cmd.CommandText="DELETE FROM records WHERE owner=$p AND kind='conversation' AND id=$id";
        cmd.Parameters.AddWithValue("$p",profile.Key);
        cmd.Parameters.AddWithValue("$id",id.ToString("N"));
        cmd.ExecuteNonQuery();
    }

    internal List<ReviewJournal> Annotations(Profile p,Game[] games)
    {
        var byId=games.Where(g=>OwnsMatch(p,g)).DistinctBy(g=>g.Id).ToDictionary(g=>g.Id);
        return ByIds<ReviewJournal>(p.Key,"review",JsonConvert.SerializeObject(byId.Keys.Select(id=>id.ToString())))
            .Where(j=>byId.TryGetValue(j.Match,out var g) && j.Valid(g)).ToList();
    }
}

internal sealed record ToolAnswer(string Text,long[] Ids);

internal static class AnalysisTools
{
    internal static bool NeedsTimeline(string input) => input == "phases" ||
        new[]{"死亡","阵亡","死在"}.Any(input.Contains) &&
        new[]{"阶段","时间","几分钟","时段","前期","中期","后期"}.Any(input.Contains);

    internal static ToolAnswer DeathPhases(Archive db,Profile profile,Game[] games)
    {
        var sample = games.DistinctBy(g=>g.Id).Order(ArchiveDelta.GameOrder).Take(50).ToArray();
        var timelines = db.ReadTimelines(profile,sample);
        var deaths = timelines.SelectMany(pair => pair.Value.Events
            .Where(e=>e.Kind==MomentKind.死亡 && e.Time<=pair.Value.Duration)
            .Select(e=>(Id:pair.Key,e.Time))).Distinct().ToArray();
        string coverage=$"最近 {sample.Length} 场中有 {timelines.Count} 场本地时间线。";
        if (deaths.Length==0) return new(coverage+"没有可定位的死亡事件，请先在复盘中读取时间线。",[]);
        var phases=deaths.GroupBy(d=>d.Time switch { <900=>0,<1800=>1,_=>2 })
            .OrderByDescending(g=>g.Count()).ThenBy(g=>g.Key).ToArray();
        string[] labels=["15 分钟前","15 至 30 分钟前","30 分钟起"];
        int peak=phases[0].Count();
        var ids=phases.TakeWhile(p=>p.Count()==peak).SelectMany(p=>p).Select(d=>d.Id).ToHashSet();
        return new(coverage+"仅统计有记录的事件，各阶段时长不同，不能当作死亡率。\n"+
            string.Join("    ",phases.Select(p=>$"{labels[p.Key]}  {p.Count()} 次"))+
            "\n关联对局取次数最多的阶段，含并列。",sample.Where(g=>ids.Contains(g.Id)).Select(g=>g.Id).ToArray());
    }

    internal static ToolAnswer TrainingResults(Goals goals,Game[] games,DateTime now)
    {
        var results = goals.Active.Concat(goals.History).Distinct().OrderByDescending(p=>p.Started)
            .Select(p=>(Plan:p,Rows:p.SamplesIn(games,now).ToArray())).Where(x=>x.Rows.Length>0).Take(8).ToArray();
        if (results.Length==0) return new("当前范围内没有和训练计划匹配的样本。可先采纳计划，再完成同模式、同分路对局。",[]);
        var lines = results.Select(x =>
        {
            var p=x.Plan;
            double mean=x.Rows.Average(s=>s.Value);
            string status=x.Rows.Length<3 ? "未满 3 场" : p.Meets(mean) ? "达标" : "未达标";
            string baseline=p.Samples>0 ? $"基线 {p.Format(p.Baseline)} → " : "";
            string hero=p.HeroId==0 ? "全部英雄" : x.Rows[0].Game.Hero;
            return $"{p.Started:MM-dd} · {x.Rows[0].Game.Mode} · {p.Role} · {hero} · {p.Objective}    {baseline}{p.Format(mean)}（{x.Rows.Length} 场）{status}";
        });
        return new("仅核对当前筛选范围内、采纳后且在计划周期内的样本，最多列出最近 8 项。\n"+
            string.Join("\n",lines),results.SelectMany(x=>x.Rows).Select(s=>s.Game.Id).Distinct().ToArray());
    }

    internal static ToolAnswer Answer(Archive db,Profile profile,InsightReport report,string input)
    {
        bool Has(params string[] terms)=>terms.Any(input.Contains);
        var games=report.Games.Where(g=>Game.Known(g.OwnerId) && profile.Key.EndsWith("/"+g.OwnerId,StringComparison.Ordinal)).ToArray();
        if(games.Length==0) return new("当前条件下暂无可核对的对局。",[]);
        if (input=="training" || Has("训练","计划","目标") && Has("效果","达标","进步","改善","完成","总结","有用"))
            return TrainingResults(db.Training(profile.Key),games,DateTime.Now);
        if (NeedsTimeline(input)) return DeathPhases(db,profile,games);
        if (Has("短板","最大的问题","弱项","掉分","最差"))
        {
            var weak=report.Groups.SelectMany(g=>g.Metrics.Where(m=>m.Change<0).Select(m=>(Group:g,Metric:m)))
                .OrderBy(x=>x.Metric.Change).FirstOrDefault();
            if (weak.Group==null) return new("暂无可确认的回落。需要同模式同分路两期各 3 场有效样本，且上期均值大于零。",[]);
            var rows=games.Where(g=>g.Queue==weak.Group.Queue && g.Role==weak.Group.Role && Coach.Read(weak.Metric.Stat,g)!=null);
            return new($"相对上期回落最多    {weak.Group}\n{weak.Metric.Describe()}\n{weak.Metric.Practice}\n只比较个人历史，无法据此认定输因。",
                rows.Select(g=>g.Id).ToArray());
        }
        if (Has("复盘","回看") && games.All(g=>g.Win))
            return new($"本期 {games.Length} 场均为胜局。可核对优势转化和资源事件。",games.Select(g=>g.Id).ToArray());
        if(Has("死亡","阵亡","死因","怎么死"))
        {
            var marks=db.Annotations(profile,games).SelectMany(j=>j.Marks.Where(m=>m.Cause.HasValue)
                .Select(m=>(j.Match,m.Cause))).GroupBy(x=>x.Cause).OrderByDescending(g=>g.Select(x=>x.Match).Distinct().Count()).ToArray();
            if(marks.Length==0) return new("还没有标注死亡原因。可在复盘工作台标注后追问。以下提供死亡较多的对局。",
                games.OrderByDescending(g=>g.Deaths*1800d/g.Seconds).Take(5).Select(g=>g.Id).ToArray());
            var marked=marks[0].Select(x=>x.Match).Distinct().ToArray();
            return new($"手动标注中最常见的是{marks[0].Key}，共 {marks[0].Count()} 次，涉及 {marked.Length} 场。仅统计已分类的死亡。",marked);
        }
        if(Has("对线","补刀","lane"))
        {
            var selected=games.GroupBy(g=>(g.Queue,g.Role)).MaxBy(g=>g.Count())!;
            var baseline=report.Previous.Where(g=>(g.Queue,g.Role)==selected.Key).ToArray();
            static string Mean(IEnumerable<Game> rows)
            {
                var values=rows.Select(g=>g.GoldDiffAt15).OfType<double>().ToArray();
                return values.Length==0?"无样本":$"{values.Average():+0;-0;0} 金（{values.Length} 场）";
            }
            return new($"{selected.First().Mode} · {selected.Key.Role}    15 分钟经济差    本期 {Mean(selected)}，对照 {Mean(baseline)}。"+
                "更多补刀差与经验差可在能力分析中查看。",selected.Where(g=>g.GoldDiffAt15!=null).Select(g=>g.Id).ToArray());
        }
        if(Has("复盘","回看","哪几场","losses","连败","为什么","总是输"))
        {
            var lost=games.Where(g=>!g.Win).OrderByDescending(g=>g.Deaths*1800d/g.Seconds).Take(5).ToArray();
            if(lost.Length==0)return new("本期没有失利对局。",[]);
            return new("失利中按每 30 分钟死亡次数由高到低回看，不能仅凭此指标判定输因。\n"+
                string.Join("    ",lost.Select(g=>$"{g.At:MM-dd} {g.Hero}  {g.Deaths*1800d/g.Seconds:F1} 次")),lost.Select(g=>g.Id).ToArray());
        }
        if(Has("上分","适合","英雄池","推荐英雄"))
        {
            var top=games.GroupBy(g=>(g.Queue,g.Role,g.ChampionId)).Where(g=>g.Key.ChampionId>0 && g.Count()>=5)
                .MaxBy(g=>(g.Count(x=>x.Win)+2d)/(g.Count()+4));
            return top==null ? new("同模式同分路下没有满 5 场的英雄。",[]) :
                new($"可优先复习 {top.First().Hero} · {top.First().Mode} {top.Key.Role}，{top.Count()} 场 {top.Count(g=>g.Win)} 胜。按胜负各加 2 场平滑排序，不预测下一局。",top.Select(g=>g.Id).ToArray());
        }
        return new(report.Detail,games.Select(g=>g.Id).ToArray());
    }
}
