using Microsoft.Data.Sqlite;
using Newtonsoft.Json;

namespace League.Insights;

internal sealed partial class Archive
{
    // Keep the version-1 records format readable by 5.0 during rollback.
    private static void MigrateFeatures(SqliteCommand sql)
    {
        sql.CommandText="CREATE TABLE IF NOT EXISTS feature_schema(name TEXT PRIMARY KEY,version INTEGER NOT NULL) WITHOUT ROWID";
        sql.ExecuteNonQuery();
        sql.CommandText="SELECT version FROM feature_schema WHERE name='workspace'";
        long version=Convert.ToInt64(sql.ExecuteScalar());
        if(version>2) throw new InvalidDataException("工作区版本过高，请使用新版程序。");
        if(version<1)
        {
            sql.CommandText="""
                CREATE INDEX IF NOT EXISTS archive_account_kind ON records(owner,kind);
                INSERT INTO feature_schema VALUES('workspace',1);
                """;
            sql.ExecuteNonQuery();
        }
        if(version<2)
        {
            sql.CommandText="""
                CREATE INDEX IF NOT EXISTS archive_review_match ON records(owner, CAST(id AS INTEGER)) WHERE kind='review';
                UPDATE feature_schema SET version=2 WHERE name='workspace';
                """;
            sql.ExecuteNonQuery();
        }
    }

    internal ArchiveData FirstView(string owner)
    {
        var games=Page(owner,0,61);
        bool partial=games.Count>60;
        if(partial) games.RemoveAt(60);
        string ids=JsonConvert.SerializeObject(games.Select(g=>g.Id.ToString()));
        var teams=ByIds<Roster>(owner,"roster",ids).ToDictionary(r=>r.Match);
        return new(games.Select(g=>teams.GetValueOrDefault(g.Id)?.Attach(g) ?? g).ToList(),
            ReadNotes(owner),Read<RankPoint>(owner,"rank").OrderBy(r=>r.At).ToList(),
            Read<Layout>(owner,"layout").FirstOrDefault() ?? new(),partial);
    }

    internal Dictionary<string,Note> ReadNotes(string key)=>Read<Note>(key,"note").ToDictionary(n=>n.Id);

    internal static ArchiveData FinishView(ArchiveData loaded,ArchiveData current)
    {
        if(!current.Partial) return current;
        return new ArchiveDelta(current.Games,current.Ranks).Apply(loaded) with {Notes=current.Notes,Layout=current.Layout};
    }
}
