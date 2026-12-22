using static League.Insights.SocialLab;

namespace League.Insights;

internal sealed class SocialGraph : Control
{
    private readonly List<(Rectangle Bounds,Person Player)> nodes = [];
    private Person[] allies = [], enemies = [];
    internal event Action<Person>? Picked;

    internal SocialGraph()
    {
        DoubleBuffered = ResizeRedraw = true;
        Cursor = Cursors.Hand;
    }

    internal void Set(IEnumerable<Person> people)
    {
        allies = people.Where(p => p.Allies > 0).OrderByDescending(p => p.Allies).Take(4).ToArray();
        enemies = people.Where(p => p.Enemies > 0).OrderByDescending(p => p.Enemies).Take(4).ToArray();
        nodes.Clear();
        Invalidate();
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button != MouseButtons.Left) return;
        foreach (var (bounds,player) in nodes)
            if (bounds.Contains(e.Location)) { Picked?.Invoke(player); break; }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        nodes.Clear();
        int D(int n) => LogicalToDeviceUnits(n);
        bool dark = BackColor.GetBrightness() < .5;
        var g = e.Graphics;
        int margin = D(8), title = D(26), width = Width*37/100;
        if (Height < title + D(22) || width < D(40)) return;
        int middle = (Height+title)/2;
        var center = new Point(Width/2,middle);
        void Draw(Person[] people,bool ally)
        {
            Color ink = ally ? dark ? Color.Turquoise : Color.Teal : dark ? Color.LightSalmon : Color.Firebrick;
            int left = ally ? margin : Width-width-margin;
            Studio.Write(g,ally ? "同队 · 场次" : "对手 · 场次",Font,new Rectangle(left,0,width,title),ink);
            if (people.Length == 0)
            {
                Studio.Write(g,"暂无记录",Font,new Rectangle(left,middle-title/2,width,title),Studio.Muted(dark));
                return;
            }
            int count = Math.Min(people.Length,Math.Max(1,(Height-title)/D(28)));
            int step = (Height-title)/count;
            int height = Math.Min(D(32),step-D(3));
            for (int i=0;i<count;i++)
            {
                Person player = people[i];
                int n = ally ? player.Allies : player.Enemies;
                int y = title + step*i + step/2;
                using var pen = new Pen(Color.FromArgb(135,ink),D(Math.Min(4,1+n/3)));
                g.DrawLine(pen,center,new Point(ally ? left+width : left,y));
                var bounds = new Rectangle(left,y-height/2,width,height);
                nodes.Add((bounds,player));
                Studio.Box(g,bounds,Studio.Background(dark),Studio.Line(dark),3);
                bounds.Inflate(-D(6),0);
                Studio.Write(g,n.ToString(),Font,bounds,ink,true);
                bounds.Width -= D(34);
                if (bounds.Width > 0) Studio.Write(g,player.Note.Name,Font,bounds,ForeColor);
            }
        }
        Draw(allies,true);
        Draw(enemies,false);
        var self = new Rectangle(center.X-D(18),middle-D(15),D(36),D(30));
        Studio.Box(g,self,Studio.Tint(dark),Studio.Accent(dark),4);
        TextRenderer.DrawText(g,"我",Font,self,Studio.Accent(dark),TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
    }
}
