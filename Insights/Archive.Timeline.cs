using Microsoft.Data.Sqlite;
using Newtonsoft.Json;

namespace League.Insights;

internal sealed partial class Archive
{
    private static bool OwnsMatch(Profile p, Game g) => g.Id > 0 && Game.Known(g.OwnerId) &&
        p.Key.EndsWith("/" + g.OwnerId, StringComparison.Ordinal);

    // Fetch one normalized record on demand. Archive.Load never loads time series.
    internal Timeline? ReadTimeline(Profile profile, Game game) =>
        ReadTimelines(profile, [game]).GetValueOrDefault(game.Id);

    internal Dictionary<long,Timeline> ReadTimelines(Profile profile, IEnumerable<Game> games)
    {
        var requested = games.Where(g => OwnsMatch(profile,g)).ToLookup(g => g.Id);
        var result = new Dictionary<long,Timeline>();
        if (requested.Count == 0) return result;
        using var db = Open();
        foreach (var group in requested.Chunk(250))
        {
            using var sql = db.CreateCommand();
            sql.Parameters.AddWithValue("$p", profile.Key);
            var ids = group.Select((g,i) => sql.Parameters.AddWithValue($"$id{i}",g.Key.ToString()).ParameterName);
            sql.CommandText = $"SELECT id,payload FROM records WHERE owner=$p AND kind='timeline' AND id IN ({string.Join(',', ids)})";
            using var reader = sql.ExecuteReader();
            while (reader.Read())
            {
                if (!long.TryParse(reader.GetString(0), out long id)) continue;
                try
                {
                    var data = JsonConvert.DeserializeObject<Timeline>(reader.GetString(1));
                    if (data != null && requested[id].Any(data.Matches) && data.ValidCache()) result[id] = data;
                }
                catch (JsonException) { /* An unreadable row must not hide the remaining matches. */ }
            }
        }
        return result;
    }

    internal void StoreTimeline(Profile profile, Game game, Timeline timeline)
    {
        if (!OwnsMatch(profile, game) || !timeline.Matches(game))
            throw new InvalidDataException("时间线与本地档案不符。");
        using var db = Open();
        using var tx = db.BeginTransaction();
        using var sql = db.CreateCommand();
        sql.Transaction = tx;
        sql.Parameters.AddWithValue("$p", profile.Key);
        sql.Parameters.AddWithValue("$id", game.Id.ToString());
        // A slow import must not re-create a profile after the user cleared it.
        sql.CommandText = "SELECT payload FROM records WHERE owner=$p AND kind='game' AND id=$id";
        if (sql.ExecuteScalar() is not string payload || JsonConvert.DeserializeObject<Game>(payload) is not Game stored ||
            !timeline.Matches(stored)) throw new InvalidDataException("档案中的对局已变更，请重新打开复盘。");
        sql.CommandText = "INSERT OR REPLACE INTO records(owner,kind,id,payload) VALUES($p,'timeline',$id,$v)";
        sql.Parameters.AddWithValue("$v", JsonConvert.SerializeObject(timeline));
        sql.ExecuteNonQuery();
        tx.Commit();
    }

    internal void DeleteTimeline(Profile profile, Game game)
    {
        if (!OwnsMatch(profile, game)) throw new InvalidDataException("档案与账号不符。");
        void Delete(SqliteConnection db)
        {
            using var sql = db.CreateCommand();
            sql.CommandText = "DELETE FROM records WHERE owner=$p AND kind='timeline' AND id=$id";
            sql.Parameters.AddWithValue("$p", profile.Key);
            sql.Parameters.AddWithValue("$id", game.Id.ToString());
            sql.ExecuteNonQuery();
        }
        lock (BackupLock)
        {
            if (File.Exists(backup))
            {
                using var copy = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = backup, Pooling = false }.ToString());
                copy.Open();
                Delete(copy);
            }
            using var db = Open();
            Delete(db);
        }
    }
}
