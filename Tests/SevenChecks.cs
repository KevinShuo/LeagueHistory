using League.Insights;
using League.Managers;
using League.Models;
using Newtonsoft.Json.Linq;
using static League.Tests.DevelopmentChecks;

namespace League.Tests;

internal static class SevenChecks
{
    private static readonly DateTime Today = new(2027,1,4); // Monday
    private static readonly Profile Self = new("NA/self","本地样本");
    private static readonly Game Sample = new() { Id=1,OwnerId="self",At=Today.AddDays(-1),Seconds=1800,
        Role="中路",Queue=420,ChampionId=1,Hero="安妮",Deaths=4,Participation=.5,CsMin=6,VisionMin=.7,ParticipantId=1,TeamId=100 };

    internal static void Run()
    {
        Queries();
        Incremental();
        Windows();
        var temp = Directory.CreateTempSubdirectory("LeagueSeven-");
        try
        {
            var db = new Archive(temp.FullName);
            Checkpoints(db,temp.FullName);
            TimelineTools(db);
            Preferences(temp.FullName);
        }
        finally { temp.Delete(true); }
    }

    private static void Queries()
    {
        var data = ArchiveData.Empty with { Games=Enumerable.Range(0,24).Select(i=>Sample with {
            Id=i+1,At=Today.AddHours(-i*3),Win=i%2==0,Deaths=i<12?7:3 }).ToList() };
        InsightReport Answer(string text) => InsightQuery.Answer(data,InsightQuery.Parse(text,null),Today);
        var yesterday=Answer("复盘昨天输掉的三场");
        Check(yesterday.Games.Select(g=>g.Id).SequenceEqual([2L,4,6]),"昨天只取最近三场负局，先筛胜负再取场数");
        Check(yesterday.Previous.Select(g=>g.Id).SequenceEqual([10L,12,14]),"昨日负局对照上一个自然日同数量负局");
        Check(Answer("昨日赢下的两场").Games.Select(g=>g.Id).SequenceEqual([3L,5]),"中文两场与胜局限定");
        Check(Answer("上周").Games.Length==23,"上周跨年按周一至周日排除本周零点");
        Check(Answer("本周").Games.Single().Id==1,"周一零点纳入本周");
        Check(Answer("昨天").Games.Last().At==Today.AddDays(-1),"昨日包含零点");
        Check(Answer("最近20场").Games.Length==20,"非自然日范围保持原场数语义");
        var prior=InsightQuery.Parse("昨天输掉的三场中单排位",null);
        var follow=InsightQuery.Parse("那版本呢",prior);
        Check(follow is { Role:"中路",Days:-4,Limit:3,Won:false,Queue:-1,Topic:InsightTopic.版本对比 },"追问继承日期、胜负、分路、模式、场数");
        Check(InsightQuery.Parse("全部结果",follow).Won==null,"追问移除胜负限制");
        Check(InsightQuery.Parse("上周",follow) is { Days:-5,Limit:0 },"更换自然周清除上次场数上限");
        Check(InsightQuery.Parse("最近30场",follow) is { Days:0,Limit:0,Count:30 },"回到场数查询时清除自然日");
        foreach(var (text,count) in new (string,int)[]{("一局",1),("两场",2),("十场",10),("十一场",11),
            ("二十场",20),("三十二局",32),("九十九场",99),("0局",1),("999场",200),("9999999999999场",200)})
            Check(InsightQuery.Parse(text,null).Count==count,$"助手场数边界 {text} → {count}");
        foreach (var text in new[]{"未来七天的训练计划","接下来3天怎么练","下三场怎么练"})
            Check(InsightQuery.Parse(text,prior) is { Days:-4,Limit:3 },$"保留原局范围 · {text}");
        var invalid = new Conversation(Guid.NewGuid(),Today,[new("限制",prior with { Limit=201 },"")]);
        Check(!invalid.Valid,"会话校验拒绝越界场数");
        Check(!new Conversation(Guid.NewGuid(),Today,[new("日期",prior with {Days=-6},"")]).Valid,"会话拒绝未知日期代码");
        Check(new Conversation(Guid.NewGuid(),Today,[new("上周",prior with {Days=-5},"")]).Valid,"会话兼容新增上周范围");
        var plan = new PracticePlan(420,"中路",1,Today.AddDays(-7),CoachStat.每30分钟死亡,6,5,10);
        var result=AnalysisTools.TrainingResults(new Goals().Adopt(plan),Answer("上周训练效果").Games,Today);
        Check(result.Ids.Length==23 && result.Text.Contains("基线") && result.Text.Contains("4.91（23 场）达标"),"上周目标核对限定计划周期和有效样本");
        Check(AnalysisTools.TrainingResults(new Goals().Adopt(plan),yesterday.Games[..2],Today).Text.Contains("未满 3"),"训练摘要小样本不下结论");
        Check(AnalysisTools.TrainingResults(new Goals(),yesterday.Games,Today).Ids.Length==0,"没有目标不捏造训练进度");
        Check(AnalysisTools.TrainingResults(new Goals().Adopt(plan).ArchivePlan(plan,Today.AddHours(-6)),yesterday.Games,Today)
            .Ids.SequenceEqual([4L,6]),"归档计划排除停止后的样本");
        Check(AnalysisTools.TrainingResults(new Goals().Adopt(plan with {HeroId=2}),yesterday.Games,Today).Ids.Length==0,"训练查询隔离英雄");
    }

    private static void Incremental()
    {
        var prior = ArchiveData.Empty with { Games=Enumerable.Range(1,10000).Select(i=>Sample with {
            Id=i, At=Today.AddMinutes(-i) }).ToList() };
        var changes = Enumerable.Range(1,500).Select(i=>Sample with { Id=i*3,At=Today.AddMinutes(-(i%5)) }).ToList();
        changes.Add(Sample with { Id=10001,At=Today });
        changes.Add(changes[0] with { Win=true });
        var snapshot = new ArchiveDelta(changes,null).Apply(prior);
        var expected = prior.Games.Concat(changes).GroupBy(g=>g.Id).Select(g=>g.Last()).Order(ArchiveDelta.GameOrder);
        Check(snapshot.Games.SequenceEqual(expected),"万场增量合并与全量排序结果一致，同一编号最后一次写入生效");
        Check(snapshot.Games[0].Id==10001,"同一开局时间按编号降序");
        Check(snapshot.Games.Single(g=>g.Id==3).Win && !prior.Games[2].Win,"替换对局不修改旧快照");
        Check(ReferenceEquals(snapshot.Games[^1],prior.Games[^1]),"未变更的对局沿用已有记录");
        Check(ReferenceEquals(new ArchiveDelta([],null).Apply(prior),prior),"空增量不触发重建");
        Check(new ArchiveDelta([], [new(Today,"排位",1,420)]).Apply(prior).Ranks.Count==1,"仅段位变化仍刷新");
        Check(new ArchiveDelta([Sample],null).Apply(ArchiveData.Empty).Games.Single()==Sample,"空档案可以接入首场");
        var partial=ArchiveData.Empty with { Games=[changes.Last()],Partial=true };
        Check(Archive.FinishView(prior,partial).Games.Single(g=>g.Id==3).Win,"补齐时优先保留近期修正");
    }

    private static void Windows()
    {
        foreach (var work in new[]{new Rectangle(-1920,-120,1920,1080),new Rectangle(0,0,1365,728),
            new Rectangle(1920,88,2560,1360),new Rectangle(-800,-600,800,560)})
        {
            var left=FormMain.DockBounds(work,Size.Empty,false);
            var right=FormMain.DockBounds(work,Size.Empty,true);
            Check(left.Right==right.Left && left.Left==work.Left && right.Right==work.Right,$"双窗口停靠无缝覆盖工作区 {work.Width}");
            Check(left.Top==work.Top && right.Bottom==work.Bottom,$"停靠避让任务栏 {work.Width}");
            Check(FormMain.DockBounds(work,new Size(work.Width+1,1),true)==work,$"超宽窗口停靠限制在屏幕内 {work.Width}");
        }
        Check(FormMain.DockBounds(new Rectangle(0,0,1600,900),new Size(900,600),true).Left==700,"右停靠尊重最小宽度");
    }

    private static void Checkpoints(Archive db,string root)
    {
        var old = Enumerable.Range(1,25).Select(i=>Sample with { Id=i,At=Today.AddHours(-i) }).ToArray();
        var recent = Enumerable.Range(30,6).Select(i=>Sample with { Id=i,At=Today.AddHours(i-30),Deaths=2,Participation=.75 }).ToArray();
        db.Write(Self,[..old,..recent]);
        CoachMemory? Capture(IEnumerable<Game> rows,CoachStat metric=CoachStat.每30分钟死亡) =>
            CoachMemory.Capture(Self,rows,420,"中路",1,metric,Today);
        var m=Capture(old)!;
        Check(m.Matches.SequenceEqual(Enumerable.Range(1,20).Select(i=>(long)i)),"记忆基线仅取最近二十场有效记录");
        Check(m.Baseline==4,"死亡按每三十分钟归一化");
        Check(Capture(old[..2])==null,"基线至少三场");
        Check(Capture([old[0],old[1],old[0]])==null,"记忆去重后再判断门槛");
        Check(Capture(old.Select(g=>g with {OwnerId="other"}))==null,"基线拒绝其他账号");
        Check(Capture(old.Select(g=>g with {Queue=440}))==null,"基线拒绝不同模式");
        Check(Capture(old.Select(g=>g with {Role="上路"}))==null,"基线拒绝不同分路");
        Check(Capture(old.Select(g=>g with {ChampionId=2}))==null,"基线拒绝不同英雄");
        Check(Capture(old.Select(g=>g with {Seconds=299}))==null,"基线拒绝短局");
        Check(Capture(old.Select(g=>g with {At=Today.AddMinutes(-5)}))==null,"基线不采用尚未结束的对局");
        Check(Capture(old.Select(g=>g with {Participation=null}),CoachStat.参团率)==null,"缺失参团不计为零");
        Check(Capture(old.Select(g=>g with {Participation=1.2}),CoachStat.参团率)==null,"异常参团剔除");
        Check(!(m with {Matches=[1,2,2]}).Valid,"档案拒绝重复证据");
        Check(!(m with {Stat=(CoachStat)500}).Valid,"档案拒绝未知训练指标");
        Check(!(m with {Baseline=double.NaN}).Valid,"档案拒绝非数值基线");
        Check(!(m with {Id=Guid.Empty}).Valid,"档案拒绝空记忆编号");
        Check(!(m with {Role="未知"}).Valid,"档案拒绝无分路的基线");
        Check(!(m with {Role="辅助",Stat=CoachStat.分均补刀}).Valid,"辅助不建立补刀基线");
        Check(m.Since(Self,old,Today.AddDays(1)).Length==0,"基线前的旧记录不进入新样本");
        Check(m.Since(Self,recent,Today.AddHours(2)).Length==2,"阶段样本排除进行中与未来对局");
        Check(m.Since(Self,[..recent,recent[0],recent[0] with {Id=1}],Today.AddDays(1)).Length==6,"后续样本去重并排除原局");
        Check(m.Describe(recent).Contains("改善"),"死亡降低判作改善");
        Check(m.Describe(recent[..2]).Contains("满 3"),"记忆阶段禁用小样本结论");
        Check(m.Describe(old).Contains("持平"),"相同指标不被误标改善");
        Check(Capture(old,CoachStat.参团率)!.Describe(recent).Contains("+25.0 个百分点"),"参团变化按百分点展示");
        Check(Capture(old,CoachStat.分均补刀)!.Describe(recent.Select(g=>g with {CsMin=3}).ToArray()).Contains("回落"),"补刀降低判作回落");
        db.Remember(Self,m);
        Check(db.Memories(Self.Key).Single().Matches.SequenceEqual(m.Matches),"重读基线保留证据顺序");
        Check(db.Memories("EU/self").Count==0,"记忆按大区隔离");
        Check(db.Memories("NA/other").Count==0,"记忆按账号隔离");
        string exported=Path.Combine(root,"copy.db");
        db.ExportDatabase(exported);
        var other=new Archive(Path.Combine(root,"merge"));
        Check(other.Merge(exported)>0 && other.Memories(Self.Key).Single().Id==m.Id,"完整备份可合并教练记忆");
        Check(other.Merge(exported)==0,"再次合并记忆不会重复");
        other.Clear(Self.Key);
        try { other.Remember(Self,m); throw new Exception("deleted profile resurrected"); }
        catch (InvalidDataException) { Check(other.Memories(Self.Key).Count==0,"删除档案后禁止写回旧记忆"); }
        db.Backup(true);
        db.Forget(Self,m.Id);
        Check(db.Memories(Self.Key).Count==0,"忘记基线后从主档移除");
        var backup=new Archive(Path.Combine(root,"verify"));
        backup.Merge(Path.Combine(root,"matches.backup.db"));
        Check(backup.Memories(Self.Key).Count==0,"忘记基线同时清除每日快照");
        var range=InsightQuery.Answer(ArchiveData.Empty with { Games=[..recent,..old] },new(InsightTopic.近期变化,6),Today);
        var focus=AnalysisTools.Answer(db,Self,range,"我最大的问题是什么");
        Check(focus.Ids.Length==0,"只有改善时不编造短板");
        var declines=range with {Groups=[Coach.Compare(420,"中路",old[..6],recent)],Games=old[..6],Previous=recent};
        Check(AnalysisTools.Answer(db,Self,declines,"中路短板").Ids.SequenceEqual(old[..6].Select(g=>g.Id)),"回落指标链接至本人同模式分路的原局");
    }

    private static void TimelineTools(Archive db)
    {
        Check(AnalysisTools.NeedsTimeline("死亡在哪个阶段"),"死亡阶段问题识别");
        Check(!AnalysisTools.NeedsTimeline("为什么一直死亡"),"一般死亡问题仍使用手动标注");
        Check(AnalysisTools.DeathPhases(db,Self,[Sample]).Ids.Length==0,"无时间线不推测死亡时间");
        var game=Sample with { Id=800,Seconds=2000 };
        db.Write(Self,[game]);
        var line=Timeline.Read(game,JObject.Parse("""
            {"frames":[{"timestamp":1900000,"events":[
            {"type":"CHAMPION_KILL","killerId":3,"victimId":1,"timestamp":899000},
            {"type":"CHAMPION_KILL","killerId":3,"victimId":1,"timestamp":900000},
            {"type":"CHAMPION_KILL","killerId":3,"victimId":1,"timestamp":1799000},
            {"type":"CHAMPION_KILL","killerId":3,"victimId":1,"timestamp":1800000},
            {"type":"CHAMPION_KILL","killerId":1,"victimId":3,"timestamp":1820000}
            ]}]}
            """),true);
        db.StoreTimeline(Self,game,line);
        var result=AnalysisTools.DeathPhases(db,Self,[game,game,Sample]);
        Check(result.Ids.SequenceEqual([800L]),"阶段统计对局去重");
        Check(result.Text.Contains("15 分钟前  1 次"),"15 分钟边界归入中期");
        Check(result.Text.Contains("15 至 30 分钟前  2 次"),"中期两次死亡不重复");
        Check(result.Text.Contains("30 分钟起  1 次"),"30 分钟归入后期且排除击杀");
        Check(result.Text.Contains("2 场中有 1 场"),"缺失时间线单列覆盖率");
        Check(AnalysisTools.DeathPhases(db,new("EU/self","同名"),[game]).Ids.Length==0,"跨区无时间线依据");
    }

    private static void Preferences(string root)
    {
        var path=Path.Combine(root,"portable.json");
        PreferenceTransfer.Export(new LeagueConfig { RecentWidthPercent=68 },path);
        Check(PreferenceTransfer.Read(path).RecentWidthPercent==68,"偏好迁移保存分栏宽度");
        var doc=JObject.Parse(File.ReadAllText(path));
        doc.Remove("RecentWidthPercent");
        File.WriteAllText(path,doc.ToString());
        Check(PreferenceTransfer.Read(path).RecentWidthPercent==61,"旧版偏好恢复默认宽度");
        foreach(int value in new[]{44,71})
        {
            doc["RecentWidthPercent"]=value;
            File.WriteAllText(path,doc.ToString());
            try { PreferenceTransfer.Read(path); throw new Exception("invalid split"); }
            catch (InvalidDataException) { Check(true,$"分栏宽度越界拒绝 {value}%"); }
        }
    }
}
