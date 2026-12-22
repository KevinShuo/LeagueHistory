using Newtonsoft.Json;

namespace League.Insights;

internal sealed partial class Archive
{
    internal SeasonMark[] Seasons(string key) => Read<SeasonMark[]>(key, "seasons").FirstOrDefault() ?? [];
    internal HistoryPoint SyncPoint(string key) => Read<HistoryPoint>(key, "history").FirstOrDefault() ?? new();

    internal void SaveSeasons(Profile profile, SeasonMark[] seasons) =>
        SaveCareerRows(profile, "seasons", seasons, [], default);

    internal int SaveHistoryPage(Profile profile, HistoryPoint point, IReadOnlyList<Game> games, CancellationToken token) =>
        SaveCareerRows(profile, "history", point, games, token);

    // A page is durable together with its cursor, even when the process exits during a long download.
    private int SaveCareerRows(Profile profile, string kind, object state, IReadOnlyList<Game> games, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var db = Open();
        using var tx = db.BeginTransaction();
        using var sql = db.CreateCommand();
        sql.Transaction = tx;
        sql.Parameters.AddWithValue("$owner", profile.Key);
        var type = sql.Parameters.AddWithValue("$kind", "");
        var id = sql.Parameters.AddWithValue("$id", "");
        var value = sql.Parameters.AddWithValue("$data", "");
        const string fields = "INTO records(owner,kind,id,payload) VALUES($owner,$kind,$id,$data)";
        void Put(string rowKind, object data)
        {
            sql.CommandText = "INSERT OR REPLACE " + fields;
            type.Value = rowKind;
            value.Value = JsonConvert.SerializeObject(data);
            sql.ExecuteNonQuery();
        }
        Put("profile", profile);
        Put(kind, state);
        int added = 0;
        type.Value = "game";
        foreach (var game in games)
        {
            token.ThrowIfCancellationRequested();
            id.Value = game.Id.ToString();
            value.Value = JsonConvert.SerializeObject(game);
            sql.CommandText = "INSERT OR IGNORE " + fields;
            if (sql.ExecuteNonQuery() == 1) added++;
            else
            {
                // Refresh older game formats without replacing separate notes, roster evidence or favorites.
                sql.CommandText = "UPDATE records SET payload=$data WHERE owner=$owner AND kind=$kind AND id=$id AND payload<>$data";
                sql.ExecuteNonQuery();
            }
        }
        token.ThrowIfCancellationRequested();
        tx.Commit();
        return added;
    }
}
