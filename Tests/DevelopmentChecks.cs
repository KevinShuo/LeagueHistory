using League.Insights;
using System.Net.Http;
using System.Diagnostics;

namespace League.Tests;

internal static class DevelopmentChecks
{
    internal static void Check(bool valid,string name)
    {
        if (!valid) throw new InvalidOperationException(name);
        Console.WriteLine("PASS " + name);
    }

    internal static void Capture(Control control,string name)
    {
        if (Environment.GetEnvironmentVariable("LEAGUE_TEST_IMAGES") is not string dir) return;
        using var bmp=new Bitmap(control.Width,control.Height);
        control.DrawToBitmap(bmp,new Rectangle(Point.Empty,control.Size));
        bmp.Save(Path.Combine(dir,name+".png"),System.Drawing.Imaging.ImageFormat.Png);
    }

    private sealed class LocalReply : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken token)
        {
            var body=await request.Content!.ReadAsStringAsync(token);
            Check(request.RequestUri!.AbsoluteUri=="http://127.0.0.1:8090/v1/chat/completions" &&
                request.Headers.Authorization==null && !body.Contains("private") && !body.Contains("隐私") &&
                !body.Contains("teammate") && !body.Contains("credential") && body.Contains("local-demo"),"回环请求预览不含身份、单局信息与云端密钥");
            return new(System.Net.HttpStatusCode.OK)
            {
                Content=new StringContent("""{"usage":{"prompt_tokens":100,"completion_tokens":10},"choices":[{"message":{"content":"{}"}}]}""")
            };
        }
    }

    private static void Benchmark(Archive db,Game match)
    {
        var test=new Profile("TEST/perf","性能样本");
        var peers=Enumerable.Range(1,9).Select(i=>new Peer($"other{i}","队友","英雄",i<=4,null)).ToList();
        db.Write(test,Enumerable.Range(1,10000).Select(i=>match with
            {Id=i,OwnerId="perf",At=DateTime.Today.AddHours(-i),Peers=peers}));
        var watch=Stopwatch.StartNew();
        var first=db.FirstView(test.Key);
        var firstMs=watch.Elapsed.TotalMilliseconds;
        Check(first.Partial && first.Games.Count==60,"万场档案首屏不等待完整载入");
        watch.Restart();
        var all=db.Load(test.Key);
        var full=watch.ElapsedMilliseconds;
        var readings=new List<double>();
        for(int i=0;i<30;i++)
        {
            watch.Restart();
            var page=db.Page(test.Key,i*300,50);
            readings.Add(watch.Elapsed.TotalMilliseconds);
            if(page.Count!=50 || page[0].Id!=i*300+1) throw new InvalidDataException("bench.page");
        }
        watch.Restart();
        var delta=db.Delta(test.Key,[9000,1],false).Apply(all);
        var incremental=watch.Elapsed.TotalMilliseconds;
        watch.Restart();
        var report=InsightQuery.Answer(all,InsightQuery.Parse("最近30场排位",null),DateTime.Today);
        var query=watch.Elapsed.TotalMilliseconds;
        Check(delta.Games.Count==10000 && report.Games.Length==30,"万场档案分页与增量");
        Console.WriteLine($"BENCHMARK 10k x 9 peers first60={firstMs:F2}ms  full={full}ms  page50 median={readings.Order().ElementAt(15):F2}ms p95={readings.Order().ElementAt(28):F2}ms  delta2={incremental:F2}ms  query={query:F2}ms");
    }

    internal static void Run()
    {
        var root = Directory.CreateTempSubdirectory("league-preview-");
        try
        {
            var db = new Archive(root.FullName);
            var profile = new Profile("NA/private","测试");
            var match = new Game { Id=1,OwnerId="private",Queue=420,Role="打野",Hero="=private",ChampionId=1,
                At=new DateTime(2026,12,21,14,0,0),Seconds=1800,Deaths=4,Participation=.6,
                Peers=[new("teammate","隐私","友方",true,null)] };
            var rows = Enumerable.Range(1,110).Select(i=>match with {Id=i,At=match.At.AddHours(i)}).ToArray();
            db.Write(profile,rows, note:new("teammate","隐私","好友","不要公开"));
            var snapshot = db.Load(profile.Key);
            var request = InsightQuery.Parse("只分析我的打野排位",null);
            request = InsightQuery.Parse("排除使用次数不足五次的英雄",request);
            request = InsightQuery.Parse("对比上个月，看看哪些指标退步了",request);
            var dataset = snapshot with { Games=[..rows.Take(5),match with { Id=200,Queue=440 },
                match with { Id=201,ChampionId=2 },match with { Id=202,Queue=450 },
                match with { Id=203,At=match.At.AddMonths(-1) }] };
            var comparison=InsightQuery.Answer(dataset,request,new(2026,12,22));
            Check(comparison.Games.Length==6 && comparison.Previous.Single().Id==203 && comparison.Rows.Sum(r=>r.Ids.Length)==6,
                "连续追问按排位、分路、英雄门槛与自然月过滤并保留证据");
            var follow=InsightQuery.Parse("根据这些数据，制定未来七天的训练计划",request);
            Check(follow.Topic==InsightTopic.训练计划 && follow.Days==request.Days && follow.MinSamples==5,"训练时长不改变前文统计范围");
            using var mock=new HttpClient(new LocalReply());
            var response=AssistantEngine.Send(new(true,"local-demo",8090,2,5),comparison.Groups[0],"credential",new(),default,mock).GetAwaiter().GetResult();
            db.Write(profile,usage:response.Total);
            Check(db.Usage(profile.Key)==new AnalysisUsage(100,10,.00025m) && db.Usage("EU/private")==new AnalysisUsage(),"模拟模型用量、费用及跨区隔离");
            Check(FormMain.ModulesFor("-recent,metrics,banner,banner,unknown").SequenceEqual(["-recent","metrics","banner"])
                && FormMain.ModulesFor("-recent,-metrics,-banner").Length==3,"首页排序、隐藏、去重与异常恢复");
            var extra = match with { Id=112,At=match.At.AddDays(10) };
            db.Write(profile,[extra,rows[0] with {Win=true}],roster:new(1,["private","teammate"]));
            var delta = db.Delta(profile.Key,[1,112],false).Apply(snapshot);
            Check(delta.Games.Count == 111 && delta.Games[0].Id == 112 && delta.Games[^1].Win &&
                delta.Games[^1].Peers.Single().Party == true && ReferenceEquals(snapshot.Games[5],delta.Games[6]),"增量合并保留旧对象并应用队伍证据");
            Check(db.Page(profile.Key,100,10).Select(g=>g.Id).SequenceEqual(Enumerable.Range(2,10).Reverse().Select(i=>(long)i))
                && db.Page("EU/private",0,10).Count==0,"按时间分页并隔离账号");
            var backup = Path.Combine(root.FullName,"move.db");
            db.ExportDatabase(backup);
            var restore=Directory.CreateDirectory(Path.Combine(root.FullName,"restore")).FullName;
            Archive.Restore(restore,backup);
            Check(new Archive(restore).Load(profile.Key).Games.Count==111,"外部备份恢复到独立目录");
            var target = new Archive(Path.Combine(root.FullName,"second"));
            target.Write(profile,[extra with {Win=true}],note:new("teammate","本地","","保留"));
            var imported = target.Merge(backup);
            var state = target.Load(profile.Key);
            Check(imported > 0 && target.Merge(backup)==0 && state.Games.Count==111 &&
                state.Games.First().Win && state.Notes["teammate"].Text=="保留","跨电脑合并可重试且保留本机冲突记录");
            foreach (var csv in new[]{true,false})
            {
                var file=Path.Combine(root.FullName,csv?"report.csv":"report.json");
                db.ExportStats(profile.Key,file,csv);
                var text=File.ReadAllText(file);
                Check(!text.Contains("teammate") && !text.Contains("不要公开") && !text.Contains("隐私") &&
                    (!csv || text.Contains("'=private")),csv?"CSV 不导出玩家信息并转义公式":"JSON 不导出身份和备注");
            }
            bool rejected=false;
            try { db.ExportStats(profile.Key,backup,true); } catch(InvalidDataException) { rejected=true; }
            Check(rejected && target.Merge(backup)==0,"统计导出不能覆盖完整档案");
            db.Write(new Profile("NA/wrong","不匹配"),[extra]);
            var invalid=Path.Combine(root.FullName,"invalid.db");
            db.ExportDatabase(invalid);
            var empty=new Archive(Path.Combine(root.FullName,"empty"));
            rejected=false;
            try { empty.Merge(invalid); } catch(InvalidDataException) { rejected=true; }
            Check(rejected && empty.Accounts().Count==0 && empty.Page(profile.Key,0,50).Count==0,"跨账号异常合并回滚全部记录和索引");
            if(Environment.GetEnvironmentVariable("LEAGUE_BENCHMARK")=="1") Benchmark(db,match);
        }
        finally { root.Delete(true); }
    }
}
