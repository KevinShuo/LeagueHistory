using League.Insights;

namespace League.Controls;

// Keep each line independent so a long personal note never pushes the hero out of view.
internal sealed class PlayerBadge : Label
{
    private string score = "", summary = "", extra = "";
    internal void SetReport(Report report,Note? note,int meetings)
    {
        score = report.Score;
        summary = report.Brief;
        string alert = $"{SocialLab.Reminder(note,meetings)}{note?.Mark} {(meetings > 0 ? $"遇{meetings}次" : "")}".Trim();
        extra = string.Join("   ",new[] { alert,report.Hero.Split(" · ")[0],report.Highlights }.Where(s => s.Length>0));
        AccessibleName = Text.Replace('\n',' ');
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (score.Length==0) { base.OnPaint(e); return; }
        int D(int n) => LogicalToDeviceUnits(n);
        int left=D(42), h=extra.Length==0 ? Height : Height/2;
        using var large=new Font("Segoe UI",14,FontStyle.Bold);
        using var line=new Pen(Color.FromArgb(94,ForeColor));
        TextRenderer.DrawText(e.Graphics,score,large,new Rectangle(0,0,left,Height),ForeColor,
            TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPadding);
        e.Graphics.DrawLine(line,left,D(8),left,Height-D(8));
        left+=D(6);
        Studio.Write(e.Graphics,summary,Font,new Rectangle(left,0,Width-left-D(3),h),
            Studio.Ink(BackColor.GetBrightness()<.5f));
        if (extra.Length>0)
            Studio.Write(e.Graphics,extra,Font,new Rectangle(left,h,Width-left-D(3),Height-h),ForeColor);
    }
}

public partial class PlayerCardControl
{
    private bool dark;
    private Color partyColor;
    private readonly Label heroLine = new() { AutoEllipsis=true,TextAlign=ContentAlignment.MiddleLeft };
    private readonly Label single = new() { Text="单",TextAlign=ContentAlignment.MiddleCenter };
    private readonly Label flex = new() { Text="灵",TextAlign=ContentAlignment.MiddleCenter };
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
        Controls.AddRange([heroLine,single,flex]);
        single.AccessibleName="单双排段位";
        flex.AccessibleName="灵活组排段位";
        label1.Text = "熟练";
        picHero.Paint += (_,e) =>
        {
            if (picHero.Image!=null) return;
            Studio.Box(e.Graphics,picHero.ClientRectangle,Studio.Tint(dark),Studio.Line(dark),D(4));
            TextRenderer.DrawText(e.Graphics,Ally ? "我方" : "对方",Font,picHero.ClientRectangle,
                Studio.Accent(dark),TextFormatFlags.VerticalCenter|TextFormatFlags.HorizontalCenter);
        };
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
        int first = D(24), date = width < D(165) ? 0 : D(44);
        int kda = Math.Min(D(72), (width-first-date)*55/100);
        var sizes = new []{first, width-first-date-kda-2,kda,date};
        for(int i=0;i<4;i++)
            if(listViewGames.Columns[i].Width != sizes[i]) listViewGames.Columns[i].Width = sizes[i];
    }

    internal void ArrangeCard()
    {
        if (IsDisposed || Width < D(110)) return;
        int pad = D(8), left = D(53), ranks = (Width-2*pad)/2;
        var player = InsightInfo?.Player;
        var hero = FormMain.Globals.resLoading.GetChampionById(CurrentChampionId)?.Name;
        if (string.IsNullOrWhiteSpace(hero) && player?.ChampionId == CurrentChampionId) hero=player.ChampionName;
        if (CurrentChampionId<=0 || string.IsNullOrWhiteSpace(hero) || hero=="Unknown")
            hero = CurrentChampionId<=0 ? "英雄待选" : "英雄资料未知";
        string lane=string.IsNullOrWhiteSpace(Lane) || Lane=="未知" ? "分路待确认" : Lane;
        heroLine.Text=$"{lane}  ·  {hero}";
        AccessibleName=$"{(Ally ? "我方" : "对方")} {player?.GameName} {lane} {hero}";
        pnlAvatar.SetBounds(pad,D(8),D(38),D(38));
        lblSummonerLevel.SetBounds(0,D(25),D(38),D(13));
        lblPlayerName.SetBounds(left,D(7),Math.Max(1,Width-left-D(43)),D(21));
        lblPrivacyStatus.SetBounds(Width-D(42),D(7),D(35),D(21));
        heroLine.SetBounds(left,D(27),Width-left-pad,D(20));
        single.SetBounds(pad,D(51),D(18),D(19));
        flex.SetBounds(pad+ranks,D(51),D(18),D(19));
        lblSoloRank.SetBounds(pad+D(21),D(51),ranks-D(22),D(19));
        lblFlexRank.SetBounds(pad+ranks+D(21),D(51),ranks-D(22),D(19));
        bool icons=flpMastery.Controls.Count>0;
        bool mastery=icons || Width>=D(206) && Height>=D(252);
        label1.Text=icons ? "熟练" : "熟练度暂无数据";
        label1.Visible=mastery;
        flpMastery.Visible=icons;
        int badgeHeight = D(45);
        Badge?.SetBounds(pad,D(76),Width-2*pad,badgeHeight);
        var next = D(80)+badgeHeight;
        label1.Location = new Point(pad,next+D(1));
        flpMastery.SetBounds(D(43),next,Width-D(48),D(23));
        if (mastery) next+=D(25);
        listViewGames.SetBounds(pad,next,Width-2*pad,Math.Max(0,Height-next-D(6)));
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
        heroLine.ForeColor = Ally ? (night ? Color.Turquoise : Color.Teal) : night ? Color.LightSalmon : Color.Firebrick;
        single.BackColor = flex.BackColor = Studio.Background(night);
        single.ForeColor = flex.ForeColor = Studio.Muted(night);
        if (Badge != null)
        {
            Badge.BackColor = Studio.Tint(night);
            Badge.ForeColor = Studio.Accent(night);
        }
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
        picHero.Invalidate();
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
            else TextRenderer.DrawText(g,win?"胜":"负",Font,r,tint,TextFormatFlags.HorizontalCenter|
                TextFormatFlags.VerticalCenter|TextFormatFlags.NoPadding);
            return;
        }
        string text = e.SubItem.Text;
        if (e.ColumnIndex == 3 && text.Length == 10) text = text[5..];
        Studio.Write(g,text,Font,r,e.ColumnIndex == 1 ? tint :
            e.ColumnIndex == 3 ? Studio.Muted(dark) : Studio.Ink(dark));
    }
}
