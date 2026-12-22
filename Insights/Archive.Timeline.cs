using Microsoft.Data.Sqlite;
using Newtonsoft.Json;

namespace League.Insights;

internal sealed partial class Archive
{
    private static bool OwnsMatch(Profile p, Game g) => g.Id > 0 && Game.Known(g.OwnerId) &&
        p.Key.EndsWith("/" + g.OwnerId, StringComparison.Ordinal);

    // Fetch one normalized record on demand. Archive.Load never loads time series.
    internal Timeline? ReadTimeline(Profile profile, Game game)
    {
        if (!OwnsMatch(profile, game)) return null;
        using var db = Open();
        using var sql = db.CreateCommand();
        sql.CommandText = "SELECT payload FROM records WHERE owner=$p AND kind='timeline' AND id=$id";
        sql.Parameters.AddWithValue("$p", profile.Key);
        sql.Parameters.AddWithValue("$id", game.Id.ToString());
        if (sql.ExecuteScalar() is not string payload) return null;
        try
        {
            var timeline = JsonConvert.DeserializeObject<Timeline>(payload);
            return timeline != null && timeline.Matches(game) && timeline.ValidCache() ? timeline : null;
        }
        catch (JsonException) { return null; }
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
