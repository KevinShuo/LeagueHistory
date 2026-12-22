using League.Insights;

namespace League.Tests;

internal static class AssistantChecks
{
    private static void Check(bool ok, string test)
    {
        if (!ok) throw new InvalidOperationException(test);
        Console.WriteLine("PASS " + test);
    }

    internal static void Run()
    {
        var now = new DateTime(2026,12,22,19,0,0);
        var game = new Game { Id = 42, OwnerId = "private", At = now.AddMinutes(-30), Seconds = 1800,
            Queue = 420, Role = "中路", ChampionId = 1, Hero = "安妮", Deaths = 5, Participation = .5 };
        var other = game with { Id = 43 };
        var target = new PostGameTarget(42, now, []);
        Check(target.Find([other,game]) == game && target.Find([other]) == null, "赛后按对局编号匹配非首条记录");
        var unknown = new PostGameTarget(0, now, [43]);
        Check(unknown.Find([other,game]) == game && unknown.Find([game,game with {Id=44}]) == null &&
            unknown.Find([game with {At=now.AddHours(-2)}]) == null, "未知编号仅接受唯一新增且结束时间相近的战绩");
        int calls = 0;
        var result = target.WaitAsync(() => [], _ =>
        {
            calls++;
            if (calls == 1) throw new HttpRequestException();
            return Task.FromResult<IReadOnlyList<Game>>(calls == 5 ? [other, game] : []);
        }, CancellationToken.None, (_,_) => Task.CompletedTask).GetAwaiter().GetResult();
        Check(result == game && calls == 5, "异常与四次未到达后继续同步");
        using var cancel = new CancellationTokenSource();
        try
        {
            target.WaitAsync(() => [], _ =>
            {
                cancel.Cancel();
                return Task.FromResult<IReadOnlyList<Game>>([game]);
            }, cancel.Token, (_,_) => Task.CompletedTask).GetAwaiter().GetResult();
            throw new InvalidOperationException("换号后接受了过期战报");
        }
        catch (OperationCanceledException) { Check(true,"换号后丢弃已返回的旧战报"); }
        Training(game, now);
        Queries(game, now);
    }

    private static void Training(Game game, DateTime now)
    {
        var history = Enumerable.Range(1,6).Select(i => game with { Id = i, At=now.AddDays(-i), Seconds=1200, Deaths=4 }).ToArray();
        var plan = PracticePlan.Create(Coach.Compare(420,"中路",history,[]), 1, now, CoachStat.每30分钟死亡)!;
        Check(plan.Baseline == 6 && plan.Target < 6, "按每 30 分钟死亡制定目标，不混用场均死亡");
        var next = game with { At=now.AddMinutes(1), Deaths=3 };
        var results = plan.Track([..history,next,next,next with {Id=51, ChampionId=2},
            next with {Id=52,Queue=450},next with {Id=53,Role="上路"},next with {Id=54,At=now.AddDays(8)}],now.AddHours(1));
        Check(results.Count == 1 && results.Mean == 3, "只跟踪采纳后本周同英雄同模式同分路的有效对局");
        var completed = new[] { next, next with { Id=53 }, next with { Id=54 } };
        var adjusted = plan.Next(completed,now.AddDays(7));
        Check(plan.Next([next],now.AddDays(7)) == null && adjusted is { Baseline:3, Target:2.5, Samples:3 } &&
            adjusted.Track(completed,now.AddDays(7)).Count == 0, "完成三场后按实际均值生成下一阶段，重新计数");
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var db = new Archive(folder.FullName);
            var p = new Profile("NA/private","测试");
            db.Write(p, goals: new Goals().Toggle(9).Adopt(plan).Adopt(plan).Adopt(plan with { HeroId=0 }));
            Check(db.Training(p.Key).Active.Length == 2 && db.Training(p.Key).Starred(9) &&
                db.Training("EU/private").Active.Length == 0, "按范围替换计划并保留收藏，跨区隔离");
            db.Clear(p.Key);
            Check(db.Training(p.Key).Active.Length == 0, "清除账号时删除训练计划");
        }
        finally { folder.Delete(true); }
    }

    private static void Queries(Game game, DateTime now)
    {
        var history = Enumerable.Range(1,60).Select(i => game with
        {
            Id=i, At=now.AddHours(-i), Patch=i<=15?"16.2":"16.1", Win=i>15,
            Role=i%2==0?"中路":"打野", Peers=[new("secret","隐私","辅助",true,i%2==0?true:null)]
        }).ToList();
        var data = ArchiveData.Empty with { Games=history, Ranks=[new(now.AddDays(-1),"昨日",10,420),new(now,"今日",25,420)] };
        var query = InsightQuery.Parse("最近30场有哪些退步", null);
        var report = InsightQuery.Answer(data,query,now);
        Check(report.Games.Length == 30 && report.Previous.Length == 30 && report.Groups.Length==2,"最近 N 场分组并对照此前 N 场");
        var later = InsightQuery.Parse("那版本呢",query);
        Check(later.Count == 30 && InsightQuery.Answer(data,later,now).Rows.Length==4,"连续追问沿用范围，版本按分路拆分");
        var patch = InsightQuery.Answer(data,later,now).Rows.First(r=>r.Name.Contains("16.2") && r.Name.Contains("中路"));
        Check(patch.Prior == 8 && patch.PriorWins == 8,"版本表与当前范围内上一有记录版本直接对照");
        var duo = InsightQuery.Answer(data,InsightQuery.Parse("哪个双排搭档和我配合最好",null),now);
        Check(duo.Rows.Length==1 && duo.Rows[0].Count==15, "搭档分析仅使用已确认组队");
        Check(InsightQuery.Answer(data,InsightQuery.Parse("最近30场中路怎么样",null),now).Games.All(g=>g.Role=="中路"), "自然语言分路限定");
        Check(!Coach.Request(duo.Groups[0]).Contains("隐私") && !Coach.Request(duo.Groups[0]).Contains("secret"), "问答只允许发送分组指标");
        Check(InsightQuery.Answer(data,InsightQuery.Parse("段位变化",null),now).Detail.Contains("+15"),"同队列快照变化");
        Check(InsightQuery.Answer(data with { Games=[..history,game with { Id=99, OwnerId="someone-else" }] },query,now)
            .Groups.Length==0,"跨账号样本不能进入助手");
        var analysis = Coach.Selection(report.Groups[0],"""{"focus":1,"answer":"未验证的文字"}""");
        Check(analysis.Stat == CoachStat.参团率 && !analysis.Text.Contains("未验证"),"AI 建议带回可采纳的真实指标");
        var extra = data with { Games=[..history,game with {Id=888,At=now,Role="辅助"}] };
        Check(InsightQuery.Answer(extra,InsightQuery.Parse("打野和中路哪个表现好",null),now).Rows.All(r=>r.Name.Contains("打野") || r.Name.Contains("中路")),
            "指定两条分路时只比较对应位置");
        var mixed = data with { Games=[..history,game with {Id=888,At=now,Queue=450}] };
        Check(InsightQuery.Answer(mixed,InsightQuery.Parse("双排搭档",null),now).Games.All(g => g.Queue==420),
            "搭档查询的分组和摘要限定单双排");
    }
}
