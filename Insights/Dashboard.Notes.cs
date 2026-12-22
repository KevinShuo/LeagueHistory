namespace League.Insights;

internal sealed partial class Dashboard
{
    private void Contacts()
    {
        people.BeginUpdate();
        people.Items.Clear();
        var histories = games.SelectMany(g => g.Peers.Select(p => (G: g, P: p))).ToLookup(x => x.P.Id);
        foreach (var id in data.Notes.Keys.Union(histories.Select(k => k.Key)))
        {
            var list = histories[id].ToList();
            var note = data.Notes.GetValueOrDefault(id) ?? new Note(id, "", "", "");
            string name = list.Count > 0 ? list[0].P.Name : note.Name;
            string query = search.Text.Trim();
            if (!$"{name} {note.Group} {note.Mark} {note.Text}".Contains(query,StringComparison.OrdinalIgnoreCase) &&
                !list.Any(x => x.P.Name.Contains(query,StringComparison.OrdinalIgnoreCase))) continue;
            string Stats(bool ally) =>
                $"{list.Count(x => x.P.Ally == ally && x.G.Win)} / {list.Count(x => x.P.Ally == ally && !x.G.Win)}";
            string tags = string.Join(" · ",new[] { note.Remind ? "提醒" : "", note.Group, note.Mark }.Where(s => !string.IsNullOrEmpty(s)));
            Row(people, note with { Name = name }, name, tags, Stats(true), Stats(false),
                list.Count > 0 ? list[0].G.At.ToString("yyyy-MM-dd") : "—", note.Text).ToolTipText = $"{tags}\n{note.Text}";
        }
        people.EndUpdate();
    }

    private void EditPerson()
    {
        if (profile != null && Selected(people) is Note n) Edit(profile, data, n.Id, n.Name);
        else hint.Text = "先选中一位玩家。";
    }

    public void Edit(Profile p, ArchiveData current, string id, string name)
    {
        if (!Game.Known(id)) return;
        using var dialog = new Form { Text = "相遇与私人备注 · " + name, StartPosition = FormStartPosition.CenterParent,
            ClientSize = new Size(ScalePx(630), ScalePx(460)), Padding = new Padding(ScalePx(14)),
            BackColor = BackColor, ForeColor = ForeColor, MinimizeBox = false, MaximizeBox = false };
        League.Controls.ThemeDrawing.Caption(dialog,host.NightMode);
        var note = current.Notes.GetValueOrDefault(id);
        var mark = new ComboBox { Width = 165 };
        mark.Items.AddRange(["值得双排", "实力不错", "容易挂机", "避免组队"]);
        mark.Text = note?.Mark ?? "";
        var group = new ComboBox { Width = ScalePx(155), MaxLength = 40, FlatStyle = FlatStyle.Flat, AccessibleName = "自定义分组" };
        group.Items.AddRange(SocialLab.Groups(current));
        group.Text = note?.Group ?? "";
        var remind = new CheckBox { AutoSize=true,Text="再次相遇时提醒",Checked=note?.Remind == true };
        var body = new TextBox { Dock = DockStyle.Top, Multiline = true, Height = ScalePx(94),
            MaxLength = 1000, Text = note?.Text ?? "", PlaceholderText = "私人备注，仅保存在当前账号的本地档案中" };
        var history = Grid();
        Columns(history, ("时间",145), ("关系",68), ("模式",117), ("我的英雄",125), ("对方英雄",132));
        foreach (var (game, peer) in current.Meetings(id))
            Row(history, game, $"{game.At:yyyy-MM-dd HH:mm}", (peer.Ally ? "队友" : "对手") + (game.Win ? " · 胜" : " · 负"),
                game.Mode, game.Hero, peer.Hero);
        history.DoubleClick += (_, _) =>
        {
            if (Selected(history) is Game g) Review.Show(host, g, current.Games, host.Live(p), db, p);
        };
        dialog.Controls.Add(history);
        dialog.Controls.Add(new Label { Dock = DockStyle.Top, Height = ScalePx(42),
            Text = current.History(id) + "\n双击下方对局查看复盘，胜负均为己方结果。" });
        dialog.Controls.Add(body);
        dialog.Controls.Add(Bar(new Label { Text="分组", AutoSize=true },group,remind));
        dialog.Controls.Add(Bar(mark, Command("保存", () => dialog.DialogResult = DialogResult.OK),
            Command("清除全部", () => { mark.Text = group.Text = ""; remind.Checked=false; body.Clear(); }),
            Command("取消", () => dialog.Close())));
        foreach (var c in new Control[] { mark, group, body, history })
        {
            c.BackColor = Studio.Sheet(host.NightMode);
            c.ForeColor = Studio.Ink(host.NightMode);
        }
        mark.FlatStyle = FlatStyle.Flat;
        body.BorderStyle = BorderStyle.FixedSingle;
        if (dialog.ShowDialog(host) != DialogResult.OK) return;
        try
        {
            db.Write(p, note: new Note(id, name, mark.Text.Trim(), body.Text.Trim(),group.Text.Trim(),remind.Checked));
            var refreshed = current with {Notes=db.ReadNotes(p.Key)};
            Receive(p, refreshed);
            host.UpdateLive(p, refreshed);
        }
        catch (Exception) { League.Controls.Notice.Show(host, "备注未保存，请检查本地档案是否可写。"); }
    }
}
