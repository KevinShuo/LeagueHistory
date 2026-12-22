using League.Insights;
using System.Diagnostics;

namespace League.Tests;

internal static class Endurance
{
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
                route(pages[steps%pages.Length]);
                if(dash.SelectedProfile?.Key!=profile.Key || dash.Selection.Games.Count!=24 || host.IsDisposed)
                    throw new InvalidOperationException("档案或窗口异常");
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
