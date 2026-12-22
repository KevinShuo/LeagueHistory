using System.Drawing.Drawing2D;
namespace League.Insights;

internal sealed class YearBook : Control
{
    private List<Game> games = [];
    private string[] labels = [];
    private int year;
    private int page;
    public YearBook()
    {
        ResizeRedraw = DoubleBuffered = true;
        Dock = DockStyle.Fill;
    }

    public void ShowYear(int selectedYear, List<Game> list, string partners, string rank, int reportPage = 0)
    {
        year = selectedYear;
        page = reportPage;
        games = list;
        labels = [Career.Heroes(list).FirstOrDefault()?.ToString() ?? "—", partners, rank];
        AccessibleName = year + " 年度总结 " + string.Join(" ",labels);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (labels.Length == 0) return;
        var g = e.Graphics;
        int D(int x) => LogicalToDeviceUnits(x);
        if (Width < D(340) || Height < D(120)) return;
        bool dark = BackColor.GetBrightness() < .5;
        Color sheet = Studio.Sheet(dark), gold = Studio.Accent(dark);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = Rectangle.Inflate(ClientRectangle,-1,-1);
        using var banner = new LinearGradientBrush(r,sheet,dark ? Color.FromArgb(39,35,29) : Color.FromArgb(248,241,220),20);
        g.FillRectangle(banner,r);
        using var line = new Pen(Color.FromArgb(106,gold));
        using var pen = new Pen(gold, D(1));
        g.DrawRectangle(line,r);
        using var title = new Font("Microsoft YaHei UI",16,FontStyle.Bold);
        using var bold = new Font(Font.FontFamily,10,FontStyle.Bold);
        int margin = D(25);
        int span = Width-2*margin;
        int center = Width-margin-D(42);
        int y = D(53);
        g.DrawEllipse(line,center-D(33),y-D(33),D(66),D(66));
        for (int k=0;k<3;k++)
        {
            int d = D(43-k*10);
            g.DrawPolygon(k == 1 ? pen : line,new Point[]{new(center-d,y),new(center,y-d),new(center+d,y),new(center,y+d)});
        }
        var subtitle = page switch { 1 => "年度英雄", 2 => "年度高光", _ => "年度战报" };
        Studio.Write(g,$"{year}   {subtitle}",title,new(margin,D(16),span-D(94),D(34)),gold);
        var range = games.Count > 0 ? $"{games.Last().At:MM 月 dd 日} — {games[0].At:MM 月 dd 日}     共 {games.Count} 场    ·    胜率 {games.Average(x => x.Win ? 1d : 0):P0}    ·    游戏 {games.Sum(x => (long)x.Seconds)/3600d:F1} 小时"
            : "没有该年度的对局记录，可在上方选择其他年份。";
        Studio.Write(g,range,Font,new(margin,D(54),span-D(86),D(25)),Studio.Muted(dark));
        if(games.Count == 0) return;
        if (page != 0)
        {
            var rows = page == 1
                ? Career.Heroes(games).Take(5).Select(h => (h.Name, $"{h.Games.Length} 场    胜率 {h.Games.Average(x => x.Win ? 1d : 0):P0}",
                    $"场均 KDA  {h.Games.Average(x => x.Kda):F2}"))
                : Career.Records(games).Take(5).Select(record => (record.Name, record.Value, $"{record.Match.At:MM.dd}   {record.Match.Hero}"));
            int top = D(109), rowHeight = Math.Clamp((Height - top - D(12)) / 5, D(26), D(57));
            foreach (var (name, value, extra) in rows)
            {
                g.DrawLine(line, margin, top, Width - margin, top);
                Studio.Write(g, name, bold, new(margin, top, span/3-D(8),rowHeight), gold);
                Studio.Write(g, value, Font, new(margin + span/3, top, span/3-D(8),rowHeight), Studio.Ink(dark));
                Studio.Write(g, extra, Font, new(margin + span*2/3, top, span/3,rowHeight), Studio.Muted(dark));
                top += rowHeight;
            }
            return;
        }
        int bottom = Height-D(92);
        string[] names = ["常用英雄","最佳双排 · 至少 5 场","最高段位快照"];
        if (bottom < D(116)) bottom = D(92);
        g.DrawLine(line,margin,bottom,Width-margin,bottom);
        for(int i=0;i<3;i++)
        {
            int left = margin+i*span/3;
            Studio.Write(g,names[i],Font,new(left,bottom+D(13),span/3-D(10),D(20)),Studio.Muted(dark));
            Studio.Write(g,labels[i],bold,new(left,bottom+D(38),span/3-D(10),D(26)),Studio.Ink(dark));
        }
        if(bottom < D(180)) return;
        var counts = Enumerable.Range(1,12).Select(m => games.Count(x => x.At.Month == m)).ToArray();
        int baseline = bottom-D(38);
        using var fill = new SolidBrush(Color.FromArgb(205,gold));
        for(int i=0;i<12;i++)
        {
            int left = margin+i*span/12;
            int h = (baseline-D(114))*counts[i]/Math.Max(1,counts.Max());
            int w = span/12;
            int width = w/2;
            if(h>0)
            {
                g.FillRectangle(fill,left+w/4,baseline-h,width,h);
                TextRenderer.DrawText(g,counts[i].ToString(),Font,new Rectangle(left,baseline-h-D(23),w,D(21)),gold,TextFormatFlags.HorizontalCenter);
            }
            TextRenderer.DrawText(g,$"{i+1} 月",Font,new Rectangle(left,baseline+D(6),w,D(21)),Studio.Muted(dark),TextFormatFlags.HorizontalCenter);
        }
    }
}
