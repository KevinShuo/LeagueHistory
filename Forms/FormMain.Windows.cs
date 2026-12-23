using League.Controls;
using League.Insights;

namespace League;

public partial class FormMain
{
    internal static Rectangle DockBounds(Rectangle work,Size minimum,bool right)
    {
        int half = right ? work.Width-work.Width/2 : work.Width/2;
        int width = Math.Min(work.Width,Math.Max(minimum.Width,half));
        return new(right ? work.Right-width : work.Left,work.Top,width,work.Height);
    }

    internal static Rectangle FitToScreen(Rectangle window,Rectangle work,int index)
    {
        var size=new Size(Math.Min(window.Width,work.Width),Math.Min(window.Height,work.Height));
        int step=(index%7)*26;
        return new Rectangle(work.Left+Math.Min(step,work.Width-size.Width),
            work.Top+Math.Min(step,work.Height-size.Height),size.Width,size.Height);
    }

    private Form[] Tools()=>Application.OpenForms.Cast<Form>().Where(w=>w!=this &&
        !w.Modal && !w.IsDisposed && w.Visible && w.Enabled && w.FormBorderStyle!=FormBorderStyle.None &&
        w.Text.Length>0).ToArray();

    private static void RaiseWindow(Form window)
    {
        if(window.IsDisposed)return;
        if(window.WindowState==FormWindowState.Minimized)window.WindowState=FormWindowState.Normal;
        window.Activate();
        window.BringToFront();
    }

    private void WindowDesk()
    {
        using var control=Review.Dialog("窗口管理",NightMode);
        ThemeDrawing.Caption(control,NightMode);
        var bar=new FlowLayoutPanel {Dock=DockStyle.Bottom,AutoSize=true};
        var list=new ListBox {Dock=DockStyle.Fill,BackColor=Paper,ForeColor=Ink,BorderStyle=BorderStyle.None};
        var hint=new Label {Dock=DockStyle.Top,Height=Px(58),Text="管理已打开的独立工具窗口。局内透明悬浮窗仍使用实战助手的布局。"};
        control.Controls.AddRange([list,hint,bar]);
        var windows=Tools();
        var displays=Screen.AllScreens;
        var monitor=new ComboBox {DropDownStyle=ComboBoxStyle.DropDownList,Width=Px(182)};
        foreach(var screen in displays)
            monitor.Items.Add($"{(screen.Primary?"主屏":"副屏")} {screen.DeviceName}  {screen.Bounds.Width}×{screen.Bounds.Height}");
        monitor.SelectedIndex=Math.Max(0,Array.FindIndex(displays,s=>s.DeviceName==Screen.FromControl(this).DeviceName));
        bar.Controls.Add(monitor);
        void RefreshList()
        {
            int previous=list.SelectedIndex;
            list.Items.Clear();
            foreach(var window in windows)
                list.Items.Add(window.IsDisposed?"已关闭":$"{window.Text}    ·    {Screen.FromControl(window).DeviceName}");
            if(windows.Length>0)list.SelectedIndex=Math.Clamp(previous,0,windows.Length-1);
            else hint.Text="暂无独立工具窗口。打开智能选人或实战助手后可在这里切换或移动。";
        }
        RefreshList();
        void MoveTools(bool all)
        {
            var screen=displays[monitor.SelectedIndex];
            int i=0;
            foreach(var window in windows)
            {
                if(window.IsDisposed || !all && (list.SelectedIndex<0 || windows[list.SelectedIndex]!=window))continue;
                window.WindowState=FormWindowState.Normal;
                window.Bounds=FitToScreen(window.Bounds,screen.WorkingArea,i++);
            }
            RefreshList();
        }
        Review.ActionButton(bar,"移动所选").Click+=(_,_)=>MoveTools(false);
        Review.ActionButton(bar,"全部移入并层叠").Click+=(_,_)=>MoveTools(true);
        void DockSelected(bool right)
        {
            if (list.SelectedIndex<0 || monitor.SelectedIndex<0) return;
            var window=windows[list.SelectedIndex];
            if (window.IsDisposed) return;
            var work=displays[monitor.SelectedIndex].WorkingArea;
            window.WindowState=FormWindowState.Normal;
            window.Bounds=DockBounds(work,window.MinimumSize,right);
            window.Location=new Point(right ? Math.Max(work.Left,work.Right-window.Width) : work.Left,work.Top);
            RefreshList();
        }
        Review.ActionButton(bar,"靠左停靠").Click+=(_,_)=>DockSelected(false);
        Review.ActionButton(bar,"靠右停靠").Click+=(_,_)=>DockSelected(true);
        Review.ActionButton(bar,"切换窗口").DialogResult=DialogResult.OK;
        list.DoubleClick+=(_,_)=>control.DialogResult=DialogResult.OK;
        if(control.ShowDialog(this)==DialogResult.OK && list.SelectedIndex>=0)RaiseWindow(windows[list.SelectedIndex]);
    }
}
