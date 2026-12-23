using League.Insights;

namespace League.Tests;

internal static class SocialLabChecks
{
    private static void Check(bool value,string name)
    {
        if (!value) throw new InvalidOperationException(name);
        Console.WriteLine("PASS " + name);
    }

    internal static void Run()
    {
        var note = new Note("one","旧昵称","","私密内容","练习搭档",true);
        string reminder = SocialLab.Reminder(note,2);
        Check(reminder.Contains("提醒") && !reminder.Contains("私密内容") && SocialLab.Reminder(note,0) == "" &&
            SocialLab.Reminder(note with { Remind=false },2) == "" && SocialLab.Reminder(null,2) == "",
            "指定重遇只提示已确认的历史身份，不显示私人备注");
        var partner = new Peer("one","旧昵称","卡莎",true,true);
        Peer Ally(string id) => new(id,"同名","安妮",true,false);
        var duo = new Game { Id = 10, At = new DateTime(2026,4,3), OwnerId = "self", Hero = "蕾欧娜",
            Queue = 420, Win = true, Peers = [partner,Ally("two"),Ally("three"),Ally("four")] };
        var again = duo with { Id=11,At=duo.At.AddMinutes(30),Win=false };
        var renamed = duo with { Id=12,At=duo.At.AddDays(1),Peers=[partner with { Name="新昵称" }] };
        var solo = duo with { Id=13,Peers=[Ally("two"),Ally("three"),Ally("four"),Ally("five"),
            partner with { Ally=false,Party=null },new("HIDDEN_1","隐名","英雄",false,null)] };
        var partial = duo with { Id=14,Peers=[Ally("two")] };
        var unknown = duo with { Id=15,Peers=[Ally("two"),Ally("three"),Ally("four"),Ally("five") with { Party=null }] };
        var conflict = duo with { Id=16,Peers=[partner,Ally("two") with { Party=true }] };
        var aram = duo with { Id=17,Queue=450,Peers=[Ally("three")] };
        var archive = ArchiveData.Empty with { Games=[again,duo,duo,solo,partial,unknown,conflict,renamed,aram],
            Notes = new() { [note.Id] = note } };
        var report = SocialLab.Analyze(archive);
        Check(report.Solo.SingleOrDefault()?.Id == 13 && report.Duo.Count == 3 && report.Unknown == 3,
            "单双排覆盖仅含有效完整单排或唯一确认双排，排除缺失、矛盾及其他模式");
        var first = report.People.First();
        Check(first.Note.Name == "新昵称" && first.Note.Group == "练习搭档" && first.Duos.Count == 3 &&
            first.Dates.Length == 2 && first.Pairs.Single().Contains("蕾欧娜") && first.Pairs.Single().Contains("卡莎"),
            "确认搭档排行聚合共同日期、双排英雄组合及同账号昵称");
        Check(first.Names.SequenceEqual(["新昵称","旧昵称"]) && first.Allies == 4 && first.Enemies == 1 &&
            report.People.Count(p => p.Note.Name == "同名") == 4 && report.People.All(p => p.Note.Id != "HIDDEN_1"),
            "改名按身份追踪，敌友按场次统计，排除隐名且不合并同名");
        Chemistry(duo,partner);
        using (var window = new SocialLabWindow(false,new Rectangle(0,0,1200,800),"档案 A"))
        {
            window.StartPosition = FormStartPosition.Manual;
            window.Location = new Point(-32000,-32000);
            window.Show();
            window.Present(archive);
            window.Query.Text = "旧昵称";
            Application.DoEvents();
            Check(window.Contacts.Items.Count == 1 && window.Sidebar.Text.Contains("2026-04-03") &&
                window.Sidebar.Text.Contains("新昵称") && window.Sidebar.Text.Contains("卡莎"),
                "通过曾用名定位人物侧栏的共同日期与双排组合");
            DevelopmentChecks.Capture(window,"social");
            Note? result = null;
            window.SaveRequested += n => result = n;
            window.Group.Text = " 新分组 ";
            window.Remind.Checked = false;
            window.Save.PerformClick();
            Check(result is { Id:"one",Group:"新分组",Remind:false,Text:"私密内容" },"侧栏修改分组和提醒时保留原私人备注");
            window.Present(ArchiveData.Empty);
            Check(window.Contacts.Items.Count == 0 && !window.Sidebar.Text.Contains("私密内容") && !window.Save.Enabled,
                "空档案不残留上一次选择的私人内容");
            var many = Enumerable.Range(0,2000).Select(i => new Note(i+"test","玩家"+i,"","")).ToDictionary(n => n.Id);
            window.Query.Text = "";
            window.Present(archive with { Notes=many });
            Check(window.Contacts.VirtualMode && window.Contacts.Items.Count == 2005 &&
                window.Contacts.Items[2004].Text.StartsWith("玩家"),"大量人物按可见位置加载，末行仍可访问");
        }
        var dir = Directory.CreateTempSubdirectory("league-groups-");
        try
        {
            var db = new Archive(dir.FullName);
            var p = new Profile("server/a","A");
            db.Write(p,note:note with { Text="" });
            Check(db.Load(p.Key).Notes["one"] is { Group:"练习搭档",Remind:true } &&
                !db.Load("server/b").Notes.ContainsKey("one"), "只设置分组和重遇提醒也按账号独立保存");
            db.Write(p,note:note with { Text="",Group="",Remind=false });
            Check(db.Load(p.Key).Notes.Count == 0,"清除全部标记后删除空备注");
        }
        finally { dir.Delete(true); }
    }

    private static void Chemistry(Game source,Peer partner)
    {
        partner = partner with { ChampionId=145,Role="下路" };
        var start = source with { Role="辅助",ChampionId=89,Peers=[partner],Deaths=1 };
        var rows = Enumerable.Range(0,10).Select(i => start with { Id=100+i,At=start.At.AddDays(i),
            Kills=i<5 ? 1:3,Win=i>=4 }).ToArray();
        SocialLab.Report Analyze(IEnumerable<Game> games) => SocialLab.Analyze(ArchiveData.Empty with { Games=games.ToList() });
        SocialLab.Person Contact(IEnumerable<Game> games) => Analyze(games).People.Single(p => p.Note.Id==partner.Id);
        var report = Analyze(rows.Reverse().Append(rows[0]));
        var person = report.People.Single();
        var study = SocialLab.Chemistry.Measure(person,report.Through);
        Check(study.Total.Count == 10 && study.Total.Wins == 6,"长期默契按对局编号去重且胜负按本人");
        Check(study.Recent.Games.Select(g=>g.Id).SequenceEqual([109L,108L,107L,106L,105L]),"近期双排按时间倒排最近五场");
        Check(study.Prior.Count == 5 && study.Prior.Wins == 1 && !study.Recent.Games.Intersect(study.Prior.Games).Any(),
            "默契前五场与最近五场不重叠");
        Check(study.Recent.Change(study.Prior).Contains("+80") && study.Recent.Kda-study.Prior.Kda == 2,
            "默契变化区分胜率百分点与个人 KDA");
        var shortStudy = SocialLab.Chemistry.Measure(Contact(rows.Skip(1)),report.Through);
        Check(shortStudy.Recent.Change(shortStudy.Prior).Contains("满 5 场"),"九场双排不足两组时不输出趋势");
        Check(person.Suggestions.Single() is { Wins:6,Days:10 },"跨日确认双排过半胜率推荐组合");
        Check(Contact(rows.TakeLast(4)).Suggestions.Length == 0,"四场全胜不推荐");
        Check(Contact(rows.TakeLast(5)).Suggestions.Length == 1,"跨日五场达到推荐门槛");
        Check(Contact(rows.Select(g=>g with { At=start.At })).Suggestions.Length == 0,"同一天集中游戏不推荐");
        Check(Contact(rows.Select(g=>g with { Win=g.Id>=105 })).Suggestions.Length == 0,"半数获胜不标为优势组合");
        Check(Contact(rows.Select(g=>g with { ChampionId=0 })).Suggestions.Length == 0,"只有英雄文本不能构建推荐");
        Check(Contact(rows.Select(g=>g with { Peers=[partner with { Role="未知" }] })).Suggestions.Length == 0,
            "搭档位置未知不推荐");
        Check(Contact(rows.Select(g=>g with { Role="下路" })).Suggestions.Length == 0,"分路冲突不推荐组合");
        Check(Contact(rows.TakeLast(5).Select((g,i)=>i==0 ? g with { Role="中路" } : g)).Suggestions.Length == 0,
            "不同位置无法累积同一搭配门槛");
        Check(Contact(rows.Select(g=>g with { Peers=[partner with { Party=null }] })).Duos.Count == 0,
            "高频同队不构成确认双排");
        Check(Contact(rows.Select(g=>g with { Queue=440 })).Suggestions.Length == 0,"其他模式不参与双排推荐");
        Check(Analyze([start with { Peers=[partner,partner with { Party=false }] }]).Unknown == 1,
            "同身份矛盾组队证据按未知处理");
        Check(Analyze([start with { Peers=[partner,partner with { Id="HIDDEN_3" }] }]).Unknown == 1,
            "隐藏身份冲突不推测唯一搭档");
        Check(Analyze([start with { Peers=[partner with { Ally=false }] }]).Unknown == 1,
            "敌方组队字段异常不作为搭档");
        var dated = new[] { 0,29,30,59,60 }.Select(d=>start with { Id=500+d,At=start.At.AddDays(-d) });
        var calendar = SocialLab.Chemistry.Measure(Contact(dated),start.At);
        Check(calendar.LastMonth == 2 && calendar.PreviousMonth == 2,"两组近三十天按档案日期分界，不重复计算边界日");
        var mixed = ArchiveData.Empty with { Games=[..rows,start with { OwnerId="other",Id=50 }] };
        Check(SocialLab.Analyze(mixed).People.Count == 0 && SocialLab.Analyze(mixed,new("local/self","甲")).Duo.Count == 10,
            "混合档案无目标账号不合并，已选档案排除异主记录");
        var extra = start with { Id=76,Peers=[partner with { Ally=false,Party=null }] };
        var solo = start with { Peers=Enumerable.Range(1,4).Select(i=>partner with { Id="p"+i,Party=false }).ToList() };
        var data = ArchiveData.Empty with { Games=[..rows,extra,
            ..Enumerable.Range(0,5).Select(i=>solo with { Id=200+i,Win=false }),solo with { Id=400,Role="上路" }] };
        using var window = new SocialLabWindow(true,new Rectangle(0,0,1152,750),"本地验证") {
            StartPosition=FormStartPosition.Manual,Location=new Point(-32000,-32000) };
        window.Show();
        window.Present(data);
        Application.DoEvents();
        Check(window.Sidebar.Text.Contains("双排默契") && window.Sidebar.Text.Contains("同英雄同分路单排（5 场）"),
            "侧栏推荐的单排对照排除分路不符对局");
        Check(window.History.Items.Count == 11 && window.Scope.Items.Count == 3,"人物相遇历史可筛选双排和推荐组合");
        window.Scope.SelectedIndex = 2;
        Check(window.History.Items.Count == 10 && window.History.Items[0].Tag is Game { Id:109 },
            "组合筛选只保留十场可复盘双排记录");
        window.Present(ArchiveData.Empty);
        Check(window.History.Items.Count == 0 && !window.Scope.Enabled && !window.Sidebar.Text.Contains("卡莎"),
            "切换空档案清除组合、可复盘证据及选中状态");
    }
}
