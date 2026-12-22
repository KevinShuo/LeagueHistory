using League.Insights;
using League.Controls;
using League.Managers;
using League.Models;
using League.Networking;
using Newtonsoft.Json.Linq;
using System.Reflection;

namespace League.Tests;

internal static class Program
{
    private static void Check(bool ok, string test)
    {
        if (!ok) throw new InvalidOperationException(test);
        Console.WriteLine("PASS " + test);
    }

    [STAThread]
    private static void Main()
    {
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        League.Program.ConfigureDesktop();
        DesktopChecks.Run();
        InfrastructureChecks.Run();
        ConfigChecks.Run();
        CareerTests.Run();
        CoachTests.Run();
        ScoutTests.Run();
        DraftChecks.Run();
        CollectionChecks.Run();
        TimelineChecks.Run();
        Console.WriteLine("PASS timeline events, identity, replay fallback");
        OverlayChecks.Run();
        ReviewChecks.Run();
        Console.WriteLine("PASS configuration and review");
        var game = JObject.Parse("""
            {"gameId":81,"gameCreation":1712000000000,"queueId":420,"gameDuration":1800,
            "participants":[
            {"puuid":"self","championId":1,"championName":"Annie","teamId":100,"kills":5,"deaths":0,
             "assists":5,"win":true,"teamPosition":"MIDDLE","partyId":"a","goldEarned":5000,"totalMinionsKilled":120,"neutralMinionsKilled":30},
            {"puuid":"other","teamId":100,"riotIdGameName":"Other","partyId":"a","championName":"Lux","kills":10,"deaths":4,"assists":2,"goldEarned":5000},
            {"puuid":"enemy","teamId":200},{"puuid":"OBFUSCATED_123","teamId":100,"goldEarned":0}]}
            """);
        var wrapped = new JObject { ["json"] = new JObject { ["info"] = game.DeepClone() } };
        var invalid = (JObject)game.DeepClone();
        invalid["gameId"] = "bad";
        var shortGame = (JObject)game.DeepClone();
        shortGame["gameDuration"] = 160;
        shortGame["gameId"] = 100;
        var sample = Game.Read(new JArray(invalid, shortGame, game, wrapped), "self").Single();
        Check(sample == Game.Read(new JArray(wrapped), "self").Single() with { Peers = sample.Peers }, "flat and nested, malformed, remake and duplicate");
        Check(sample.Kda == 10 && sample.CsMin == 5 && sample.GoldShare == .5 && sample.DamageShare == null &&
              sample.Peers.Count == 2 && sample.Peers[0].Party == true && sample.Peers[1].Party == null, "shares, zero deaths, party and hidden identity");
        Check(Game.Read(null, "self").Count == 0 && Game.Read(new JArray(game), "absent").Count == 0, "empty results");
        var equipped = (JObject)game.DeepClone();
        var player = (JObject)equipped["participants"]![0]!;
        equipped["gameVersion"] = "16.1.123.456"; player["pentaKills"] = 1; player["totalDamageDealtToChampions"] = 21633;
        player["item0"]=3078; player["item2"]=3006;
        player["perks"] = JObject.Parse("""{"styles":[{"selections":[{"perk":8005}]}]}""");
        var parsed = Game.Read(new JArray(equipped),"self").Single();
        Check(parsed.Build == "3078,3006" && parsed.Keystone == 8005, "match browser equipment and keystone");
        var stored = JObject.FromObject(parsed);
        Check(stored.Value<string>("Patch") == "16.1" && stored.Value<int?>("ChampionDamage") == 21633 &&
            stored.Value<int?>("PentaKills") == 1, "match version and personal milestones");
        var lobby = Roster.Capture(JObject.Parse("""{"members":[{"puuid":"self"},{"puuid":"other"}]}"""), "self");
        var solo = new Roster(81, ["self"]);
        Check(lobby.Length == 2 && solo.Attach(sample).Peers[0].Party == false &&
            new Roster(79, lobby).Attach(sample) == sample &&
            Roster.Capture(JObject.Parse("""{"members":[{"puuid":"other"}]}"""),"self").Length == 0, "lobby evidence bound to account and game");
        var a = new PlayerMatchInfo { Player = new() { Puuid = "one", GameName = "First" }, MatchKeys = ["1-100", "2-100"] };
        var b = new PlayerMatchInfo { Player = new() { Puuid = "two", GameName = "Second" }, MatchKeys = ["2-100", "1-100"] };
        var c = new PlayerMatchInfo { Player = new() { Puuid = "three" }, MatchKeys = ["1-200", "2-200"] };
        new PartyDetector().Detect([a,b,c]);
        Check(a.PartyId == b.PartyId && a.PartyId != null && c.PartyId == null, "repeat teammate vs opponent");
        var examples = Enumerable.Range(0, 24).Select(i => sample with { Id = 200 + i, At = DateTime.Today.AddDays(-i),
            Win = i % 4 != 0, Mvp = i % 4 == 1, Role = new[] { "中路","打野","上路","下路","辅助" }[i%5] }).ToList();
        a.Samples = examples.Take(3).Append(sample with { Queue = 450 }).ToList();
        Check(Scouting.Player(a, 1, 420, "未知").Score == "—", "small sample / mixed queues");
        a.Samples = examples;
        var report = Scouting.Player(a, 1, 420, "中路");
        Check(int.Parse(report.Score) is >= 0 and <= 100 && report == Scouting.Player(a, 1, 420, "中路"), "repeatable score");
        a.Player.SoloRank = b.Player.SoloRank = c.Player.SoloRank = "钻石 III(10)";
        b.Samples = c.Samples = examples;
        Check(Scouting.RelativeRank(a,[a,b,c],420).Contains("2 人") &&
              Scouting.RelativeRank(a,[a,c],420).Contains("不足"),"same-tier cohort size");
        Check(Scouting.Lineup([0,1,54]).Contains("已选 2") && Scouting.Lineup([]).Contains("待确认"),"partial draft");
        var dir = Directory.CreateTempSubdirectory("league-test-");
        try
        {
            var db = new Archive(dir.FullName);
            var profile = new Profile("region/self", "测试服 · 样例");
            db.Write(profile, examples, new("other", "Other", "避免组队", "private"), new Layout(Enabled:true));
            db.Write(profile, examples);
            db.Write(profile, roster: new Roster(200, ["self"]));
            db.Write(profile, examples);
            var loaded = db.Load(profile.Key);
            Check(loaded.Games.First().Peers.First().Party == false, "confirmed solo survives sync");
            Check(loaded.Games.Count == 24 && loaded.Meetings("other").Count() == 24 && loaded.Layout.Enabled, "archive upsert");
            Check(db.Load("region/other").Notes.Count == 0 && db.Load("elsewhere/self").Games.Count == 0, "profile isolation");
            db.Write(profile, note: new("other", "Changed", "", ""));
            Check(db.Load(profile.Key).Notes.Count == 0, "clear note after rename");
            var prefs = new Goals().Toggle(200);
            db.Write(profile,goals:prefs);
            Check(db.Training(profile.Key).Starred(200) && !db.Training("elsewhere/self").Starred(200), "favorites isolated");
            var monday = new DateTime(2026,12,21);
            var two = new[] { sample with { At = monday },sample with { At = monday.AddDays(-1) } };
            Check(Growth.Period(two,monday,1,null).Games.Length == 1 &&
                  Growth.Period(two,monday,2,null).Games.Length == 2 &&
                  Growth.Period(two,monday,3,monday).Games.Length == 1 &&
                  Growth.Progress([],prefs)[1].Value == "—","training goals and date boundaries");
            db.Backup();
            Check(File.Exists(Path.Combine(dir.FullName,"matches.backup.db")), "sqlite daily backup");
            Smoke(db, profile);
            db.Clear(profile.Key);
            using (var backup = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
            {
                DataSource = Path.Combine(dir.FullName,"matches.backup.db"), Pooling = false
            }.ToString()))
            {
                backup.Open();
                using var cmd = backup.CreateCommand();
                cmd.CommandText = "SELECT COUNT(*) FROM records WHERE owner=$p";
                cmd.Parameters.AddWithValue("$p",profile.Key);
                Check(Convert.ToInt64(cmd.ExecuteScalar()) == 0, "deleted profile purged from backup");
            }
            Check(db.Accounts().Count == 0 && db.Load(profile.Key).Games.Count == 0, "profile deletion");
        }
        finally
        {
            foreach (var f in dir.GetFiles()) f.Delete();
            dir.Delete();
        }
    }

    // ElementHost can evaluate foreground brushes before the first Present call.
    private static void CheckHomeBrushes(HomeView view, string stage)
    {
        static IEnumerable<System.Windows.Controls.TextBlock> TextBlocks(System.Windows.DependencyObject parent)
        {
            foreach (var child in System.Windows.LogicalTreeHelper.GetChildren(parent).OfType<System.Windows.DependencyObject>())
            {
                if (child is System.Windows.Controls.TextBlock text) yield return text;
                else foreach (var nested in TextBlocks(child)) yield return nested;
            }
        }
        var labels = TextBlocks(view).Where(t => t.Style != null).ToArray();
        Check(labels.Length > 0 && labels.All(t => t.Foreground != null), "WPF text foreground " + stage);
    }

    private static void Smoke(Archive db, Profile p)
    {
        using var form = new FormMain();
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        var type = form.GetType();
        var load = type.GetMethod("FormMain_Load", flags)!;
        form.Load -= (EventHandler)load.CreateDelegate(typeof(EventHandler), form);
        CheckHomeBrushes(new HomeView(form,db,_ => { }), "before first presentation");
        // Match production startup order while keeping the archive and client isolated.
        form.Load += (_, _) =>
        {
            form.InitializeWorkspace(new LeagueConfig { Theme = "深色" }, db);
            form.Location = new Point(-32000,-32000);
        };
        form.StartPosition = FormStartPosition.Manual;
        form.Location = new Point(-32000,-32000);
        form.ShowInTaskbar = false;
        form.Show();
        Application.DoEvents();
        var nav = form.imageTabControl1;
        var page = nav.TabPages[3];
        var dash = page.Controls.OfType<Dashboard>().Single();
        var home = (HomeView)nav.TabPages[4].Controls.OfType<System.Windows.Forms.Integration.ElementHost>().Single().Child;
        Check(nav.SelectedIndex == 4 && home.IsLoaded && home.ActualWidth > 0, "WPF startup on form load");
        CheckHomeBrushes(home, "on first render with no profile");
        nav.SelectedTab = page;
        dash.Switch(p);
        dash.Palette();
        var fixture = db.Load(p.Key);
        var demo = fixture.Games.Select((g,i) => g with
        {
            At = DateTime.Today.AddDays(-(i/3)).AddHours(21-(i%3)*3-i%4),
            Hero = new[] {"安妮","拉克丝","阿狸","赵信","艾希","蕾欧娜"}[i%6],
            Win = (i*7)%11 < 6, Kills = i*3%13+1, Deaths = i*7%9+1, Assists = i*4%17,
            Seconds = 1300 + (i*131)%1040, Participation = .4 + (i*7%46)/100d,
            DamageShare = .12 + (i*3%19)/100d, CsMin = 5 + (i*9%26)/10d, Mvp = i%11==0
        }).ToList();
        var ranks = demo.Select((g,i) => new RankPoint(g.At,$"单双排 铂金 I · {94 - i*3 - (i*3%11)} LP",
            1900+94-i*3-(i*3%11),420)).ToList();
        dash.Receive(p, fixture with { Games = demo, Ranks = ranks });
        nav.SelectedIndex = 4;
        Application.DoEvents();
        CheckHomeBrushes(home, "on dark home");
        Check(((HomeModel)home.DataContext).Games.Length == 5, "WPF home model and navigation");
        void HomeShot(string name,System.Windows.FrameworkElement? element = null)
        {
            var home = element ?? (System.Windows.FrameworkElement)nav.SelectedTab!.Controls.OfType<System.Windows.Forms.Integration.ElementHost>().Single().Child;
            Application.DoEvents();
            home.UpdateLayout();
            if (Environment.GetEnvironmentVariable("LEAGUE_TEST_IMAGES") is not string output) return;
            var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(home);
            var view = new System.Windows.Media.Imaging.RenderTargetBitmap((int)(home.ActualWidth*dpi.DpiScaleX),
                (int)(home.ActualHeight*dpi.DpiScaleY),dpi.PixelsPerInchX,dpi.PixelsPerInchY,System.Windows.Media.PixelFormats.Pbgra32);
            home.BeginAnimation(System.Windows.UIElement.OpacityProperty,null);
            view.Render(home);
            var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
            png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(view));
            using var memory = new MemoryStream();
            png.Save(memory);
            memory.Position = 0;
            using var content = new Bitmap(memory);
            using var frame = new Bitmap(form.Width,form.Height);
            form.DrawToBitmap(frame,new Rectangle(Point.Empty,form.Size));
            var holder = nav.SelectedTab!.Controls.OfType<System.Windows.Forms.Integration.ElementHost>().Single();
            using (var graphics = Graphics.FromImage(frame))
                graphics.DrawImageUnscaled(content,form.PointToClient(holder.PointToScreen(Point.Empty)));
            frame.Save(Path.Combine(output,name+".png"),System.Drawing.Imaging.ImageFormat.Png);
        }
        HomeShot("home");
        var fold = form.Controls.Find("ToggleRail",true).OfType<Button>().FirstOrDefault();
        var rail = form.Controls.Find("growth",true).Single().Parent!;
        int wide = rail.Width;
        fold?.PerformClick();
        Check(rail.Width < wide && rail.Controls.Cast<Control>().All(b => !string.IsNullOrEmpty(b.AccessibleName)),
            "compact navigation preserves accessible names");
        fold!.PerformClick();
        Check(rail.Width == wide, "expanded navigation");
        var route = type.GetMethod("Route", flags)!;
        route.Invoke(form,["journal"]);
        Application.DoEvents();
        Check(nav.SelectedIndex > 4 && nav.SelectedTab!.Controls.OfType<System.Windows.Forms.Integration.ElementHost>().Any(),
            "local WPF match browser route");
        var journal = (JournalView)nav.SelectedTab!.Controls.OfType<System.Windows.Forms.Integration.ElementHost>().Single().Child;
        HomeShot("journal",journal);
        journal.Filter.Text = "安妮";
        Check(journal.Rows.Items.Count == 4,"local filter by champion");
        journal.Filter.Text = "";
        Check(journal.Rows.Items.Count == 24,"local filter reset");
        var snapshot = journal.Rows.ItemsSource;
        journal.Present(p,dash.Selection);
        Check(ReferenceEquals(snapshot,journal.Rows.ItemsSource),"same lobby update keeps journal scroll and row source");
        journal.Result.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Check(journal.Rows.Items.Count == 13,"local win-only results");
        journal.Result.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Check(journal.Rows.Items.Count == 11,"local loss-only results");
        journal.Result.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        route.Invoke(form,["career"]);
        Check(nav.SelectedIndex == 3 && dash.Section == 5, "career archive shortcut");
        route.Invoke(form,["home"]);
        form.Controls.Find("growth",true).OfType<Button>().Single().PerformClick();
        HomeShot("growth");
        Check(((HomeModel)home.DataContext).Title == "成长中心", "career view");
        nav.SelectedTab = page;
        var tabs = dash.Controls.OfType<TabControl>().Single();
        for (int i = 0; i < tabs.TabCount; i++)
        {
            tabs.SelectedIndex = i;
            Capture($"tab{i}");
        }
        Check(tabs.TabCount == 7 && tabs.TabPages[1].Controls.OfType<ListView>().Single().Items.Count == 24,
            $"all dashboard views and match count at {form.DeviceDpi} DPI");
        void Capture(string name)
        {
            Application.DoEvents();
            using var bmp = new Bitmap(form.Width, form.Height);
            form.DrawToBitmap(bmp, new Rectangle(Point.Empty, bmp.Size));
            if (Environment.GetEnvironmentVariable("LEAGUE_TEST_IMAGES") is string output)
                bmp.Save(Path.Combine(output, name+".png"));
        }
        tabs.SelectedIndex = 0;
        var originalSize = form.ClientSize;
        form.ClientSize = new Size(1420,900);
        Capture("compact");
        form.ClientSize = originalSize;
        nav.SelectedIndex = 2;
        Capture("settings");
        var appearance = nav.TabPages[2].Controls.Find("SettingsMenu",true).Single();
        static IEnumerable<Control> Descendants(Control c) =>
            c.Controls.Cast<Control>().SelectMany(k => Descendants(k).Prepend(k));
        Descendants(appearance).OfType<Button>().Single(b => b.Text == "外观与诊断").PerformClick();
        Capture("personalize");
        Check(Descendants(nav.TabPages[2]).Any(c => c.Visible && c.AccessibleName=="阅读缩放"),"personalization section");
        if (int.TryParse(Environment.GetEnvironmentVariable("LEAGUE_TEST_CYCLES"),out int cycles) && cycles > 0)
        {
            var metrics = new League.Infrastructure.RuntimeMetrics();
            var config = form.GetAppConfig();
            Console.WriteLine("Before " + metrics.Sample(0));
            for (int i=0; i<cycles; i++)
            {
                config.Theme = i%2 == 0 ? "浅色" : "深色";
                config.AccentColor = i%3 == 0 ? "青玉" : "冰蓝";
                config.ReadingScale = i%2 == 0 ? 90 : 115;
                config.EnableMotion = false;
                type.GetMethod("ApplyPalette",flags)!.Invoke(form,null);
                foreach (string dest in new[]{"home","journal","career","growth"})
                {
                    route.Invoke(form,[dest]);
                    Application.DoEvents();
                }
                if (journal.Rows.Items.Count!=24 || !home.IsLoaded || home.Splash.Opacity > 1)
                    throw new InvalidOperationException("route stress");
            }
            Console.WriteLine("After " + metrics.Sample(0));
            Check(nav.SelectedIndex==4, $"repeated theme, route and scaling x{cycles}");
            config.Theme = "深色";
            config.AccentColor = "鎏金";
            config.ReadingScale = 100;
            config.EnableMotion = true;
            type.GetMethod("ApplyPalette",flags)!.Invoke(form,null);
        }
        nav.SelectedIndex = 0;
        form.panelMatchList.Controls.Add(new WaitingScene(WaitingScene.State.Offline));
        Capture("welcome");
        var state = (League.UIState.FormUiStateManager)type.GetField("_uiManager", flags)!.GetValue(form)!;
        state.LcuReady = state.IsGame = true;
        nav.SelectedIndex = 1;
        var manager = new PlayerCardUIManager(form);
        form.tableLayoutPanel1.Dock = DockStyle.Fill;
        form.tableLayoutPanel1.Visible = true;
        var examples = db.Load(p.Key).Games;
        for (int i=0;i<10;i++)
        {
            var info = new PlayerMatchInfo { Player = new() { Puuid = $"example{i}", SummonerId = i+1, GameName = $"示例玩家 {i+1}",
                ChampionId = 1, SoloRank = "钻石 IV", FlexRank = "铂金 I", IsPublic = "公开", SummonerLevel = 142 }, Samples = examples };
            foreach (var game in examples.Take(10))
                info.MatchItems.Add(new ListViewItem(["",game.Mode,"5/0/5",game.At.ToString("yyyy-MM-dd")])
                    { ForeColor = game.Win ? Color.Green : Color.Red });
            manager.CreateLoadingPlayerMatch(info, i<5, i/5, i%5, info.Player.Puuid, "中路");
        }
        Capture("players");
        Check(form.tableLayoutPanel1.Visible && !form.penalGameMatchData.Controls.OfType<WaitingScene>().Any() &&
            form.tableLayoutPanel1.Controls.Count == 10 && form.BattleRows().Count == 12, "ten player cards with two lineups");
        nav.SelectedIndex = 4;
        form.GetAppConfig().Theme = "浅色";
        type.GetMethod("ApplyPalette",flags)!.Invoke(form,null);
        CheckHomeBrushes(home, "after switching to light career view");
        Check(!form.NightMode && ((HomeModel)home.DataContext).Games.All(x => !x.Dark),"shared light theme");
        FormMain.Globals.CurrentPuuid = "self";
        type.GetField("_activeProfile",flags)!.SetValue(form,p);
        form.UpdateLive(p,fixture);
        var changed = type.GetMethod("OnSummonerChanged",flags)!;
        changed.Invoke(form,["self"]);
        Check(form.Live(p),"same-account client event keeps profile");
        changed.Invoke(form,[null]);
        Application.DoEvents();
        Check(!form.Live(p) && FormMain.Globals.CurrentPuuid == null && dash.SelectedProfile == null &&
              ((HomeModel)home.DataContext).Games.Length == 0,"account logout clears archive views");
        Check(journal.Rows.Items.Count == 0, "logout clears hidden journal");
        form.Hide();
    }
}
