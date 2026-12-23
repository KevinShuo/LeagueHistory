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
    private static void Main(string[] args)
    {
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        League.Program.ConfigureDesktop();
        if (args is ["--workspace-endurance",var duration] && int.TryParse(duration,out int seconds) && seconds is >= 30 and <= 86400)
        {
            Endurance.Workspace(seconds);
            return;
        }
        System.Windows.Media.RenderOptions.ProcessRenderMode=System.Windows.Interop.RenderMode.SoftwareOnly;
        PreferenceChecks.Run();
        SevenChecks.Run();
        ThemeSixChecks.Run();
        SixChecks.Run();
        DevelopmentChecks.Run();
        HeroLabChecks.Run();
        TrainingChecks.Run();
        SocialLabChecks.Run();
        AssistantChecks.Run();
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

    private static void CheckHomeRefresh(FormMain form, HomeView home, HomeModel overview, Archive db,
        Profile p, Dashboard dash, Action<string> route)
    {
        void Period(string tag)
        {
            var button = home.Periods.Children.OfType<System.Windows.Controls.Button>().Single(b => Equals(b.Tag,tag));
            button.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        }
        var dot = home.Curve.Children.OfType<System.Windows.Shapes.Ellipse>().First();
        route("home");
        Check(overview.Title=="首页概览" && overview.SwitchTitle=="查看成长报告","返回首页刷新标题和切换按钮");
        route("growth");
        Application.DoEvents();
        Check(home.Curve.Children.Contains(dot),"相同宽度和数据下复用段位曲线");
        Period("0");
        Check(((HomeModel)home.DataContext).Report.Title=="今日" && !home.Curve.Children.Contains(dot),
            "切换日报重算统计和段位曲线");
        Period("1");
        var goals = db.Training(p.Key);
        var weekly = (HomeModel)home.DataContext;
        db.Write(p,goals:goals with { Plans=[] });
        home.Present(p,dash.Selection,false);
        Check(ReferenceEquals(weekly,home.DataContext) && !weekly.PlanSummary.Contains("中路"),
            "取消计划后保留周报并刷新训练摘要");
        db.Write(p,goals:goals with { Games=goals.Games+1 });
        home.Present(p,dash.Selection,false);
        Check(((HomeModel)home.DataContext).Lines[0].Target.Contains($"{goals.Games+1} 场"),
            "同一档案调整周目标后刷新首页");
        db.Write(p,goals:goals);
        form.GetAppConfig().HomeCards=["参团率"];
        home.Present(p,dash.Selection,false);
        form.GetAppConfig().HomeCards[0]="分均视野";
        home.Present(p,dash.Selection,false);
        Check(((HomeModel)home.DataContext).Metrics is [{Label:"分均视野"}],"原地更换自选指标也会刷新");
        form.GetAppConfig().HomeCards=[];
        home.Present(p,dash.Selection with { Games=[dash.Selection.Games[0] with { Id=99999 }] },false);
        Check(((HomeModel)home.DataContext).Games.Single().Match.Id==99999,"同账号新战绩替换旧列表");
        home.Release();
        Check(home.DataContext==null && home.Curve.Children.Count==0,"释放隐藏首页时清空数据和曲线");
        home.Present(p,dash.Selection,true);
        Check(home.DataContext is HomeModel { Games.Length:5 } && home.Curve.Children.Count>0,"释放后重新打开成长中心");
    }

    private static void Smoke(Archive db, Profile p)
    {
        // Standalone DoEvents loops may have restored a plain SynchronizationContext.
        // Match Application.Run so async UI continuations stay on the STA.
        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        var startup = System.Diagnostics.Stopwatch.StartNew();
        using var form = new FormMain();
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        var type = form.GetType();
        var load = type.GetMethod("FormMain_Load", flags)!;
        form.Load -= (EventHandler)load.CreateDelegate(typeof(EventHandler), form);
        CheckHomeBrushes(new HomeView(form,db,_ => { }), "before first presentation");
        // Start from the opposite setting to verify workspace initialization.
        System.Windows.Media.RenderOptions.ProcessRenderMode=System.Windows.Interop.RenderMode.Default;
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
        Console.WriteLine($"BENCHMARK simulated main window construction to first message drain {startup.Elapsed.TotalMilliseconds:F2}ms");
        CheckHomeBrushes(home, "on first render with no profile");
        Check(System.Windows.Media.RenderOptions.ProcessRenderMode==System.Windows.Interop.RenderMode.SoftwareOnly,
            "默认使用低内存渲染，避免显卡驱动为普通桌面控件预分配大块内存");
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
        form.GetAppConfig().HomeModules="recent,-metrics,banner";
        home.Present(p,dash.Selection,false);
        Check(home.Modules.Children.IndexOf(home.Recent)==1 && home.MetricTiles.Visibility==System.Windows.Visibility.Collapsed,
            "首页模块重排与隐藏");
        form.GetAppConfig().HomeModules="banner,metrics,recent";
        home.Present(p,dash.Selection,false);
        Check(((HomeModel)home.DataContext).Games.Length == 5, "WPF home model and navigation");
        form.GetAppConfig().RecentWidthPercent=68;
        home.Present(p,dash.Selection,false);
        Check(home.MatchColumn.Width.Value==68 && home.GoalColumn.Width.Value==32,"首页自定义分栏比例");
        form.GetAppConfig().RecentWidthPercent=61;
        home.Present(p,dash.Selection,false);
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
        using (var desk=new AbilityDesk(form,db,p,dash.Selection))
        {
            desk.StartPosition=FormStartPosition.Manual;
            desk.Location=new(-32000,-32000);
            var metrics=desk.Controls.OfType<TableLayoutPanel>().Single().Controls.OfType<ListView>().Single();
            using var watch=new System.Windows.Forms.Timer { Interval=30 };
            var until=DateTime.UtcNow.AddSeconds(8);
            int count=0, linked=0;
            watch.Tick+=(_,_)=>
            {
                if(metrics.Items.Count==0 && desk.LoadFailure==null && DateTime.UtcNow<until)return;
                watch.Stop();
                count=metrics.Items.Count;
                linked=desk.Controls.OfType<TableLayoutPanel>().Single().Controls.OfType<Panel>()
                    .SelectMany(p=>p.Controls.OfType<ListBox>()).Single().Items.Count;
                if(count>0)DevelopmentChecks.Capture(desk,"ability");
                desk.Close();
            };
            watch.Start();
            desk.ShowDialog(form);
            if(desk.LoadFailure!=null)throw new InvalidOperationException("ability",desk.LoadFailure);
            Check(count==18,"能力中心可查看八维统计、曲线与有效样本");
            Check(linked>0,"缺少对位时间线时默认选中有原局的指标");
        }
        var fold = form.Controls.Find("ToggleRail",true).OfType<Button>().FirstOrDefault();
        var rail = form.Controls.Find("growth",true).Single().Parent!;
        int wide = rail.Width;
        fold?.PerformClick();
        Check(rail.Width < wide && rail.Controls.Cast<Control>().All(b => !string.IsNullOrEmpty(b.AccessibleName)),
            "compact navigation preserves accessible names");
        fold!.PerformClick();
        Check(rail.Width == wide, "expanded navigation");
        bool found=false;
        form.BeginInvoke(() =>
        {
            var search=Application.OpenForms.Cast<Form>().First(f=>f.Text=="搜索与快捷操作");
            search.Controls.OfType<TextBox>().Single().Text="英雄生涯";
            var results=search.Controls.OfType<ListBox>().Single();
            found=results.Items.Count==1 && results.Items[0]!.ToString()!.Contains("英雄生涯");
            search.Close();
        });
        type.GetMethod("PaletteSearch",flags)!.Invoke(form,null);
        Check(found,"全局搜索按名称定位英雄生涯");
        var route = type.GetMethod("Route", flags)!;
        route.Invoke(form,["assistant"]);
        Application.DoEvents();
        Check(nav.SelectedTab?.Text == "战绩助手","战绩助手独立页面可导航");
        var assistant = (AssistantView)nav.SelectedTab!.Controls.OfType<System.Windows.Forms.Integration.ElementHost>().Single().Child;
        assistant.Question.Text = "最近20场中路有哪些退步";
        void Click(System.Windows.Controls.Button button) =>
            button.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Click(assistant.Ask);
        Check(assistant.Rows.Items.Count > 0 && assistant.Adopt.IsEnabled, "助手本地查询与分组建议");
        Click(assistant.Checkpoint);
        Check(db.Memories(p.Key).Count==1,"战绩助手按所选分组保存教练记忆");
        form.BeginInvoke(() =>
        {
            var dialog = Application.OpenForms.Cast<Form>().First(f=>f.Text.StartsWith("教练记忆"));
            Check(dialog.Controls.OfType<ListBox>().Single().Items.Count==1,"记忆窗口显示本档案基线");
            dialog.Close();
        });
        Click(assistant.Memory);
        Click(assistant.Adopt);
        Check(db.Training(p.Key).Active.Length == 1 && assistant.Plans.Items.Count == 1, "采纳训练后立即展示当前计划");
        assistant.Rows.BeginAnimation(System.Windows.UIElement.OpacityProperty,null);
        HomeShot("assistant",assistant);
        Click(assistant.Density);
        Check(db.Training(p.Key).CompactAnalysis,"分析布局按档案保存");
        Click(assistant.Density);
        assistant.AskLocal("最近20场中路为什么总是输");
        var answers = assistant.Rows.ItemsSource;
        var evidence = assistant.ToolText.Text;
        using var pending = new CancellationTokenSource();
        typeof(AssistantView).GetField("analysis",flags)!.SetValue(assistant,pending);
        assistant.Analyze.IsEnabled = false;
        route.Invoke(form,["journal"]);
        route.Invoke(form,["assistant"]);
        Check(pending.IsCancellationRequested && assistant.Analyze.IsEnabled,"离页取消分析，返回后可重新预览请求");
        Check(ReferenceEquals(answers,assistant.Rows.ItemsSource) && evidence.Length>0 &&
            assistant.ToolText.Text==evidence && assistant.Related.Visibility==System.Windows.Visibility.Visible,
            "切页返回战绩助手保留原问题的分析与关联对局");
        assistant.Present(p,dash.Selection with { Games=[] });
        Check(assistant.Rows.Items.Count==0 && assistant.Related.Visibility==System.Windows.Visibility.Collapsed,
            "战绩变化后清除旧分析依据");
        assistant.Present(p,dash.Selection);
        assistant.Release();
        assistant.Present(p,dash.Selection);
        Check(assistant.Rows.Items.Count>0 && assistant.Question.Text.Contains("中路"),"释放助手后按原查询重算");
        route.Invoke(form,["journal"]);
        Application.DoEvents();
        Check(nav.SelectedIndex > 4 && nav.SelectedTab!.Controls.OfType<System.Windows.Forms.Integration.ElementHost>().Any(),
            "local WPF match browser route");
        var journal = (JournalView)nav.SelectedTab!.Controls.OfType<System.Windows.Forms.Integration.ElementHost>().Single().Child;
        HomeShot("journal",journal);
        form.OpenJournal("最近20场");
        Check(journal.Rows.Items.Count==20,"首页指标跳转近期复盘");
        form.OpenJournal("");
        var sample=dash.Selection.Games[0];
        var batch=Enumerable.Range(0,212).Select(i=>sample with {Id=i+1}).ToList();
        journal.Present(p,dash.Selection with { Games=batch });
        Check(journal.Rows.Items.Count==100 && journal.NextPage.IsEnabled,"长列表仅创建当页复盘卡片");
        Click(journal.NextPage);
        Click(journal.NextPage);
        Check(journal.Rows.Items.Count==12 && !journal.NextPage.IsEnabled,"复盘分页保留尾页");
        journal.PinMatch(1); journal.PinMatch(2); journal.PinMatch(1);
        Check(journal.Sheets.Children.Count==2 && journal.Excerpt.Text.Length>0,"复盘标签页去重和对照");
        journal.Present(null,ArchiveData.Empty);
        Check(journal.Sheets.Children.Count==0 && journal.Excerpt.Text=="","清除复盘标签与摘要");
        journal.Present(p,dash.Selection);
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
        Check(((HomeModel)home.DataContext).PlanSummary.Contains("中路"),"首页展示已采纳的个人计划");
        var overview = (HomeModel)home.DataContext;
        form.Controls.Find("growth",true).OfType<Button>().Single().PerformClick();
        HomeShot("growth");
        Check(((HomeModel)home.DataContext).Title == "成长中心", "career view");
        Check(ReferenceEquals(overview,home.DataContext) && overview.SwitchTitle=="返回首页",
            "首页与成长中心共享未变化的统计和列表");
        CheckHomeRefresh(form,home,overview,db,p,dash,destination=>route.Invoke(form,[destination]));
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
        if(int.TryParse(Environment.GetEnvironmentVariable("LEAGUE_SOAK_SECONDS"),out int seconds) && seconds>0)
            Endurance.Run(form,dash,p,destination=>route.Invoke(form,[destination]),seconds);
        if (Environment.GetEnvironmentVariable("LEAGUE_BENCHMARK")=="1")
        {
            var samples=new List<(string Page,double Ms)>();
            var watch=new System.Diagnostics.Stopwatch();
            foreach(var i in Enumerable.Range(0,6))
            foreach(var destination in new[]{"home","journal","assistant","growth"})
            {
                watch.Restart();
                route.Invoke(form,[destination]);
                Application.DoEvents();
                if(i>0) samples.Add((destination,watch.Elapsed.TotalMilliseconds));
            }
            foreach (var group in samples.GroupBy(s => s.Page))
                Console.WriteLine($"BENCHMARK navigation {group.Key} median={group.Select(s => s.Ms).Order().ElementAt(group.Count()/2):F2}ms");
            var timings = samples.Select(s => s.Ms).Order().ToArray();
            var process=System.Diagnostics.Process.GetCurrentProcess();
            using (process)
            {
                // Let pending layout, images and transitions settle, then dispatch native
                // messages normally. A polling loop would itself consume idle CPU.
                static void RunIdle(int seconds)
                {
                    var frame=new System.Windows.Threading.DispatcherFrame();
                    var timer=new System.Windows.Threading.DispatcherTimer { Interval=TimeSpan.FromSeconds(seconds) };
                    timer.Tick+=(_,_)=>{timer.Stop();frame.Continue=false;};
                    timer.Start();
                    System.Windows.Threading.Dispatcher.PushFrame(frame);
                }
                RunIdle(4);
                var start=process.TotalProcessorTime;
                watch.Restart();
                RunIdle(30);
                var cpu=(process.TotalProcessorTime-start).TotalMilliseconds/watch.Elapsed.TotalMilliseconds/Environment.ProcessorCount*100;
                Console.WriteLine($"BENCHMARK 24 games warm navigation median={timings[10]:F2}ms p95={timings[18]:F2}ms idle30s={cpu:F2}%");
            }
        }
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
                foreach (string dest in new[]{"home","journal","assistant","career","growth"})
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
        route.Invoke(form,["assistant"]);
        assistant.Groups.IsDropDownOpen = true;
        Application.DoEvents();
        Check(assistant.Groups.IsDropDownOpen && assistant.Groups.Items.Count > 0,"浅色模式可展开私人教练分组");
        assistant.Groups.IsDropDownOpen = false;
        HomeShot("assistant-light",assistant);
        route.Invoke(form,["home"]);
        form.InsightPhase("InProgress");
        var expected = fixture.Games[1];
        form.MatchIdentity(new JObject { ["gameData"] = new JObject { ["gameId"]=expected.Id } });
        form.InsightPhase("Reconnect");
        form.InsightPhase("Lobby");
        var report = typeof(Dashboard).GetField("latestReport",flags)!;
        Check((report.GetValue(dash) as Game)?.Id == expected.Id, "重连跳过结算仍打开指定编号战报");
        form.InsightPhase("Matchmaking");
        form.InsightPhase("InProgress");
        form.MatchIdentity(new JObject { ["gameData"] = new JObject { ["gameId"]=999999 } });
        form.InsightPhase("WaitingForStats");
        form.InsightPhase("InProgress");
        Check(!dash.Controls.OfType<Label>().Any(l => l.Text.Contains("正在等待本局结算")), "开始新对局时清理旧等待状态");
        var changed = type.GetMethod("OnSummonerChanged",flags)!;
        changed.Invoke(form,["self"]);
        Check(form.Live(p),"same-account client event keeps profile");
        changed.Invoke(form,[null]);
        Application.DoEvents();
        Check(!form.Live(p) && FormMain.Globals.CurrentPuuid == null && dash.SelectedProfile == null &&
              ((HomeModel)home.DataContext).Games.Length == 0,"account logout clears archive views");
        Check(journal.Rows.Items.Count == 0, "logout clears hidden journal");
        Check(assistant.Rows.Items.Count == 0 && assistant.Plans.Items.Count == 0 && assistant.Question.Text == "", "换号清除隐藏助手页面及提问");
        var large=new Profile("region/long","大量对局");
        db.Write(large,Enumerable.Range(1,800).Select(i=>fixture.Games[0] with {Id=i,OwnerId="long"}));
        dash.Switch(large);
        var obsolete=dash.Completion;
        Check(dash.Selection.Partial && dash.Selection.Games.Count==60,"打开大档案时先显示 60 场");
        dash.Switch(p);
        var end=DateTime.UtcNow.AddSeconds(4);
        while(!obsolete.IsCompleted && DateTime.UtcNow<end){Application.DoEvents();Thread.Sleep(5);}
        Check(obsolete.IsCompletedSuccessfully && dash.SelectedProfile==p && dash.Selection.Games.Count==24,
            "快速换号丢弃前一档案的后台结果");
        dash.Switch(large);
        end=DateTime.UtcNow.AddSeconds(6);
        while(!dash.Completion.IsCompleted && DateTime.UtcNow<end){Application.DoEvents();Thread.Sleep(5);}
        Check(dash.Completion.IsCompletedSuccessfully && !dash.Selection.Partial && dash.Selection.Games.Count==800,
            "后台补齐大档案后更新界面");
        dash.Switch(null);
        db.Clear(large.Key);
        form.Hide();
    }
}
