using League.Infrastructure;
using League.Managers;
using System.Diagnostics;

namespace League;

internal static class Program
{
    internal static void ConfigureDesktop() => ApplicationConfiguration.Initialize();

    [STAThread]
    static void Main(string[] args)
    {
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        ConfigureDesktop();
        try
        {
            Trace.Listeners.Add(new DebugFileTraceListener());
            Trace.AutoFlush = true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Debug.WriteLine("日志目录不可写");
        }
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception e) AppEvents.Failed("app.unhandled",e);
        };
        TaskScheduler.UnobservedTaskException += (_,e) =>
        {
            AppEvents.Failed("background.unobserved",e.Exception.GetBaseException());
            e.SetObserved();
        };
        Application.ThreadException += (_,e) => Fatal(e.Exception);
        System.Windows.Threading.Dispatcher.CurrentDispatcher.UnhandledException += (_,e) =>
        {
            e.Handled = true;
            Fatal(e.Exception);
        };
        bool recovery = args.Contains("--safe-mode") || Control.ModifierKeys.HasFlag(Keys.Shift);
        if (!recovery && ReleaseStore.Redirect()) return;
        var guard = new StartupGuard(AppEvents.DirectoryPath);
        bool child = Environment.GetEnvironmentVariable("LEAGUE_READY") != null;
        if (!child && (recovery || guard.Begin()))
        {
            using var window = new HealthWindow(null,AppEvents.DirectoryPath);
            if (window.ShowDialog() != DialogResult.OK) return;
            guard.Ready();
            guard.Begin();
        }
        try
        {
            int retentionDays = LeagueConfigManager.Load().LogRetentionDays;
            _ = Task.Run(() => DebugFileTraceListener.CleanOldLogs(retentionDays));
        }
        catch (Exception e) { AppEvents.Failed("logs.cleanup",e); }
        try
        {
            Clients.SgpServerConfig.Load();
            using var main = new FormMain();
            main.Shown += (_,_) =>
            {
                if (!main.WorkspaceReady || !ReleaseStore.Ready()) { main.Close(); return; }
                if (!child) guard.Ready();
                main.ConnectWorkspace();
            };
            Application.Run(main);
        }
        catch (Exception e) { Fatal(e); }
    }

    private static int terminating;
    private static void Fatal(Exception e)
    {
        if (Interlocked.Exchange(ref terminating,1) != 0) return;
        AppEvents.Failed("app.unhandled",e);
        Environment.ExitCode = 1;
        try
        {
            if (Environment.GetEnvironmentVariable("LEAGUE_READY") == null)
                MessageBox.Show("程序发生异常，当前会话将关闭。请按住 Shift 启动安全模式进行本地诊断。\n" +
                    e.GetType().Name, "联盟视界", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally { Application.Exit(); }
    }
}
