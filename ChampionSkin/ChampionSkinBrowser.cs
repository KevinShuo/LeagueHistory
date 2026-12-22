using League.Caching;
using League.Controls;
using League.Insights;
using League.Models;
using League.PrimaryElection;
using Newtonsoft.Json.Linq;

namespace League.ChampionSkin;

internal sealed class ChampionSkinBrowser : Form
{
    private static readonly int[] Queues = [-1, 420, 440, 400, 430, 450, 2400, 900, 1900, 4310, 4320,
        830, 840, 850, 870, 880, 890, 480, 1700, 2450, 1020, 1300, 1400, 700, 3140, 0];
    private static readonly string[] Lanes = ["全部分路", "上路", "中路", "打野", "下路", "辅助"];
    private readonly PickerTheme theme;
    private readonly LeagueConfig config;
    private readonly Profile account;
    private readonly Archive archive;
    private readonly Func<bool> live;
    private readonly CollectionPlans plans;
    private readonly Gallery gallery;
    private readonly CancellationTokenSource closing = new();
    private readonly System.Windows.Forms.Timer watch = new() { Interval = 1000 };
    private readonly FlowLayoutPanel detail;
    private readonly DeskPicker queue, lane, sort, filter;
    private readonly TextBox query;
    private readonly Button champions, outfits;
    private readonly Label summary, status, count;
    private List<Hero> heroes = [];
    private bool skins;
    private int? only;
    private int Queue => Queues[queue.SelectedIndex];
    private int D(int n) => LogicalToDeviceUnits(n);

    internal ChampionSkinBrowser(LeagueConfig config, Profile account, Archive archive, List<Game> games,
        HttpClient http, Func<bool> live, bool skins)
    {
        this.config = config;
        this.account = account;
        this.archive = archive;
        this.live = live;
        this.skins = skins;
        plans = archive.LoadPlans(account.Key);
        theme = new PickerTheme(config);
        Text = $"联盟视界   ·   收藏中心     /     {account.Label}";
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(DeviceDpi, DeviceDpi);
        BackColor = theme.Surface;
        ForeColor = theme.Ink;
        Font = new Font("Microsoft YaHei UI", 9);
        MinimumSize = new Size(D(922), D(560));
        Size = new Size(D(1200), D(815));
        HandleCreated += (_, _) => ThemeDrawing.Caption(this, theme.Night);
        var header = Flow(94);
        header.Padding = new Padding(D(12),D(8),0,0);
        champions = ActionButton("英雄", 80, () => Switch(false));
        outfits = ActionButton("皮肤", 80, () => Switch(true));
        summary = Label("", 390, 31, true);
        queue = SelectBox(135, Queues.Select(id => id == -1 ? "账号通用" : GameMod.GetModeName(id)), 0);
        header.Controls.AddRange([champions, outfits, summary, ActionButton("分类统计", 86, Stats), Label("预选方案", 64), queue]);
        header.SetFlowBreak(queue, true);
        query = new TextBox { Width = D(200), PlaceholderText = "搜索英雄、称号、皮肤", BackColor = theme.Surface,
            ForeColor = theme.Ink, BorderStyle = BorderStyle.FixedSingle, Margin = new Padding(D(4), D(8), D(8),0) };
        lane = SelectBox(100, Lanes, 0);
        filter = SelectBox(118, ["全部", "已拥有", "未拥有", "我的收藏", "有皮肤", "有炫彩", "已预选"], skins ? 1 : 0);
        sort = SelectBox(110, ["名称排序", "熟练度最高", "出场最多", "皮肤最多", "预选优先"], 0);
        count = Label("", 95);
        header.Controls.AddRange([query, lane, filter, sort, count,
            ActionButton("重置筛选", 88, () => Switch(this.skins)),
            ActionButton("清理图片", 88, async () => await Clean())]);
        header.Dock = DockStyle.Top;
        status = Label("", 600, 32);
        status.Dock = DockStyle.Bottom;
        status.Padding = new Padding(D(12),0,0,0);
        status.BackColor = theme.Paper;
        detail = Flow(100);
        detail.Width = D(323);
        detail.Dock = DockStyle.Right;
        detail.AutoScroll = true;
        detail.Padding = new Padding(D(8));
        gallery = new Gallery(http, theme);
        Controls.AddRange([gallery, detail, header, status]);
        gallery.Changed += Display;
        query.TextChanged += (_, _) => Render();
        foreach (var box in new[] { queue, lane, sort, filter }) box.SelectionChangeCommitted += (_, _) => Render();
        theme.Buttons([champions, outfits], skins ? outfits : champions);
        watch.Tick += (_, _) => { if (!live()) Close(); };
        Shown += async (_, _) =>
        {
            watch.Start();
            await LoadInventory(http, games, closing.Token);
        };
    }

    private async Task LoadInventory(HttpClient http, List<Game> games, CancellationToken token)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(20));
            var puuid = account.Key.Split('/')[1];
            var id = await Inventory.Account(http, puuid, timeout.Token);
            var masteries = FormMain.Globals.lcuClient.GetChampionMasteryAsync(puuid);
            var data = await Task.Run(async () =>
            {
                var rows = await Inventory.Fetch(http, id, timeout.Token);
                JArray scores;
                try { scores = await masteries.WaitAsync(TimeSpan.FromSeconds(4),timeout.Token); }
                catch (TimeoutException) { scores = []; }
                return Inventory.Read(rows, scores, games);
            }, token);
            if (token.IsCancellationRequested || !live()) return;
            if (data.Count == 0) throw new InvalidDataException();
            heroes = data;
            var all = data.SelectMany(h => h.Skins).ToArray();
            static string Ratio(int n, int total) => total == 0 ? "—" : $"{n}/{total} ({n/(double)total:P0})";
            summary.Text = $"英雄 {Ratio(data.Count(h => h.Owned),data.Count)}    皮肤 {Ratio(all.Count(s => s.Owned),all.Length)}    炫彩 {all.Sum(s => s.Colors.Count)}";
            gallery.Empty = "没有符合筛选条件的藏品";
            Render();
            _ = Task.Run(() =>
            {
                try { SkinBrowserImageCache.Trim(SkinBrowserImageCache.Root, SkinBrowserImageCache.DiskLimit); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            });
        }
        catch (Exception e) when (!token.IsCancellationRequested)
        {
            gallery.Empty = "库存暂不可用，请确认客户端已登录后重新打开。";
            status.Text = e.GetType().Name;
            gallery.Invalidate();
        }
        catch (Exception) when (token.IsCancellationRequested) { }
    }

    private void Switch(bool showSkins, int? champion = null)
    {
        skins = showSkins;
        only = champion;
        theme.Buttons([champions, outfits], skins ? outfits : champions);
        query.Clear();
        lane.SelectedIndex = sort.SelectedIndex = 0;
        filter.SelectedIndex = skins ? 1 : 0;
        Render();
    }

    private void Render(bool preserve = false)
    {
        if (heroes.Count == 0) return;
        var order = plans.Order(Queue, config);
        var list = heroes.Where(h => (only == null || only == h.Id) &&
            (lane.SelectedIndex == 0 || h.Lanes.Contains((ChampionPosition)lane.SelectedIndex)));
        list = sort.SelectedIndex switch
        {
            1 => list.OrderByDescending(h => h.Points),
            2 => list.OrderByDescending(h => h.Games.Count),
            3 => list.OrderByDescending(h => h.Skins.Count(s => s.Owned)),
            4 => list.OrderBy(h => order.Contains(h.Id) ? order.IndexOf(h.Id) : int.MaxValue),
            _ => list
        };
        var entries = new List<Entry>();
        foreach (var hero in list)
        {
            var w = plans.For(Queue, hero.Id, config);
            int owned = hero.Skins.Count(s => s.Owned);
            foreach (var skin in skins ? hero.Skins : new List<Outfit> { hero.Base })
            {
                bool have = skins ? skin.Owned : hero.Owned;
                bool favorite = skins ? w.Favorites.Contains(skin.Id) : w.Favorites.Count > 0;
                if (!(filter.SelectedIndex switch
                {
                    1 => have, 2 => !have, 3 => favorite, 4 => owned > 0,
                    5 => skins ? skin.Colors.Count > 0 : hero.Skins.Any(s => s.Colors.Count > 0),
                    6 => order.Contains(hero.Id), _ => true
                })) continue;
                if (!$"{hero.Name} {hero.Title} {hero.Alias} {skin.Name}".Contains(query.Text.Trim(), StringComparison.OrdinalIgnoreCase)) continue;
                string badge = !have ? "未拥有" : favorite ? "★ 收藏" : "";
                if (skins && w.Preferred == skin.Id) badge += " 首选";
                if (!skins && order.Contains(hero.Id)) badge += $" 预选 {order.IndexOf(hero.Id)+1}";
                entries.Add(new(hero, skin, skins ? skin.Name : $"{hero.Name}   {hero.Title}",
                    skins ? $"{hero.Name}    炫彩 {skin.Colors.Count}" : $"皮肤 {owned}/{hero.Skins.Count}    {hero.Mastery}", badge.Trim()));
            }
        }
        count.Text = $"{entries.Count} 项";
        gallery.Render(entries, preserve);
        status.Text = $"当前方案 · {queue.Text}     自动换肤{(config.EnableAutoSkinSelect ? "已开启" : "已关闭")}     " +
            (Queue == -1 ? "各模式未单独设置的英雄沿用通用方案" :
            $"英雄预选{(config.Preliminary?.EnableAutoPreliminary == true && Services.AutoPickService.Enabled(config,Queue) ? "已开启" : "未开启或不支持")}") +
            "     开关位于功能配置，方案修改即时保存";
    }

    private void Save(Action change)
    {
        if (!live()) { Close(); return; }
        try
        {
            change();
            archive.SavePlans(account, plans);
            Render(true);
        }
        catch (Exception)
        {
            MessageBox.Show(this, "收藏方案未能保存。请检查本地档案权限及磁盘空间。", "保存失败");
            Close();
        }
    }

    private void Display(Entry? item)
    {
        detail.SuspendLayout();
        var scroll = -detail.AutoScrollPosition.Y;
        detail.AutoScrollPosition = Point.Empty;
        while (detail.Controls.Count > 0) detail.Controls[0].Dispose();
        if (item != null) BuildDetail(item);
        detail.ResumeLayout(true);
        if (item != null && detail.Tag as int? == item.Skin.Id) detail.AutoScrollPosition = new Point(0,scroll);
        detail.Tag = item?.Skin.Id;
    }

    private void Stats()
    {
        if (heroes.Count == 0) return;
        Display(null);
        void Row(string name, List<Hero> group)
        {
            var all = group.SelectMany(h => h.Skins).ToList();
            detail.Controls.Add(Label($"{name}    英雄 {group.Count(h => h.Owned)}/{group.Count}    皮肤 {all.Count(s => s.Owned)}/{all.Count}",282));
        }
        detail.Controls.Add(Label("分路收藏 · 多位置英雄重复计入",282,35,true));
        for (int i = 1; i < Lanes.Length; i++)
            Row(Lanes[i], heroes.Where(h => h.Lanes.Contains((ChampionPosition)i)).ToList());
        Row("未分类", heroes.Where(h => h.Lanes.Count == 0).ToList());
        detail.Controls.Add(Label("英雄皮肤数量分布 · 不含原画",282,35,true));
        foreach (var (name, low, high) in new[] { ("没有皮肤",0,0), ("1 至 4 款",1,4), ("5 至 9 款",5,9), ("10 款以上",10,int.MaxValue) })
        {
            int n = heroes.Count(h => { int k = h.Skins.Count(s => s.Owned); return k >= low && k <= high; });
            detail.Controls.Add(Label($"{name}     {n} 位英雄   {n/(double)heroes.Count:P1}",282));
        }
        detail.Controls.Add(ActionButton("返回详情",282, () => Display(gallery.Current)));
    }

    private void BuildDetail(Entry item)
    {
        var h = item.Hero;
        var s = item.Skin;
        var w = plans.For(Queue, h.Id, config);
        void Edit(Action<Wardrobe> edit) => Save(() => edit(plans.Edit(Queue, h.Id, config)));
        void Add(params Control[] controls) => detail.Controls.AddRange(controls);
        bool starred = w.Favorites.Contains(s.Id);
        Add(Label(skins ? s.Name : h.Name + "   " + h.Title, 282, 35, true),
            Label($"{h.Name}   ·   已拥有皮肤 {h.Skins.Count(a => a.Owned)}/{h.Skins.Count}   收藏 {w.Favorites.Count}",282,23));
        if (!skins)
        {
            Add(ActionButton("查看该英雄的皮肤", 282, () => Switch(true, h.Id)));
        }
        else if (s.Owned)
        {
            Add(ActionButton(starred ? "★ 取消收藏" : "☆ 加入收藏", 137, () => Edit(p =>
            {
                if (starred) p.Favorites.Remove(s.Id); else p.Favorites.Add(s.Id);
            })), ActionButton(w.Preferred == s.Id ? "取消首选" : "设为首选", 137, () => Edit(p =>
            {
                p.Preferred = p.Preferred == s.Id ? 0 : s.Id;
                p.Rotation = Rotation.Fixed;
            })));
        }
        else Add(Label("未拥有此皮肤，仅可预览",282));
        if (s.Owned && s.Colors.Count > 0)
        {
            int ch = w.Chromas.GetValueOrDefault(s.Id);
            var colors = SelectBox(208, ["原色","随机已有炫彩", .. s.Colors.Select(c => c.Name)],
                ch == -1 ? 1 : ch > 0 && s.Colors.Any(c => c.Id == ch) ? 2 + s.Colors.FindIndex(c => c.Id == ch) : 0);
            colors.SelectionChangeCommitted += (_, _) =>
            {
                int choice = colors.SelectedIndex;
                BeginInvoke(() => Edit(p =>
                {
                    p.Chromas[s.Id] = choice switch { 0 => 0, 1 => -1, _ => s.Colors[choice - 2].Id };
                    if (p.Rotation == Rotation.Fixed) p.Preferred = s.Id;
                }));
            };
            Add(Label("炫彩",66), colors);
        }
        var rotation = SelectBox(208, ["固定首选皮肤","随机收藏皮肤","随机已拥有皮肤"], (int)w.Rotation);
        rotation.SelectionChangeCommitted += (_, _) =>
        {
            var choice = (Rotation)rotation.SelectedIndex;
            BeginInvoke(() => Edit(p => p.Rotation = choice));
        };
        Add(Label("换肤",66), rotation);
        var preferred = h.Skins.Find(a => a.Id == w.Preferred && a.Owned);
        Add(Label(w.Rotation switch
        {
            Rotation.Favorites => w.Favorites.Count == 0 ? "未收藏任何皮肤，不会自动切换" : $"从 {w.Favorites.Count} 个收藏中随机选择",
            Rotation.All => "每次选定英雄后随机使用已有皮肤",
            _ => preferred?.Name ?? (w.Preferred == h.Base.Id ? "原画炫彩" : "未设置首选，保留客户端选择")
        },282,23));
        var order = plans.Order(Queue, config);
        int index = order.IndexOf(h.Id);
        Add(Label($"英雄预选  ·  {queue.Text}   ({order.Count})",282,27,true));
        void ChangeOrder(int? move) => Save(() =>
        {
            if (index >= 0) order.RemoveAt(index);
            if (move.HasValue) order.Insert(move.Value, h.Id);
            plans.Plan(Queue).Priority = order;
        });
        var up = ActionButton("上移", 68, () => ChangeOrder(index - 1));
        up.Enabled = index > 0;
        var down = ActionButton("下移", 68, () => ChangeOrder(index + 1));
        down.Enabled = index >= 0 && index < order.Count - 1;
        Add(ActionButton(index < 0 ? "加入预选" : $"移除第 {index+1} 位", 130, () => ChangeOrder(index < 0 ? order.Count : null)), up, down);
        Add(Label(order.Count == 0 ? "暂无预选，点击英雄可添加" :
            string.Join("  ›  ", order.Select(id => heroes.Find(a => a.Id == id)?.Name ?? $"#{id}")),282,32));
        Add(Label(h.Mastery,282,27,true), Label(h.Performance,282,23));
        foreach (var match in h.Games.Take(5))
            Add(Label($"{match.At:MM/dd}   {(match.Win ? "胜" : "负")}   {match.Kills}/{match.Deaths}/{match.Assists}   {match.Mode}",282,21));
        Add(ActionButton("恢复本方案的默认设置",282, () =>
        {
            if (MessageBox.Show(this, $"清除「{queue.Text}」全部英雄的预选、换肤和收藏设置，恢复继承。继续吗？", "重置方案",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                Save(() => plans.Modes.Remove(Queue));
        }));
    }

    private FlowLayoutPanel Flow(int height) => new() { Height = D(height), BackColor = theme.Paper };
    private Label Label(string text, int width, int height = 31, bool accent = false) => new()
    {
        Text = text, Width = D(width), Height = D(height), ForeColor = accent ? theme.Gold : theme.Secondary,
        TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, UseMnemonic = false, Margin = new Padding(D(3),D(3),D(3),0)
    };

    private Button ActionButton(string caption, int width, Action click)
    {
        var button = new Button { Text = caption, Width = D(width), Height = D(31), Margin = new Padding(D(3)) };
        theme.Buttons([button],null);
        button.Paint += (_,e) =>
        {
            if (button.Enabled) return;
            using var bg = new SolidBrush(theme.Paper);
            e.Graphics.FillRectangle(bg,Rectangle.Inflate(button.ClientRectangle,-1,-1));
            TextRenderer.DrawText(e.Graphics,button.Text,button.Font,button.ClientRectangle,theme.Secondary,
                TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);
        };
        button.Click += (_, _) => click();
        return button;
    }

    private DeskPicker SelectBox(int width, IEnumerable<string> choices, int index)
    {
        var box = new DeskPicker(D(width)) { Margin = new Padding(D(3),D(5),D(3),D(3)),
            Height = D(28), BackColor = theme.Surface, ForeColor = theme.Ink };
        box.Items.AddRange(choices);
        box.SelectedIndex = index;
        return box;
    }

    private async Task Clean()
    {
        try
        {
            long remaining = await Task.Run(() => SkinBrowserImageCache.Trim(SkinBrowserImageCache.Root, 0));
            if (!IsDisposed) status.Text = $"图片磁盘缓存已清理，剩余 {remaining / 1048576d:0.0} MB。内存图片在关闭窗口时释放。";
        }
        catch (Exception) { if (!IsDisposed) status.Text = "清理失败，请检查图片缓存目录权限。"; }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !closing.IsCancellationRequested)
        {
            closing.Cancel();
            watch.Dispose();
            closing.Dispose();
        }
        base.Dispose(disposing);
    }
}
