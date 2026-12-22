using League.Insights;
using League.Models;
using Newtonsoft.Json.Linq;

namespace League;

public partial class FormMain
{
    private DraftWindow? _draftWindow;
    private DraftSimulator? _draftSimulator;
    private DraftState _draftState = DraftState.Empty;
    private DraftPlan? _draftPlan;
    private (DraftState State, ArchiveData Data, PlayerMatchInfo? Player, string Lane, int Queue,
        int Heroes, bool Live, DraftOptions Options, DateTime Today) _draftKey;

    internal void UpdateDraft(JObject? session)
    {
        if (session != null && _phase != "ChampSelect") return;
        var next = session == null ? DraftState.Empty : DraftState.Read(session, Globals.CurrentPuuid);
        if (_draftState.Self == next.Self && _draftState.Queue == next.Queue && _draftState.Lane == next.Lane &&
            _draftState.Allies.SequenceEqual(next.Allies) && _draftState.Enemies.SequenceEqual(next.Enemies) &&
            _draftState.EnemyRoles.SequenceEqual(next.EnemyRoles) &&
            _draftState.AllyRoles.SequenceEqual(next.AllyRoles) &&
            _draftState.Bans.SequenceEqual(next.Bans)) return;
        bool backgroundChanged = next.Self != _draftState.Self;
        _draftState = next;
        if (backgroundChanged && imageTabControl1.SelectedIndex == 4) RefreshHome();
        if (_draftWindow is { IsDisposed: false }) _draftWindow.UpdatePlan();
    }

    private DraftPlan CurrentDraft(string lane, DraftOptions options)
    {
        var active = _phase == "ChampSelect";
        var live = active ? _draftState : DraftState.Empty;
        int queue = live.Queue;
        if (active && queue == 0) int.TryParse(Globals.CurrGameMod, out queue);
        string? account = _activeProfile?.Key.Split('/').ElementAtOrDefault(1);
        bool local = !active && _activeProfile == null && _dashboard?.SelectedProfile != null;
        var owner = local ? _dashboard!.SelectedProfile : _activeProfile;
        var source = local ? _dashboard!.Selection : _liveData;
        var player = Game.Known(account) && active
            ? Cards().FirstOrDefault(c => c.Ally && c.InsightInfo?.Player.Puuid == account)?.InsightInfo
            : null;
        var key = (live, source, player, lane, queue, Globals.resLoading.Champions.Champions.Count, active, options, DateTime.Today);
        if (_draftPlan == null || key != _draftKey)
        {
            var snapshot = live with { Queue = queue, Lane = lane == "自动分路" ? live.Lane : lane };
            PracticePlan[] plans = [];
            if (options.Weights.Practice > 0 && owner is { } profile && _archive != null)
            {
                try { plans = _archive.Training(profile.Key).Active; }
                catch (Microsoft.Data.Sqlite.SqliteException e) { Infrastructure.AppEvents.Failed("draft.training", e); }
            }
            _draftPlan = Draft.Analyze(snapshot, source.Games.Concat(player?.Samples ?? []),
                player?.Player.TopMasteries ?? [], Globals.resLoading.GetChampionById, options, plans);
            _draftKey = key;
        }
        return _draftPlan;
    }

    internal string DraftSummary() => _phase == "ChampSelect"
        ? CurrentDraft("自动分路", _draftWindow is { IsDisposed: false } view ? view.Options : new()).Brief : "";

    internal void ShowDraft()
    {
        if (_draftWindow is { IsDisposed: false })
        {
            _draftWindow.Activate();
            return;
        }
        _draftWindow = new DraftWindow(CurrentDraft, () => _phase == "ChampSelect", ShowDraftSimulator);
        _draftWindow.Show(this);
    }

    internal void CloseDraftSimulator() => _draftSimulator?.Close();

    internal void ShowDraftSimulator()
    {
        if (_draftSimulator is { IsDisposed: false }) { _draftSimulator.Activate(); return; }
        Profile? CurrentOwner() => _activeProfile ?? _dashboard?.SelectedProfile;
        var owner = CurrentOwner();
        var data = _activeProfile != null ? _liveData : _dashboard?.Selection ?? ArchiveData.Empty;
        DraftSimulator simulator;
        try
        {
            simulator = new(_archive, owner, data.Games, Globals.resLoading.Champions.Champions);
        }
        catch (Microsoft.Data.Sqlite.SqliteException)
        {
            simulator = new(null, null, [], Globals.resLoading.Champions.Champions);
            simulator.Text += "   ·   档案暂不可用";
        }
        _draftSimulator = simulator;
        void CheckOwner()
        {
            if (CurrentOwner()?.Key != owner?.Key) simulator.Close();
        }
        if (_dashboard != null) _dashboard.SelectionChanged += CheckOwner;
        simulator.Disposed += (_, _) =>
        {
            if (_dashboard != null) _dashboard.SelectionChanged -= CheckOwner;
            _draftSimulator = null;
        };
        simulator.Show(this);
    }
}
