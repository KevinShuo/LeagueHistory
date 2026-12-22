using League.Insights;
using League.Infrastructure;
using League.Models;
using Newtonsoft.Json.Linq;

namespace League.Tests;

internal static class SixChecks
{
    private static void Check(bool ok,string message)=>DevelopmentChecks.Check(ok,message);

    internal static void Run()
    {
        var root=Directory.CreateTempSubdirectory("league6-");
        try
        {
            var db=new Archive(root.FullName);
            var profile=new Profile("TEST/me","测试");
            var game=new Game { Id=1,OwnerId="me",Platform="TEST",Queue=420,ChampionId=1,Hero="安妮",
                Role="中路",At=DateTime.Today,Seconds=1800,Deaths=5,Kills=6,Assists=7,Win=true,
                VisionMin=.9,Participation=.62,DamageShare=.24,CsMin=7,GoldMin=411,ChampionDamage=22000 };
            var rows=Enumerable.Range(1,220).Select(i=>game with { Id=i,At=game.At.AddHours(-i),
                Win=i%3!=0, Deaths=i<21?7:3, ChampionId=i%2+1,Hero=i%2==0 ? "安妮":"拉克丝" }).ToArray();
            db.Write(profile,rows);
            var first=db.FirstView(profile.Key);
            Check(first.Partial && first.Games.Count==60 && first.Games.First().Id==1 && !db.FirstView("EU/me").Partial,"首屏只读近期记录并隔离账号");
            var arrived=new ArchiveDelta([game with {Id=221}],null).Apply(first);
            var all=Archive.FinishView(db.Load(profile.Key),arrived);
            Check(!all.Partial && all.Games.Count==221 && all.Games.First().Id==221,"补全档案时保留期间写入的结算");
            using var stop=new CancellationTokenSource();
            stop.Cancel();
            bool cancelled=false;
            try { db.Load(profile.Key,stop.Token); } catch(OperationCanceledException) {cancelled=true;}
            Check(cancelled,"取消旧账号的后台反序列化");
            var report=AbilityReport.Evaluate(rows[..20],rows[20..40],new());
            Check(report.Metrics.Select(m=>m.Area).Distinct().Count()==8 && report.Metrics.First(m=>m.Name=="每30分钟死亡").Change<0 &&
                report.Metrics.First(m=>m.Name=="15分钟经验差").Current==null,"八项能力按真实样本计算，低死亡更好，缺失经验不补零");
            var goal=Trainer.Propose(rows,DateTime.Now)!;
            Check(goal.Stat==CoachStat.每30分钟死亡 && goal.Period==TrainingPeriod.未来七天 && goal.Target<goal.Baseline,"个人近期回落自动定位并给出七天计划");
            Check(Trainer.CheckGame(game,new Goals().Adopt(goal with { Started=game.At.AddHours(-1) })).Contains("达标") &&
                Trainer.CheckGame(game with { Role="辅助" },new Goals().Adopt(goal))=="","仅核对范围内且开始于采纳后的本局表现");
            var q=InsightQuery.Parse("我最近玩中单总是输，为什么",null);
            var reply=AnalysisTools.Answer(db,profile,InsightQuery.Answer(first,q,DateTime.Today),"哪几场最值得复盘");
            Check(q.Role=="中路" && reply.Ids.Length>0 && reply.Ids.All(id=>rows.Single(g=>g.Id==id).Win==false),"中单同义词和候选复盘保留真实负局");
            var session=new Conversation(Guid.NewGuid(),DateTime.Now,[new("近期战绩",q,reply.Text)]);
            db.SaveConversation(profile,session);
            Check(db.Conversations(profile.Key).Single().Id==session.Id && db.Conversations("EU/me").Count==0,"本地保存对话隔离账号");
            db.DeleteConversation(profile,session.Id);
            Check(db.Conversations(profile.Key).Count==0,"删除保存的对话");
            var setting=new AnalysisSettings(false,"demo",1234,2,10,1);
            Check(setting.Allows(new(),1000) && !setting.Allows(new(Cost:.9999m),1000) &&
                !(setting with {OutputPrice=0}).Allows(new(),1000),"按累计用量与请求预算拦截超额或缺失单价");
            var area=new Rectangle(-1280,0,1280,720);
            Check(area.Contains(FormMain.FitToScreen(new Rectangle(6000,7000,2800,1300),area,6)),"多窗口收回到负坐标副屏工作区");
            db.SaveHistoryPage(profile,new HistoryPoint(12),[],default);
            string external=Path.Combine(root.FullName,"old.db");
            db.ExportDatabase(external);
            using(var conn=new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
                {DataSource=external,Pooling=false}.ToString()))
            {
                conn.Open();
                using var sql=conn.CreateCommand();
                sql.CommandText="DROP TABLE feature_schema; CREATE TABLE unrelated(dummy INTEGER);";
                sql.ExecuteNonQuery();
            }
            string destination=Directory.CreateDirectory(Path.Combine(root.FullName,"migrate")).FullName;
            Archive.Restore(destination,external);
            var restored=new Archive(destination);
            Check(restored.SyncPoint(profile.Key).Next==12 && restored.Load(profile.Key).Games.Count==220 &&
                new Archive(destination).Page(profile.Key,0,60).Count==60,"旧版档案升级保留战绩与同步进度，重复初始化不丢记录");
            using(var conn=new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
                {DataSource=Path.Combine(destination,"matches.db"),Pooling=false}.ToString()))
            {
                conn.Open();
                using var sql=conn.CreateCommand();
                sql.CommandText="SELECT COUNT(*) FROM sqlite_schema WHERE name='unrelated'";
                Check(Convert.ToInt32(sql.ExecuteScalar())==0,"外部恢复不执行或复制其他表的定义");
                sql.CommandText="UPDATE feature_schema SET version=999";
                sql.ExecuteNonQuery();
            }
            bool rejected=false;
            try{new Archive(destination);}catch(InvalidDataException){rejected=true;}
            Check(rejected&&!Archive.CheckFile(destination,false),"高版本工作区禁止降级写入");
            var players=JArray.Parse("""[{"puuid":"top","assignedPosition":"top"},{},{"puuid":"me","assignedPosition":"middle"},{"puuid":"mid","teamPosition":"MIDDLE"}]""");
            Check(ClientFields.Priority(players,"me","中路").SequenceEqual([2,3,0,1]),"先读本人和明确对位，再读其他玩家，保留原始列号");
            Check(ClientFields.History(JObject.Parse("""{"games":{"games":[{"gameId":123}]}}"""))?.Count==1 &&
                ClientFields.History(JObject.Parse("""{"message":"bad"}"""))==null,"兼容嵌套战绩响应，未知结构不伪造空局");
            Check(MemoryWatch.Growing([300,360,400,490,560,620]) && !MemoryWatch.Growing([300,680,330,440,300,310]),"持续增长与短暂内存峰值分开判断");
        }
        finally {root.Delete(true);}
    }
}
