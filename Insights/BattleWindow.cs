using System.Diagnostics;
using System.Runtime.InteropServices;
using Settings = League.Insights.Layout;

namespace League.Insights;

internal record BattleRow(string Text, Color Color, bool Heading, Action? Click, OverlayData? Data = null);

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

    internal static bool Held(string shortcut)
    {
        static bool Down(Keys key) => (GetAsyncKeyState((int)key) & 0x8000) != 0;
        var keys = Parse(shortcut);
        if (keys == Keys.None || !Down(keys & Keys.KeyCode) ||
            Down(Keys.ControlKey) != keys.HasFlag(Keys.Control) ||
            Down(Keys.ShiftKey) != keys.HasFlag(Keys.Shift) ||
            Down(Keys.Menu) != keys.HasFlag(Keys.Alt) || Down(Keys.LWin) || Down(Keys.RWin)) return false;
        GetWindowThreadProcessId(GetForegroundWindow(), out var pid);
        if (pid <= 0) return false;
        try
        {
            using var process = Process.GetProcessById(pid);
            return process.ProcessName is "League of Legends" or "LeagueClientUx";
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

    internal void Display(Settings layout, Func<List<BattleRow>> rows)
    {
        if (IsDisposed || Visible && layout == last && Environment.TickCount64 < nextUpdate) return;
        last = layout;
        nextUpdate = Environment.TickCount64 + (layout.LowPower ? 2000 : 750);
        var area = Screen.FromHandle(GetForegroundWindow()).WorkingArea;
        var plan = OverlayPlan.Resolve(layout,area)[Math.Clamp(layout.Slot,0,2)];
        PaintTiles(layout.AvoidHud ? plan.AvoidHud(area) : plan, rows(), layout.Pass);
    }

    private void PaintTiles(OverlayPlan plan, List<BattleRow> rows, bool pass, Action<int>? moved = null)
    {
        var groups = OverlayData.Group(rows);
        for (int i = 0; i < tiles.Length; i++)
        {
            int index = i;
            var tile = tiles[i];
            var part = plan.Parts[i];
            if (!part.Visible) { tile.Hide(); continue; }
            var area = Screen.FromRectangle(part.Rect).WorkingArea;
            tile.Display(part.Within(area), groups[i], pass, Hide, moved == null ? null :
                (original,delta,resize) =>
                {
                    var region = Screen.FromPoint(Cursor.Position).WorkingArea;
                    var others = tiles.Where(t => t != tile && t.Visible).Select(t => t.Bounds);
                    var updated = plan.Parts[index].Drag(original,delta,resize,region,others,plan.Snap);
                    plan.Parts[index] = updated;
                    tile.Bounds = updated.Rect;
                    moved(index);
                });
        }
    }
}
