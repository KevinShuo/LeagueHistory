using League.Controls;
using W = System.Windows;
using UI = System.Windows.Controls;
using Media = System.Windows.Media;

namespace League.Insights;

internal static class AnalysisTheme
{
    internal static void Apply(UI.UserControl view, FormMain owner)
    {
        bool dark = owner.NightMode;
        ThemeDrawing.ApplyResources(view, dark);
        var scale = Math.Clamp(owner.GetAppConfig().ReadingScale,90,115)/100d;
        if (view.LayoutTransform is not Media.ScaleTransform transform || transform.ScaleX != scale)
            view.LayoutTransform = new Media.ScaleTransform(scale,scale);
    }
}

internal sealed partial class AssistantView : UI.UserControl
{
    private readonly FormMain host;
    private readonly Archive db;
    private Profile? profile;
    private ArchiveData data = ArchiveData.Empty;
    private Goals goals = new();
    private InsightQuery query = new(InsightTopic.近期变化,30);
    private InsightReport report = new([],[],[],[],"");
    private DateTime reportDate;
    private int championCount;
    private CoachGroup? selected;
    private CancellationTokenSource? analysis;
    private bool updating;
    private int limit;
    private sealed record PlanCard(PracticePlan Plan, string Title, string Practice, W.Visibility AdvanceVisible);
    private sealed record Hero(int Id,string Name)
    {
        public override string ToString() => Name;
    }

    internal AssistantView(FormMain owner, Archive archive)
    {
        host = owner;
        db = archive;
        InitializeComponent();
        foreach (var topic in Enum.GetValues<InsightTopic>())
        {
            var button = new UI.Button { Content=topic.ToString(), Tag=topic, Margin=new W.Thickness(0,0,7,5), Padding=new W.Thickness(11,5,11,5) };
            button.Click += (_,_) =>
            {
                Question.Clear();
                Search(query with { Topic=topic });
            };
            Topics.Children.Add(button);
        }
        Unloaded += (_,_) => CancelAnalysis();
    }

    private void CancelAnalysis()
    {
        if (analysis == null) return;
        analysis.Cancel();
        analysis = null;
        Analyze.IsEnabled = selected?.CanAnalyze == true;
        Feedback.Text = "";
    }

    internal void Release()
    {
        toolVersion++;
        CancelAnalysis();
        data=ArchiveData.Empty;
        report=new([],[],[],[],"");
        selected=null;
        SetTool(null);
        Plans.ItemsSource=Rows.ItemsSource=null;
        updating=true;
        Groups.ItemsSource=Heroes.ItemsSource=Metrics.ItemsSource=null;
        updating=false;
    }

    internal void LeavePage(Profile? current)
    {
        CancelAnalysis();
        if (profile != null && profile.Key != current?.Key) Present(null,ArchiveData.Empty);
    }

    internal void Present(Profile? current, ArchiveData snapshot)
    {
        AnalysisTheme.Apply(this,host);
        bool reset = current?.Key != profile?.Key || current == null;
        // Search already updated the report for the last submitted question.
        // Repeating it on every tab change would also discard the linked games.
        bool reuse = !reset && current == profile && ReferenceEquals(data,snapshot) &&
            reportDate == DateTime.Today && championCount == FormMain.Globals.resLoading.Champions.Champions.Count;
        if (reset)
        {
            memoriesWindow?.Close();
            conversation=null;
            Question.Clear();
            query = new(InsightTopic.近期变化,30);
            Scroll.ScrollToTop();
        }
        profile = current;
        data = current == null ? ArchiveData.Empty : snapshot;
        var previous = goals;
        try { goals = current == null ? new() : db.Training(current.Key); }
        catch (Exception ex) { Infrastructure.AppEvents.Failed("assistant.read",ex); goals = new(); }
        if (!reuse || previous.CompactAnalysis != goals.CompactAnalysis) Search(query,!reset);
        else if (analysis == null && !previous.Active.SequenceEqual(goals.Active)) Suggest();
        DisplayPlans();
    }

    private void DisplayPlans()
    {
        var now = DateTime.Now;
        var cards = goals.Active.Select(p => new PlanCard(p,p.Describe(data.Games,now),p.Practice,
            p.Next(data.Games,now) == null ? W.Visibility.Collapsed : W.Visibility.Visible)).ToArray();
        if (Plans.ItemsSource is not PlanCard[] shown || !shown.SequenceEqual(cards)) Plans.ItemsSource = cards;
        Density.IsEnabled = profile != null;
        Memory.IsEnabled = profile != null;
        Density.Content = goals.CompactAnalysis ? "展开布局" : "紧凑布局";
    }

    private void Enter(object sender, W.Input.KeyEventArgs e)
    {
        if (e.Key != W.Input.Key.Return) return;
        e.Handled = true;
        Submit(sender,e);
    }

    private void Typing(object sender, UI.TextChangedEventArgs e) =>
        Prompt.Visibility = Question.Text.Length == 0 ? W.Visibility.Visible : W.Visibility.Collapsed;

    internal void AskLocal(string input)
    {
        Question.Text=input;
        Submit(this,new W.RoutedEventArgs());
    }

    private void Submit(object sender, W.RoutedEventArgs e)
    {
        var input = Question.Text.Trim();
        if (input.Length == 0) return;
        var next = InsightQuery.Parse(input,query);
        var hero = data.Games.Where(g => g.ChampionId > 0 && !string.IsNullOrWhiteSpace(g.Hero))
            .DistinctBy(g => g.ChampionId).FirstOrDefault(g => input.Contains(HeroName(g),StringComparison.OrdinalIgnoreCase) ||
                input.Contains(g.Hero,StringComparison.OrdinalIgnoreCase));
        if (hero != null) next = next with { Hero=hero.ChampionId };
        if (input.Contains("全部英雄")) next = next with { Hero=0 };
        Search(next);
        if(profile is not null)
        {
            _ = RunTool(input,report,true);
        }
        Question.SelectAll();
    }

    private static string HeroName(Game game) =>
        FormMain.Globals.resLoading.GetChampionById(game.ChampionId)?.Name ?? game.Hero;

    private void Reset(object sender, W.RoutedEventArgs e)
    {
        Question.Clear();
        Search(new(InsightTopic.近期变化,30));
    }

    private void Search(InsightQuery next, bool retainSelection = false)
    {
        toolVersion++;
        var previous = retainSelection ? selected : null;
        var heroSelection = Heroes.SelectedItem;
        var metric = Metrics.SelectedItem;
        CancelAnalysis();
        SetTool(null);
        query = next;
        reportDate = DateTime.Today;
        championCount = FormMain.Globals.resLoading.Champions.Champions.Count;
        report = InsightQuery.Answer(data,query,reportDate);
        foreach (UI.Button button in Topics.Children)
            button.SetResourceReference(BorderBrushProperty,Equals(button.Tag,query.Topic) ? "AccentBrush" : "LineBrush");
        var period = next.Days switch { -5=>"上周",-4=>"昨天",-2=>"本月至今 / 上月",-3=>"上月 / 前月",-1 => "本周",0 => $"最近 {next.Count} 场", _ => $"近 {next.Days} 天" };
        if (next.Limit > 0) period += $"最近 {next.Limit} 场";
        if (next.Won is bool won) period += won ? " · 仅胜局" : " · 仅败局";
        var hero = data.Games.FirstOrDefault(g => next.Hero > 0 && g.ChampionId == next.Hero);
        var filter = string.Join(" · ",new[] { period, next.EffectiveQueue == 0 ? "全部模式" : next.EffectiveQueue==-1 ? "单双 / 灵活排位" : Models.GameMod.GetModeName(next.EffectiveQueue),
            next.Role.Length == 0 ? "全部位置" : next.Role,hero == null ? next.Hero>0 ? $"英雄 #{next.Hero}" : "全部英雄" : HeroName(hero) });
        Scope.Text = $"{profile?.Label ?? "未选择档案"}    /    {filter}" + (next.MinSamples>0 ? $" · 本期英雄至少 {next.MinSamples} 场" : "");
        Status.Text = profile == null ? "请在数据中心选择本地账号，或登录客户端。" :
            "追问沿用上次范围，重置可清除条件。问题只在本地解析，联网分析需单独确认。";
        var wins = report.Games.Count(g => g.Win);
        Headline.Text = $"{next.Topic}    /    {wins} 胜 {report.Games.Length-wins} 负" +
            (next.Topic == InsightTopic.版本对比 ? "" : $"    ·    上期 {report.Previous.Length} 场");
        Detail.Text = report.Detail + (report.Rows.Length == 0 ? "  当前范围暂无匹配记录。" : "");
        limit = goals.CompactAnalysis ? 2 : 5;
        DisplayRows();
        updating = true;
        Groups.ItemsSource = report.Groups;
        var index = Array.FindIndex(report.Groups,g => g.Queue == previous?.Queue && g.Role == previous.Role);
        Groups.SelectedIndex = report.Groups.Length == 0 ? -1 : Math.Max(0,index);
        updating = false;
        PopulateHeroes();
        if (index >= 0)
        {
            if (Heroes.Items.Contains(heroSelection)) Heroes.SelectedItem = heroSelection;
            if (Metrics.Items.Contains(metric)) Metrics.SelectedItem = metric;
        }
        if (host.GetAppConfig().EnableMotion && W.SystemParameters.ClientAreaAnimation && IsVisible)
            Rows.BeginAnimation(OpacityProperty,new Media.Animation.DoubleAnimation(.45,1,TimeSpan.FromMilliseconds(160)));
    }

    private void DisplayRows()
    {
        Rows.ItemsSource = report.Rows.Take(limit).ToArray();
        More.Visibility = report.Rows.Length > limit ? W.Visibility.Visible : W.Visibility.Collapsed;
        More.Content = $"查看更多  ·  还剩 {Math.Max(0,report.Rows.Length-limit)} 组";
    }

    private void ShowMore(object sender,W.RoutedEventArgs e) { limit += 20; DisplayRows(); }
    private void GroupChanged(object sender,UI.SelectionChangedEventArgs e) { if (!updating) PopulateHeroes(); }
    private void HeroChanged(object sender,UI.SelectionChangedEventArgs e) { if (!updating) PopulateMetrics(); }
    private void MetricChanged(object sender,UI.SelectionChangedEventArgs e) { if (!updating) Suggest(); }

    private void PopulateHeroes()
    {
        updating = true;
        var group = Groups.SelectedItem as CoachGroup;
        var heroes = report.Games.Where(g => g.Queue == group?.Queue && g.Role == group.Role && g.ChampionId > 0)
            .DistinctBy(g => g.ChampionId).Select(g => new Hero(g.ChampionId,HeroName(g))).ToList();
        if (query.Hero == 0) heroes.Insert(0,new(0,"全部英雄"));
        Heroes.ItemsSource = heroes;
        Heroes.SelectedIndex = heroes.Count == 0 ? -1 : 0;
        updating = false;
        PopulateMetrics();
    }

    private void PopulateMetrics()
    {
        selected = Groups.SelectedItem as CoachGroup;
        if (selected is { } group && Heroes.SelectedItem is Hero { Id: > 0 } hero)
        {
            Game[] Matches(Game[] rows) => rows.Where(g => g.Queue == group.Queue && g.Role == group.Role &&
                g.ChampionId == hero.Id).ToArray();
            selected = Coach.Compare(group.Queue,group.Role,Matches(report.Games),Matches(report.Previous));
        }
        updating = true;
        Metrics.ItemsSource = selected?.Metrics.Select(m => m.Stat).ToArray();
        Metrics.SelectedItem = selected == null ? null : Coach.Focus(selected)?.Stat;
        updating = false;
        Suggest();
    }

    private PracticePlan? Proposal() => selected != null && Metrics.SelectedItem is CoachStat stat ?
        PracticePlan.Create(selected,(Heroes.SelectedItem as Hero)?.Id ?? 0,DateTime.Now,stat) : null;

    private void Suggest()
    {
        CancelAnalysis();
        var plan = Proposal();
        Evidence.Text = selected == null ? "请先同步战绩或扩大查询范围。" :
            string.Join("\n",selected.Metrics.Where(m => !goals.CompactAnalysis || Equals(m.Stat,Metrics.SelectedItem)).Select(m => m.Describe()));
        Suggestion.Text = plan == null ? "同模式、同分路且指标至少有两场有效记录后可制定计划。" :
             $"未来七天    {plan.Objective}    ·    满 3 场评估\n{plan.Practice}";
        Feedback.Text = plan != null && Training.HasSevenDays(goals,plan) ? "再次采纳将替换同范围计划。" : "";
        Adopt.IsEnabled = profile != null && plan != null;
        Checkpoint.IsEnabled = profile != null && plan is { Samples: >= 3 } && !data.Partial;
        Analyze.IsEnabled = selected?.CanAnalyze == true;
    }

    private bool Save(Func<Goals,Goals> change)
    {
        if (profile == null) return false;
        try
        {
            var updated = change(db.Training(profile.Key));
            db.Write(profile,goals:updated);
            goals = updated;
            DisplayPlans();
            return true;
        }
        catch (Exception ex)
        {
            Infrastructure.AppEvents.Failed("assistant.save",ex);
            Feedback.Text = "保存失败，请检查档案目录。";
            return false;
        }
    }

    private void SavePlan(object sender,W.RoutedEventArgs e)
    {
        if (profile==null || Proposal() is not { } plan) return;
        try
        {
            goals=Training.Adopt(db,profile,plan);
            DisplayPlans();
            Feedback.Text="已采纳，可在私人教练查看七天进度。";
        }
        catch(Exception ex) { Infrastructure.AppEvents.Failed("assistant.adopt",ex); Feedback.Text="计划保存失败。"; }
    }

    private void RemovePlan(object sender,W.RoutedEventArgs e)
    {
        if (sender is UI.Button { DataContext: PlanCard card })
            Save(g => g.ArchivePlan(card.Plan,DateTime.Now));
    }

    private void Advance(object sender,W.RoutedEventArgs e)
    {
        if (sender is not UI.Button { DataContext: PlanCard card } ||
            card.Plan.Next(data.Games,DateTime.Now) is not { } plan) return;
        var previous = profile;
        if (Notice.Show(host,$"{card.Title}\n\n新目标    {plan.Objective}\n将替换原计划，从下一场重新计数，持续至 {plan.Until:yyyy-MM-dd HH:mm}。继续吗？",
            "调整训练目标",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)
            == DialogResult.Yes && previous == profile && goals.Active.Contains(card.Plan))
            Save(g => g.Adopt(plan));
    }

    private void ChangeDensity(object sender,W.RoutedEventArgs e)
    {
        if (Save(g => g with { CompactAnalysis=!g.CompactAnalysis })) Search(query,true);
    }

    private async void AskAi(object sender,W.RoutedEventArgs e)
    {
        if (selected is not { CanAnalyze:true } group || analysis != null) return;
        if (profile is not { } account) return;
        var settings=host.GetAppConfig().Analysis ?? new();
        if (!settings.Valid) { Feedback.Text="请先检查模型与端口设置。"; return; }
        var key=settings.Local ? null : host.GetAppConfig().DeepSeekApiKey?.Trim();
        bool ready=settings.Local || !string.IsNullOrWhiteSpace(key);
        try
        {
            if(!settings.Allows(db.Usage(account.Key),System.Text.Encoding.UTF8.GetByteCount(settings.Preview(group))))
            { Feedback.Text="当前单价缺失或请求估算超出预算。请检查模型与用量，仍可使用本地建议。"; return; }
        }
        catch(Exception ex) {Infrastructure.AppEvents.Failed("assistant.budget",ex);Feedback.Text="无法核对用量，已停止请求。";return;}
        if (!Confirm(settings,group,ready) || !ready || !ReferenceEquals(group,selected) || !IsVisible || profile!=account) return;
        using var request = analysis = new CancellationTokenSource();
        Feedback.Text = "正在分析，离开页面可取消。";
        Analyze.IsEnabled = false;
        try
        {
            var reply=await AssistantEngine.Send(settings,group,key,db.Usage(account.Key),request.Token);
            if (request.IsCancellationRequested || profile!=account) return;
            db.Write(account,usage:reply.Total);
            var answer=Coach.Selection(group,reply.Content);
            updating = true;
            Metrics.SelectedItem = answer.Stat;
            updating = false;
            analysis = null;
            Suggest();
            Suggestion.Text = answer.Text + (Proposal() is { } plan ? $"\n未来七天    {plan.Objective}" : "");
            string? tool=Newtonsoft.Json.Linq.JObject.Parse(reply.Content)["tool"]?.ToString();
            if(tool is "losses" or "lane" or "trend" or "phases" or "training")
            {
                int hero=(Heroes.SelectedItem as Hero)?.Id??0;
                var scope=query with {Queue=group.Queue,Role=group.Role,Hero=hero,Topic=InsightTopic.近期变化};
                Game[] SelectedGames(Game[] rows)=>rows.Where(g=>g.Queue==scope.Queue && g.Role==scope.Role &&
                    (hero==0 || g.ChampionId==hero)).ToArray();
                if (!await RunTool(tool,report with {Games=SelectedGames(report.Games),Previous=SelectedGames(report.Previous),
                    Groups=[group],Detail=string.Join("\n",group.Metrics.Select(m=>m.Describe()))}) ||
                    !ReferenceEquals(group,selected) || profile!=account) return;
            }
            Remember("AI · "+group,Suggestion.Text+"\n"+ToolText.Text);
            Feedback.Text = $"点击采纳后生效。累计  {reply.Total}";
        }
        catch (Exception ex) { if (!request.IsCancellationRequested) Feedback.Text = Review.AnalysisFailure(ex); }
        finally
        {
            if (analysis == request) { analysis = null; Analyze.IsEnabled = true; }
        }
    }
}
