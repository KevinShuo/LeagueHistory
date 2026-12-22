using Microsoft.Data.Sqlite;
using League.Infrastructure;

namespace League.Insights;

internal sealed partial class Archive
{
    private static SqliteConnection Existing(string root, bool snapshot, bool writable = false)
    {
        var db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(root, snapshot ? "matches.backup.db" : "matches.db"),
            Pooling = false, Mode = writable ? SqliteOpenMode.ReadWriteCreate : SqliteOpenMode.ReadOnly,
            DefaultTimeout = 4
        }.ToString());
        try { db.Open(); return db; }
        catch { db.Dispose(); throw; }
    }

    private static bool Valid(SqliteConnection db)
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = "PRAGMA integrity_check";
        if (!Equals(cmd.ExecuteScalar(),"ok")) return false;
        cmd.CommandText = "PRAGMA user_version";
        if (Convert.ToInt64(cmd.ExecuteScalar()) != 1) return false;
        cmd.CommandText = "SELECT owner,kind,id,payload FROM records LIMIT 0";
        cmd.ExecuteScalar();
        return true;
    }

    internal static bool CheckFile(string root, bool snapshot)
    {
        try
        {
            using var db = Existing(root,snapshot);
            return Valid(db);
        }
        catch (Exception e) when (e is SqliteException or IOException or UnauthorizedAccessException)
        {
            AppEvents.Failed("archive.check",e);
            return false;
        }
    }

    internal static void Restore(string root)
    {
        lock (BackupLock)
        {
            if (!CheckFile(root,true)) throw new InvalidDataException("备份不可用");
            using var source = Existing(root,true);
            string path = Path.Combine(root,"matches.db");
            if (File.Exists(path))
            {
                try
                {
                    using var existing = Existing(root,false);
                    using var query = existing.CreateCommand();
                    query.CommandText = "PRAGMA user_version";
                    if (Convert.ToInt64(query.ExecuteScalar()) > 1) throw new InvalidDataException("请使用新版程序");
                }
                catch (SqliteException e) when (e.SqliteErrorCode is 11 or 26)
                {
                    AppEvents.Failed("archive.damaged",e);
                }
            }
            var stage = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var target = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource=stage, Pooling=false }.ToString()))
                {
                    target.Open();
                    source.BackupDatabase(target);
                    if (!Valid(target)) throw new InvalidDataException("恢复校验失败");
                }
                if (File.Exists(path+"-wal") || File.Exists(path+"-journal") || File.Exists(path+"-shm"))
                    throw new IOException("仍有未完成的档案事务，请先退出其他实例。");
                File.Move(stage,path,true);
            }
            finally { if (File.Exists(stage)) File.Delete(stage); }
        }
    }

    internal static void Compact(string root)
    {
        lock (BackupLock)
        {
            using var db = Existing(root,false,true);
            if (!Valid(db)) throw new InvalidDataException("请先检查档案");
            using var sql = db.CreateCommand();
            sql.CommandText = "VACUUM";
            sql.ExecuteNonQuery();
        }
    }
}
