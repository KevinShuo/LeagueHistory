using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System.Net.Http.Headers;
using System.Text;

namespace League.Insights;

// The network boundary accepts only this numeric projection. No raw match, profile,
// nickname, roster, timestamps, locally entered notes or API responses enter the archive.
internal static class ReviewAnalysis
{
    private sealed record Measure(string Name, Func<Game, double?> Read, bool Fraction, string Practice);

    private static readonly Measure[] Measures =
    [
        new("伤害占比", g => g.DamageShare, true, "开打前先找安全的输出位置，结束后对比伤害占比和死亡数。"),
        new("经济占比", g => g.GoldShare, true, "回城前确认下一波资源由谁接，比较分均经济和参团率。"),
        new("参团率", g => g.Participation, true, "队友开始抱团时先看距离和人数，决定支援或及时发出撤退信号。"),
        new("分均补刀", g => g.CsMin, false, "下次准备回城时看一眼兵线，记录是否有安全可收的资源。"),
        new("死亡次数", g => g.Deaths, false, "深入前先确认敌方位置和退路，赛后对比死亡次数与参团率。"),
        new("分均经济", g => g.GoldMin, false, "每次回城后提前规划下一处安全资源和支援路线。"),
        new("分均视野分", g => g.VisionMin, false, "进入无视野区域前先与队友会合，再确认下一处视野位置。"),
        new("KDA", g => g.Kda, false, "交位移技能前先确认队友能否跟上，赛后对比参团率和死亡次数。")
    ];

    internal sealed record Metric(string Name, double? Current, double? Mean, int Samples, bool Fraction,
        double? Best = null)
    {
        public string Describe()
        {
            string Format(double? x) => x == null ? "—" : Fraction ? $"{x:P1}" : $"{x:0.##}";
            var value = $"{Name}    {Format(Current)}";
            var best = Best.HasValue ? $"    ·    历史最佳 {Format(Best)}" : "";
            if (Mean is not double mean || Current is not double current) return value + best;
            var delta = (current - mean) * (Fraction ? 100 : 1);
            return $"{value}    ·    均值 {Format(mean)}    ·    {delta:+0.##;-0.##;0}" +
                (Fraction ? " 个百分点" : "") + $"    ({Samples} 场)" + best;
        }
    }

    private static Game[] Previous(Game game, IReadOnlyList<Game> games) =>
        games.Where(x => x.Id != game.Id && x.At < game.At && x.Queue == game.Queue
                && x.OwnerId == game.OwnerId && x.Platform == game.Platform
                && (game.Role is "" or "未知" || game.Role == x.Role))
            .OrderByDescending(x => x.At).DistinctBy(x => x.Id).ToArray();

    private static Metric Describe(Game game, Game[] previous, Measure measure)
    {
        var history = previous.Take(20).Select(measure.Read).OfType<double>().ToArray();
        double? best = measure.Name == "死亡次数" ? previous.Min(measure.Read) : previous.Max(measure.Read);
        return new Metric(measure.Name, measure.Read(game), history.Length > 0 ? history.Average() : null,
            history.Length, measure.Fraction, best);
    }

    internal static Metric[] Compare(Game game, IReadOnlyList<Game> games)
    {
        var previous = Previous(game, games);
        return Measures.Select(m => Describe(game, previous, m)).ToArray();
    }

    private static string HeroHistory(Game game, Game[] previous)
    {
        const string title = "同英雄同分路";
        if (game.ChampionId <= 0 || game.Role is "" or "未知" || !Game.Known(game.OwnerId))
            return $"{title}    ·    缺少账号、英雄或分路信息，无法对照。";
        var same = previous.Where(g => g.ChampionId == game.ChampionId).ToArray();
        if (same.Length == 0) return $"{title}    ·    此前没有同模式的可比记录。";
        var gold = new Measure("15 分钟对位经济差", g => g.Seconds >= 900 ? g.GoldDiffAt15 : null, false, "");
        var lines = Measures.Append(gold).Select(m => Describe(game, same, m))
            .Where(m => m.Current.HasValue || m.Name == gold.Name)
            .Select(m => !m.Current.HasValue ? $"{m.Name}    —    ·    本局结算缺少该项记录" :
                m.Describe() + (m.Samples == 0 ? "    ·    近 20 场缺少该项记录" : ""));
        return $"{title}    ·    {game.Hero} / {game.Role}    ·    同模式此前 {same.Length} 场\r\n" +
            string.Join("\r\n", lines);
    }

    internal static string Local(Game game, IReadOnlyList<Game> games)
    {
        var comparison = game.Role is "" or "未知" ? "同模式" : $"同模式 · {game.Role}";
        var previous = Previous(game, games);
        return $"本局表现 {Scouting.Single(game)} 分    ·    {game.Kills} / {game.Deaths} / {game.Assists}" +
            $"    ·    {game.Seconds / 60}:{game.Seconds % 60:00}\r\n" +
            $"{comparison}    ·    均值取此前 20 场，最佳取全部此前记录，死亡取最低，缺失项跳过。\r\n\r\n" +
            string.Join("\r\n", Measures.Select(m => Describe(game, previous, m).Describe())) +
            "\r\n\r\n" + HeroHistory(game, previous);
    }

    internal static string Request(Game game, Metric[] values, Moment[]? events = null)
    {
        var data = new
        {
            胜利 = game.Win,
            时长秒 = game.Seconds,
            模式编号 = game.Queue,
            分路 = game.Role is "上路" or "打野" or "中路" or "下路" or "辅助" ? game.Role : "未知",
            击杀 = game.Kills,
            助攻 = game.Assists,
            片段 = events?.Select((e, i) => new
            {
                i, 类型 = e.Kind.ToString(), 开始秒 = e.Time, 结束秒 = e.End,
                团队经济差变化 = e.Swing, 我方击杀 = e.Kills, 我方阵亡 = e.Losses
            }),
            数据 = values.Select((m, i) => new { i, m.Name, m.Current, m.Mean, m.Samples, m.Fraction })
        };
        string instruction = """
            你是英雄联盟复盘教练。Fraction=true 的数值为 0 到 1 的比例。
            根据分路、时长与此前均值，选择一个相对亮点和一个优先复查的不同指标。
            避免鼓励辅助抢经济或过分追求 KDA。死亡数越低越好，其余指标要结合分路和参团判断。
            Current 为空不可选。亮点须有至少 5 场历史并优于均值，否则返回 null。
            只返回 JSON 对象，strength 和 focus 字段填数据中的整数 i。
            """;
        if (events is { Length: > 0 })
            instruction += "另返回 moment，填最值得复查的片段对应的整数 i。死亡为本人死亡，团战由击杀聚类估算，片段不完整，勿推断因果。";
        return ChatRequest(instruction, JsonConvert.SerializeObject(data));
    }

    internal static string ChatRequest(string instruction, string data)
    {
        return JsonConvert.SerializeObject(new
        {
            model = "deepseek-flash",
            response_format = new { type = "json_object" },
            messages = new[]
            {
                new { role = "system", content = instruction },
                new { role = "user", content = data }
            }
        });
    }

    // AI prioritizes metrics. All displayed claims and exercise text are assembled
    // locally so a model cannot invent an event, an identity or a timestamp.
    internal static string Explain(string content, Metric[] values, Moment[]? events = null)
    {
        var result = JObject.Parse(content);
        int Index(string key)
        {
            if (result[key]?.Type != JTokenType.Integer || !int.TryParse(result[key]?.ToString(), out int i)
                || i < 0 || i >= values.Length || values[i].Current == null) return -1;
            return i;
        }
        int focus = Index("focus"), strength = Index("strength");
        if (focus < 0) throw new InvalidDataException();
        string positive = "暂无足够的可比数据。";
        if (strength >= 0 && strength != focus)
        {
            var m = values[strength];
            if (m.Samples >= 5 && (m.Name == "死亡次数" ? m.Current < m.Mean : m.Current > m.Mean))
                positive = m.Describe();
        }
        string detail = events is not { Length: > 0 } ? "仅根据结算数据选择重点。" : "未选出可核对的片段。";
        if (events != null && result["moment"]?.Type == JTokenType.Integer &&
            int.TryParse(result["moment"]?.ToString(), out int index) && index >= 0 && index < events.Length)
        {
            var e = events[index];
            detail = $"建议回看    {Timeline.Clock(e.Time)}    " + (e.Kind switch
            {
                MomentKind.死亡 => "本人阵亡。回看前 10 秒，确认视野覆盖和撤退路线。",
                MomentKind.团战 => $"估算团战，我方 {e.Kills} 杀 {e.Losses} 死。核对进场顺序和技能时机。",
                MomentKind.经济 => $"团队经济差变化 {Timeline.Signed(e.Swing)}。对照前一帧，检查兵线和资源交换。",
                _ => "对照录像核实细节。"
            });
        }
        return $"相对亮点    {positive}\r\n优先复查    {values[focus].Describe()}\r\n" +
            $"下局练习    {Measures[focus].Practice}\r\n" +
            detail + "\r\nAI 选择复查重点，数值与练习来自本地。";
    }

    private static readonly HttpClient Client = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(50), MaxResponseContentBufferSize = 1024 * 1024
    };

    internal static async Task<string> AnalyzeAsync(string key, Game game, Metric[] values, CancellationToken token, Moment[]? events = null) =>
        Explain(await SendAsync(key, Request(game, values, events), token), values, events);

    internal static async Task<(CoachStat Stat,string Text)> AnalyzeAsync(string key, CoachGroup group, CancellationToken token) =>
        Coach.Selection(group, await SendAsync(key, Coach.Request(group), token));

    private static async Task<string> SendAsync(string key, string body, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.deepseek.com/chat/completions")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        using var response = await Client.SendAsync(request, token);
        response.EnsureSuccessStatusCode();
        var json = JObject.Parse(await response.Content.ReadAsStringAsync(token));
        return json.SelectToken("choices[0].message.content")?.Value<string>() ?? "";
    }
}
