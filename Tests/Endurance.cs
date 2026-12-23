using League.Insights;
using System.Diagnostics;

namespace League.Tests;

internal static class Endurance
{
    // Start a separate process for this mode. Full-suite WPF, drawing and package
    // fixtures have a different working set than a standalone main window.
    internal static void Workspace(int seconds)
    {
        var dir=Directory.CreateTempSubdirectory("LeagueWorkspace-");
        try
        {
            var db = new Archive(dir.FullName);
            var profile = new Profile("TEST/fixture","本地模拟档案");
            var now = DateTime.Now;
            var games = Enumerable.Range(1,24).Select(i=>new Game { Id=i,OwnerId="fixture",
                At=now.AddHours(-i*3),Queue=420,Role="中路",Hero="测试英雄",ChampionId=1,
                Win=i%3!=0,Seconds=1800,Kills=i%7,Deaths=i%5,Assists=i%10,CsMin=6.5,Participation=.56,
                Peers=Enumerable.Range(1,9).Select(n=>new Peer($"peer{n}","样本","测试",n<5,null)).ToList() }).ToArray();
            db.Write(profile,games);
            var clock=Stopwatch.StartNew();
            using var window = new FormMain();
            const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            var load = typeof(FormMain).GetMethod("FormMain_Load",flags)!;
            window.Load -= (EventHandler)load.CreateDelegate(typeof(EventHandler),window);
            window.Load += (_,_) =>
            {
                window.InitializeWorkspace(new League.Models.LeagueConfig(),db);
                window.Location = new Point(-32000,-32000);
            };
            window.StartPosition=FormStartPosition.Manual;
            window.Location=new Point(-32000,-32000);
            window.ShowInTaskbar=false;
            window.Show();
            Application.DoEvents();
            var nav=window.imageTabControl1;
            var dash=nav.TabPages[3].Controls.OfType<Dashboard>().Single();
            var route=typeof(FormMain).GetMethod("Route",flags)!.CreateDelegate<Action<string>>(window);
            using var process = Process.GetCurrentProcess();
            Console.WriteLine($"WORKSPACE show={clock.Elapsed.TotalMilliseconds:F2}ms home={process.WorkingSet64/1048576} MB dpi={window.DeviceDpi}");
            dash.Switch(profile);
            Application.DoEvents();
            Run(window,dash,profile,route,seconds);
        }
        finally { dir.Delete(true); }
    }

    // Exercise a real offscreen window using the synthetic archive and an ordinary
    // dispatcher. A cycle alternates user actions with idle, never a busy loop.
    internal static void Run(FormMain host,Dashboard dash,Profile profile,Action<string> route,int seconds)
    {
        string[] pages=["home","journal","assistant","growth","career","data"];
        var clock=Stopwatch.StartNew();
        var process=Process.GetCurrentProcess();
        var timer=new System.Windows.Threading.DispatcherTimer();
        var frame=new System.Windows.Threading.DispatcherFrame();
        int steps=0,samples=0;
        long low=long.MaxValue,high=0;
        Exception? error=null;
        void Step(object? sender,EventArgs e)
        {
            try
            {
                if(clock.Elapsed.TotalSeconds>=seconds){frame.Continue=false;return;}
                int page = steps%pages.Length;
                route(pages[page]);
                if(dash.SelectedProfile?.Key!=profile.Key || dash.Selection.Games.Count!=24 || host.IsDisposed)
                    throw new InvalidOperationException("档案或窗口异常");
                var nav=host.imageTabControl1;
                if (nav.SelectedIndex != page switch { 0 or 3 => 4, 1 => 5, 2 => 6, _ => 3 } ||
                    page<4 && !nav.SelectedTab!.Controls.OfType<System.Windows.Forms.Integration.ElementHost>().Any(h=>h.Child!=null))
                    throw new InvalidOperationException("切页失败 "+pages[page]);
                if(steps++%12==0)
                {
                    process.Refresh();
                    long mb=process.WorkingSet64/1048576;
                    low=Math.Min(mb,low); high=Math.Max(mb,high);
                    samples++;
                    if(samples%10==1) Console.WriteLine($"ENDURANCE {clock.Elapsed}  {steps} switches  {mb} MB  handles={process.HandleCount}");
                }
            }
            catch(Exception ex){error=ex;frame.Continue=false;}
        }
        timer.Tick+=Step;
        timer.Interval=TimeSpan.FromMilliseconds(seconds>=3600?3000:500);
        timer.Start();
        try { System.Windows.Threading.Dispatcher.PushFrame(frame); }
        finally {timer.Stop();timer.Tick-=Step;process.Dispose();}
        if(error!=null) throw new InvalidOperationException("长时测试失败",error);
        DevelopmentChecks.Check(steps>0 && clock.Elapsed.TotalSeconds>=seconds,$"ENDURANCE {clock.Elapsed} switches={steps} samples={samples} WS={low}..{high} MB");
    }
}
