using System.Drawing.Drawing2D;

namespace League.Insights;

internal sealed class OverlayBoardChart : ScrollableControl
{
    private readonly bool dark, radar;
    private readonly Color mine, theirs;
    private OverlayComparison? data;
    private int textSize = 10;
    private int U(int value) => LogicalToDeviceUnits((int)Math.Round(value*textSize/10d));

    internal OverlayBoardChart(bool dark,bool radar)
    {
        this.dark=dark;
        this.radar=radar;
        DoubleBuffered=ResizeRedraw=AutoScroll=true;
        Dock=DockStyle.Fill;
        BackColor=Studio.Sheet(dark);
        ForeColor=Studio.Ink(dark);
        mine=dark ? Color.FromArgb(107,217,196) : Color.Teal;
        theirs=dark ? Color.FromArgb(245,148,130) : Color.Firebrick;
        AccessibleName=radar ? "六维能力雷达" : "英雄表现及强势期对照";
        AccessibleRole=AccessibleRole.Chart;
        DpiChangedAfterParent += (_, _) => SetSize(textSize);
    }

    internal void SetSize(int value)
    {
        textSize=value;
        AutoScrollMinSize=new Size(U(radar ? 368 : 460),U(520));
        Invalidate();
    }

    internal void Present(OverlayComparison state)
    {
        data=state;
        string Read(OverlaySide? side) => side?.Radar == null ? "暂无同模式同分路样本" :
            string.Join("，",side.Radar.Axes.Select(a => $"{a.Name} {a.Score?.ToString() ?? "未评分"}，{a.Value}，{a.Count} 场"));
        AccessibleDescription=radar ? $"我方 {Read(state.Mine)}；对方 {Read(state.Rival)}" :
            $"{state.History}，我方 {state.Mine?.Pool}，对方 {state.Rival?.Pool}，{string.Join("，",state.Phases)}";
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (data == null) return;
        var g=e.Graphics;
        g.SmoothingMode=SmoothingMode.AntiAlias;
        int width=Math.Max(ClientSize.Width,AutoScrollMinSize.Width);
        int height=Math.Max(ClientSize.Height,AutoScrollMinSize.Height);
        int pad=U(16), half=width/2;
        using var normal=new Font("Microsoft YaHei UI",textSize);
        using var bold=new Font(normal,FontStyle.Bold);
        using var title=new Font(normal.FontFamily,textSize+2,FontStyle.Bold);
        Color muted=Studio.Muted(dark),gold=Studio.Accent(dark);
        // TextRenderer uses device coordinates, so include the scroll offset in every bound.
        Point offset=AutoScrollPosition;
        Rectangle Box(int x,int y,int w,int h) => new(x+offset.X,y+offset.Y,w,h);
        void Write(string s,int x,int y,int w,int h,Color color,Font? font=null,bool right=false) =>
            Studio.Write(g,s,font ?? normal,Box(x,y,w,h),color,right);
        using var line=new Pen(Studio.Line(dark));
        void Divider(int y) => g.DrawLine(line,offset.X+pad,offset.Y+y,offset.X+width-pad,offset.Y+y);
        var left=data.Mine;
        var right=data.Rival;
        string Name(OverlaySide? side) => side == null ? "待确认" : $"{side.Player.Hero} · {side.Player.Name}";
        Write(radar ? "对位能力" : "英雄对照",pad,U(7),U(112),U(32),gold,title);
        Write(radar ? left?.Player.Lane ?? "分路待确认" : data.History,U(128),U(7),width-U(144),U(32),muted,null,true);
        Divider(U(44));
        Write("我方   "+Name(left),pad,U(50),half-pad-U(3),U(30),mine,bold);
        Write("对方   "+Name(right),half+U(3),U(50),half-pad-U(3),U(30),theirs,bold,true);
        if (radar)
        {
            int table=height-U(222);
            int radius=Math.Min(half-U(60),(table-U(135))/2);
            var center=new PointF(half+offset.X,(table+U(80))/2+offset.Y);
            PointF At(int index,double scale)
            {
                double angle=index*Math.PI/3;
                return new(center.X+(float)(radius*scale*Math.Sin(angle)),center.Y-(float)(radius*scale*Math.Cos(angle)));
            }
            int[] indices=[0,1,2,3,4,5];
            string[] names=["对线","发育","输出","生存","团战","资源控制"];
            using var grid=new Pen(Color.FromArgb(90,muted));
            for (int level=1;level<=4;level++) g.DrawPolygon(grid,indices.Select(i=>At(i,level/4d)).ToArray());
            foreach (int i in indices)
            {
                g.DrawLine(grid,center,At(i,1));
                int gap=i==5 ? U(34) : i%3==0 ? U(16) : U(22);
                var pos=At(i,1+gap/(double)radius);
                TextRenderer.DrawText(g,names[i],normal,new Rectangle((int)pos.X-U(36),(int)pos.Y-U(13),U(72),U(26)),
                    ForeColor,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPadding);
            }
            void Plot(OverlaySide? side,Color color,bool dashed)
            {
                if (side?.Radar is not { } sample) return;
                var axes=sample.Axes;
                var points=indices.Select(i => At(i,(axes[i].Score ?? 0)/100d)).ToArray();
                using var fill=new SolidBrush(Color.FromArgb(32,color));
                using var dot=new SolidBrush(color);
                using var outline=new Pen(color,U(2)) { DashStyle=dashed ? DashStyle.Dash : DashStyle.Solid };
                if (axes.All(a=>a.Score.HasValue)) g.FillPolygon(fill,points);
                foreach (int i in indices)
                {
                    if (axes[i].Score == null) continue;
                    int next=(i+1)%6;
                    if (axes[next].Score.HasValue) g.DrawLine(outline,points[i],points[next]);
                    var p=points[i];
                    g.FillEllipse(dot,p.X-U(3),p.Y-U(3),U(6),U(6));
                }
            }
            Plot(left,mine,false);
            Plot(right,theirs,true);
            string Score(OverlaySide? side,int i)
            {
                var axis=side?.Radar?.Axes[i];
                return axis==null ? "—" : $"{axis.Score?.ToString() ?? "—"}  ·  {axis.Count} 场";
            }
            for (int i=0;i<6;i++)
            {
                int y=table+U(i*26);
                Divider(y);
                Write(Score(left,i),pad,y,half-U(60),U(26),mine);
                Write(Score(right,i),half+U(44),y,half-U(60),U(26),theirs,null,true);
                TextRenderer.DrawText(g,names[i],normal,Box(half-U(42),y,U(84),U(26)),ForeColor,
                    TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPadding);
            }
            Write("近 20 场同模式中，取本分路有效样本",pad,height-U(60),width-2*pad,U(26),muted);
            Write("本地参考分 0–100，单项不足 5 场留空",pad,height-U(34),width-2*pad,U(26),muted);
            return;
        }
        int rowHeight=(height-U(237))/4;
        void Compare(int row,string label,Func<OverlaySide,string> value)
        {
            int y=U(84)+row*rowHeight;
            Divider(y);
            Write(label,pad,y+U(3),width-2*pad,U(24),muted);
            void Value(OverlaySide? side,int x,bool alignRight)
            {
                var bounds=Box(x,y+U(27),half-2*pad,rowHeight-U(29));
                TextRenderer.DrawText(g,side==null ? "待确认" : value(side),normal,bounds,ForeColor,
                    TextFormatFlags.NoPrefix|TextFormatFlags.NoPadding|TextFormatFlags.WordBreak|TextFormatFlags.EndEllipsis|
                    (alignRight ? TextFormatFlags.Right : TextFormatFlags.Left));
            }
            Value(left,pad,false);
            Value(right,half+pad,true);
        }
        Compare(0,"本局英雄  ·  近期表现",p=>p.Player.Performance);
        Compare(1,"英雄熟练度",p=>p.Player.Mastery);
        Compare(2,"近期常用英雄  ·  场次",p=>p.Pool);
        Compare(3,"同模式胜率  ·  近五场左侧最新",p=>p.Form);
        Divider(height-U(152));
        Write("阵容节奏",pad,height-U(146),width-2*pad,U(32),gold,title);
        for (int i=0;i<2;i++)
            Write((i==0 ? "我方    " : "对方    ")+data.Phases[i],pad,height-U(112-i*32),width-2*pad,U(30),i==0 ? mine : theirs);
        Write("按本地英雄标签计数，可跨阶段，未识别英雄不计入",pad,height-U(40),width-2*pad,U(28),muted);
    }
}
