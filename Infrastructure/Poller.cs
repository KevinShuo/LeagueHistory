namespace League.Infrastructure;

public class Poller
{
    private readonly object gate = new();
    private CancellationTokenSource? current;

    public void Start(Func<Task> action,int interval)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(interval);
        lock (gate)
        {
            current?.Cancel();
            var source = current = new CancellationTokenSource();
            _ = Task.Run(async () =>
            {
                try
                {
                    while (!source.IsCancellationRequested)
                    {
                        try { await action(); }
                        catch (Exception ex) { AppEvents.Failed("poll",ex); }
                        await Task.Delay(interval,source.Token);
                    }
                }
                catch (OperationCanceledException) when (source.IsCancellationRequested) { }
                finally
                {
                    lock (gate)
                    {
                        if (ReferenceEquals(current,source)) current = null;
                        source.Dispose();
                    }
                }
            });
        }
    }

    public void Stop()
    {
        lock (gate)
        {
            current?.Cancel();
            current = null;
        }
    }
}
