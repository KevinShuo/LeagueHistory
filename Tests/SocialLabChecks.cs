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
}
