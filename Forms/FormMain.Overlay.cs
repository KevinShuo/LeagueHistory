using League.Insights;
using Settings = League.Insights.Layout;

namespace League;

public partial class FormMain
{
    private bool _layoutKeyDown;
    private OverlayIntelWindow? _intel;
    private OverlayBoard? _board;

    private bool SaveBattleLayout(Profile profile,Settings settings)
    {
        if (_archive == null || (!Live(profile) && profile.Key != _dashboard?.SelectedProfile?.Key)) return false;
        try { _archive.Write(profile,layout:settings); }
        catch (Exception error)
        {
            Infrastructure.AppEvents.Failed("overlay.save",error);
            return false;
        }
        if (Live(profile)) _liveData = _liveData with { Layout = settings };
        if (_dashboard?.SelectedProfile?.Key == profile.Key)
            _dashboard.Receive(profile,_dashboard.Selection with { Layout = settings });
        return true;
    }

    internal void ShowBattleIntel() => OpenBattleIntel(0,null);

    private int BattleFingerprint(ArchiveData data)
    {
        var hash = new HashCode();
        hash.Add(_phase);
        hash.Add(data);
        hash.Add(Globals.CurrGameMod);
        hash.Add(Globals.resLoading.Champions.Champions.Count);
        foreach (var c in Cards())
        {
            hash.Add(c.CurrentChampionId);
            hash.Add(c.Lane);
            hash.Add(c.InsightInfo);
            hash.Add(c.InsightInfo?.Samples.Count);
            hash.Add(c.InsightInfo?.Player.TopMasteries?.Count);
        }
        return hash.ToHashCode();
    }

    private void OpenBoard()
    {
        if (_board is { IsDisposed:false })
        {
            if (_board.WindowState == FormWindowState.Minimized) _board.WindowState=FormWindowState.Normal;
            _board.Activate();
            return;
        }
        var active=_activeProfile;
        var profile=active ?? _dashboard?.SelectedProfile;
        ArchiveData Data() => active != null ? _liveData : _dashboard?.Selection ?? ArchiveData.Empty;
        bool Current() => ReferenceEquals(active,_activeProfile) &&
            (active != null || profile?.Key == _dashboard?.SelectedProfile?.Key);
        var board=_board=new OverlayBoard(NightMode,Data().Layout.Board,Screen.FromControl(this));
        board.Save.Enabled=profile!=null;
        board.SaveRequested += style =>
        {
            if (!Current() || profile==null) return;
            board.Saved(SaveBattleLayout(profile,Data().Layout with { Board=style }));
        };
        int? fingerprint=null;
        void RefreshBoard()
        {
            if (!Current()) { board.Close(); return; }
            int key=BattleFingerprint(Data());
            if (key == fingerprint) return;
            fingerprint=key;
            board.Present(active != null && _phase is "ChampSelect" or "InProgress" or "GameStart"
                ? BattleRows(OverlayMode.Duel) : []);
        }
        var timer=new System.Windows.Forms.Timer { Interval=1000 };
        timer.Tick += (_,_) => RefreshBoard();
        // Keep this window independent of minimising the main form or closing the pregame sheet.
        void CloseBoard(object? sender,EventArgs e) => board.Dispose();
        Disposed += CloseBoard;
        board.Disposed += (_,_) =>
        {
            Disposed -= CloseBoard;
            timer.Dispose();
            _board=null;
        };
        RefreshBoard();
        board.Show();
        timer.Start();
    }

    private void OpenBattleIntel(int hero,string? player)
    {
        if (_intel is { IsDisposed:false })
        {
            _intel.Reload(hero,player);
            _intel.Activate();
            return;
        }
        var active = _activeProfile;
        var profile = active ?? _dashboard?.SelectedProfile;
        bool Current() => ReferenceEquals(active,_activeProfile) &&
            (active != null || profile?.Key == _dashboard?.SelectedProfile?.Key);
        ArchiveData Data() => active != null ? _liveData : _dashboard?.Selection ?? ArchiveData.Empty;
        List<BattleRow> Roster() => active != null && _phase is "ChampSelect" or "InProgress" or "GameStart"
            ? BattleRows() : [];
        var window = _intel = new OverlayIntelWindow(NightMode,Screen.FromControl(this).WorkingArea,
            () => Globals.lcuClient.Client);
        void RefreshIntel(int champion,string? id)
        {
            if (!Current()) { window.Close(); return; }
            window.Present(Roster(),Data(),Globals.resLoading.Champions.Champions,profile?.Label,champion,id);
        }
        window.RefreshRequested += RefreshIntel;
        window.OpenBoard += OpenBoard;
        window.OpenGame += id =>
        {
            if (!Current() || profile == null || Data().Games.FirstOrDefault(g => g.Id == id) is not { } match) return;
            Review.Show(this,match,Data().Games,Live(profile),_archive,profile);
        };
        window.ChangeLayout += edit =>
        {
            if (!Current()) return;
            var layout = Data().Layout;
            var next = edit ? BattleWindow.Edit(this,layout,Roster,profile == null) :
                layout with { Slot = OverlayIntel.Next(layout,Screen.FromControl(window).WorkingArea) };
            if (next == null || profile == null || !Current()) return;
            if (!SaveBattleLayout(profile,next)) League.Controls.Notice.Show(window,"布局保存失败，请检查数据目录权限。");
            else window.Reload();
        };
        var timer = new System.Windows.Forms.Timer { Interval = 1000 };
        int fingerprint = BattleFingerprint(Data());
        timer.Tick += (_,_) =>
        {
            if (!Current()) { window.Close(); return; }
            int updated = BattleFingerprint(Data());
            if (fingerprint != updated) window.Reload();
            fingerprint = updated;
        };
        window.FormClosed += (_,_) => { timer.Dispose(); _intel = null; };
        window.Show(this);
        window.Reload(hero,player);
        timer.Start();
    }
}
