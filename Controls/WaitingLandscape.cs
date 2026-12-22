using System.Drawing.Drawing2D;

namespace League.Controls;

// Logical 440 × 234 canvas. Paint directly at the destination monitor's resolution.
internal static class WaitingLandscape
{
    internal static void Paint(Graphics g, RectangleF bounds, bool dark)
    {
        var state = g.Save();
        g.TranslateTransform(bounds.X, bounds.Y);
        g.ScaleTransform(bounds.Width / 440f, bounds.Height / 234f);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        Color Ink(int hex)
        {
            int red = hex >> 16, green = hex >> 8 & 255, blue = hex & 255;
            if (dark && green > red && blue > red)
            {
                // Cold stone, moonlit snow and gold edges.
                if (green >= 210) return Color.FromArgb(247,225,178);
                if (green >= 155 && blue < green) return Color.FromArgb(174,141,85);
                return Color.FromArgb((red*2+green)/4, (green+blue)/3, (blue*2+green)/4);
            }
            return Color.FromArgb(red,green,blue);
        }
        static PointF[] Points(float[] coordinates) => Enumerable.Range(0, coordinates.Length / 2)
            .Select(i => new PointF(coordinates[i * 2], coordinates[i * 2 + 1])).ToArray();
        void Fill(int color, params float[] p)
        {
            using var brush = new SolidBrush(Ink(color));
            g.FillPolygon(brush, Points(p));
        }
        void Line(int color, float width, params float[] p)
        {
            using var pen = new Pen(Ink(color), width) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawLines(pen, Points(p));
        }
        void Star(float x, float y, float r, int color)
        {
            float k = r * .22f;
            Fill(color, x-r,y, x-k,y-k, x,y-r*1.25f, x+k,y-k, x+r,y, x+k,y+k, x,y+r*1.25f, x-k,y+k);
        }
        void Pine(float x, float y, float h, int baseColor, int lit)
        {
            var tree = g.Save();
            g.TranslateTransform(x,y);
            g.ScaleTransform(h/40, h/40);
            Line(baseColor, 2, 0,0, 0,-13);
            Fill(baseColor, -12,-5, -5,-16, -9,-16, -3,-26, -6,-26, 0,-40,
                6,-26, 3,-26, 9,-16, 5,-16, 12,-5);
            Fill(lit, -12,-5, -5,-16, -9,-16, -3,-26, -6,-26, 0,-40, 0,-5);
            g.Restore(tree);
        }

        // Soft distant ranges, sun and contour rings behind the summit.
        var haze = dark ? 0x274456 : 0xDAF2F0;
        using (var sky = new LinearGradientBrush(new Point(0,10), new Point(0,188),
            Ink(haze), Ink(dark ? 0x101C29 : 0xFFFFFF)))
            g.FillEllipse(sky, 104, 17, 227, 204);
        using (var orbit = new Pen(Ink(dark ? 0xAD8847 : 0xD2E9EC), 1))
        {
            g.DrawArc(orbit, 94, 8, 246, 221, 189, 53);
            g.DrawArc(orbit, 94, 8, 246, 221, 286, 57);
            orbit.DashPattern = [2, 5];
            g.DrawArc(orbit, 81, -5, 272, 247, 202, 49);
            g.DrawArc(orbit, 81, -5, 272, 247, 293, 46);
        }
        using (var sun = new SolidBrush(Ink(dark ? 0xD7B675 : 0xFFD98A)))
            g.FillEllipse(sun, 152, 48, 50, 50);
        int outer = dark ? 0x29485B : 0xE3EEF4, inner = dark ? 0x365D70 : 0xC7E0E9;
        Fill(outer, 22,144, 75,115, 97,119, 143,72, 167,87, 183,76, 228,102,
            278,76, 300,88, 325,72, 354,111, 381,113, 423,144);
        Fill(inner, 52,144, 91,127, 118,96, 129,98, 143,72, 140,107, 175,89, 225,136,
            288,107, 325,72, 309,117, 348,100, 360,127, 402,144);
        int cloud = dark ? 0x3A6474 : 0xD1E8EE;
        Line(cloud, 2, 50,88, 87,88);
        Line(cloud, 2, 71,82, 109,82);
        Line(cloud, 2, 342,61, 380,61);
        Line(cloud, 2, 332,66, 359,66);
        Line(outer, 1.8f, 28,151, 79,151);
        Line(outer, 1.8f, 364,151, 402,151);
        Star(79,53,6,0xEDC577);
        Star(292,31,5,0xF4B74E);
        Star(375,92,7,0xD8AB67);
        Star(128,35,3,0xF2B557);
        Star(50,115,3,0x71B3C5);
        for (int i = 0; i < 3; i++)
        {
            int x = 108 + 18*i, y = 64 - 12*i + i*i*3;
            Line(0x6096A2, 1.5f, x-5,y-2, x,y+1, x+4,y-3);
        }

        // Faceted basalt crags below the ridge.
        Fill(0x17374B, 71,153, 117,132, 293,119, 371,151, 355,173, 329,176, 312,192,
            302,181, 279,190, 262,189, 251,207, 236,204, 218,222, 185,210, 174,192,
            157,198, 135,182, 116,186, 102,168, 83,170);
        Fill(0x276079, 71,153, 117,149, 99,164, 83,170);
        Fill(0x427E8B, 110,162, 151,145, 135,182, 116,186);
        Fill(0x285166, 135,182, 151,145, 166,180, 157,198);
        Fill(0x386B7C, 174,192, 195,174, 218,222, 185,210);
        Fill(0x224B60, 218,222, 195,174, 235,165, 236,204);
        Fill(0x356678, 236,204, 235,165, 269,168, 251,207);
        Fill(0x295567, 279,190, 286,150, 312,157, 302,181);
        Fill(0x386A7C, 302,181, 312,157, 331,167, 312,192);
        Fill(0x254E60, 331,167, 371,151, 355,173, 329,176);
        Fill(0x138780, 71,153, 108,127, 152,132, 202,112, 249,128, 306,121,
            371,151, 331,160, 312,166, 285,162, 238,178, 199,185, 160,169, 126,168);
        Fill(0x42B89E, 71,153, 108,127, 156,135, 204,164, 160,169, 126,168);
        Fill(0x63CCB1, 117,155, 193,131, 255,151, 225,169, 204,164);
        Fill(0x219C8E, 227,160, 256,126, 305,124, 371,151, 310,153);

        // Snowline and sunlit spurs. The summit carries a gold pennant.
        Fill(0x246B7E, 116,139, 162,102, 184,106, 226,52, 263,93, 275,89, 324,140, 258,145, 216,137);
        Fill(0x529CA0, 116,139, 162,102, 151,123, 184,106, 226,52, 206,112, 175,137);
        Fill(0x338493, 175,137, 226,52, 213,104, 239,130);
        Fill(0x1B536A, 226,52, 263,93, 275,89, 302,119, 268,102, 258,145, 233,117);
        Fill(0x358891, 258,145, 275,89, 324,140, 297,132);
        Fill(0xA1DCD4, 180,111, 226,52, 264,94, 244,84, 242,91, 223,76, 209,92, 209,83);
        Fill(0xF7FCFF, 181,109, 226,52, 252,81, 227,68, 216,82, 215,76);
        Fill(0x9CD6D0, 140,120, 162,102, 177,105, 162,108, 153,115);
        Line(0x24475B, 2.4f, 226,53, 226,13);
        Fill(0xD88525, 242,23, 275,25, 267,32, 275,39, 249,38);
        Fill(0xB56825, 249,38, 248,27, 259,29);
        Fill(0xFFB631, 227,15, 241,12, 259,17, 259,30, 242,26, 227,30);
        Fill(0xFFDA73, 227,15, 241,12, 259,17, 247,17, 227,21);
        Star(240,20,3.5f,0xFFF7D6);
        Pine(93,148,39,0x247882,0x33A599);
        Pine(120,149,59,0x174F65,0x268279);
        Pine(143,155,38,0x155968,0x298F86);
        Pine(300,145,52,0x1D6970,0x3BA893);
        Pine(331,151,67,0x19536C,0x297D80);
        Pine(352,154,35,0x1F6474,0x2F9585);
        Pine(275,164,37,0x165C66,0x289680);
        Pine(160,166,25,0x165C66,0x289680);

        // A winding trail leading up to the pass.
        Fill(0xFFDD8D, 199,185, 183,170, 229,157, 194,148, 221,134, 207,121, 225,134,
            202,147, 243,157, 200,172, 218,181);
        Fill(0x327990, 199,185, 218,181, 215,205, 204,199);
        Fill(0x56AAA8, 199,185, 210,183, 207,201);
        Star(87,192,5,0xDEA34B);
        Star(341,193,5,0xF2D699);
        Fill(0x3F8995, 122,202, 132,198, 131,209);
        Fill(0x4BB4A6, 276,209, 285,204, 289,211, 283,217);
        g.Restore(state);
    }
}

