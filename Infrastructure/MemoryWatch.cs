using System.Diagnostics;

namespace League.Infrastructure;

internal sealed class MemoryWatch
{
    private readonly Queue<long> sizes=[];
    internal static bool Growing(IReadOnlyList<long> samples) =>
        samples.Count>=6 && samples[^1]-samples[0]>=128 &&
        Enumerable.Range(1,samples.Count-1).All(i=>samples[i]>=samples[i-1]-4);

    internal static string Status {get;private set;}="运行趋势采集中";
    internal bool Sample()
    {
        using var process=Process.GetCurrentProcess();
        long mb=process.WorkingSet64/1048576;
        sizes.Enqueue(mb);
        if(sizes.Count>6) sizes.Dequeue();
        if(sizes.Count<6) return false;
        bool rising=Growing(sizes.ToArray());
        Status=$"近 5 分钟工作集变化 {mb-sizes.Peek():+0;-0;0} MB"+(rising?"，持续增长，已释放后台缓存":"");
        return rising;
    }
}
