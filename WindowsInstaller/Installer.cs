using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Forms;

[assembly: AssemblyTitle("联盟视界安装程序")]
[assembly: AssemblyProduct("联盟视界")]

internal sealed class Installer : Form
{
    private readonly Color ink = Color.FromArgb(34,43,54);
    private readonly Color accent = Color.FromArgb(129,85,28);
    private readonly TextBox destination;
    private readonly TextBox previous;
    private readonly Button install;
    private readonly Button cancel;
    private readonly Label status;
    private readonly CheckBox shortcut;
    private readonly ProgressBar progress;
    private readonly Panel setup;
    private bool busy;
    private readonly string expected;
    private readonly float scale;
    private Rectangle Box(int x,int y,int w,int h)
    {
        return Rectangle.Round(new RectangleF(x*scale,y*scale,w*scale,h*scale));
    }
    private static Stream Open() { return Assembly.GetExecutingAssembly().GetManifestResourceStream("package"); }

    [STAThread]
    private static void Main()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        try
        {
            using (var window = new Installer()) Application.Run(window);
        }
        catch (Exception)
        {
            MessageBox.Show("安装器无法启动，请重新获取完整安装文件。","联盟视界",MessageBoxButtons.OK,MessageBoxIcon.Error);
        }
    }

    private Installer()
    {
        SuspendLayout();
        using (var text = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("digest")))
            expected = text.ReadToEnd().Trim();
        Text = "安装联盟视界";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        AutoScaleMode = AutoScaleMode.None;
        using (var graphics = Graphics.FromHwnd(IntPtr.Zero)) scale = graphics.DpiX / 96f;
        AutoScroll = true;
        Font = new Font("Microsoft YaHei UI",10f);
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        BackColor = Color.FromArgb(249,248,245);
        ForeColor = ink;
        var screen = Screen.FromPoint(Cursor.Position).WorkingArea;
        var desired = Box(0,0,638,506).Size;
        ClientSize = new Size(Math.Min(screen.Width-24,desired.Width + (desired.Height > screen.Height-60 ? SystemInformation.VerticalScrollBarWidth : 0)),
            Math.Min(screen.Height-60,desired.Height));
        var band = new Panel { Bounds = Box(0,0,638,89),BackColor = Color.FromArgb(19,35,49) };
        Controls.Add(band);
        var title = Line(band,"联盟视界    /    安装向导",24,11,586,37);
        title.Font = new Font(Font.FontFamily,16,FontStyle.Bold);
        title.ForeColor = Color.FromArgb(252,218,154);
        Line(band,"Windows x64     ·     当前用户安装     ·     安装完成后不会自动启动",24,48,590,29).ForeColor = Color.White;
        setup = new Panel { Bounds = Box(0,89,638,294) };
        Controls.Add(setup);
        destination = Folder(11,"安装目录");
        destination.Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Programs","LeagueHistory");
        Line(setup,"选择空目录或原版程序目录。原目录升级会保留旧版备份，请先退出联盟视界。",24,79,600,27);
        previous = Folder(115,"从旧版目录复制配置（选填，仅新目录安装时使用）");
        Line(setup,"配置可能含私人信息，请选本人可信目录。此电脑当前账号的本地档案保持不变。",24,183,600,31);
        shortcut = new CheckBox { Text = "为当前用户创建桌面快捷方式", Bounds = Box(24,220,580,30) };
        setup.Controls.Add(shortcut);
        Line(setup,"主程序运行时可能请求管理员权限。移除步骤见安装目录内的「移除说明.txt」。",24,253,595,31);
        progress = new ProgressBar { Bounds = Box(25,383,588,5),Style = ProgressBarStyle.Marquee };
        Controls.Add(progress);
        status = Line(this,"正在核验内置程序包…",24,394,592,47);
        status.ForeColor = accent;
        install = ActionButton(this,"安装",505,449);
        install.ForeColor = Color.White;
        install.BackColor = accent;
        install.Enabled = false;
        install.Click += async delegate { await RunInstall(); };
        cancel = ActionButton(this,"取消",385,449);
        cancel.Click += delegate { Close(); };
        CancelButton = cancel;
        Shown += async delegate
        {
            try
            {
                await Task.Run(() => { using (Stream input = Open()) Package.Check(input,expected); });
                if (IsDisposed) return;
                status.Text = "内置 ZIP 的 SHA-256 和文件清单已核对。安装器未签名，请确认下载来源可信。";
                install.Enabled = true;
            }
            catch (Exception)
            {
                if (!IsDisposed) status.Text = "程序包校验失败，已停止安装。请重新获取完整安装器。";
            }
            finally { if (!IsDisposed) progress.Visible = false; }
        };
        FormClosing += delegate(object sender,FormClosingEventArgs e) { if (busy) e.Cancel = true; };
        ResumeLayout(false);
        PerformLayout();
    }

    private Label Line(Control parent,string text,int x,int y,int width,int height)
    {
        var label = new Label { Text = text, Bounds = Box(x,y,width,height),
            TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, UseMnemonic = false };
        parent.Controls.Add(label);
        return label;
    }

    private Button ActionButton(Control parent,string label,int x,int y)
    {
        var button = new Button { Text=label, FlatStyle=FlatStyle.Flat, BackColor=Color.White,
            Cursor = Cursors.Hand, Bounds = Box(x,y,108,35) };
        button.FlatAppearance.BorderColor = Color.FromArgb(202,187,160);
        parent.Controls.Add(button);
        return button;
    }

    private TextBox Folder(int y,string caption)
    {
        Line(setup,caption,24,y,595,28).ForeColor = accent;
        var edit = new TextBox { Bounds = Box(25,y+36,463,27),AccessibleName = caption };
        setup.Controls.Add(edit);
        var browse = ActionButton(setup,"浏览…",505,y+31);
        browse.Click += delegate
        {
            using (var picker = new FolderBrowserDialog { Description=caption,SelectedPath=edit.Text })
            {
                if (picker.ShowDialog(this) == DialogResult.OK) edit.Text = picker.SelectedPath;
            }
        };
        return edit;
    }

    private async Task RunInstall()
    {
        string path = destination.Text.Trim();
        string origin = previous.Text.Trim();
        try
        {
            if (Package.IsUpgrade(path) && MessageBox.Show(this,
                "将保留整个旧版目录作为备份，再把新程序和原配置放到安装目录。确认已退出旧版并继续吗？",
                Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question,MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            busy = progress.Visible = true;
            install.Enabled = cancel.Enabled = setup.Enabled = false;
            status.Text = "正在解压并安装，请稍候…";
            var recovery = await Task.Run(() =>
            {
                using (var input = Open()) return Package.Install(input,expected,path,origin);
            });
            string result = "安装完成。\r\n\r\n启动文件    " + Path.Combine(path,"League.exe") +
                "\r\n退出后可按同目录内的「移除说明.txt」卸载。";
            if (recovery != null) result += "\r\n旧版本已保存在    " + recovery;
            if (shortcut.Checked)
            {
                try { result += "\r\n桌面快捷方式    " + Package.CreateShortcut(path,Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)); }
                catch { result += "\r\n未能创建快捷方式，可从安装目录手动启动。"; }
            }
            status.Text = "安装完成";
            MessageBox.Show(this,result,Text,MessageBoxButtons.OK,MessageBoxIcon.Information);
            busy = false;
            Close();
        }
        catch (Exception ex)
        {
            busy = progress.Visible = false;
            install.Enabled = cancel.Enabled = setup.Enabled = true;
            status.Text = ex is InvalidDataException ? ex.Message :
                "安装失败。请退出旧版，检查目录权限和可用空间，或选择新的空目录。";
        }
    }
}
