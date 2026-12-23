#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using Nautilus2027.Formats;

namespace Nautilus2027
{
    /// <summary>
    /// A rough front view of an avatar's face, build and height, drawn from its settings so the sliders have something to act on
    /// while editing. It isn't the game's model: depth settings can't be seen from the front, and hair is a stand-in shape.
    /// </summary>
    public sealed class AvatarSketch : FrameworkElement
    {
        /// <summary>Skin tone 0-11, dark to light. Measured from the pictures of the game's own preset avatars (0 and 1 continue the line).</summary>
        public static readonly Color[] SkinTones = new[]
        {
            0x3E2411, 0x4B2D16, 0x58361A, 0x633D1D, 0x784E2A, 0x8A5C40, 0x966B4A, 0xAA7A4B, 0xBC8B58, 0xCB9860, 0xE4AE78, 0xF2BB86,
        }.Select(Rgb).ToArray();

        private AvatarFile _a;
        private bool _beard, _bald, _hat;

        /// <summary>Shows this avatar as it is now (call again after changing it).</summary>
        public void Show(AvatarFile a, bool beard, bool bald, bool hat)
        {
            _a = a; _beard = beard; _bald = bald; _hat = hat;
            InvalidateVisual();
        }

        private static Color Rgb(int v) => Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v);
        private static Color Mix(Color a, Color b, double t)
        {
            t = Math.Max(0, Math.Min(1, t));
            return Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
        }
        private static Color Alpha(Color c, double a) => Color.FromArgb((byte)(255 * Math.Max(0, Math.Min(1, a))), c.R, c.G, c.B);
        private static Brush B(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
        private static Pen P(Color c, double w) { var p = new Pen(B(c), w) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }; p.Freeze(); return p; }

        private double V(int id) => Math.Max(-1.28, Math.Min(1.28, _a.Get(id) / 100.0));
        private Color C(int id) { var (r, g, b) = _a.GetColour(id); return Color.FromRgb(r, g, b); }

        /// <summary>A smooth line through the points (Catmull-Rom).</summary>
        private static Geometry Smooth(IList<Point> p, bool closed)
        {
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                int n = p.Count;
                Point At(int i) => closed ? p[(i % n + n) % n] : p[Math.Max(0, Math.Min(n - 1, i))];
                c.BeginFigure(p[0], closed, closed);
                for (int i = 0; i < (closed ? n : n - 1); i++)
                {
                    Point a = At(i - 1), b = At(i), d = At(i + 1), e = At(i + 2);
                    c.BezierTo(b + (d - a) / 6, d - (e - b) / 6, d, true, true);
                }
            }
            g.Freeze();
            return g;
        }

        private static Point Pt(double x, double y) => new Point(x, y);

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            dc.DrawRoundedRectangle(B(Rgb(0x181818)), null, new Rect(0, 0, w, h), 4, 4);
            if (_a == null || w < 40 || h < 40) return;
            dc.PushClip(new RectangleGeometry(new Rect(0, 0, w, h), 4, 4));
            double side = Math.Min(92, w * 0.3);
            double k = Math.Min((w - side) / 175, h / 205);
            dc.PushTransform(new MatrixTransform(k, 0, 0, k, (w - side) / 2, h * 0.485));
            DrawHead(dc);
            dc.Pop();
            dc.PushTransform(new TranslateTransform(w - side, 0));
            DrawBody(dc, side, h);
            dc.Pop();
            dc.Pop();
        }

        private void DrawHead(DrawingContext dc)
        {
            bool female = _a.IsFemale;
            Color skin = SkinTones[Math.Max(0, Math.Min(11, _a.Get(0)))], shade = Mix(skin, Colors.Black, 0.28), light = Mix(skin, Colors.White, 0.12);
            Color hair = C(82);

            // ------------ shape
            double all = 1 + 0.06 * V(20), hw = (female ? 45 : 48) * (1 + 0.14 * V(11)) * all, hh = (1 + 0.12 * V(12)) * all;
            double cx = 5 * V(45), cy = -4 * V(46), fx = 5 * V(47), fy = -4 * V(48);
            double top = -72 * (1 + 0.07 * V(14)) * hh + cy;
            double cran = hw * (0.96 + 0.12 * V(13)), fore = hw * (1.0 + 0.10 * V(75)), cheek = hw * (0.99 + 0.10 * V(25) + 0.07 * V(74) + 0.07 * V(80));
            double cheekY = (13 - 7 * V(26)) * hh, jowl = hw * ((female ? 0.72 : 0.79) + 0.17 * V(33) + 0.04 * V(81)), jowlY = (39 - 7 * V(34)) * hh;
            double chin = hw * ((female ? 0.30 : 0.38) + 0.15 * V(39)), chinY = (64 - 9 * V(40)) * hh + 3 * V(41), jx = 7 * V(55), jy = -5 * V(56);

            var right = new List<Point>
            {
                Pt(cran * 0.55, top * 0.95), Pt(cran * 0.93, top * 0.66), Pt(fore, -20 * hh), Pt(cheek, cheekY), Pt(jowl, jowlY), Pt(chin, chinY * 0.955),
            };
            Point Shift(Point p)
            {
                double t = (p.Y - top) / (chinY - top);       // cranium moves at the top, chin at the bottom, face in between
                double up = Math.Max(0, 1 - t * 2.2), low = Math.Max(0, t * 2.4 - 1.4), mid = 1 - up - low;
                return Pt(p.X + cx * up + fx * mid + jx * low, p.Y + fy * mid + jy * low);
            }
            var outline = new List<Point> { Shift(Pt(0, top)) };
            outline.AddRange(right.Select(Shift));
            outline.Add(Shift(Pt(0, chinY)));
            outline.AddRange(right.AsEnumerable().Reverse().Select(p => Shift(Pt(-p.X, p.Y))));
            var face = Smooth(outline, true);

            // ------------ long hair behind, neck and shoulders
            if (!_bald && female)
                dc.DrawGeometry(B(Mix(hair, Colors.Black, 0.35)), null, Smooth(new List<Point>
                {
                    Pt(cx, top - 7), Pt(hw * 1.12, top * 0.6), Pt(hw * 1.22, 0), Pt(hw * 1.18, 52), Pt(hw * 0.75, 76), Pt(-hw * 0.75, 76), Pt(-hw * 1.18, 52), Pt(-hw * 1.22, 0), Pt(-hw * 1.12, top * 0.6),
                }, true));
            double nw = (female ? 19 : 25) * (1 + 0.28 * V(43) + 0.10 * V(9)), nb = chinY + jy + 22 * (1 + 0.55 * V(44)), sw = (female ? 62 : 74) * (1 + 0.16 * V(9));
            dc.DrawGeometry(B(Rgb(0x3A3F48)), null, Smooth(new List<Point>
            {
                Pt(-sw, 190), Pt(-sw, nb + 30), Pt(-sw * 0.72, nb + 12), Pt(-nw * 1.1, nb), Pt(0, nb + 7), Pt(nw * 1.1, nb), Pt(sw * 0.72, nb + 12), Pt(sw, nb + 30), Pt(sw, 190),
            }, true));
            dc.DrawGeometry(B(Mix(skin, Colors.Black, 0.16)), null, Smooth(new List<Point>
            {
                Pt(-nw, 36), Pt(-nw, nb - 8), Pt(-nw * 1.15, nb + 1), Pt(0, nb + 9), Pt(nw * 1.15, nb + 1), Pt(nw, nb - 8), Pt(nw, 36),
            }, true));
            Wrinkle(dc, 62, shade, 1.2, Pt(-nw * 0.8, chinY + jy + 9), Pt(0, chinY + jy + 12), Pt(nw * 0.8, chinY + jy + 9));
            Wrinkle(dc, 62, shade, 1.2, Pt(-nw * 0.7, chinY + jy + 16), Pt(0, chinY + jy + 19), Pt(nw * 0.7, chinY + jy + 16));
            if (V(42) > 0)
                dc.DrawGeometry(B(Mix(skin, Colors.Black, 0.10)), P(Alpha(shade, 0.5), 1), Smooth(new List<Point>
                {
                    Pt(-chin * 1.5 + jx, chinY - 8), Pt(-chin + jx, chinY + jy + 4 + 8 * V(42)), Pt(jx, chinY + jy + 5 + 11 * V(42)), Pt(chin + jx, chinY + jy + 4 + 8 * V(42)), Pt(chin * 1.5 + jx, chinY - 8),
                }, true));

            // ------------ ears
            double es = 12 * (1 + 0.35 * V(28)), ex = hw * 0.97 + 3 + 4 * V(27) + 1.5 * V(79), ey = 1 - 7 * V(78);
            foreach (int s in new[] { -1, 1 })
            {
                double x = s * ex + fx + 5 * V(51) * (s < 0 ? 1 : 0.4), y = ey - 5 * V(52) * s + fy;
                dc.PushTransform(new RotateTransform(s * (8 + 14 * V(27)), x, y));
                dc.DrawEllipse(B(Mix(skin, Colors.Black, 0.08)), P(Alpha(shade, 0.55), 1), Pt(x, y), es * (0.52 + 0.18 * V(27)), es);
                dc.DrawEllipse(B(Alpha(shade, 0.45)), null, Pt(x + s * 0.5, y), es * 0.25, es * 0.55);
                dc.Pop();
            }

            // ------------ face
            dc.DrawGeometry(B(skin), P(Alpha(shade, 0.5), 1), face);
            dc.PushClip(face);
            Glow(dc, light, 0.35, Pt(fx, -30), hw * 0.7, 34);
            Glow(dc, shade, 0.22, Pt(-hw * 0.95 + fx, 32), hw * 0.42, 34);
            Glow(dc, shade, 0.22, Pt(hw * 0.95 + fx, 32), hw * 0.42, 34);

            double eyeX = 20 * (1 + 0.24 * V(21)), eyeY = -6 - 7 * V(22), eyeS = 9 * (1 + 0.32 * V(24)), nx = 6 * V(57) + fx, ny = -4 * V(58) + fy;
            double lx = 6 * V(53) + fx, ly = 37 - 6 * V(36) - 5 * V(54) + fy;

            // blusher, freckles, beard, dark under the eyes
            foreach (int s in new[] { -1, 1 })
            {
                Glow(dc, C(103), 0.75 * V(69), Pt(s * hw * 0.58 + fx, cheekY + 3), hw * 0.30, 13);
                Glow(dc, Mix(shade, Rgb(0x40203A), 0.4), 0.8 * V(64), Pt(s * eyeX + fx, eyeY + eyeS * 0.8), eyeS * 1.35, 6);
            }
            if (V(59) > 0)
            {
                var spot = B(Alpha(Mix(skin, Rgb(0x5A2A10), 0.6), 0.75 * V(59)));
                var rng = new Random(7);
                for (int i = 0; i < 46; i++)
                    dc.DrawEllipse(spot, null, Pt((rng.NextDouble() * 2 - 1) * hw * 0.72 + fx, cheekY - 11 + rng.NextDouble() * 21), 0.7 + rng.NextDouble() * 0.7, 0.8);
            }
            if (_beard)
                dc.DrawGeometry(B(Alpha(C(91), 0.75)), null, Geometry.Combine(Smooth(new List<Point>
                {
                    Pt(-hw * 1.2, 18), Pt(-hw * 0.62, 32), Pt(lx - 15, ly - 9), Pt(lx, ly - 10), Pt(lx + 15, ly - 9), Pt(hw * 0.62, 32), Pt(hw * 1.2, 18), Pt(hw * 1.2, 95), Pt(-hw * 1.2, 95),
                }, true), new EllipseGeometry(Pt(lx, ly), 16 * (1 + 0.3 * V(35)), 6), GeometryCombineMode.Exclude, null));

            // wrinkles
            for (int i = 0; i < 3; i++) Wrinkle(dc, 63, shade, 1.3, Pt(-hw * 0.5 + fx, -37 - i * 6), Pt(fx, -39 - i * 6), Pt(hw * 0.5 + fx, -37 - i * 6));
            foreach (int s in new[] { -1, 1 })
            {
                for (int i = -1; i <= 1; i++) Wrinkle(dc, 60, shade, 1.1, Pt(s * (eyeX + eyeS * 1.15) + fx, eyeY + i * 2.5), Pt(s * (eyeX + eyeS * 1.5) + fx, eyeY + i * 4), Pt(s * (eyeX + eyeS * 1.85) + fx, eyeY + i * 6));
                Wrinkle(dc, 61, shade, 1.5, Pt(s * 11 + nx, 20), Pt(s * 17 + lx, ly - 7), Pt(s * 19 + lx, ly + 3));
                Wrinkle(dc, 61, shade, 1.1, Pt(s * 16 + lx, ly + 4), Pt(s * 15 + lx, ly + 9), Pt(s * 11 + lx, ly + 13));
            }
            dc.DrawLine(P(Alpha(shade, 0.35), 1.4), Pt(jx - 4, chinY + jy - 9), Pt(jx + 4, chinY + jy - 9));

            // ------------ eyes and brows
            Color[] iris = { Rgb(0x5B3A1E), Rgb(0x4C7FA8), Rgb(0x5C8A4A), Rgb(0x8A6A32), Rgb(0x6E7B86), Rgb(0x2E1D12) };
            foreach (int s in new[] { -1, 1 })
            {
                double x = s * eyeX + fx + 5 * V(49), y = eyeY + fy + 5 * V(50) * s;
                double tilt = -s * 12 * V(23), droop = 3.5 * V(76), lid = Math.Max(0, 0.18 + 0.42 * V(77));
                dc.PushTransform(new RotateTransform(tilt, x, y));
                Point inner = Pt(x - s * eyeS, y + 1), outer = Pt(x + s * eyeS, y - 0.5 + droop);
                Point up = Pt(x, y - eyeS * 0.62), down = Pt(x, y + eyeS * 0.50);
                Glow(dc, C(100), 0.95 * V(67), Pt(x, y - eyeS * 0.65), eyeS * 1.35, eyeS * 0.85);
                var eye = Smooth(new List<Point> { inner, up, outer, down }, true);
                dc.DrawGeometry(B(Rgb(0xF2EFEA)), null, eye);
                dc.PushClip(eye);
                dc.DrawEllipse(B(iris[Math.Max(0, Math.Min(5, _a.Get(66)))]), P(Rgb(0x1A1410), 0.8), Pt(x, y - 0.3), eyeS * 0.44, eyeS * 0.44);
                dc.DrawEllipse(Brushes.Black, null, Pt(x, y - 0.3), eyeS * 0.2, eyeS * 0.2);
                dc.DrawEllipse(Brushes.White, null, Pt(x + 1.4, y - 2), 1.1, 1.1);
                dc.DrawRectangle(B(Mix(skin, Colors.Black, 0.12)), null, new Rect(x - eyeS * 1.2, y - eyeS * 1.2, eyeS * 2.4, eyeS * (0.58 + 0.55 * lid)));
                dc.Pop();
                dc.DrawGeometry(null, P(Rgb(0x2A1C14), 1.3), Smooth(new List<Point> { inner, up, outer }, false));
                dc.DrawGeometry(null, P(Alpha(shade, 0.7), 0.8), Smooth(new List<Point> { inner, down, outer }, false));
                if (V(68) > 0)
                {
                    var line = P(Alpha(C(97), V(68)), 2.6);
                    dc.DrawGeometry(null, line, Smooth(new List<Point> { inner, up, outer, Pt(outer.X + s * 3, outer.Y - 2) }, false));
                    dc.DrawGeometry(null, P(Alpha(C(97), 0.7 * V(68)), 1.4), Smooth(new List<Point> { inner, down, outer }, false));
                }
                dc.Pop();

                // brow: the four styles differ in thickness and arch
                double[] thick = { 2.4, 3.4, 4.6, 3.0 }, arch = { 2.5, 3.5, 2.5, 5.0 };
                int style = Math.Max(0, Math.Min(3, _a.Get(65)));
                double bw = 12.5 * (1 + 0.28 * V(15)), by = eyeY + fy - eyeS * 0.7 - 7 - 5 * V(16) + 1.5 * V(18), bx = s * eyeX * 1.02 + fx;
                dc.PushTransform(new RotateTransform(-s * 14 * V(17), bx, by));
                dc.DrawGeometry(null, P(Alpha(C(94), 0.95), thick[style] * (female ? 0.8 : 1)), Smooth(new List<Point> { Pt(bx - s * bw, by + 1.5), Pt(bx + s * bw * 0.25, by - arch[style] * 0.6), Pt(bx + s * bw, by + 1.5) }, false));
                dc.Pop();
            }

            // ------------ nose
            double nW = (female ? 6.6 : 8) * (1 + 0.42 * V(29)), nY = 18 - 5 * V(30) + 5 * V(32) + ny, tip = 2.4 * V(31);
            dc.DrawGeometry(null, P(Alpha(shade, 0.55), 1.4), Smooth(new List<Point> { Pt(nx - nW * 0.45 - 1, eyeY + 4), Pt(nx - nW * 0.5, nY - 11), Pt(nx - nW, nY - 2), Pt(nx - nW * 0.6, nY + 2.5) }, false));
            dc.DrawGeometry(null, P(Alpha(shade, 0.8), 1.6), Smooth(new List<Point> { Pt(nx - nW * 0.6, nY + 2.5), Pt(nx, nY + 4 - tip), Pt(nx + nW * 0.6, nY + 2.5), Pt(nx + nW, nY - 2) }, false));
            foreach (int s in new[] { -1, 1 }) dc.DrawEllipse(B(Alpha(Mix(skin, Colors.Black, 0.65), 0.8)), null, Pt(nx + s * nW * 0.45, nY + 1.6 - tip * 0.6), nW * 0.22, 0.9 + 0.5 * Math.Max(0, V(31)));
            Glow(dc, light, 0.5, Pt(nx, nY - 5), nW * 0.4, 8);

            // ------------ mouth
            double mw = (female ? 13.5 : 15) * (1 + 0.32 * V(35)), full = (female ? 4.4 : 3.5) * (1 + 0.6 * V(38) + 0.15 * V(37));
            Color lip = Mix(Mix(skin, Rgb(0xA03A3A), 0.42), C(88), V(70));
            var upper = Smooth(new List<Point> { Pt(lx - mw, ly), Pt(lx - mw * 0.35, ly - full * 0.95), Pt(lx, ly - full * 0.65), Pt(lx + mw * 0.35, ly - full * 0.95), Pt(lx + mw, ly), Pt(lx, ly + 0.8) }, true);
            var lower = Smooth(new List<Point> { Pt(lx - mw, ly), Pt(lx, ly + 0.6), Pt(lx + mw, ly), Pt(lx + mw * 0.45, ly + full * 1.15), Pt(lx, ly + full * 1.35), Pt(lx - mw * 0.45, ly + full * 1.15) }, true);
            dc.DrawGeometry(B(Mix(lip, Colors.Black, 0.15)), null, upper);
            dc.DrawGeometry(B(lip), null, lower);
            if (V(71) > 0) Glow(dc, Colors.White, 0.65 * V(71), Pt(lx, ly + full * 0.75), mw * 0.42, full * 0.4);
            dc.DrawGeometry(null, P(Alpha(Mix(lip, Colors.Black, 0.7), 0.9), 1), Smooth(new List<Point> { Pt(lx - mw, ly), Pt(lx, ly + 0.7), Pt(lx + mw, ly) }, false));
            dc.Pop();

            // ------------ hair on top (a stand-in: the hair itself is a clothing item)
            if (!_bald)
            {
                double hx = cx, line = top * (female ? 0.52 : 0.62) + 5 * V(72);
                dc.DrawGeometry(B(hair), P(Alpha(Mix(hair, Colors.Black, 0.5), 0.6), 1), Smooth(new List<Point>
                {
                    Pt(hx, top - 8), Pt(cran * 0.72 + hx, top * 0.93 - 3), Pt(hw * 1.07 + hx * 0.5, top * 0.50), Pt(hw * 1.04, -13 * hh), Pt(hw * 0.90, -26 * hh),
                    Pt(hw * 0.60, line + 2), Pt(hw * 0.05, line - 4), Pt(-hw * 0.60, line + 4), Pt(-hw * 0.90, -26 * hh), Pt(-hw * 1.04, -13 * hh), Pt(-hw * 1.07 + hx * 0.5, top * 0.50), Pt(-cran * 0.72 + hx, top * 0.93 - 3),
                }, true));
                Glow(dc, Mix(hair, Colors.White, 0.35), 0.35, Pt(hx - hw * 0.2, top * 0.88), hw * 0.45, 8);
            }
            if (_hat)
                dc.DrawGeometry(B(Rgb(0x4A5563)), P(Rgb(0x2B323B), 1), Smooth(new List<Point>
                {
                    Pt(cx, top - 14), Pt(cran * 0.78 + cx, top * 0.98 - 5), Pt(hw * 1.10, top * 0.60), Pt(hw * 0.6, top * 0.55), Pt(0, top * 0.52), Pt(-hw * 0.6, top * 0.55), Pt(-hw * 1.10, top * 0.60), Pt(-cran * 0.78 + cx, top * 0.98 - 5),
                }, true));
        }

        private void Wrinkle(DrawingContext dc, int id, Color c, double width, params Point[] p)
        {
            if (V(id) > 0) dc.DrawGeometry(null, P(Alpha(c, 0.85 * V(id)), width), Smooth(p, false));
        }

        private static void Glow(DrawingContext dc, Color c, double strength, Point at, double rx, double ry)
        {
            if (strength <= 0) return;
            var b = new RadialGradientBrush(Alpha(c, strength), Alpha(c, 0));
            b.Freeze();
            dc.DrawEllipse(b, null, at, rx, ry);
        }

        private void DrawBody(DrawingContext dc, double w, double h)
        {
            bool female = _a.IsFemale;
            double fat = V(9), tall = V(10), floor = h - 24, full = (h - 52) * (female ? 0.87 : 0.92) * (1 + 0.09 * tall), top = floor - full, cx = w / 2, u = full / 100;
            Color skin = SkinTones[Math.Max(0, Math.Min(11, _a.Get(0)))];
            var dash = new Pen(B(Rgb(0x3A3A3A)), 1) { DashStyle = new DashStyle(new double[] { 3, 3 }, 0) };
            double mark = floor - (h - 52) * (female ? 0.87 : 0.92);
            dc.DrawLine(dash, Pt(4, mark), Pt(w - 6, mark));
            dc.DrawLine(P(Rgb(0x3A3A3A), 1), Pt(4, floor), Pt(w - 6, floor));
            double g = 1 + 0.34 * fat, belly = Math.Max(0, fat) * 3.5;
            double sh = (female ? 10.5 : 13.5) * (1 + 0.16 * fat) * u, waist = ((female ? 7 : 9.5) * g + belly) * u, hip = (female ? 11 : 9.8) * (1 + 0.26 * fat) * u, leg = 5 * g * u;
            var cloth = B(Rgb(0x55606E)); var trousers = B(Rgb(0x343A43));
            foreach (int s in new[] { -1, 1 })
            {
                dc.DrawLine(P(Rgb(0x343A43), leg * 1.7), Pt(cx + s * hip * 0.52, floor - 46 * u), Pt(cx + s * hip * 0.62, floor - 4 * u));
                dc.DrawLine(P(Rgb(0x55606E), 4.6 * g * u), Pt(cx + s * sh * 0.92, top + 21 * u), Pt(cx + s * (sh + 3.5 * u + belly * u * 0.6), top + 38 * u));
                dc.DrawLine(P(skin, 3.6 * g * u), Pt(cx + s * (sh + 3.5 * u + belly * u * 0.6), top + 38 * u), Pt(cx + s * (sh + 4.5 * u + belly * u * 0.6), top + 51 * u));
            }
            dc.DrawGeometry(trousers, null, Smooth(new List<Point> { Pt(cx - waist, floor - 58 * u), Pt(cx - hip, floor - 48 * u), Pt(cx, floor - 42 * u), Pt(cx + hip, floor - 48 * u), Pt(cx + waist, floor - 58 * u) }, true));
            dc.DrawRectangle(B(skin), null, new Rect(cx - 2.6 * g * u, top + 11 * u, 5.2 * g * u, 8 * u));
            dc.DrawGeometry(cloth, null, Smooth(new List<Point> { Pt(cx, top + 16 * u), Pt(cx + sh, top + 19 * u), Pt(cx + sh * 0.92, top + 30 * u), Pt(cx + waist, top + 42 * u), Pt(cx + hip * 0.98, top + 51 * u), Pt(cx, top + 53 * u), Pt(cx - hip * 0.98, top + 51 * u), Pt(cx - waist, top + 42 * u), Pt(cx - sh * 0.92, top + 30 * u), Pt(cx - sh, top + 19 * u) }, true));
            dc.DrawEllipse(B(skin), null, Pt(cx, top + 7 * u), 5.2 * u, 7 * u);
            if (!_bald) dc.DrawGeometry(B(C(82)), null, Geometry.Combine(new EllipseGeometry(Pt(cx, top + 6.4 * u), 5.8 * u, 7.4 * u), new RectangleGeometry(new Rect(cx - 9 * u, top + 5 * u, 18 * u, 20 * u)), GeometryCombineMode.Exclude, null));
            var label = new FormattedText($"Height {_a.Get(10):+0;-0;0}   Build {_a.Get(9):+0;-0;0}", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 9, B(Rgb(0x9A9A9A)), 1.0);
            dc.DrawText(label, Pt(cx - label.Width / 2, floor + 5));
        }
    }
}
