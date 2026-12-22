using System.Drawing.Drawing2D;
using League.Controls;

namespace League.Insights;

internal sealed class DraftRadar : Control
{
    private readonly Color ours = Color.FromArgb(117,216,204), theirs = Color.FromArgb(244,159,133);
    private DraftPlan? plan;
    private int U(int px) => LogicalToDeviceUnits(px);
    internal DraftRadar()
    {
        Name = "radar";
        BackColor = Studio.Sheet(true);
        DoubleBuffered = ResizeRedraw = true;
    }

    internal void Display(DraftPlan next)
    {
        plan = next;
        AccessibleName = "阵容雷达。按已亮英雄的能力标签统计，未识别待确认。" +
            string.Join("。", DraftCoverage.Types.Select(k => $"{k} 我方 {next.OurCoverage.Counts[k]} 对方 {next.TheirCoverage.Counts[k]}"));
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (plan is not { } draft) return;
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var keys = DraftCoverage.Types;
        using var bold = new Font(Font,FontStyle.Bold);
        var muted = Studio.Muted(true);
        void Label(string text, int x, int y, int w, Color color, Font? font = null) =>
            TextRenderer.DrawText(g,text,font ?? Font,new Rectangle(x,y,w,U(24)),color,
                TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix|TextFormatFlags.EndEllipsis);
        Label("双方阵容    ·    已识别人数",0,U(6),Width,ThemeDrawing.Gold,bold);
        Label($"我方   {draft.OurCoverage.Known}/{draft.Allies.Length}",0,U(35),Width/2,ours,bold);
        Label($"对方   {draft.TheirCoverage.Known}/{draft.Enemies.Length}",Width/2,U(35),Width/2,theirs,bold);
        int cx = Width/2, cy = Height/2+U(4);
        float radius = Math.Min(cx-U(62),cy-U(110));
        if (radius <= U(20)) return;
        PointF Axis(int i, float length)
        {
            double angle = i*Math.Tau/keys.Length-Math.PI/2;
            return new(cx+length*(float)Math.Cos(angle),cy+length*(float)Math.Sin(angle));
        }
        var axes = Enumerable.Range(0, keys.Length).ToArray();
        using var edge = new Pen(Studio.Line(true),U(1));
        for (int level = 1; level <= 5; level++)
            g.DrawPolygon(edge,axes.Select(i => Axis(i,radius*level/5)).ToArray());
        foreach (int i in axes)
        {
            g.DrawLine(edge,new PointF(cx,cy),Axis(i,radius));
            var p = Axis(i,radius+U(30));
            int x = (int)p.X-U(38), y = (int)p.Y-U(20);
            Label(keys[i],x,y,U(76),Studio.Ink(true),bold);
            void Count(DraftCoverage team, Color color, int offset) =>
                Label(team.Counts[keys[i]] is > 0 and var n ? n.ToString() : "–", x + U(offset), y+U(18), U(26), color);
            Count(draft.OurCoverage,ours,12);
            Count(draft.TheirCoverage,theirs,38);
        }
        void Shape(DraftCoverage side, Color color, bool dashed)
        {
            if (side.Known == 0) return;
            var points = axes.Select(i => Axis(i,radius*Math.Min(5,side.Counts[keys[i]])/5)).ToArray();
            using var brush = new SolidBrush(Color.FromArgb(50,color));
            using var pen = new Pen(color,U(2)) { DashStyle = dashed ? DashStyle.Dash : DashStyle.Solid };
            g.FillPolygon(brush,points);
            g.DrawPolygon(pen,points);
            foreach (var point in points.Where(p => p.X != cx || p.Y != cy))
                g.DrawEllipse(pen,point.X-U(2),point.Y-U(2),U(4),U(4));
        }
        Shape(draft.OurCoverage,ours,false);
        Shape(draft.TheirCoverage,theirs,true);
        Label("每圈代表 1 名英雄，同一英雄可有多项能力。",0,Height-U(64),Width,muted);
        Label("横线表示待确认，阵容未齐时仅供参考。",0,Height-U(39),Width,muted);
    }
}
