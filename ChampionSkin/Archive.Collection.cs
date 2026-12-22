using League.ChampionSkin;
using Newtonsoft.Json;

namespace League.Insights;

internal sealed partial class Archive
{
    internal CollectionPlans LoadPlans(string key) => Read<CollectionPlans>(key, "collection").FirstOrDefault() ?? new();

    internal void SavePlans(Profile profile, CollectionPlans plans)
    {
        using var db = Open();
        using var sql = db.CreateCommand();
        sql.CommandTimeout = 2;
        sql.CommandText = """
            INSERT OR REPLACE INTO records (owner,kind,id,payload) VALUES
                ($key,'profile','',$profile), ($key,'collection','',$plans)
            """;
        sql.Parameters.AddWithValue("$key", profile.Key);
        sql.Parameters.AddWithValue("$profile", JsonConvert.SerializeObject(profile));
        sql.Parameters.AddWithValue("$plans", JsonConvert.SerializeObject(plans));
        sql.ExecuteNonQuery();
    }
}
