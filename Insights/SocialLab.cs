namespace League.Insights;

internal static partial class SocialLab
{
    internal static string Reminder(Note? note,int count) =>
        note?.Remind == true && Game.Known(note.Id) && count > 0 ? "重遇提醒  " : "";

    internal static string[] Groups(ArchiveData data) => data.Notes.Values.Select(n => n.Group)
        .Where(g => !string.IsNullOrWhiteSpace(g)).Distinct(StringComparer.OrdinalIgnoreCase).Order().ToArray();

    internal sealed record Encounter(Game Game,Peer Peer,bool Duo);
    internal sealed record Person(Note Note,List<Encounter> History,List<Encounter> Duos,string[] Names,
        DateTime[] Dates,string[] Pairs,int Allies,int Enemies)
    {
        internal Pairing[] Suggestions { get; } = Pairing.Find(Duos);
        internal string Details(Report report)
        {
            var changes = new List<string>();
            string? oldName = null;
            foreach (var e in History.AsEnumerable().Reverse())
            {
                string current = e.Peer.Name;
                if (string.IsNullOrWhiteSpace(current) || current == "未命名" || current == oldName) continue;
                changes.Add($"{e.Game.At:yyyy-MM-dd}  {current}");
                oldName = current;
            }
            List<string> lines =
            [
                $"{Note.Name}   ·   同队 {Allies} 场   对手 {Enemies} 场",
                ..Relationship(this,report), "",
                $"双排 {Duos.Count} 场 {Duos.Count(e => e.Game.Win)} 胜，共 {Dates.Length} 天",
                string.Join("  ",Dates.Select(day => day.ToString("yyyy-MM-dd"))),
                "", "双排组合  ·  我的英雄在前"
            ];
            lines.AddRange(Pairs.Length == 0 ? ["暂无确认组合"] : Pairs);
            lines.AddRange(["","历史昵称  ·  本地战绩观察日期"]);
            lines.AddRange(changes.Count == 0 ? ["暂无记录"] : changes.AsEnumerable().Reverse());
            if (!string.IsNullOrEmpty(Note.Mark) || !string.IsNullOrEmpty(Note.Text))
                lines.AddRange(["","私人备注", $"{Note.Mark}   {Note.Text}"]);
            return string.Join("\r\n",lines);
        }
    }
    internal sealed record Report(List<Game> Solo,List<Game> Duo,int Unknown,List<Person> People,DateTime Through=default);

    internal static ArchiveData Show(FormMain owner,Archive archive,Profile profile,ArchiveData data)
    {
        using var window = new SocialLabWindow(owner.NightMode,Screen.FromControl(owner).WorkingArea,profile.Label,profile);
        bool live = owner.Live(profile);
        using var timer = new System.Windows.Forms.Timer { Interval = 500 };
        timer.Tick += (_,_) => { if (live && !owner.Live(profile)) window.Close(); };
        timer.Start();
        window.SaveRequested += note =>
        {
            if (live && !owner.Live(profile)) return;
            try
            {
                archive.Write(profile,note:note);
                data = archive.Load(profile.Key);
                owner.UpdateLive(profile,data);
                window.Present(data,note.Id);
            }
            catch (Exception error)
            {
                Infrastructure.AppEvents.Failed("social.save",error);
                League.Controls.Notice.Show(window,"未能保存分组和提醒，请检查本地档案。");
            }
        };
        window.OpenGame += game =>
        {
            if (!live || owner.Live(profile))
                Review.Show(owner,game,Owned(data,profile).ToList(),false,archive,profile);
        };
        window.Shown += (_,_) => window.Present(data);
        window.ShowDialog(owner);
        return data;
    }
    private static IEnumerable<Game> Owned(ArchiveData data, Profile profile) => data.Games.Where(g =>
        !Game.Known(g.OwnerId) || profile.Key.EndsWith("/" + g.OwnerId,StringComparison.Ordinal));

    internal static Report Analyze(ArchiveData data,Profile? profile=null)
    {
        var encounters = new Dictionary<string,List<Encounter>>();
        List<Game> solo = [], duo = [];
        int unknown = 0;
        var source = profile == null ? data.Games : Owned(data,profile);
        if (profile == null && source.Select(g => g.OwnerId).Where(Game.Known).Distinct().Skip(1).Any())
            return new([],[],0,[]);
        var games = source.Where(g => g.Id > 0).DistinctBy(g => g.Id)
            .OrderByDescending(g => g.At).ThenByDescending(g => g.Id).ToArray();
        foreach (var game in games)
        {
            var peers = game.Peers.Where(p => Game.Known(p.Id) && p.Id != game.OwnerId).DistinctBy(p => p.Id).ToArray();
            Peer? partner = null;
            if (game.Queue == 420)
            {
                var allies = peers.Where(p => p.Ally).ToArray();
                var confirmed = allies.Where(p => p.Party == true).ToArray();
                var conflict = game.Peers.Any(p => p.Party == true &&
                    (!p.Ally || !Game.Known(p.Id) || p.Id == game.OwnerId)) ||
                    game.Peers.Where(p => Game.Known(p.Id)).GroupBy(p => p.Id)
                        .Any(g => g.Any(p => p.Ally != g.First().Ally || p.Party != g.First().Party));
                if (conflict) unknown++;
                else if (allies.Length == 4 && allies.All(p => p.Party == false))
                    solo.Add(game);
                else if (confirmed.Length == 1 && allies.Length <= 4)
                {
                    partner = confirmed[0];
                    duo.Add(game);
                }
                else unknown++;
            }
            foreach (var peer in peers)
            {
                if (!encounters.TryGetValue(peer.Id,out var list)) encounters[peer.Id] = list = [];
                list.Add(new(game,peer,peer == partner));
            }
        }
        var people = new List<Person>();
        foreach (string id in encounters.Keys.Union(data.Notes.Keys.Where(Game.Known)))
        {
            var history = encounters.GetValueOrDefault(id) ?? [];
            var note = data.Notes.GetValueOrDefault(id) ?? new Note(id,"","","");
            var names = history.Select(e => e.Peer.Name).Where(s => !string.IsNullOrWhiteSpace(s) && s != "未命名")
                .Distinct().ToArray();
            if (names.Length > 0) note = note with { Name=names[0] };
            if (string.IsNullOrWhiteSpace(note.Name)) note = note with { Name="未命名" };
            var pairs = history.Where(e => e.Duo).ToList();
            var dates = pairs.Select(e => e.Game.At.Date).Where(d => d != default).Distinct().ToArray();
            var combos = pairs.GroupBy(e => (Mine:e.Game.Hero,Partner:e.Peer.Hero)).OrderByDescending(g => g.Count())
                .Select(g => $"{g.Key.Mine} + {g.Key.Partner}    {g.Count()} 场 {g.Count(e => e.Game.Win)} 胜").ToArray();
            int allies = history.Count(e => e.Peer.Ally);
            people.Add(new(note,history,pairs,names,dates,combos,allies,history.Count-allies));
        }
        return new(solo,duo,unknown,people.OrderByDescending(p => p.Duos.Count)
            .ThenByDescending(p => p.History.Count).ThenByDescending(p => p.History.FirstOrDefault()?.Game.At).ToList(),
            games.FirstOrDefault()?.At ?? default);
    }
}
