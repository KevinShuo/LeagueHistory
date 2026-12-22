using League.ChampionSkin;
using League.Insights;
using League.Models;
using Newtonsoft.Json.Linq;
using System.Diagnostics;
using static League.FormMain;

namespace League.Services;

public class AutoPickService(FormMain form)
{
    private CancellationTokenSource? _champSelectCts;
    private bool _hasAutoPreliminated;
    private int _handledChampion;

    public async Task StartChampSelectMonitoring(TeamCardDisplayService cardDisplayService)
    {
        Stop();
        Reset();
        _champSelectCts = new();
        var token = _champSelectCts.Token;
        await Task.Run(async () =>
        {
            Profile? account = null;
            CollectionPlans plans = new();
            long sid = 0;
            Task? cards = null;
            while (!token.IsCancellationRequested)
            {
                int delay = 500;
                try
                {
                    if (await Globals.lcuClient.GetGameflowPhase() != "ChampSelect") break;
                    var session = await Globals.lcuClient.GetChampSelectSession();
                    if (token.IsCancellationRequested) break;
                    if (session != null)
                        UIState.FormUiStateManager.SafeInvoke(form, () =>
                        {
                            if (!token.IsCancellationRequested) form.UpdateDraft(session);
                        });
                    if (session != null && (cards == null || cards.IsCompleted))
                        cards = UpdateCards(cardDisplayService,session);
                    if (session != null && Globals.lcuClient.Client is { } http)
                    {
                        int queue = Inventory.Number(session["queueId"]);
                        var profile = form.CollectionAccount;
                        if (!ReferenceEquals(account, profile))
                        {
                            Reset();
                            plans = profile == null ? new() : form.ReadPlans(profile);
                            sid = profile == null ? 0 : await Inventory.Account(http, profile.Key.Split('/')[1], token);
                            account = profile;
                        }
                        bool Current() => !token.IsCancellationRequested && ReferenceEquals(account, form.CollectionAccount)
                            && ReferenceEquals(http, Globals.lcuClient.Client);
                        if (!Current()) break;
                        var me = LocalPlayer(session);
                        if (account != null && me != null &&
                            (long.TryParse(me["summonerId"]?.ToString(), out var local) && local > 0 && local != sid ||
                             Game.Known(me["puuid"]?.ToString()) && me["puuid"]?.ToString() != Globals.CurrentPuuid))
                            break;
                        var config = form.GetAppConfig();
                        if (config.Preliminary?.EnableAutoPreliminary == true && Enabled(config, queue))
                        {
                            var picks = plans.Picks(queue, config);
                            if (picks.Count > 0)
                            {
                                if (queue is 450 or 2400 or 900)
                                    await Globals.lcuClient.AutoSwapToHighestPriorityAsync(picks);
                                else if (!_hasAutoPreliminated)
                                {
                                    _hasAutoPreliminated = await Globals.lcuClient.AutoDeclareIntentAsync(picks);
                                    if (!_hasAutoPreliminated) delay = 200;
                                }
                            }
                        }
                        if (Current() && config.EnableAutoSkinSelect && me != null)
                            await ApplySkin(http, sid, session, me, queue, plans, config, Current, token);
                    }
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { break; }
                catch (Exception ex) { Debug.WriteLine("[选人] " + ex.GetType().Name); }
                try { await Task.Delay(delay, token); }
                catch (OperationCanceledException) { break; }
            }
        });
    }

    private static async Task UpdateCards(TeamCardDisplayService service,JObject session)
    {
        try { await service.ShowMyTeamCards(session); }
        catch (Exception ex) { Debug.WriteLine("[选人卡片] " + ex.GetType().Name); }
    }

    public void Stop()
    {
        var old = Interlocked.Exchange(ref _champSelectCts, null);
        old?.Cancel();
        old?.Dispose();
    }

    public void Reset()
    {
        _hasAutoPreliminated = false;
        _handledChampion = 0;
    }

    internal static bool Enabled(LeagueConfig config, int queue) => queue switch
    {
        400 or 430 => config.EnablePreliminaryInNormal,
        420 or 440 => config.EnablePreliminaryInRanked,
        450 => config.EnablePreliminaryInAram,
        2400 => config.EnablePreliminaryInNexusBlitz,
        900 => config.EnablePreliminaryInUrf,
        1900 => config.EnablePreliminaryInPickUrf,
        4310 or 4320 => config.EnablePreliminaryInClassic,
        830 or 840 or 850 or 870 or 880 or 890 => config.EnablePreliminaryInBot,
        _ => false
    };

    private static JObject? LocalPlayer(JObject? session)
    {
        if (!int.TryParse(session?["localPlayerCellId"]?.ToString(), out int cell) || cell < 0) return null;
        return (session?["myTeam"] as JArray)?.OfType<JObject>().FirstOrDefault(p =>
            int.TryParse(p["cellId"]?.ToString(), out int id) && id == cell);
    }

    private async Task ApplySkin(HttpClient http, long sid, JObject session, JObject me, int queue, CollectionPlans plans,
        LeagueConfig config, Func<bool> current, CancellationToken token)
    {
        int id = Inventory.Number(me["championId"]);
        if (id <= 0) { _handledChampion = 0; return; }
        if (_handledChampion == id) return;
        if ((session["actions"] as JArray)?.OfType<JArray>().SelectMany(a => a.OfType<JObject>()).Any(a =>
            a["actorCellId"]?.ToString() == me["cellId"]?.ToString() && a["type"]?.ToString() == "pick" &&
            a["completed"]?.ToString() == "False") == true) return;

        var wardrobe = plans.For(queue, id, config);
        if (wardrobe.Rotation == Rotation.Fixed && wardrobe.Preferred <= 0) return;
        // One draw per selection. Leave subsequent manual changes alone, including after a rejected PATCH.
        _handledChampion = id;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(3));
        if (sid <= 0)
        {
            if (!Game.Known(Globals.CurrentPuuid)) return;
            sid = await Inventory.Account(http, Globals.CurrentPuuid!, timeout.Token);
        }
        var raw = await http.GetStringAsync($"/lol-champions/v1/inventories/{sid}/champions/{id}/skins", timeout.Token);
        int target = wardrobe.Choose(id, Inventory.Skins(id, JArray.Parse(raw)));
        if (target <= 0 || target == Inventory.Number(me["selectedSkinId"]) || !current()) return;

        var latest = await Globals.lcuClient.GetChampSelectSession();
        var player = LocalPlayer(latest);
        if (!current() || !config.EnableAutoSkinSelect || player == null ||
            Inventory.Number(player["championId"]) != id || Inventory.Number(latest?["queueId"]) != queue ||
            latest?["gameId"]?.ToString() != session["gameId"]?.ToString() ||
            Inventory.Number(player["selectedSkinId"]) != Inventory.Number(me["selectedSkinId"])) return;
        await Globals.lcuClient.TryApplyPreferredSkinAsync(id, target);
    }
}
