namespace League.Controls;

internal readonly record struct MatchStyle(bool Night)
{
    public MatchStyle(Control view) : this((view.FindForm() as FormMain)?.NightMode ??
        (view.Parent?.BackColor ?? view.BackColor).GetBrightness() < .5f) { }
    public Color Canvas => Night ? Color.FromArgb(9,15,24) : Color.FromArgb(246,244,238);
    public Color Card => Night ? Color.FromArgb(16,28,41) : Color.White;
    public Color Gold => Night ? Color.FromArgb(215,182,117) : Color.FromArgb(134,93,32);
    public Color Heading => Night ? Color.FromArgb(242,223,177) : Color.FromArgb(87,60,26);
    public Color Ink => Night ? Color.FromArgb(232,229,219) : Color.FromArgb(31,40,50);
    public Color Hint => Night ? Color.FromArgb(162,172,184) : Color.FromArgb(88,101,115);
    public Color Edge => Night ? Color.FromArgb(66,56,38) : Color.FromArgb(220,211,191);
    public Color Win => Night ? Color.FromArgb(94,210,187) : Color.FromArgb(0,113,97);
    public Color Loss => Night ? Color.FromArgb(251,137,128) : Color.FromArgb(182,56,56);
    public static void Text(Graphics g, string? value, Rectangle box, Color color, float size, bool bold = false,
        TextFormatFlags align = TextFormatFlags.Left)
    {
        using var font = new Font("Microsoft YaHei UI", Math.Max(8,size), bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
        TextRenderer.DrawText(g, value, font, box, color, align | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix |
            TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }
}
