using League.Insights;

namespace League.Controls;

// Keep each line independent so a long personal note never pushes the hero out of view.
internal sealed class PlayerBadge : Label
{
    protected override void OnPaint(PaintEventArgs e)
    {
        var lines = Text.Split('\n', 2);
        int h = lines.Length == 2 ? Height / 2 : Height;
        Studio.Write(e.Graphics, lines[0], Font, new Rectangle(2, 0, Width - 4, h), ForeColor);
        if (lines.Length == 2)
            Studio.Write(e.Graphics, lines[1], Font, new Rectangle(2, h, Width - 4, Height - h),
                Studio.Ink(BackColor.GetBrightness() < .5f));
    }
}

public partial class PlayerCardControl
{
    private bool dark;
    private Color partyColor;
    private int D(int n) => LogicalToDeviceUnits(n);
    private void PrepareCard()
    {
        Name = "ThemeOwned";
        DoubleBuffered = true;
        lblPlayerName.AutoSize = false;
        lblPlayerName.AutoEllipsis = true;
        lblPlayerName.LinkBehavior = LinkBehavior.HoverUnderline;
        lblPlayerName.Font = new Font(Font.FontFamily,9.5f,FontStyle.Bold);
        lblPrivacyStatus.AutoSize = false;
        lblPrivacyStatus.AutoEllipsis = true;
        lblPrivacyStatus.TextAlign = ContentAlignment.MiddleRight;
        label1.Text = "熟练";
        foreach (var label in new[]{lblSoloRank,lblFlexRank})
        {
            label.AutoSize = false;
            label.AutoEllipsis = true;
        }
        listViewGames.OwnerDraw = true;
        listViewGames.HeaderStyle = ColumnHeaderStyle.None;
        listViewGames.ShowItemToolTips = true;
        listViewGames.DrawSubItem += DrawResult;
        listViewGames.SizeChanged += (_,_) => FitColumns();
        Resize += (_,_) => ArrangeCard();
        DpiChangedAfterParent += (_,_) => ArrangeCard();
        Disposed += (_,_) =>
        {
            ownedAvatar?.Dispose();
            _masteryToolTip.Dispose();
            _nameToolTip.Dispose();
            lblPlayerName.Font.Dispose();
            lblSummonerLevel.Font.Dispose();
        };
        ArrangeCard();
    }

    private void FitColumns()
    {
        int width = listViewGames.ClientSize.Width;
        if (width < D(115)) return;
        int first = D(24), date = D(44);
        int kda = Math.Min(D(72), (width-first-date)*55/100);
        var sizes = new []{first, width-first-date-kda-2,kda,date};
        for(int i=0;i<4;i++)
            if(listViewGames.Columns[i].Width != sizes[i]) listViewGames.Columns[i].Width = sizes[i];
    }

    internal void ArrangeCard()
    {
        if (IsDisposed || Width < D(110)) return;
        int pad = D(8), left = D(53), ranks = (Width-left-pad)/2;
        pnlAvatar.SetBounds(pad,D(10),D(38),D(38));
        lblSummonerLevel.SetBounds(0,D(25),D(38),D(13));
        lblPlayerName.SetBounds(left,D(7),Math.Max(1,Width-left-D(43)),D(21));
        lblPrivacyStatus.SetBounds(Width-D(42),D(7),D(35),D(21));
        lblSoloRank.SetBounds(left,D(29),ranks,D(19));
        lblFlexRank.SetBounds(left+ranks,D(29),ranks,D(19));
        label1.Location = new Point(pad,D(55));
        flpMastery.SetBounds(D(43),D(54),Width-D(48),D(24));
        int badgeHeight = Badge?.Text.Contains('\n') == true ? D(42) : D(25);
        Badge?.SetBounds(pad,D(80),Width-2*pad,badgeHeight);
        listViewGames.SetBounds(pad,D(85)+badgeHeight,Width-2*pad,Math.Max(0,Height-D(91)-badgeHeight));
        FitColumns();
    }

    internal void NameTint(Color color)
    {
        partyColor = color;
        var tone = color == Color.Red ? (dark ? Color.LightSalmon : Color.Firebrick) :
            color == Color.Blue ? (dark ? Color.LightSkyBlue : Color.RoyalBlue) :
            dark ? Color.FromArgb(242,223,177) : Studio.Ink(false);
        lblPlayerName.LinkColor = lblPlayerName.VisitedLinkColor = lblPlayerName.ActiveLinkColor = tone;
    }
    internal void ApplyCardTheme(bool night)
    {
        dark = night;
        BackColor = listViewGames.BackColor = Studio.Sheet(night);
        pnlAvatar.BackColor = Studio.Background(night);
        lblSoloRank.ForeColor = lblFlexRank.ForeColor = Studio.Ink(night);
        label1.ForeColor = lblPrivacyStatus.ForeColor = Studio.Muted(night);
        NameTint(partyColor);
        if (Parent is BorderPanel panel)
        {
            panel.BorderColor = Studio.Line(dark);
            panel.BackColor = Studio.Sheet(dark);
            panel.Invalidate();
        }
        listViewGames.Invalidate();
        Invalidate();
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var line = new Pen(Ally ? Color.FromArgb(77,174,181) : Color.FromArgb(196,101,88), D(2));
        e.Graphics.DrawLine(line,0,1,Width,1);
    }

    private void DrawResult(object? sender, DrawListViewSubItemEventArgs e)
    {
        if (e.Item == null || e.SubItem == null) return;
        var g = e.Graphics;
        var r = e.Bounds;
        bool win = e.Item.ForeColor == Color.Green;
        Color tint = win ? (dark ? Color.FromArgb(105,212,201) : Color.Teal)
            : (dark ? Color.FromArgb(239,152,139) : Color.Firebrick);
        using var bg = new SolidBrush(e.Item.Selected ? Studio.Tint(dark) : BackColor);
        g.FillRectangle(bg,r);
        if (e.ColumnIndex == 0)
        {
            using var bar = new SolidBrush(tint);
            g.FillRectangle(bar,r.X,r.Y+2,D(2),Math.Max(1,r.Height-4));
            int side = Math.Min(D(18),r.Height-2);
            var imageList = listViewGames.SmallImageList;
            int index = imageList?.Images.IndexOfKey(e.Item.ImageKey) ?? -1;
            if (index >= 0 && side > 0) imageList!.Draw(g,r.X+D(4),r.Y+(r.Height-side)/2,side,side,index);
            return;
        }
        string text = e.SubItem.Text;
        if (e.ColumnIndex == 3 && text.Length == 10) text = text[5..];
        Studio.Write(g,text,Font,r,e.ColumnIndex == 1 ? tint :
            e.ColumnIndex == 3 ? Studio.Muted(dark) : Studio.Ink(dark));
    }
}
