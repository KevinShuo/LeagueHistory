using Newtonsoft.Json.Linq;

namespace League.Insights;

internal sealed record HistoryPoint(int Next = 0, long Head = 0, long Tail = 0, bool Exhausted = false, DateTime? Checked = null,
    int HeadIndex = 0)
{
    public string Coverage => Checked == null ? "尚未手动同步" :
        $"{Checked:MM.dd HH:mm} 同步  ·  已查 {Next} 条  ·  {(Exhausted ? "服务暂未返回更早记录" : "可继续补齐历史")}";
}

internal sealed record SyncReport(HistoryPoint Point, int Pages, int Added, int Skipped, string Message, bool Failed = false)
{
    public override string ToString() =>
        $"{Message}  ·  {Pages} 页，新增 {Added} 场，跳过 {Skipped} 条无效或页内重复记录";
}

internal static class CareerSync
{
    private const int PageSize = 50, PageLimit = 20;

    internal static async Task<SyncReport> Run(Archive db, Profile profile,
        Func<int, int, CancellationToken, Task<JArray?>> fetch, bool history,
        CancellationToken token, IProgress<SyncReport>? progress = null)
    {
        if (profile.Key.Split('/') is not [var region, var owner] || !Game.Known(owner) || !Game.Known(region))
            throw new ArgumentException("无效的当前档案", nameof(profile));
        var initial = db.SyncPoint(profile.Key);
        var point = initial;
        int offset = history ? point.Next : 0;
        int pages = 0, added = 0, skipped = 0;
        var seen = new HashSet<long>();
        if (history && point.Tail > 0) seen.Add(point.Tail);
        SyncReport Report(string message, bool failed = false) => new(point, pages, added, skipped, message, failed);
        while (pages < PageLimit)
        {
            token.ThrowIfCancellationRequested();
            var rows = await fetch(offset, PageSize, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (rows == null) return Report("请求失败，已保留进度。请检查客户端连接和权限", true);
            if (rows.Count == 0)
            {
                // An empty first page may also indicate unavailable history. Keep prior coverage intact.
                if (offset == 0) return Report("未返回战绩，请确认当前账号的战绩权限", true);
                point = point with { Exhausted = true, Checked = DateTime.Now };
                db.SaveHistoryPage(profile, point, [], token);
                return Report("已到本次可查询范围末尾");
            }
            var games = Game.Read(rows, owner);
            skipped += rows.Count - games.Count;
            if (games.Count == 0) return Report("此页没有可识别的本人对局，已保留进度", true);
            if (!seen.Add(games[^1].Id)) return Report("服务重复返回同一页，已暂停并保留进度", true);
            int next = checked(offset + rows.Count);
            var head = offset == 0 ? games[0].Id : point.Head;
            int headIndex = offset == 0 ? IndexOf(rows, head) : point.HeadIndex;
            point = new(next, head, games[^1].Id, false, DateTime.Now, headIndex);

            // SGP offsets count raw rows, including remakes and malformed games excluded by Game.Read.
            // Shift the historical cursor when newly played games have moved the previous head down.
            int anchor = !history && initial.Head > 0 ? IndexOf(rows, initial.Head) : -1;
            if (anchor >= 0)
            {
                int shifted = checked(initial.Next + offset + anchor - initial.HeadIndex);
                if (shifted >= next)
                    point = initial with { Head = head, Next = shifted, Checked = DateTime.Now, HeadIndex = headIndex };
            }
            // Preserve an existing backfill position while looking for the old head on later pages.
            bool searching = !history && initial.Head > 0 && anchor < 0 && pages + 1 < PageLimit;
            added += db.SaveHistoryPage(profile, searching ? initial : point, games, token);
            pages++;
            if (!history && (anchor >= 0 || initial.Head == 0)) return Report("近期战绩已更新");
            progress?.Report(Report($"同步中，已查 {point.Next} 条"));
            offset = next;
        }
        return Report("本批已完成，选择「补齐历史」可从断点继续");
    }

    private static int IndexOf(JArray rows, long gameId)
    {
        for (int i = 0; i < rows.Count; i++)
        {
            if (rows[i] is not JObject row) continue;
            var raw = row["json"] as JObject ?? row;
            var info = raw["info"] as JObject ?? raw;
            if (long.TryParse(info["gameId"]?.ToString(), out long id) && id == gameId) return i;
        }
        return -1;
    }
}
