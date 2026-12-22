using League.Models;
using System.Diagnostics;

namespace League.Controls
{
    public partial class PlayerCardControl : UserControl
    {
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        internal bool Ally { get; set; }
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        internal League.Models.PlayerMatchInfo? InsightInfo { get; set; }
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        internal Label? Badge { get; set; }
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        internal string Lane { get; set; } = "未知";
        internal void Explain(string text)
        {
            if (Badge != null) _nameToolTip.SetToolTip(Badge, text);
        }
        public bool IsLoading { get; private set; }
        // 用来精准判断“这个卡片到底属于谁、选了什么英雄”
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public long CurrentSummonerId { get; set; } = 0;
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public int CurrentChampionId { get; set; } = 0;
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public string CurrentPuuId { get; set; } ="";
        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public int RetryCount { get; set; } = 0;

        // 保存完整玩家名称
        private string _fullPlayerName = "";
        private readonly ToolTip _nameToolTip = new ToolTip();   // 只创建一次，解决慢的问题

        public PlayerCardControl()
        {
            InitializeComponent();

            // 设置等级显示成黑色半透明
            SetLabelBackColor();

            // 绑定点击事件
            lblPlayerName.LinkClicked += LblPlayerName_LinkClicked;
            lblPlayerName.Cursor = Cursors.Hand;   // 鼠标变成手型，提示可点击

            // 初始化 Tooltip 属性（可选优化）
            PrepareCard();
            _nameToolTip.AutoPopDelay = 12000;
            _nameToolTip.InitialDelay = 300;      // 悬停多久开始显示（毫秒），越小越灵敏
            _nameToolTip.ReshowDelay = 200;
            _nameToolTip.ShowAlways = true;
        }

        private void SetLabelBackColor()
        {
            // 1. 基础设置
            lblSummonerLevel.Parent = picHero;          // 必须设成图片的子控件
            lblSummonerLevel.AutoSize = false;
            lblSummonerLevel.ForeColor = Color.White;
            lblSummonerLevel.TextAlign = ContentAlignment.MiddleRight;
            lblSummonerLevel.Font = new Font("微软雅黑", 6F, FontStyle.Bold);  // 可按需调整
                                                                           // 2. 固定大小（根据你图片大小调整，这里假设数字最多3位数）
            lblSummonerLevel.Size = new Size(40, 10);         // 宽高自己微调
                                                              // 3. 定位到右下角（关键！）
            lblSummonerLevel.Location = new Point(
        picHero.Width - lblSummonerLevel.Width - 1,   // 右边留4像素边距
                picHero.Height - lblSummonerLevel.Height - 1  // 下边留4像素边距
            );
            // 4. 半透明黑色背景（真正有效的方法）
            lblSummonerLevel.BackColor = Color.FromArgb(160, 0, 0, 0);   // 160是透明度，可调 100~200
        }
        public ListView ListViewControl
        {
            get { return listViewGames; }
        }

        private Image? ownedAvatar;
        private int avatarGeneration;

        public void SetAvatarOnly(Image? avatar)
        {
            avatarGeneration++;
            var previous = ownedAvatar;
            ownedAvatar = avatar == null ? null : (Image)avatar.Clone();
            picHero.Image = ownedAvatar;
            previous?.Dispose();
        }

        internal async Task LoadAvatar(int hero)
        {
            SetAvatarOnly(null);
            if (hero <= 0) return;
            int generation = avatarGeneration;
            try
            {
                using var image = await FormMain.Globals.resLoading.GetChampionIconAsync(hero);
                if (image == null || IsDisposed || !IsHandleCreated) return;
                void Apply()
                {
                    if (!IsDisposed && generation == avatarGeneration && hero == CurrentChampionId) SetAvatarOnly(image);
                }
                if (InvokeRequired) await InvokeAsync(Apply); else Apply();
            }
            catch (Exception e) { Infrastructure.AppEvents.Failed("card.icon",e); }
        }

        /// <summary>
        /// 设置玩家信息
        /// </summary>
        /// <param name="fullName">完整名称（带#标签），用于点击复制。如果为 null 则使用 playerName</param>
        public void SetPlayerInfo(string playerName, string soloRank, string flexRank, Image? heroImage, string isPublic, List<ListViewItem> recentGames, Color nameColor, long summonerId = 0, int championId = 0, string puuid = "", string? fullName = null, int summonerLevel = 0)
        {
            // 保存关键标识（最重要！）
            CurrentSummonerId = summonerId;
            CurrentChampionId = championId;
            CurrentPuuId = puuid ?? "";

            // 保存完整名称
            _fullPlayerName = string.IsNullOrWhiteSpace(fullName) ? playerName : fullName;

            //显示短名字
            lblPlayerName.Text = playerName;

            // 设置 Tooltip（鼠标悬停提示）,只对真正有完整名称的玩家显示提示
            UpdateNameToolTip();

            NameTint(nameColor);

            lblSoloRank.Text = $"{soloRank}";
            lblFlexRank.Text = $"{flexRank}";
            lblPrivacyStatus.Text = $"{isPublic}";
            SetAvatarOnly(heroImage);

            // 等级角标
            SetSummonerLevel(summonerLevel);

            IsLoading = playerName.Contains("加载中") || soloRank.Contains("加载中");

            listViewGames.BeginUpdate();
            listViewGames.Items.Clear();

            if (recentGames != null)
            {
                // 使用克隆的 ListViewItem 防止重复引用
                foreach (var item in recentGames)
                {
                    listViewGames.Items.Add((ListViewItem)item.Clone());
                }
            }

            listViewGames.EndUpdate();
            listViewGames.Refresh();

            //Debug.WriteLine($"当前 listViewGames 中共有 {listViewGames.Items.Count} 个项");
        }

        /// <summary>
        /// 右下角显示召唤师等级（白色小字）
        /// </summary>
        public void SetSummonerLevel(int level)
        {
            if (lblSummonerLevel == null || lblSummonerLevel.IsDisposed) return;

            void Apply()
            {
                if (level > 0)
                {
                    lblSummonerLevel.Text = level.ToString();
                    lblSummonerLevel.Visible = true;
                    lblSummonerLevel.ForeColor = Color.White;
                }
                else
                {
                    lblSummonerLevel.Text = "";
                    lblSummonerLevel.Visible = false;
                }
            }

            if (InvokeRequired) BeginInvoke(Apply);
            else Apply();
        }

        /// <summary>
        /// 更新 Tooltip（统一入口，方便维护）
        /// </summary>
        private void UpdateNameToolTip()
        {
            // 不需要提示的情况
            if (string.IsNullOrWhiteSpace(_fullPlayerName) ||
                _fullPlayerName == "隐藏玩家" ||
                _fullPlayerName == "加载中..." ||
                _fullPlayerName == "失败" ||
                _fullPlayerName.Contains("隐藏") ||
                !_fullPlayerName.Contains("#"))   // 没有 # 标签的也不提示
            {
                _nameToolTip.SetToolTip(lblPlayerName, null);   // 清除提示
                return;
            }

            // 正常玩家才显示
            _nameToolTip.SetToolTip(lblPlayerName, $"点击复制完整名称：\n{_fullPlayerName}");
        }

        /// <summary>
        /// 点击玩家名字 → 复制完整名称到剪贴板
        /// </summary>
        private void LblPlayerName_LinkClicked(object? sender, LinkLabelLinkClickedEventArgs e)
        {
            // 隐藏/加载/失败状态不复制
            if (string.IsNullOrWhiteSpace(_fullPlayerName) ||
                _fullPlayerName == "隐藏玩家" ||
                _fullPlayerName == "加载中..." ||
                _fullPlayerName == "失败" ||
                _fullPlayerName.Contains("隐藏"))
            {
                return;
            }

            try
            {
                Clipboard.SetText(_fullPlayerName);

                // 可选反馈
                string originalText = lblPlayerName.Text;
                lblPlayerName.Text = "已复制!";
                Task.Delay(700).ContinueWith(_ =>
                {
                    if (!IsDisposed && lblPlayerName != null)
                    {
                        try
                        {
                            if (lblPlayerName.InvokeRequired)
                                lblPlayerName.Invoke(() => lblPlayerName.Text = originalText);
                            else
                                lblPlayerName.Text = originalText;
                        }
                        catch { }
                    }
                });
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[PlayerCard] 复制名称失败: {ex.Message}");
            }
        }

        /// <summary>
        /// 外部更新完整名称时调用
        /// </summary>
        public void SetFullPlayerName(string fullName)
        {
            _fullPlayerName = fullName ?? "";
            UpdateNameToolTip();   // 统一走这里
        }

        #region 显示英雄熟练度

        private readonly ToolTip _masteryToolTip = new ToolTip
        {
            AutoPopDelay = 4000,
            InitialDelay = 200,
            ReshowDelay = 100,
            ShowAlways = true
        };

        /// <summary>
        /// 设置熟练度最高的英雄头像（加载卡片时调用）
        /// </summary>
        public void SetTopMasteries(List<ChampionMasteryInfo> masteries)
        {
            if (flpMastery == null || flpMastery.IsDisposed) return;

            void Apply()
            {
                flpMastery.SuspendLayout();

                // 先释放旧头像
                foreach (Control c in flpMastery.Controls)
                {
                    if (c is PictureBox pb)
                    {
                        pb.Image?.Dispose();
                        pb.Dispose();
                    }
                }

                // 再清空
                flpMastery.Controls.Clear();

                if (masteries == null || masteries.Count == 0)
                {
                    flpMastery.ResumeLayout();
                    return;
                }

                // 有多少显示多少（由 GetTopChampionMasteryAsync 的 topN 决定）
                foreach (var m in masteries)
                {
                    var pic = new PictureBox
                    {
                        Size = new Size(D(20), D(20)),
                        SizeMode = PictureBoxSizeMode.Zoom,
                        Margin = new Padding(1, 0, 1, 0),
                        Cursor = Cursors.Hand
                    };

                    if (m.Icon != null)
                    {
                        try { pic.Image = (Image)m.Icon.Clone(); }
                        catch { /* ignore */ }
                    }

                    _masteryToolTip.SetToolTip(pic, m.TooltipText);
                    flpMastery.Controls.Add(pic);
                }

                flpMastery.ResumeLayout();
            }

            if (InvokeRequired)
                BeginInvoke(Apply);
            else
                Apply();
        }

        #endregion
    }
}
