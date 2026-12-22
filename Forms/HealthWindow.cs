using League.Controls;
using League.Infrastructure;
using League.Insights;
using League.Managers;
using Newtonsoft.Json.Linq;

namespace League;

internal sealed class HealthWindow : Form
{
    private readonly string root;
    private readonly Label metrics, status;
    private readonly RuntimeMetrics counters = new();
    private readonly System.Windows.Forms.Timer refresh = new() { Interval = 2000 };
    private readonly FlowLayoutPanel actions = new() { AutoSize = true, Dock = DockStyle.Bottom };
    private readonly FormMain? host;
    private bool busy;

    internal HealthWindow(FormMain? owner, string folder)
    {
        root = folder;
        host = owner;
        bool recovery = host == null;
        bool dark = owner?.NightMode ?? true;
        Text = recovery ? "联盟视界 · 安全模式" : "联盟视界 · 运行诊断";
        BackColor = ThemeDrawing.Background(dark);
        ForeColor = ThemeDrawing.Text(dark);
        Font = new Font("Microsoft YaHei UI",10);
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96,96);
        Padding = new Padding(24);
        ClientSize = new Size(745,605);
        MinimumSize = new Size(480,395);
        StartPosition = recovery ? FormStartPosition.CenterScreen : FormStartPosition.CenterParent;
        var accent = dark ? ThemeDrawing.Gold : ThemeDrawing.Bronze;
        var title = new Label { Dock=DockStyle.Top,Height=48, Font=new Font(Font.FontFamily,16,FontStyle.Bold),
            ForeColor=accent, Text = recovery ? "安全模式    /    本地维护" : "运行诊断" };
        metrics = new Label { Dock=DockStyle.Top,Height=82,BackColor=ThemeDrawing.Card(dark),Padding=new Padding(14),
            TextAlign=ContentAlignment.MiddleLeft };
        var hint = new Label { Dock=DockStyle.Top,Height=62,ForeColor=ThemeDrawing.Hint(dark),TextAlign=ContentAlignment.MiddleLeft,
            Text = recovery ? "当前未加载游戏连接、主界面和自动更新。恢复将覆盖所有账号的本地记录，请先退出其他实例。"
                : "仅检查本机，不上传数据。恢复备份时请退出程序，按住 Shift 启动安全模式。" };
        status = new Label { Dock=DockStyle.Fill,Padding=new Padding(0,9,0,4) };
        var graph = new ResourceTrend(dark) { Height = 100,Dock=DockStyle.Top };
        Controls.AddRange([status,hint,graph,metrics,title,actions]);
        void Add(string label,Action run)
        {
            var button = new Button { Text=label,FlatStyle=FlatStyle.Flat,Padding=new Padding(7,4,7,4),
                AutoSize=true,ForeColor=accent,Cursor=Cursors.Hand };
            button.FlatAppearance.BorderColor=ThemeDrawing.GoldLine(dark);
            button.Click += (_,_) => run();
            actions.Controls.Add(button);
        }
        Add("重新检测",() => Inspect());
        if (recovery)
        {
            Add("从文件恢复",() =>
            {
                using var picker=new OpenFileDialog { Filter="联盟视界备份|*.db",CheckFileExists=true };
                if(picker.ShowDialog(this)==DialogResult.OK &&
                    Notice.Show(this,"仅选择可信来源的完整备份。将覆盖本机所有账号的档案，确认其他实例已退出并继续？",
                        "从文件恢复",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)==DialogResult.Yes)
                    Inspect(()=>Archive.Restore(root,picker.FileName));
            });
            Add("恢复每日快照",() =>
            {
                if (Notice.Show(this,"将用备份覆盖所有本地档案，快照之后的更改将丢失。确定继续？","恢复档案",
                    MessageBoxButtons.OKCancel, MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2) == DialogResult.OK)
                    Inspect(() => Archive.Restore(root));
            });
            Add("整理数据库",() => Inspect(() => Archive.Compact(root)));
            var releases = new ReleaseStore(ReleaseStore.Root);
            if (releases.HasActivation)
                Add("回退版本",() =>
                {
                    if (Notice.Show(this,"停用已激活的更新？下次从原安装目录启动时使用原始版本。档案和设置保持不变。",
                        "回退版本",MessageBoxButtons.OKCancel,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2) != DialogResult.OK) return;
                    Inspect(() => releases.Disable());
                });
        }
        else Add("立即备份",() =>
        {
            if (Notice.Show(this,"用当前档案替换上一份每日快照？","创建备份",MessageBoxButtons.OKCancel,
                MessageBoxIcon.Question,MessageBoxDefaultButton.Button2) == DialogResult.OK)
                Inspect(() =>
                {
                    if (!Archive.CheckFile(root,false)) throw new InvalidDataException();
                    new Archive(root).Backup(true);
                });
        });
        Add("复制诊断摘要",() =>
        {
            try { Clipboard.SetText(metrics.Text + Environment.NewLine + status.Text); }
            catch (System.Runtime.InteropServices.ExternalException) { Notice.Show(this,"剪贴板暂不可用。"); }
        });
        Add(recovery ? "尝试正常启动" : "关闭",() => { DialogResult=DialogResult.OK; Close(); });
        if (!recovery) Add("重连客户端",() =>
        {
            Clients.LcuManager.Instance.RequestReconnect();
            status.Text="已请求重新连接，连接成功后会重新识别账号。";
        });
        refresh.Tick += (_,_) => { RefreshMetrics(); graph.Push(counters.Latest); };
        Shown += (_,_) => { RefreshMetrics(); refresh.Start(); Inspect(); };
        FormClosing += (_,e) => { if (busy && e.CloseReason == CloseReason.UserClosing) e.Cancel = true; };
        Disposed += (_,_) => { refresh.Dispose(); title.Font.Dispose(); Font.Dispose(); };
        ThemeDrawing.Caption(this,dark);
    }

    private void RefreshMetrics() => metrics.Text = counters.Sample(host == null ? 0 : FormMain.Globals.resLoading.CachedBytes)
        + (host==null ? "" : "  ·  "+MemoryWatch.Status);

    private async void Inspect(Action? operation = null)
    {
        if (busy) return;
        busy = true;
        actions.Enabled = false;
        status.Text = "正在校验本地数据…";
        try
        {
            var description = await Task.Run(() =>
            {
                operation?.Invoke();
                return Describe(root,Environment.CurrentDirectory);
            });
            if (!IsDisposed) status.Text = (operation == null ? "" : "操作完成     ") +
                (host == null ? "安全模式" : host.ConnectedForHealth ? "客户端在线" : "客户端未连接") + Environment.NewLine + description;
        }
        catch (Exception e)
        {
            AppEvents.Failed("health.operation",e);
            if (!IsDisposed) status.Text = $"操作未完成，请检查文件、目录权限和可用空间。  {e.GetType().Name}";
        }
        finally
        {
            busy = false;
            if (!IsDisposed) actions.Enabled = true;
        }
    }

    internal static string Describe(string folder,string working)
    {
        string Database(bool snapshot) => !File.Exists(Path.Combine(folder,snapshot ? "matches.backup.db" : "matches.db"))
            ? "未创建" : Archive.CheckFile(folder,snapshot) ? "正常" : "不可用";
        string config = "使用默认值";
        var path = Path.Combine(working,"LeagueConfig.json");
        if (File.Exists(path))
        {
            try { JObject.Parse(File.ReadAllText(path)); config = "格式正常"; }
            catch (Newtonsoft.Json.JsonException) { config = "格式损坏"; }
        }
        bool runtime = new[] {"League.dll","Microsoft.Data.Sqlite.dll","Newtonsoft.Json.dll"}.All(f => File.Exists(Path.Combine(AppContext.BaseDirectory,f)));
        var failure = new FileInfo(Path.Combine(folder,"last-failure.json"));
        return string.Join(Environment.NewLine,
            $"主档案   {Database(false)}      每日快照   {Database(true)}",
            $"配置   {config}      核心依赖   {(runtime ? "齐全" : "缺失")}",
            $"更新校验   {(Publisher.Key.Length == 0 ? "未配置发布公钥，仅提醒" : "签名与摘要")}",
            $"版本   {typeof(FormMain).Assembly.GetName().Version}    .NET {Environment.Version}    {Environment.OSVersion.Version}",
            failure.Exists ? $"上次故障   {failure.LastWriteTime:yyyy-MM-dd HH:mm:ss}    last-failure.json" : "尚无本地故障报告");
    }
}
