using System.Diagnostics;
using System.Text.RegularExpressions;
using League.Models;

namespace League.Controls
{
    public class MatchListPanel : Panel, IDisposable
    {
        private ToolTip? _tooltip;

        private string? _lastTooltip = "";

        private MatchInfo? _matchInfo;

        private Rectangle _detailsRect;

        private Rectangle _replayRect;

        private bool _disposed;

        // 存储图片引用的列表
        private List<Image> _matchImages = new List<Image>();

        [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public MatchInfo? MatchInfo
        {
            get
            {
                return _matchInfo;
            }
            set
            {
                _matchInfo = value;
                Invalidate();
            }
        }

        public event Action<MatchInfo>? DetailsClicked;

        public event Action<MatchInfo>? ReplayClicked;

        public event Action<string>? PlayerIconClicked;

        public MatchListPanel(MatchInfo match)
        {
            _matchInfo = match;
            SetStyle(ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, value: true);
            BorderStyle = BorderStyle.None;
            BackColor = ThemeDrawing.Background(true);
            DoubleBuffered = true;
            Size = new Size(950, 90);
            _tooltip = new ToolTip
            {
                InitialDelay = 100,
                ReshowDelay = 100,
                AutoPopDelay = 15000,
                ShowAlways = true
            };
        }

        // 添加图片到跟踪列表
        public void TrackImage(Image image)
        {
            if (image != null)
                _matchImages.Add(image);
        }

        // 清理所有图片资源
        public void DisposeImages()
        {
            foreach (var image in _matchImages)
            {
                try
                {
                    if (image != null)
                    {
                        // 直接尝试释放，不检查 IsDisposed
                        image.Dispose();
                    }
                }
                catch { }
            }
            _matchImages.Clear();
        }
        

        // 清理所有资源
        public void DisposeAllResources()
        {
            DisposeImages();

            // 清理控件内的图片
            var pictureBoxes = this.Controls.OfType<PictureBox>().ToList();
            foreach (var pb in pictureBoxes)
            {
                if (pb.Image != null)
                {
                    pb.Image.Dispose();
                    pb.Image = null;
                }
            }

            // 清理 MatchInfo
            if (MatchInfo != null)
            {
                MatchInfo.RawGameData = null;
                MatchInfo.AllParticipants = null;
                MatchInfo = null;
            }

            // 解绑事件
            this.DetailsClicked = null;
            this.ReplayClicked = null;
        }

        // 🔥 新增：深度清理方法
        public void DeepClean()
        {
            try
            {
                // 1. 清理图片资源
                DisposeImages();

                // 2. 清理MatchInfo中的资源
                if (_matchInfo != null)
                {
                    _matchInfo.Dispose();
                    _matchInfo = null;
                }

                // 3. 清理控件内的图片
                var pictureBoxes = this.Controls.OfType<PictureBox>().ToList();
                foreach (var pb in pictureBoxes)
                {
                    if (pb.Image != null)
                    {
                        try
                        {
                            pb.Image.Dispose();
                        }
                        catch { }
                        pb.Image = null;
                    }
                }

                // 4. 解绑事件
                this.DetailsClicked = null;
                this.ReplayClicked = null;
                this.PlayerIconClicked = null;

                // 5. 清理ToolTip
                if (_tooltip != null)
                {
                    _tooltip.Dispose();
                    _tooltip = null;
                }

                // 6. 清理子控件
                this.Controls.Clear();

                // 7. 清理引用
                _lastTooltip = null;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[MatchListPanel.DeepClean异常] {ex.Message}");
            }
        }

        // 🔥 增强 Dispose 方法
        public new void Dispose()
        {
            if (!_disposed)
            {
                _disposed = true;

                // 先深度清理
                DeepClean();

                // 清理事件
                DetailsClicked = null;
                ReplayClicked = null;
                PlayerIconClicked = null;

                // 清理基类资源
                base.Dispose();
                _tooltip?.Dispose();
                _matchInfo?.Dispose();

                GC.SuppressFinalize(this);
            }
        }


        protected override void OnPaintBackground(PaintEventArgs e)
        {
        }

        private readonly List<(Rectangle Area, string Text)> _hover = [];
        private readonly List<Tuple<Rectangle, PlayerInfo>> _players = [];
        private IEnumerable<Tuple<Rectangle, PlayerInfo>> GetPlayerIconRegions() => _players;

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var m = MatchInfo;
            if (m == null || Width < 80) return;
            var p = new MatchStyle(this);
            var g = e.Graphics;
            _hover.Clear();
            _players.Clear();
            g.Clear(p.Canvas);
            float scale = Math.Min(Width / 950f, Height / 90f);
            int U(int n) => (int)Math.Round(n * scale);
            int offset = (Width - U(950))/2;
            Rectangle R(int x,int y,int w,int h) => new(offset + U(x), U(y), U(w), U(h));
            Color result = m.ResultColor == Color.Green ? p.Win : p.Loss;
            ThemeDrawing.Box(g, ClientRectangle, p.Card, U(5), p.Edge);
            ThemeDrawing.Box(g, new(0,U(10),U(4),U(70)), result, U(2));
            void Label(string value, int x, int y, int w, Color color, int size = 12, bool bold = false)
                => MatchStyle.Text(g,value,R(x,y,w,21),color,size*scale,bold);
            void Slot(Rectangle rect, Image? image, string? tooltip, bool mark = false)
            {
                ThemeDrawing.Box(g, rect, p.Canvas, U(3), mark ? p.Gold : p.Edge);
                if (image != null && image.Width > 1)
                    g.DrawImage(image, Rectangle.Inflate(rect, -Math.Max(1,U(2)), -Math.Max(1,U(2))));
                if (!string.IsNullOrWhiteSpace(tooltip)) _hover.Add((rect,tooltip.Trim()));
            }
            Label(m.ResultText,17,10,58,result,15,true);
            Label(m.DurationText,17,35,60,p.Ink);
            Label($"#{m.Index:00}",17,58,55,p.Hint,11);
            Slot(R(77,15,60,60),m.HeroIcon,m.ChampionName,true);
            Label(m.Mode,148,8,148,p.Heading,13,true);
            Label($"{m.Kills}  /  {m.Deaths}  /  {m.Assists}",148,33,145,p.Ink,15,true);
            Label(m.GameTime,148,59,150,p.Hint,11);
            bool arena = m.Mode.Contains("海克斯") || m.QueueId == "q_2400";
            for (int i = 0; i < 2; i++)
                Slot(R(305,12+i*34,32,32),m.SummonerSpells?.ElementAtOrDefault(i),
                    m.SpellNames?.ElementAtOrDefault(i) + "\n" + StripHtmlTags(m.SpellDescriptions?.ElementAtOrDefault(i) ?? ""));
            for (int i = 0; i < 6; i++)
            {
                var item = m.Items?.ElementAtOrDefault(i);
                Slot(R(349+i*33,12,31,31),item?.Icon,item?.Name + "\n" + StripHtmlTags(item?.Description ?? ""));
                var rune = arena ? m.Augments?.ElementAtOrDefault(i) : i < 4 ?
                    m.PrimaryRunes?.ElementAtOrDefault(i) : m.SecondaryRunes?.ElementAtOrDefault(i-4);
                var title = string.IsNullOrEmpty(rune?.name) ? rune?.Name : rune.name;
                string? desc = string.IsNullOrEmpty(rune?.longDesc) ? rune?.Description : rune.longDesc;
                Slot(R(349+i*33,47,31,31),rune?.Icon,title + "\n" + StripHtmlTags(desc ?? ""),i == 0 && rune != null);
            }
            string[] labels = ["伤害","经济","参团"];
            string[] metrics = [m.DamageText,m.GoldText,m.KPPercentage];
            for(int i=0;i<3;i++)
            {
                Label(labels[i],560,11+i*23,31,p.Hint);
                Label(metrics[i],594,11+i*23,78,i==1 ? p.Gold : p.Ink,12,true);
            }
            for(int i=0;i<2;i++)
            {
                var team = i==0 ? m.RedTeam : m.BlueTeam;
                if(team==null) continue;
                for(int j=0;j<Math.Min(5,team.Count);j++)
                {
                    var player=team[j];
                    var rect=R(679+j*32,12+i*35,30,30);
                    Slot(rect,player.Avatar,player.FullName,player.IsSelf);
                    _players.Add(Tuple.Create(rect,player));
                }
            }
            _detailsRect=R(850,12,84,30);
            _replayRect=R(850,47,84,30);
            ThemeDrawing.Box(g,_detailsRect,p.Night ? Color.FromArgb(135,95,42) : p.Gold,U(4));
            ThemeDrawing.Box(g,_replayRect,p.Canvas,U(4),p.Edge);
            MatchStyle.Text(g,"对局详情",_detailsRect,Color.White,12*scale,true,TextFormatFlags.HorizontalCenter);
            var replay=m.IsReplayExpired ? "回放已过期" : m.IsReplayDownloaded ? "播放回放" : "下载回放";
            MatchStyle.Text(g,replay,_replayRect,m.IsReplayExpired ? p.Hint : p.Gold,12*scale,false,TextFormatFlags.HorizontalCenter);
            _hover.Add((_detailsRect,"查看比赛详细数据"));
            _hover.Add((_replayRect,replay));
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (MatchInfo == null) return;
            if (_replayRect.Contains(e.Location))
            {
                // 已过期则不再响应点击
                if (MatchInfo.IsReplayExpired)
                    return;

                ReplayClicked?.Invoke(MatchInfo);
            }
            else if (_detailsRect.Contains(e.Location))
            {
                DetailsClicked?.Invoke(MatchInfo);
            }
            else
            {
                if (MatchInfo == null)
                {
                    return;
                }
                foreach (Tuple<Rectangle, PlayerInfo> tuple in GetPlayerIconRegions())
                {
                    if (!tuple.Item1.Contains(e.Location) || tuple.Item2 == null)
                    {
                        continue;
                    }
                    try
                    {
                        if (tuple.Item2.IsSelf)
                        {
                            _tooltip?.Show("这是当前玩家", this, e.Location, 1500);
                        }
                        else
                        {
                            PlayerIconClicked?.Invoke(tuple.Item2.SummonerId.ToString());
                        }
                        break;
                    }
                    catch
                    {
                        break;
                    }
                }
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (MatchInfo == null)
            {
                return;
            }
            string? tooltipText = _hover.Find(r => r.Area.Contains(e.Location)).Text;
            Cursor = _detailsRect.Contains(e.Location) || (_replayRect.Contains(e.Location) && !MatchInfo.IsReplayExpired)
                || _players.Any(r => r.Item1.Contains(e.Location)) ? Cursors.Hand : Cursors.Default;
            if (tooltipText != null && tooltipText != _lastTooltip)
            {
                _tooltip?.SetToolTip(this, tooltipText);
                _lastTooltip = tooltipText;
            }
            else if (tooltipText == null)
            {
                _tooltip?.SetToolTip(this, null);
                _lastTooltip = null;
            }
        }

        public static string StripHtmlTags(string input)
        {
            if (string.IsNullOrEmpty(input))
            {
                return string.Empty;
            }
            input = input.Replace("<br>", "\n").Replace("<br/>", "\n");
            return Regex.Replace(input, "<.*?>", "").Trim();
        }

        /// <summary>
        /// 设置回放链接状态（如：回放已过期）
        /// </summary>
        public void SetReplayStatus(MatchInfo matchInfo, string status)
        {
            if (matchInfo == null) return;

            // 与当前面板绑定的是同一场时才更新
            if (_matchInfo != null && _matchInfo.GameId == matchInfo.GameId)
            {
                if (status == "回放已过期" || status == "回放已失效")
                {
                    _matchInfo.IsReplayExpired = true;
                }
                Invalidate();
            }
        }
    }
}
