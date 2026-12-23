using League.Controls;
using Newtonsoft.Json.Linq;
using System.ComponentModel;
using W = System.Windows;
using Media = System.Windows.Media;
using Imaging = System.Windows.Media.Imaging;
using ButtonBase = System.Windows.Controls.Button;

namespace League.Insights;

internal sealed record Overview(string Label,string Value,string Extra);
internal sealed record ResultRow(Game Match, bool Dark)
{
    public string Color => Match.Win ? Dark ? "#70D6C6" : "#067767" : Dark ? "#FF948A" : "#B43738";
    public string Result => Match.Win ? "胜利" : "失败";
    public string Stats => $"{Match.Kills} / {Match.Deaths} / {Match.Assists}";
    public string Explanation => $"{Match.At:yyyy-MM-dd HH:mm}    {Match.Hero} · {Match.Role} · {Match.Mode}\n" +
        $"{Result}    {Stats}    KDA {Match.Kda:0.00}    时长 {Match.Seconds/60}:{Match.Seconds%60:00}\n单击打开本局复盘";
    public string Time => Match.At.ToString(Match.At.Date == DateTime.Today ? "HH:mm" : "MM-dd");
}

internal sealed class HomeModel : INotifyPropertyChanged
{
    // The dashboard replaces its snapshot when matches or ranks change. Keep only
    // the current report. Plan status and the visible page can change independently.
    internal sealed record Scope(Profile? Profile, ArchiveData Data, DateTime Today, int Period,
        bool Dark, bool Live, Goals Targets);
    internal Scope Source { get; }
    private bool career;
    public event PropertyChangedEventHandler? PropertyChanged;
    public string Title => career ? "成长中心" : "首页概览";
    public string Context { get; }
    public string Account { get; }
    public string Rank { get; }
    public string Gem => Rank switch
    {
        var s when s.Contains("钻石") => "#A9B6FD",
        var s when s.Contains("铂金") || s.Contains("白金") => "#75DDD5",
        var s when s.Contains("翡翠") => "#39CC8E",
        var s when s.Contains("黄金") || s.Contains("王者") => "#E5B652",
        var s when s.Contains("大师") || s.Contains("宗师") => "#CE83F2",
        var s when s.Contains("青铜") => "#D59057",
        _ => "#9BAEBE"
    };
    public string SwitchTitle => career ? "返回首页" : "查看成长报告";
    public string Favorite { get; }
    public string PlanSummary { get; private set; } = "";
    public bool CanEdit { get; }
    public string Empty => Games.Length > 0 ? "" : "同步战绩后可在这里打开单局复盘。离线时可在数据中心选择已有档案。";
    public Overview[] Metrics { get; }
    public ProgressLine[] Lines { get; }
    public ResultRow[] Games { get; }
    public GrowthReport Report { get; }
    public string Summary => $"{Report.Title}   ·   {Report.Start:yyyy.MM.dd} — {Report.End:MM.dd}    {Report.Result}";
    public string Detail => Report.Detail;
    public string[] Roles { get; }
    public string Peak { get; }
    public string Changes { get; }
    public bool CanShare => Report.Games.Length != 0;
    public RankPoint[] Ranks { get; }

    internal static readonly string[] Cards=["今日战绩","近期胜率","场均 KDA","本周对局","参团率","分均补刀","分均视野","伤害占比"];
    internal static string[] SelectedCards(string[]? cards)
    {
        var selected = (cards ?? []).Where(Cards.Contains).Distinct().Take(4).ToArray();
        return selected.Length == 0 ? Cards[..4] : selected;
    }

    public string Focus { get; private set; } = "";
    internal HomeModel(Scope source, string[] cards)
    {
        Source = source;
        var (p, data, today, period, dark, live, goals) = source;
        var list = data.Games;
        var daily = Growth.Period(list,today,0,null);
        var weekly = Growth.Period(list,today,1,null);
        Report = period switch { 0 => daily, 1 => weekly, _ => Growth.Period(list,today,period,goals.Season) };
        Context = $"{today:yyyy.MM.dd}    /    " + (live ? "已连接客户端" : p != null ? "本地档案" : "联盟视界");
        Account = p?.Label ?? "等待连接客户端";
        if(data.Partial) Context+="    ·    正在载入完整档案";
        CanEdit = p != null;
        Rank = data.Ranks.Where(r => r.Queue == 420).MaxBy(r => r.At)?.Label ?? data.Ranks.MaxBy(r => r.At)?.Label
            ?? (p == null ? "登录英雄联盟后自动同步对局和段位" : "暂无段位记录");
        var recent = list.Take(20).ToArray();
        var hero = recent.GroupBy(g => g.Hero).MaxBy(g => g.Count());
        Favorite = hero == null ? "按周一至周日统计，缺失项显示为 —" :
            $"近期常用    {hero.Key}   ·   {hero.Count()} 场   ·   {hero.Average(x => x.Win ? 1d : 0):P0} 胜率";
        Overview Stat(string title,Func<Game,double?> read,bool percent=false)
        {
            var values=recent.Select(read).OfType<double>().ToArray();
            var text=values.Length==0?"—":values.Average().ToString(percent?"P1":"0.00");
            return new(title,text,$"近期有效  {values.Length} 场");
        }
        Overview[] available = [
            new("今日战绩",$"{daily.Wins} 胜  {daily.Games.Length-daily.Wins} 负",$"游戏时长  {daily.Games.Sum(g => g.Seconds)/60} 分钟"),
            new("近期胜率",recent.Length == 0 ? "—" : $"{recent.Average(x => x.Win ? 1d : 0):P0}",$"最近 {recent.Length} 场"),
            new("场均 KDA",recent.Average(g => (double?)g.Kda)?.ToString("F2") ?? "—",$"近期 MVP  {recent.Count(g => g.Mvp)} 次"),
            new("本周对局",$"{weekly.Games.Length} 场",$"最高连胜  {weekly.Run(true)} 场"),
            Stat("参团率",g=>g.Participation,true),Stat("分均补刀",g=>g.CsMin),
            Stat("分均视野",g=>g.VisionMin),Stat("伤害占比",g=>g.DamageShare,true)];
        Metrics=cards.Select(title=>available.First(m=>m.Label==title)).ToArray();
        Lines = Growth.Progress(weekly.Games,goals);
        Games = recent.Take(5).Select(g => new ResultRow(g,dark)).ToArray();
        Roles = Growth.Efficiency(Report).DefaultIfEmpty("暂无排位对局").ToArray();
        Ranks = data.Ranks.Where(r => r.At.Date >= Report.Start && r.At.Date <= today).OrderBy(r => r.At).ToArray();
        Peak = string.Join("     ",Ranks.GroupBy(r => r.Queue).Select(g => "区间最高  " + g.MaxBy(r => r.Points)!.Label)
            .DefaultIfEmpty("此区间暂无胜点快照"));
        Changes = string.Join("\n", Ranks.GroupBy(r => r.Queue).SelectMany(g => Growth.Changes(g).Reverse()));
    }

    internal void Refresh(bool growth, Goals goals)
    {
        if (career != growth)
        {
            career = growth;
            PropertyChanged?.Invoke(this,new(nameof(Title)));
            PropertyChanged?.Invoke(this,new(nameof(SwitchTitle)));
        }
        var list = Source.Data.Games;
        var now = DateTime.Now;
        string latest=list.FirstOrDefault() is {} match ? Trainer.CheckGame(match,goals):"";
        string focus=latest.Length>0 ? "上局训练    "+latest : goals.Active.FirstOrDefault(p=>p.Until>now) is {} plan ?
            $"当前目标    {plan.Role}   ·   {plan.Objective}" : "从近期表现中选择一个训练重点";
        string summary = goals.Active.FirstOrDefault()?.Describe(list,now) ?? "选择分路与英雄，制定本周计划  ›";
        if (Focus != focus)
        {
            Focus = focus;
            PropertyChanged?.Invoke(this,new(nameof(Focus)));
        }
        if (PlanSummary != summary)
        {
            PlanSummary = summary;
            PropertyChanged?.Invoke(this,new(nameof(PlanSummary)));
        }
    }
}

internal partial class HomeView : System.Windows.Controls.UserControl
{
    private readonly FormMain host;
    private readonly Archive db;
    private Profile? profile;
    private ArchiveData data = ArchiveData.Empty;
    private Goals goals = new();
    private bool career;
    private int period = 1;
    private readonly double[] scrollPositions = new double[2];
    private int art;
    private readonly Action<string> navigate;
    private HomeModel Model => (HomeModel)DataContext;
    internal HomeView(FormMain owner, Archive archive, Action<string> route)
    {
        InitializeComponent();
        host = owner;
        db = archive;
        navigate = route;
        using var bmp = new Bitmap(880,468);
        using (var g = Graphics.FromImage(bmp)) WaitingLandscape.Paint(g,new(0,0,880,468),true);
        using var stream = new MemoryStream();
        bmp.Save(stream,System.Drawing.Imaging.ImageFormat.Png);
        Scene.Source = Decode(stream.ToArray());
        IsVisibleChanged += (_,_) => { if (IsVisible) Animate(); };
    }

    private void Animate()
    {
        if (host.GetAppConfig()?.EnableMotion == true && W.SystemParameters.ClientAreaAnimation)
            BeginAnimation(OpacityProperty,new Media.Animation.DoubleAnimation(.35,1,TimeSpan.FromMilliseconds(180)));
    }

    internal void Present(Profile? p, ArchiveData current, bool growth)
    {
        var config = host.GetAppConfig();
        double zoom = Math.Clamp(config.ReadingScale,90,115)/100d;
        if (LayoutTransform is not Media.ScaleTransform scale || scale.ScaleX != zoom)
            LayoutTransform = new Media.ScaleTransform(zoom,zoom);
        Splash.Opacity = Scene.Opacity = Math.Clamp(config.ArtworkBrightness,0,100)/100d;
        if (!config.EnableMotion) BeginAnimation(OpacityProperty,null);
        bool changed = p?.Key != profile?.Key || career != growth || DataContext == null;
        if (p?.Key != profile?.Key) Array.Clear(scrollPositions);
        else if (career != growth && DataContext is HomeModel) scrollPositions[career ? 1 : 0] = Scroller.VerticalOffset;
        if (!Divider.IsDragging) ApplyWidth(config.RecentWidthPercent);
        profile = p;
        career = growth;
        data = current;
        try { goals = p == null ? new() : db.Training(p.Key); }
        catch (Exception e) { goals = new(); profile = null; Infrastructure.AppEvents.Failed("goals.read",e); }
        bool dark = host.NightMode;
        var previousAccent = Resources["Gold"];
        ThemeDrawing.ApplyResources(this, dark);
        bool live = p != null && host.Live(p);
        var targets = new Goals(goals.Games,goals.Deaths,goals.Farm,goals.Participation,goals.Season);
        var scope = new HomeModel.Scope(profile,data,DateTime.Today,period,dark,live,targets);
        var cards = HomeModel.SelectedCards(config.HomeCards);
        var model = DataContext is HomeModel existing && existing.Source == scope &&
            existing.Metrics.Select(m => m.Label).SequenceEqual(cards) ? existing : new HomeModel(scope,cards);
        bool rebuild = !ReferenceEquals(DataContext,model);
        model.Refresh(growth,goals);
        if (rebuild) DataContext = model;
        var order=FormMain.ModulesFor(config.HomeModules);
        int pos=1;
        foreach (var name in order)
        {
            W.UIElement item=name.TrimStart('-') switch { "banner"=>Banner,"metrics"=>MetricTiles,_=>Recent };
            if (Modules.Children.IndexOf(item)!=pos)
            {
                Modules.Children.Remove(item);
                Modules.Children.Insert(pos,item);
            }
            pos++;
            item.Visibility=(growth ? item!=Recent : !name.StartsWith('-')) ? W.Visibility.Visible : W.Visibility.Collapsed;
        }
        Career.Visibility = growth ? W.Visibility.Visible : W.Visibility.Collapsed;
        foreach (var b in Periods.Children.OfType<ButtonBase>().Where(b => b.Tag != null))
            b.BorderBrush = (Media.Brush)Resources[b.Tag.ToString() == period.ToString() ? "Gold" : "Line"];
        if (rebuild || !ReferenceEquals(previousAccent,Resources["Gold"])) DrawCurve(null,null);
        if (changed)
        {
            Scroller.ScrollToVerticalOffset(scrollPositions[growth ? 1 : 0]);
            Animate();
        }
        int id = config.LocalArtwork ? -1 : live ? host.CurrentBackground(data) : 0;
        if (id==-1 && art!=-1)
        {
            try { Splash.Source=Decode(File.ReadAllBytes(FormMain.ArtFile)); art=-1; }
            catch (Exception ex) { Infrastructure.AppEvents.Failed("home.background",ex); id=0; }
        }
        if (id != art) { art = id; Splash.Source = null; if (id > 0) _ = LoadArt(id); }
    }

    internal void Release()
    {
        if (DataContext is HomeModel) scrollPositions[career ? 1 : 0] = Scroller.VerticalOffset;
        ResetArt();
        DataContext=null;
        data=ArchiveData.Empty;
        Curve.Children.Clear();
    }

    private void ApplyWidth(int value)
    {
        int width = Math.Clamp(value,45,70);
        MatchColumn.Width = new W.GridLength(width,W.GridUnitType.Star);
        GoalColumn.Width = new W.GridLength(100-width,W.GridUnitType.Star);
    }

    private void SaveWidth(int value)
    {
        var config = host.GetAppConfig();
        int previous = config.RecentWidthPercent;
        config.RecentWidthPercent = Math.Clamp(value,45,70);
        ApplyWidth(config.RecentWidthPercent);
        if (previous == config.RecentWidthPercent) return;
        try { host.SaveAppConfig(); }
        catch (Exception ex)
        {
            config.RecentWidthPercent = previous;
            ApplyWidth(previous);
            Infrastructure.AppEvents.Failed("home.width",ex);
            Notice.Show(host,"分栏宽度保存失败。");
        }
    }

    private void FinishResize(object sender,W.Controls.Primitives.DragCompletedEventArgs e)
    {
        double total = MatchColumn.ActualWidth + GoalColumn.ActualWidth;
        if (e.Canceled || total <= 0) ApplyWidth(host.GetAppConfig().RecentWidthPercent);
        else SaveWidth((int)Math.Round(MatchColumn.ActualWidth*100/total));
    }

    private void ResizeKey(object sender,W.Input.KeyEventArgs e)
    {
        if (e.Key is not (W.Input.Key.Left or W.Input.Key.Right)) return;
        e.Handled = true;
        SaveWidth(host.GetAppConfig().RecentWidthPercent + (e.Key==W.Input.Key.Left ? -1 : 1));
    }

    private void ResetWidth(object sender,W.Input.MouseButtonEventArgs e) => SaveWidth(61);

    internal void ResetArt() { art=int.MinValue; Splash.Source=null; }

    private static Imaging.BitmapImage Decode(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        var bmp = new Imaging.BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = Imaging.BitmapCacheOption.OnLoad;
        bmp.StreamSource = stream;
        bmp.DecodePixelWidth = 1200;
        bmp.EndInit();
        bmp.Freeze();
        return bmp;
    }
    private async Task LoadArt(int id)
    {
        try
        {
            if (FormMain.Globals.lcuClient.Client is not { } client) return;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var json = JObject.Parse(await client.GetStringAsync($"/lol-game-data/assets/v1/champions/{id}.json",timeout.Token));
            string? path = json["skins"]?.First?["splashPath"]?.ToString();
            if (path?.StartsWith("/lol-game-data/assets/",StringComparison.OrdinalIgnoreCase) != true) return;
            var bytes = await client.GetByteArrayAsync(path,timeout.Token);
            var bmp = await Task.Run(() => Decode(bytes));
            if (id == art) Splash.Source = bmp;
        }
        catch (Exception e) { Infrastructure.AppEvents.Failed("home.art",e); }
    }

    private void Navigate(object sender,W.RoutedEventArgs e) => navigate((string)((ButtonBase)sender).Tag);
    private void ConfigureCards(object sender,W.RoutedEventArgs e)=>host.CustomizeHome();
    private void OpenMetric(object sender,W.RoutedEventArgs e)
    {
        if(sender is not W.FrameworkElement { DataContext:Overview item })return;
        if(item.Label=="今日战绩")host.OpenJournal(DateTime.Today.ToString("yyyy-MM-dd"));
        else if(item.Label=="本周对局"){period=1;navigate("growth");}
        else if(item.Label is "近期胜率" or "场均 KDA")host.OpenJournal("最近20场");
        else host.OpenLab("ability");
    }
    private void OpenGame(object sender,W.RoutedEventArgs e)
    {
        if (((ButtonBase)sender).DataContext is ResultRow row)
            Review.Show(host,row.Match,data.Games,profile != null && host.Live(profile),db,profile);
    }
    private void ChangePeriod(object sender,W.RoutedEventArgs e)
    {
        period = int.Parse((string)((ButtonBase)sender).Tag);
        Present(profile,data,career);
    }
    private void Share(object sender,W.RoutedEventArgs e) =>
        Review.Share(host,Model.Report.Games.ToList(),Model.Report.Title+"战报");
    private void Edit(object sender,W.RoutedEventArgs e)
    {
        if (profile is not { } p) return;
        using var form = new Form { Text = "训练目标与赛季", StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MinimizeBox = false,MaximizeBox = false, BackColor = ThemeDrawing.Card(host.NightMode),ForeColor = ThemeDrawing.Text(host.NightMode) };
        ThemeDrawing.Caption(form,host.NightMode);
        var panel = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Padding = new Padding(20) };
        form.Controls.Add(panel);
        void Add(string name,Control field)
        {
            panel.Controls.Add(new Label { Text = name, AutoSize = true,Anchor = AnchorStyles.Left, Margin = new Padding(8) });
            field.Width = host.LogicalToDeviceUnits(150);
            field.BackColor = ThemeDrawing.Background(host.NightMode);
            field.ForeColor = form.ForeColor;
            panel.Controls.Add(field);
        }
        NumericUpDown Field(string name,double n,int max,int decimals = 0)
        {
            var field = new NumericUpDown { Minimum = 1, Maximum = max, DecimalPlaces = decimals,
                Value = (decimal)Math.Clamp(n,1,max), Increment = decimals > 0 ? .1m : 1 };
            Add(name,field);
            return field;
        }
        var games = Field("每周对局数",goals.Games,300);
        var deaths = Field("场均死亡上限",goals.Deaths,50,1);
        var cs = Field("分均补刀",goals.Farm,20,1);
        var kp = Field("场均参团 %",goals.Participation,100);
        var date = new DateTimePicker { MaxDate = DateTime.Today, Format = DateTimePickerFormat.Short, Value = goals.Season ?? new(DateTime.Today.Year,1,1) };
        Add("赛季起始日",date);
        var save = new Button { Text = "保存", DialogResult = DialogResult.OK, FlatStyle = FlatStyle.Flat,AutoSize = true };
        form.AcceptButton = save;
        Add("每周一重算进度",save);
        if (form.ShowDialog(host) != DialogResult.OK || p != profile) return;
        try
        {
            db.Write(p, goals: db.Training(p.Key) with { Games = (int)games.Value, Deaths = (double)deaths.Value,
                Farm = (double)cs.Value, Participation = (int)kp.Value, Season = date.Value.Date });
            Present(profile,data,career);
        }
        catch (Exception ex) { Infrastructure.AppEvents.Failed("goals.save",ex); League.Controls.Notice.Show(host,"保存失败，请检查档案目录。"); }
    }

    private void DrawCurve(object? sender,W.SizeChangedEventArgs? e)
    {
        const string hint = "悬停查看当日战绩，点击段位点打开对应队列的复盘。";
        RankHint.Text = hint;
        Curve.Children.Clear();
        if (DataContext is not HomeModel model || model.Ranks.Length == 0 || Curve.ActualWidth <= 0) return;
        var min = model.Ranks.Min(r => r.Points);
        var range = Math.Max(1,model.Ranks.Max(r => r.Points)-min);
        var days = model.Report.Games.ToLookup(g => (g.At.Date,g.Queue));
        foreach (var queue in model.Ranks.GroupBy(r => r.Queue))
        {
            var brush = queue.Key == 420 ? (Media.Brush)Resources["Gold"] : Media.Brushes.LightSeaGreen;
            W.Point? previous = null;
            DateTime? last = null;
            foreach (var row in queue.GroupBy(r => r.At.Date).Select(g => g.Last()))
            {
                double x = 6 + (Curve.ActualWidth - 12) * (row.At.Date-model.Report.Start).TotalDays /
                    Math.Max(1,(model.Report.End-model.Report.Start).TotalDays);
                double y = 88 - (row.Points-min)*76d/range;
                if (previous is W.Point old && last == row.At.Date.AddDays(-1))
                    Curve.Children.Add(new W.Shapes.Line { Stroke = brush, StrokeThickness = 2, X1 = old.X, Y1 = old.Y, X2 = x,Y2 = y });
                var dot=new W.Shapes.Ellipse { Fill=brush,Width=10,Height=10,Margin=new W.Thickness(x-5,y-5,0,0),
                    Cursor=W.Input.Cursors.Hand,ToolTip=$"{row.At:d}  {row.Label}   ·   查看当日对局" };
                var matches = days[(row.At.Date,row.Queue)];
                int wins = matches.Count(g=>g.Win);
                string summary = $"{row.At:MM-dd}    {row.Label}    ·    {wins} 胜 {matches.Count()-wins} 负    ·    单击查看原局";
                dot.MouseEnter += (_,_) => RankHint.Text = summary;
                dot.MouseLeave += (_,_) => RankHint.Text = hint;
                dot.MouseLeftButtonUp+=(_,_)=>host.OpenJournal($"{row.At:yyyy-MM-dd} {Models.GameMod.GetModeName(row.Queue)}");
                Curve.Children.Add(dot);
                previous = new(x,y);
                last = row.At.Date;
            }
        }
    }
}
