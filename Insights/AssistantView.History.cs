using League.Controls;
using W=System.Windows;

namespace League.Insights;

internal sealed partial class AssistantView
{
    private Conversation? conversation;
    private long[] references=[];

    private void Remember(string input,string answer)
    {
        var turns=(conversation?.Turns??[]).TakeLast(29).Append(new(input,query,answer[..Math.Min(answer.Length,4000)])).ToArray();
        conversation=new(conversation?.Id??Guid.NewGuid(),DateTime.Now,turns);
        Status.Text=$"本次对话 {turns.Length} 轮   ·   追问沿用筛选，最多保留 30 轮。点击「保存对话」才会写入本地档案。";
    }

    private void SetTool(ToolAnswer? answer)
    {
        references=answer?.Ids??[];
        ToolText.Text=answer?.Text==report.Detail?"":answer?.Text??"";
        Related.Visibility=references.Length==0?W.Visibility.Collapsed:W.Visibility.Visible;
        SourceGames.Content=$"查看关联的 {references.Length} 场";
    }

    private int toolVersion;
    private async Task<bool> RunTool(string input,InsightReport source,bool remember=false)
    {
        if(profile is not {} account)return false;
        int version=++toolVersion;
        try
        {
            ToolAnswer answer;
            if (AnalysisTools.NeedsTimeline(input))
            {
                ToolText.Text="正在读取本地时间线…";
                answer=await Task.Run(()=>AnalysisTools.Answer(db,account,source,input));
            }
            else answer=AnalysisTools.Answer(db,account,source,input);
            if (version!=toolVersion || profile!=account) return false;
            SetTool(answer);
        }
        catch(Exception ex)
        {
            Infrastructure.AppEvents.Failed("assistant.tool",ex);
            if (version!=toolVersion || profile!=account) return false;
            ToolText.Text="无法读取原始依据，保留本地汇总。";
        }
        if(remember) Remember(input,Detail.Text+"\n"+ToolText.Text);
        return true;
    }

    private void ShowEvidence(object sender,W.RoutedEventArgs e)=>InspectRows("关联对局",references);
    private void Abilities(object sender,W.RoutedEventArgs e)=>host.OpenLab("ability");
    private void NewConversation(object sender,W.RoutedEventArgs e)
    {
        conversation=null;
        Reset(sender,e);
        Scroll.ScrollToTop();
    }

    private void SaveConversation(object sender,W.RoutedEventArgs e)
    {
        if(profile==null || conversation==null){Status.Text="请先选择账号并提问。";return;}
        try
        {
            db.SaveConversation(profile,conversation);
            Status.Text="已保存问题与回答。会话只在当前档案和完整备份中留存。";
        }
        catch(Exception ex){Infrastructure.AppEvents.Failed("assistant.savechat",ex);Status.Text="对话保存失败。";}
    }

    private void History(object sender,W.RoutedEventArgs e)
    {
        if(profile is not {} account){Status.Text="请先选择档案。";return;}
        try
        {
            using var dialog=Review.Dialog("本地会话   /   "+account.Label,host.NightMode);
            ThemeDrawing.Caption(dialog,host.NightMode);
            var list=new ListBox{Dock=DockStyle.Top,Height=150,BackColor=dialog.BackColor,ForeColor=dialog.ForeColor};
            var text=new TextBox{Dock=DockStyle.Fill,ReadOnly=true,Multiline=true,ScrollBars=ScrollBars.Vertical,
                BackColor=Studio.Sheet(host.NightMode),ForeColor=dialog.ForeColor};
            var tools=new FlowLayoutPanel {Dock=DockStyle.Bottom,AutoSize=true};
            dialog.Controls.AddRange([text,list,tools]);
            void Reload()
            {
                list.DataSource=db.Conversations(account.Key);
                if(list.Items.Count==0) text.Text="没有已保存对话。回到战绩助手，可手动保存当前提问和回答。";
            }
            list.SelectedIndexChanged+=(_,_)=>
            {
                if(list.SelectedItem is Conversation saved)
                    text.Text=string.Join("\r\n\r\n",saved.Turns.Select(x=>$"问    {x.Question}\r\n{x.Answer}".ReplaceLineEndings()));
            };
            Reload();
            Review.ActionButton(tools,"继续并刷新数据").Click+=(_,_)=>
            {
                if(profile!=account || list.SelectedItem is not Conversation saved)return;
                conversation=saved;
                var last=saved.Turns.Last();
                Question.Text=last.Question;
                Search(last.Query);
                _ = RunTool(last.Question,report);
                Question.SelectAll();
                dialog.Close();
            };
            Review.ActionButton(tools,"删除所选会话").Click+=(_,_)=>
            {
                if(profile!=account || list.SelectedItem is not Conversation saved ||
                    Notice.Show(dialog,"删除这份已保存的本地对话？","会话记录",MessageBoxButtons.YesNo,
                        MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
                try
                {
                    db.DeleteConversation(account,saved.Id);
                    if(conversation?.Id==saved.Id) NewConversation(sender,e);
                    Reload();
                }
                catch(Exception ex){Infrastructure.AppEvents.Failed("assistant.delete",ex);text.Text="删除失败，请检查档案。";}
            };
            dialog.ShowDialog(host);
        }
        catch(Exception ex){Infrastructure.AppEvents.Failed("assistant.history",ex);Status.Text="会话读取失败。";}
    }
}
