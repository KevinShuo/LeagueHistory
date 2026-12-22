using League.Clients;
using System.Drawing.Imaging;
using System.Net;

namespace League.Insights;

internal static partial class Review
{
    public static string Summary(Game game, IReadOnlyList<Game> games) => ReviewAnalysis.Local(game, games);

    internal static Form Dialog(string title, bool night) => new()
    {
        Text = title,
        ClientSize = new Size(792, 566),
        MinimumSize = new Size(580, 500),
        AutoScaleMode = AutoScaleMode.Dpi,
        StartPosition = FormStartPosition.CenterParent,
        ShowInTaskbar = false,
        MinimizeBox = false,
        BackColor = Studio.Background(night),
        ForeColor = Studio.Ink(night),
        Padding = new Padding(16)
    };

    internal static Button ActionButton(Control parent, string label)
    {
        var button = new Button
        {
            Text = label, AutoSize = true, Padding = new Padding(7, 4, 7, 4), FlatStyle = FlatStyle.Flat,
            Cursor = Cursors.Hand, Size = Size.Empty,
            BackColor = Color.FromArgb(135, 95, 42), ForeColor = Color.White
        };
        button.FlatAppearance.BorderSize = 0;
        parent.Controls.Add(button);
        return button;
    }

    internal static string AnalysisFailure(Exception ex) => ex switch
    {
        OperationCanceledException => "AI 请求超时，可稍后重试。",
        HttpRequestException { StatusCode: HttpStatusCode.Unauthorized } => "API Key 无效，请检查官方 API 设置。",
        HttpRequestException { StatusCode: HttpStatusCode.PaymentRequired } => "API 余额不足，请检查账户。",
        HttpRequestException { StatusCode: HttpStatusCode.TooManyRequests } => "请求频繁，请稍后重试。",
        HttpRequestException => "未能连接 AI 服务，请检查网络或稍后重试。",
        _ => "AI 没有返回可核对的分析，请稍后重试。"
    };

    public static void Show(FormMain owner, Game game, IReadOnlyList<Game> games, bool live,
        Archive? archive = null, Profile? profile = null, Form? taskList = null, PracticePlan? link = null)
    {
        using var dialog = Dialog("联盟视界 · 赛后复盘", owner.NightMode);
        var screen = Screen.FromControl(owner).WorkingArea;
        var size = owner.LogicalToDeviceUnits(new Size(930, 700));
        var minimum = owner.LogicalToDeviceUnits(new Size(735, 600));
        dialog.MinimumSize = new Size(Math.Min(minimum.Width, screen.Width), Math.Min(minimum.Height, screen.Height));
        dialog.ClientSize = new Size(Math.Min(size.Width, screen.Width - 28), Math.Min(size.Height, screen.Height - 60));
        Controls.ThemeDrawing.Caption(dialog,owner.NightMode);
        using var cancellation = new CancellationTokenSource();
        var account = FormMain.Globals.CurrentPuuid;
        var region = FormMain.Globals.sgpClient.SgpServerId;
        bool CanReplay() => live && (profile == null || owner.Live(profile)) &&
            Game.Known(account) && (!Game.Known(game.OwnerId) || game.OwnerId == account)
            && account == FormMain.Globals.CurrentPuuid
            && region == FormMain.Globals.sgpClient.SgpServerId && LcuManager.Instance.State == LcuConnectionState.Connected;
        var header = new Label
        {
            Dock = DockStyle.Top, Height = owner.LogicalToDeviceUnits(46), TextAlign = ContentAlignment.MiddleLeft,
            Text = $"{(game.Win ? "胜利" : "失败")}     {game.Hero}     ·     {game.Mode}     ·     {game.At:yyyy-MM-dd HH:mm}"
        };
        var report = new TextBox
        {
            Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, Multiline = true, ReadOnly = true,
            ScrollBars = ScrollBars.Vertical, BackColor = dialog.BackColor, ForeColor = dialog.ForeColor,
            TabStop = false
        };
        using var font = new Font("Microsoft YaHei UI", 11);
        report.Font = font;
        using var headingFont = new Font("Microsoft YaHei UI", 12, FontStyle.Bold);
        header.Font = headingFont;
        header.ForeColor = Studio.Accent(owner.NightMode);
        string local = Summary(game, games);
        report.Text = local + "\r\n\r\nAI 复盘可根据结算数据选择练习重点，仅在确认后联网。";
        var actions = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true };
        var fetch = ActionButton(actions, "读取时间线");
        var import = ActionButton(actions, "导入 JSON");
        var forget = ActionButton(actions, "删除时间线");
        fetch.Visible = forget.Visible = false;
        var ai = ActionButton(actions, "AI 复盘");
        var coach = ActionButton(actions, "多局教练");
        coach.Click += (_, _) => Coach.Show(owner, games, dialog);
        var bookmark = ActionButton(actions, "添加书签");
        var favorite = ActionButton(actions, "收藏事件");
        var replay = ActionButton(actions, "下载录像");
        var seek = ActionButton(actions, "定位录像");
        seek.Visible = false;
        var share = ActionButton(actions, "分享长图");
        var export = ActionButton(actions, "导出报告");
        var status = new Label { Dock = DockStyle.Bottom, Height = owner.LogicalToDeviceUnits(32),
            AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft, ForeColor = Studio.Muted(owner.NightMode),
            Text = "读取或导入后，解析的时间线将保存在本地档案。可单独删除。" };
        var body = new ReviewWorkbench(game, games, archive, profile, owner.NightMode);
        body.Summary.Controls.Add(report);
        body.Message += text => status.Text = text;
        bookmark.Click += (_, _) => body.Bookmark();
        favorite.Click += (_, _) => body.Favorite();
        if (taskList != null) body.Tabs.SelectedTab = body.Notes;
        if (link != null) body.Link(link);
        dialog.FormClosing += (_, e) =>
        {
            if (body.Dirty && !body.Save() && League.Controls.Notice.Show(dialog,
                "私人笔记未能保存。是否放弃未保存的修改并关闭？", "复盘笔记", MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            {
                e.Cancel = true;
                return;
            }
            cancellation.Cancel();
        };
        dialog.Controls.AddRange([body, header, actions, status]);
        TimelineView? timeline = null;
        HttpClient? replayClient = null;
        CancellationTokenSource? seeking = null;
        bool stored = false;
        bool Closed() => dialog.IsDisposed || cancellation.IsCancellationRequested;
        void UpdateActions()
        {
            bool selected = body.Tabs.SelectedTab == body.Playback;
            fetch.Text = timeline == null ? "读取时间线" : "重新读取";
            fetch.Visible = selected && live;
            import.Visible = selected;
            bookmark.Visible = favorite.Visible = selected && timeline != null && body.HasArchive;
            seek.Visible = selected && replayClient != null && timeline != null;
            forget.Visible = selected && stored;
            ai.Visible = share.Visible = coach.Visible = body.Tabs.SelectedTab == body.Summary;
            export.Visible = !selected;
            replay.Visible = selected || body.Tabs.SelectedTab == body.Summary || body.Tabs.SelectedTab == body.Visual;
        }
        body.Tabs.SelectedIndexChanged += (_, _) => UpdateActions();
        bool requestedHistory = false;
        body.Tabs.SelectedIndexChanged += async (_, _) =>
        {
            if (body.Tabs.SelectedTab != body.HistoryPage || requestedHistory ||
                archive == null || profile == null || game.Role is "" or "未知") return;
            requestedHistory = true;
            var previous = ReviewReport.History(game,games).Where(g => g.Role == game.Role).ToArray();
            try
            {
                var saved = await Task.Run(() => archive.ReadTimelines(profile,previous),cancellation.Token);
                if (!Closed()) body.SetHistory(saved);
            }
            catch (Exception)
            {
                requestedHistory = false;
                if (!Closed()) status.Text = "读取同英雄历史时间线失败，仍可查看结算对照。";
            }
        };
        UpdateActions();
        async Task Seek(int second)
        {
            if (Closed() || replayClient == null) return;
            if (!CanReplay() || replayClient != FormMain.Globals.lcuClient.Client)
            {
                replayClient = null;
                seek.Visible = false;
                status.Text = "客户端会话已切换，请重新播放本局录像。";
                return;
            }
            seeking?.Cancel();
            using var current = CancellationTokenSource.CreateLinkedTokenSource(cancellation.Token);
            seeking = current;
            bool ok;
            try { ok = await ReplayService.SeekAsync(second, current.Token); }
            catch (Exception) { ok = false; }
            if (seeking != current) return;
            seeking = null;
            if (Closed() || current.IsCancellationRequested) return;
            status.Text = ok ? $"已请求将当前录像定位到 {Timeline.Clock(second)}。" :
                "请等待录像加载，并确认 game.cfg 的 [General] 已设置 EnableReplayApi=1，再重试。";
        }
        void Busy(bool value)
        {
            fetch.Enabled = live && !value;
            import.Enabled = forget.Enabled = ai.Enabled = export.Enabled = !value;
        }
        void Present(Timeline source, string label, bool open)
        {
            timeline = new TimelineView(source, owner.NightMode, label, game.MapId);
            timeline.ReplayRequested += async second => await Seek(second);
            body.Attach(timeline);
            if (open) body.Tabs.SelectedTab = body.Playback;
            UpdateActions();
            var location = stored ? "已保存在本地档案，可单独删除。" : "本地保存失败，仅本次窗口可见。";
            status.Text = $"{label}    ·    {source.Frames.Count} 个采样，{source.Events.Count} 条事件。{location}";
        }
        dialog.Shown += async (_, _) =>
        {
            report.Select(0, 0);
            body.Tabs.Focus();
            if (archive == null || profile == null) return;
            Busy(true);
            try
            {
                var cached = await Task.Run(() => archive.ReadTimeline(profile, game), cancellation.Token);
                if (!Closed() && cached != null)
                {
                    stored = true;
                    Present(cached, "本地档案", false);
                }
            }
            catch (Exception)
            {
                if (!Closed()) status.Text = "无法读取本地时间线，可重新导入或从客户端读取。";
            }
            finally { if (!Closed()) Busy(false); }
        };
        async Task Load(string? path)
        {
            var client = FormMain.Globals.lcuClient.Client;
            if (path == null && (!CanReplay() || client == null))
            {
                status.Text = "登录档案对应的账号后可读取客户端，也可导入本局的 Match-v5 时间线 JSON。";
                return;
            }
            Busy(true);
            status.Text = path == null ? "正在请求客户端时间线…" : "正在核对对局与账号…";
            try
            {
                Timeline source;
                if (path != null) source = await TimelineSource.FromFile(path, game, cancellation.Token);
                else if (client != null && account != null)
                    source = await TimelineSource.FromClient(client, game, account, cancellation.Token);
                else return;
                if (dialog.IsDisposed || cancellation.IsCancellationRequested) return;
                if (path == null && (!CanReplay() || client != FormMain.Globals.lcuClient.Client))
                {
                    status.Text = "客户端会话已切换，已忽略返回结果。";
                    return;
                }
                bool saved = false;
                if (archive != null && profile != null)
                {
                    try
                    {
                        await Task.Run(() => archive.StoreTimeline(profile, game, source), cancellation.Token);
                        saved = true;
                    }
                    catch (Exception) { /* The verified in-memory timeline remains usable. */ }
                }
                if (Closed()) return;
                var prior = stored;
                stored = saved;
                Present(source, path == null ? "客户端" : "本地导入", true);
                if (!saved && prior)
                {
                    stored = forget.Visible = true;
                    status.Text = "保存失败，当前窗口显示新数据。本地仍为先前的时间线，可单独删除。";
                }
            }
            catch (Exception ex)
            {
                if (!dialog.IsDisposed) status.Text = ex switch
                {
                    InvalidDataException => ex.Message,
                    OperationCanceledException => "读取超时，请稍后重试。",
                    _ when path == null => "客户端未提供可用时间线。可导入本局 Match-v5 时间线 JSON，结算报告仍可查看。",
                    _ => "时间线 JSON 无法读取，请检查格式和文件权限。"
                };
            }
            finally { if (!Closed()) Busy(false); }
        }
        export.Click += (_, _) =>
        {
            using var picker = new SaveFileDialog
            {
                Title = "导出本地统计报告（不含私人记录与 AI 内容）",
                Filter = "UTF-8 文本 (*.txt)|*.txt", FileName = $"联盟视界_复盘_{game.At:yyyyMMdd_HHmm}.txt"
            };
            if (picker.ShowDialog(dialog) != DialogResult.OK) return;
            try
            {
                ReviewReport.Export(picker.FileName, game, games, timeline?.Data);
                status.Text = "已导出结算、阶段分析和同英雄对照，不含私人记录和 AI 内容。";
            }
            catch (InvalidDataException ex) { status.Text = ex.Message; }
            catch (Exception) { status.Text = "无法导出报告，请检查目录权限与可用空间。"; }
        };
        fetch.Click += async (_, _) => await Load(null);
        import.Click += async (_, _) =>
        {
            using var picker = new OpenFileDialog { Filter = "Match-v5 时间线 (*.json)|*.json", Title = $"选择对局 {game.Id} 的时间线" };
            if (picker.ShowDialog(dialog) == DialogResult.OK) await Load(picker.FileName);
        };
        seek.Click += async (_, _) => { if (timeline != null) await Seek(timeline.Second); };
        forget.Click += async (_, _) =>
        {
            if (archive == null || profile == null || League.Controls.Notice.Show(dialog,
                "将删除本地档案和自动备份中的本局时间线，保留结算、私人书签、事件收藏、分类、笔记及导入源文件。是否继续？",
                "删除时间线", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            Busy(true);
            try
            {
                await Task.Run(() => archive.DeleteTimeline(profile, game));
                if (Closed()) return;
                seeking?.Cancel();
                body.Attach(null);
                timeline = null;
                stored = false;
                UpdateActions();
                report.Text = local;
                status.Text = "本局时间线已删除，可重新读取或导入。";
            }
            catch (Exception) { if (!Closed()) status.Text = "删除失败，请检查本地档案和备份文件权限。"; }
            finally { if (!Closed()) Busy(false); }
        };
        share.Click += (_, _) => Share(dialog, [game], "单局战报");
        if (!live)
        {
            fetch.Enabled = replay.Enabled = false;
            status.Text = "离线可导入本局 Match-v5 JSON，解析结果会保存在本地档案。播放录像需登录对应账号。";
        }
        ai.Click += async (_, _) =>
        {
            string? key = owner.GetAppConfig()?.DeepSeekApiKey?.Trim();
            if (string.IsNullOrEmpty(key))
            {
                League.Controls.Notice.Show(dialog, "请先在“功能配置 → 翻译与 AI”中填写 DeepSeek API Key。", "AI 复盘");
                return;
            }
            var highlights = timeline?.Data.Highlights ?? [];
            if (League.Controls.Notice.Show(dialog,
                "向 DeepSeek 官方 API 发送胜负、时长、模式、分路、击杀、助攻、本页指标和历史均值用于选择复盘重点。\r\n" +
                (highlights.Length > 0 ? "另含本局死亡、团队经济差变化及估算团战的相对时间和数字统计。\r\n" : "") +
                "不发送玩家身份、比赛编号、截图或备注。接口按用量计费，是否继续？",
                "确认 AI 复盘", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2)
                != DialogResult.Yes) return;
            Busy(true);
            body.Tabs.SelectedTab = body.Summary;
            report.Text = local + "\r\n\r\n正在分析结算数据…";
            string answer;
            try
            {
                answer = await ReviewAnalysis.AnalyzeAsync(key, game, ReviewAnalysis.Compare(game, games), cancellation.Token, highlights);
            }
            catch (Exception ex) { answer = AnalysisFailure(ex); }
            if (dialog.IsDisposed || cancellation.IsCancellationRequested) return;
            report.Text = local + "\r\n\r\n" + answer;
            if (body.Tabs.SelectedTab != body.Summary) status.Text = "AI 复盘已结束，请在结算报告中查看结果。";
            report.SelectionStart = report.TextLength;
            report.ScrollToCaret();
            Busy(false);
        };
        bool ready = false;
        replay.Click += async (_, _) =>
        {
            if (!CanReplay())
            {
                status.Text = "客户端未连接或账号已切换，请重新登录后再试。";
                return;
            }
            replay.Enabled = false;
            var client = FormMain.Globals.lcuClient.Client;
            status.Text = ready ? "正在请求播放…" : "正在检查并下载录像，请稍候…";
            try
            {
                if (ready)
                {
                    bool started = await FormMain.Globals.lcuClient.PlayReplayAsync(game.Id);
                    if (dialog.IsDisposed) return;
                    replayClient = started && CanReplay() && client == FormMain.Globals.lcuClient.Client ? client : null;
                    seek.Visible = replayClient != null && timeline?.Visible == true;
                    status.Text = replayClient != null ? "已请求播放。待本局录像打开，点事件、热图或曲线可联动当前录像。" : "播放失败，请检查客户端状态或重新下载。";
                    ready = replayClient != null;
                }
                else
                {
                    var result = await FormMain.Globals.lcuClient.DownloadReplayAsync(game.Id);
                    if (dialog.IsDisposed) return;
                    ready = result is ReplayDownloadResult.Success or ReplayDownloadResult.AlreadyExists;
                    status.Text = result switch
                    {
                        ReplayDownloadResult.Success => "下载完成，可播放录像。",
                        ReplayDownloadResult.AlreadyExists => "本地已有录像，可直接播放。",
                        ReplayDownloadResult.Incompatible => "录像已过期或与当前版本不兼容。",
                        ReplayDownloadResult.Timeout => "下载超时，请检查网络后重试。",
                        _ => "下载失败，请确认客户端已连接且本局提供录像。"
                    };
                }
            }
            catch (Exception)
            {
                ready = false;
                if (!dialog.IsDisposed) status.Text = "客户端连接异常，请重试。";
            }
            finally
            {
                if (!dialog.IsDisposed)
                {
                    replay.Enabled = true;
                    replay.Text = ready ? "播放录像" : "重试下载";
                }
            }
        };
        dialog.ShowDialog(taskList ?? owner);
    }

    public static void Share(IWin32Window owner, IReadOnlyList<Game> games, string title)
    {
        if (games.Count == 0)
        {
            League.Controls.Notice.Show(owner, "当前范围没有可分享的战绩。", "分享长图");
            return;
        }
        bool night = owner is FormMain main ? main.NightMode : owner is Control c && c.BackColor.GetBrightness() < .5;
        using var dialog = Dialog("联盟视界 · 长图预览", night);
        Controls.ThemeDrawing.Caption(dialog,night);
        var art = new ReviewArt(games, title);
        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true };
        var alias = new TextBox { BackColor = Studio.Sheet(night), ForeColor = Studio.Ink(night), BorderStyle = BorderStyle.FixedSingle, PlaceholderText = "选填署名，默认匿名", MaxLength = 9, Width = 162, Margin = new(3, 10, 8, 3) };
        bar.Controls.Add(alias);
        var prev = ActionButton(bar, "上页");
        var next = ActionButton(bar, "下页");
        var copy = ActionButton(bar, "复制本页");
        var save = ActionButton(bar, "另存本页 PNG");
        var status = new Label { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(0, 8, 0, 0) };
        var canvas = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        var preview = new PictureBox { SizeMode = PictureBoxSizeMode.Zoom };
        canvas.Controls.Add(preview);
        dialog.Controls.AddRange([canvas, bar, status]);
        int page = 0;
        void Fit()
        {
            if (preview.Image is not Image image) return;
            int w = Math.Clamp(canvas.Width - SystemInformation.VerticalScrollBarWidth - 4, 1, image.Width);
            preview.Size = new Size(w, w * image.Height / image.Width);
        }
        void RefreshPreview()
        {
            var original = preview.Image;
            preview.Image = art.Render(page, alias.Text);
            original?.Dispose();
            canvas.AutoScrollPosition = Point.Empty;
            Fit();
            prev.Enabled = page > 0;
            next.Enabled = page + 1 < art.Pages;
            status.Text = $"第 {page + 1} / {art.Pages} 页    ·    仅导出当前预览，隐藏账号、其他玩家和私人备注。";
        }
        canvas.SizeChanged += (_, _) => Fit();
        alias.TextChanged += (_, _) => RefreshPreview();
        prev.Click += (_, _) => { page--; RefreshPreview(); };
        next.Click += (_, _) => { page++; RefreshPreview(); };
        copy.Click += (_, _) =>
        {
            try
            {
                Clipboard.SetImage(preview.Image!);
                status.Text = $"已复制第 {page + 1} 页。";
            }
            catch (System.Runtime.InteropServices.ExternalException) { status.Text = "剪贴板正忙，请重试。"; }
        };
        save.Click += (_, _) =>
        {
            using var picker = new SaveFileDialog
            {
                Filter = "PNG 图片|*.png", FileName = $"联盟视界_{DateTime.Now:yyyyMMdd}_{page + 1}.png"
            };
            if (picker.ShowDialog(dialog) != DialogResult.OK) return;
            try
            {
                preview.Image!.Save(picker.FileName, ImageFormat.Png);
                status.Text = $"已保存第 {page + 1} 页。";
            }
            catch (Exception) { status.Text = "图片保存失败，请检查目录权限和磁盘空间。"; }
        };
        RefreshPreview();
        try { dialog.ShowDialog(owner); }
        finally { preview.Image?.Dispose(); }
    }
}
