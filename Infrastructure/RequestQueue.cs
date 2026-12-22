namespace League.Infrastructure;

// Prefer the current lobby to bulk history reads. Reserve every fourth turn for waiting history.
internal sealed class RequestQueue(int capacity)
{
    private readonly Queue<TaskCompletionSource> interactive = new(), history = new();
    private int free = capacity, streak;
    internal Task WaitAsync(bool urgent,CancellationToken cancellation)
    {
        lock (interactive)
        {
            if (cancellation.IsCancellationRequested) return Task.FromCanceled(cancellation);
            if (free > 0) { free--; return Task.CompletedTask; }
            var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            (urgent ? interactive : history).Enqueue(pending);
            return Wait(pending,cancellation);
        }
    }

    private static async Task Wait(TaskCompletionSource pending,CancellationToken token)
    {
        using var registration = token.Register(() => pending.TrySetCanceled(token));
        await pending.Task.ConfigureAwait(false);
    }

    internal void Release()
    {
        lock (interactive)
        {
            while (interactive.Count + history.Count != 0)
            {
                bool urgent = history.Count == 0 || (interactive.Count != 0 && streak < 3);
                if (!(urgent ? interactive : history).Dequeue().TrySetResult()) continue;
                streak = urgent ? Math.Min(streak+1,3) : 0;
                return;
            }
            free++;
            streak = 0;
        }
    }
}
