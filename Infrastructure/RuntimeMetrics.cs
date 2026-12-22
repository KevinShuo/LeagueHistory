using System.Diagnostics;
using System.Runtime.InteropServices;

namespace League.Infrastructure;

internal sealed class RuntimeMetrics
{
    [DllImport("user32.dll")]
    private static extern uint GetGuiResources(IntPtr process, uint type);
    private static long calls, elapsed;
    private long at = Stopwatch.GetTimestamp();
    private TimeSpan previous = Cpu();
    internal (double Cpu, double Memory, double Latency) Latest { get; private set; }
    private long lastCalls, lastTime;

    private static TimeSpan Cpu()
    {
        using var p = Process.GetCurrentProcess();
        return p.TotalProcessorTime;
    }

    internal static void Request(TimeSpan duration)
    {
        Interlocked.Add(ref elapsed,(long)duration.TotalMilliseconds);
        Interlocked.Increment(ref calls);
    }

    internal string Sample(long cache)
    {
        using var p = Process.GetCurrentProcess();
        var now = Stopwatch.GetTimestamp();
        var total = p.TotalProcessorTime;
        double seconds = Stopwatch.GetElapsedTime(at,now).TotalSeconds;
        var cpu = Math.Clamp((total-previous).TotalSeconds / Math.Max(0.001,seconds) / Environment.ProcessorCount,0,1);
        previous = total;
        at = now;
        long n = Interlocked.Read(ref calls);
        long duration = Interlocked.Read(ref elapsed);
        Latest=(cpu*100,p.WorkingSet64/1048576d,n>lastCalls ? (duration-lastTime)/(double)(n-lastCalls) : double.NaN);
        lastCalls=n;
        lastTime=duration;
        string avg = n == 0 ? "暂无记录" : $"{n} 次，平均 {Interlocked.Read(ref elapsed)/n} ms";
        return $"CPU   {cpu:P1}     内存   {p.WorkingSet64/1048576d:N0} MB     GDI   {GetGuiResources(p.Handle,0)}\r\n" +
            $"图标缓存   {cache/1048576d:N1} / 24 MB     战绩请求   {avg}";
    }
}
