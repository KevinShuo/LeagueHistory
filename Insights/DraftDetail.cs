namespace League.Insights;

internal sealed record DraftMember(int Id, string Name, int Games, int Wins, int Recent, int Mastery,
    bool Available, string Roles, DraftRow? Candidate)
{
    internal string Tier => Games switch
    {
        0 => Mastery > 0 ? "仅熟练度" : "仅计划",
        >= 5 when Recent == 0 => "近期少用",
        >= 10 => "主力",
        >= 5 => "常用",
        _ => "备选"
    };
}

internal sealed record DraftPair(int Pick, int Other, int Count, int Wins, string Duo)
{
    public string Sample => $"{Wins}/{Count}" + (Count < 5 ? " *" : $" · {100d * Wins / Count:F0}%");
    internal double Offset => (Wins - Count * .5)/(Count + 6);
}

internal sealed record DraftDetail(DraftMember[] Pool, DraftPair[] Duels, DraftPair[] Partners,
    Dictionary<int,string> Names, Lazy<DraftBacktest> Replay, int[] Opponents, DraftStrategy Strategy)
{
    public DraftBacktest Backtest => Replay.Value;
    public DraftPair? Best => Partners.FirstOrDefault(p => p.Count >= 5 && p.Wins * 2 > p.Count);
    public string Name(int id) => Names.GetValueOrDefault(id) ?? $"#{id}";
}

internal readonly record struct DraftFit(double Form, double Experience, double Mastery, double Duel,
    double Coverage, double Partner, double Practice)
{
    internal double Raw => Form + Experience + Mastery + Duel + Coverage + Partner + Practice;
    internal int Score => (int)Math.Round(Math.Clamp(50 + Raw,0,100));
    internal string Summary => $"适配分 {Score}/100    50 为起点，非胜率\n" +
        $"表现 {Form:+0.0;-0.0;0}    场次 {Experience:+0.0;-0.0;0}    熟练 {Mastery:+0.0;-0.0;0}    对位 {Duel:+0.0;-0.0;0}\n" +
        $"阵容 {Coverage:+0.0;-0.0;0}    配合 {Partner:+0.0;-0.0;0}    练习 {Practice:+0.0;-0.0;0}";
}
