using League.Clients;
using League.Controls;
using League.Models;
using League.UIState;
using Newtonsoft.Json.Linq;
using System.Diagnostics;
using static League.FormMain;

namespace League.Managers
{
    /// <summary>
    /// 管理比赛详情显示和回放功能
    /// </summary>
    public class MatchDetailManager
    {
        private readonly FormMain _form;
        private ToolTip? _toolTip;

        public MatchDetailManager(FormMain form)
        {
            _form = form;
        }

        #region 比赛详情显示
        /// <summary>
        /// 显示比赛详情
        /// </summary>
        public void ShowMatchDetails(MatchInfo matchInfo)
        {
            try
            {
                Debug.WriteLine("显示比赛详情: " + matchInfo.SelfPlayer?.GameName + " - " + matchInfo.GameTime);

                if (!ValidateMatchData(matchInfo))
                    return;

                using var detailForm = CreateDetailForm(matchInfo);
                InitializeDetailForm(detailForm, matchInfo);
                detailForm.ShowDialog(_form);
            }
            catch (Exception ex)
            {
                Debug.WriteLine("显示详情失败: " + ex.Message + "\n" + ex.StackTrace);
                MessageBox.Show("显示详情失败: " + ex.Message);
            }
        }

        /// <summary>
        /// 验证比赛数据
        /// </summary>
        private bool ValidateMatchData(MatchInfo matchInfo)
        {
            if (matchInfo?.AllParticipants == null || matchInfo.AllParticipants.Count == 0)
            {
                MessageBox.Show("比赛数据不完整，无法显示详情");
                return false;
            }
            return true;
        }

        /// <summary>
        /// 创建详情窗体
        /// </summary>
        private Form CreateDetailForm(MatchInfo matchInfo)
        {
            string championName = matchInfo.ChampionName ?? "未知英雄";
            string gameTime = matchInfo.GameTime ?? "未知时间";

            return new Form
            {
                Text = $"比赛详情 - {championName} - {gameTime}",
                Size = new Size(Math.Min(_form.LogicalToDeviceUnits(1260), Screen.FromControl(_form).WorkingArea.Width),
                    Math.Min(_form.LogicalToDeviceUnits(870),Screen.FromControl(_form).WorkingArea.Height)),
                StartPosition = FormStartPosition.CenterParent,
                BackColor = Color.White,
                MinimizeBox = false,
                MaximizeBox = true,
                ShowIcon = true,
                ShowInTaskbar = true
            };
        }

        /// <summary>
        /// 初始化详情窗体
        /// </summary>
        private void InitializeDetailForm(Form detailForm, MatchInfo matchInfo)
        {
            _toolTip = new ToolTip
            {
                AutoPopDelay = 30000,
                InitialDelay = 100,
                ReshowDelay = 50,
                ShowAlways = true,
                UseAnimation = true,
                UseFading = true
            };

            var theme = new MatchStyle(_form.NightMode);
            var layoutManager = new DetailedViewLayoutManager(_toolTip, _form.NightMode);
            detailForm.BackColor = theme.Canvas;
            var panel = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                BackColor = theme.Canvas
            };
            var header = new Label
            {
                Dock = DockStyle.Top,
                Height = _form.LogicalToDeviceUnits(50),
                Text = $"   {matchInfo.ChampionName}    /    {matchInfo.Mode}       {matchInfo.ResultText}     ·     {matchInfo.DurationText}      {matchInfo.GameTime}",
                TextAlign = ContentAlignment.MiddleLeft,
                BackColor = theme.Card,
                ForeColor = theme.Heading,
                Font = new Font("Microsoft YaHei UI", 11, FontStyle.Bold)
            };
            detailForm.Controls.Add(panel);
            detailForm.Controls.Add(header);
            detailForm.Shown += async (_,_) =>
            {
                try { await CreateDetailedPlayerViews(panel, matchInfo, layoutManager); }
                catch (Exception ex)
                {
                    Debug.WriteLine(ex);
                    if (!detailForm.IsDisposed) header.Text = "   部分详情暂不可用，请稍后重试";
                }
            };
            detailForm.FormClosed += (s, e) => CleanupDetailForm(detailForm);
        }

        /// <summary>
        /// 清理详情窗体资源
        /// </summary>
        private void CleanupDetailForm(Form detailForm)
        {
            try
            {
                _toolTip?.RemoveAll();
                _toolTip?.Dispose();
                DisposeImagesInControls(detailForm.Controls);
            }
            catch (Exception ex)
            {
                Debug.WriteLine("释放资源时出错: " + ex.Message);
            }
        }
        #endregion

        #region 玩家视图创建
        /// <summary>
        /// 创建详细玩家视图
        /// </summary>
        private async Task CreateDetailedPlayerViews(Panel panel, MatchInfo matchInfo, DetailedViewLayoutManager layout)
        {
            if (matchInfo.AllParticipants == null) return;
            var theme = new MatchStyle(_form.NightMode);
            int Px(int x) => panel.LogicalToDeviceUnits(x);
            foreach (int teamId in new[] { 100, 200 })
            {
                var members = matchInfo.AllParticipants.Where(p => p?["teamId"]?.Value<int>() == teamId).ToList();
                int Stat(string key) => members.Sum(p => p.Value<int?>(key) ?? 0);
                var title = new Label
                {
                    Text = $"{(teamId == 100 ? "蓝色方" : "红色方")}      {Stat("kills")} / {Stat("deaths")} / {Stat("assists")}      经济  {Stat("goldEarned"):N0}",
                    Margin = new Padding(Px(14),Px(8),0,0),
                    Size = new Size(Px(520), Px(33)),
                    TextAlign = ContentAlignment.MiddleLeft,
                    ForeColor = teamId == 100 ? (theme.Night ? Color.LightSkyBlue : Color.SteelBlue) : theme.Loss,
                    Font = new Font("Microsoft YaHei UI", 10, FontStyle.Bold)
                };
                panel.Controls.Add(title);
                foreach (var member in members)
                {
                    var row = await layout.CreateDetailedPlayerPanel(member, matchInfo, 0, 0, teamId);
                    if (panel.IsDisposed) { row.Dispose(); return; }
                    int width = Math.Max(900, panel.Width - Px(26) - SystemInformation.VerticalScrollBarWidth);
                    float factor = width / 1200f;
                    foreach (Control c in row.Controls)
                    {
                        c.SetBounds((int)(c.Left*factor),(int)(c.Top*factor),(int)(c.Width*factor),(int)(c.Height*factor));
                        if (c is Label)
                            c.Font = new Font("Microsoft YaHei UI",Math.Max(10,c.Font.Size*factor),c.Font.Style,GraphicsUnit.Pixel);
                    }
                    row.Size = new(width,(int)(factor*82));
                    row.Margin = new Padding(Px(12),0,0,Px(6));
                    panel.Controls.Add(row);
                }
            }
        }
        #endregion

        #region 回放功能
        /// <summary>
        /// 处理回放点击事件
        /// </summary>
        public async Task HandleReplayClick(MatchInfo matchInfo, MatchListPanel matchPanel)
        {
            try
            {
                if (!IsReplaySupported(matchInfo.QueueId))
                {
                    // 仅此一种必要提示可保留，也可改成静默 return
                    MessageBox.Show("该模式不支持查看回放！", "提示", MessageBoxButtons.OK, MessageBoxIcon.Question);
                    return;
                }

                if (!matchInfo.IsReplayDownloaded)
                {
                    await DownloadAndPlayReplay(matchInfo, matchPanel);
                }
                else
                {
                    await PlayExistingReplay(matchInfo);
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[回放] 处理异常: {ex}");
                // 不再弹错误框，避免多余提示
            }
        }

        /// <summary>
        /// 下载并播放回放（只弹一次确认框）
        /// </summary>
        private async Task DownloadAndPlayReplay(MatchInfo matchInfo, MatchListPanel matchPanel)
        {
            // ========== 唯一弹窗 ==========
            var result = MessageBox.Show(
                "确定下载并观看这场回放吗？\n\n" +
                $"比赛ID：{matchInfo.GameId}\n" +
                $"模式：{matchInfo.Mode}\n\n" +
                "注意：确定后会立即下载并播放，且只有当前版本的比赛可以下载，版本更新后旧回放会失效。",
                "查看回放",
                MessageBoxButtons.OKCancel,
                MessageBoxIcon.Question);

            if (result != DialogResult.OK)
                return;

            Debug.WriteLine($"[回放] 确认下载 GameId={matchInfo.GameId}");
            Debug.WriteLine($"[回放] _statusBar is null? {_form._statusBar == null}");

            Cursor? previousCursor = Cursor.Current;
            try
            {
                Cursor.Current = Cursors.WaitCursor;

                // 开始下载 —— 不自动清空，等结果再改
                _form._statusBar?.TipReplayDownloading();

                var downloadResult = await Globals.lcuClient.DownloadReplayAsync(matchInfo.GameId);

                switch (downloadResult)
                {
                    case ReplayDownloadResult.Success:
                    case ReplayDownloadResult.AlreadyExists:
                        matchInfo.IsReplayDownloaded = true;
                        matchPanel.Invalidate();

                        // 下载成功
                        _form._statusBar?.TipReplayDone();
                        // 下载成功直接进回放，不再弹成功提示
                        await Globals.lcuClient.PlayReplayAsync(matchInfo.GameId);
                        break;

                    case ReplayDownloadResult.Incompatible:
                        matchInfo.IsReplayExpired = true;
                        matchPanel.SetReplayStatus(matchInfo, "回放已过期");

                        // 下载失败
                        _form._statusBar?.ShowTip("回放已过期/版本不兼容");
                        Debug.WriteLine($"[回放] GameId {matchInfo.GameId} 版本不兼容，回放已过期");
                        break;

                    case ReplayDownloadResult.Timeout:
                        _form._statusBar?.ShowTip("下载超时");
                        break;
                    case ReplayDownloadResult.Failed:
                    case ReplayDownloadResult.RequestError:
                    default:
                        Debug.WriteLine($"[回放] GameId {matchInfo.GameId} 下载失败: {downloadResult}");
                        // 可选：UpdateReplayButtonStatus(matchPanel, matchInfo, "下载失败");
                        _form._statusBar?.ShowTip("下载失败");
                        break;
                }
            }
            finally
            {
                Cursor.Current = previousCursor;
            }
        }

        /// <summary>
        /// 播放已存在的回放（无弹窗）
        /// </summary>
        private async Task PlayExistingReplay(MatchInfo matchInfo)
        {
            Cursor? previousCursor = Cursor.Current;
            try
            {
                Cursor.Current = Cursors.WaitCursor;

                // 开始进入回放
                _form._statusBar?.ShowTip("正在打开回放...", 0);
                await Globals.lcuClient.PlayReplayAsync(matchInfo.GameId);
                _form._statusBar?.ShowTip("回放已打开");   // 或 ClearTip()
            }
            finally
            {
                Cursor.Current = previousCursor;
            }
        }

        private bool IsReplaySupported(string queueTag)
        {
            return !string.IsNullOrEmpty(queueTag);
        }
        #endregion

        #region 工具方法
        /// <summary>
        /// 释放控件中的图片资源
        /// </summary>
        private void DisposeImagesInControls(Control.ControlCollection controls)
        {
            foreach (Control control in controls)
            {
                if (control is PictureBox pictureBox && pictureBox.Image != null)
                {
                    try
                    {
                        pictureBox.Image.Dispose();
                        pictureBox.Image = null;
                    }
                    catch (Exception ex)
                    {
                        Debug.WriteLine("释放图片资源失败: " + ex.Message);
                    }
                }
                if (control.HasChildren)
                {
                    DisposeImagesInControls(control.Controls);
                }
            }
        }

        /// <summary>
        /// 检查是否支持显示详细对局信息
        /// 只允许标准 5v5（固定10人）的峡谷/大乱斗系模式
        /// </summary>
        public bool IsSummonersRiftOrAram(string queueTag)
        {
            if (string.IsNullOrEmpty(queueTag)) return false;

            string[] allowed = new[]
            {
                // 排位
                "q_420", "q_440",

                // 匹配
                "q_400", "q_430",

                // 大乱斗 & 无限
                "q_450", "q_900", "q_1900",

                // 快速模式
                "q_480",

                // 海克斯乱斗
                "q_2400", "q_2450", "q_3270",

                // 人机（完整）
                "q_830", "q_840", "q_850",
                "q_870", "q_880", "q_890",

                // 末日人机（已确认是5v5峡谷）
                "q_950", "q_960",

                // 其他标准5v5
                "q_1020",  // 克隆大作战
                "q_1300",  // 极限闪击
                "q_1400",  // 终极魔典

                // 经典 / 训练
                "q_4310", "q_4320",
                "q_3140", "q_3100"
            };

            return allowed.Contains(queueTag);
        }
        #endregion
    }
}
