using System.Drawing.Drawing2D;

namespace League.Insights;

internal sealed class HeroGrowthChart : Control
{
    private HeroSample[] samples = [];
    private bool kda;
    private readonly bool dark;
    private readonly ToolTip tip = new();

    internal HeroGrowthChart(bool dark)
    {
        this.dark = dark;
        Name = "growth";
        BackColor = Studio.Sheet(dark);
        DoubleBuffered = ResizeRedraw = true;
        Disposed += (_, _) => tip.Dispose();
        MouseMove += (_, e) =>
        {
            if (samples.Length == 0) return;
            var x = (double)(e.X - U(42)) / Math.Max(1, Width - U(77));
            var sample = samples[Math.Clamp((int)Math.Round(x * (samples.Length - 1)), 0, samples.Length-1)];
            var message = $"第 {sample.Name} 场    {sample.Evidence}";
            if (tip.GetToolTip(this) != message) tip.SetToolTip(this,message);
        };
    }

    private int U(int n) => LogicalToDeviceUnits(n);
    internal void Display(HeroSample[] values, bool showKda)
    {
        samples = values;
        kda = showKda;
        AccessibleName = "每十场成长趋势    " + string.Join("。", samples.Select(x => $"{x.Name} 场 {x.Evidence}"));
        tip.SetToolTip(this, "");
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int w = Width-U(77), h = Height-U(75);
        if (w <= 0 || h <= 0) return;
        var ink = Studio.Ink(dark);
        var muted = Studio.Muted(dark);
        double top = kda ? Math.Max(1, Math.Ceiling(samples.Select(x => x.Kda).DefaultIfEmpty().Max())) : 100;
        double Value(HeroSample s) => kda ? s.Kda : s.Rate;
        string Label(double value) => kda ? $"{value:F2}" : $"{value:F0}%";
        var title = $"每 10 场 · {(kda ? "场均 KDA" : "胜率")}    从早到晚";
        if (samples.LastOrDefault() is { } last)
            title += $"    /    第 {last.Name} 场   {Label(Value(last))}" + (last.Count < 10 ? $"（仅 {last.Count} 场）" : "");
        Studio.Write(g,title,Font,new(U(14),U(4),Width-U(28),U(28)),ink);
        if (samples.Length == 0) return;
        using var grid = new Pen(Studio.Line(dark));
        using var line = new Pen(Studio.Accent(dark),U(2));
        using var fill = new SolidBrush(line.Color);
        for (int i = 0; i < 3; i++)
        {
            int y = U(40) + i*h/2;
            Studio.Write(g,$"{top*(2-i)/2:0.#}",Font,new(0,y-U(10),U(37),U(20)),muted,true);
            g.DrawLine(grid,U(42),y,U(42)+w,y);
        }
        int step = Math.Max(1,(int)Math.Ceiling(samples.Length * U(83)/(double)w));
        Point? previous = null;
        for (int i = 0; i < samples.Length; i++)
        {
            var sample = samples[i];
            int x = U(42) + (int)(w * (samples.Length == 1 ? .5 : i/(samples.Length-1d)));
            int y = U(40) + h - (int)Math.Round(h * Value(sample)/top);
            if (previous is Point start) g.DrawLine(line,start,new Point(x,y));
            previous = new Point(x,y);
            if (sample.Count < 10) g.DrawEllipse(line,x-U(4),y-U(4),U(8),U(8));
            else g.FillEllipse(fill,x-U(4),y-U(4),U(8),U(8));
            if (i % step == 0)
                Studio.Write(g,sample.Name,Font,new(x-U(26),Height-U(29),U(75),U(22)),muted);
        }
    }
}
