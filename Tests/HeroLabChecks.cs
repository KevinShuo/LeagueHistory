using League.Insights;
using Newtonsoft.Json.Linq;

namespace League.Tests;

internal static class HeroLabChecks
{
    private static void Check(bool ok, string label)
    {
        if (!ok) throw new InvalidOperationException("HeroLab " + label);
        Console.WriteLine("PASS " + label);
    }

    internal static void Run()
    {
        var profile = new Profile("test/me", "本地档案");
        var ally = new Peer("ally","队友","李青",true,null,64,"打野");
        var rival = new Peer("enemy","对手","阿狸",false,null,103,"中路");
        var games = Enumerable.Range(1,23).Select(i => new Game
        {
            Id = i, Queue = 420, Role = "中路", OwnerId = "me", ParticipantId = 1, Hero = "安妮", ChampionId = 1,
            At = new DateTime(2026,11,1).AddDays(i), Seconds = 1500, Win = i <= 10 || i > 20, Kills = i, Deaths = 2,
            Assists = 5, Patch = i <= 10 ? "16.20" : "16.21", Keystone = i == 1 ? 8112 : 0, Build = "999,888",
            ChampionDamage = i == 9 ? 31415 : null, PentaKills = i == 11 ? 1 : null,
            Peers = i == 1 ? [rival, rival with { ChampionId = 7 }, ally] : [rival, ally, ally]
        }).ToList();
        var first = games[0];
        games.AddRange([first, first with { Id = 30, Queue = 440 }, first with { Id = 31, Role = "上路" },
            first with { Id = 32, ChampionId = 22, Hero = "艾希" }, first with { Id = 33, OwnerId = "elsewhere" }]);
        games.Reverse();
        var report = HeroStats.Analyze(profile, games, 1, 420, "中路");
        Check(report.Matches.Length == 23 && report.Growth.Select(x => x.Count).SequenceEqual([10,10,3]) &&
            report.Growth[0].Wins == 10 && report.Growth[1].Wins == 0 && report.Growth[2].Wins == 3 &&
            report.Growth[2].Kda > report.Growth[1].Kda, "hero growth uses chronological disjoint tens and a labeled partial block");
        Check(report.Duels.Single().Count == 22 && report.Duels.Single().Wins == 12 &&
            report.Partners.Single().Count == 23 && report.Partners[0].Wins == 13,
            "hero duel omits ambiguous roles and duplicate ally contributes once");
        Check(report.Patches.Length == 2 && report.Runes.Single().Count == 1 &&
            report.Runes[0].Evidence.Contains("样本") && report.Bests.Any(b => b.Match.Id == 9) &&
            report.Bests.Any(b => b.Match.Id == 11), "patch, rare rune, damage and pentakill records retain evidence");
        Check(HeroStats.Analyze(profile, games, 1, 420).Lanes.Length == 2 &&
            HeroStats.Analyze(profile, games, 999, 420).Growth.Length == 0, "hero role distributions and empty filter");
        var folder = Directory.CreateTempSubdirectory("hero-stats-");
        try
        {
            var db = new Archive(folder.FullName);
            db.Write(profile, report.Matches);
            var line = Timeline.Read(first,JObject.Parse("""
                {"gameId":1,"participants":[{"participantId":1,"puuid":"me"}],
                "frames":[{"timestamp":60000,"events":[
                    {"type":"ITEM_PURCHASED","participantId":2,"itemId":1004,"timestamp":1000},
                    {"type":"ITEM_PURCHASED","participantId":1,"itemId":1001,"timestamp":3000},
                    {"type":"ITEM_UNDO","participantId":1,"beforeId":1001,"timestamp":3000},
                    {"type":"ITEM_PURCHASED","participantId":1,"itemId":1056,"timestamp":4000},
                    {"type":"ITEM_PURCHASED","participantId":1,"itemId":2003,"timestamp":5000}
                ]}]}
                """));
            db.StoreTimeline(profile, first, line);
            var order = report.Orders(db, profile, default).Single();
            Check(order.Match.Id == 1 && order.Events.Select(e => e.Item).SequenceEqual([1001,1001,1056,2003]) &&
                order.Events[1].Caption.Contains("撤销") && report.Orders(db,new("test/other","其他"),default).Length == 0,
                "purchase order uses owned timeline events including undo, excludes final builds and other participants");
            using var view = new HeroLab(db, profile, games, 1, true) { StartPosition = FormStartPosition.Manual,
                Location = new Point(-32000,-32000) };
            view.Show();
            Application.DoEvents();
            var graph = view.Controls.Find("growth", true).Single();
            Check(graph.AccessibleName?.Contains("1–10") == true, "hero chart exposes ten-game intervals");
            var pages = view.Controls.OfType<TabControl>().Single();
            Check(pages.SelectedIndex == 0 && view.Controls.OfType<Label>().Any(x => x.Text.Contains("纪录")),
                "first tab explains the displayed highlight records");
            if (Environment.GetEnvironmentVariable("LEAGUE_TEST_IMAGES") is string output)
            {
                using var image = new Bitmap(view.Width, view.Height);
                view.DrawToBitmap(image,new Rectangle(Point.Empty,image.Size));
                image.Save(Path.Combine(output,"hero-lab.png"));
            }
            pages.SelectedIndex = 3;
            var details = pages.SelectedTab!.Controls.OfType<TextBox>().Single();
            var until = Environment.TickCount64 + 5000;
            while (details.Text.Length == 0 && Environment.TickCount64 < until)
            {
                Application.DoEvents();
                Thread.Sleep(10);
            }
            Check(details.Text.Contains("撤销") && details.Text.Contains("00:05"),
                "selecting the build tab loads all transactions in time order");
            pages.SelectedIndex = 1;
            Check(view.Controls.OfType<Label>().Any(l => l.Text.Contains("22/24")),
                "visible matchup sample discloses coverage of active filters");
            view.Close();
        }
        finally { folder.Delete(true); }
    }
}
