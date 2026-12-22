using System.Diagnostics;
using System.Runtime.InteropServices;
using Settings = League.Insights.Layout;

namespace League.Insights;

internal record BattleRow(string Text, Color Color, bool Heading, Action? Click, OverlayData? Data = null,
    string Subtext = "");

internal sealed partial class BattleWindow : IDisposable
{
    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out int process);

    private static Keys Parse(string? input)
    {
        Keys modifiers = Keys.None, key = Keys.None;
        foreach (var part in (input ?? "").Split('+', StringSplitOptions.TrimEntries))
        {
            switch (part.ToUpperInvariant())
            {
                case "CTRL" or "CONTROL": modifiers |= Keys.Control; break;
                case "ALT" or "MENU": modifiers |= Keys.Alt; break;
                case "SHIFT": modifiers |= Keys.Shift; break;
                default:
                    if (key != Keys.None || !Enum.TryParse(part, true, out key) || !Valid(key)) return Keys.None;
                    break;
            }
        }
        return key == Keys.None ? Keys.None : key | modifiers;
    }

    private static bool Valid(Keys key) => key is >= Keys.A and <= Keys.Z
        or >= Keys.D0 and <= Keys.D9 or >= Keys.F1 and <= Keys.F24 or >= Keys.NumPad0 and <= Keys.NumPad9;

    // The UI timer polls even when the shortcut isn't held. Parse only on settings changes.
    private static string? lastShortcut;
    private static Keys lastKeys;
    private static int foregroundPid;
    private static long nextProcessCheck;
    private static bool gameActive;

    internal static bool ShowRequested(Settings layout,out bool switchDown)
    {
        switchDown = false;
        static bool Down(Keys key) => (GetAsyncKeyState((int)key) & 0x8000) != 0;
        string shortcut = layout.Shortcut;
        if (lastShortcut != shortcut)
        {
            lastShortcut = shortcut;
            lastKeys = Parse(shortcut);
        }
        var keys = lastKeys;
        bool held = keys != Keys.None && Down(keys & Keys.KeyCode) &&
            Down(Keys.ControlKey) == keys.HasFlag(Keys.Control) &&
            Down(Keys.ShiftKey) == keys.HasFlag(Keys.Shift) &&
            Down(Keys.Menu) == keys.HasFlag(Keys.Alt) && !Down(Keys.LWin) && !Down(Keys.RWin);
        if (!held && !layout.PinSecondary) return false;
        if (!GameForeground()) return false;
        switchDown = held && Down(Keys.PageDown);
        return held || OverlayIntel.Pinned(layout,Screen.FromHandle(GetForegroundWindow()).DeviceName,
            Screen.AllScreens.Select(s => s.DeviceName));
    }

    private static bool GameForeground()
    {
        GetWindowThreadProcessId(GetForegroundWindow(), out var pid);
        if (pid <= 0) return false;
        if (pid == foregroundPid && Environment.TickCount64 < nextProcessCheck) return gameActive;
        try
        {
            using var process = Process.GetProcessById(pid);
            gameActive = process.ProcessName is "League of Legends" or "LeagueClientUx";
            foregroundPid = pid;
            nextProcessCheck = Environment.TickCount64 + 2000;
            return gameActive;
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }


    private readonly OverlayTile[] tiles = OverlayPlan.Names.Select(_ => new OverlayTile()).ToArray();
    private Settings? last;
    private long nextUpdate;
    internal bool IsDisposed { get; private set; }
    internal bool Visible => tiles.Any(t => t.Visible);

    internal void Hide()
    {
        foreach (var tile in tiles) tile.Hide();
    }

    public void Dispose()
    {
        if (IsDisposed) return;
        IsDisposed = true;
        foreach (var tile in tiles) tile.Dispose();
    }

    internal void Display(Settings layout, Func<OverlayMode,List<BattleRow>> rows)
    {
        if (IsDisposed || Visible && layout == last && Environment.TickCount64 < nextUpdate) return;
        last = layout;
        nextUpdate = Environment.TickCount64 + (layout.LowPower ? 2000 : 750);
        var game = Screen.FromHandle(GetForegroundWindow());
        var target = layout.Monitor == null ? null : Screen.AllScreens.FirstOrDefault(s => s.DeviceName == layout.Monitor);
        var area = (target ?? game).WorkingArea;
        var plan = OverlayPlan.Resolve(layout,area)[Math.Clamp(layout.Slot,0,2)];
        if (layout.Monitor != null)
            plan = plan with { Parts = plan.Parts.Select(p => p.Within(area)).ToArray() };
        if (layout.AvoidHud && area == game.WorkingArea) plan = plan.AvoidHud(area);
        PaintTiles(plan,rows(plan.Mode),layout.Pass);
    }

    private void PaintTiles(OverlayPlan plan, List<BattleRow> rows, bool pass, Action<int>? moved = null, Rectangle? fixedArea = null)
    {
        var groups = OverlayData.Group(rows,plan);
        for (int i = 0; i < tiles.Length; i++)
        {
            int index = i;
            var tile = tiles[i];
            var part = plan.Parts[i];
            if (!part.Visible || groups[i].Count == 0) { tile.Hide(); continue; }
            var area = fixedArea ?? Screen.FromRectangle(part.Rect).WorkingArea;
            tile.Display(part.Within(area), groups[i], pass, Hide, moved == null ? null :
                (original,delta,resize) =>
                {
                    var region = fixedArea ?? Screen.FromPoint(Cursor.Position).WorkingArea;
                    var others = tiles.Where(t => t != tile && t.Visible).Select(t => t.Bounds);
                    var updated = plan.Parts[index].Drag(original,delta,resize,region,others,plan.Snap);
                    plan.Parts[index] = updated;
                    tile.Bounds = updated.Rect;
                    moved(index);
                });
        }
    }
}
