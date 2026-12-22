using League.Controls;
using System.Drawing.Drawing2D;
using static League.FormMain;

namespace League.Controls
{
    public class ClosableTabControl : TabControl
    {
        // 新增字段：记录“不可关闭的Tab”
        public TabPage? ProtectedTab { get; private set; }

        private const int CloseButtonSize = 12;
        private const int CloseButtonMargin = 5;

        private Dictionary<int, Rectangle> _closeButtonBounds = new Dictionary<int, Rectangle>();
        public ClosableTabControl()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            DrawMode = TabDrawMode.OwnerDrawFixed;
            SizeMode = TabSizeMode.Normal;
            Appearance = TabAppearance.Normal;

            DrawMode = TabDrawMode.OwnerDrawFixed;
            SizeMode = TabSizeMode.Normal;
            Padding = new Point(LogicalToDeviceUnits(32), LogicalToDeviceUnits(6)); // 标签标题内边距，避免文字与叉重叠

            // 立即触发重绘
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);

            for (int i = 0; i < TabCount; i++)
            {
                if (_closeButtonBounds.TryGetValue(i, out var rect) && rect.Contains(e.Location))
                {
                    var page = TabPages[i];
                    string? pagePuuid = page.Tag as string;

                    if (pagePuuid != null &&
                        string.Equals(pagePuuid, Globals.CurrentPuuid, StringComparison.OrdinalIgnoreCase))
                    {
                        MessageBox.Show("此选项卡为自己数据，不能关闭", "提示", MessageBoxButtons.OK, MessageBoxIcon.Asterisk);
                    }
                    else
                    {
                        // 查找父级控件中的 MatchTabContent
                        var parent = this.Parent;
                        while (parent != null && !(parent is MatchTabContent))
                        {
                            parent = parent.Parent;
                        }

                        if (parent is MatchTabContent matchTabContent)
                        {
                            // 调用公开的关闭方法
                            matchTabContent.CloseTab(page);
                        }
                        else
                        {
                            // 回退方案：直接移除
                            TabPages.Remove(page);
                            page.Dispose();
                        }
                    }
                    break;
                }
            }
        }

        // 最后防线：不允许 Tab 完全清空（至少留一个）
        protected override void OnControlRemoved(ControlEventArgs e)
        {
            base.OnControlRemoved(e);

            if (TabCount == 0)
            {
                MessageBox.Show("必须至少保留自己的数据页", "提示", MessageBoxButtons.OK, MessageBoxIcon.Asterisk);
                // 如果你能拿到自己 Tab 的引用，可以在这里加回去：
                // 但因为没有引用，这里只能提示，实际不加回
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            var p = new MatchStyle(this);
            g.Clear(p.Canvas);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            _closeButtonBounds.Clear();
            int Px(int x) => LogicalToDeviceUnits(x);
            for (int i = 0; i < TabCount; i++)
            {
                var tab = GetTabRect(i);
                bool selected = i == SelectedIndex;
                tab.Inflate(-Px(2), -Px(1));
                if (selected)
                {
                    ThemeDrawing.Box(g, tab, p.Card, Px(4), p.Edge);
                    ThemeDrawing.Box(g, new(tab.Left+Px(9),tab.Bottom-Px(2),tab.Width-Px(18),Px(2)),p.Gold,1);
                }
                bool mine = TabPages[i].Tag is string id && id == Globals.CurrentPuuid;
                int size = Px(16);
                var area = new Rectangle(tab.Right - size - Px(7), tab.Y + (tab.Height-size)/2, size, size);
                var title = new Rectangle(tab.Left+Px(11),tab.Top,tab.Width-Px(mine ? 21 : 37),tab.Height);
                MatchStyle.Text(g,TabPages[i].Text,title,selected?p.Heading:p.Hint,Px(13),selected);
                if (mine) continue;
                _closeButtonBounds[i] = area;
                area.Inflate(-Px(4),-Px(4));
                using var pen = new Pen(p.Hint, 1.25f*DeviceDpi/96f);
                g.DrawLine(pen, area.Left, area.Top, area.Right, area.Bottom);
                g.DrawLine(pen, area.Right, area.Top, area.Left, area.Bottom);
            }
        }

        protected override void OnDrawItem(DrawItemEventArgs e) { }

        private Rectangle GetCloseButtonRect(Rectangle tabRect)
        {
            return new Rectangle(
                tabRect.Right - CloseButtonSize - CloseButtonMargin,
                tabRect.Top + (tabRect.Height - CloseButtonSize) / 2,
                CloseButtonSize,
                CloseButtonSize);
        }
    }
}
