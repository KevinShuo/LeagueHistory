namespace League.Insights;

internal sealed partial class ReviewWorkbench
{
    private sealed record PlanChoice(ReviewPlan? Key, string Text)
    {
        public override string ToString() => Text;
    }

    private ListBox marks = null!, tasks = null!;
    private DeskPicker deaths = null!, plans = null!;
    private TextBox note = null!, time = null!, label = null!;
    private Label deathHint = null!;
    private Button assignCause = null!;

    internal void Link(PracticePlan plan)
    {
        if (!writable) return;
        var key = ReviewPlan.From(plan);
        if (journal.Plan != null && journal.Plan != key)
        {
            Message?.Invoke("此笔记已关联其他目标，保留原关联。可通过下拉菜单更改。");
            return;
        }
        int i = plans.Items.FindIndex(p => p is PlanChoice choice && choice.Key == key);
        if (i < 0)
        {
            plans.Items.Add(new PlanChoice(key, $"历史目标    {plan.Started:yyyy-MM-dd HH:mm}    {plan.Role}    {plan.Objective}"));
            i = plans.Items.Count - 1;
        }
        plans.SelectedIndex = i;
    }

    private void BuildNotes(PracticePlan[] active, IReadOnlyList<Game> games)
    {
        note = Field("ReviewNote", "记录本局决策、问题和下局计划", 400, 8000);
        note.Multiline = true;
        note.Text = journal.Note;
        note.ScrollBars = ScrollBars.Vertical;
        note.Dock = DockStyle.Fill;
        var link = Bar();
        plans = Choice("ReviewPlan", "关联训练目标", 439);
        plans.Items.Add(new PlanChoice(null, "不关联训练目标"));
        foreach (var p in active)
        {
            string hero = p.HeroId == 0 ? "全部英雄" : games.FirstOrDefault(g => g.ChampionId == p.HeroId)?.Hero ?? $"#{p.HeroId}";
            plans.Items.Add(new PlanChoice(ReviewPlan.From(p),
                $"{p.Started:MM-dd HH:mm}    {p.Period} · {League.Models.GameMod.GetModeName(p.Queue)} · {p.Role} · {hero}    {p.Objective}"));
        }
        var selected = plans.Items.Cast<PlanChoice>().FirstOrDefault(c => c.Key == journal.Plan);
        if (selected == null && journal.Plan is { } prior)
        {
            selected = new PlanChoice(prior, $"原计划已归档    {prior.Started:yyyy-MM-dd HH:mm}    {prior.Role}    {prior.Stat}");
            plans.Items.Add(selected);
        }
        plans.SelectedIndex = selected == null ? 0 : plans.Items.IndexOf(selected);
        link.Controls.Add(plans);
        Add(link, "SaveReview", "保存笔记", () => Save());
        var taskRow = Bar();
        var entry = Field("ReviewTask", "新增待办，例如回看第二次小龙团", 267, 200);
        taskRow.Controls.Add(entry);
        tasks = List("ReviewTasks", "本局复盘待办清单");
        var addTask = Add(taskRow, "AddTask", "添加待办", () =>
        {
            string text = entry.Text.Trim();
            if (text.Length == 0) { entry.Focus(); return; }
            if (Commit(journal with { Tasks = [.. journal.Tasks, new(text)] }))
            {
                entry.Clear();
                tasks.SelectedIndex = tasks.Items.Count - 1;
            }
        });
        entry.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter) return;
            e.SuppressKeyPress = true;
            addTask.PerformClick();
        };
        void Toggle()
        {
            int i = tasks.SelectedIndex;
            if (i < 0) return;
            var rows = journal.Tasks.ToArray();
            rows[i] = rows[i] with { Done = !rows[i].Done };
            Commit(journal with { Tasks = rows });
        }
        Add(taskRow, "ToggleTask", "完成 / 重开", Toggle);
        tasks.DoubleClick += (_, _) => Toggle();
        Add(taskRow, "RemoveTask", "移除待办", () =>
        {
            if (tasks.SelectedIndex is int index and >= 0)
                Commit(journal with { Tasks = journal.Tasks.Where((_, i) => i != index).ToArray() });
        });
        var lower = new Panel { Dock = DockStyle.Bottom, Height = U(170) };
        lower.Controls.AddRange([tasks, taskRow]);
        Notes.Controls.AddRange([note, lower, link, Hint("私人笔记    ·    可关联训练目标。保存笔记或修改待办和书签时一并保存，仅留在本地档案。")]);
    }

    private void BuildMarkers()
    {
        var create = Bar();
        time = Field("ReviewTime", "分:秒", 80, 6);
        label = Field("ReviewLabel", "书签名称（可选）", 225, 100);
        create.Controls.AddRange([time,label]);
        Add(create, "AddMark", "添加书签", () =>
        {
            var parts = time.Text.Trim().Split(':', '：');
            if (parts.Length != 2 || !int.TryParse(parts[0], out int minutes) || minutes is < 0 or > 360 ||
                !int.TryParse(parts[1], out int seconds) || seconds is < 0 or >= 60 || minutes * 60 + seconds > game.Seconds)
            {
                Message?.Invoke($"请按 分:秒 输入 00:00 至 {League.Insights.Timeline.Clock(game.Seconds)} 的时间。");
                time.Focus();
                return;
            }
            if (Insert(new(minutes * 60 + seconds, label.Text.Trim()))) label.Clear();
        });
        marks = List("ReviewMarks", "本局书签、收藏与死亡分类");
        void Open()
        {
            if (marks.SelectedItem is not ReviewMark mark) return;
            if (Timeline == null)
            {
                Message?.Invoke("读取或导入时间线后可点击标记定位。");
                return;
            }
            Tabs.SelectedTab = Playback;
            Timeline.Locate(mark.Second);
        }
        Add(create, "LocateMark", "定位", Open);
        marks.DoubleClick += (_, _) => Open();
        Add(create, "RemoveMark", "移除标记", () =>
        {
            if (marks.SelectedItem is ReviewMark selected)
                Commit(journal with { Marks = journal.Marks.Where(m => m != selected).ToArray() });
        });
        deathHint = Hint("缺少本人死亡记录，暂不可分类。可手动添加时间书签。");
        var classify = Bar();
        deaths = Choice("ReviewDeaths", "选择本人死亡时间", 310);
        deaths.Text = "暂无死亡记录";
        var cause = Choice("ReviewCause", "手动归类死亡原因", 133);
        cause.Items.AddRange([.. Enum.GetValues<DeathReason>().Cast<object>()]);
        cause.SelectedIndex = 0;
        classify.Controls.AddRange([deaths, cause]);
        assignCause = Add(classify, "SetDeathCause", "保存分类", () =>
        {
            if (deaths.SelectedItem is Moment death && cause.SelectedItem is DeathReason reason)
                Insert(new(Math.Min(game.Seconds, death.Time), "", MomentKind.死亡, reason));
        });
        deaths.Enabled = assignCause.Enabled = false;
        Marks.Controls.AddRange([marks, classify, deathHint, create, Hint("在比赛时间线添加当前时间书签或收藏选中事件。双击下方记录可回看，删除时间线会保留这些私人标记。")]);
    }

    private bool Insert(ReviewMark mark)
    {
        if (!journal.Marks.Contains(mark))
        {
            var retained = journal.Marks.Where(m => mark.Cause == null || m.Cause == null || m.Second != mark.Second);
            if (!Commit(journal with { Marks = retained.Append(mark).OrderBy(m => m.Second).ToArray() })) return false;
        }
        marks.SelectedItem = mark;
        return true;
    }

    internal void Bookmark()
    {
        if (Timeline == null) return;
        time.Text = League.Insights.Timeline.Clock(Timeline.Second);
        Tabs.SelectedTab = Marks;
        label.Focus();
    }

    internal void Favorite()
    {
        if (Timeline?.Selected is not { } selected)
        {
            Message?.Invoke("请先选中要收藏的事件。");
            return;
        }
        var mark = new ReviewMark(Math.Min(game.Seconds, selected.Time), selected.Caption, selected.Kind);
        if (Insert(mark))
        {
            if (selected.Kind == MomentKind.死亡) deaths.SelectedIndex = deaths.Items.IndexOf(selected);
            Tabs.SelectedTab = Marks;
        }
    }
}
