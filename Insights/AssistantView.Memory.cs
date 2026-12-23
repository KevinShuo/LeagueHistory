using League.Controls;
using W = System.Windows;

namespace League.Insights;

internal sealed partial class AssistantView
{
    private Form? memoriesWindow;

    private void SaveMemory(object sender,W.RoutedEventArgs e)
    {
        if (profile is not { } account || data.Partial || Proposal() is not { } plan) return;
        var memory = CoachMemory.Capture(account,report.Games,plan.Queue,plan.Role,plan.HeroId,plan.Stat,DateTime.Now);
        if (memory == null)
        {
            Feedback.Text = "请选同模式、同分路且至少 3 场已结束的有效样本。";
            return;
        }
        try
        {
            db.Remember(account,memory);
            Feedback.Text = $"已在本地记住 {memory.Matches.Length} 场。去「教练记忆」核对后续进步。";
        }
        catch (Exception ex)
        {
            Infrastructure.AppEvents.Failed("assistant.checkpoint",ex);
            Feedback.Text = "未能保存基线，请检查档案。";
        }
    }

    private void OpenMemories(object sender,W.RoutedEventArgs e) => ShowMemories();

    internal void ShowMemories()
    {
        if (profile is not { } account) { Status.Text = "请先选择本地档案。"; return; }
        try
        {
            using var dialog = Review.Dialog("教练记忆  ·  "+account.Label,host.NightMode);
            ThemeDrawing.Caption(dialog,host.NightMode);
            memoriesWindow = dialog;
            var hint = new Label { Dock=DockStyle.Top, AutoSize=true, MaximumSize=new Size(540,0), Padding=new Padding(0,0,0,10),
                Text="在私人教练选择指标，点「记住基线」。仅保存在本地档案与完整备份，模型不会收到这些记录。" };
            var list = new ListBox { Dock=DockStyle.Top,Height=160,HorizontalScrollbar=true,
                BackColor=Studio.Sheet(host.NightMode),ForeColor=dialog.ForeColor };
            var detail = new TextBox { Dock=DockStyle.Fill,Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical,
                BackColor=dialog.BackColor,ForeColor=dialog.ForeColor,BorderStyle=BorderStyle.None };
            var buttons = new FlowLayoutPanel { Dock=DockStyle.Bottom,AutoSize=true };
            dialog.Controls.AddRange([detail,list,hint,buttons]);
            var before = Review.ActionButton(buttons,"查看基线原局");
            var after = Review.ActionButton(buttons,"查看后续对局");
            var apply = Review.ActionButton(buttons,"用此条件追问");
            var remove = Review.ActionButton(buttons,"删除记忆");
            Game[] recent = [];
            long[]? inspect = null;
            CoachMemory? resume = null;
            void SelectMemory()
            {
                var m = list.SelectedItem as CoachMemory;
                before.Enabled = remove.Enabled = apply.Enabled = m != null;
                recent = m?.Since(account,data.Games,DateTime.Now) ?? [];
                after.Enabled = recent.Length > 0;
                detail.Text = m == null ? "没有保存的基线。至少有 3 场有效记录后可保存。" :
                    ("\n"+m.Describe(recent)+"\n\n按相同模式、分路和英雄范围比较。只纳入保存后开始且已经结束的对局。" +
                     (data.Partial ? "\n正在补齐历史，重新打开后查看完整结果。" : "")).ReplaceLineEndings();
            }
            void Reload()
            {
                list.DataSource = db.Memories(account.Key);
                SelectMemory();
            }
            list.SelectedIndexChanged += (_,_) => SelectMemory();
            Reload();
            before.Click += (_,_) => { inspect=(list.SelectedItem as CoachMemory)?.Matches; dialog.Close(); };
            after.Click += (_,_) => { inspect=recent.Select(g => g.Id).ToArray(); dialog.Close(); };
            apply.Click += (_,_) => { resume=list.SelectedItem as CoachMemory; dialog.Close(); };
            remove.Click += (_,_) =>
            {
                if (list.SelectedItem is not CoachMemory m || Notice.Show(dialog,
                    "从当前档案和每日快照删除这条基线？已导出的备份不会改变。","删除教练记忆",
                    MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes ||
                    profile!=account) return;
                try { db.Forget(account,m.Id); Reload(); }
                catch (Exception ex) { Infrastructure.AppEvents.Failed("assistant.forget",ex); detail.Text="删除失败，请检查档案。"; }
            };
            dialog.ShowDialog(host);
            memoriesWindow = null;
            if (profile != account) return;
            if (inspect != null)
            {
                var known = data.Games.Select(g => g.Id).ToHashSet();
                var found = inspect.Where(known.Contains).ToArray();
                if (found.Length == 0) Status.Text="当前档案中没有这些原局，请等待历史载入或补齐战绩。";
                else InspectRows($"教练记忆（已找到 {found.Length}/{inspect.Length}）",found,data.Games);
            }
            if (resume != null)
            {
                Question.Clear();
                Search(new(InsightTopic.训练计划,20,resume.Role,resume.Queue,resume.Hero));
                if (Metrics.Items.Contains(resume.Stat)) Metrics.SelectedItem=resume.Stat;
                Status.Text="已恢复基线的模式、分路与英雄范围。可继续提问或采纳新的七天训练计划。";
                Question.Focus();
            }
        }
        catch (Exception ex)
        {
            Infrastructure.AppEvents.Failed("assistant.memory",ex);
            Status.Text="无法读取教练记忆。";
        }
        finally { memoriesWindow = null; }
    }
}
