using Microsoft.Data.Sqlite;
using League.Models;
using Newtonsoft.Json;

namespace League.Insights;

internal record Profile(string Key, string Label)
{
    public override string ToString() => Label;
}
internal record Note(string Id, string Name, string Mark, string Text, string Group = "", bool Remind = false);
internal record RankPoint(DateTime At, string Label, int Points, int Queue);
internal record Layout(string Shortcut = "Alt+Q", int Opacity = 88, bool Across = false,
    bool Pass = true, int Width = 540, int Height = 535, int X = -1, int Y = -1, bool Enabled = false,
    int Slot = 0, OverlayPlan[]? Plans = null, bool AvoidHud = true, bool LowPower = false,
    string? Monitor = null, bool PinSecondary = false, OverlayBoardStyle? Board = null);
internal record ArchiveData(List<Game> Games, Dictionary<string, Note> Notes, List<RankPoint> Ranks, Layout Layout, bool Partial=false)
{
    public static ArchiveData Empty => new([], [], [], new());

    public IEnumerable<(Game Game, Peer Player)> Meetings(string id) =>
        Games.SelectMany(g => g.Peers.Where(p => p.Id == id).Select(p => (g, p)));

    public string History(string id)
    {
        var all = Meetings(id).ToArray();
        if (all.Length == 0) return "尚无相遇记录";
        string Line(bool side)
        {
            var list = all.Where(r => r.Player.Ally == side).ToArray();
            return $"{list.Count(r => r.Game.Win)}胜 {list.Count(r => !r.Game.Win)}负";
        }
        return $"相遇 {all.Length} 次   同队 {Line(true)}   对手 {Line(false)}   最近 {all[0].Game.At:yyyy-MM-dd}";
    }
}

// Each profile owns a set of typed JSON rows. Game IDs and peer PUUIDs are unique within a profile.
internal sealed partial class Archive
{
    private readonly string connection;
    private readonly string backup;
    private static readonly object BackupLock = new();
    internal Goals Training(string key) => Read<Goals>(key,"goals").FirstOrDefault() ?? new();

    internal void Backup(bool force = false)
    {
        lock (BackupLock)
        {
            if (!force && File.Exists(backup) && File.GetLastWriteTime(backup).Date >= DateTime.Today) return;
            string stage = backup + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var source = Open())
                using (var target = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = stage, Pooling = false }.ToString()))
                {
                    target.Open();
                    source.BackupDatabase(target);
                    if (!Valid(target)) throw new InvalidDataException("档案备份校验失败");
                }
                File.Move(stage,backup,true);
            }
            finally { if (File.Exists(stage)) File.Delete(stage); }
        }
    }
    public Archive(string? directory=null) : this(directory ?? Infrastructure.AppEvents.DirectoryPath,"matches.db") { }

    private Archive(string root,string filename)
    {
        Directory.CreateDirectory(root);
        backup = Path.Combine(root, "matches.backup.db");
        connection = new SqliteConnectionStringBuilder { DataSource = Path.Combine(root,filename), Pooling = false }.ToString();
        using var db = Open();
        using var sql = db.CreateCommand();
        sql.CommandText = "PRAGMA user_version";
        long version = Convert.ToInt64(sql.ExecuteScalar());
        if (version > 1) throw new InvalidDataException("档案版本高于当前程序支持范围");
        using var migration = db.BeginTransaction();
        sql.Transaction = migration;
        sql.CommandText = """
            CREATE TABLE IF NOT EXISTS records (
              owner TEXT NOT NULL, kind TEXT NOT NULL, id TEXT NOT NULL, payload TEXT NOT NULL,
              PRIMARY KEY (owner,kind,id)
            ) WITHOUT ROWID;
            CREATE INDEX IF NOT EXISTS records_kind ON records(kind,owner);
            PRAGMA user_version = 1;
            """;
        sql.ExecuteNonQuery();
        // Keep short ordering keys separate from large match JSON. A secondary index
        // on the WITHOUT ROWID records table otherwise seeks every skipped payload.
        sql.CommandText = "SELECT 1 FROM sqlite_schema WHERE type='table' AND name='game_dates'";
        if (sql.ExecuteScalar()==null)
        {
            sql.CommandText = """
                CREATE TABLE game_dates(owner TEXT NOT NULL, id TEXT NOT NULL, played REAL,
                  PRIMARY KEY(owner,id)) WITHOUT ROWID;
                CREATE INDEX game_dates_page ON game_dates(owner,played DESC,CAST(id AS INTEGER) DESC,id);
                INSERT INTO game_dates SELECT owner,id,CASE WHEN json_valid(payload)
                    THEN julianday(json_extract(payload,'$.At')) END FROM records WHERE kind='game';
                CREATE TRIGGER game_insert AFTER INSERT ON records WHEN new.kind='game'
                BEGIN
                  INSERT INTO game_dates VALUES(new.owner,new.id,CASE WHEN json_valid(new.payload)
                    THEN julianday(json_extract(new.payload,'$.At')) END)
                    ON CONFLICT(owner,id) DO UPDATE SET played=excluded.played;
                END;
                CREATE TRIGGER game_delete AFTER DELETE ON records WHEN old.kind='game'
                BEGIN
                  DELETE FROM game_dates WHERE owner=old.owner AND id=old.id;
                END;
                CREATE TRIGGER game_update AFTER UPDATE OF payload ON records WHEN new.kind='game'
                BEGIN
                  UPDATE game_dates SET played=CASE WHEN json_valid(new.payload)
                    THEN julianday(json_extract(new.payload,'$.At')) END WHERE owner=new.owner AND id=new.id;
                END;
                """;
            sql.ExecuteNonQuery();
        }
        MigrateFeatures(sql);
        migration.Commit();
    }

    private SqliteConnection Open()
    {
        var db = new SqliteConnection(connection);
        db.Open();
        return db;
    }

    public void Write(Profile profile, IEnumerable<Game>? games = null, Note? note = null, Layout? layout = null,
        Dictionary<string, RankedStats>? ranks = null, Roster? roster = null, Goals? goals = null, AnalysisUsage? usage = null)
    {
        using var db = Open();
        using var tx = db.BeginTransaction();
        using var upsert = db.CreateCommand();
        upsert.Transaction = tx;
        upsert.CommandText = "INSERT OR REPLACE INTO records VALUES ($p,$k,$i,$v)";
        upsert.Parameters.AddWithValue("$p",profile.Key);
        var kindArg = upsert.Parameters.Add("$k",SqliteType.Text);
        var idArg = upsert.Parameters.Add("$i",SqliteType.Text);
        var payload = upsert.Parameters.Add("$v",SqliteType.Text);
        void Put(string kind, string id, object? data)
        {
            if (data != null)
            {
                kindArg.Value = kind;
                idArg.Value = id;
                payload.Value = JsonConvert.SerializeObject(data);
                upsert.ExecuteNonQuery();
                return;
            }
            using var sql = db.CreateCommand();
            sql.Transaction = tx;
            sql.CommandText = "DELETE FROM records WHERE owner=$p AND kind=$k AND id=$i";
            sql.Parameters.AddWithValue("$p", profile.Key);
            sql.Parameters.AddWithValue("$k", kind);
            sql.Parameters.AddWithValue("$i", id);
            sql.ExecuteNonQuery();
        }
        Put("profile", "", profile);
        if (goals != null) Put("goals", "", goals);
        if (usage != null) Put("usage","",usage);
        if (roster is { Match: > 0, Members.Length: > 0 }) Put("roster", roster.Match.ToString(), roster);
        if (games != null) foreach (var game in games) Put("game", game.Id.ToString(), game);
        if (layout != null) Put("layout", "", layout);
        if (note != null && Game.Known(note.Id))
            Put("note", note.Id, note.Mark.Length + note.Text.Length == 0 && string.IsNullOrEmpty(note.Group) && !note.Remind ? null : note);
        if (ranks != null)
        {
            foreach (var (type, r) in ranks)
            {
                var tiers = new[] { "IRON","BRONZE","SILVER","GOLD","PLATINUM","EMERALD","DIAMOND","MASTER","GRANDMASTER","CHALLENGER" };
                var tier = Array.IndexOf(tiers, r.Tier);
                if (tier < 0) continue;
                int division = Array.IndexOf(new[] { "IV", "III", "II", "I" }, r.Division);
                int points = Math.Min(7, tier) * 400 + Math.Max(0, division) * 100 + r.LeaguePoints;
                var now = DateTime.Now;
                Put("rank", $"{type}-{now:yyyyMMddHHmm}", new RankPoint(now, $"{type} {r.FormattedTier} · {r.LeaguePoints} LP",
                    points, type == "单双排" ? 420 : 440));
            }
        }
        tx.Commit();
    }

    internal AnalysisUsage Usage(string key) => Read<AnalysisUsage>(key,"usage").FirstOrDefault() ?? new();

    public void Clear(string owner)
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "DELETE FROM records WHERE owner=$p";
        cmd.Parameters.AddWithValue("$p", owner);
        lock (BackupLock)
        {
            if (File.Exists(backup))
            {
                using var copy = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = backup, Pooling = false }.ToString());
                copy.Open();
                using var purge = copy.CreateCommand();
                purge.CommandText = cmd.CommandText;
                purge.Parameters.AddWithValue("$p",owner);
                purge.ExecuteNonQuery();
            }
            cmd.ExecuteNonQuery();
        }
    }

    private List<T> Read<T>(string? owner, string kind,CancellationToken token=default) where T : class
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT payload FROM records WHERE kind=$k" + (owner == null ? "" : " AND owner=$p");
        if (owner != null) cmd.Parameters.AddWithValue("$p", owner);
        cmd.Parameters.AddWithValue("$k", kind);
        return ReadRows<T>(cmd,token);
    }

    private static List<T> ReadRows<T>(SqliteCommand cmd,CancellationToken token=default) where T:class
    {
        using var reader = cmd.ExecuteReader();
        var list = new List<T>();
        while (reader.Read())
        {
            token.ThrowIfCancellationRequested();
            try
            {
                if (JsonConvert.DeserializeObject<T>(reader.GetString(0)) is T item) list.Add(item);
            }
            catch (JsonException) { System.Diagnostics.Trace.WriteLine("档案中存在损坏记录，已跳过"); }
        }
        return list;
    }

    public List<Profile> Accounts() => Read<Profile>(null, "profile");
    public ArchiveData Load(string key,CancellationToken token=default)
    {
        token.ThrowIfCancellationRequested();
        var teams = Read<Roster>(key, "roster",token).ToDictionary(x => x.Match);
        return new(Read<Game>(key, "game",token).Select(g => teams.GetValueOrDefault(g.Id)?.Attach(g) ?? g)
            .Order(ArchiveDelta.GameOrder).ToList(),
        Read<Note>(key, "note").ToDictionary(n => n.Id), Read<RankPoint>(key, "rank").OrderBy(r => r.At).ToList(),
        Read<Layout>(key, "layout").FirstOrDefault() ?? new());
    }
}
