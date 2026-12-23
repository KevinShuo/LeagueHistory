using Microsoft.Data.Sqlite;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System.Globalization;
using System.Text;

namespace League.Insights;

internal sealed record ArchiveDelta(List<Game> Games, List<RankPoint>? Ranks)
{
    internal ArchiveData Apply(ArchiveData current)
    {
        if (Games.Count == 0) return Ranks == null ? current : current with { Ranks=Ranks };
        // Both the live snapshot and a completed background load are newest first.
        // Sorting only the delta avoids shifting the whole archive for each arrival.
        var byId = new Dictionary<long,Game>();
        foreach (var row in Games) byId[row.Id] = row;
        var pending = byId.Values.Order(GameOrder).ToArray();
        var merged = new List<Game>(current.Games.Count + pending.Length);
        int i = 0;
        foreach (var row in current.Games)
        {
            if (byId.ContainsKey(row.Id)) continue;
            while (i < pending.Length && GameOrder.Compare(pending[i],row) < 0) merged.Add(pending[i++]);
            merged.Add(row);
        }
        while (i < pending.Length) merged.Add(pending[i++]);
        return current with { Games=merged, Ranks=Ranks ?? current.Ranks };
    }

    internal static readonly IComparer<Game> GameOrder = Comparer<Game>.Create((a,b) =>
        a.At == b.At ? b.Id.CompareTo(a.Id) : b.At.CompareTo(a.At));
}

internal sealed partial class Archive
{
    private const string SortKey = "CASE WHEN json_valid(payload) THEN json_extract(payload,'$.At') END DESC, CAST(id AS INTEGER) DESC";

    internal string StorageInfo()
    {
        var live = new FileInfo(new SqliteConnectionStringBuilder(connection).DataSource);
        var copy = new FileInfo(backup);
        return $"全部档案 {live.Length/1048576d:0.0} MB    ·    快照 {(copy.Exists?copy.Length:0)/1048576d:0.0} MB";
    }

    internal List<Game> Page(string owner,int offset,int take)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        if (take is < 1 or > 500) throw new ArgumentOutOfRangeException(nameof(take));
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = $"""
            WITH page AS MATERIALIZED (
                SELECT id,played FROM game_dates WHERE owner=$p
                ORDER BY played DESC,CAST(id AS INTEGER) DESC LIMIT $take OFFSET $skip
            )
            SELECT payload FROM page CROSS JOIN records r
            WHERE r.owner=$p AND r.kind='game' AND r.id=page.id
            ORDER BY page.played DESC, CAST(page.id AS INTEGER) DESC
            """;
        cmd.Parameters.AddWithValue("$p",owner);
        cmd.Parameters.AddWithValue("$take",take);
        cmd.Parameters.AddWithValue("$skip",offset);
        return ReadRows<Game>(cmd);
    }

    private List<T> ByIds<T>(string owner,string kind,string ids) where T:class
    {
        using var db=Open();
        using var cmd=db.CreateCommand();
        cmd.CommandText = "SELECT payload FROM records WHERE owner=$p AND kind=$k AND id IN (SELECT value FROM json_each($ids))";
        cmd.Parameters.AddWithValue("$p",owner);
        cmd.Parameters.AddWithValue("$k",kind);
        cmd.Parameters.AddWithValue("$ids",ids);
        return ReadRows<T>(cmd);
    }

    internal ArchiveDelta Delta(string owner, IEnumerable<long> changed, bool ranks)
    {
        var ids = JsonConvert.SerializeObject(changed.Distinct().Select(id=>id.ToString(CultureInfo.InvariantCulture)));
        List<Game> games = [];
        if (ids != "[]")
        {
            var parties = ByIds<Roster>(owner,"roster",ids).ToDictionary(r=>r.Match);
            games = ByIds<Game>(owner,"game",ids).Select(g=>parties.GetValueOrDefault(g.Id)?.Attach(g) ?? g).ToList();
        }
        return new(games,ranks ? Read<RankPoint>(owner,"rank").OrderBy(r=>r.At).ToList() : null);
    }

    private string OutputPath(string destination)
    {
        var file = Path.GetFullPath(destination);
        var live = new SqliteConnectionStringBuilder(connection).DataSource;
        if (new[]{live,backup}.Any(path => string.Equals(file,Path.GetFullPath(path),StringComparison.OrdinalIgnoreCase)))
            throw new IOException("不能覆盖正在使用的档案或每日备份。");
        return file;
    }

    internal void ExportDatabase(string destination)
    {
        if (!Path.GetExtension(destination).Equals(".db",StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("请指定 .db 备份文件");
        var file=OutputPath(destination);
        var stage=file+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            using (var source=Open())
            using (var target=new SqliteConnection(new SqliteConnectionStringBuilder { DataSource=stage, Pooling=false }.ToString()))
            {
                target.Open();
                source.BackupDatabase(target);
                if (!Valid(target)) throw new InvalidDataException("备份校验失败");
            }
            File.Move(stage,file,true);
        }
        finally { if(File.Exists(stage)) File.Delete(stage); }
    }

    // Import rows, never the external database schema. Existing rows always win.
    internal int Merge(string file)
    {
        using var source=new SqliteConnection(new SqliteConnectionStringBuilder
            { DataSource=OutputPath(file), Mode=SqliteOpenMode.ReadOnly, Pooling=false }.ToString());
        source.Open();
        if (!Valid(source)) throw new InvalidDataException("无效的联盟视界档案");
        return ImportRows(source,false);
    }

    private int ImportRows(SqliteConnection source,bool restore)
    {
        using var read=source.CreateCommand();
        read.CommandText="SELECT owner,kind,id,payload FROM records ORDER BY owner,kind,id";
        using var reader=read.ExecuteReader();
        using var db=Open();
        using var tx=db.BeginTransaction();
        using var insert=db.CreateCommand();
        insert.Transaction=tx;
        insert.CommandText="INSERT OR IGNORE INTO records(owner,kind,id,payload) VALUES($p,$k,$i,$v)";
        var args = new[] {"$p","$k","$i","$v"}.Select(s=>insert.Parameters.Add(s,SqliteType.Text)).ToArray();
        int count=0;
        while (reader.Read())
        {
            string owner=reader.GetString(0), kind=reader.GetString(1), id=reader.GetString(2);
            if (!restore && kind == "history") continue; // Source page offsets may not match the merged history.
            string payload=reader.GetString(3);
            ValidateImport(owner,kind,id,payload);
            args[0].Value=owner; args[1].Value=kind; args[2].Value=id; args[3].Value=payload;
            count+=insert.ExecuteNonQuery();
        }
        tx.Commit();
        return count;
    }

    private static void ValidateImport(string owner,string kind,string id,string payload)
    {
        if (owner.Split('/') is not [var server,var puuid] || !Game.Known(server) || !Game.Known(puuid) ||
            payload.Length > 16*1024*1024) throw new InvalidDataException("无效的档案记录");
        var item=JToken.Parse(payload);
        bool valid=kind switch
        {
            "profile" => item.ToObject<Profile>()?.Key == owner && id.Length==0,
            "game" => item.ToObject<Game>() is { Id: > 0, Peers:not null } game && game.Id.ToString()==id && game.OwnerId==puuid,
            "roster" => item.ToObject<Roster>() is { Members:not null } team && team.Match.ToString()==id && team.Members.Contains(puuid),
            "note" => item.ToObject<Note>()?.Id==id && Game.Known(id),
            "goals" => id.Length==0 && item.ToObject<Goals>() != null,
            "usage" => id.Length==0 && item.ToObject<AnalysisUsage>() is { Input:>=0,Output:>=0,Cost:>=0,Unpriced:>=0 },
            "history" => id.Length==0 && item.ToObject<HistoryPoint>() is { Next:>=0 },
            "layout" => id.Length==0 && item.ToObject<Layout>() != null,
            "collection" => id.Length==0 && item.ToObject<ChampionSkin.CollectionPlans>() != null,
            "rank" => item.ToObject<RankPoint>() != null,
            "conversation" => item.ToObject<Conversation>() is { Valid:true } chat && chat.Id.ToString("N")==id,
            "checkpoint" => item.ToObject<CoachMemory>() is { Valid:true } memory && memory.Id.ToString("N")==id,
            "seasons" => item.ToObject<SeasonMark[]>() != null,
            "timeline" => item["Match"]?.Value<string>("Owner")==puuid && item["Match"]?.Value<long>("Id").ToString()==id &&
                item.ToObject<Timeline>() is { } timeline && timeline.ValidCache(),
            "review" => item.ToObject<ReviewJournal>() is { Match:>0,Marks:not null,Tasks:not null } review && review.Match.ToString()==id,
            "draft" => id.Length==0 && item.ToObject<DraftPreset[]>()?.All(x=>x is { Valid:true })==true,
            _ => false
        };
        if (!valid) throw new InvalidDataException("不支持或不匹配的档案记录");
    }

    internal void ExportStats(string owner,string destination,bool csv)
    {
        if (!Path.GetExtension(destination).Equals(csv?".csv":".json",StringComparison.OrdinalIgnoreCase) ||
            Path.GetFileName(destination).Equals("LeagueConfig.json",StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("请选择新的统计文件");
        var file=OutputPath(destination);
        var stage=file+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            using (var db=Open())
            using (var tx=db.BeginTransaction(deferred:true))
            using (var cmd=db.CreateCommand())
            using (var output = new StreamWriter(stage,false,new UTF8Encoding(csv)))
            {
                cmd.Transaction=tx;
                cmd.CommandText=$"SELECT payload FROM records WHERE owner=$p AND kind='game' ORDER BY {SortKey}";
                cmd.Parameters.AddWithValue("$p",owner);
                using var reader=cmd.ExecuteReader();
                output.WriteLine(csv ? "时间,队列,英雄,分路,版本,时长秒,胜负,击杀,死亡,助攻,参团率,分均补刀" : "[");
                bool first=true;
                while(reader.Read())
                {
                    var g=JsonConvert.DeserializeObject<Game>(reader.GetString(0)) ?? throw new InvalidDataException();
                    var row=new { g.At,g.Queue,g.Hero,g.Role,g.Patch,g.Seconds,g.Win,g.Kills,g.Deaths,g.Assists,g.Participation,g.CsMin };
                    if (csv) output.WriteLine(string.Join(",",JObject.FromObject(row).Properties().Select(p=>CsvField((JValue)p.Value))));
                    else output.WriteLine((first ? "" : ",")+JsonConvert.SerializeObject(row));
                    first=false;
                }
                if (!csv) output.WriteLine("]");
            }
            File.Move(stage,file,true);
        }
        finally { if(File.Exists(stage)) File.Delete(stage); }
    }

    private static string CsvField(JValue cell)
    {
        var text=cell.Value is DateTime time ? time.ToString("yyyy-MM-dd HH:mm:ss") :
            Convert.ToString(cell.Value,CultureInfo.InvariantCulture) ?? "";
        if (cell.Type==JTokenType.String && text.TrimStart().FirstOrDefault() is '=' or '+' or '-' or '@') text="'"+text;
        return "\"" + text.Replace("\"","\"\"") + "\"";
    }
}
