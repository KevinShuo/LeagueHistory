using Newtonsoft.Json;

namespace League.Insights;

internal sealed record Exchange(string Question,InsightQuery Query,string Answer);
internal sealed record Conversation(Guid Id,DateTime Updated,Exchange[] Turns)
{
    [JsonIgnore] public bool Valid=>Id!=Guid.Empty && Turns is { Length:>0 and <=30 } &&
        Turns.All(x=>x is {Question.Length:>0 and <=180,Answer.Length:<=4000,Query.Count:>=1 and <=200,
            Query.Days:>=-3 and <=200,Query.Role.Length:<=100} && Enum.IsDefined(x.Query.Topic));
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
    internal static ToolAnswer Answer(Archive db,Profile profile,InsightReport report,string input)
    {
        bool Has(params string[] terms)=>terms.Any(input.Contains);
        var games=report.Games.Where(g=>Game.Known(g.OwnerId) && profile.Key.EndsWith("/"+g.OwnerId,StringComparison.Ordinal)).ToArray();
        if(games.Length==0) return new("当前条件下暂无可核对的对局。",[]);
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
