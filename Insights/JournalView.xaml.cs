using League.Controls;
using W = System.Windows;
using Media = System.Windows.Media;
using ImageBox = System.Windows.Controls.Image;
using BitmapImage = System.Windows.Media.Imaging.BitmapImage;

namespace League.Insights;

internal sealed partial class JournalView : System.Windows.Controls.UserControl
{
    private readonly FormMain owner;
    private readonly Archive db;
    private readonly Action<string> navigate;
    private Profile? profile;
    private ArchiveData data = ArchiveData.Empty;
    private int result;
    private bool? previousTheme;
    private int assetCount;
    private int offset;
    private Dictionary<(DateTime Day,int Queue),string>? dailyRanks;
    private const int CountPerPage=100;
    private readonly List<long> pinned=[];
    private Game? currentTab;

    internal JournalView(FormMain owner,Archive db,Action<string> navigate)
    {
        this.owner = owner;
        this.db = db;
        this.navigate = navigate;
        InitializeComponent();
    }

    private sealed record Icon(int Id,bool Rune,string Title,string Mark);
    private sealed record Entry(ResultRow Result,string Hero,string Rank)
    {
        private Icon[]? icons;
        public Icon[] Icons => icons ??= Equipment(G);
        private Game G => Result.Match;
        public string Initial => Hero.Length == 0 ? "?" : Hero[..1];
        public string Mode => $"{G.Mode} · {G.Role}";
        public string Outcome => $"{Result.Result}    {G.Seconds/60}:{G.Seconds%60:00}";
        public string When => G.At.ToString("MM-dd  HH:mm");
        public string Extra => G.Participation is double p ? $"参团  {p:P0}" :
            G.CsMin is double cs ? $"分均补刀  {cs:F1}" : "出装未记录";
        public W.Visibility InfoVisible => Icons.Length == 0 ? W.Visibility.Visible : W.Visibility.Collapsed;
        public W.Visibility IconsVisible => Icons.Length == 0 ? W.Visibility.Collapsed : W.Visibility.Visible;
        public string Rate => $"{G.Kda:0.00} KDA";
    }

    internal void Present(Profile? current,ArchiveData next)
    {
        bool changed = profile?.Key != current?.Key;
        var assets = FormMain.Globals.resLoading;
        int available = assets.Champions.Champions.Count + assets.Items.Items.Count + assets.Runes.Runes.Count;
        bool rebuild = changed || previousTheme != owner.NightMode || assetCount != available ||
            (current != null && !ReferenceEquals(data,next));
        assetCount = available;
        previousTheme = owner.NightMode;
        profile = current;
        if (changed || !ReferenceEquals(data.Ranks,next.Ranks)) dailyRanks = null;
        data = current == null ? ArchiveData.Empty : next;
        AnalysisTheme.Apply(this,owner);
        if (!rebuild) return;
        if (changed) pinned.Clear();
        ShowTab(currentTab?.Id);
        if (changed) Reset(this,new W.RoutedEventArgs()); else Render(offset);
    }

    internal void Release()
    {
        Rows.ItemsSource=null;
        dailyRanks=null;
        previousTheme=null;
        Excerpt.Text="";
        Sheets.Children.Clear();
        data=ArchiveData.Empty;
    }

    private static Icon[] Equipment(Game g)
    {
        var assets = FormMain.Globals.resLoading;
        var icons = new List<Icon>();
        if (g.Keystone > 0) icons.Add(new(g.Keystone,true,assets.GetRuneById(g.Keystone)?.name ?? $"基石符文 #{g.Keystone}","符"));
        foreach (var token in (g.Build ?? "").Split(',').Take(7))
            if (int.TryParse(token,out int id) && id > 0)
            {
                string name = assets.GetItemById(id)?.Name ?? "";
                icons.Add(new(id,false,name.Length == 0 ? $"装备 #{id}" : name,name.Length > 0 ? name[..1] : "·"));
            }
        return icons.ToArray();
    }

    private void Tasks(object sender,W.RoutedEventArgs e)=>owner.OpenLab("tasks");
    private void Pin(object sender,W.RoutedEventArgs e)
    {
        if(sender is W.FrameworkElement { DataContext:Entry row }) PinMatch(row.Result.Match.Id);
    }
    internal void PinMatch(long id)
    {
        if (!pinned.Contains(id)) pinned.Add(id);
        ShowTab(id);
    }
    private void CloseTab(object sender,W.RoutedEventArgs e)
    {
        if (currentTab!=null) pinned.Remove(currentTab.Id);
        ShowTab(null);
    }
    private void Details(object sender,W.RoutedEventArgs e)
    {
        if (currentTab!=null && profile!=null) Review.Show(owner,currentTab,data.Games,owner.Live(profile),db,profile);
    }
    private void ShowTab(long? id)
    {
        Sheets.Children.Clear();
        var matches=pinned.Select(key=>data.Games.FirstOrDefault(g=>g.Id==key)).OfType<Game>().ToArray();
        currentTab=matches.FirstOrDefault(g=>g.Id==id) ?? matches.LastOrDefault();
        Compare.Visibility=currentTab==null ? W.Visibility.Collapsed : W.Visibility.Visible;
        Excerpt.Text=currentTab==null ? "" : Review.Summary(currentTab,data.Games);
        foreach(var game in matches)
        {
            var button=new System.Windows.Controls.Button { Content=$"{game.At:MM/dd HH:mm}  {game.Hero}",
                Margin=new W.Thickness(0,0,5,0),ToolTip=game.Mode };
            if(game==currentTab) button.SetResourceReference(BorderBrushProperty,"AccentBrush");
            button.Click+=(_,_)=>ShowTab(game.Id);
            Sheets.Children.Add(button);
        }
    }

    private void Next(object sender,W.RoutedEventArgs e)=>Render(offset+CountPerPage);
    private void Prev(object sender,W.RoutedEventArgs e)=>Render(Math.Max(0,offset-CountPerPage));
    private void Render(int start=0)
    {
        if (Rows == null) return;
        bool recent=Filter.Text.Trim()=="最近20场";
        var terms = (recent ? "":Filter.Text).Split(' ',StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var ranks = dailyRanks ??= data.Ranks.GroupBy(r => (r.At.Date,r.Queue))
            .ToDictionary(g => g.Key,g => g.MaxBy(r => r.At)!.Label);
        var records = new List<Entry>();
        int count=0,wins=0;
        offset=start;
        foreach (var game in recent ? data.Games.Take(20) : data.Games)
        {
            if (result != 0 && game.Win != (result == 1)) continue;
            string Title()=>FormMain.Globals.resLoading.GetChampionById(game.ChampionId)?.Name ?? game.Hero;
            if (terms.Length > 0)
            {
                string words = $"{Title()} {game.Hero} {game.Mode} {game.Role} {game.At:yyyy-MM-dd} {game.Patch}";
                if (!terms.All(term => words.Contains(term,StringComparison.OrdinalIgnoreCase))) continue;
            }
            if (game.Win) wins++;
            if (count++<offset || records.Count==CountPerPage) continue;
            string note = ranks.TryGetValue((game.At.Date,game.Queue),out var rank) ? $"当日记录 · {rank}" :
                !string.IsNullOrEmpty(game.Patch) ? $"版本  {game.Patch}" : "无当日段位记录";
            records.Add(new(new(game,owner.NightMode),Title(),note));
        }
        if (offset>0 && count<=offset) { Render(); return; }
        PrevPage.Visibility=NextPage.Visibility=count>CountPerPage ? W.Visibility.Visible : W.Visibility.Collapsed;
        PrevPage.IsEnabled=offset>0;
        NextPage.IsEnabled=offset+CountPerPage<count;
        Rows.ItemsSource = records;
        if (records.Count > 0) Rows.ScrollIntoView(records[0]);
        Summary.Text = $"{profile?.Label ?? "本地档案"}     ·     {count} 场     {wins} 胜   {count-wins} 负" +
            (count>CountPerPage ? $"   ·   第 {offset/CountPerPage+1} 页" : "");
        Empty.Text = data.Games.Count == 0 ? "还没有本地对局。请在「同步与收藏」中选择账号并同步。" : "没有符合条件的对局，试试重置筛选。";
        Empty.Visibility = records.Count == 0 ? W.Visibility.Visible : W.Visibility.Collapsed;
        Placeholder.Visibility = Filter.Text.Length == 0 ? W.Visibility.Visible : W.Visibility.Collapsed;
        Result.Content = result switch { 1 => "仅看胜利", 2 => "仅看失败", _ => "全部结果" };
    }

    internal void SearchScope(string term)
    {
        result=0;
        if(Filter.Text==term)Render();else Filter.Text=term;
    }
    private void Cycle(object sender,W.RoutedEventArgs e) { result = (result+1)%3; Render(); }
    private void Search(object sender,System.Windows.Controls.TextChangedEventArgs e) => Render();
    private void Reset(object sender,W.RoutedEventArgs e)
    {
        result = 0;
        if (Filter.Text.Length == 0) Render(); else Filter.Clear();
    }
    private void More(object sender,W.RoutedEventArgs e) => navigate("tools");
    private void CoachClick(object sender,W.RoutedEventArgs e) => Coach.Show(owner,data.Games);
    private void Open(object sender,W.RoutedEventArgs e)
    {
        if (sender is W.FrameworkElement { DataContext:Entry entry } && profile != null)
            Review.Show(owner,entry.Result.Match,data.Games,owner.Live(profile),db,profile);
    }

    private void LoadIcon(object sender,W.RoutedEventArgs e) => Load((ImageBox)sender);
    private void IconChanged(object sender,W.DependencyPropertyChangedEventArgs e) => Load((ImageBox)sender);
    private static async void Load(ImageBox view)
    {
        view.Source = null;
        object row = view.DataContext;
        if (!view.IsLoaded || row is not (Entry or Icon)) return;
        try
        {
            var assets = FormMain.Globals.resLoading;
            using var image = row switch
            {
                Entry entry => await assets.GetChampionIconAsync(entry.Result.Match.ChampionId),
                Icon { Rune:true } rune => (await assets.GetRuneInfoAsync(rune.Id)).image,
                Icon item => (await assets.GetItemInfoAsync(item.Id)).image,
                _ => null
            };
            if (image == null || !ReferenceEquals(view.DataContext,row) || !view.IsLoaded) return;
            using var stream = new MemoryStream();
            image.Save(stream,System.Drawing.Imaging.ImageFormat.Png);
            stream.Position = 0;
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = 96;
            bmp.StreamSource = stream;
            bmp.EndInit();
            bmp.Freeze();
            view.Source = bmp;
        }
        catch (Exception error) { Infrastructure.AppEvents.Failed("journal.icon",error); }
    }
}
