using League.Insights;
using League.Models;
using Newtonsoft.Json;

namespace League.Tests;

internal static class OverlayChecks
{
    private static void Check(bool result,string message)
    {
        if (!result) throw new InvalidOperationException(message);
        Console.WriteLine("PASS " + message);
    }

    internal static void Run()
    {
        var area = new Rectangle(-1600,0,1600,900);
        var legacy = new Layout(X:-1500,Y:100,Width:920,Height:300,Across:true);
        var old = OverlayPlan.Resolve(legacy,area)[0];
        Check(old.Parts[0].Rect == new Rectangle(-1500,100,460,300) &&
              old.Parts[1].X == -1040,"old overlay and negative screen coordinates");
        var plans = OverlayPlan.Resolve(new Layout(),area);
        var p = plans[0].Parts[0];
        var box = p.Drag(p.Rect,new Point(-2,-3),false,area,[],true);
        Check(box.X == area.Left && box.Y == 0 &&
            box.Drag(box.Rect,new Point(5000,5000),true,area,[],false).Rect == area,"snap and clamp overlay");
        plans[0].Parts[0] = box with { Alpha=43, FontSize=20,Background=0x001234 };
        var raw = JsonConvert.SerializeObject(new Layout(Enabled:true,Plans:plans,Slot:2));
        var loaded = JsonConvert.DeserializeObject<Layout>(raw)!;
        Check(loaded.Slot == 2 && loaded.Plans![0].Parts[0].Alpha == 43 &&
            loaded.Plans[1].Parts[0].Alpha != 43,"independent overlay styles and presets");
        var rows = OverlayData.Group(OverlayData.Sample());
        Check(rows[0].Count == 6 && rows[1].Count == 6 && rows[2].Count == 3 &&
            rows[3].Count == 3 && rows[4].Count == 3,"teams, history, self, and lineup modules");
        var match = new Game { Id=9, Win=true, ChampionId=1,
            Peers = [new Peer("player","name","hero",false,null)] };
        var data = ArchiveData.Empty with { Games = [match] };
        var info = new PlayerMatchInfo { Player = new() { Puuid="player" } };
        var peer = OverlayData.Describe(info,1,data,"me");
        info.Player.Puuid = "me";
        var self = OverlayData.Describe(info,1,data,"me");
        Check(peer.History.Contains("交手 1胜") && self.Self && self.Champion.Contains("1 场 1 胜"),
            "overlay encounter and selected champion statistics");
        info.HeroIcons.Dispose();
    }
}
