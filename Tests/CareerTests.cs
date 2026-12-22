using League.Insights;
using Newtonsoft.Json.Linq;
using W = System.Windows;
using UI = System.Windows.Controls;
using Imaging = System.Windows.Media.Imaging;

namespace League.Tests;

internal static class CareerTests
{
    private static void Check(bool value, string name)
    {
        if (!value) throw new InvalidOperationException(name);
        Console.WriteLine("PASS " + name);
    }

    internal static void Run()
    {
        var t = new DateTime(2024, 2, 29);
        var basic = new Game { At = t, Id = 1, ChampionId = 1, Hero = "Annie", Kills = 8, Deaths = 2,
            Assists = 5, Win = true, Queue = 420, Seconds = 1800 };
        Game[] games = [
            basic with { Id = 2, At = t.AddHours(20), Hero = "安妮", CsMin = 8, Mvp = true },
            basic with { Id = 3, At = t.AddDays(-7), Deaths = 6, CsMin = 5, Participation = .5 },
            basic,
            basic with { Id = 4, At = t.AddDays(-4), Win = false, ChampionId = 2, Hero = "Olaf", Deaths = 11 },
            basic with { Id = 5, At = t.AddYears(-1), Win = false }
        ];
        RankPoint[] ranks = [new(t, "A", 100, 420), new(t.AddHours(10), "B", 120, 420), new(t, "C", 90, 440)];
        SeasonMark[] marks = [new(t, "第二段"), new(t.AddDays(-7), "第一段")];
        var seasons = Career.Seasons(games, ranks, marks, t);
        Check(seasons.Length == 3 && seasons[0].Name == "第二段" && seasons[0].Games.Length == 2 &&
            seasons[0].Peaks.Select(p => p.Label).SequenceEqual(["B", "C"]) &&
            seasons[1].Games.Length == 2 && seasons[2].Games.Single().Id == 5, "nonoverlapping local season boundaries and separate queue peaks");
        Check(Career.Seasons(games, [], [], t).Length == 2, "year fallback when no season was defined");
        var hero = Career.Heroes(games).First();
        Check(hero.Games.Length == 4 && hero.Name == "安妮" && hero.Games.First().Id == 2 &&
            hero.Games.Last().Id == 5, "hero career by ID survives localized names");
        var records = Career.Records(games);
        Check(records.Single(x => x.Name == "最高分均补刀").Match.Id == 2 &&
            records.All(x => x.Name != "最高输出占比") && Career.Records([]).Length == 0,
            "personal best links to a match and omits unavailable metrics");
        Check(Career.Badges(games).Single(b => b.Name == "三连胜").Value == 2 &&
            Career.Badges([]).All(b => !b.Unlocked), "streaks use chronological order and empty archive grants no badges");
        var highlights = Enumerable.Range(0, 100).Select(i => basic with { Id = 100 + i, ChampionDamage = i * 100,
            PentaKills = i == 42 ? 1 : 0 }).ToList();
        var json = Row(11);
        var player = (JObject)json["participants"]![0]!;
        player["pentaKills"] = 1;
        player["totalDamageDealtToChampions"] = 7777;
        var parsed = Game.Read(new JArray(json, Row(10)), "self");
        Check(parsed[0] is { ChampionDamage: 7777, PentaKills: 1 } && parsed[1] is { ChampionDamage: null, PentaKills: null },
            "parsed game preserves absent damage and pentakills");
        Check(Career.Records(highlights).Single(r => r.Name == "最高英雄伤害").Match.Id == 199 &&
            !records.Any(r => r.Name == "最高英雄伤害") && !Career.Badges(games).Any(b => b.Name == "五杀") &&
            Career.Badges(highlights).Single(b => b.Name == "五杀").Unlocked &&
            Career.Badges(highlights).Single(b => b.Name == "单英雄百场").Unlocked,
            "damage record, pentakill and hundred games on one champion require field evidence");
        var days = Career.Month(games, t);
        Check(days.Length == 42 && days[0].Date.DayOfWeek == DayOfWeek.Monday &&
            days.Single(d => d.Date == t).Games.Length == 2 && days.Sum(d => d.Games.Length) == 4,
            "calendar leap day and local day boundaries");
        var training = Growth.Training(games, t, new Goals());
        Check(training[1].Current == 2 && training[1].Previous == 6 && training[1].Improved == true &&
            training[2].Current == 8 && training[2].Samples == 1 && training[3].Improved == null,
            "training compares same weekdays, direction and known samples");

        var dir = Directory.CreateTempSubdirectory("league-career-");
        try
        {
            var db = new Archive(dir.FullName);
            var account = new Profile("A/self", "Archive test");
            db.SaveSeasons(account, marks);
            Check(db.Seasons(account.Key).Length == 2 && db.Seasons("B/self").Length == 0,
                "season preferences isolated by region");
            View(account, games.ToList(), ranks, marks);
            Task.Run(() => Sync(db, account, dir.FullName)).GetAwaiter().GetResult();
            db.Clear(account.Key);
            Check(db.Seasons(account.Key).Length == 0 && db.SyncPoint(account.Key).Next == 0, "archive deletion removes sync position and season settings");
        }
        finally { dir.Delete(true); }
    }

    private static void View(Profile profile, List<Game> games, RankPoint[] ranks, SeasonMark[] marks)
    {
        var view = new CareerView(_ => { }, (_, rows) => marks = rows);
        var today = DateTime.Today;
        var rows = games.Select(g => g with { At = today + (g.At - new DateTime(2024, 2, 29)) })
            .OrderByDescending(g => g.At).ToList();
        void Draw(CareerPage page, bool night = true)
        {
            view.Palette(night);
            view.Present(page, profile, rows, ranks, marks, new());
            W.Size size = new(888, 475);
            view.Measure(size);
            view.Arrange(new W.Rect(size));
            view.UpdateLayout();
            if (Environment.GetEnvironmentVariable("LEAGUE_TEST_IMAGES") is not string output) return;
            var image = new Imaging.RenderTargetBitmap((int)size.Width, (int)size.Height, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
            image.Render(view);
            var png = new Imaging.PngBitmapEncoder();
            png.Frames.Add(Imaging.BitmapFrame.Create(image));
            using var file = File.Create(Path.Combine(output, $"career-{page}-{night}.png"));
            png.Save(file);
        }
        Draw(CareerPage.Calendar);
        var cell = view.Days.Children.OfType<UI.Button>().Single(b => ((CareerDay)b.Tag).Date == today);
        cell.RaiseEvent(new W.RoutedEventArgs(UI.Button.ClickEvent));
        Check(view.DayMatches.Items.Count == 2, "heatmap day selection uses local matches");
        Draw(CareerPage.Seasons);
        view.Start.SelectedDate = today;
        view.SeasonName.Text = "test";
        view.SaveSeason.RaiseEvent(new W.RoutedEventArgs(UI.Button.ClickEvent));
        Check(marks.Any(s => s.Name == "test" && s.Start == today), "career season editor saves local boundaries");
        Draw(CareerPage.Records);
        Draw(CareerPage.Training);
        Draw(CareerPage.Heroes, false);
        view.Search.Text = "Olaf";
        Check(view.Heroes.Items.Count == 1 && view.HeroGames.Items.Count == 1, "hero lookup and individual match list");
        view.Reset();
        Check(view.Heroes.Items.Count == 0 && view.DayMatches.Items.Count == 0, "switching profiles clears hidden career lists");
    }

    private static JObject Row(int id) => JObject.FromObject(new { gameId = id, gameDuration = 1800,
        gameCreation = 1712000000000L + id, queueId = 420,
        participants = new[] { new { puuid = "self", championId = 1, teamId = 100, kills = 3, deaths = 2, assists = 1, win = true } } });

    private static async Task Sync(Archive db, Profile p, string root)
    {
        List<int> offsets = [];
        Task<JArray?> Page(int index, int count, CancellationToken token)
        {
            offsets.Add(index);
            return Task.FromResult<JArray?>(index switch {
                0 => new JArray(Row(5), new JObject(), Row(4)),
                3 => new JArray(Row(4), Row(3)),
                5 => null,
                _ => throw new InvalidOperationException("unexpected page")
            });
        }
        var stopped = await CareerSync.Run(db, p, Page, true, default);
        Check(stopped.Failed && stopped.Added == 3 && offsets.SequenceEqual([0, 3, 5]) &&
            db.SyncPoint("B/self").Next == 0, "raw page offsets, deduplication and failure checkpoint");
        db = new Archive(root);
        offsets.Clear();
        var done = await CareerSync.Run(db, p, (index, _, _) =>
        {
            offsets.Add(index);
            return Task.FromResult<JArray?>(index == 5 ? new JArray(Row(2), Row(1)) : new JArray());
        }, true, default);
        Check(!done.Failed && done.Point.Exhausted && db.Load(p.Key).Games.Count == 5 && offsets.SequenceEqual([5, 7]),
            "historical sync survives archive reopen and stops on an empty response");
        offsets.Clear();
        var update = await CareerSync.Run(db, p, (index, _, _) =>
        {
            offsets.Add(index);
            return Task.FromResult<JArray?>(new JArray(Row(6), Row(5), Row(4)));
        }, false, default);
        Check(offsets.SequenceEqual([0]) && update.Added == 1 && update.Point.Next == 8 &&
            db.Load(p.Key).Games.Count == 6, "incremental head overlap shifts saved history position");
        using var cancellation = new CancellationTokenSource();
        try
        {
            await CareerSync.Run(db, p, (_, _, _) =>
            {
                cancellation.Cancel();
                return Task.FromResult<JArray?>(new JArray(Row(7)));
            }, false, cancellation.Token);
            throw new InvalidOperationException("expected cancellation");
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        Check(db.Load(p.Key).Games.Count == 6 && db.SyncPoint(p.Key) == update.Point,
            "cancelled page cannot advance checkpoint or write results");
        var loop = await CareerSync.Run(db, p, (_, _, _) => Task.FromResult<JArray?>(new JArray(Row(2), Row(1))), true, default);
        Check(loop.Failed && db.SyncPoint(p.Key).Next == 8, "repeated history page cannot silently advance the cursor");
        var invalid = new Profile("C/self", "Skipped first game");
        Task<JArray?> WithRemake(int _, int count, CancellationToken token) =>
            Task.FromResult<JArray?>(new JArray(new JObject(), Row(3), Row(2), Row(1)));
        await CareerSync.Run(db, invalid, WithRemake, false, default);
        var same = await CareerSync.Run(db, invalid, WithRemake, false, default);
        Check(same.Added == 0 && same.Point.Next == 4, "a skipped first row does not repeatedly shift the cursor");
        var sub = new Profile("D/self", "another profile");
        var batches = await CareerSync.Run(db, sub, (index, size, _) =>
            Task.FromResult<JArray?>(new JArray(Row(1000 - index))), true, default);
        Check(batches.Pages == 20 && batches.Point.Next == 20 && !batches.Point.Exhausted,
            "history batch is bounded and can resume without claiming full coverage");
        var earlier = db.SyncPoint(sub.Key);
        var wrong = await CareerSync.Run(db, sub, (_, _, _) =>
            Task.FromResult<JArray?>(new JArray(new JObject())), true, default);
        Check(wrong.Failed && db.SyncPoint(sub.Key) == earlier, "no checkpoint advance for unrecognized matches");
    }
}
