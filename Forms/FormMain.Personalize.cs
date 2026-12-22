using League.Controls;
using League.Insights;

namespace League;

public partial class FormMain
{
    private static readonly string[] ModuleNames=["banner","metrics","recent"];
    internal static string[] ModulesFor(string? source)
    {
        var result=(source??"").Split(',').Where(s=>ModuleNames.Contains(s) ||
            s.StartsWith('-') && ModuleNames.Contains(s[1..])).DistinctBy(s=>s.TrimStart('-')).ToList();
        result.AddRange(ModuleNames.Except(result.Select(s=>s.TrimStart('-'))).ToArray());
        return result.All(s=>s.StartsWith('-')) ? ModuleNames : [..result];
    }

    internal static string ArtFile=>Path.Combine(Infrastructure.AppEvents.DirectoryPath,"home.jpg");
    internal void CustomizeHome()
    {
        using var form=Review.Dialog("个性化设置",NightMode);
        ThemeDrawing.Caption(form,NightMode);
        var heading=new Label {Dock=DockStyle.Top,Height=Px(55),Text="拖动调整首页顺序，取消勾选可隐藏模块。至少保留一项。"};
        var rows=new CheckedListBox {Dock=DockStyle.Fill,AllowDrop=true,BackColor=Paper,ForeColor=Ink,
            Font=new Font(Font.FontFamily,14),BorderStyle=BorderStyle.None,IntegralHeight=false,CheckOnClick=false};
        var tools=new FlowLayoutPanel {Dock=DockStyle.Bottom,AutoSize=true};
        var settings=new FlowLayoutPanel {Dock=DockStyle.Bottom,AutoSize=true,Padding=new Padding(0,10,0,10)};
        var status=new Label {Dock=DockStyle.Bottom,Height=Px(45),ForeColor=Muted};
        form.Controls.AddRange([rows,status,tools,settings,heading]);
        var modules=ModulesFor(_appConfig.HomeModules).Select(s=>s.TrimStart('-')).ToList();
        foreach(var key in ModulesFor(_appConfig.HomeModules))
            rows.Items.Add(key.TrimStart('-') switch {"banner"=>"账号与段位","metrics"=>"战绩概览",_=>"近期对局与本周目标"},!key.StartsWith('-'));
        void MoveModule(int source,int target)
        {
            if(source<0 || target<0 || target>=rows.Items.Count || source==target) return;
            var name=rows.Items[source];
            var show=rows.GetItemChecked(source);
            string key=modules[source];
            modules.RemoveAt(source);
            modules.Insert(target,key);
            rows.Items.RemoveAt(source);
            rows.Items.Insert(target,name);
            rows.SetItemChecked(target,show);
            rows.SelectedIndex=target;
        }
        Point start=default;
        int from=-1;
        rows.MouseDown+=(_,e)=>{start=e.Location; from=rows.IndexFromPoint(start);};
        rows.MouseMove+=(_,e)=>
        {
            if(e.Button==MouseButtons.Left && from>=0 && Math.Abs(start.Y-e.Y)>SystemInformation.DragSize.Height)
            {
                rows.DoDragDrop(rows,DragDropEffects.Move);
                from=-1;
            }
        };
        rows.DragEnter+=(_,e)=>e.Effect=from>=0 ? DragDropEffects.Move : DragDropEffects.None;
        rows.DragDrop+=(_,e)=>MoveModule(from,rows.IndexFromPoint(rows.PointToClient(new(e.X,e.Y))));
        Review.ActionButton(tools,"上移").Click+=(_,_)=>MoveModule(rows.SelectedIndex,rows.SelectedIndex-1);
        Review.ActionButton(tools,"下移").Click+=(_,_)=>MoveModule(rows.SelectedIndex,rows.SelectedIndex+1);
        ComboBox SelectOption(string label,string[] options,int selected)
        {
            settings.Controls.Add(new Label{Text=label,AutoSize=true,Padding=new Padding(0,5,0,0)});
            var box=new ComboBox { DropDownStyle=ComboBoxStyle.DropDownList,Width=Px(148) };
            box.Items.AddRange(options);
            box.SelectedIndex=selected;
            settings.Controls.Add(box);
            return box;
        }
        var shortcut=SelectOption("搜索",Shortcuts.Select(s=>"Ctrl+"+s).ToArray(),Array.IndexOf(Shortcuts,Shortcut));
        var scale=SelectOption("阅读尺寸",["保留当前","紧凑 90%","常规 100%","大屏 115%"],0);
        var cards=new CheckedListBox { Dock=DockStyle.Bottom,Height=Px(106),IntegralHeight=false,CheckOnClick=true,
            MultiColumn=true,ColumnWidth=Px(150),BackColor=Paper,ForeColor=Ink,BorderStyle=BorderStyle.None };
        var names=(_appConfig.HomeCards??[]).Where(HomeModel.Cards.Contains).Distinct().Take(4).ToArray();
        if(names.Length==0)names=HomeModel.Cards[..4];
        foreach(string name in HomeModel.Cards)cards.Items.Add(name,names.Contains(name));
        var label=new Label {Text="首页指标    ·    选择 1 至 4 项",Dock=DockStyle.Bottom,Height=Px(32)};
        form.Controls.Add(cards);form.Controls.Add(label);
        form.Controls.SetChildIndex(cards,1);form.Controls.SetChildIndex(label,1);
        byte[]? picture=null;
        bool local=_appConfig.LocalArtwork;
        void Describe()=>status.Text=local ? "使用自选背景，仅在本机保存副本。" : "随当前英雄自动更换背景。";
        Describe();
        Review.ActionButton(tools,"选择背景").Click+=(_,_)=>
        {
            using var picker=new OpenFileDialog { Filter="背景图片|*.jpg;*.jpeg;*.png" };
            if (picker.ShowDialog(form)!=DialogResult.OK) return;
            try
            {
                if(new FileInfo(picker.FileName).Length>12*1024*1024) throw new InvalidDataException();
                using var input=Image.FromFile(picker.FileName);
                if((long)input.Width*input.Height>30000000) throw new InvalidDataException();
                using var canvas=new Bitmap(1440,810);
                using var g=Graphics.FromImage(canvas);
                float ratio=Math.Max(1440f/input.Width,810f/input.Height);
                float w=input.Width*ratio,h=input.Height*ratio;
                g.DrawImage(input,(1440-w)/2,(810-h)/2,w,h);
                using var output=new MemoryStream();
                canvas.Save(output,System.Drawing.Imaging.ImageFormat.Jpeg);
                picture=output.ToArray(); local=true; Describe();
            }
            catch(Exception){status.Text="图片读取失败。请选择 12 MB 以内、不超过 3000 万像素的 JPG 或 PNG。";}
        };
        Review.ActionButton(tools,"自动背景").Click+=(_,_)=>{ picture=null; local=false; Describe(); };
        Review.ActionButton(tools,"保存").Click+=(_,_)=>
        {
            if(cards.CheckedItems.Count is <1 or >4){status.Text="请选择 1 至 4 项指标。";return;}
            if(rows.CheckedItems.Count==0){status.Text="至少保留一个首页模块。";return;}
            try
            {
                if(picture!=null)
                {
                    Directory.CreateDirectory(Infrastructure.AppEvents.DirectoryPath);
                    File.WriteAllBytes(ArtFile,picture);
                }
                _appConfig.HomeCards=cards.CheckedItems.Cast<string>().ToArray();
                _appConfig.LocalArtwork=local;
                _appConfig.HomeModules=string.Join(",",modules.Select((s,i)=>rows.GetItemChecked(i)?s:"-"+s));
                _appConfig.SearchShortcut=Shortcuts[shortcut.SelectedIndex];
                if (scale.SelectedIndex>0) _appConfig.ReadingScale=new[]{0,90,100,115}[scale.SelectedIndex];
                SaveAppConfig();
                if(_searchButton!=null) _searchButton.Text=$"搜索  Ctrl+{Shortcut}";
                _home?.ResetArt();
                RefreshHome();
                form.Close();
            }
            catch(Exception ex){Infrastructure.AppEvents.Failed("home.save",ex);status.Text="保存失败，请检查本地目录。";}
        };
        form.ShowDialog(this);
    }
}
