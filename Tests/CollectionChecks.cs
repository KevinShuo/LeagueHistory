using League.Caching;
using League.ChampionSkin;
using League.Insights;
using League.Models;
using League.Services;
using Newtonsoft.Json.Linq;

namespace League.Tests;

internal static class CollectionChecks
{
    private static void Check(bool condition, string what)
    {
        if (!condition) throw new InvalidOperationException(what);
        Console.WriteLine("PASS " + what);
    }

    private const string Champions = """
        [{"id":1,"name":"安妮","title":"黑暗之女","alias":"Annie","ownership":{"owned":true},
         "skins":[{"id":1000,"isBase":true,"ownership":{"owned":true}},
                  {"id":1001,"name":"哥特萝莉 安妮","ownership":{"owned":true},"chromas":[
                    {"id":1011,"name":"红","ownership":{"owned":true}},
                    {"id":1012,"name":"白","ownership":{"owned":false}}]},
                  {"id":1002,"ownership":{"owned":false}},
                  {"id":1003,"ownership":{"owned":true},"disabled":true},
                  {"id":2001,"ownership":{"owned":true}}]},
         {"id":2,"name":"奥拉夫","ownership":{"owned":false}}]
        """;

    internal static void Run()
    {
        var heroes = Inventory.Read(JArray.Parse(Champions),
            JArray.Parse("""[{"championId":1,"championLevel":7,"championPoints":12345}]"""),
            [new Game { ChampionId = 1, Win = true, Kills = 3 }]);
        var hero = heroes.Single(h => h.Id == 1);
        Check(hero.Level == 7 && hero.Points == 12345 && hero.Games.Single().Win && hero.Skins.Count == 3 &&
            hero.Skins.Single(s => s.Owned).Colors.Single().Id == 1011, "inventory, mastery, match history and ownership");
        var plans = new CollectionPlans();
        var config = new LeagueConfig { EnablePreliminaryInRanked = true, PreferredChampionSkins = new() { [1] = 1001 } };
        plans.Plan(-1).Priority = [3, 2, 3, -1];
        plans.Plan(420).Priority = [1];
        var w = plans.Edit(-1, 1, config);
        w.Rotation = Rotation.Favorites;
        w.Favorites = [1002, 1003];
        Check(w.Choose(1,hero.Skins) == 0, "skip unowned or disabled favorites");
        w.Favorites.Add(1001);
        w.Chromas[1001] = -1;
        var q = plans.Edit(420,1,config);
        q.Rotation = Rotation.All;
        q.Chromas[1001] = 1012;
        q.Favorites.Clear();
        Check(w.Choose(1,hero.Skins) == 1011 && q.Choose(1,hero.Skins) == 1001 && w.Favorites.Count == 3 &&
            q.Choose(2,hero.Skins) == 0, "owned random chroma, unavailable fallback, independent favorites");
        Check(plans.Order(420,config).SequenceEqual([1]) && plans.Order(440,config).SequenceEqual([3,2]) &&
            AutoPickService.Enabled(config,420) && !AutoPickService.Enabled(config,450), "queue order and switch");
        var dir = Directory.CreateTempSubdirectory("collection-");
        try
        {
            var db = new Archive(dir.FullName);
            var account = new Profile("CN/self", "测试服");
            db.SavePlans(account, plans);
            Check(db.LoadPlans(account.Key).For(440,1,config).Choose(1,hero.Skins) == 1011 &&
                db.LoadPlans("NA/self").Modes.Count == 0, "account plans round trip");
            db.Clear(account.Key);
            Check(db.LoadPlans(account.Key).Modes.Count == 0, "clear account presets");
            File.WriteAllBytes(Path.Combine(dir.FullName,"1.jpg"),new byte[6]);
            File.WriteAllBytes(Path.Combine(dir.FullName,"2.png"),new byte[5]);
            File.WriteAllBytes(Path.Combine(dir.FullName,"keep.jpg"),new byte[6]);
            Check(SkinBrowserImageCache.Trim(dir.FullName, 6) <= 6 &&
                SkinBrowserImageCache.Trim(dir.FullName,0) == 0 && dir.GetFiles("*.jpg").Single().Name == "keep.jpg",
                "capped cache and scoped cleanup");
            Smoke(account,db,config);
        }
        finally
        {
            foreach (var file in dir.GetFiles()) file.Delete();
            dir.Delete();
        }
    }

    private sealed class Client : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            var json = request.RequestUri?.AbsolutePath switch
            {
                "/lol-summoner/v1/current-summoner" => """{"puuid":"self","summonerId":20}""",
                "/lol-champions/v1/inventories/20/champions" => Champions,
                _ => ""
            };
            return Task.FromResult(new HttpResponseMessage { Content = new StringContent(json) });
        }
    }

    private static void Smoke(Profile account, Archive db, LeagueConfig config)
    {
        using var http = new HttpClient(new Client()) { BaseAddress = new Uri("https://localhost/") };
        using var browser = new ChampionSkinBrowser(config, account, db, [], http, () => true, true)
        {
            ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Location = new Point(-32000,-32000)
        };
        browser.Size = browser.MinimumSize;
        // DoEvents-only tests have no Application.Run loop to maintain the UI context
        // between modeless forms. Inventory continuations must run on the control thread.
        var previous = SynchronizationContext.Current;
        if(previous is not WindowsFormsSynchronizationContext)
            SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        try
        {
            browser.Show();
            var gallery = browser.Controls.OfType<Gallery>().Single();
            for (int i=0; i<200 && gallery.Current == null; i++) { Application.DoEvents(); Thread.Sleep(10); }
            Check(gallery.Current?.Skin.Id == 1001, "gallery owned filter");
            var panel = browser.Controls.OfType<FlowLayoutPanel>().Single(c => c.Dock == DockStyle.Right);
            panel.Controls.OfType<Button>().Single(b => b.Text.Contains("加入收藏")).PerformClick();
            Check(db.LoadPlans(account.Key).For(420,1,config).Favorites.Contains(1001), "save favorite from gallery");
            using var bitmap = new Bitmap(browser.Width,browser.Height);
            browser.DrawToBitmap(bitmap,new Rectangle(Point.Empty,browser.Size));
            if (Environment.GetEnvironmentVariable("LEAGUE_TEST_IMAGES") is string output)
                bitmap.Save(Path.Combine(output,"gallery.png"));
            browser.Close();
        }
        finally { SynchronizationContext.SetSynchronizationContext(previous); }
    }
}


