using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;

namespace Island
{
    /// The app's own icon set, drawn in code so it is crisp at every size: glassy folders (a tabbed back
    /// panel, paper peeking out, a frosted front panel) and rounded glass cards for system items.
    /// Used by the dock, and written out as .ico files when "Use Island icons in Windows" is on.
    internal static class IconArt
    {
        /// Every icon in the set.
        public static readonly string[] Names =
        {
            "folder", "folder-open", "documents", "downloads", "pictures", "music", "videos", "desktop", "user",
            "explorer", "thispc", "recycle-empty", "recycle-full", "network", "controlpanel", "settings",
            "terminal", "start", "drive"
        };

        static readonly Dictionary<string, ImageSource> cache = new Dictionary<string, ImageSource>();

        public static ImageSource Get(string name, int px = 128)
        {
            string key = name + "@" + px;
            if (!cache.TryGetValue(key, out var img)) cache[key] = img = Render(name, px);
            return img;
        }

        public static BitmapSource Render(string name, int px)
        {
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                dc.PushTransform(new ScaleTransform(px / 256.0, px / 256.0));
                Draw(dc, name, px);
                dc.Pop();
            }
            if (px >= 32) dv.Effect = new DropShadowEffect { BlurRadius = px / 18.0, ShadowDepth = px / 80.0, Direction = 270, Opacity = 0.25, Color = Colors.Black };
            var rtb = new RenderTargetBitmap(px, px, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(dv);
            rtb.Freeze();
            return rtb;
        }

        /// Diagnostic: a sheet of every icon at 128, 48, 32 and 16 px, for checking the designs.
        public static void SavePreview(string path)
        {
            int[] sizes = { 128, 48, 32, 16 };
            int cell = 150, w = cell * Names.Length / 2 + cell, h = 2 * (cell + 70);
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                dc.DrawRectangle(new SolidColorBrush(C("#F3F3F6")), null, new Rect(0, 0, w, h));
                for (int i = 0; i < Names.Length; i++)
                {
                    double x = (i % ((Names.Length + 1) / 2)) * cell + 10, y = (i / ((Names.Length + 1) / 2)) * (cell + 70) + 10;
                    dc.DrawImage(Render(Names[i], 128), new Rect(x, y, 128, 128));
                    double sx = x;
                    foreach (int s in new[] { 48, 32, 16 }) { dc.DrawImage(Render(Names[i], s), new Rect(sx, y + 134, s, s)); sx += s + 8; }
                }
            }
            var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32); rtb.Render(dv);
            var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(rtb));
            using var f = File.Create(path); enc.Save(f);
        }

        /// Write one multi-size .ico (PNG entries, as Windows Vista and later read them).
        public static void SaveIco(string name, string path)
        {
            int[] sizes = { 16, 20, 24, 32, 40, 48, 64, 96, 128, 256 };
            var pngs = new List<byte[]>();
            foreach (int s in sizes)
            {
                var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(Render(name, s)));
                using var ms = new MemoryStream(); enc.Save(ms); pngs.Add(ms.ToArray());
            }
            using var f = new FileStream(path, FileMode.Create, FileAccess.Write);
            using var w = new BinaryWriter(f);
            w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
            int offset = 6 + 16 * sizes.Length;
            for (int i = 0; i < sizes.Length; i++)
            {
                byte d = (byte)(sizes[i] >= 256 ? 0 : sizes[i]);
                w.Write(d); w.Write(d); w.Write((byte)0); w.Write((byte)0);
                w.Write((short)1); w.Write((short)32); w.Write(pngs[i].Length); w.Write(offset);
                offset += pngs[i].Length;
            }
            foreach (var p in pngs) w.Write(p);
        }

        // ---------- the set ----------
        static void Draw(DrawingContext dc, string name, int px)
        {
            switch (name)
            {
                case "folder":        Folder(dc, px, "#5A3BD6", "#9C86FF", null); break;
                case "folder-open":   Folder(dc, px, "#5A3BD6", "#9C86FF", null, open: true); break;
                case "documents":     Folder(dc, px, "#1F5FE0", "#6EA4FF", "M26 26 H74 M26 50 H74 M26 74 H58"); break;
                case "downloads":     Folder(dc, px, "#11924F", "#57D98F", "M50 14 V62 M30 44 L50 64 L70 44 M24 86 H76"); break;
                case "pictures":      Folder(dc, px, "#E2551C", "#FF9F5A", "F M12 80 L38 46 L56 66 L68 54 L88 80 Z|C 70 28 9"); break;
                case "music":         Folder(dc, px, "#D72663", "#FF7BA3", "M62 16 V68 M62 16 Q84 22 86 40|EF 50 70 14 11"); break;
                case "videos":        Folder(dc, px, "#3F2FC0", "#8576FF", "F M34 18 L82 50 L34 82 Z"); break;
                case "desktop":       Folder(dc, px, "#0B8F8A", "#4FD8CF", "M14 20 H86 V66 H14 Z M38 86 H62 M50 66 V86"); break;
                case "user":          Folder(dc, px, "#D98306", "#FFC64D", "M18 86 Q18 58 50 58 Q82 58 82 86|O 50 32 16"); break;
                case "explorer":      Folder(dc, px, "#2A4FD0", "#5F86FF", null, frontA: "#F5A70F", frontB: "#FFD45C"); break;
                case "thispc":        Card(dc, px, "#2B6BF3", "#7FB3FF", "M14 20 H86 V66 H14 Z M38 86 H62 M50 66 V86"); break;
                case "recycle-empty": Card(dc, px, "#3C9BF5", "#A6D6FF", Bin, stacked: true); break;
                case "recycle-full":  Card(dc, px, "#3C9BF5", "#A6D6FF", Bin, stacked: true, papers: true); break;
                case "network":       Card(dc, px, "#0B8F8A", "#5EE0D6", "O 50 50 34|E 50 50 15 34|M16 50 H84"); break;
                case "controlpanel":  Card(dc, px, "#34343F", "#62626F", "M20 30 H80 M20 50 H80 M20 70 H80|D 36 30 8|D 64 50 8|D 42 70 8"); break;
                case "settings":      Card(dc, px, "#34343F", "#6A6A78", "GEAR"); break;
                case "terminal":      Card(dc, px, "#0E0E11", "#34343C", "M18 30 L40 50 L18 70 M50 74 H82"); break;
                case "start":         Card(dc, px, "#1D5BEA", "#62A6FF", "START"); break;
                case "drive":         Card(dc, px, "#7C8594", "#CDD3DC", "M24 50 H50|R 12 34 76 32 10|D 72 50 5"); break;
            }
        }

        const string Bin = "M20 26 H80 M40 26 V16 H60 V26 M26 34 L32 86 H68 L74 34 M42 46 V74 M58 46 V74";

        static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);
        static Color Mix(Color a, Color b, double t) => Color.FromArgb((byte)(a.A + (b.A - a.A) * t), (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
        static Color A(Color c, byte alpha) => Color.FromArgb(alpha, c.R, c.G, c.B);
        static Brush Lin(Color a, Color b, Point s, Point e) { var g = new LinearGradientBrush(a, b, s, e); g.Freeze(); return g; }
        static readonly Color White = Colors.White;

        /// A folder: tabbed back panel, sheets of paper, frosted front panel, optional white glyph.
        static void Folder(DrawingContext dc, int px, string backA, string backB, string glyph, bool open = false, string frontA = null, string frontB = null)
        {
            Color d = C(backA), l = C(backB);
            Color fd = frontA != null ? C(frontA) : d, fl = frontB != null ? C(frontB) : l;

            // back panel with the tab
            var back = new StreamGeometry();
            using (var g = back.Open())
            {
                g.BeginFigure(new Point(20, 52), true, true);
                g.ArcTo(new Point(42, 30), new Size(22, 22), 0, false, SweepDirection.Clockwise, true, true);
                g.LineTo(new Point(94, 30), true, true);
                g.BezierTo(new Point(108, 30), new Point(110, 56), new Point(126, 56), true, true);
                g.LineTo(new Point(214, 56), true, true);
                g.ArcTo(new Point(236, 78), new Size(22, 22), 0, false, SweepDirection.Clockwise, true, true);
                g.LineTo(new Point(236, 200), true, true);
                g.ArcTo(new Point(214, 222), new Size(22, 22), 0, false, SweepDirection.Clockwise, true, true);
                g.LineTo(new Point(42, 222), true, true);
                g.ArcTo(new Point(20, 200), new Size(22, 22), 0, false, SweepDirection.Clockwise, true, true);
            }
            back.Freeze();
            dc.DrawGeometry(Lin(d, Mix(d, l, 0.55), new Point(0, 0), new Point(1, 1)), null, back);

            // paper sheets
            if (px >= 20)
            {
                double lift = open ? -16 : 0;
                for (int i = 0; i < 3; i++)
                {
                    dc.PushTransform(new RotateTransform(-7 + i * 5, 128, 120));
                    var sheet = new Rect(58 + i * 4, 66 + lift + i * 6, 140, 100);
                    dc.DrawRoundedRectangle(new SolidColorBrush(i == 2 ? White : Mix(White, C("#E6E6EE"), 0.6 - i * 0.25)), new Pen(new SolidColorBrush(Color.FromArgb(34, 0, 0, 0)), 1.5), sheet, 10, 10);
                    if (i == 2 && px >= 48)
                    {
                        var line = new Pen(new SolidColorBrush(C("#D9D9E3")), 5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                        dc.DrawLine(line, new Point(sheet.Left + 18, sheet.Top + 20), new Point(sheet.Right - 40, sheet.Top + 20));
                        dc.DrawLine(line, new Point(sheet.Left + 18, sheet.Top + 34), new Point(sheet.Right - 64, sheet.Top + 34));
                    }
                    dc.Pop();
                }
            }

            // frosted front panel
            double top = open ? 120 : 104;
            var front = new Rect(20, top, 216, 222 - top);
            dc.DrawRoundedRectangle(Lin(A(Mix(fl, White, 0.28), 0xF2), A(Mix(fd, fl, 0.35), 0xF8), new Point(0.5, 0), new Point(0.5, 1)), null, front, 22, 22);
            // soft frosted blob and top sheen, like light through glass
            var blob = new RadialGradientBrush(Color.FromArgb(70, 255, 255, 255), Color.FromArgb(0, 255, 255, 255)) { Center = new Point(0.62, 0.62), GradientOrigin = new Point(0.62, 0.62), RadiusX = 0.55, RadiusY = 0.6 };
            dc.PushClip(new RectangleGeometry(front, 22, 22));
            dc.DrawRectangle(blob, null, front);
            dc.DrawRectangle(Lin(Color.FromArgb(110, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), new Point(0.5, 0), new Point(0.5, 0.5)), null, front);
            dc.Pop();
            dc.DrawRoundedRectangle(null, new Pen(new SolidColorBrush(Color.FromArgb(120, 255, 255, 255)), px >= 48 ? 2 : 3), front, 22, 22);

            if (glyph != null)
            {
                double size = px >= 48 ? 62 : 84;
                Glyph(dc, glyph, 128, top + (222 - top) / 2 + 2, size, px >= 48 ? 10 : 13);
            }
        }

        /// A rounded glass card (optionally a stack of cards) with a centred white glyph.
        static void Card(DrawingContext dc, int px, string a, string b, string glyph, bool stacked = false, bool papers = false)
        {
            Color d = C(a), l = C(b);
            Rect main = stacked ? new Rect(24, 62, 208, 170) : new Rect(26, 26, 204, 204);
            double r = stacked ? 40 : 52;
            if (stacked)
            {
                dc.DrawRoundedRectangle(new SolidColorBrush(A(Mix(l, White, 0.35), 0x88)), null, new Rect(52, 26, 152, 60), 28, 28);
                dc.DrawRoundedRectangle(new SolidColorBrush(A(Mix(l, White, 0.15), 0xBB)), null, new Rect(38, 42, 180, 60), 32, 32);
            }
            if (papers && px >= 20)
            {
                dc.PushTransform(new RotateTransform(-8, 110, 70)); dc.DrawRoundedRectangle(Brushes.White, null, new Rect(70, 34, 90, 70), 8, 8); dc.Pop();
                dc.PushTransform(new RotateTransform(10, 150, 70)); dc.DrawRoundedRectangle(new SolidColorBrush(C("#F0F0F6")), null, new Rect(112, 40, 84, 64), 8, 8); dc.Pop();
            }
            dc.DrawRoundedRectangle(Lin(Mix(l, White, 0.1), d, new Point(0.2, 0), new Point(0.8, 1)), null, main, r, r);
            dc.PushClip(new RectangleGeometry(main, r, r));
            dc.DrawRectangle(Lin(Color.FromArgb(100, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), new Point(0.5, 0), new Point(0.5, 0.55)), null, main);
            dc.Pop();
            dc.DrawRoundedRectangle(null, new Pen(new SolidColorBrush(Color.FromArgb(110, 255, 255, 255)), px >= 48 ? 2 : 3), main, r, r);
            double size = px >= 48 ? (stacked ? 92 : 112) : (stacked ? 110 : 132);
            Glyph(dc, glyph, 128, main.Top + main.Height / 2, size, px >= 48 ? 9 : 12);
        }

        /// Draw a glyph described in a 100×100 box, centred at (cx, cy). Parts are separated by '|':
        /// a path (stroked; "F " prefix = filled), "O cx cy r" ring, "E cx cy rx ry" ellipse outline,
        /// "D cx cy r" dot, "R x y w h r" rounded box, or the special GEAR / START.
        static void Glyph(DrawingContext dc, string spec, double cx, double cy, double size, double stroke)
        {
            var brush = Brushes.White;
            var pen = new Pen(brush, stroke) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
            dc.PushTransform(new MatrixTransform(size / 100, 0, 0, size / 100, cx - size / 2, cy - size / 2));
            foreach (var raw in spec.Split('|'))
            {
                var p = raw.Trim();
                string[] n = p.Split(' ');
                double V(int i) => double.Parse(n[i], System.Globalization.CultureInfo.InvariantCulture);
                if (p == "GEAR")
                {
                    double circ = 2 * Math.PI * 34, period = circ / 8 / 16;
                    dc.DrawEllipse(null, new Pen(brush, 16) { DashCap = PenLineCap.Flat, DashStyle = new DashStyle(new[] { period * 0.5, period * 0.5 }, 0) }, new Point(50, 50), 35, 35);
                    dc.DrawEllipse(null, new Pen(brush, 14), new Point(50, 50), 25, 25);
                }
                else if (p == "START")
                {
                    foreach (var (x, y) in new[] { (14.0, 14.0), (53.0, 14.0), (14.0, 53.0), (53.0, 53.0) })
                        dc.DrawRoundedRectangle(brush, null, new Rect(x, y, 33, 33), 6, 6);
                }
                else if (p.StartsWith("O ")) dc.DrawEllipse(null, pen, new Point(V(1), V(2)), V(3), V(3));
                else if (p.StartsWith("EF ")) dc.DrawEllipse(brush, null, new Point(V(1), V(2)), V(3), V(4));
                else if (p.StartsWith("E ")) dc.DrawEllipse(null, pen, new Point(V(1), V(2)), V(3), V(4));
                else if (p.StartsWith("D ")) dc.DrawEllipse(brush, null, new Point(V(1), V(2)), V(3), V(3));
                else if (p.StartsWith("C ")) dc.DrawEllipse(brush, null, new Point(V(1), V(2)), V(3), V(3));
                else if (p.StartsWith("R ")) dc.DrawRoundedRectangle(null, pen, new Rect(V(1), V(2), V(3), V(4)), V(5), V(5));
                else if (p.StartsWith("F ")) dc.DrawGeometry(brush, new Pen(brush, stroke * 0.6) { LineJoin = PenLineJoin.Round }, Geometry.Parse(p.Substring(2)));
                else dc.DrawGeometry(null, pen, Geometry.Parse(p));
            }
            dc.Pop();
        }
    }
}
