using League.Controls;
using League.Models;

namespace League.Insights;

// This window works on a local snapshot. It has no client connection or live draft callbacks.
internal sealed class DraftSimulator : Form
{
    private readonly Archive? archive;
    private readonly Profile? owner;
    private readonly Game[] history;
    private readonly PracticePlan[] plans;
    private readonly Dictionary<int, Champion> roster;
    private DraftPreset[] presets;
    private readonly ComboBox[] slots;
    private readonly ComboBox a, b;
    private readonly ComboBox lane = new() { DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "我的分路" };
    private readonly ComboBox saved = new() { DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "已存方案" };
    private readonly TextBox title = new() { Name = "presetName", MaxLength = 32, PlaceholderText = "方案名称", AccessibleName = "方案名称" };
    private readonly DeskPicker strategy;
    private readonly Button save, load, remove;
    private readonly Label comparisonA, comparisonB, note, ours, theirs, picks;
    private readonly Color blue = Color.FromArgb(117,216,204), red = Color.FromArgb(244,159,133);
    private readonly List<(Control Control, Rectangle Bounds)> layout = [];
    private bool updating;
    private DraftPlan? current;
    private int U(int n) => LogicalToDeviceUnits(n);

    internal DraftSimulator(Archive? archive, Profile? owner, List<Game> history, IEnumerable<Champion> resources)
    {
        this.archive = archive;
        this.owner = owner;
        this.history = history.Where(g => g.Queue == 420 && g.Id > 0 && g.ChampionId > 0)
            .OrderByDescending(g => g.At).DistinctBy(g => g.Id).Take(200).ToArray();
        presets = owner == null ? [] : archive?.Drafts(owner.Key) ?? [];
        plans = owner == null ? [] : archive?.Training(owner.Key).Active ?? [];
        roster = DraftPreset.Roster(resources, history, presets).ToDictionary(c => c.Id);
        Text = "联盟视界   ·   离线选人模拟器";
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        BackColor = Studio.Background(true);
        ForeColor = Studio.Ink(true);
        DoubleBuffered = AutoScroll = KeyPreview = true;
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) Close(); };
        Shown += (_, _) => ThemeDrawing.Caption(this, true);
        DpiChanged += (_, _) => BeginInvoke(Fit);
        T Place<T>(T control, int x, int y, int w, int h = 30) where T : Control
        {
            control.BackColor = Studio.Sheet(true);
            control.ForeColor = Studio.Ink(true);
            if (control is ComboBox box)
            {
                box.FlatStyle = FlatStyle.Flat;
                box.DrawMode = DrawMode.OwnerDrawFixed;
                box.ItemHeight = U(20);
                box.DrawItem += (_, e) =>
                {
                    bool selected = e.State.HasFlag(DrawItemState.Selected);
                    using var fill = new SolidBrush(selected ? Studio.Tint(true) : Studio.Sheet(true));
                    e.Graphics.FillRectangle(fill,e.Bounds);
                    if (e.Index < 0) return;
                    Studio.Write(e.Graphics,box.GetItemText(box.Items[e.Index]) ?? "",box.Font,
                        Rectangle.Inflate(e.Bounds,-U(5),0),selected ? ThemeDrawing.Gold : Studio.Ink(true));
                };
            }
            layout.Add((control, new(x,y,w,h)));
            Controls.Add(control);
            return control;
        }
        Label Caption(string text, int x, int y, int width, Color color, int h = 28, string name = "")
        {
            var label = Place(new Label { Name = name, Text = text, TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = true, UseMnemonic = false }, x, y, width, h);
            label.ForeColor = color;
            label.BackColor = h > 30 ? Studio.Sheet(true) : BackColor;
            if (h > 30) label.Padding = new Padding(U(9),0,U(9),0);
            return label;
        }
        Button Command(string name, string text, int x, int y, int width, Action click)
        {
            var button = Place(new Button { Name = name, Text = text, FlatStyle = FlatStyle.Flat }, x,y,width);
            button.ForeColor = ThemeDrawing.Gold;
            button.FlatAppearance.BorderColor = Studio.Line(true);
            button.Click += (_, _) => click();
            return button;
        }
        ComboBox Hero(string name, string label, int x, int y, int width)
        {
            var box = Place(new ComboBox { Name = name, AccessibleName = label, DisplayMember = nameof(Champion.Name),
                DropDownStyle = ComboBoxStyle.DropDownList, AutoCompleteSource = AutoCompleteSource.ListItems,
                AutoCompleteMode = AutoCompleteMode.SuggestAppend, MaxDropDownItems = 12 }, x,y,width);
            box.Items.AddRange(roster.Values.ToArray());
            box.SelectedIndex = 0;
            box.SelectedIndexChanged += (_, _) => RefreshDraft(box);
            return box;
        }

        Caption("离线模拟    /    单双排    ·    " + (owner?.Label ?? "未选本地档案，暂不保存"), 18,14,338,ThemeDrawing.Gold);
        Command("analysis","雷达与回测",370,12,114, () => DraftReportWindow.Open(this,current));
        Caption("我的分路", 506,14,76,ForeColor);
        lane.Items.AddRange(DraftPreset.Lanes);
        lane.SelectedIndex = 2;
        Place(lane, 582,16,100);
        lane.SelectedIndexChanged += (_, _) => RefreshDraft();
        strategy = Place(DraftOptions.Picker(_ => RefreshDraft()), 700,12,134);
        Command("clear","重置阵容",850,12,106, () => Apply(new("", new int[20], 2, 0, 0, new())));
        string[] rows = ["我方选用", "对方选用", "我方禁用", "对方禁用"];
        slots = new ComboBox[20];
        for (int i = 0; i < 5; i++)
            Caption(DraftPreset.Lanes[i], 112 + i * 171, 49, 158, Studio.Muted(true));
        for (int row = 0; row < 4; row++)
        {
            int y = 81 + row * 35;
            Caption(rows[row], 18,y,90,row % 2 == 0 ? blue : red);
            for (int i = 0; i < 5; i++)
            {
                int index = row * 5 + i;
                slots[index] = Hero($"slot{index}", rows[row] + DraftPreset.Lanes[i], 112 + i * 171, y, 160);
            }
        }
        ours = Caption("",18,226,938,blue,54);
        theirs = Caption("",18,286,938,red,54);
        picks = Caption("",18,347,938,ThemeDrawing.Gold,48);
        Caption("候选 A",18,408,70,blue);
        a = Hero("candidateA", "候选 A", 96,409,240);
        Caption("候选 B",495,408,70,blue);
        b = Hero("candidateB", "候选 B", 573,409,240);
        comparisonA = Caption("",18,443,461,ForeColor,95,"comparisonA");
        comparisonB = Caption("",495,443,461,ForeColor,95,"comparisonB");
        Caption("候选只替换我方指定分路。覆盖分按七项基础能力计，战术与操作难度取自本地标签。未列出的能力待确认。",18,543,938,Studio.Muted(true));
        Place(saved,18,581,218);
        load = Command("load","载入",245,577,78,LoadPreset);
        remove = Command("delete","删除",331,577,78,DeletePreset);
        Place(title,475,581,290);
        save = Command("save","保存当前方案",777,577,179,SavePreset);
        note = Caption("",18,615,938,ThemeDrawing.Gold);
        RefreshPresets();
        Fit();
        RefreshDraft();
    }

    private void Fit()
    {
        if (IsDisposed) return;
        var area = Screen.FromControl(this).WorkingArea;
        SuspendLayout();
        AutoScrollPosition = Point.Empty;
        AutoScrollMinSize = new Size(U(976), U(650));
        ClientSize = new Size(Math.Min(U(976),area.Width-U(32)), Math.Min(U(650),area.Height-U(60)));
        foreach (var (control, bounds) in layout)
            control.SetBounds(U(bounds.X), U(bounds.Y), U(bounds.Width), U(bounds.Height));
        ResumeLayout();
    }

    private static int Id(ComboBox box) => (box.SelectedItem as Champion)?.Id ?? 0;
    private DraftPreset ReadPreset() => new(title.Text.Trim(), slots.Select(Id).ToArray(), lane.SelectedIndex, Id(a), Id(b),
        (DraftOptions)strategy.Tag!);

    private void RefreshDraft(ComboBox? changed = null)
    {
        if (updating) return;
        note.Text = "";
        if (changed != null && slots.Contains(changed) && Id(changed) != 0 &&
            slots.Count(box => Id(box) == Id(changed)) > 1)
        {
            updating = true;
            changed.SelectedIndex = 0;
            updating = false;
            note.Text = "该英雄已经选用或禁用，请换一名英雄。";
        }
        var preset = ReadPreset();
        var state = preset.Snapshot();
        Champion? Lookup(int id) => roster.GetValueOrDefault(id);
        string[] Tags(int id) => DraftCoverage.Abilities(id, Lookup);
        var plan = Draft.Analyze(state, history, [], Lookup, preset.Options, plans);
        current = plan;
        foreach (var window in OwnedForms.OfType<DraftReportWindow>()) window.Display(plan);
        string Summary(string side, DraftCoverage coverage) => side + "    " + coverage.Profile + "\n" +
            string.Join("    ", coverage.Counts.Where(x => x.Value > 0 && x.Key != "开团").Select(x => $"{x.Key} {x.Value}"));
        ours.Text = Summary("我方", plan.OurCoverage);
        theirs.Text = Summary("对方", plan.TheirCoverage);
        picks.Text = plan.Advice + "\n" + (plan.Picks.Length == 0 ? "暂无该分路的个人样本，可手动比较候选英雄" :
            "推荐    " + string.Join("    /    ", plan.Picks.Select(p => $"{p.Title} {p.Fit} 分 · {p.Reason}")));
        string Compare(int id)
        {
            if (id == 0) return $"选择一名英雄，预览我方{state.Lane}替换后的变化";
            if (state.Bans.Contains(id)) return "该英雄已禁用";
            if (state.Allies.Contains(id) || state.Enemies.Contains(id)) return "该英雄已被其他位置选用";
            var tags = Tags(id);
            var after = new DraftCoverage(state.Allies.Append(id), Tags);
            int? fit = plan.Detail.Pool.FirstOrDefault(p => p.Id == id)?.Candidate?.Fit;
            return (fit.HasValue ? $"适配 {fit} 分    " : "英雄池外    ") +
                plan.OurCoverage.Preview(roster[id].Name, after, tags.Any(DraftCoverage.Types.Contains)) +
                "\n" + string.Join("、", tags.DefaultIfEmpty("暂无特征标签")) + "\n" + after.Profile;
        }
        comparisonA.Text = Compare(preset.A);
        comparisonB.Text = Compare(preset.B);
    }

    private void Apply(DraftPreset preset)
    {
        updating = true;
        for (int i = 0; i < slots.Length; i++) slots[i].SelectedItem = roster[preset.Slots[i]];
        a.SelectedItem = roster[preset.A];
        b.SelectedItem = roster[preset.B];
        lane.SelectedIndex = preset.Lane;
        strategy.SelectedIndex = (int)preset.Options.Strategy;
        strategy.Tag = preset.Options;
        title.Text = preset.Name;
        updating = false;
        RefreshDraft();
    }

    private void RefreshPresets()
    {
        saved.Items.Clear();
        saved.Items.AddRange(presets.Select(p => p.Name).ToArray());
        save.Enabled = archive != null && owner != null;
        title.Enabled = save.Enabled;
        saved.Enabled = load.Enabled = remove.Enabled = presets.Length > 0;
        if (presets.Length > 0) saved.SelectedIndex = 0;
    }

    private void LoadPreset()
    {
        if (saved.SelectedIndex >= 0) Apply(presets[saved.SelectedIndex]);
    }

    private void SavePreset()
    {
        var next = ReadPreset();
        if (!next.Valid) { note.Text = "请填写方案名称。"; return; }
        if (presets.Any(p => p.Name == next.Name) && MessageBox.Show(this, $"覆盖方案“{next.Name}”？",
            Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        Persist([next, .. presets.Where(p => p.Name != next.Name)], $"已保存“{next.Name}”");
    }

    private void DeletePreset()
    {
        if (saved.SelectedIndex < 0) return;
        var old = presets[saved.SelectedIndex];
        if (MessageBox.Show(this, $"删除方案“{old.Name}”？", Text, MessageBoxButtons.YesNo,
            MessageBoxIcon.Question) == DialogResult.Yes)
            Persist(presets.Where(p => p.Name != old.Name).ToArray(), $"已删除“{old.Name}”");
    }

    private void Persist(DraftPreset[] rows, string success)
    {
        if (archive == null || owner == null) return;
        try
        {
            archive.SaveDrafts(owner, rows);
            presets = rows;
            RefreshPresets();
            note.Text = success;
        }
        catch (Exception e) when (e is IOException or Microsoft.Data.Sqlite.SqliteException or UnauthorizedAccessException)
        {
            note.Text = "保存失败，请检查本地档案是否可写。";
        }
    }
}
