using League.Controls;
using W=System.Windows;

namespace League.Insights;

internal sealed partial class AssistantView
{
    private void Calendar(object sender,W.RoutedEventArgs e)=>host.OpenLab("coach");

    private void Inspect(object sender,W.Input.MouseButtonEventArgs e)
    {
        if (sender is W.FrameworkElement {DataContext:InsightRow row}) InspectRows(row.Name,row.Ids);
    }

    private void InspectRows(string name,long[] source,IEnumerable<Game>? scope=null)
    {
        if(profile is not {} account)return;
        using var dialog=Review.Dialog($"统计依据  /  {name}  ·  {source.Length} 场",host.NightMode);
        ThemeDrawing.Caption(dialog,host.NightMode);
        var list=new ListBox { Dock=DockStyle.Fill,BackColor=dialog.BackColor,ForeColor=dialog.ForeColor,
            BorderStyle=BorderStyle.None,HorizontalScrollbar=true };
        var bar=new FlowLayoutPanel {Dock=DockStyle.Bottom,AutoSize=true};
        dialog.Controls.AddRange([list,bar]);

        var byId=(scope ?? report.Games).DistinctBy(g=>g.Id).ToDictionary(g=>g.Id);
        var matches=source.Where(byId.ContainsKey).Distinct().Select(id=>byId[id]).ToArray();
        foreach(var g in matches)
            list.Items.Add($"{g.At:yyyy.MM.dd HH:mm}     {HeroName(g)}  ·  {g.Role}     {(g.Win?"胜":"负")}     {g.Kills}/{g.Deaths}/{g.Assists}     {g.Mode}");
        void Open()
        {
            if (profile!=account) { dialog.Close(); return; }
            if (list.SelectedIndex>=0) Review.Show(host,matches[list.SelectedIndex],data.Games,host.Live(account),db,account,dialog);
        }
        if(list.Items.Count>0) list.SelectedIndex=0;
        Review.ActionButton(bar,"打开复盘").Click+=(_,_)=>Open();
        list.DoubleClick+=(_,_)=>Open();
        dialog.ShowDialog(host);
    }

    private bool Confirm(AnalysisSettings settings,CoachGroup group,bool ready)
    {
        using var dialog=Review.Dialog("发送前核对  /  仅本组汇总数据",host.NightMode);
        ThemeDrawing.Caption(dialog,host.NightMode);
        var title=new Label {Dock=DockStyle.Top,AutoSize=true,
            Text=settings.Endpoint+"\r\n"+(settings.Local ? "仅访问本机回环地址，不附带云端密钥。" :
            "将使用 DeepSeek 密钥，可能按量计费。下方为完整请求正文，不含授权头。")+"\r\n"};
        var body=new TextBox { Multiline=true,ReadOnly=true,Dock=DockStyle.Fill,ScrollBars=ScrollBars.Vertical,
            Text=settings.Preview(group),BackColor=Studio.Sheet(host.NightMode),ForeColor=dialog.ForeColor };
        var bar=new FlowLayoutPanel {Dock=DockStyle.Bottom,AutoSize=true};
        dialog.Controls.AddRange([body,title,bar]);
        var cancel=Review.ActionButton(bar,"取消");
        cancel.DialogResult=DialogResult.Cancel;
        dialog.CancelButton=cancel;
        if(ready) Review.ActionButton(bar,"确认发送").DialogResult=DialogResult.OK;
        else bar.Controls.Add(new Label {AutoSize=true,Text="当前仅预览。发送前请在翻译与 AI 设置中填写密钥。"});
        return dialog.ShowDialog(host)==DialogResult.OK;
    }

    private void Configure(object sender,W.RoutedEventArgs e)
    {
        var config=host.GetAppConfig();
        var options=config.Analysis is { Valid:true } saved ? saved : new AnalysisSettings();
        using var dialog=Review.Dialog("战绩助手  /  模型与用量",host.NightMode);
        ThemeDrawing.Caption(dialog,host.NightMode);
        var fields=new FlowLayoutPanel {Dock=DockStyle.Fill,FlowDirection=System.Windows.Forms.FlowDirection.TopDown,WrapContents=false,AutoScroll=true};
        dialog.Controls.Add(fields);
        Label Caption(string text)
        {
            var label=new Label { Text=text,AutoSize=true,Padding=new Padding(0,7,0,2),MaximumSize=new Size(520,0) };
            fields.Controls.Add(label);
            return label;
        }
        var savedModels=(config.SavedModels??[]).Where(o=>o is {Valid:true}).Take(8).ToArray();
        Caption("切换最近使用的配置");
        var choices=new ComboBox{DropDownStyle=ComboBoxStyle.DropDownList,Width=330};
        choices.Items.Add("当前模型");
        choices.Items.AddRange(savedModels.Select(m=>(m.Local?$"本机 {m.Port}":"DeepSeek")+"   /   "+m.Model).ToArray());
        choices.SelectedIndex=0;
        fields.Controls.Add(choices);
        var local=new CheckBox { Text="使用本机 OpenAI 兼容服务（127.0.0.1）",Checked=options.Local,AutoSize=true };
        fields.Controls.Add(local);
        Caption("模型名称  ·  按服务实际支持的名称填写");
        var model=new TextBox { Width=310,Text=options.Model,MaxLength=120 };
        fields.Controls.Add(model);
        NumericUpDown Number(string name,decimal value,bool port=false)
        {
            Caption(name);
            var box=new NumericUpDown { Minimum=port?1:0,Maximum=port?65535:100000,DecimalPlaces=port?0:4,Value=value,Width=190 };
            fields.Controls.Add(box);
            return box;
        }
        var port=Number("本机端口  ·  /v1/chat/completions",options.Port,true);
        port.Enabled=local.Checked;
        var input=Number("每百万输入 tokens 单价（元）",options.InputPrice);
        var output=Number("每百万输出 tokens 单价（元）",options.OutputPrice);
        local.CheckedChanged+=(_,_)=>{port.Enabled=local.Checked; input.Value=output.Value=0; model.Text=local.Checked?"":"deepseek-flash";};
        var budget=Number("战绩助手每档案累计估算上限（元，0 为不限）",options.Budget);
        choices.SelectedIndexChanged+=(_,_)=>
        {
            var m=choices.SelectedIndex>0?savedModels[choices.SelectedIndex-1]:options;
            local.Checked=m.Local; model.Text=m.Model; port.Value=m.Port;
            input.Value=m.InputPrice;output.Value=m.OutputPrice;
        };
        Caption("云端按已记录费用、请求字节与最多 512 输出 tokens 预估。启用上限需填两项单价。服务商实际账单可能不同，本机模型不受限。");
        try { if (profile!=null) Caption(db.Usage(profile.Key).ToString()); }
        catch(Exception ex) { Infrastructure.AppEvents.Failed("assistant.usage",ex); Caption("暂时无法读取用量。"); }
        var hint=Caption("");
        Review.ActionButton(fields,"保存设置").Click+=(_,_)=>
        {
            var next=new AnalysisSettings(local.Checked,model.Text.Trim(),(int)port.Value,input.Value,output.Value,budget.Value);
            if(!next.Valid){hint.Text="请检查模型名称，可使用字母、数字及 . _ : / -";return;}
            if(!next.Local && next.Budget>0 && (next.InputPrice==0||next.OutputPrice==0))
            {hint.Text="设置费用上限时请同时填写输入和输出单价。";return;}
            config.SavedModels=new[]{next,options}.Concat(savedModels).DistinctBy(m=>(m.Model,m.Port,m.Local)).Take(8).ToArray();
            config.Analysis=next;
            host.SaveAppConfig();
            dialog.Close();
        };
        dialog.ShowDialog(host);
    }
}
