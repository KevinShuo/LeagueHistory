namespace League.Insights;

internal sealed partial class Archive
{
    internal DraftPreset[] Drafts(string owner) => Read<DraftPreset[]>(owner, "draft")
        .SelectMany(rows => rows).Where(p => p is { Valid: true }).ToArray();

    internal void SaveDrafts(Profile profile, DraftPreset[] rows)
    {
        if (rows.Any(p => !p.Valid)) throw new InvalidDataException("选人方案字段有误");
        SaveCareerRows(profile, "draft", rows, [], default);
    }
}
