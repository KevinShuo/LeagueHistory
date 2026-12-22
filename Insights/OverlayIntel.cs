using League.Models;
using Newtonsoft.Json.Linq;
using System.Net;
using System.Text.RegularExpressions;

namespace League.Insights;

internal static class OverlayIntel
{
    private static string Plain(string? text)
    {
        var clean = Regex.Replace(WebUtility.HtmlDecode(text ?? ""),@"<br\s*/?>","\r\n",RegexOptions.IgnoreCase);
        return Regex.Replace(clean,"<[^>]+>","").Trim();
    }

    internal static string Guide(Champion champion,JObject? resource)
    {
        if (!int.TryParse(resource?["id"]?.ToString(),out int id) || id != champion.Id) resource = null;
        string roles = string.Join(" / ",champion.Roles.Select(role => role.ToLowerInvariant() switch
        {
            "mage" => "法师", "fighter" => "战士", "tank" => "坦克", "marksman" => "射手",
            "support" => "辅助", "assassin" => "刺客", _ => role
        }));
        var lines = new List<string>
        {
            $"{champion.Name}   {Plain(resource?["title"]?.ToString())}   {roles}".Trim(),
            Plain(champion.Description), Plain(resource?["shortBio"]?.ToString())
        };
        void Add(string key,JObject spell)
        {
            string name = Plain(spell["name"]?.ToString());
            string description = Plain(spell["description"]?.ToString());
            if (name.Length > 0 || description.Length > 0) lines.Add($"{key}   {name}\r\n{description}".Trim());
        }
        if (resource?["passive"] is JObject passive) Add("被动",passive);
        if (resource?["spells"] is JArray spells)
            foreach (var spell in spells.OfType<JObject>())
            {
                string key = spell["spellKey"]?.ToString().ToUpperInvariant() ?? "";
                Add(key is "Q" or "W" or "E" or "R" ? key : "技能",spell);
            }
        if (lines.Count == 3) lines.Add("暂无技能说明。连接客户端后重新查询。");
        return string.Join("\r\n\r\n",lines.Where(s => s.Length > 0).Distinct());
    }

    internal static IEnumerable<Game> Encounters(ArchiveData archive,string player) => Game.Known(player)
        ? archive.Meetings(player).Select(e => e.Game).Where(g => g.Id > 0).DistinctBy(g => g.Id).OrderByDescending(g => g.At)
        : [];

    internal static int Next(Layout layout,Rectangle area)
    {
        var plans = OverlayPlan.Resolve(layout,area);
        int current = Math.Clamp(layout.Slot,0,plans.Length-1);
        for (int i = 1; i < plans.Length; i++)
        {
            int next = (current+i)%plans.Length;
            if (plans[next].Parts.Take(plans[next].ModuleCount).Any(p => p.Visible)) return next;
        }
        return current;
    }

    internal static bool Pinned(Layout layout,string foreground,IEnumerable<string> monitors) =>
        layout.PinSecondary && !string.IsNullOrEmpty(layout.Monitor) && layout.Monitor != foreground &&
        monitors.Contains(layout.Monitor);
}
