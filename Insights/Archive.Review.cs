using Newtonsoft.Json;

namespace League.Insights;

internal sealed record ReviewPlan(DateTime Started, int Queue, string Role, int HeroId, CoachStat Stat)
{
    internal static ReviewPlan From(PracticePlan p) => new(p.Started, p.Queue, p.Role, p.HeroId, p.Stat);
}

internal enum DeathReason { 视野不足, 站位靠前, 追击过深, 被抓, 技能失误, 团战进场, 换资源, 其他 }

internal sealed record ReviewMark(int Second, string Label, MomentKind? Kind = null, DeathReason? Cause = null)
{
    public override string ToString() => $"{Timeline.Clock(Second)}    " +
        (Cause.HasValue ? $"死亡分类    {Cause}" : Kind.HasValue ? $"收藏 · {Kind}    {Label}" : $"书签    {Label}");
}

internal sealed record ReviewTask(string Text, bool Done = false)
{
    public override string ToString() => $"{(Done ? "已完成" : "待复盘")}    {Text}";
}

internal sealed record ReviewJournal(long Match, string Note, ReviewPlan? Plan, ReviewMark[] Marks, ReviewTask[] Tasks)
{
    internal static ReviewJournal Empty(long match) => new(match, "", null, [], []);
    internal bool Valid(Game game) => Match == game.Id && Note is { Length: <= 8000 } &&
        Marks is { Length: <= 500 } && Tasks is { Length: <= 200 } &&
        Marks.All(m => m?.Label is { Length: <= 500 } && m.Second >= 0 && m.Second <= game.Seconds &&
            (!m.Kind.HasValue || Enum.IsDefined(m.Kind.Value)) &&
            (!m.Cause.HasValue || (m.Kind == MomentKind.死亡 && Enum.IsDefined(m.Cause.Value)))) &&
        Tasks.All(t => t?.Text is { Length: > 0 and <= 200 });
}

internal sealed partial class Archive
{
    internal HashSet<long> LinkedReviews(Profile profile, PracticePlan plan)
    {
        var key = ReviewPlan.From(plan);
        return Read<ReviewJournal>(profile.Key, "review").Where(r => r.Plan == key).Select(r => r.Match).ToHashSet();
    }

    internal ReviewJournal ReadReview(Profile profile, Game game)
    {
        if (!OwnsMatch(profile, game)) throw new InvalidDataException("无法确认本局所属账号。");
        using var db = Open();
        using var sql = db.CreateCommand();
        sql.CommandText = "SELECT payload FROM records WHERE owner=$p AND kind='review' AND id=$id";
        sql.Parameters.AddWithValue("$p", profile.Key);
        sql.Parameters.AddWithValue("$id", game.Id.ToString());
        if (sql.ExecuteScalar() is not string text) return ReviewJournal.Empty(game.Id);
        var row = JsonConvert.DeserializeObject<ReviewJournal>(text);
        return row != null && row.Valid(game) ? row : throw new InvalidDataException("私人复盘记录损坏。");
    }

    internal void StoreReview(Profile profile, Game game, ReviewJournal journal)
    {
        if (!OwnsMatch(profile, game) || !journal.Valid(game)) throw new InvalidDataException("无法保存此复盘。");
        using var db = Open();
        using var tx = db.BeginTransaction();
        using var sql = db.CreateCommand();
        sql.Transaction = tx;
        sql.Parameters.AddWithValue("$p", profile.Key);
        sql.Parameters.AddWithValue("$id", game.Id.ToString());
        sql.CommandText = "SELECT payload FROM records WHERE owner=$p AND kind='game' AND id=$id";
        if (sql.ExecuteScalar() is not string payload || JsonConvert.DeserializeObject<Game>(payload) is not Game saved ||
            (saved.Id, saved.OwnerId, saved.Platform, saved.Seconds) != (game.Id, game.OwnerId, game.Platform, game.Seconds))
            throw new InvalidDataException("对局档案已变更，请重新打开。");
        if (journal.Note == "" && journal.Plan == null && journal.Marks.Length + journal.Tasks.Length == 0)
            sql.CommandText = "DELETE FROM records WHERE owner=$p AND kind='review' AND id=$id";
        else
        {
            sql.CommandText = "INSERT OR REPLACE INTO records(owner,kind,id,payload) VALUES($p,'review',$id,$data)";
            sql.Parameters.AddWithValue("$data", JsonConvert.SerializeObject(journal));
        }
        sql.ExecuteNonQuery();
        tx.Commit();
    }

    internal List<(Game Game, ReviewTask Task)> ReviewTasks(Profile profile, IReadOnlyList<Game> games)
    {
        var byMatch = games.Where(g => OwnsMatch(profile, g)).DistinctBy(g => g.Id).ToDictionary(g => g.Id);
        return Read<ReviewJournal>(profile.Key, "review")
            .Where(r => byMatch.TryGetValue(r.Match, out var g) && r.Valid(g))
            .SelectMany(r => r.Tasks.Select(t => (Game: byMatch[r.Match], Task: t)))
            .OrderBy(row => row.Task.Done).ThenByDescending(row => row.Game.At).ToList();
    }
}
