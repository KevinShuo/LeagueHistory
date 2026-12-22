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
    private CancellationTokenSource? _summary;
    private (string Key, PostGameTarget Target, bool DisconnectedInGame)? _pendingReport;
    private bool _playing;
    private HashSet<long>? _beforeGame;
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
            _summary?.Cancel();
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
                    !BattleWindow.ShowRequested(layout,out bool switchDown))
                {
                    _layoutKeyDown = false;
                    if (_window?.Visible == true) _window.Hide();
                    return;
                }
                if (switchDown && !_layoutKeyDown)
                {
                    _layoutKeyDown = true;
                    int slot = OverlayIntel.Next(layout,Screen.FromControl(this).WorkingArea);
                    if (slot != layout.Slot) SaveBattleLayout(_activeProfile,layout with { Slot = slot });
                    layout = _liveData.Layout;
                }
                _layoutKeyDown = switchDown;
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
            CloseDraftSimulator();
            _summary?.Cancel();
            _playing = _phase == "InProgress";
            Caching.MatchCache.ClearAll();
            _matchQueryProcessor?.ClearPlayerMatchCache();
            _liveData = ArchiveData.Empty;
            _meetingCounts.Clear();
            _lobby = [];
            _lobbyVersion++;
            _currentGame = 0;
            _activeProfile = new Profile(key, $"{name} · {server}");
            _dashboard?.Switch(_activeProfile);
            if (_dashboard?.SelectedProfile?.Key == key) UpdateLive(_activeProfile, _dashboard.Selection);
            _beforeGame = _playing ? _liveData.Games.Select(g => g.Id).ToHashSet() : null;
            if (_pendingReport is { } pending && pending.Key == key &&
                DateTime.Now - pending.Target.Ended < TimeSpan.FromMinutes(10))
            {
                if (_playing && pending.DisconnectedInGame) _currentGame = pending.Target.Id;
                else if (_playing) _pendingReport = null;
                else _ = AwaitSummary(_activeProfile, pending.Target);
            }
            else _pendingReport = null;
            RefreshBadges();
        }
        return _activeProfile;
    }

    private void DisconnectArchive()
    {
        if (InvokeRequired) { if (IsHandleCreated) BeginInvoke(DisconnectArchive); return; }
        if (_playing && _currentGame > 0 && _activeProfile != null)
            _pendingReport = (_activeProfile.Key, new(_currentGame, DateTime.Now, []), true);
        _beforeGame = null;
        _playing = false;
        _summary?.Cancel();
        CloseDraftSimulator();
        _activeProfile = null;
        Globals.CurrentPuuid = null;
        Globals.CurrentSummonerName = null;
        Globals.CurrGameMod = null;
        _currentGame = 0;
        _lobby = [];
        _lobbyVersion++;
        _phase = "";
        UpdateDraft(null);
        _window?.Hide();
        _liveData = ArchiveData.Empty;
        _meetingCounts.Clear();
        _dashboard?.Switch(null);
        RefreshBadges();
    }

    internal string AssignedLane=>_draftState.Lane;
    internal bool Live(Profile p) => p.Key == _activeProfile?.Key;
    internal void UpdateLive(Profile profile, ArchiveData data)
    {
        if (!Live(profile)) return;
        if (!ReferenceEquals(data.Games,_liveData.Games))
            _meetingCounts = data.Games.SelectMany(g => g.Peers).CountBy(p => p.Id).ToDictionary();
        _liveData = data;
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
            var delta = await Task.Run(() =>
            {
                var games = Game.Read(rows, profile.Key.Split('/')[1]);
                if (games.Count > 0 || ranks != null || roster != null) _archive.Write(profile, games, ranks: ranks, roster: roster);
                var ids = games.Select(g => g.Id);
                if (roster != null) ids = ids.Append(roster.Match);
                return _archive.Delta(profile.Key,ids,ranks != null);
            });
            if (!IsDisposed && ReferenceEquals(profile, _activeProfile))
            {
                void Apply()
                {
                    if (IsDisposed || !ReferenceEquals(profile, _activeProfile)) return;
                    var data = delta.Apply(_liveData);
                    if (ReferenceEquals(data,_liveData)) return;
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
        _phase = phase;
        if (phase != "ChampSelect") UpdateDraft(null);
        if (phase is "Matchmaking" or "Lobby" or "None")
        {
            _lobby = [];
            _lobbyVersion++;
            if (phase == "Matchmaking")
            {
                _currentGame = 0;
                _playing = false;
                _beforeGame = null;
                if (_pendingReport is { } waiting) _pendingReport = (waiting.Key,waiting.Target,false);
            }
        }
        if (phase is "Matchmaking" or "ReadyCheck" && _activeProfile is { } live && _lobby.Length == 0)
            _ = CaptureLobby(live, ++_lobbyVersion);
        if (phase == "InProgress")
        {
            if (!_playing) _beforeGame = _liveData.Games.Select(g => g.Id).ToHashSet();
            if (_currentGame == 0 && _pendingReport is { DisconnectedInGame: true } resumed)
                _currentGame = resumed.Target.Id;
            _playing = true;
            _summary?.Cancel();
            _pendingReport = null;
            _dashboard?.CancelReport();
        }
        if (phase == "ChampSelect") Globals.CurrGameMod = null;
        if (_playing && phase is "PreEndOfGame" or "EndOfGame" or "WaitingForStats" or "Lobby" or "None" or "GameEnd")
        {
            _playing = false;
            _window?.Hide();
            Globals.CurrGameMod = null;
            if (_activeProfile is { } p)
                _ = AwaitSummary(p, new(_currentGame, DateTime.Now, _currentGame > 0 ? [] : _beforeGame ?? []));
            _beforeGame = null;
            _currentGame = 0;
        }
    }

    private async Task AwaitSummary(Profile profile, PostGameTarget target)
    {
        _summary?.Cancel();
        using var request = new CancellationTokenSource();
        _summary = request;
        if (_pendingReport?.Target != target) _pendingReport = (profile.Key, target, false);
        bool Current() => !IsDisposed && !request.IsCancellationRequested && ReferenceEquals(profile, _activeProfile);
        async Task<IReadOnlyList<Game>> RefreshAsync(CancellationToken token)
        {
            var rows = await Globals.sgpClient.FetchArchiveAsync(profile.Key.Split('/')[1], 0, 10, token);
            token.ThrowIfCancellationRequested();
            if (Current() && rows is { Count: > 0 }) await StoreResults(profile, rows);
            return _liveData.Games;
        }
        try
        {
            _dashboard?.AwaitReport(target);
            var game = await target.WaitAsync(() => _liveData.Games, RefreshAsync, request.Token);
            if (!Current()) return;
            if (game != null) _pendingReport = null;
            _dashboard?.FinishReport(target, game);
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception e)
        {
            Infrastructure.AppEvents.Failed("report.sync", e);
            if (Current()) _dashboard?.FinishReport(target, null);
        }
        finally { if (_summary == request) _summary = null; }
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
        label.Text = $" {SocialLab.Reminder(note,n)}{report.Score} 分  {note?.Mark} {(n > 0 ? $"遇{n}次" : "")}  {report.Brief}" +
            (extra.Length > 0 ? $"\n {extra}" : "");
        if (label is PlayerBadge badge) badge.SetReport(report,note,n);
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

    internal List<BattleRow> BattleRows() => BattleRows(OverlayMode.Full);

    private List<BattleRow> BattleRows(OverlayMode mode)
    {
        var rows = new List<BattleRow>();
        int.TryParse(Globals.CurrGameMod, out int queue);
        bool full = mode == OverlayMode.Full;
        foreach (bool ally in new[] { true, false })
        {
            var group = Cards().Where(c => c.Ally == ally && c.InsightInfo != null).ToList();
            var parties = full ? group.Select(c => c.InsightInfo!.Player.GroupKey)
                .Where(key => !string.IsNullOrWhiteSpace(key)).GroupBy(key => key)
                .Where(g => g.Count() > 1).Select(g => g.Key).ToList() : [];
            string lineup = full ? Scouting.Lineup(group.Select(c => c.CurrentChampionId), Globals.resLoading.GetChampionById) : "";
            rows.Add(new((ally ? "我方  " : "对方  ") + lineup, ally ? Color.Turquoise : Color.LightSalmon, true, null));
            foreach (var c in group)
            {
                var p = c.InsightInfo!.Player;
                var hero = Globals.resLoading.GetChampionById(c.CurrentChampionId)?.Name ?? "待选";
                var count = _meetingCounts.GetValueOrDefault(p.Puuid ?? "");
                var data = OverlayData.Describe(c.InsightInfo!, c.CurrentChampionId, _liveData,
                    Globals.CurrentPuuid, hero, c.Lane, queue, full && count > 0);
                if (_activeProfile is { } profile)
                {
                    string id = data.Id;
                    int heroId = data.HeroId;
                    data = data with
                    {
                        OpenHistory = count > 0 && Game.Known(id) ? () =>
                        {
                            if (ReferenceEquals(profile,_activeProfile)) OpenBattleIntel(0,id);
                        } : null,
                        OpenSkills = heroId > 0 ? () =>
                        {
                            if (ReferenceEquals(profile,_activeProfile)) OpenBattleIntel(heroId,null);
                        } : null
                    };
                }
                if (!full)
                {
                    rows.Add(new(hero,Color.WhiteSmoke,false,() => Detail(c),data));
                    continue;
                }
                var r = Analyze(c);
                int party = parties.IndexOf(p.GroupKey);
                string marker = (party >= 0 ? $"  疑似组队{party + 1}" : "") + (count > 0 ? $"  遇{count}次" : "");
                var color = c.lblPlayerName.LinkColor;
                rows.Add(new($"{r.Score,3} 分  {r.Lane}  {hero} · {p.GameName}{marker}   {r.Brief}",
                    party >= 0 ? ControlPaint.Light(color) : Color.WhiteSmoke,
                    false, () => Detail(c), data));
            }
        }
        var summary = full ? DraftSummary() : "";
        if (summary.Length > 0) rows.Add(new(summary,ThemeDrawing.Gold,true,null));
        return rows;
    }
}
