using System.Text.RegularExpressions;

namespace League.Insights;

internal enum InsightTopic { 近期变化, 英雄趋势, 分路对比, 版本对比, 双排搭档, 段位变化, 训练计划 }

internal sealed record InsightRow(string Name, int Count, int Wins, double Kda, int Prior, int PriorWins)
{
    public long[] Ids { get; init; } = [];
    public double Rate => Wins * 100d / Count;
    public string Result => $"{Wins} 胜 {Count-Wins} 负   ·   {Rate:0.#}%";
    public string Performance => $"KDA   {Kda:0.00}";
    public string Change => Count < 5 ? "少于 5 场" : Prior < 5 ? "对照不足" :
        $"{Rate - PriorWins * 100d / Prior:+0.#;-0.#;0} 个百分点  ·  对照 {Prior} 场";
    internal static InsightRow From(string title, IEnumerable<Game> current, IEnumerable<Game> prior)
    {
        var rows = current.ToArray();
        var before = prior.ToArray();
        return new(title,rows.Length,rows.Count(g => g.Win),rows.Average(g => g.Kda),before.Length,before.Count(g => g.Win)) { Ids=rows.Select(g=>g.Id).ToArray() };
    }
}

internal sealed record InsightReport(Game[] Games, Game[] Previous, CoachGroup[] Groups, InsightRow[] Rows, string Detail);

internal sealed record InsightQuery(InsightTopic Topic, int Count, string Role = "", int Queue = 0, int Hero = 0,
    int Days = 0,int MinSamples=0,int Limit=0,bool? Won=null)
{
    internal int EffectiveQueue => Topic == InsightTopic.双排搭档 ? 420 : Queue;
    private bool Includes(int queue) => EffectiveQueue switch { 0=>true,-1=>queue is 420 or 440,_=>queue==EffectiveQueue };

    internal static InsightQuery Parse(string input, InsightQuery? context)
    {
        input=input.Replace("中单","中路").Replace("上单","上路").Replace("射手","下路")
            .Replace("ADC","下路",StringComparison.OrdinalIgnoreCase).Replace("野位","打野")
            .Replace("单人排位","单双排").Replace("双人排位","单双排").Replace("排除掉","排除");
        bool Has(params string[] keys) => keys.Any(input.Contains);
        var prior = context ?? new(InsightTopic.近期变化,30);
        int min=Has("取消门槛","不限场次") ? 0 : prior.MinSamples;
        var threshold=Regex.Match(input,@"(?:不足|少于|低于|至少|满)\s*(\d+|[一二三四五六七八九十])\s*[次场局]");
        if (threshold.Success)
        {
            string value=threshold.Groups[1].Value;
            min=int.TryParse(value,out int i) ? Math.Clamp(i,1,200) : "〇一二三四五六七八九十".IndexOf(value,StringComparison.Ordinal);
            input=input.Replace(threshold.Value,"");
        }
        var range = Regex.Replace(input,@"(?:未来|接下来|下)\s*[\d一二两三四五六七八九十]+\s*[天场局]","");
        var number = Regex.Match(range,@"(\d+|[一二两三四五六七八九]?十[一二三四五六七八九]?|[一二两三四五六七八九])\s*(场|局|天)");
        static int CountFrom(string word)
        {
            if (int.TryParse(word,out int parsed)) return Math.Clamp(parsed,1,200);
            if (word.Length>3) return 200;
            int Digit(char c) => "〇一二三四五六七八九".IndexOf(c=='两'?'二':c);
            int tens = word.IndexOf('十');
            if (tens<0) return Digit(word[0]);
            return (tens==0 ? 1 : Digit(word[0]))*10 + (word[^1]=='十' ? 0 : Digit(word[^1]));
        }
        int n = number.Success ? CountFrom(number.Groups[1].Value) : prior.Count;
        bool byDate = number.Groups[2].Value == "天";
        bool calendar = Has("昨天","昨日","上周","上星期","本月","这个月","上个月","上月","本周","这周","今天","今日");
        int days = Has("本月","这个月") || Has("上个月","上月") && Has("对比","相比","比较") ? -2 :
            Has("昨天","昨日") ? -4 : Has("上周","上星期") ? -5 :
            Has("上个月","上月") ? -3 : Has("本周","这周") ? -1 : Has("今天","今日") ? 1 :
            byDate ? n : number.Success ? 0 : prior.Days;
        int limit = calendar && number.Success && !byDate ? n : calendar || number.Success ? 0 : prior.Limit;
        bool? won = Has("全部结果","不限胜负","全部对局") ? null :
            Has("输掉","只看输","只看失败","仅看失败","败局","输的") ? false :
            Has("赢下","赢了的","只看赢","只看胜利","仅看胜利","胜局","赢的") ? true : prior.Won;
        var roles = new[] { "上路","打野","中路","下路","辅助" }.Where(r => input.Contains(r)).ToArray();
        string role = roles.Length != 0 ? string.Join("、",roles) : Has("分路","全部位置") ? "" : prior.Role;
        int queue = Has("大乱斗") ? 450 : Has("单双排","单排") ? 420 : Has("灵活") ? 440 :
            Has("全部模式") ? 0 : Has("排位") ? -1 : prior.Queue;
        var topic = Has("搭档","双排队友","配合","和谁") ? InsightTopic.双排搭档 :
            Has("段位","胜点","LP") ? InsightTopic.段位变化 :
            Has("版本","补丁") ? InsightTopic.版本对比 :
            Has("训练","计划","怎么练") ? InsightTopic.训练计划 :
            Has("英雄","上分") ? InsightTopic.英雄趋势 :
            Has("输","退步","进步","连败","回落","下降") ? InsightTopic.近期变化 :
            Has("分路","位置") || roles.Length > 0 ? InsightTopic.分路对比 :
            Has("最近","胜率") ? InsightTopic.近期变化 : prior.Topic;
        return new(topic,byDate ? prior.Count : n,role,queue,prior.Hero,days,min,limit,won);
    }

    internal static InsightReport Answer(ArchiveData data, InsightQuery query, DateTime today)
    {
        if (data.Games.Select(g => g.OwnerId).Where(Game.Known).Distinct().Skip(1).Any() ||
            data.Games.Select(g => g.Platform).Where(Game.Known).Distinct().Skip(1).Any())
            return new([],[],[],[],"档案含多个账号或大区，已暂停分析。");
        var roles = query.Role.Split('、',StringSplitOptions.RemoveEmptyEntries);
        var valid = data.Games.Where(g => g.Id > 0 && g.Seconds is >= 300 and <= 21600 &&
            g.At.Date <= today.Date && (roles.Length == 0 || roles.Contains(g.Role)) &&
            query.Includes(g.Queue) && (query.Hero == 0 || g.ChampionId == query.Hero) &&
            (query.Won == null || g.Win == query.Won))
            .Order(ArchiveDelta.GameOrder).DistinctBy(g => g.Id).ToArray();
        bool monthly=query.Days is -2 or -3;
        int weekday = ((int)today.DayOfWeek + 6) % 7;
        int days = query.Days switch { -1=>weekday+1, -4=>1, -5=>7, _=>query.Days };
        DateTime month = new(today.Year,today.Month,1);
        DateTime end = query.Days switch { -3=>month, -4=>today.Date, -5=>today.Date.AddDays(-weekday), _=>today.Date.AddDays(1) };
        DateTime start = monthly ? month.AddMonths(days==-3 ? -1 : 0) : end.AddDays(-days);
        DateTime compareFrom=monthly ? start.AddMonths(-1) : start.AddDays(query.Days==-1 ? -7 : -days);
        var current = days == 0 ? valid.Take(query.Count).ToArray() : valid.Where(g => g.At >= start && g.At < end).ToArray();
        var previous = days == 0 ? valid.Skip(query.Count).Take(query.Count).ToArray() :
            valid.Where(g => g.At >= compareFrom && g.At < start).ToArray();
        if (query.Limit > 0)
        {
            current = current.Take(query.Limit).ToArray();
            previous = previous.Take(query.Limit).ToArray();
        }
        if (query.MinSamples>0)
        {
            var eligible=current.Where(g=>g.ChampionId>0).GroupBy(g=>g.ChampionId)
                .Where(g=>g.Count()>=query.MinSamples).Select(g=>g.Key).ToHashSet();
            current=current.Where(g=>eligible.Contains(g.ChampionId)).ToArray();
            previous=previous.Where(g=>eligible.Contains(g.ChampionId)).ToArray();
        }
        var baseline = previous.ToLookup(g => (g.Queue,g.Role));
        var groups = current.GroupBy(g => (g.Queue,g.Role)).OrderByDescending(g => g.Count())
            .Select(g => Coach.Compare(g.Key.Queue,g.Key.Role,g.ToArray(),baseline[g.Key].ToArray())).ToArray();
        var rows = query.Topic == InsightTopic.版本对比 ? Patches(current).ToArray() :
            Rows(current,previous,query.Topic).OrderByDescending(x => x.Count >= 5)
                .ThenByDescending(x => x.Count >= 5 ? x.Rate : 0).ThenByDescending(x => x.Count).ToArray();
        string detail = query.Topic switch
        {
            InsightTopic.段位变化 => Ranks(data.Ranks,query,days == 0 ? current.LastOrDefault()?.At.Date ?? today.Date.AddDays(-29) : start,end.AddDays(-1)),
            InsightTopic.双排搭档 => "只计单双排中已确认的组队。与上期相同搭档对照，反复同队不计入。",
            InsightTopic.版本对比 => "按最近出场顺序排列，与范围内同模式同分路的上一有记录版本对比。两版各满 5 场显示胜率差。" +
                $" 缺少版本 {current.Count(g => string.IsNullOrWhiteSpace(g.Patch))} 场。",
            InsightTopic.英雄趋势 => "按相同模式及分路查看英雄。满 5 场按胜率排序，历史表现不能预测下一局。",
            InsightTopic.训练计划 => "从下方选择一个分组。采纳建议后，从下一场开始记录未来七天。",
            _ => Changes(groups)
        };
        return new(current,previous,groups,rows,detail);
    }

    private static string Changes(CoachGroup[] groups)
    {
        var declines = groups.SelectMany(g => g.Metrics.Where(m => m.Change < 0)
            .Select(m => (Group:g,Metric:m))).OrderBy(x => x.Metric.Change).Take(2)
            .Select(x => $"{x.Group}    {x.Metric.Describe()}").ToArray();
        string summary = declines.Length > 0 ? "优先回看相对回落较多的指标\n" + string.Join("\n",declines) :
            groups.Any(g => g.Metrics.Any(m => m.Change != null)) ? "可比指标中暂无回落。" : "两期各需 3 场有效数据且上期均值大于零才能比较指标。";
        return $"{summary}\n胜率差值需两期各满 5 场。统计变化不能证明输赢原因。";
    }

    private static IEnumerable<InsightRow> Patches(Game[] games)
    {
        foreach (var lane in games.Where(g => !string.IsNullOrWhiteSpace(g.Patch)).GroupBy(g => (g.Queue,g.Role)))
        {
            var patches = lane.GroupBy(g => g.Patch).ToArray();
            for (int i=0; i<patches.Length; i++)
            {
                var patch = patches[i];
                yield return InsightRow.From($"{patch.Key}  ·  {patch.First().Mode} · {lane.Key.Role}",
                    patch, i+1 < patches.Length ? patches[i+1] : []);
            }
        }
    }

    private static IEnumerable<InsightRow> Rows(Game[] games, Game[] previous, InsightTopic topic)
    {
        if (topic == InsightTopic.双排搭档)
        {
            static IEnumerable<(Game Game,Peer Peer)> Parties(Game[] items) =>
                items.Where(g => g.Queue == 420).SelectMany(g => g.Peers.Where(p =>
                    p.Ally && p.Party == true && Game.Known(p.Id)).DistinctBy(p => p.Id).Select(p => (g,p)));
            var before = Parties(previous).ToLookup(x => x.Peer.Id,x => x.Game);
            foreach (var group in Parties(games).GroupBy(x => x.Peer.Id))
                yield return InsightRow.From(group.First().Peer.Name,group.Select(x => x.Game),before[group.Key]);
            yield break;
        }
        string Split(Game g) => topic switch
        {
            InsightTopic.英雄趋势 => g.ChampionId > 0 ? g.ChampionId.ToString() : g.Hero,
            _ => ""
        };
        (int,string,string) Key(Game g) => (g.Queue,g.Role,Split(g));
        var comparison = previous.ToLookup(Key);
        foreach (var group in games.GroupBy(Key))
        {
            var game = group.First();
            var prefix = topic == InsightTopic.英雄趋势 ? game.Hero+"  ·  " : "";
            yield return InsightRow.From($"{prefix}{game.Mode} · {game.Role}",group,comparison[group.Key]);
        }
    }

    private static string Ranks(IEnumerable<RankPoint> points, InsightQuery query, DateTime start, DateTime end)
    {
        var groups = points.Where(r => r.At.Date >= start && r.At.Date <= end.Date && query.Includes(r.Queue))
            .OrderBy(r => r.At).GroupBy(r => r.Queue);
        return $"自 {start:yyyy.MM.dd} 起的队列快照（不区分英雄、分路）\n" + string.Join("\n",groups.Select(g =>
            g.Count() == 1 ? $"{g.Last().Label}  ·  仅一次快照" :
            $"{g.First().Label}   →   {g.Last().Label}    换算分 {g.Last().Points - g.First().Points:+#;-#;0}")
            .DefaultIfEmpty("此范围暂无段位快照。"));
    }
}
