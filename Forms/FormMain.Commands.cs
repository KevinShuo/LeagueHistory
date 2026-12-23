using League.Controls;
using League.Insights;

namespace League;

public partial class FormMain
{
    private Button? _searchButton;
    private static readonly string[] Shortcuts=["K","J","G","F","P"];
    private string Shortcut => Shortcuts.Contains(_appConfig.SearchShortcut) ? _appConfig.SearchShortcut : "K";

    private sealed class WorkspaceKeys(FormMain owner) : IMessageFilter
    {
        public bool PreFilterMessage(ref Message msg)
        {
            if (msg.Msg!=0x100 || ActiveForm!=owner || ModifierKeys!=Keys.Control ||
                msg.WParam.ToInt32()!=owner.Shortcut[0]) return false;
            if ((msg.LParam.ToInt64() & (1L<<30))==0) owner.BeginInvoke(owner.PaletteSearch);
            return true;
        }
    }

    private void RegisterSearch()
    {
        var keys=new WorkspaceKeys(this);
        Application.AddMessageFilter(keys);
        Disposed+=(_,_)=>Application.RemoveMessageFilter(keys);
    }

    internal void OpenLab(string kind,int hero=0)
    {
        if (_dashboard?.SelectedProfile is not { } p || _archive is not { } db)
        {
            Notice.Show(this,"请先在数据中心选择本地账号，或连接客户端。");
            return;
        }
        var data=_dashboard.Selection;
        try
        {
            switch(kind)
            {
                case "ability":
                    using (var window=new AbilityDesk(this,db,p,data))
                    {
                        void CloseOld() { if(_dashboard.SelectedProfile?.Key!=p.Key) window.Close(); }
                        _dashboard.SelectionChanged+=CloseOld;
                        try { window.ShowDialog(this); }
                        finally { _dashboard.SelectionChanged-=CloseOld; }
                    }
                    break;
                case "hero": HeroLab.Show(this,db,p,data,hero); break;
                case "coach": Training.Show(this,db,p,data); break;
                case "tasks": Review.ShowTasks(this,db,p,data.Games); break;
                case "social":
                    var updated=SocialLab.Show(this,db,p,data);
                    if (_dashboard.SelectedProfile?.Key==p.Key && !ReferenceEquals(data.Notes,updated.Notes))
                        _dashboard.Receive(p,_dashboard.Selection with { Notes=updated.Notes });
                    break;
            }
            RefreshHome();
        }
        catch(Exception ex)
        {
            Infrastructure.AppEvents.Failed("workspace.lab",ex);
            Notice.Show(this,"暂时无法打开，请检查档案或查看运行诊断。");
        }
    }

    private sealed record Target(string Name,Action Execute)
    {
        public override string ToString()=>Name;
    }

    private void PaletteSearch()
    {
        if (IsDisposed) return;
        using var dialog=Review.Dialog("搜索与快捷操作",NightMode);
        ThemeDrawing.Caption(dialog,NightMode);
        var box=new TextBox {Dock=DockStyle.Top,PlaceholderText="组合搜索日期、英雄、分路和胜负，或输入「问 最近表现如何」",BackColor=Paper,ForeColor=Ink,
            Font=new Font(Font.FontFamily,13),MaxLength=100};
        var list=new ListBox {Dock=DockStyle.Fill,BorderStyle=BorderStyle.None,BackColor=Paper,ForeColor=Ink,IntegralHeight=false,
            Font=new Font(Font.FontFamily,12),HorizontalScrollbar=true};
        var footer=new Label {Dock=DockStyle.Bottom,Height=Px(38),TextAlign=ContentAlignment.MiddleLeft,ForeColor=Muted};
        dialog.Controls.AddRange([list,new Panel {Dock=DockStyle.Top,Height=Px(12)},box,footer]);
        var p=_dashboard?.SelectedProfile;
        var data=_dashboard?.Selection ?? ArchiveData.Empty;
        Target[] actions=[
            new("窗口管理  ·  多屏、移动与层叠",WindowDesk),
            new("偏好迁移  ·  导入导出设置",TransferPreferences),
            ..Tools().Select(w=>new Target("切换窗口   /   "+w.Text,()=>RaiseWindow(w))),
            new("能力分析  ·  弱项、曲线、训练日报和周报",()=>OpenLab("ability")),
            new("英雄生涯  ·  出装、克制与成长",()=>OpenLab("hero")),
            new("私人教练  ·  训练日历与目标",()=>OpenLab("coach")),
            new("教练记忆  ·  基线与阶段对照",()=>{Route("assistant");_assistant?.ShowMemories();}),
            new("社交分析  ·  关系图与重遇提醒",()=>OpenLab("social")),
            new("复盘任务  ·  笔记与收藏",()=>OpenLab("tasks")),
            new("离线选人模拟器  ·  阵容与禁用",ShowDraftSimulator),
            new("实战助手  ·  布局与预览",ShowBattleIntel),
            new("档案管理  ·  备份、迁移、合并、导出与缓存",StorageTools),
            new("个性化  ·  首页排序、背景与快捷键",CustomizeHome),
            new("运行诊断  ·  重连与恢复",Diagnostics),
            new("版本更新记录",ReleaseNotes),
            .._routes.Select(x=>new Target(x.Value.Text,()=>Route(x.Key)))];
        var heroes=data.Games.Where(g=>g.ChampionId>0).DistinctBy(g=>g.ChampionId)
            .Select(g=>(g.ChampionId,Label:Globals.resLoading.GetChampionById(g.ChampionId)?.Name ?? g.Hero,g.Hero)).ToArray();
        var players=new Lazy<Dictionary<string,string>>(()=>data.Games.SelectMany(g=>g.Peers)
            .Where(x=>Game.Known(x.Id) && !string.IsNullOrEmpty(x.Name)).DistinctBy(x=>x.Id).ToDictionary(x=>x.Id,x=>x.Name));
        IEnumerable<Target> Results(string term)
        {
            var words=term.Split(' ',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries);
            bool Hit(string s)=>words.All(word=>s.Contains(word,StringComparison.OrdinalIgnoreCase));
            foreach(var item in actions.Where(a=>Hit(a.Name))) yield return item;
            if (term.Length==0 || p==null) yield break;
            foreach(var h in heroes.Where(h=>Hit(h.Label) || Hit(h.Hero)).Take(15))
                yield return new("英雄   /   "+h.Label,()=>OpenLab("hero",h.ChampionId));
            foreach(var player in players.Value.Where(x=>Hit(x.Value)).Take(20))
                yield return new("玩家   /   "+player.Value,()=>{ Route("people"); _dashboard?.FindPlayer(player.Value); });
            if(term.StartsWith("问 ") && term.Length>2)
                yield return new("战绩助手   /   "+term[2..],()=>{Route("assistant");_assistant?.AskLocal(term[2..]);});
            foreach(var g in data.Games)
            {
                string line=$"{g.At:yyyy-MM-dd HH:mm}    {g.Hero}   {g.Mode}   {g.Role}   {(g.Win?"胜利":"失败")}   #{g.Id}";
                if (Hit(line)) yield return new("复盘   /   "+line,()=>Review.Show(this,g,data.Games,Live(p),_archive,p));
            }
        }
        void Search()
        {
            list.DataSource=Results(box.Text.Trim()).Take(70).ToList();
            footer.Text=list.Items.Count==0 ? "没有匹配项，试试更短的关键词。" : "↑ ↓ 选择      Enter 打开      Esc 关闭      最多显示 70 项";
        }
        void Changed() { if (_dashboard?.SelectedProfile?.Key!=p?.Key) dialog.Close(); }
        box.TextChanged+=(_,_)=>Search();
        dialog.KeyPreview=true;
        dialog.KeyDown+=(_,e)=>
        {
            if (e.KeyCode==Keys.Escape) dialog.Close();
            else if (e.KeyCode==Keys.Enter && list.SelectedItem!=null) dialog.DialogResult=DialogResult.OK;
            else if (e.KeyCode is Keys.Up or Keys.Down && list.Items.Count>0)
                list.SelectedIndex=Math.Clamp(list.SelectedIndex+(e.KeyCode==Keys.Up ? -1 : 1),0,list.Items.Count-1);
            else return;
            e.SuppressKeyPress=true;
        };
        list.DoubleClick+=(_,_)=>dialog.DialogResult=DialogResult.OK;
        dialog.Shown+=(_,_)=>box.Focus();
        Search();
        if (_dashboard!=null) _dashboard.SelectionChanged+=Changed;
        try
        {
            if (dialog.ShowDialog(this)==DialogResult.OK && p?.Key==_dashboard?.SelectedProfile?.Key &&
                list.SelectedItem is Target chosen) chosen.Execute();
        }
        finally { if (_dashboard!=null) _dashboard.SelectionChanged-=Changed; }
    }

    private void ReleaseNotes() => Notice.Show(this,
        "7.0  个人分析与训练 · Windows x64 候选版\n6.9  首页分栏、浏览位置与窗口停靠\n"+
        "6.7–6.8  英雄研究与组队分析\n6.6  教练记忆与多局追问\n6.4–6.5  关键事件与能力变化\n"+
        "6.2–6.3  选人推演和实战威胁\n6.1  增量归档与页面复用\n"+
        "6.0  安装、便携偏好与迁移校验\n5.9  首页指标、窗口管理与主题\n5.8  自动训练建议与日报周报\n"+
        "5.7  战绩助手对话记录与预算\n5.6  八项能力分析\n5.5  地图复盘与同英雄对照\n"+
        "5.4  对位雷达与副屏\n5.3  英雄池与历史回测\n5.1–5.2  分段加载与内存趋势\n"+
        "5.0  档案迁移、去重、隐私导出和缓存管理\n4.9  首页自定义与搜索\n4.8  连续追问、证据与本地模型\n"+
        "4.7  关系与组队统计\n4.6  多目标训练日历\n4.5  英雄生涯\n4.4  复盘工作台\n"+
        "4.3  实战助手\n4.2  阵容模拟\n4.1  分页、增量同步与运行诊断\n4.0  战绩助手与复盘中心","版本更新记录");
}
