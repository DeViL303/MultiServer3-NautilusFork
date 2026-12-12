#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using Nautilus2027.Formats.Home;

// Sprite sheets (flipbooks) for the EFX particle preview. Many Home effects (flames, smoke, explosions, coins) draw each
// particle with one cell of a texture laid out as a grid of frames, picked by the AnimatedTexture node (frame by age) or
// at random per particle. Drawing the whole texture on every particle shows the full grid on each sprite, so the preview
// works out the grid: from the texture itself (the empty gutters between frames, and every cell holding something) and,
// when the picture alone can't tell, from whole numbers in the AnimatedTexture node's settings (its layout isn't in the
// eboot's debug info: it runs on the SPUs).
namespace Nautilus2027.Formats
{
    public static class EfxSpriteSheet
    {
        private static readonly int[] Counts = { 1, 2, 3, 4, 5, 6, 7, 8, 10, 12, 16 };

        /// <summary>How much "something" each pixel holds: alpha where the image has see-through parts, else brightness.</summary>
        private static float[] Energy(RgbaImage img, out bool usesAlpha)
        {
            int n = img.Width * img.Height;
            var d = img.Data;
            int seeThrough = 0;
            for (int i = 0; i < n; i++) if (d[4 * i + 3] < 250) seeThrough++;
            usesAlpha = seeThrough > n / 50;
            var e = new float[n];
            for (int i = 0; i < n; i++)
            {
                int o = 4 * i;
                float lum = Math.Max(d[o], Math.Max(d[o + 1], d[o + 2])) / 255f;
                e[i] = usesAlpha ? d[o + 3] / 255f * (0.25f + 0.75f * lum) : lum;
            }
            return e;
        }

        private static bool SeamsEmpty(float[] profile, int n)
        {
            if (n <= 1) return true;
            int len = profile.Length;
            if (len / n < 6) return false;
            double mean = profile.Average();
            if (mean <= 1e-6) return false;
            for (int k = 1; k < n; k++)
            {
                double pos = (double)k * len / n;
                int a = (int)Math.Floor(pos - 1), b = (int)Math.Ceiling(pos);
                double band = 0; int cnt = 0;
                for (int x = Math.Max(0, a); x <= Math.Min(len - 1, b); x++) { band += profile[x]; cnt++; }
                if (cnt == 0 || band / cnt > 0.12 * mean) return false;
            }
            return true;
        }

        /// <summary>Grid of the frames in a sprite sheet, or (1, 1) when the texture is one picture.</summary>
        public static (int Cols, int Rows) Detect(RgbaImage img)
        {
            if (img == null || img.Width < 16 || img.Height < 16) return (1, 1);
            int w = img.Width, h = img.Height;
            var e = Energy(img, out _);
            var col = new float[w];
            var row = new float[h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++) { float v = e[y * w + x]; col[x] += v / h; row[y] += v / w; }
            var colOk = Counts.Where(c => SeamsEmpty(col, c)).ToList();
            var rowOk = Counts.Where(r => SeamsEmpty(row, r)).ToList();
            var pairs = new List<(int, int)>();
            foreach (int c in colOk) foreach (int r in rowOk) pairs.Add((c, r));
            // frames that touch their neighbours one way (a flame's base sits on the bottom of its cell): square cells,
            // with the count the other way taken from the clear gaps
            foreach (int c in colOk.Where(c => c > 1))
            {
                int r = (int)Math.Round((double)c * h / w);
                if (r >= 1 && Math.Abs((double)c * h / w - r) < 0.05) pairs.Add((c, r));
            }
            foreach (int r in rowOk.Where(r => r > 1))
            {
                int c = (int)Math.Round((double)r * w / h);
                if (c >= 1 && Math.Abs((double)r * w / h - c) < 0.05) pairs.Add((c, r));
            }
            (int, int) best = (1, 1);
            foreach (var (c, r) in pairs.Distinct())
                {
                    if (c * r < 2 || c * r <= best.Item1 * best.Item2) continue;
                    double cellAspect = ((double)w / c) / ((double)h / r);
                    if (cellAspect < 0.5 || cellAspect > 2) continue;
                    if (CellsFilled(e, w, h, c, r)) best = (c, r);
                }
            return best;
        }

        /// <summary>The first frame holds something, at least half the cells do, and each filled cell's content sits inside it.</summary>
        private static bool CellsFilled(float[] e, int w, int h, int c, int r)
        {
            var sum = new double[c * r];
            for (int y = 0; y < h; y++)
            {
                int cy = Math.Min(r - 1, y * r / h);
                for (int x = 0; x < w; x++) sum[cy * c + Math.Min(c - 1, x * c / w)] += e[y * w + x];
            }
            double max = sum.Max();
            if (max <= 0) return false;
            int filled = sum.Count(s => s > 0.15 * max);
            return sum[0] > 0.15 * max && filled >= Math.Max(2, (c * r + 1) / 2);
        }

        /// <summary>
        /// The grid in an AnimatedTexture node's settings. Home's effects store it as one word of four bytes - columns, rows,
        /// frame count, mode (HOVERBLAST: 2, 2, 4, 1) - after a float that is the playback rate (1 = once over a particle's
        /// life). Whole numbers in a row (columns, rows, frames) are taken too.
        /// </summary>
        public static (int Cols, int Rows, int Frames, double Rate)? FromSettings(IEnumerable<float> words)
        {
            var w = words?.ToList() ?? new List<float>();
            for (int i = 0; i < w.Count; i++)
            {
                uint bits = (uint)BitConverter.SingleToInt32Bits(w[i]);
                int b0 = (int)(bits >> 24), b1 = (int)(bits >> 16) & 255, b2 = (int)(bits >> 8) & 255;
                if (b0 >= 1 && b1 >= 1 && b0 <= 16 && b1 <= 16 && b0 * b1 >= 2 && b2 >= 1 && b2 <= b0 * b1)
                {
                    double rate = i > 0 && float.IsFinite(w[i - 1]) && w[i - 1] > 0 && w[i - 1] < 100 ? w[i - 1] : 1;
                    return (b0, b1, b2, rate);
                }
            }
            var ints = new List<int>();
            foreach (float f in w)
            {
                int bits = BitConverter.SingleToInt32Bits(f);
                if (bits >= 1 && bits <= 256) ints.Add(bits);                       // stored as an integer
                else if (f >= 1 && f <= 64 && Math.Abs(f - Math.Round(f)) < 1e-4) ints.Add((int)Math.Round(f));
                else ints.Add(0);
            }
            for (int i = 0; i + 1 < ints.Count; i++)
            {
                int a = ints[i], b = ints[i + 1];
                if (a < 1 || b < 1 || a > 16 || b > 16 || a * b < 2) continue;
                int frames = i + 2 < ints.Count && ints[i + 2] >= 1 && ints[i + 2] <= a * b ? ints[i + 2] : a * b;
                return (a, b, frames, 1);
            }
            return null;
        }

        /// <summary>The part of an image inside a UV box (u0, v0, u1, v1), or the image itself for the whole box.</summary>
        public static RgbaImage Crop(RgbaImage img, float[] uv)
        {
            if (img == null || uv == null || (uv[0] <= 0 && uv[1] <= 0 && uv[2] >= 1 && uv[3] >= 1)) return img;
            int x0 = Math.Clamp((int)Math.Round(uv[0] * img.Width), 0, img.Width - 1), y0 = Math.Clamp((int)Math.Round(uv[1] * img.Height), 0, img.Height - 1);
            int x1 = Math.Clamp((int)Math.Round(uv[2] * img.Width), x0 + 1, img.Width), y1 = Math.Clamp((int)Math.Round(uv[3] * img.Height), y0 + 1, img.Height);
            var o = new RgbaImage(x1 - x0, y1 - y0);
            for (int y = y0; y < y1; y++) Buffer.BlockCopy(img.Data, 4 * (y * img.Width + x0), o.Data, 4 * ((y - y0) * o.Width), 4 * o.Width);
            return o;
        }

        /// <summary>
        /// The grid to use. With an AnimatedTexture node its own grid wins (when it fits the picture's shape); otherwise the
        /// grid seen in the picture (frames picked at random per particle).
        /// </summary>
        public static (int Cols, int Rows, int Frames, string From) Choose(RgbaImage img, bool animated, IEnumerable<float> nodeWords)
        {
            var hint = animated && nodeWords != null ? FromSettings(nodeWords) : null;
            if (hint.HasValue && img != null)
            {
                var (c, r, f, _) = hint.Value;
                double cellAspect = ((double)img.Width / c) / ((double)img.Height / r);
                if (cellAspect >= 0.25 && cellAspect <= 4) return (c, r, Math.Min(f, c * r), "AnimatedTexture settings");
            }
            var seen = Detect(img);
            if (seen.Cols * seen.Rows > 1) return (seen.Cols, seen.Rows, seen.Cols * seen.Rows, "texture");
            return (1, 1, 1, null);
        }

        /// <summary>UV box (u0, v0, u1, v1; v = 0 at the top) of a frame, pulled in half a texel so neighbours don't bleed.</summary>
        public static float[] FrameUv(int frame, int cols, int rows, int w, int h)
        {
            int n = Math.Max(1, cols * rows);
            frame = ((frame % n) + n) % n;
            int cx = frame % cols, cy = frame / cols;
            float du = 0.5f / Math.Max(1, w), dv = 0.5f / Math.Max(1, h);
            return new[] { (float)cx / cols + du, (float)cy / rows + dv, (float)(cx + 1) / cols - du, (float)(cy + 1) / rows - dv };
        }

        /// <summary>
        /// A texture with no see-through parts and a dark background is drawn added onto the scene in game (fire, glows,
        /// sparks). The preview only blends, so its alpha is made from its brightness: black disappears instead of
        /// showing as a square.
        /// </summary>
        public static RgbaImage AdditiveToAlpha(RgbaImage img, out bool changed)
        {
            changed = false;
            if (img == null) return null;
            int n = img.Width * img.Height;
            var d = img.Data;
            for (int i = 0; i < n; i++) if (d[4 * i + 3] < 250) return img;
            // the border is dark: an additive texture
            double border = 0; int cnt = 0;
            for (int x = 0; x < img.Width; x++)
                foreach (int y in new[] { 0, img.Height - 1 })
                {
                    int o = 4 * (y * img.Width + x);
                    border += Math.Max(d[o], Math.Max(d[o + 1], d[o + 2])); cnt++;
                }
            for (int y = 0; y < img.Height; y++)
                foreach (int x in new[] { 0, img.Width - 1 })
                {
                    int o = 4 * (y * img.Width + x);
                    border += Math.Max(d[o], Math.Max(d[o + 1], d[o + 2])); cnt++;
                }
            if (cnt == 0 || border / cnt > 40) return img;
            var outI = img.Clone();
            var od = outI.Data;
            for (int i = 0; i < n; i++)
            {
                int o = 4 * i;
                int m = Math.Max(od[o], Math.Max(od[o + 1], od[o + 2]));
                if (m == 0) { od[o + 3] = 0; continue; }
                od[o] = (byte)Math.Min(255, od[o] * 255 / m);
                od[o + 1] = (byte)Math.Min(255, od[o + 1] * 255 / m);
                od[o + 2] = (byte)Math.Min(255, od[o + 2] * 255 / m);
                od[o + 3] = (byte)m;
            }
            changed = true;
            return outI;
        }
    }
}
