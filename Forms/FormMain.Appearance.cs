using League.Controls;
using MessageBox = League.Controls.Notice;
using League.Models;
using Microsoft.Win32;

namespace League;

public partial class FormMain
{
    public bool NightMode { get; private set; }
    public event Action? AppearanceChanged;

    private int Px(int logical) => LogicalToDeviceUnits(logical);
    private Color Paper => ThemeDrawing.Card(NightMode);
    private Color Surface => ThemeDrawing.Background(NightMode);
    private Color Ink => ThemeDrawing.Text(NightMode);
    private Color Accent => NightMode ? ThemeDrawing.Gold : ThemeDrawing.Bronze;
    private Color Muted => ThemeDrawing.Hint(NightMode);

    private void BuildFrame()
    {
        panel1.BorderStyle = BorderStyle.None;
        imageTabControl1.Dock = DockStyle.Fill;
        imageTabControl1.BringToFront();
        tabPage1.Text = "战绩查询";
        tabPage2.Text = "对战玩家";
        tabPage1.Padding = tabPage2.Padding = Padding.Empty;
        statusStrip1.AutoSize = false;
        statusStrip1.Height = Px(30);
        statusStrip1.Padding = new Padding(Px(150), 0, Px(15), 0);
        statusStrip1.SizingGrip = false;
        statusStrip1.RenderMode = ToolStripRenderMode.System;
        toolStripStatusLabelTip.Padding = new Padding(Px(18), 0, 0, 0);
        statusStrip1.Paint += (_, e) =>
        {
            int rail = _rail?.Width ?? Px(136);
            using var navy = new SolidBrush(ThemeDrawing.Navy);
            using var line = new Pen(ThemeDrawing.GoldLine(NightMode));
            e.Graphics.FillRectangle(navy, 0, 0, rail, statusStrip1.Height);
            e.Graphics.DrawLine(line, rail, 0, statusStrip1.Width, 0);
            TextRenderer.DrawText(e.Graphics, _compact ? "联盟" : "联盟视界", Font, new Rectangle(0, 0, rail, statusStrip1.Height),
                ThemeDrawing.Gold, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        };

        var header = new Panel { Dock = DockStyle.Top, Height = Px(70), Name = "SearchHeader" };
        label1.Text = "战绩查询";
        label1.Name = "MainTitle";
        label1.Font = new Font(Font.FontFamily, 15, FontStyle.Bold);
        label1.Disposed += (_, _) => label1.Font.Dispose();
        txtGameName.AccessibleName = "玩家名称和区号";
        txtGameName.PlaceholderText = "玩家名称#区号";
        txtGameName.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.Enter) return;
            e.SuppressKeyPress = true;
            btn_search.PerformClick();
        };
        var field = new ThemeSearchField(txtGameName);
        btn_search.Cursor = Cursors.Hand;
        btn_search.FlatStyle = FlatStyle.Flat;
        btn_search.FlatAppearance.BorderSize = 0;
        btn_search.Paint += (_, e) =>
        {
            var bounds = btn_search.ClientRectangle;
            var g = e.Graphics;
            g.Clear(header.BackColor);
            var hot = bounds.Contains(btn_search.PointToClient(Cursor.Position));
            var fill = !btn_search.Enabled ? Muted : ThemeDrawing.ActionFill(NightMode, hot);
            ThemeDrawing.Box(g, bounds, fill, Px(8));
            TextRenderer.DrawText(g, btn_search.Text, btn_search.Font, bounds, NightMode ? ThemeDrawing.Navy : Color.White,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            if (btn_search.Focused && ShowFocusCues)
                ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(bounds, -3, -3));
        };
        var local = new Button { Text="本地战绩",AccessibleName="打开本地战绩与复盘" };
        local.Click += (_,_) => Route("journal");
        header.Controls.AddRange([label1, field, btn_search, local]);
        void FitSearch()
        {
            var buttonWidth = Px(84);
            var left = Px(24);
            label1.Location = new Point(left, (header.Height-label1.Height)/2);
            var start = label1.Right+Px(28);
            int w = Math.Max(Px(88), Math.Min(Px(314),header.ClientSize.Width-start-buttonWidth-Px(32)));
            field.SetBounds(start, (header.Height-Px(36))/2, w, Px(36));
            btn_search.SetBounds(field.Right+Px(10), field.Top, buttonWidth, field.Height);
            local.Visible = header.Width >= btn_search.Right+Px(124);
            local.SetBounds(header.Width-Px(118),field.Top,Px(94),field.Height);
        }
        header.Resize += (_, _) => FitSearch();
        header.DpiChangedAfterParent += (_, _) => FitSearch();
        panelTab1.Controls.Add(header);
        panelMatchList.Dock = DockStyle.Fill;
        panelMatchList.BringToFront();
        FitSearch();
    }

    internal static bool SystemDark()
    {
        try
        {
            return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "AppsUseLightTheme", 1) is 0;
        }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return false;
        }
    }

    private void InstallAppearance()
    {
        if (_appConfig is null) return;
        SuspendLayout();
        try
        {
            BuildFrame();
            BuildSettings(_appConfig);
            ApplyPalette();
            SystemEvents.UserPreferenceChanged += OnWindowsPreference;
            Disposed += (_, _) => SystemEvents.UserPreferenceChanged -= OnWindowsPreference;
        }
        finally { ResumeLayout(true); }
    }

    private void OnWindowsPreference(object sender, UserPreferenceChangedEventArgs e)
    {
        if (!IsHandleCreated || IsDisposed || Disposing || _appConfig?.Theme != "系统") return;
        BeginInvoke(() =>
        {
            if (!IsDisposed && NightMode != SystemDark()) ApplyPalette();
        });
    }

    private void ApplyPalette()
    {
        ThemeDrawing.Palette = _appConfig?.AccentColor ?? "鎏金";
        NightMode = _appConfig?.Theme switch { "深色" => true, "浅色" => false, _ => SystemDark() };
        ThemeDrawing.Caption(this, NightMode);
        imageTabControl1.NightMode = NightMode;
        imageTabControl1.ItemSize = new Size(1, 1);
        BackColor = panel1.BackColor = Surface;
        statusStrip1.BackColor = Paper;
        statusStrip1.ForeColor = Muted;
        toolStripStatusLabelConnection.ForeColor = Accent;
        foreach (var page in new[] { tabPage1, tabPage2, tabPage3 }) StyleTree(page);
        AppearanceChanged?.Invoke();
        Invalidate(true);
    }

    // New match tabs and player cards are created after the client connects.
    private void OnChildAdded(object? sender, ControlEventArgs e)
    {
        if (e.Control is { IsDisposed: false } child) StyleTree(child);
    }

    private void StyleTree(Control c)
    {
        if (c is PictureBox or PlayerCardControl || c.Name is "lblSummonerLevel" or "ThemeOwned") return;
        if (c is TabPage page) page.UseVisualStyleBackColor = false;
        if (c is not TabControl)
        {
            if (c is not Label || c.ForeColor == Color.Black || c.ForeColor.IsSystemColor ||
                c.ForeColor == ThemeDrawing.Text(true) || c.ForeColor == ThemeDrawing.Text(false))
                c.ForeColor = Ink;
            if (c is not Label { BackColor.A: < 255 })
                c.BackColor = c switch
                {
                    ThemeSearchField => Surface,
                    TextBoxBase { Parent: ThemeSearchField } => Surface,
                    ThemeCard or TextBoxBase or ComboBox or NumericUpDown or ListView or Button => Paper,
                    TabPage => Surface,
                    { Name: "SearchHeader" or "SettingsMenu" } => Paper,
                    _ => c.Parent?.BackColor ?? Surface
                };
            if (c.Name == "MainTitle") c.ForeColor = ThemeDrawing.Title(NightMode);
            if (c.Parent is ThemeSearchField && c is Label) c.ForeColor = Muted;
            if (c is LinkLabel link && (link.Name != "lblPlayerName" ||
                link.LinkColor == Color.Black || link.LinkColor == ThemeDrawing.Gold ||
                link.LinkColor == ThemeDrawing.Bronze))
                link.LinkColor = link.VisitedLinkColor = link.ActiveLinkColor = Accent;
            if (c is ComboBox combo) combo.FlatStyle = FlatStyle.Flat;
            if (c is CheckBox check)
            {
                check.FlatStyle = FlatStyle.Flat;
                check.Cursor = Cursors.Hand;
                check.FlatAppearance.BorderColor = Accent;
            }
            if (c is Button button)
            {
                button.FlatStyle = FlatStyle.Flat;
                button.FlatAppearance.BorderColor = ThemeDrawing.Line(NightMode);
                button.FlatAppearance.MouseOverBackColor = ThemeDrawing.Selected(NightMode);
                button.Cursor = Cursors.Hand;
                button.UseVisualStyleBackColor = false;
            }
        }
        c.ControlAdded -= OnChildAdded;
        c.ControlAdded += OnChildAdded;
        foreach (Control child in c.Controls) StyleTree(child);
        if (c is ThemeChoices choices) choices.UpdateButtons();
    }

    private FlowLayoutPanel Stack(params Control[] children)
    {
        var stack = new FlowLayoutPanel
        {
            AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false,
            FlowDirection = FlowDirection.TopDown, Margin = Padding.Empty
        };
        stack.Controls.AddRange(children);
        return stack;
    }

    private FlowLayoutPanel Row(params Control[] controls)
    {
        var row = Stack();
        row.FlowDirection = FlowDirection.LeftToRight;
        row.Margin = new Padding(0, 0, 0, Px(5));
        foreach (var c in controls)
        {
            c.Anchor = AnchorStyles.Left;
            c.Margin = new Padding(0, Px(3), Px(18), Px(3));
            if (c is Label or ButtonBase)
            {
                c.AutoSize = true;
                c.MaximumSize = new Size(Px(560), 0);
            }
            if (c is Button b) b.Padding = new Padding(Px(9), Px(4), Px(9), Px(4));
            row.Controls.Add(c);
        }
        return row;
    }

    private GroupBox Block(string title, params Control[] rows)
    {
        var box = new ThemeCard
        {
            Text = title, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MinimumSize = new Size(Px(620), 0), Padding = new Padding(Px(21), Px(44), Px(17), Px(15)),
            Margin = new Padding(0, 0, 0, Px(18))
        };
        var stack = Stack(rows);
        stack.Dock = DockStyle.Top;
        box.Controls.Add(stack);
        return box;
    }

    private void BuildSettings(LeagueConfig config)
    {
        // Keep the original controls and their save/hotkey bindings. Only their containers change.
        var left = Stack();
        left.Name = "SettingsMenu";
        left.Padding = new Padding(Px(15), Px(21), Px(12), Px(16));
        left.Dock = DockStyle.Left;
        left.AutoScroll = true;
        left.AutoSize = false;
        left.Width = Px(212);
        var right = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
        var search = new TextBox { PlaceholderText = "搜索设置", Width = Px(172), AccessibleName = "搜索设置" };
        var theme = new ComboBox { Width = Px(172), DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "主题" };
        theme.Items.AddRange(["系统", "浅色", "深色"]);
        theme.SelectedIndex = Math.Max(0, theme.Items.IndexOf(config.Theme));
        theme.SelectedIndexChanged += (_, _) =>
        {
            if (_syncingPreferences) return;
            config.Theme = theme.Text;
            ApplyPalette();
            SaveAppConfig();
        };
        var empty = new Label { Text = "未找到设置，请换个关键词。", AutoSize = true, Visible = false };
        var groups = new List<(ThemeNavButton Nav, FlowLayoutPanel Page, string Index)>();
        var sidebar = Stack();
        var caption = new Label { Text = "功能配置", Name = "MainTitle", AutoSize = true, Font = new Font(Font.FontFamily, 14, FontStyle.Bold),
            Margin = new Padding(Px(6),0,0,Px(17)) };
        caption.Disposed += (_, _) => caption.Font.Dispose();
        left.Controls.AddRange([caption, new ThemeSearchField(search) { Size = new Size(Px(172),Px(34)) },
            sidebar, empty, new Label
        {
            Text = "主题", AutoSize = true, Margin = new Padding(Px(3), Px(22), 0, Px(4))
        }, new ThemeChoices(theme, Px(56), Px(33)) { Margin = new Padding(Px(3),Px(6),0,0) }]);
        var index = 0;
        void SelectGroup(int selected)
        {
            index = selected;
            right.SuspendLayout();
            right.AutoScrollPosition = Point.Empty;
            for (int i = 0; i < groups.Count; i++)
            {
                var (button, page, _) = groups[i];
                page.Visible = i == index;
                button.BackColor = Paper;
                button.Active = i == index;
                button.Invalidate();
                button.FlatAppearance.BorderSize = 0;
            }
            right.ResumeLayout(true);
        }

        void AddGroup(string title, string tags, Action reset, params Control[] blocks)
        {
            var nav = new ThemeNavButton(groups.Count+5)
            {
                Text = title, TextAlign = ContentAlignment.MiddleLeft, Size = new Size(Px(172), Px(40)),
                Margin = new Padding(Px(3), Px(9), Px(3), 0), Padding = new Padding(Px(10), 0, 0, 0)
            };
            int slot = groups.Count;
            nav.Click += (_, _) => SelectGroup(slot);
            var heading = new Label { Text = title, Name = "MainTitle", Font = new Font(Font.FontFamily, 15f, FontStyle.Bold) };
            heading.Disposed += (_, _) => heading.Font.Dispose();
            var restore = new Button { Text = "恢复本组默认值" };
            restore.Click += (_, _) =>
            {
                if (MessageBox.Show(this, $"恢复“{title}”的开关、选项和快捷键？\n保留凭据、自定义文本、预选列表、皮肤和历史数据。",
                    "恢复本组默认值", MessageBoxButtons.OKCancel, MessageBoxIcon.Question,
                    MessageBoxDefaultButton.Button2) != DialogResult.OK) return;
                reset();
                _hotkeyManager?.ApplyConfig(config);
                SaveAppConfig();
            };
            var header = new Panel { Height = Px(40), Margin = new Padding(0,0,0,Px(17)) };
            heading.AutoSize = true;
            restore.Size = new Size(Px(124), Px(33));
            header.Controls.AddRange([heading, restore]);
            header.Resize += (_, _) =>
            {
                heading.Location = new Point(0, (header.Height-heading.Height)/2);
                restore.Location = new Point(header.Width-restore.Width, (header.Height-restore.Height)/2);
            };
            var body = Stack([header, .. blocks]);
            body.Visible = false;
            body.Location = new Point(Px(27), Px(19));
            void FitBlocks()
            {
                int width = Math.Clamp(right.ClientSize.Width-Px(65), Px(620), Px(920));
                header.Width = width;
                foreach (var block in blocks)
                    block.MinimumSize = new Size(width,0);
            }
            right.SizeChanged += (_, _) =>
            {
                FitBlocks();
                if (body.Visible) right.PerformLayout();
            };
            right.DpiChangedAfterParent += (_, _) => FitBlocks();
            FitBlocks();
            right.Controls.Add(body);
            sidebar.Controls.Add(nav);
            groups.Add((nav, body, title + " " + tags + " " + string.Join(' ', blocks.Select(SearchText))));
        }

        var defaults = new LeagueConfig();
        label9.Text = "近期对局数量";
        checkBoxFilterMode.Text = "仅查询当前模式的对局";
        AddGroup("战绩与卡片", "过滤 场数 选人 胜率", () =>
        {
            checkBoxFilterMode.Checked = defaults.FilterByGameMode;
            cboCardMatchCount.SelectedIndex = 1;
        }, Block("选人阶段的战绩卡片", Row(label9, new ThemeChoices(cboCardMatchCount, Px(74), Px(34))), Row(checkBoxFilterMode)),
            Block("战绩统计", Row(new Label { Text = "查询数量影响近期胜率、英雄表现和评分。样本越少，单场结果对统计的影响越大。" })));

        chkAutoAccept.Text = "自动接受对局";
        label6.Text = "大厅或选人卡顿时重新启动界面。";
        label7.Text = "结束游戏客户端进程，释放仍在占用的资源。";
        AddGroup("自动化", "大厅 选择 组队 点赞", () =>
        {
            chkAutoAccept.Checked = chkSkipEndOfGameStats.Checked = chkSkipHonor.Checked = false;
            chkReturnToLobbyAfterGame.Checked = defaults.EnableReturnToLobbyAfterGame;
            cboAutoAcceptDelay.SelectedIndex = 0;
        }, Block("进入对局", Row(chkAutoAccept), Row(lblAutoAcceptDelay, new ThemeChoices(cboAutoAcceptDelay, Px(87), Px(33)))),
            Block("结束对局", Row(chkSkipHonor), Row(chkSkipEndOfGameStats), Row(chkReturnToLobbyAfterGame)),
            Block("客户端维护", Row(btnRestartUx, label6), Row(btnCloseClients, label7)));

        lkbPreliminary.Text = "配置英雄优先级与抢英雄";
        labChampionSkinBrowser.Text = "浏览英雄并设置默认皮肤";
        chkAutoSkinSelect.Text = "选人时自动切换到已拥有的默认皮肤";
        AddGroup("英雄与皮肤", "单排 双排 位置 分路", () =>
        {
            foreach (var box in new[] { chkNormal, chkRanked, chkAram, chkNexus, chkUrf, chkPickUrf, chkClassic, chkBot, chkAutoSkinSelect })
                box.Checked = false;
        }, Block("英雄预选", Row(lkbPreliminary), Row(chkNormal, chkRanked), Row(chkAram, chkNexus),
                Row(chkUrf, chkPickUrf), Row(chkClassic, chkBot)),
            Block("皮肤偏好", Row(labChampionSkinBrowser), Row(chkAutoSkinSelect)));

        label2.Text = "游戏内请先用 Tab 选择聊天频道。全队快捷键会发送双方战绩。";
        label3.Text = "自定义消息每行一条，与战绩消息共用快捷键。";
        label8.Text = "统计仅描述对局和信号次数，无法确认个人投票或意图。私人备注不会随消息发送。";
        txtCustomContent.Size = new Size(Px(560), Px(150));
        txtCustomContent.ScrollBars = ScrollBars.Vertical;
        AddGroup("消息与快捷键", "热键 绑定 文本 聊天 发送", () =>
        {
            chkHideSelf.Checked = chkUseChampionName.Checked = false;
            rbModeMatch.Checked = true;
            txtHotkeyChampSelect.Text = config.HotkeyChampSelect = defaults.HotkeyChampSelect;
            txtHotkeyMyTeam.Text = config.HotkeyMyTeam = defaults.HotkeyMyTeam;
            txtHotkeyFullTeam.Text = config.HotkeyFullTeam = defaults.HotkeyFullTeam;
        }, Block("发送内容", Row(rbModeMatch, rbModeCustom), Row(chkHideSelf), Row(chkUseChampionName),
                Row(label2), Row(label3), Row(txtCustomContent), Row(label8)),
            Block("单击输入框后按下组合键", Row(lblHotkeyChampSelect, txtHotkeyChampSelect),
                Row(lblHotkeyMyTeam, txtHotkeyMyTeam), Row(lblHotkeyFullTeam, txtHotkeyFullTeam)));

        foreach (var secret in new[] { txtDeepSeekApiKey, txtDeepSeekToken, txtDeepSeekCookie })
        {
            secret.Multiline = false;
            secret.UseSystemPasswordChar = true;
            secret.Width = Px(560);
        }
        lblApiTip.Text = "复盘使用 DeepSeek 官方 API，按量计费。输入密钥后离开输入框即可保存。";
        lblChatFeatureTip.Text = "截图识别使用网页版，图片将发往 DeepSeek。官方 API 的截图识别暂未实现。";
        lnkChatOcrFolder.Text = "打开 ChatOcr 截图目录";
        lblHotkeyCalibrate.Text = "校准快捷键";
        var web = Block("DeepSeek 网页登录", Row(lblWebAuthTip), Row(btnOpenDeepSeekLogin, btnClearWebAuth, lblWebAuthStatus),
            Row(lblToken), Row(txtDeepSeekToken), Row(lblCookie), Row(txtDeepSeekCookie));
        var prompts = Block("翻译提示词", Row(lblChatOcrPrompt), Row(txtChatOcrPrompt), Row(lblChatTranslatePrompt),
            Row(txtChatTranslatePrompt), Row(btnResetChatPrompts));
        txtChatOcrPrompt.Size = txtChatTranslatePrompt.Size = new Size(Px(560), Px(96));
        // ApplyChatTranslateEnabledUi still controls these sections, independently of the review API key.
        grpWebAuth = web;
        grpChatPrompts = prompts;
        grpApiAuth = Block("AI 复盘密钥", Row(lblApiTip), Row(txtDeepSeekApiKey));
        var provider = Row(lblProvider, cboChatProvider);
        var language = Row(chkChatAutoTranslate, lblChatTargetLang, cboChatTargetLang);
        var capture = Block("截图与悬浮窗", Row(lblHotkeyShow, txtChatHotkeyShow, lblHotkeyHide, txtChatHotkeyHide),
            Row(chkChatOverlayClickThrough), Row(lblHotkeyCalibrate, txtChatHotkeyCalibrate),
            Row(new Label { Text = "按住 Z，按校准快捷键后拖选聊天区域。单击选框内确认或右键取消，最后松开 Z。" }),
            Row(btnCalibrateRegion, btnTestRecognize, lblChatRegion), Row(lnkChatOcrFolder));
        AddGroup("翻译与 AI", "OCR API Cookie userToken 截图 复盘 提示词 悬浮窗 识别 语言 热键", () =>
        {
            chkChatTranslateEnable.Checked = chkChatAutoTranslate.Checked = chkChatOverlayClickThrough.Checked = false;
            cboChatProvider.SelectedIndex = cboChatTargetLang.SelectedIndex = 0;
            txtChatHotkeyShow.Text = config.HotkeyChatShow = defaults.HotkeyChatShow;
            txtChatHotkeyHide.Text = config.HotkeyChatHide = defaults.HotkeyChatHide;
            txtChatHotkeyCalibrate.Text = config.HotkeyChatCalibrate = defaults.HotkeyChatCalibrate;
        }, grpApiAuth, Block("聊天翻译", Row(chkChatTranslateEnable), Row(lblChatFeatureTip), provider, language),
            web, capture, prompts);
        void ShowTranslationOptions()
        {
            grpApiAuth.Enabled = true;
            lblChatFeatureTip.Enabled = true;
            provider.Visible = chkChatTranslateEnable.Checked;
            web.Visible = language.Visible = capture.Visible = prompts.Visible =
                chkChatTranslateEnable.Checked && cboChatProvider.SelectedIndex == 0;
        }
        chkChatTranslateEnable.CheckedChanged += (_, _) => ShowTranslationOptions();
        cboChatProvider.SelectedIndexChanged += (_, _) => ShowTranslationOptions();
        ApplyChatTranslateEnabledUi();
        ShowTranslationOptions();

        var retention = new NumericUpDown { Minimum = 0, Maximum = int.MaxValue, Value = Math.Max(config.LogRetentionDays, 0) };
        retention.ValueChanged += (_, _) => { config.LogRetentionDays = (int)retention.Value; SaveAppConfig(); };
        AddGroup("隐私与数据", "档案 本地 备注 日志 天数 删除 黑名单 隐藏 清理 主题 深色 浅色", () =>
        {
            retention.Value = defaults.LogRetentionDays;
        }, Block("本地存储", Row(new Label { Text = "日志保留天数" }, retention, new Label { Text = "0 表示关闭自动清理，下次启动生效。" }),
                Row(new Label { Text = "本地档案和备注在数据中心管理。DeepSeek 登录信息在“翻译与 AI”中清除。" })),
            Block("项目与反馈", Row(label4, lk_QQGroup), Row(label5, lk_GitPro)));

        var accent = new ComboBox { DropDownStyle=ComboBoxStyle.DropDownList, AccessibleName="强调色" };
        accent.Items.AddRange(ThemeDrawing.Palettes);
        accent.SelectedIndex = Math.Max(0,accent.Items.IndexOf(config.AccentColor));
        var brightness = new NumericUpDown { Minimum=0,Maximum=100,Increment=5,Value=Math.Clamp(config.ArtworkBrightness,0,100),
            AccessibleName="首页背景亮度", Width=Px(90) };
        var scale = new NumericUpDown { Minimum=90,Maximum=115,Increment=5,Value=Math.Clamp(config.ReadingScale,90,115),
            AccessibleName="阅读缩放", Width=Px(90) };
        var motion = new CheckBox { Text="首页切换动画",Checked=config.EnableMotion };
        var compact = new CheckBox { Text="启动时折叠导航",Checked=config.CompactRail };
        var acceleration = new CheckBox { Text="允许 WPF 硬件加速（重启生效）",Checked=config.HardwareAcceleration };
        acceleration.CheckedChanged += (_,_) =>
        {
            if (_syncingPreferences) return;
            config.HardwareAcceleration = acceleration.Checked;
            SaveAppConfig();
        };
        var diagnostics = new Button { Text="打开运行诊断" };
        diagnostics.Click += (_,_) => Diagnostics();
        AddGroup("外观与诊断","颜色 背景 字号 动画 性能 缓存 备份 健康 硬件 加速 渲染",() =>
        {
            accent.SelectedIndex=0;
            motion.Checked=true;
            compact.Checked=false;
            acceleration.Checked=defaults.HardwareAcceleration;
            brightness.Value=defaults.ArtworkBrightness;
            scale.Value=defaults.ReadingScale;
        },Block("主题与导航",
            Row(new Label { Text="强调色" },ThemeChoices.Accents(accent,DeviceDpi)),
            Row(motion,compact),
            Row(acceleration,new Label { Text="可改善切页流畅度，部分显卡会占用更多内存。" })),
            Block("背景与阅读",Row(new Label { Text="首页原画亮度" },brightness,new Label { Text="%" }),
                Row(new Label { Text="首页、成长与复盘列表缩放" },scale,new Label { Text="%" })),
            Block("运行状态与本地维护",Row(diagnostics,new Label { Text="按住 Shift 启动安全模式，可恢复每日快照。" })));
        void UpdateAppearance(object? sender,EventArgs e)
        {
            if (_syncingPreferences) return;
            config.AccentColor = accent.Text;
            config.EnableMotion = motion.Checked;
            config.ArtworkBrightness = (int)brightness.Value;
            config.ReadingScale = (int)scale.Value;
            config.CompactRail = compact.Checked;
            if (sender == compact) RailSize(config.CompactRail);
            ApplyPalette();
            SaveAppConfig();
        }
        accent.SelectedIndexChanged += UpdateAppearance;
        motion.CheckedChanged += UpdateAppearance;
        compact.CheckedChanged += UpdateAppearance;
        brightness.ValueChanged += UpdateAppearance;
        scale.ValueChanged += UpdateAppearance;
        _syncPreferenceControls = () =>
        {
            theme.SelectedItem = config.Theme;
            accent.SelectedItem = config.AccentColor;
            brightness.Value = config.ArtworkBrightness;
            scale.Value = config.ReadingScale;
            motion.Checked = config.EnableMotion;
            compact.Checked = config.CompactRail;
        };

        tabControl1.Dispose();
        tabPage3.Controls.Add(right);
        tabPage3.Controls.Add(left);
        AppearanceChanged += () => SelectGroup(index);
        search.TextChanged += (_, _) =>
        {
            var keywords = search.Text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            int first = -1;
            for (int i = 0; i < groups.Count; i++)
            {
                var entry = groups[i];
                bool matches = keywords.All(k => entry.Index.Contains(k, StringComparison.OrdinalIgnoreCase));
                entry.Nav.Visible = matches;
                if (matches && first < 0) first = i;
            }
            empty.Visible = first < 0;
            SelectGroup(first);
        };
        search.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Escape) { search.Clear(); e.SuppressKeyPress = true; }
        };
        SelectGroup(0);
    }

    // Exclude all editable fields from the search index, especially credentials.
    private static string SearchText(Control c) =>
        (c is Label or ButtonBase or GroupBox ? c.Text : "") + " " +
        string.Join(' ', c.Controls.Cast<Control>().Select(SearchText));
}

