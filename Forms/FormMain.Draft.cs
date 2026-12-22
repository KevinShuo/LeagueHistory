using League.Insights;
using League.Models;
using Newtonsoft.Json.Linq;

namespace League;

public partial class FormMain
{
    private DraftWindow? _draftWindow;
    private DraftState _draftState = DraftState.Empty;
    private DraftPlan? _draftPlan;
    private (DraftState State, ArchiveData Data, PlayerMatchInfo? Player, string Lane, int Queue, int Heroes, bool Live) _draftKey;

    internal void UpdateDraft(JObject? session)
    {
        if (session != null && _phase != "ChampSelect") return;
        var next = session == null ? DraftState.Empty : DraftState.Read(session, Globals.CurrentPuuid);
        if (_draftState.Self == next.Self && _draftState.Queue == next.Queue && _draftState.Lane == next.Lane &&
            _draftState.Allies.SequenceEqual(next.Allies) && _draftState.Enemies.SequenceEqual(next.Enemies) &&
            _draftState.EnemyRoles.SequenceEqual(next.EnemyRoles) &&
            _draftState.Bans.SequenceEqual(next.Bans)) return;
        bool backgroundChanged = next.Self != _draftState.Self;
        _draftState = next;
        if (backgroundChanged && imageTabControl1.SelectedIndex == 4) RefreshHome();
        if (_draftWindow is { IsDisposed: false }) _draftWindow.UpdatePlan();
    }

    private DraftPlan CurrentDraft(string lane)
    {
        var active = _phase == "ChampSelect";
        var live = active ? _draftState : DraftState.Empty;
        int queue = live.Queue;
        if (active && queue == 0) int.TryParse(Globals.CurrGameMod, out queue);
        string? account = _activeProfile?.Key.Split('/').ElementAtOrDefault(1);
        var player = Game.Known(account) && active
            ? Cards().FirstOrDefault(c => c.Ally && c.InsightInfo?.Player.Puuid == account)?.InsightInfo
            : null;
        var key = (live, _liveData, player, lane, queue, Globals.resLoading.Champions.Champions.Count, active);
        if (_draftPlan == null || key != _draftKey)
        {
            var snapshot = live with { Queue = queue, Lane = lane == "自动分路" ? live.Lane : lane };
            _draftPlan = Draft.Analyze(snapshot, _liveData.Games.Concat(player?.Samples ?? []),
                player?.Player.TopMasteries ?? [], Globals.resLoading.GetChampionById);
            _draftKey = key;
        }
        return _draftPlan;
    }

    internal string DraftSummary() => _phase == "ChampSelect" ? CurrentDraft("自动分路").Brief : "";

    internal void ShowDraft()
    {
        if (_draftWindow is { IsDisposed: false })
        {
            _draftWindow.Activate();
            return;
        }
        _draftWindow = new DraftWindow(CurrentDraft, () => _phase == "ChampSelect");
        _draftWindow.Show(this);
    }
}
