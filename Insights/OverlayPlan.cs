namespace League.Insights;

internal enum OverlayMode { Full, Compact, Matchup, Duel }

internal sealed record OverlayPart(int X, int Y, int Width, int Height, int Alpha, int FontSize,
    string Typeface, int Background, bool Visible = true)
{
    public bool Details { get; init; } = true;
    internal Rectangle Rect => new(X,Y,Width,Height);

    internal OverlayPart Within(Rectangle screen)
    {
        var width = Math.Clamp(Width, Math.Min(screen.Width,230),screen.Width);
        var height = Math.Clamp(Height, Math.Min(screen.Height,80),screen.Height);
        return this with
        {
            X = Math.Clamp(X,screen.Left,screen.Right-width),
            Y = Math.Clamp(Y,screen.Top,screen.Bottom-height),
            Width = width, Height = height,
            Alpha = Math.Clamp(Alpha,30,100), FontSize = Math.Clamp(FontSize,10,42),
            Typeface = string.IsNullOrWhiteSpace(Typeface) ? "Microsoft YaHei UI" : Typeface
        };
    }

    internal OverlayPart Drag(Rectangle original, Point delta, bool resize, Rectangle area,
        IEnumerable<Rectangle> neighbors, bool snap)
    {
        var box = resize
            ? original with { Width = Math.Max(230,original.Width+delta.X), Height = Math.Max(80,original.Height+delta.Y) }
            : original with { X = original.X+delta.X, Y = original.Y+delta.Y };
        if (snap)
        {
            var others = neighbors.Append(area).ToList();
            static int Near(IEnumerable<int> edges, int start, int end, bool scale) =>
                edges.SelectMany(n => scale ? new[] { n-end } : new[] { n-start,n-end })
                    .Where(d => Math.Abs(d) <= 11).OrderBy(d => Math.Abs(d)).FirstOrDefault();
            int dx = Near(others.SelectMany(r => new[] { r.Left,r.Right }),box.Left,box.Right,resize);
            int dy = Near(others.SelectMany(r => new[] { r.Top,r.Bottom }),box.Top,box.Bottom,resize);
            if (resize) box.Size = new(box.Width + dx, box.Height + dy);
            else box.Offset(dx,dy);
        }
        return (this with { X = box.X, Y = box.Y, Width = box.Width, Height = box.Height }).Within(area);
    }
}

internal sealed record OverlayPlan(OverlayPart[] Parts, bool Snap = true)
{
    public Rectangle ReferenceArea { get; init; }
    public OverlayMode Mode { get; init; }
    internal int ModuleCount => Mode == OverlayMode.Full ? Names.Length : 2;

    // Move tiles on the original game screen together. Keep intentionally detached tiles on other monitors.
    private OverlayPlan Fit(int slot, Rectangle area)
    {
        var source = ReferenceArea;
        if (source.Width <= 0 || source.Height <= 0 || source == area)
            return this with { Parts = Parts.ToArray(), ReferenceArea = area };
        // Defaults use capped dimensions. Recompute them at the destination instead of shrinking a capped 4K tile.
        var original = Default(slot,source);
        if (Parts.Select(p => p.Rect).SequenceEqual(original.Parts.Select(p => p.Rect)))
        {
            var target = Default(slot,area);
            return this with
            {
                ReferenceArea = area,
                Parts = Parts.Select((p,i) =>
                {
                    var box = target.Parts[i];
                    return p with
                    {
                        X = box.X, Y = box.Y, Width = box.Width, Height = box.Height,
                        FontSize = p.FontSize == original.Parts[i].FontSize ? box.FontSize : p.FontSize
                    };
                }).ToArray()
            };
        }
        OverlayPart Adjust(OverlayPart part)
        {
            if (!source.Contains(part.Rect)) return part;
            int X(int value) => area.X + (int)Math.Round((value - source.X) * (double)area.Width / source.Width);
            int Y(int value) => area.Y + (int)Math.Round((value - source.Y) * (double)area.Height / source.Height);
            int left = X(part.X), top = Y(part.Y);
            double scale = Math.Min((double)area.Width / source.Width, (double)area.Height / source.Height);
            return (part with
            {
                X = left, Y = top, Width = X(part.Rect.Right) - left, Height = Y(part.Rect.Bottom) - top,
                FontSize = (int)Math.Round(scale * part.FontSize)
            }).Within(area);
        }
        return this with { Parts = Parts.Select(Adjust).ToArray(), ReferenceArea = area };
    }

    // Approximate HUD margins, without inspecting game memory or capturing the screen.
    internal OverlayPlan AvoidHud(Rectangle area)
    {
        if (area.Width < 230 || area.Height < 160) return this;
        var safe = new Rectangle(area.X,area.Y + area.Height/20,area.Width,area.Height * 3/4);
        return this with { Parts = Parts.Select(part =>
        {
            if (!part.Rect.IntersectsWith(area)) return part;
            var adjusted = part.Within(area);
            return (adjusted with
            {
                Y = safe.Top + (adjusted.Y-area.Top)*safe.Height/area.Height,
                Height = adjusted.Height*safe.Height/area.Height
            }).Within(safe);
        }).ToArray() };
    }

    internal static readonly string[] Names = ["我方战绩","对方战绩","历史相遇","我的近期","阵容摘要"];

    internal static OverlayPlan Default(int slot, Rectangle area, Layout? old = null)
    {
        const int gap = 8;
        bool across = old?.Across ?? slot != 1;
        int left = area.Left + gap;
        int top = area.Top + gap;
        int width = Math.Max(230, Math.Min(560, (area.Width - gap * 3) / 2));
        int height = Math.Max(150, Math.Min(330,(area.Height-4*gap)/2));
        int font = Math.Clamp(width / 36,11,18);
        OverlayPart Part(int x,int y,int w,int h,bool visible = true) =>
            new OverlayPart(x,y,w,h,old?.Opacity ?? 90,font,"Microsoft YaHei UI",0x09121e,visible).Within(area);
        int right = area.Right - width - gap;
        int below = top + height + gap;
        int otherHeight = Math.Clamp((area.Height - height - gap * 4) / 2, 108, 170);
        var a = Part(left,top,width,height);
        var b = across ? Part(right,top,width,height) : Part(left,below,width,height);
        if (old != null)
        {
            int w = Math.Clamp(old.Width,350,area.Width), h = Math.Clamp(old.Height,230,area.Height);
            int x = old.X == -1 && old.Y == -1 ? area.Left+(area.Width-w)/2 : old.X;
            int y = old.X == -1 && old.Y == -1 ? area.Top+(area.Height-h)/2 : old.Y;
            a = Part(x,y,across ? w/2 : w,across ? h : h/2);
            b = Part(across ? x+w/2 : x,across ? y : y+h/2,a.Width,a.Height);
        }
        bool extras = old == null && slot != 2;
        return new([a,b,
            Part(right,across ? below : top,width,across ? 2*otherHeight+gap : height,extras),
            Part(across ? left : right,across ? below : below+otherHeight+gap,width,otherHeight,extras),
            Part(across ? left : right,across ? below+otherHeight+gap : below,width,otherHeight,
                extras || slot == 2 && old == null)])
        {
            ReferenceArea = area,
            Mode = slot switch { 1 => OverlayMode.Matchup, 2 => OverlayMode.Compact, _ => OverlayMode.Full }
        };
    }

    internal static OverlayPlan[] Resolve(Layout value, Rectangle area)
    {
        var plans = new OverlayPlan[3];
        bool legacyGeometry = value.Plans == null && new Layout(Opacity:value.Opacity,Across:value.Across,
            Width:value.Width,Height:value.Height,X:value.X,Y:value.Y) != new Layout();
        for (int i = 0; i < plans.Length; i++)
        {
            var source = value.Plans?.ElementAtOrDefault(i);
            if (source?.Parts is { Length: 5 } && source.Parts.All(p => p != null))
                plans[i] = (Enum.IsDefined(source.Mode) ? source : source with { Mode = OverlayMode.Full }).Fit(i,area);
            else
                plans[i] = Default(i,area,i == 0 && legacyGeometry ? value : null);
        }
        return plans;
    }
}
