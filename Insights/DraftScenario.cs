namespace League.Insights;

// These rules describe visible kits. A missing tag is not evidence of a weakness.
internal sealed record DraftPressure(string Threat, string Answer, string[] Enemies, string[] Allies, string Prompt)
{
    private static readonly (string Threat,string Answer,string Prompt)[] Rules =
    [
        ("开团","保护","留解控或保人技能，后排错开站位"),
        ("前排","持续输出","确认持续输出的位置，避免同时交完爆发"),
        ("持续输出","开团","先布置侧翼视野，再寻找接近后排的机会"),
        ("爆发","反手","进场前确认反手技能和队友距离"),
        ("推进","清线","争夺资源前先处理兵线"),
        ("单带","清线","边线提前布置视野，保留回防人手"),
        ("后期","前期","提前安排先锋和小龙附近的视野")
    ];

    internal bool Covered => Allies.Length > 0;
    internal string Summary => $"{Threat} · {string.Join("、",Enemies)}    →    {Answer} · " +
        (Covered ? string.Join("、",Allies) : "待确认") + $"    {Prompt}";

    internal static DraftPressure[] Read(IEnumerable<int> allies, IEnumerable<int> enemies,
        Func<int,string[]> abilities, Func<int,string> name)
    {
        string[] Sources(IEnumerable<int> ids,string key) => ids.Where(id => id > 0).Distinct()
            .Where(id => abilities(id).Contains(key)).Select(name).ToArray();
        return Rules.Select(rule => new DraftPressure(rule.Threat,rule.Answer,
                Sources(enemies,rule.Threat),Sources(allies,rule.Answer),rule.Prompt))
            .Where(item => item.Enemies.Length > 0)
            .OrderBy(item => item.Covered).ThenByDescending(item => item.Enemies.Length).ToArray();
    }
}

internal sealed record DraftScenario(DraftFit Points, int FormGames, int DuelGames, int PartnerGames,
    string Added, string Lost, string Answers, string Pending, bool Known)
{
    internal static string Labels(string[] names) => names.Length == 0 ? "—" : string.Join("、",names);
    internal string Samples => $"{FormGames} / {DuelGames} / {PartnerGames}";
    internal string Changes => !Known ? "基础特征不足" : Added == "—" && Lost == "—" ? "覆盖类型不变" :
        Added == "—" ? $"失去 {Lost}" : Lost == "—" ? $"补入 {Added}" : $"补入 {Added}    失去 {Lost}";
    internal string Response => $"可应对 {Answers}    仍待确认 {Pending}";

    internal static DraftScenario Create(DraftFit points, int n, int duel, int partner, DraftCoverage current,
        DraftCoverage after, string[] tags, DraftPressure[] threats)
    {
        bool known = tags.Any(DraftCoverage.Types.Contains);
        string[] Changes(DraftCoverage from,DraftCoverage to) => known
            ? DraftCoverage.Types.Where(t => from.Counts[t] == 0 && to.Counts[t] > 0).ToArray() : [];
        return new(points,n,duel,partner,Labels(Changes(current,after)),Labels(Changes(after,current)),
            Labels(threats.Where(t => tags.Contains(t.Answer)).Select(t => t.Threat).ToArray()),
            Labels(threats.Where(t => after.Counts[t.Answer] == 0).Select(t => t.Threat).ToArray()),known);
    }
}
