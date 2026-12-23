namespace League.Insights;

internal sealed record AbilityAxis(string Name, string Metric, double? Mean, double? Score, Game[] Games)
{
    internal string Value => Mean?.ToString("0.##") ?? "—";
}

internal sealed record AbilityStage(string Name, Game[] Games, AbilityAxis[] Axes, double? Spread)
{
    internal string Dates => Games.Length == 0 ? "无对局" : $"{Games[^1].At:yyyy.MM.dd} – {Games[0].At:yyyy.MM.dd}";
    internal double? Rating => Axes.Count(a => a.Score != null) >= 3 ? Axes.Average(a => a.Score) : null;
    internal string Grade => Rating switch { >=60 => "高于个人常态", >=40 => "接近个人常态", >=0 => "低于个人常态", _ => "样本不足" };
    internal AbilityAxis? Weakness => Rating.HasValue ? Axes.Where(a => a.Score < 40).MinBy(a => a.Score) : null;
    internal bool Comparable(AbilityStage other) => Rating != null && other.Rating != null &&
        Axes.Where(a => a.Score.HasValue).Select(a=>a.Name).SequenceEqual(other.Axes.Where(a=>a.Score.HasValue).Select(a=>a.Name));
    internal double? Change(AbilityStage? prior) => prior != null && Comparable(prior) ? Rating - prior.Rating : null;
    public override string ToString() => $"{Name}  ·  {Games.Length} 场  ·  {Rating?.ToString("0.#") ?? "—"}";
}

internal sealed record AbilityHistory(int Queue, string Role, string Platform, int Total, AbilityStage Current,
    AbilityStage Prior, AbilityStage? Best, AbilityStage[] Seasons)
{
    public override string ToString() => $"{League.Models.GameMod.GetModeName(Queue)}  ·  {Role}  ·  {Platform}  ·  {Total} 场";

    private sealed record Measure(string Name,string Metric,Func<Game,double?> Read,bool Lower=false);
    private static readonly Measure[] Measures =
    [
        new("对线","15 分经济差",g => g.Seconds >= 900 ? g.GoldDiffAt15 : null),
        new("生存","死亡 / 30 分",g => Coach.Read(CoachStat.每30分钟死亡,g),true),
        new("参团","参团 %",g => Coach.Read(CoachStat.参团率,g)*100),
        new("视野","分均视野",g => Coach.Read(CoachStat.分均视野分,g)),
        new("输出","伤害占比 %",g => g.DamageShare is >=0 and <=1 ? g.DamageShare*100 : null),
        new("运营","分均目标伤害",g => g.Objectives >=0 ? g.Objectives : null)
    ];

    internal static AbilityHistory[] Build(IEnumerable<Game> games, SeasonMark[] marks, DateTime now)
    {
        var valid = games.Where(g => Game.Known(g.OwnerId) && g.Id>0 && g.At>default(DateTime) && g.At<=now &&
            g.Seconds is >=300 and <=21600 && g.Queue>0 && g.Kills>=0 && g.Deaths>=0 && g.Assists>=0 &&
            g.Role is "上路" or "打野" or "中路" or "下路" or "辅助").ToArray();
        if (valid.Select(g=>g.OwnerId).Distinct().Skip(1).Any()) return [];
        return valid.OrderByDescending(g=>g.At).ThenByDescending(g=>g.Id).DistinctBy(g=>(g.Platform,g.Id))
            .GroupBy(g=>(g.Platform,g.Queue,g.Role)).OrderByDescending(group=>group.Count())
            .Select(group=>Analyze(group.ToArray(),marks,now)).ToArray();
    }

    private static AbilityHistory Analyze(Game[] rows,SeasonMark[] marks,DateTime now)
    {
        // All periods share the same personal reference distribution. Ties get their midpoint.
        var ranks = Measures.Select(m =>
        {
            var values = rows.Select(m.Read).OfType<double>().Where(double.IsFinite).Order().ToArray();
            int seen = 0;
            var scores = new Dictionary<double,double>();
            foreach (var tie in values.GroupBy(x=>x))
            {
                double rank = (seen + tie.Count()/2d)*100 / values.Length;
                scores[tie.Key] = m.Lower ? 100-rank : rank;
                seen += tie.Count();
            }
            return (Measure:m, Scores:scores, N:values.Length);
        }).ToArray();

        AbilityStage Stage(string name,Game[] sample)
        {
            var axes = ranks.Select(r =>
            {
                var games = sample.Where(g=>r.Measure.Read(g) is double x && double.IsFinite(x)).ToArray();
                var mean = games.Average(r.Measure.Read);
                double? score = games.Length>=5 && r.N>=10 ? games.Average(g=>r.Scores[r.Measure.Read(g)!.Value]) : null;
                return new AbilityAxis(r.Measure.Name,r.Measure.Metric,mean,score,games);
            }).ToArray();
            double? spread = null;
            if (sample.Length>=5)
            {
                double mean = sample.Average(g=>g.Kda);
                spread = Math.Sqrt(sample.Average(g=>Math.Pow(g.Kda-mean,2)));
            }
            return new(name,sample,axes,spread);
        }

        int n = Math.Min(20,rows.Length<10 ? rows.Length : rows.Length/2);
        var current = Stage("近期", rows[..n]);
        var prior = Stage("上期", rows[n..(n*2 <= rows.Length ? n*2 : n)]);
        var best = rows.Chunk(10).Where(group=>group.Length==10)
            .Select(group=>Stage("历史最佳阶段",group)).Where(current.Comparable).MaxBy(stage=>stage.Rating);
        var seasons = Career.Seasons(rows,[],marks,now).Select(s=>Stage(s.Name,s.Games)).ToArray();
        return new(rows[0].Queue,rows[0].Role,rows[0].Platform,rows.Length,current,prior,best,seasons);
    }
}
