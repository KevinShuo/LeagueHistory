using League.Controls;
using League.Insights;

namespace League;

public partial class FormMain
{
    internal void StorageTools()
    {
        if (_archive == null || _dashboard == null) return;
        var db=_archive;
        var selected=_dashboard.SelectedProfile;
        using var dialog=Review.Dialog("档案管理与迁移",NightMode);
        ThemeDrawing.Caption(dialog,NightMode);
        var header=new Label { Dock=DockStyle.Top,Height=Px(70),AutoEllipsis=true };
        var actions=new FlowLayoutPanel { Dock=DockStyle.Top,AutoSize=true };
        var list=new ListView { Dock=DockStyle.Fill,View=View.Details,FullRowSelect=true,MultiSelect=false,
            BackColor=Studio.Sheet(NightMode),ForeColor=Ink,BorderStyle=BorderStyle.None };
        foreach (var (title,size) in new[]{("开局时间",148),("模式",136),("英雄",140),("分路",80),("战果",75),("K / D / A",112)})
            list.Columns.Add(title,Px(size));
        var hint=new Label { Dock=DockStyle.Bottom,Height=Px(46),TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true };
        dialog.Controls.AddRange([list,hint,actions,header]);
        var prev=Review.ActionButton(actions,"上一页");
        var next=Review.ActionButton(actions,"下一页");
        int offset=0;
        bool working=false;
        bool Current() => !dialog.IsDisposed && selected?.Key==_dashboard.SelectedProfile?.Key;
        void ProfileChanged()
        {
            if (Current()) return;
            list.Items.Clear();
            header.Text="账号已变更，请重新打开。";
            actions.Enabled=false;
            if (!working) dialog.Close();
        }
        async Task Run(Func<Task> task)
        {
            if (working || !Current()) return;
            working=true;
            actions.Enabled=false;
            hint.Text="处理中…";
            try { await task(); }
            catch (Exception ex)
            {
                Infrastructure.AppEvents.Failed("archive.tools",ex);
                if (!dialog.IsDisposed) hint.Text="操作失败，请检查文件格式、磁盘空间和读写权限。";
            }
            finally
            {
                working=false;
                if (!dialog.IsDisposed)
                {
                    if (Current()) actions.Enabled=true;
                    else dialog.Close();
                }
            }
        }
        async Task Page(string message="")
        {
            var result=await Task.Run(()=>(
                Games:selected==null ? [] : db.Page(selected.Key,offset,51),
                Storage:db.StorageInfo(),Cache:IconFiles().Sum(f=>f.Length)));
            if(!Current()) return;
            header.Text=$"{selected?.Label ?? "未选择账号"}    ·    {result.Storage}    ·    图标文件 {result.Cache/1048576d:0.0} MB\r\n"+
                "完整备份含所有账号、备注、复盘、计划与偏好。统计导出仅含当前账号的个人表现。双击可复盘。";
            prev.Enabled=offset>0;
            next.Enabled=result.Games.Count>50;
            list.BeginUpdate();
            list.Items.Clear();
            foreach (var game in result.Games.Take(50))
                list.Items.Add(new ListViewItem(new[]{game.At.ToString("yyyy-MM-dd HH:mm"),game.Mode,game.Hero,game.Role,
                    game.Win?"胜":"负",$"{game.Kills} / {game.Deaths} / {game.Assists}"}){ Tag=game });
            list.EndUpdate();
            hint.Text=$"第 {offset/50+1} 页    ·    每页 50 场    {message}";
        }
        prev.Click+=async (_,_)=>await Run(async ()=>{offset=Math.Max(0,offset-50);await Page();});
        next.Click+=async (_,_)=>await Run(async ()=>{offset+=50;await Page();});
        list.DoubleClick+=(_,_)=>{
            if (!working && Current() && selected!=null && list.SelectedItems.Count==1 && list.SelectedItems[0].Tag is Game g)
                Review.Show(this,g,_dashboard.Selection.Games,Live(selected),db,selected);
        };
        foreach(var ext in new[]{"db","csv","json"})
        {
            var save=Review.ActionButton(actions,ext=="db"?"完整备份":"导出 "+ext.ToUpperInvariant());
            save.Enabled=ext=="db"||selected!=null;
            save.Click+=async (_,_)=>{
                using var picker=new SaveFileDialog { Filter=$"{ext} 文件|*.{ext}",FileName=$"League-{DateTime.Now:yyyyMMdd-HHmm}.{ext}" };
                if(picker.ShowDialog(dialog)!=DialogResult.OK) return;
                await Run(async ()=>{
                    await Task.Run(()=>{
                        if(ext=="db") db.ExportDatabase(picker.FileName);
                        else db.ExportStats(selected!.Key,picker.FileName,ext=="csv");
                    });
                    if(Current()) hint.Text=ext=="db"?"备份成功。完整恢复请按住 Shift 启动安全模式。":"已导出个人统计。";
                });
            };
        }
        Review.ActionButton(actions,"偏好迁移").Click+=(_,_)=>TransferPreferences();
        Review.ActionButton(actions,"合并档案").Click+=async (_,_)=>{
            using var picker=new OpenFileDialog {Filter="联盟视界完整备份|*.db"};
            if (picker.ShowDialog(dialog)!=DialogResult.OK || Notice.Show(dialog,
                "只合并可信备份。将添加所有账号中本机缺少的记录，冲突保留本机内容。不会导入同步进度。继续吗？",
                "合并本地档案",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes) return;
            await Run(async ()=>{
                var count=await Task.Run(()=>db.Merge(picker.FileName));
                if(!Current()) return;
                _dashboard.Switch(selected);
                if(_activeProfile is {} active)
                {
                    if(selected?.Key==active.Key) UpdateLive(active,_dashboard.Selection);
                    else
                    {
                        var snapshot=await Task.Run(()=>db.Load(active.Key));
                        if(ReferenceEquals(_activeProfile,active)) UpdateLive(active,snapshot);
                    }
                }
                offset=0;
                await Page($"已添加 {count} 条档案记录。可在数据中心切换账号。");
            });
        };
        Review.ActionButton(actions,"清理图标缓存").Click+=async (_,_)=>{
            if (Notice.Show(dialog,"清理本程序下载的英雄、装备、符文和技能图标？下次使用会重新加载。",
                "清理图标缓存",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes) return;
            await Run(async ()=>{
                Globals.resLoading.ClearIconMemory();
                await Task.Run(()=>{foreach (var icon in IconFiles()) icon.Delete();});
                await Page("缓存已清理。");
            });
        };
        dialog.Shown+=async (_,_)=>await Run(()=>Page());
        dialog.FormClosing+=(_,e)=>{ if (working && e.CloseReason==CloseReason.UserClosing) e.Cancel=true; };
        _dashboard.SelectionChanged+=ProfileChanged;
        try { dialog.ShowDialog(this); }
        finally { _dashboard.SelectionChanged-=ProfileChanged; }
    }

    private static IEnumerable<FileInfo> IconFiles()
    {
        var root=new DirectoryInfo(Path.Combine(Application.StartupPath,"Assets"));
        if (!root.Exists || root.Attributes.HasFlag(FileAttributes.ReparsePoint)) yield break;
        foreach(var name in new[]{"champion","item","spell","runes","augments"})
        {
            var directory=new DirectoryInfo(Path.Combine(root.FullName,name));
            if (!directory.Exists || directory.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
            foreach(var file in directory.EnumerateFiles())
                if (!file.Attributes.HasFlag(FileAttributes.ReparsePoint) &&
                    file.Extension.ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".webp") yield return file;
        }
    }
}
