using W = System.Windows;
using UI = System.Windows.Controls;
using Media = System.Windows.Media;

namespace League.Insights;

internal partial class CareerView : UI.UserControl
{
    private readonly Action<Game> open;
    private readonly Action<Profile, SeasonMark[]> save;
    private Profile? profile;
    private CareerPage? active;
    private List<Game> games = [];
    private CareerHero[] heroes = [];
    private SeasonMark[] marks = [];
    private bool dark;
    private DateTime? selected;

    internal CareerView(Action<Game> open, Action<Profile, SeasonMark[]> save)
    {
        this.open = open;
        this.save = save;
        InitializeComponent();
        foreach (var day in "一二三四五六日")
            Weekdays.Children.Add(new UI.TextBlock { Text = "周" + day, Style = (W.Style)Resources["Hint"],
                HorizontalAlignment = W.HorizontalAlignment.Center });
    }

    internal void Palette(bool night)
    {
        dark = night;
        void Set(string key, Color color) => Resources[key] = new Media.SolidColorBrush(Media.Color.FromRgb(color.R, color.G, color.B));
        Set("Base", Studio.Background(dark));
        Set("Surface", Studio.Sheet(dark));
        Set("Ink", Studio.Ink(dark));
        Set("Muted", Studio.Muted(dark));
        Set("Gold", Studio.Accent(dark));
        Set("Line", Studio.Line(dark));
        Set("Tint", Studio.Tint(dark));
        if (active == CareerPage.Calendar && selected.HasValue) ShowMonth(selected.Value);
        if (active == CareerPage.Heroes) DisplayHero();
    }

    internal void Reset()
    {
        profile = null;
        selected = null;
        active = null;
        heroes = [];
        games = [];
        marks = [];
        Search.Clear();
        SeasonName.Clear();
        Start.SelectedDate = null;
        foreach (var list in new UI.ItemsControl[] { Heroes, Marks, SeasonRows, HeroSeasons, HeroBests, HeroGames,
            DayMatches, Records, Badges, Changes, Weeks }) list.ItemsSource = null;
        Days.Children.Clear();
        if (MonthName.ContextMenu is { } menu) { menu.IsOpen = false; MonthName.ContextMenu = null; }
        foreach (var panel in Sections()) panel.Visibility = W.Visibility.Collapsed;
        Empty.Visibility = W.Visibility.Collapsed;
    }

    private UI.Panel[] Sections() => [CalendarPart, SeasonsPart, RecordsPart, HeroesPart, TrainingPart];

    internal void Present(CareerPage page, Profile? owner, List<Game> source, RankPoint[] ranks, SeasonMark[] seasons, Goals goals)
    {
        if (profile?.Key != owner?.Key) Reset();
        if (active != page) Scroll.ScrollToTop();
        active = page;
        profile = owner;
        games = source;
        marks = seasons;
        foreach (var panel in Sections()) panel.Visibility = W.Visibility.Collapsed;
        Empty.Visibility = games.Count == 0 ? W.Visibility.Visible : W.Visibility.Collapsed;
        Empty.Text = profile == null ? "选择本地档案后即可查看生涯。" : "此模式还没有本地对局。可更换模式或连接对应账号同步。";
        var today = DateTime.Today;
        switch (page)
        {
            case CareerPage.Calendar:
                CalendarPart.Visibility = W.Visibility.Visible;
                ShowMonth(selected ?? games.FirstOrDefault()?.At.Date ?? today);
                break;
            case CareerPage.Seasons:
                SeasonsPart.Visibility = W.Visibility.Visible;
                Marks.ItemsSource = marks.OrderByDescending(s => s.Start);
                Start.DisplayDateEnd = today;
                Start.SelectedDate ??= goals.Season?.Date is DateTime start && start <= today ? start : new DateTime(today.Year, 1, 1);
                SaveSeason.IsEnabled = profile != null;
                MarkHint.Text = "";
                SeasonRows.ItemsSource = Career.Seasons(games, ranks, marks, today);
                break;
            case CareerPage.Records:
                RecordsPart.Visibility = W.Visibility.Visible;
                Records.ItemsSource = Career.Records(games);
                Badges.ItemsSource = Career.Badges(games);
                break;
            case CareerPage.Heroes:
                HeroesPart.Visibility = W.Visibility.Visible;
                heroes = Career.Heroes(games);
                ListHeroes();
                break;
            case CareerPage.Training:
                TrainingPart.Visibility = W.Visibility.Visible;
                var monday = today.AddDays(-((int)today.DayOfWeek + 6) % 7);
                Comparison.Text = $"训练改善    {monday:MM.dd} – {today:MM.dd}    /    对比上周 {monday.AddDays(-7):MM.dd} – {today.AddDays(-7):MM.dd}";
                Changes.ItemsSource = Growth.Training(games, today, goals);
                Weeks.ItemsSource = Enumerable.Range(0, 8).Select(i =>
                {
                    var week = Growth.Period(games, i == 0 ? today : monday.AddDays(6 - 7 * i), 1, null);
                    return new { Period = $"{week.Start:MM.dd} – {week.End:MM.dd}", Values = Growth.Progress(week.Games, goals) };
                }).ToArray();
                break;
        }
    }

    private void OpenGame(object sender, W.RoutedEventArgs e)
    {
        switch (((UI.Button)sender).DataContext)
        {
            case ResultRow row: open(row.Match); break;
            case PersonalBest row: open(row.Match); break;
        }
    }

    private void PreviousMonth(object sender, W.RoutedEventArgs e) => ShowMonth(selected!.Value.AddMonths(-1));
    private void NextMonth(object sender, W.RoutedEventArgs e) => ShowMonth(selected!.Value.AddMonths(1));
    private void ThisMonth(object sender, W.RoutedEventArgs e) => ShowMonth(DateTime.Today);
    private void LastMatch(object sender, W.RoutedEventArgs e) => ShowMonth(games[0].At.Date);

    private void ChooseMonth(object sender, W.RoutedEventArgs e)
    {
        var menu = new UI.ContextMenu { PlacementTarget = MonthName, Placement = UI.Primitives.PlacementMode.Bottom };
        foreach (var group in games.GroupBy(g => (g.At.Year, g.At.Month)))
        {
            var day = group.Max(g => g.At.Date);
            var item = new UI.MenuItem { Header = $"{day:yyyy 年 MM 月}   ·   {group.Count()} 场" };
            item.Click += (_, _) => ShowMonth(day);
            menu.Items.Add(item);
        }
        MonthName.ContextMenu = menu;
        menu.IsOpen = true;
    }

    private Media.Brush Shade(int count)
    {
        string[] colors = dark ? ["#172535", "#433825", "#72522C", "#9C6C33", "#D4A95D"]
            : ["#F0EFEC", "#F5E8CE", "#E7C580", "#CB9442", "#98601A"];
        int level = count switch { 0 => 0, 1 => 1, <= 3 => 2, <= 5 => 3, _ => 4 };
        return new Media.SolidColorBrush((Media.Color)Media.ColorConverter.ConvertFromString(colors[level]));
    }

    private void ShowMonth(DateTime date)
    {
        var today = DateTime.Today;
        date = date > today ? today : date.Date;
        var first = new DateTime(date.Year, date.Month, 1);
        var calendar = Career.Month(games, date);
        var matches = calendar.SelectMany(d => d.Games).ToArray();
        MonthName.Content = date.ToString("yyyy 年 MM 月") + "  ▾";
        MonthName.IsEnabled = games.Count > 0;
        MonthSummary.Text = $"{calendar.Count(d => d.Games.Length > 0)} 个活跃日    ·    {new GrowthReport("", first, date, matches).Result}";
        Next.IsEnabled = first.AddMonths(1) <= today;
        Previous.IsEnabled = first > (games.LastOrDefault()?.At.Date ?? first);
        LastDay.IsEnabled = games.Count > 0;
        Legend.Children.Clear();
        foreach (var (threshold, label) in new[] { (0, "0"), (1, "1"), (2, "2–3"), (4, "4–5"), (6, "6+") })
        {
            Legend.Children.Add(new UI.Border { Background = Shade(threshold), Width = 13, Height = 13,
                CornerRadius = new W.CornerRadius(2), Margin = new W.Thickness(0, 0, 4, 0) });
            Legend.Children.Add(new UI.TextBlock { Text = label, Style = (W.Style)Resources["Hint"], Margin = new W.Thickness(0, 0, 8, 0) });
        }
        Days.Children.Clear();
        foreach (var day in calendar)
        {
            if (day.Date.Month != date.Month) { Days.Children.Add(new UI.Border()); continue; }
            int count = day.Games.Length;
            string label = $"{day.Date:yyyy.MM.dd}    {new GrowthReport("", day.Date, day.Date, day.Games).Result}";
            var cell = new UI.Button
            {
                Tag = day, Padding = new W.Thickness(1), Height = 40, Margin = new W.Thickness(2),
                IsEnabled = day.Date <= today, ToolTip = label, Background = Shade(count),
                Content = new UI.TextBlock { TextAlignment = W.TextAlignment.Center,
                    Text = count == 0 ? $"{day.Date.Day}" : $"{day.Date.Day}\n{count} 场" },
                Foreground = count >= 6 ? (dark ? Media.Brushes.Black : Media.Brushes.White) :
                    (Media.Brush)Resources[count == 0 ? "Muted" : "Ink"]
            };
            W.Automation.AutomationProperties.SetName(cell, label);
            cell.Click += (_, _) => SelectDay(day);
            Days.Children.Add(cell);
        }
        SelectDay(calendar.Single(d => d.Date == date));
    }

    private void SelectDay(CareerDay day)
    {
        selected = day.Date;
        foreach (var cell in Days.Children.OfType<UI.Button>())
            cell.BorderBrush = ReferenceEquals(cell.Tag, day) ? (Media.Brush)Resources["Gold"] : Media.Brushes.Transparent;
        SelectedDay.Text = $"{day.Date:MM 月 dd 日}    /    {day.Games.Length} 场";
        DaySummary.Text = new GrowthReport("", day.Date, day.Date, day.Games).Result;
        DayMatches.ItemsSource = day.Games.Select(g => new ResultRow(g, dark));
    }

    private void SaveMark(object sender, W.RoutedEventArgs e)
    {
        if (profile == null) return;
        if (Start.SelectedDate is not DateTime start || start > DateTime.Today || string.IsNullOrWhiteSpace(SeasonName.Text))
        {
            MarkHint.Text = "请填写赛季名称，并选择不晚于今天的起始日。";
            return;
        }
        var mark = new SeasonMark(start.Date, SeasonName.Text.Trim());
        save(profile, marks.Where(m => m.Start.Date != start.Date).Append(mark).ToArray());
    }

    private void EditMark(object sender, W.RoutedEventArgs e)
    {
        var mark = (SeasonMark)((UI.Button)sender).DataContext;
        Start.SelectedDate = mark.Start;
        SeasonName.Text = mark.Name;
    }

    private void DeleteMark(object sender, W.RoutedEventArgs e)
    {
        if (profile is { } p && ((UI.Button)sender).DataContext is SeasonMark mark)
            save(p, marks.Where(s => s != mark).ToArray());
    }

    private void FilterHeroes(object sender, UI.TextChangedEventArgs e) => ListHeroes();
    private void ListHeroes()
    {
        var id = (Heroes.SelectedItem as CareerHero)?.Id;
        string query = Search.Text.Trim();
        var filtered = heroes.Where(h => $"{h.Name} {h.Id}".Contains(query, StringComparison.OrdinalIgnoreCase)).ToArray();
        Heroes.ItemsSource = filtered;
        Heroes.SelectedItem = filtered.FirstOrDefault(h => h.Id == id) ?? filtered.FirstOrDefault();
        if (Heroes.SelectedItem == null) DisplayHero();
    }

    private void SelectHero(object sender, UI.SelectionChangedEventArgs e) => DisplayHero();
    private void DisplayHero()
    {
        if (Heroes.SelectedItem is not CareerHero hero)
        {
            HeroName.Text = "未找到英雄";
            HeroSummary.Text = "";
            HeroSeasons.ItemsSource = HeroBests.ItemsSource = HeroGames.ItemsSource = null;
            return;
        }
        var list = hero.Games;
        var report = new GrowthReport("", list[^1].At, list[0].At, list);
        HeroName.Text = $"{hero.Name}     {report.Result}";
        HeroSummary.Text = $"{report.Start:yyyy.MM.dd} – {report.End:yyyy.MM.dd}    ·    {report.Detail}    ·    以下可打开纪录及最近 5 场复盘";
        HeroSeasons.ItemsSource = Career.Seasons(list, [], marks, DateTime.Today).Where(s => s.Games.Length > 0);
        HeroBests.ItemsSource = Career.Records(list);
        HeroGames.ItemsSource = list.Take(5).Select(g => new ResultRow(g, dark));
    }
}
