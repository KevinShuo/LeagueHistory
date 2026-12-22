using League.Controls;

namespace League;

internal sealed class ResourceTrend : Control
{
    private readonly Queue<(double Cpu,double Memory,double Latency)> samples = new();
    internal ResourceTrend(bool dark)
    {
        DoubleBuffered = true;
        ForeColor = ThemeDrawing.Text(dark);
        BackColor = ThemeDrawing.Background(dark);
        AccessibleName = "最近两分钟 CPU、工作集和请求延迟趋势";
    }
    internal void Push((double Cpu,double Memory,double Latency) point)
    {
        samples.Enqueue(point);
        if(samples.Count>60) samples.Dequeue();
        Invalidate();
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var g=e.Graphics;
        g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        void Draw(int col,string title,Color color,double[] values,string unit)
        {
            var width=Width/3;
            int left=col*width+6;
            double peak=values.Where(double.IsFinite).DefaultIfEmpty(0).Max();
            TextRenderer.DrawText(g,title+(peak>0 ? $"  峰值 {peak:0.#}{unit}" : ""),Font,
                new Rectangle(left,0,width-10,Height/3),ForeColor,TextFormatFlags.EndEllipsis|TextFormatFlags.VerticalCenter);
            using var pen=new Pen(color,2);
            PointF? last=null;
            for(int i=0;i<values.Length;i++)
            {
                if(!double.IsFinite(values[i])) { last=null; continue; }
                var point=new PointF(left+(i+60-values.Length)*(width-12)/59f,
                    Height-9-(float)(values[i]/Math.Max(1,peak)*Height*.54));
                if(last.HasValue) g.DrawLine(pen,last.Value,point);
                else g.DrawEllipse(pen,point.X-1,point.Y-1,2,2);
                last=point;
            }
        }
        Draw(0,"CPU",Color.FromArgb(181,142,69),samples.Select(s=>s.Cpu).ToArray(),"%");
        Draw(1,"内存",Color.FromArgb(42,163,148),samples.Select(s=>s.Memory).ToArray()," MB");
        Draw(2,"请求",Color.FromArgb(85,145,210),samples.Select(s=>s.Latency).ToArray()," ms");
    }
}
