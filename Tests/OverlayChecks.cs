using League.Insights;
using League.Models;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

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
        CheckComparison();
        CheckCards();
        var area = new Rectangle(-1600,0,1600,900);
        var legacy = new Layout(X:-1500,Y:100,Width:920,Height:300,Across:true);
        var old = OverlayPlan.Resolve(legacy,area)[0];
        Check(old.Parts[0].Rect == new Rectangle(-1500,100,460,300) &&
              old.Parts[1].X == -1040,"old overlay and negative screen coordinates");
        var plans = OverlayPlan.Resolve(new Layout(),area);
        var small = new Rectangle(0,0,1024,680);
        var resized = OverlayPlan.Resolve(new Layout(Plans:plans),small);
        foreach (var plan in resized)
        {
            var boxes = plan.AvoidHud(small).Parts.Where(p => p.Visible).Select(p => p.Rect).ToArray();
            Check(boxes.All(b => b.Top >= 34 && b.Bottom <= 544 && small.Contains(b)) &&
                boxes.SelectMany((a,i) => boxes.Skip(i+1).Select(b => a.IntersectsWith(b))).All(hit => !hit),
                "saved layout follows a smaller game screen without module or HUD overlap");
        }
        var large = OverlayPlan.Resolve(new Layout(),new Rectangle(0,0,3840,2160));
        var downscaled = OverlayPlan.Resolve(new Layout(Plans:large),small)[0].AvoidHud(small);
        Check(downscaled.Parts[0].Height >= 6*30 &&
            !downscaled.Parts[3].Rect.IntersectsWith(downscaled.Parts[4].Rect),
            "4K preset remains legible when moved to a laptop");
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
        var match = new Game { Id=9, Win=true, ChampionId=1, Hero="安妮", At=new(2026,12,18,19,30,0), Kills=6, Deaths=4, Assists=9,
            Peers = [new Peer("player","name","hero",false,null)] };
        var data = ArchiveData.Empty with { Games = [match] };
        var info = new PlayerMatchInfo { Player = new() { Puuid="player" } };
        var peer = OverlayData.Describe(info,1,data,"me");
        info.Player.Puuid = "me";
        var self = OverlayData.Describe(info,1,data,"me");
        Check(peer.History.Contains("交手 1胜") && self.Self && self.Champion.Contains("1 场 1 胜"),
            "overlay encounter and selected champion statistics");
        info.Player.TopMasteries = [new() { ChampionId = 1, ChampionPoints = 15432 }];
        var hero = OverlayData.Describe(info,1,data,"me");
        var missing = OverlayData.Describe(info,2,data,"me");
        Check(hero.Champion.Contains("1.5万") && missing.Champion.Contains("熟练度未知") &&
            !missing.Champion.Contains("1.5万"), "mastery only for selected hero, missing data stays unknown");
        info.Player.SoloRank = "钻石 III";
        info.Player.FlexRank = "白银 II";
        info.Samples = [match with { Queue = 440, At = DateTime.Today },
            match with { Queue = 440, Id = 8, Win = false, Peers = [] }, match with { Queue = 420, Id = 7, Peers = [] }];
        var me = OverlayData.Describe(info,1,data,"me","安妮","中路",440);
        var foe = new PlayerMatchInfo { Player = new() { Puuid="player", GameName="对方中单" },
            Samples = [match with { Queue = 440, Win = false, Peers = [new Peer("me","我","安妮",false,null)] }] };
        var mid = OverlayData.Describe(foe,1,data,"me","拉克丝","中路",440);
        var top = OverlayData.Describe(foe,2,data,"me","奥拉夫","上路",440);
        bool clicked = false;
        List<BattleRow> live = [new("我方阵容",Color.White,true,null),
            new("我方玩家",Color.White,false,()=>clicked=true,me),
            new("对方阵容",Color.White,true,null),
            new("上单",Color.White,false,null,top),new("中单",Color.White,false,null,mid)];
        var compact = OverlayData.Group(live,plans[0] with { Mode = OverlayMode.Compact });
        var brief = compact[0][1];
        brief.Click?.Invoke();
        Check(brief.Text.Contains("安妮") && brief.Text.Contains("白银 II") && brief.Text.Contains("50%") &&
            brief.Text.Contains("胜负") && brief.Subtext == "" && clicked && compact.Skip(2).All(g => g.Count == 0),
            "compact view shows active queue rank, rate and streak with player action");
        var compare = plans[0] with { Mode = OverlayMode.Matchup };
        var paired = OverlayData.Group(live,compare);
        var left = paired[0].Single(r => r.Data == me);
        var right = paired[1].Single(r => r.Data == mid);
        Check(paired[0].IndexOf(left) == paired[1].IndexOf(right) && left.Text.Contains("安妮") &&
            left.Text.Contains("1.5万") && left.Subtext.Contains("2 场 1 胜") &&
            left.Subtext.Contains("交手 1胜0负") && right.Subtext.Contains("交手 0胜1负") &&
            !paired[1].Single(r => r.Data == top).Subtext.Contains("交手 0胜"),
            "matchup aligns confirmed lanes and counts each shared game once from either side");
        var unknown = OverlayData.Describe(foe,2,data,"me","奥拉夫","未知",440);
        var uncertain = OverlayData.Group([live[0], live[1], live[2], live[3] with { Data = unknown }],compare);
        Check(uncertain[1].Count == 2 && uncertain[1][1].Subtext.Contains("对位待确认") &&
            !uncertain[0][1].Subtext.Contains("交手 1胜"), "unknown lanes do not create phantom rows or matches");
        var duelPlan = compare with { Mode = OverlayMode.Duel };
        var duel = OverlayData.Group(live,duelPlan);
        Check(duel[0].Any(r => r.Text.Contains("安妮")) && duel[1].Any(r => r.Text.Contains("拉克丝")) &&
            !duel[1].Any(r => r.Text.Contains("奥拉夫") || r.Text.Contains("上单")) &&
            duel[0].Any(r => r.Text.Contains("1.5万")), "duel isolates my assigned lane and current champion mastery");
        var ambiguous = OverlayData.Group([..live,live[4]],duelPlan);
        Check(ambiguous[1].Any(r => r.Text.Contains("待确认")) && !ambiguous[1].Any(r => r.Data != null),
            "duel never guesses among multiple opposing players in the same lane");
        var phaseRows = OverlayData.Group(live,plans[0]);
        Check(phaseRows[4][1].Subtext.Contains("中期 1") && phaseRows[4][2].Subtext.Contains("前期 1") &&
            phaseRows[4][2].Subtext.Contains("中期 1"),"双方强势期独立统计已选英雄");
        var skill = JObject.Parse("""
            {"id":1,"title":"黑暗之女","passive":{"name":"嗜火","description":"<i>积攒</i>被动"},
             "spells":[{"spellKey":"q","name":"碎裂之火","description":"造成<br/>伤害"},
                       {"spellKey":"r","name":"提伯斯","description":"召唤伙伴"}]}
            """);
        var annie = new Champion { Id = 1, Name = "安妮", Roles = ["mage"] };
        var guide = OverlayIntel.Guide(annie,skill);
        Check(guide.Contains("黑暗之女") && guide.Contains("法师") && guide.Contains("积攒被动") &&
            guide.Contains("Q") && guide.Contains("R") && guide.Contains("提伯斯") && !guide.Contains('<') &&
            !OverlayIntel.Guide(annie, new JObject { ["id"] = 2, ["title"] = "别的英雄" }).Contains("别的英雄"),
            "client ability descriptions use key labels, plain text and matching champion identity");
        var mixed = data with { Games = [match,match with { Id = 8, Peers = [] },match] };
        Check(OverlayIntel.Encounters(mixed,"player").Select(g => g.Id).SequenceEqual([9L]) &&
            !OverlayIntel.Encounters(mixed,"OBFUSCATED_1").Any(), "encounters open only matching local game IDs");
        var screenLayout = new Layout(Plans:OverlayPlan.Resolve(new(),area), Monitor:"second",PinSecondary:true);
        screenLayout.Plans![1].Parts[0] = screenLayout.Plans[1].Parts[0] with { Visible = false };
        screenLayout.Plans[1].Parts[1] = screenLayout.Plans[1].Parts[1] with { Visible = false };
        Check(OverlayIntel.Next(screenLayout,area) == 2 && OverlayIntel.Next(screenLayout with { Slot = 2 },area) == 0,
            "quick switch skips empty layouts and wraps");
        Check(OverlayIntel.Pinned(screenLayout,"main",["main","second"]) &&
            !OverlayIntel.Pinned(screenLayout,"second",["main","second"]) &&
            !OverlayIntel.Pinned(screenLayout,"main",["main"]), "detached or foreground monitor falls back to hold-to-show");
        var dir = Directory.CreateTempSubdirectory("league-overlay-layout-");
        try
        {
            var db = new Archive(dir.FullName);
            db.Write(new Profile("a","A"),layout:screenLayout with { Slot = 2 });
            Check(db.Load("a").Layout is { Slot:2, Monitor:"second", PinSecondary:true } &&
                db.Load("b").Layout is { Slot:0, Monitor:null, PinSecondary:false }, "quick layout and secondary display scoped to profile");
        }
        finally { dir.Delete(true); }
        using (var panel = new OverlayIntelWindow(true,small,() => null))
        {
            panel.StartPosition = FormStartPosition.Manual;
            panel.Location = new Point(-32000,-32000);
            panel.Show();
            panel.Present(live,mixed,[annie],"A",1,"player");
            Application.DoEvents();
            Check(panel.Roster.Items.Count == 3 && panel.History.Items.Count == 1 &&
                panel.Skills.Text.Contains("安妮"),"pregame cards, local encounters and offline champion basics");
            if (Environment.GetEnvironmentVariable("LEAGUE_TEST_IMAGES")!=null)
            {
                panel.ClientSize=new Size(1580,935);
                var previewRows=live.ToList();
                previewRows[1]=live[1] with {Data=me with { Name="我方中单" }};
                previewRows[3]=live[3] with {Data=top with { Name="对方上单",Id="top" }};
                panel.Present(previewRows,mixed,[annie],"测试服 · 样例",1,"player");
                panel.Skills.Text=guide;
                Application.DoEvents();
                DevelopmentChecks.Capture(panel,"pregame");
            }
            long opened = 0;
            bool cycled = false;
            panel.OpenGame += game => opened = game;
            panel.ChangeLayout += edit => cycled = !edit;
            panel.ReviewGame.PerformClick();
            panel.CycleLayout.PerformClick();
            Check(opened == 9 && cycled,"history opens the selected local game and toolbar switches layouts");
            panel.Present([],ArchiveData.Empty,[],null);
            Check(panel.Roster.Items.Count == 0 && panel.History.Items.Count == 0 && !panel.ReviewGame.Enabled,
                "empty roster clears previous encounter actions");
        }
        plans[0].Parts[0] = plans[0].Parts[0] with { Details = false };
        var custom = OverlayData.Group(live,plans[0]);
        Check(custom[0][1].Subtext.Length == 0 && custom[1][1].Subtext.Length > 0,
            "module content switches remain independent");
        var preview = OverlayData.Group(OverlayData.Sample(),plans[2]);
        Check(preview.Skip(2).All(g => g.Count == 0) && preview[1].Skip(1).All(r => r.Text.Contains("%") &&
            r.Text.Contains("钻石")), "compact preset preview uses the live compact row format");
        var persisted = JsonConvert.DeserializeObject<Layout>(JsonConvert.SerializeObject(
            new Layout(Plans:[compare,plans[1],plans[2]])))!;
        var restored = OverlayPlan.Resolve(persisted,small);
        Check(restored[0].Mode == OverlayMode.Matchup && !restored[0].Parts[0].Details &&
            restored[0].Parts[1].Details && small.Contains(restored[0].Parts[1].Rect),
            "mode, per-module content and monitor adaptation survive profile reload");
        foe.HeroIcons.Dispose();
        info.HeroIcons.Dispose();
    }

    private static List<BattleRow> ComparisonRows()
    {
        List<BattleRow> rows = [];
        string[] lanes = ["上路","打野","中路","下路","辅助"];
        (int Id,string Name)[] choices = [(58,"雷克顿"),(64,"李青"),(1,"安妮"),(222,"金克丝"),(117,"璐璐"),
            (10,"凯尔"),(254,"蔚"),(99,"拉克丝"),(51,"凯特琳"),(89,"蕾欧娜")];
        for (int i = 0;i<10;i++)
        {
            int pos = i%5;
            if (pos == 0) rows.Add(new(i==0 ? "我方" : "对方",Color.White,true,null));
            bool ally = i < 5;
            var (hero,name) = choices[i];
            var player = new PlayerMatchInfo { Player = new() { GameName = (ally ? "蓝方" : "红方")+lanes[pos],
                Puuid = "example"+i,SoloRank="钻石 II",TopMasteries=[new() { ChampionId=hero,ChampionPoints=44000+i*4231 }] } };
            for (int j=0;j<12;j++)
            {
                int id = j < 7 ? hero : 103;
                bool shared = j < 2 && pos == 2;
                player.Samples.Add(new Game
                {
                    Id = shared ? 90+j : 1000+i*20+j, ChampionId = id, Hero = j < 7 ? name : "阿狸",
                    Role = j==10 ? "辅助" : lanes[pos], Queue=j==11 ? 440 : 420, Seconds=1800,
                    At = new DateTime(2026,12,18).AddDays(-j), GoldDiffAt15=ally ? 420 : 120,
                    Participation=ally ? .58 : .69, GoldMin=ally ? 410 : 388, Objectives=ally ? 260 : 490,
                    DamageShare=ally ? .29 : .19, Kills = ally ? 7 : 4, Deaths=ally ? 4 : 2, Assists=5,
                    Win = shared ? ally : (i+j)%3!=1,
                    Peers = shared ? [new Peer(ally ? "example7" : "example2","对位","英雄",false,null)] : []
                });
            }
            var data = OverlayData.Describe(player,hero,ArchiveData.Empty,"example2",name,lanes[pos],420);
            rows.Add(new(name,Color.White,false,null,data));
            player.HeroIcons.Dispose();
        }
        return rows;
    }

    private static void CheckComparison()
    {
        var rows = ComparisonRows();
        var duel = OverlayComparison.Read(rows);
        Check(duel.Mine?.Radar is { Count:10 } left && duel.Rival?.Radar is { Count:10 } right &&
            left.Axes[0].Score == 71 && right.Axes[0].Score == 56 && duel.History.Contains("2胜0负"),
            "对位六维按同一模式和本局分路取样，历史交手以我方为准去重");
        Check(duel.Mine!.Pool.Contains("安妮 7") && duel.Rival!.Pool.Contains("拉克丝 7") &&
            duel.Mine.Form.Contains("胜") && duel.Phases.All(p => p.Contains("后期")),
            "对位对照列出常用英雄样本、近况及双方阵容强势期");
        var partial = OverlayComparison.Read([..rows,rows[9]]);
        Check(partial.Rival == null && !partial.History.Contains("2胜"),"分路冲突时不展示错误的对手或交手记录");
        var board = new OverlayBoardStyle("second",new Rectangle(-850,510,1400,900),14,28,90);
        var area = new Rectangle(0,0,1024,680);
        var fitted = board.Fit(area,new Size(800,600));
        Check(area.Contains(fitted.Bounds) && fitted.Alpha >= 50 && fitted.FontSize <= 16 && fitted.Split <= 70 &&
            board.Bounds.X == -850, "副屏断开后约束窗口、透明度、字号及分隔条且保留原始布局");
        using var pane = new OverlayBoard(true,null,Screen.PrimaryScreen!);
        pane.StartPosition = FormStartPosition.Manual;
        pane.Location = new Point(-32000,-32000);
        pane.ClientSize = new Size(1660,970);
        pane.Show();
        pane.Present(rows);
        pane.Alpha.Value=82;
        pane.TextSize.Value=11;
        Application.DoEvents();
        OverlayBoardStyle? changed=null;
        pane.SaveRequested += value => changed=value;
        pane.Save.PerformClick();
        var saved = JsonConvert.DeserializeObject<Layout>(JsonConvert.SerializeObject(new Layout(Board:changed)))!;
        Check(saved.Board is { Alpha:82, FontSize:11 } && Math.Abs(pane.Opacity-.82)<.01 &&
            pane.Columns.Panel1.Controls.Count>0 && pane.Columns.Panel2.Controls.Count>0,
            "独立面板调整不透明度及字体并保存到档案布局");
        DevelopmentChecks.Capture(pane,"overlay-radar");
        pane.Present([]);
        Check(pane.Columns.Panel1.AccessibleDescription?.Contains("待确认")==true,"离开对局后清除旧雷达");
    }

    private static void CheckCards()
    {
        using var host=new FormMain();
        using var frame=new Form { StartPosition=FormStartPosition.Manual,Location=new(-32000,-32000),
            FormBorderStyle=FormBorderStyle.None,ShowInTaskbar=false,ClientSize=new(1850,890),
            BackColor=Studio.Background(true) };
        var matrix=new TableLayoutPanel { Dock=DockStyle.Fill,ColumnCount=5,RowCount=2 };
        frame.Controls.Add(matrix);
        for (int i=0;i<5;i++) matrix.ColumnStyles.Add(new(SizeType.Percent,20));
        for (int i=0;i<2;i++) matrix.RowStyles.Add(new(SizeType.Percent,50));
        int index=0;
        foreach (var p in ComparisonRows().Select(row=>row.Data).OfType<OverlayData>())
        {
            var info=new PlayerMatchInfo { Player=new() { GameName=p.Name,ChampionId=p.HeroId,ChampionName=p.Hero,
                Puuid=p.Id },Samples=p.RecentGames };
            var results=p.RecentGames.Select(g=>new ListViewItem(["",g.Mode,$"{g.Kills}/{g.Deaths}/{g.Assists}",g.At.ToString("yyyy-MM-dd")])
                { ForeColor=g.Win ? Color.Green : Color.Red }).ToList();
            var card=new Controls.PlayerCardControl { Ally=index<5,Lane=p.Lane,Dock=DockStyle.Fill,Margin=new Padding(5) };
            card.SetPlayerInfo(p.Name,"钻石 II","铂金 IV",null,"公开",results,Color.White,championId:p.HeroId,puuid:p.Id);
            card.SetTopMasteries([]);
            host.BindBadge(card,info);
            card.ApplyCardTheme(true);
            matrix.Controls.Add(card,index%5,index/5);
            index++;
            info.HeroIcons.Dispose();
        }
        frame.Show();
        Application.DoEvents();
        var cards=matrix.Controls.OfType<Controls.PlayerCardControl>().ToList();
        Check(cards.Count == 10 && cards.All(c => c.AccessibleName?.Contains(c.Lane)==true &&
            c.AccessibleName.Contains(c.InsightInfo!.Player.ChampionName) && c.Badge!.Bottom<c.ListViewControl.Top),
            "十人卡同时显示分路、本局英雄及独立近期表现区");
        DevelopmentChecks.Capture(frame,"overlay-team");
        frame.ClientSize=new(1320,740);
        Application.DoEvents();
        Check(cards.All(c=>c.ListViewControl.Height>0 && c.Badge!.Width<c.Width && c.ListViewControl.Bottom<=c.Height),
            "窄窗口仍保留近期对局入口");
    }
}
