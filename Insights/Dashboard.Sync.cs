namespace League.Insights;

internal sealed partial class Dashboard
{
    private readonly Button older;
    private readonly Button clearProfile;
    private CancellationTokenSource? syncing;
    private string? syncMessage;
    private HistoryPoint point = new();

    private void UpdateSyncControls()
    {
        var live = profile != null && host.Live(profile);
        sync.Text = syncing == null ? "更新近期" : "取消同步";
        sync.Enabled = syncing != null ? !syncing.IsCancellationRequested : live;
        older.Enabled = syncing == null && live;
        clearProfile.Enabled = syncing == null && profile != null;
    }

    private async void Sync(bool history)
    {
        if (syncing != null)
        {
            syncing.Cancel();
            UpdateSyncControls();
            return;
        }
        if (profile is not { } p || !host.Live(p) || p.Key.Split('/') is not [_, var id] || host.GetCurrentPuuid() != id) return;
        using var cancellation = new CancellationTokenSource();
        syncing = cancellation;
        UpdateSyncControls();
        bool Current() => !IsDisposed && !Disposing && ReferenceEquals(profile, p) && host.Live(p) && host.GetCurrentPuuid() == id;
        void Status(string message)
        {
            if (!Current()) return;
            syncMessage = hint.Text = message;
            hint.Cursor = Cursors.Default;
        }
        Status(history ? $"正在补齐历史，从第 {point.Next + 1} 条开始…" : "正在检查近期战绩…");
        var progress = new Progress<SyncReport>(report =>
        {
            if (syncing != cancellation || cancellation.IsCancellationRequested || !Current()) return;
            point = report.Point;
            Status(report.ToString());
        });
        try
        {
            var result = await Task.Run(() => CareerSync.Run(db, p,
                (index, count, token) => FormMain.Globals.sgpClient.FetchArchiveAsync(id, index, count, token),
                history, cancellation.Token, progress));
            Status(result.ToString());
        }
        catch (OperationCanceledException) { Status("同步已取消，已保存的页面可以续传。"); }
        catch (Exception ex)
        {
            Infrastructure.AppEvents.Failed("history.sync", ex);
            Status("同步中断，已保留上次成功写入的页面。");
        }
        try
        {
            if (!Current()) return;
            var snapshot = await Task.Run(() => (Data: db.Load(p.Key), Point: db.SyncPoint(p.Key)));
            if (!Current()) return;
            point = snapshot.Point;
            Caching.MatchCache.ClearPlayer(id);
            host.UpdateLive(p, snapshot.Data);
            Receive(p, snapshot.Data);
        }
        catch (Exception ex)
        {
            Infrastructure.AppEvents.Failed("history.reload", ex);
            Status("无法刷新本地档案，请重新打开。");
        }
        finally
        {
            syncing = null;
            if (!IsDisposed && !Disposing)
            {
                UpdateSyncControls();
                if (pendingReport != null || latestReport != null) Render();
            }
        }
    }
}
