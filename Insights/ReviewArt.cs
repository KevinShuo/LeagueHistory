using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace League.Insights;

// Long reports use multiple independent pages. Rendering only the current page
// bounds bitmap memory even when the local archive spans several seasons.
internal sealed class ReviewArt
{
    private const int PerPage = 40;
    private readonly Game[] games;
    private readonly string heading;
    private readonly List<Row> rows;
    private record Row(string Label, string Value, string Note, bool? Won = null);
    internal int Pages => (rows.Count + PerPage - 1) / PerPage;

    internal ReviewArt(IReadOnlyList<Game> source, string title)
    {
        games = source.DistinctBy(x => x.Id).OrderByDescending(x => x.At).ToArray();
        if (games.Length == 0) throw new ArgumentException("没有可分享的战绩。", nameof(source));
        if (title.Contains("年度", StringComparison.Ordinal))
        {
            heading = "年度总结";
            rows = games.GroupBy(x => x.At.ToString("yyyy 年 MM 月")).Select(group =>
                Aggregate(group.Key, group.ToArray())).ToList();
            rows.AddRange(games.GroupBy(x => x.Hero).OrderByDescending(g => g.Count()).Take(5)
                .Select((group, i) => Aggregate($"常用 {i + 1}    {group.Key}", group.ToArray())));
        }
        else if (games.Length == 1)
        {
            var g = games[0];
            heading = "单局战报";
            rows =
            [
                new(g.Hero, $"{g.Kills} / {g.Deaths} / {g.Assists}", $"{g.Mode}    {g.Role}", g.Win),
                new("本局评分", $"{Scouting.Single(g)} / 100", $"{g.Seconds / 60}:{g.Seconds % 60:00}"),
                new("参团率", Percent(g.Participation), $"KDA    {g.Kda:0.00}"),
                new("伤害占比", Percent(g.DamageShare), $"经济占比    {Percent(g.GoldShare)}"),
                new("分均补刀", Number(g.CsMin), $"分均经济    {Number(g.GoldMin)}")
            ];
        }
        else
        {
            heading = "近期战绩";
            rows = games.Select(g => new Row($"{g.At:MM/dd}    {g.Hero}",
                $"{g.Kills} / {g.Deaths} / {g.Assists}", $"{g.Mode}    {Scouting.Single(g)} 分", g.Win)).ToList();
        }
    }

    private static string Percent(double? value) => value == null ? "—" : $"{value:P1}";
    private static string Number(double? value) => value == null ? "—" : $"{value:0.#}";
    private static Row Aggregate(string label, Game[] group)
    {
        int wins = group.Count(x => x.Win);
        return new(label, $"{wins} 胜  {group.Length - wins} 负", $"胜率    {Percent((double)wins / group.Length)}");
    }

    internal Bitmap Render(int page, string alias = "")
    {
        if (page < 0 || page >= Pages) throw new ArgumentOutOfRangeException(nameof(page));
        const int width = 1080, rowHeight = 86, start = 340;
        var slice = rows.Skip(page * PerPage).Take(PerPage).ToList();
        int bottom = start + slice.Count * rowHeight;
        var image = new Bitmap(width, bottom + 104);
        using var g = Graphics.FromImage(image);
        g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
        g.Clear(Color.FromArgb(9, 15, 24));
        using var header = new LinearGradientBrush(new Point(0, 0), new Point(width, start),
            Color.FromArgb(22, 32, 42), Color.FromArgb(75, 58, 28));
        g.FillRectangle(header, 0, 0, width, 302);
        using var title = new Font("Microsoft YaHei UI", 47, FontStyle.Bold, GraphicsUnit.Pixel);
        using var body = new Font("Microsoft YaHei UI", 30, FontStyle.Regular, GraphicsUnit.Pixel);
        using var small = new Font("Microsoft YaHei UI", 25, FontStyle.Regular, GraphicsUnit.Pixel);
        using var normal = new SolidBrush(Color.FromArgb(242, 232, 206));
        using var muted = new SolidBrush(Color.FromArgb(181, 201, 217));
        using var win = new SolidBrush(Color.FromArgb(96, 231, 195));
        using var loss = new SolidBrush(Color.FromArgb(255, 164, 151));
        using var rule = new Pen(Color.FromArgb(53, 73, 94), 1);
        using var format = new StringFormat
        {
            FormatFlags = StringFormatFlags.NoWrap, Trimming = StringTrimming.EllipsisCharacter,
            LineAlignment = StringAlignment.Center
        };
        void Text(string value, int x, int y, int w, Font font, Brush brush)
        {
            var measured = g.MeasureString(value, font).Width;
            using var fit = measured > w
                ? new Font(font.FontFamily, Math.Max(16, font.Size * w / measured), font.Style, GraphicsUnit.Pixel)
                : null;
            g.DrawString(value, fit ?? font, brush, new Rectangle(x, y, w, 64), format);
        }

        int wins = games.Count(x => x.Win);
        long minutes = games.Sum(x => (long)x.Seconds) / 60;
        Text($"联盟视界     /     {heading}", 52, 23, 650, body, win);
        Text(string.IsNullOrWhiteSpace(alias) ? "匿名玩家" : alias.Trim(), 726, 23, 310, small, normal);
        Text($"{wins} 胜   {games.Length - wins} 负      {Percent((double)wins / games.Length)}", 52, 104, 985, title, normal);
        Text($"{games[^1].At:yyyy.MM.dd}  –  {games[0].At:yyyy.MM.dd}      ·      {minutes / 60} 小时 {minutes % 60} 分钟",
            52, 204, 985, small, muted);
        for (int i = 0; i < slice.Count; i++)
        {
            var row = slice[i];
            int y = start + i * rowHeight;
            if (row.Won is bool victory)
                Text(victory ? "胜" : "负", 52, y, 56, body, victory ? win : loss);
            int left = row.Won.HasValue ? 114 : 52;
            Text(row.Label, left, y, 432 - left, body, normal);
            Text(row.Value, 450, y, 255, body, normal);
            Text(row.Note, 714, y, 325, small, muted);
            g.DrawLine(rule, 52, y + 74, width - 52, y + 74);
        }
        Text("仅统计所选战绩    ·    缺失数据以 — 标记", 52, bottom + 12, 820, small, muted);
        Text($"{page + 1} / {Pages}", 912, bottom + 12, 135, small, muted);
        return image;
    }
}
