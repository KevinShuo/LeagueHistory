using Newtonsoft.Json;
using League.Models;

namespace League.Insights;

// A memory is a local checkpoint, not a copy of the conversation or a model prompt.
internal sealed record CoachMemory(Guid Id, DateTime Saved, int Queue, string Role, int Hero,
    CoachStat Stat, double Baseline, long[] Matches)
{
    [JsonIgnore] internal bool Valid => Id != Guid.Empty && Saved > DateTime.MinValue && Queue > 0 && Hero >= 0 &&
        Role is "上路" or "打野" or "中路" or "下路" or "辅助" && Enum.IsDefined(Stat) &&
        !(Role == "辅助" && Stat == CoachStat.分均补刀) &&
        double.IsFinite(Baseline) && Baseline >= 0 && (Stat != CoachStat.参团率 || Baseline <= 1) &&
        Matches is { Length: >= 3 and <= 20 } && Matches.All(i => i > 0) && Matches.Distinct().Count() == Matches.Length;

    internal string Label => $"{GameMod.GetModeName(Queue)} · {Role} · {(Hero == 0 ? "全部英雄" : $"英雄 #{Hero}")} · {Stat}";
    public override string ToString() => $"{Saved:yyyy-MM-dd HH:mm}    {Label}";

    private static IEnumerable<Game> Eligible(Profile p,IEnumerable<Game> games,int queue,string role,int hero,CoachStat stat,DateTime through)
        => games.Where(g => g.Queue == queue && g.Role == role && (hero == 0 || hero == g.ChampionId) &&
            g.Id > 0 && g.Seconds is >= 300 and <= 21600 && g.At > DateTime.MinValue &&
            (through-g.At).TotalSeconds >= g.Seconds && Game.Known(g.OwnerId) &&
            p.Key.EndsWith("/"+g.OwnerId,StringComparison.Ordinal) && Coach.Read(stat,g) != null)
            .Order(ArchiveDelta.GameOrder).DistinctBy(g => g.Id);

    internal static CoachMemory? Capture(Profile p,IEnumerable<Game> source,int queue,string role,int hero,CoachStat stat,DateTime now)
    {
        var rows = Eligible(p,source,queue,role,hero,stat,now).Take(20).ToArray();
        if (rows.Length < 3) return null;
        var memory = new CoachMemory(Guid.NewGuid(),now,queue,role,hero,stat,
            rows.Average(g => Coach.Read(stat,g)!.Value),rows.Select(g => g.Id).ToArray());
        return memory.Valid ? memory : null;
    }

    internal Game[] Since(Profile p,IEnumerable<Game> source,DateTime through) =>
        Eligible(p,source,Queue,Role,Hero,Stat,through).Where(g => g.At >= Saved && !Matches.Contains(g.Id))
            .Take(20).ToArray();

    internal string Describe(Game[] rows)
    {
        string Value(double n) => Stat == CoachStat.参团率 ? n.ToString("P1") : n.ToString("0.##");
        var header = $"{this}\n记录时  {Value(Baseline)}（{Matches.Length} 场）";
        if (rows.Length < 3) return $"{header}    ·    新增 {rows.Length} 场，满 3 场再评估。";
        double mean = rows.Average(g => Coach.Read(Stat,g)!.Value);
        double change = mean-Baseline;
        string direction = Math.Abs(change)<1e-9 ? "持平" : (Stat == CoachStat.每30分钟死亡 ? change<0 : change>0) ? "改善" : "回落";
        var delta = Stat == CoachStat.参团率 ? $"{change*100:+0.0;-0.0;0} 个百分点" : $"{change:+0.##;-0.##;0}";
        return $"{header}    →    记录后  {Value(mean)}（最近 {rows.Length} 场）    {direction}  {delta}\n" +
            new CoachMetric(Stat,mean,rows.Length,Baseline,Matches.Length).Practice;
    }
}

internal sealed partial class Archive
{
    internal List<CoachMemory> Memories(string owner) => Read<CoachMemory>(owner,"checkpoint")
        .Where(m => m.Valid).OrderByDescending(m => m.Saved).ToList();

    internal void Remember(Profile p,CoachMemory memory)
    {
        if (!memory.Valid) throw new InvalidDataException("无效的训练基线。");
        using var db = Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            INSERT INTO records(owner,kind,id,payload)
            SELECT $p,'checkpoint',$id,$payload WHERE EXISTS
            (SELECT 1 FROM records WHERE owner=$p AND kind='profile')
            """;
        cmd.Parameters.AddWithValue("$p",p.Key);
        cmd.Parameters.AddWithValue("$id",memory.Id.ToString("N"));
        cmd.Parameters.AddWithValue("$payload",JsonConvert.SerializeObject(memory));
        if (cmd.ExecuteNonQuery()!=1) throw new InvalidDataException("档案已移除。");
    }

    internal void Forget(Profile p,Guid id)
    {
        void Delete(Microsoft.Data.Sqlite.SqliteConnection db)
        {
            using var cmd=db.CreateCommand();
            cmd.CommandText="DELETE FROM records WHERE owner=$p AND kind='checkpoint' AND id=$id";
            cmd.Parameters.AddWithValue("$p",p.Key);
            cmd.Parameters.AddWithValue("$id",id.ToString("N"));
            cmd.ExecuteNonQuery();
        }
        lock (BackupLock)
        {
            if (File.Exists(backup))
            {
                using var copy = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
                    { DataSource=backup, Pooling=false }.ToString());
                copy.Open();
                Delete(copy);
            }
            using var live = Open();
            Delete(live);
        }
    }
}
