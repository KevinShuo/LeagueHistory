using League.Clients;
using League.Controls;
using League.Insights;
using League.Models;
using Newtonsoft.Json.Linq;

namespace League;

public partial class FormMain
{
    private Archive? _archive;
    private Profile? _activeProfile;
    private ArchiveData _liveData = ArchiveData.Empty;
    private Dictionary<string, int> _meetingCounts = new();
    private Dashboard? _dashboard;
    private readonly SemaphoreSlim _storage = new(1);
    private string _phase = "";
    private int _endSequence;
    private long _currentGame;
    private string[] _lobby = [];
    private int _lobbyVersion;

    private async Task CaptureLobby(Profile p, int version)
    {
        try
        {
            var client = Globals.lcuClient.Client;
            if (client == null) return;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            var json = JObject.Parse(await client.GetStringAsync("/lol-lobby/v2/lobby", timeout.Token));
            if (version == _lobbyVersion && ReferenceEquals(p, _activeProfile))
                _lobby = Roster.Capture(json, p.Key.Split('/')[1]);
        }
        catch (Exception e) { System.Diagnostics.Debug.WriteLine(e.GetType().Name); }
    }

    internal void MatchIdentity(JObject session)
    {
        if (!long.TryParse(session["gameData"]?["gameId"]?.ToString(), out long id) || id <= 0) return;
        if (InvokeRequired) { if (IsHandleCreated) BeginInvoke(() => MatchIdentity(session)); return; }
        _currentGame = id;
        if (_activeProfile is { } p && _lobby.Length > 0)
            _ = StoreResults(p, null, roster: new Roster(id, _lobby));
    }

    private BattleWindow? _window;
    private readonly System.Windows.Forms.Timer _overlayTimer = new() { Interval = 50 };

    private void InstallInsights(Archive? archive)
    {
        Disposed += (_, _) =>
        {
            _overlayTimer.Dispose();
            _window?.Dispose();
        };
        var page = new TabPage("数据中心");
        imageTabControl1.TabPages.Add(page);
        try
        {
            _archive = archive ?? new Archive();
            if (archive == null)
            {
                var db = _archive;
                _ = Task.Run(() =>
                {
                    try { db.Backup(); }
                    catch (Exception e) { Infrastructure.AppEvents.Failed("archive.backup",e); }
                });
            }
            _dashboard = new Dashboard(this, _archive);
            page.Controls.Add(_dashboard);
            AppearanceChanged += () => { _dashboard.Palette(); RefreshBadges(); };
            _overlayTimer.Tick += (_, _) =>
            {
                var layout = _liveData.Layout;
                int interval = !layout.Enabled || _phase is not ("ChampSelect" or "InProgress" or "GameStart")
                    ? 300 : layout.LowPower ? 100 : 50;
                if (_overlayTimer.Interval != interval) _overlayTimer.Interval = interval;
                if (!layout.Enabled || _activeProfile == null ||
                    _phase is not ("ChampSelect" or "InProgress" or "GameStart") ||
                    !BattleWindow.Held(layout.Shortcut))
                {
                    if (_window?.Visible == true) _window.Hide();
                    return;
                }
                if (_window == null || _window.IsDisposed) _window = new BattleWindow();
                _window.Display(layout, BattleRows);
            };
            _overlayTimer.Start();
        }
        catch (Exception e)
        {
            _archive = null;
            page.Controls.Add(new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter,
                Text = $"本地档案无法打开，请检查数据目录权限和磁盘空间。\n{e.GetType().Name}" });
        }
    }

    private Profile? ConnectArchive(string id, string name)
    {
        string server = Globals.sgpClient.SgpServerId;
        if (string.IsNullOrWhiteSpace(server)) server = LcuManager.Instance.SgpServerId;
        if (_archive == null || !Game.Known(id) || string.IsNullOrWhiteSpace(server))
        {
            if (_activeProfile != null) DisconnectArchive();
            return null;
        }
        string key = server + "/" + id;
        if (_activeProfile?.Key != key)
        {
            Caching.MatchCache.ClearAll();
            _matchQueryProcessor?.ClearPlayerMatchCache();
            _liveData = ArchiveData.Empty;
            _meetingCounts.Clear();
            _lobby = [];
            _lobbyVersion++;
            _currentGame = 0;
            _activeProfile = new Profile(key, $"{name} · {server}");
            _dashboard?.Switch(_activeProfile);
            RefreshBadges();
        }
        return _activeProfile;
    }

    private void DisconnectArchive()
    {
        if (InvokeRequired) { if (IsHandleCreated) BeginInvoke(DisconnectArchive); return; }
        _activeProfile = null;
        Globals.CurrentPuuid = null;
        Globals.CurrentSummonerName = null;
        Globals.CurrGameMod = null;
        _currentGame = 0;
        _lobby = [];
        _lobbyVersion++;
        _phase = "";
        UpdateDraft(null);
        _endSequence++;
        _window?.Hide();
        _liveData = ArchiveData.Empty;
        _meetingCounts.Clear();
        _dashboard?.Switch(null);
        RefreshBadges();
    }

    internal bool Live(Profile p) => p.Key == _activeProfile?.Key;
    internal void UpdateLive(Profile profile, ArchiveData data)
    {
        if (!Live(profile)) return;
        _liveData = data;
        _meetingCounts = data.Games.SelectMany(g => g.Peers).CountBy(p => p.Id).ToDictionary();
        _window?.Hide();
        RefreshBadges();
    }

    private async Task StoreResults(Profile profile, JArray? rows, Dictionary<string, RankedStats>? ranks = null, Roster? roster = null)
    {
        if (_archive == null) return;
        await _storage.WaitAsync();
        try
        {
            if (!ReferenceEquals(profile, _activeProfile)) return;
            var data = await Task.Run(() =>
            {
                var games = Game.Read(rows, profile.Key.Split('/')[1]);
                if (games.Count > 0 || ranks != null || roster != null) _archive.Write(profile, games, ranks: ranks, roster: roster);
                return _archive.Load(profile.Key);
            });
            if (!IsDisposed && ReferenceEquals(profile, _activeProfile))
            {
                void Apply()
                {
                    if (IsDisposed || !ReferenceEquals(profile, _activeProfile)) return;
                    UpdateLive(profile, data);
                    _dashboard?.Receive(profile, data);
                }
                if (InvokeRequired) BeginInvoke(Apply); else Apply();
            }
        }
        catch (Exception e) { System.Diagnostics.Trace.WriteLine("档案更新失败 " + e.GetType().Name); }
        finally { _storage.Release(); }
    }

    internal void InsightPhase(string phase)
    {
        if (IsDisposed || !IsHandleCreated) return;
        if (InvokeRequired) { BeginInvoke(() => InsightPhase(phase)); return; }
        var wasPlaying = _phase == "InProgress";
        _phase = phase;
        if (phase != "ChampSelect") UpdateDraft(null);
        if (phase is "Matchmaking" or "Lobby" or "None")
        {
            _lobby = [];
            _lobbyVersion++;
            if (phase == "Matchmaking") _currentGame = 0;
        }
        if (phase is "Matchmaking" or "ReadyCheck" && _activeProfile is { } live && _lobby.Length == 0)
            _ = CaptureLobby(live, ++_lobbyVersion);
        if (phase == "InProgress") _endSequence++;
        if (phase == "ChampSelect") Globals.CurrGameMod = null;
        if (wasPlaying && phase is "PreEndOfGame" or "EndOfGame" or "WaitingForStats" or "Lobby" or "None")
        {
            _window?.Hide();
            Globals.CurrGameMod = null;
            if (_activeProfile is { } p) _ = AwaitSummary(p, ++_endSequence);
        }
    }

    private async Task AwaitSummary(Profile profile, int sequence)
    {
        var expected = _currentGame;
        var before = _liveData.Games.FirstOrDefault()?.Id;
        bool Arrived(Game? game) => game != null && (expected > 0 ? game.Id == expected :
            game.Id != before && game.At.AddSeconds(game.Seconds) > DateTime.Now.AddMinutes(-10));
        try
        {
            for (int i = 0; i < 4; i++)
            {
                await Task.Delay(4000 + i * 3000);
                if (IsDisposed || sequence != _endSequence || !ReferenceEquals(profile, _activeProfile)) return;
                var game = _liveData.Games.FirstOrDefault();
                if (game != null && Arrived(game))
                {
                    _dashboard?.ReportReady(game);
                    return;
                }
                var latest = await Globals.sgpClient.SgpFetchLatestMatches(profile.Key.Split('/')[1], 0, 5);
                await StoreResults(profile, latest);
            }
            if (!IsDisposed && ReferenceEquals(profile, _activeProfile) &&
                _liveData.Games.FirstOrDefault() is Game last && Arrived(last)) _dashboard?.ReportReady(last);
        }
        catch (Exception e) { System.Diagnostics.Trace.WriteLine("赛后同步 " + e.GetType().Name); }
    }

    private IEnumerable<PlayerCardControl> Cards() => tableLayoutPanel1.Controls.OfType<BorderPanel>()
        .SelectMany(b => b.Controls.OfType<PlayerCardControl>()).Where(c => !c.IsDisposed);
    private void RefreshBadges()
    {
        foreach (var card in Cards()) RefreshBadge(card);
    }

    internal void BindBadge(PlayerCardControl card, PlayerMatchInfo info)
    {
        card.InsightInfo = info;
        if (card.Badge == null)
        {
            var list = card.ListViewControl;
            int height = card.LogicalToDeviceUnits(27);
            var label = new PlayerBadge { Cursor = Cursors.Hand, TextAlign = ContentAlignment.MiddleLeft,
                AccessibleDescription = "点击查看六维雷达、历史趋势与评分依据，右键编辑备注",
                Bounds = new Rectangle(list.Left, list.Top, list.Width, height),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right };
            list.SetBounds(list.Left, list.Top + height, list.Width, Math.Max(0, list.Height - height));
            card.Badge = label;
            card.Controls.Add(label);
            card.ArrangeCard();
            label.Click += (_, _) => Detail(card);
            var menu = new ContextMenuStrip();
            menu.Items.Add("查看玩家画像、近期表现与阵容", null, (_, _) => Detail(card));
            menu.Items.Add("相遇记录与私人备注", null, (_, _) => EditCard(card));
            card.ContextMenuStrip = label.ContextMenuStrip = menu;
            card.Disposed += (_, _) => menu.Dispose();
        }
        RefreshBadge(card);
    }

    private Report Analyze(PlayerCardControl card) =>
        Scouting.Player(card.InsightInfo!, card.CurrentChampionId, int.TryParse(Globals.CurrGameMod, out int q) ? q : 0, card.Lane);

    internal void RefreshBadge(PlayerCardControl card)
    {
        if (card.Badge == null || card.InsightInfo is not { } info) return;
        var report = Analyze(card);
        var id = info.Player.Puuid ?? "";
        var note = _liveData.Notes.GetValueOrDefault(id);
        var n = _meetingCounts.GetValueOrDefault(id);
        var label = card.Badge;
        card.ApplyCardTheme(NightMode);
        label.BackColor = Studio.Tint(NightMode);
        label.ForeColor = Studio.Accent(NightMode);
        string hero = report.Hero.Split(" · ")[0];
        string extra = string.Join("  ", new[] { hero, report.Highlights }.Where(x => x.Length > 0));
        label.Text = $" {report.Score} 分  {note?.Mark} {(n > 0 ? $"遇{n}次" : "")}  {report.Brief}" +
            (extra.Length > 0 ? $"\n {extra}" : "");
        card.ArrangeCard();
        card.Explain($"{label.AccessibleDescription}\n{report.Detail}\n{_liveData.History(id)}\n{note?.Mark} {note?.Text}");
    }

    private void EditCard(PlayerCardControl card)
    {
        if (_activeProfile is { } profile && card.InsightInfo?.Player is { } p && Game.Known(p.Puuid))
            _dashboard?.Edit(profile, _liveData, p.Puuid, p.GameName);
        else MessageBox.Show(this, "当前缺少已确认的账号或玩家身份。");
    }

    private void Detail(PlayerCardControl card)
    {
        if (card.IsDisposed || card.InsightInfo is not { } info) return;
        var report = Analyze(card);
        var comparison = Scouting.RelativeRank(info, Cards().Select(c => c.InsightInfo).OfType<PlayerMatchInfo>(),
            int.TryParse(Globals.CurrGameMod, out int queue) ? queue : 0);
        string sides = string.Join("\n", BattleRows().Where(x => x.Heading).Select(x => x.Text));
        var related = $"{comparison}\n\n{sides}\n\n{_liveData.History(info.Player.Puuid)}".Trim();
        using var dialog = new PortraitWindow(card.lblPlayerName.Text, report,
            Portrait.Read(info, queue, report.Lane), related, NightMode);
        if (dialog.ShowDialog(this) == DialogResult.OK && !card.IsDisposed && ReferenceEquals(info, card.InsightInfo))
            EditCard(card);
    }

    internal List<BattleRow> BattleRows()
    {
        var rows = new List<BattleRow>();
        foreach (bool ally in new[] { true, false })
        {
            var group = Cards().Where(c => c.Ally == ally && c.InsightInfo != null).ToList();
            rows.Add(new((ally ? "我方  " : "对方  ") + Scouting.Lineup(group.Select(c => c.CurrentChampionId), Globals.resLoading.GetChampionById),
                ally ? Color.Turquoise : Color.LightSalmon, true, null));
            foreach (var c in group)
            {
                var p = c.InsightInfo!.Player;
                var hero = Globals.resLoading.GetChampionById(c.CurrentChampionId)?.Name ?? "待选";
                var count = _meetingCounts.GetValueOrDefault(p.Puuid ?? "");
                var r = Analyze(c);
                string marker = count > 0 ? $"  遇{count}次" : "";
                var color = c.lblPlayerName.LinkColor;
                rows.Add(new($"{r.Score,3} 分   {r.Lane}  {hero} · {p.GameName}    {r.Brief}{marker}",
                    p.IsInParty || p.GroupKey?.Length > 0 ? ControlPaint.Light(color) : Color.WhiteSmoke,
                    false, () => Detail(c), OverlayData.Describe(c.InsightInfo!, c.CurrentChampionId, _liveData, Globals.CurrentPuuid)));
            }
        }
        var summary = DraftSummary();
        if (summary.Length > 0) rows.Add(new(summary,ThemeDrawing.Gold,true,null));
        return rows;
    }
}
