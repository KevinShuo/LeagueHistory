using System.Windows.Forms.Integration;

namespace League.Insights;

internal enum CareerPage { Calendar, Seasons, Records, Heroes, Training, Annual }

internal sealed partial class Dashboard
{
    private readonly Panel annualPanel = new() { Dock = DockStyle.Fill };
    private readonly DeskPicker years = new(116);
    private readonly Label coverage = new() { AutoSize = true };
    private readonly Label pageNumber = new() { AutoSize = true };
    private readonly FlowLayoutPanel filters;
    private readonly ElementHost careerHost = new() { Dock = DockStyle.Fill, Visible = false };
    private CareerView? career;
    private CareerPage careerPage = CareerPage.Annual;
    private int? year;
    private int annualPage;

    internal void OpenCareer(bool training = false)
    {
        ChangePage(training ? CareerPage.Training : CareerPage.Calendar);
        Jump(5);
    }

    private void ChangePage(CareerPage page)
    {
        careerPage = page;
        Palette();
        if (tabs.SelectedIndex == 5) Render();
    }

    private void BuildCareer()
    {
        var panel = new Panel { Dock = DockStyle.Fill };
        panel.Controls.Add(annualPanel);
        panel.Controls.Add(careerHost);
        Button Link(string text, CareerPage page)
        {
            var button = Command(text, () => ChangePage(page));
            button.Tag = page;
            return button;
        }
        Page("生涯档案", panel, Bar(Link("战绩日历", CareerPage.Calendar), Link("赛季对比", CareerPage.Seasons),
            Link("纪录与成就", CareerPage.Records), Link("英雄生涯", CareerPage.Heroes),
            Link("训练追踪", CareerPage.Training), Link("年度总结", CareerPage.Annual)));
        annualPanel.Controls.Add(annual);
        years.SelectionChangeCommitted += (_, _) =>
        {
            year = (int?)years.SelectedItem;
            annualPage = 0;
            Render();
        };
        void Turn(int step) { annualPage = (annualPage + step + 3) % 3; Render(); }
        annualPanel.Controls.Add(Bar(years, Command("上一页", () => Turn(-1)), pageNumber,
            Command("下一页", () => Turn(1)), Command("分享年度总结", () => Share(YearGames(), $"{year} 年度总结"))));
    }

    private List<Game> YearGames() => data.Games.Where(g => InMode(g) && g.At.Year == year).ToList();

    private void RenderCareer(List<Game> source)
    {
        var ranks = data.Ranks.Where(r => Queue < 0 || Queue == r.Queue).ToArray();
        var range = source.Count == 0 ? "无本地对局" :
            $"{source[^1].At:yyyy.MM.dd} – {source[0].At:yyyy.MM.dd}  ·  {source.Count} 场";
        coverage.Text = $"{range}     /     {point.Coverage}";
        hint.Text = profile == null ? "请先选择本地档案。连接对应账号后可以更新近期战绩或分批补齐历史。" :
            "仅含本地已收录的对局，可能存在缺口。补齐历史每批最多 20 页，每页请求 50 条，已保存的页面可续传。";
        hint.Cursor = Cursors.Default;
        annualPanel.Visible = careerPage == CareerPage.Annual;
        careerHost.Visible = careerPage != CareerPage.Annual;
        if (careerPage == CareerPage.Annual)
        {
            year ??= to.Value.Year;
            years.Items.Clear();
            years.Items.AddRange(source.Select(g => g.At.Year).Append(year.Value).Append(DateTime.Today.Year)
                .Distinct().OrderDescending().Cast<object>());
            years.SelectedIndex = years.Items.IndexOf(year.Value);
            pageNumber.Text = $"{annualPage + 1} / 3";
            var list = YearGames();
            var best = Parties(list).Where(x => x.Count() >= 5).MaxBy(x => x.Average(y => y.G.Win ? 1d : 0));
            var peak = ranks.Where(r => r.At.Year == year).MaxBy(r => r.Points);
            annual.ShowYear(year.Value, list, best?.First().P.Name ?? "暂无确认搭档", peak?.Label ?? "暂无快照", annualPage);
            return;
        }
        if (career == null)
        {
            career = new CareerView(OpenCareerGame, SaveSeasons);
            career.Palette(host.NightMode);
            careerHost.Child = career;
        }
        try
        {
            var goals = profile == null ? new Goals() : db.Training(profile.Key);
            var marks = profile == null ? [] : db.Seasons(profile.Key);
            career.Present(careerPage, profile, source, ranks, marks, goals);
        }
        catch (Microsoft.Data.Sqlite.SqliteException ex)
        {
            Infrastructure.AppEvents.Failed("career.read", ex);
            career.Reset();
            hint.Text = "无法读取生涯偏好，请检查本地档案。";
        }
    }

    private void OpenCareerGame(Game g)
    {
        if (profile != null && data.Games.Contains(g)) Review.Show(host, g, data.Games, host.Live(profile), db, profile);
    }

    private void SaveSeasons(Profile p, SeasonMark[] marks)
    {
        if (profile != p) return;
        try
        {
            db.SaveSeasons(p, marks);
            Render();
        }
        catch (Exception ex)
        {
            Infrastructure.AppEvents.Failed("career.write", ex);
            hint.Text = "赛季设置未保存，请检查本地档案。";
        }
    }
}
