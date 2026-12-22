using League.Models;

namespace League.Insights;

internal sealed class TrainingPanel : Panel
{
    private sealed record Scope(int Queue, string Role)
    {
        public override string ToString() => $"{GameMod.GetModeName(Queue)} · {Role}";
    }
    private sealed record Hero(int Id, string Name)
    {
        public override string ToString() => Name;
    }
    private sealed record PlanOption(PracticePlan Plan, string Title)
    {
        public override string ToString() => Title;
    }
    private sealed record Match(Game Game, string Label)
    {
        public override string ToString() => Label;
    }

    private readonly Archive archive;
    private readonly Profile profile;
    private readonly Game[] games;
    private readonly DeskPicker scopes, heroes, metrics, periods, plans;
    private readonly TextBox target;
    private readonly Button create, close, open;
    private readonly Label message, detail, sampleHint, calendarHint;
    private readonly ListBox list;
    private readonly TrainingCalendar calendar;
    private Goals goals = new();
    private HashSet<long> links = [];
    private PracticePlan? Selected => (plans.SelectedItem as PlanOption)?.Plan;
    private TrainingProgress? progress;
    internal event Action<Game,PracticePlan>? ReviewRequested;
    private int U(int n) => LogicalToDeviceUnits(n);

    internal TrainingPanel(Archive archive, Profile profile, ArchiveData data, bool dark)
    {
        this.archive = archive;
        this.profile = profile;
        games = data.Games.Where(g => Game.Known(g.OwnerId) && profile.Key.EndsWith("/" + g.OwnerId, StringComparison.Ordinal) &&
            g.Id > 0 && g.Seconds is >= 300 and <= 21600).OrderByDescending(g => g.At).DistinctBy(g => g.Id).ToArray();
        Dock = DockStyle.Fill;
        BackColor = Studio.Background(dark);
        ForeColor = Studio.Ink(dark);

        Label Line(string text, int h = 30) => new()
        {
            Dock = DockStyle.Top, Height = U(h), Text = text, UseMnemonic = false, ForeColor = Studio.Muted(dark),
            TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true
        };
        DeskPicker Pick(Control parent, string name, string title, int width)
        {
            var button = new DeskPicker(U(width))
            {
                Height = U(32), Name = name, AccessibleName = title, ForeColor = ForeColor,
                BackColor = Studio.Sheet(dark), Margin = new Padding(U(2))
            };
            parent.Controls.Add(button);
            return button;
        }
        FlowLayoutPanel Row() => new() { Dock = DockStyle.Top, AutoSize = true };
        var input = Row();
        scopes = Pick(input,"TrainingScope","模式与分路",145);
        heroes = Pick(input,"TrainingHero","训练英雄",112);
        metrics = Pick(input,"TrainingMetric","训练指标",143);
        periods = Pick(input,"TrainingPeriod","目标周期",100);
        periods.Items.AddRange([TrainingPeriod.今日,TrainingPeriod.本周,TrainingPeriod.本月,TrainingPeriod.未来七天]);
        periods.SelectedIndex = 1;
        target = new TextBox
        {
            Name = "TrainingTarget", PlaceholderText = "目标值", Width = U(76), MaxLength = 9,
            AccessibleName = "自定义目标值，参团率填百分数", Margin = new Padding(U(3),U(7),U(3),0),
            BackColor = Studio.Sheet(dark), ForeColor = ForeColor, BorderStyle = BorderStyle.FixedSingle
        };
        input.Controls.Add(target);
        create = Review.ActionButton(input,"制定目标");
        create.Name = "CreateTraining";
        create.Click += (_, _) => CreatePlan();
        scopes.Items.AddRange(games.Where(g => g.Queue > 0 && g.Role is not ("" or "未知"))
            .Select(g => new Scope(g.Queue,g.Role)).Distinct());
        if (scopes.Items.Count > 0) scopes.SelectedIndex = 0;
        else
        {
            scopes.Text = "暂无分路记录";
            input.Enabled = false;
        }
        scopes.SelectionChangeCommitted += (_, _) => ResetScope();

        var select = Row();
        plans = Pick(select,"TrainingPlans","当前目标及历史阶段",491);
        plans.SelectionChangeCommitted += (_, _) => Display();
        close = Review.ActionButton(select,"结束目标");
        close.Click += (_, _) =>
        {
            if (Selected is not { } plan) return;
            Save(g => g.ArchivePlan(plan,DateTime.Now));
        };
        detail = Line("",96);
        detail.ForeColor = ForeColor;
        message = Line("目标从制定时刻起计算。再次制定同范围、同周期、同指标的目标会保留旧阶段。",32);
        message.Dock = DockStyle.Bottom;
        message.ForeColor = Studio.Accent(dark);
        var left = new Panel { Dock = DockStyle.Left, Width = U(345), Padding = new Padding(0,0,U(14),0) };
        calendarHint = Line("训练日历");
        calendar = new TrainingCalendar(dark) { Name = "TrainingCalendar", Dock = DockStyle.Fill };
        calendar.Selected += d => DisplayMatches(d);
        left.Controls.AddRange([calendar,calendarHint]);
        var right = new Panel { Dock = DockStyle.Fill };
        sampleHint = Line("本阶段对局");
        list = new ListBox
        {
            Name = "TrainingMatches", AccessibleName = "训练与关联复盘", Dock = DockStyle.Fill, HorizontalScrollbar = true,
            IntegralHeight = false, BackColor = Studio.Sheet(dark), ForeColor = ForeColor, BorderStyle = BorderStyle.None
        };
        var actions = Row();
        actions.Dock = DockStyle.Bottom;
        Review.ActionButton(actions,"全部对局").Click += (_, _) => DisplayMatches();
        Review.ActionButton(actions,"关联笔记").Click += (_, _) => DisplayMatches(onlyLinks:true);
        open = Review.ActionButton(actions,"复盘并关联");
        open.Name = "TrainingReview";
        void ReviewMatch()
        {
            if (list.SelectedItem is not Match item || Selected is not { } plan) return;
            ReviewRequested?.Invoke(item.Game,plan);
            Display();
        }
        open.Click += (_, _) => ReviewMatch();
        list.DoubleClick += (_, _) => ReviewMatch();
        list.SelectedIndexChanged += (_, _) => open.Enabled = list.SelectedIndex >= 0;
        right.Controls.AddRange([list,actions,sampleHint]);
        var heading = Line("私人教练    ·    设置目标值，参团率填百分数（如 60），死亡按每 30 分钟折算",34);
        heading.ForeColor = Studio.Accent(dark);
        Controls.AddRange([right,left,message,detail,select,
            Line("训练目标与历史    ·    日、周、月分别截至次日、下周一、下月一日零点，未来七天按制定时间起算。"),
            input,heading]);
        ResetScope();
        Reload();
    }

    private void ResetScope()
    {
        if (scopes.SelectedItem is not Scope scope) return;
        heroes.Items.Clear();
        heroes.Items.Add(new Hero(0,"全部英雄"));
        heroes.Items.AddRange(games.Where(g => g.Queue == scope.Queue && g.Role == scope.Role && g.ChampionId > 0)
            .DistinctBy(g => g.ChampionId).Select(g => new Hero(g.ChampionId,g.Hero)));
        heroes.SelectedIndex = 0;
        metrics.Items.Clear();
        metrics.Items.AddRange(Enum.GetValues<CoachStat>().Where(s => s != CoachStat.分均补刀 || scope.Role != "辅助").Cast<object>());
        metrics.SelectedIndex = 0;
        target.Clear();
    }

    private void CreatePlan()
    {
        if (scopes.SelectedItem is not Scope scope || heroes.SelectedItem is not Hero hero ||
            metrics.SelectedItem is not CoachStat stat || periods.SelectedItem is not TrainingPeriod period) return;
        if (!double.TryParse(target.Text, System.Globalization.NumberStyles.AllowDecimalPoint,
            System.Globalization.CultureInfo.CurrentCulture, out var goal) || !double.IsFinite(goal) ||
            goal < 0 || (stat == CoachStat.参团率 && goal > 100))
        {
            message.Text = "请输入非负数，参团率的范围为 0 至 100。";
            return;
        }
        if (stat == CoachStat.参团率) goal /= 100;
        var now = DateTime.Now;
        var sample = games.Where(g => g.At < now && g.Queue == scope.Queue && g.Role == scope.Role &&
            (hero.Id == 0 || g.ChampionId == hero.Id)).Take(20).Select(g => Coach.Read(stat,g)).OfType<double>().ToArray();
        var plan = new PracticePlan(scope.Queue,scope.Role,hero.Id,now,stat,sample.Length == 0 ? 0 : sample.Average(),
            goal,sample.Length,period);
        if (Save(g => g.Adopt(plan))) target.Clear();
    }

    private bool Save(Func<Goals, Goals> change)
    {
        try
        {
            var updated = change(archive.Training(profile.Key));
            archive.Write(profile, goals:updated);
            Reload();
            message.Text = "已保存训练目标和历史。训练只计算制定后的有效对局，缺失指标跳过。";
            return true;
        }
        catch (Exception) { message.Text = "训练目标保存失败，请检查本地档案。"; return false; }
    }

    private void Reload()
    {
        plans.Items.Clear();
        try { goals = archive.Training(profile.Key); }
        catch (Exception)
        {
            message.Text = "训练目标读取失败，请检查本地档案。";
            create.Enabled = false;
            return;
        }
        foreach (var plan in goals.Active.Concat(goals.History))
        {
            string hero = plan.HeroId == 0 ? "全部英雄" : games.FirstOrDefault(g => g.ChampionId == plan.HeroId)?.Hero ?? $"#{plan.HeroId}";
            var state = plan.Until <= DateTime.Now ? "历史" : "跟踪";
            plans.Items.Add(new PlanOption(plan, $"{state}  {plan.Started:yy.MM.dd}  {plan.Period} · {GameMod.GetModeName(plan.Queue)} · {plan.Role} · {hero}   {plan.Objective}"));
        }
        if (plans.Items.Count > 0) plans.SelectedIndex = 0;
        else plans.Text = "暂无训练目标";
        plans.Enabled = plans.Items.Count > 0;
        Display();
    }

    private void Display()
    {
        var plan = Selected;
        var now = DateTime.Now;
        close.Enabled = plan != null && plan.Until > now;
        links = [];
        if (plan == null)
        {
            progress = null;
            detail.Text = scopes.Items.Count == 0 ? "请先同步含模式和分路的战绩。" : "在上方制定首个目标，或从战绩助手采纳训练计划。";
        }
        else
        {
            progress = Training.Progress(plan,games,now);
            try { links = archive.LinkedReviews(profile,plan); }
            catch (Exception) { message.Text = "关联笔记读取失败。训练统计仍可使用。"; }
            string baseline = plan.Samples > 0 ? plan.Format(plan.Baseline) : "—";
            var previous = goals.History.Where(p => p.SameScope(plan) && p.Started < plan.Started)
                .MaxBy(p => p.Started);
            string before = previous?.Track(games, now) is { Mean: double prior } priorStats ?
                $"上阶段 {plan.Format(prior)}（{priorStats.Count} 场）" : "暂无可比上阶段";
            var count = progress.Samples.Length;
            var mean = count > 0 ? progress.Samples.Average(s => s.Value) : (double?)null;
            string result = count < 3 ? "不足 3 场，暂不评估" : plan.Meets(mean!.Value) ? "达标" : "未达标";
            detail.Text = $"{plan.Started:yyyy-MM-dd HH:mm} 至 {plan.Until:yyyy-MM-dd HH:mm}    ·    {plan.Objective}    ·    {result}\r\n" +
                $"基线 {baseline}（{plan.Samples} 场）    {before}    本阶段 {(mean.HasValue ? plan.Format(mean.Value) : "—")}（{count} 场）" +
                $"\r\n连续达标 {progress.Streak} 场，最长 {progress.Longest} 场    ·    连续达标 {progress.DayStreak} 天，最长 {progress.LongestDays} 天（日均计算，缺日中断）\r\n{plan.Practice}";
        }
        calendarHint.Text = plan == null ? "训练日历" : $"训练日历 {plan.Started:MM.dd} 起   ✓ 日均达标   · 未达标";
        calendar.Display(plan,progress);
        DisplayMatches();
    }

    private void DisplayMatches(DateTime? date = null, bool onlyLinks = false)
    {
        list.BeginUpdate();
        list.Items.Clear();
        if (Selected is { } plan && progress != null)
        {
            var rows = onlyLinks ? games.Where(g => links.Contains(g.Id)) :
                progress.Samples.Reverse().Select(s => s.Game).Where(g => date == null || g.At.Date == date);
            foreach (var g in rows)
            {
                string score = Coach.Read(plan.Stat,g) is double value ? plan.Format(value) : "—";
                list.Items.Add(new Match(g, $"{g.At:MM-dd HH:mm}    {g.Hero}    {(g.Win ? "胜" : "负")}    {score}" +
                    (links.Contains(g.Id) ? "    · 已关联" : "")));
            }
        }
        list.EndUpdate();
        open.Enabled = list.Items.Count > 0;
        if (open.Enabled) list.SelectedIndex = 0;
        string label = onlyLinks ? "关联笔记（含阶段外）" : date.HasValue ? date.Value.ToString("MM 月 dd 日") : "有效训练对局";
        sampleHint.Text = $"{label}    ·    {list.Items.Count} 场    ·    双击进入复盘";
    }
}
