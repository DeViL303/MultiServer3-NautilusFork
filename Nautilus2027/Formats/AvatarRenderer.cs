#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Nautilus2027.Formats.Home;

namespace Nautilus2027.Formats
{
    /// <summary>A texture with its smaller versions, sampled in linear light.</summary>
    internal sealed class AvatarTexture
    {
        public int Width, Height;
        public bool HasHoles;
        private readonly List<(int W, int H, byte[] D)> _mips = new List<(int, int, byte[])>();

        internal static readonly float[] ToLinear = MakeLinear();
        private static float[] MakeLinear() { var t = new float[256]; for (int i = 0; i < 256; i++) t[i] = (float)Math.Pow(i / 255.0, 2.2); return t; }

        public AvatarTexture(RgbaImage img) { Set(img.Width, img.Height, img.Data); }
        public AvatarTexture(int w, int h, byte[] rgba) { Set(w, h, rgba); }

        public byte[] Pixels => _mips[0].D;

        /// <summary>Replaces the picture (same size or not).</summary>
        public void Set(int w, int h, byte[] rgba)
        {
            Width = w; Height = h;
            _mips.Clear();
            _mips.Add((w, h, rgba));
            HasHoles = false;
            for (int i = 3; i < rgba.Length; i += 4) if (rgba[i] < 250) { HasHoles = true; break; }
            while (w > 4 && h > 4)
            {
                int nw = w / 2, nh = h / 2;
                var s = _mips[_mips.Count - 1].D;
                var d = new byte[nw * nh * 4];
                for (int y = 0; y < nh; y++)
                    for (int x = 0; x < nw; x++)
                        for (int c = 0; c < 4; c++)
                        {
                            int a = (2 * y * w + 2 * x) * 4 + c, b = a + w * 4;
                            d[(y * nw + x) * 4 + c] = (byte)((s[a] + s[a + 4] + s[b] + s[b + 4] + 2) >> 2);
                        }
                _mips.Add((nw, nh, d));
                w = nw; h = nh;
            }
        }

        public int MipFor(float texelsPerPixel) => texelsPerPixel <= 1.4f ? 0 : Math.Min(_mips.Count - 1, (int)(Math.Log(texelsPerPixel, 2) + 0.5));

        /// <summary>Red, green, blue, alpha, 0-255, not yet linear.</summary>
        public Vector4 Sample(float u, float v, int mip)
        {
            var (w, h, d) = _mips[Math.Max(0, Math.Min(_mips.Count - 1, mip))];      // small textures have few smaller versions
            u = (u - (float)Math.Floor(u)) * w - 0.5f; v = (v - (float)Math.Floor(v)) * h - 0.5f;
            int x = (int)Math.Floor(u), y = (int)Math.Floor(v);
            float fx = u - x, fy = v - y;
            int x0 = (x + w) % w, x1 = (x + 1) % w, y0 = (y + h) % h * w, y1 = (y + 1) % h * w;
            Vector4 T(int i) { i *= 4; return new Vector4(d[i], d[i + 1], d[i + 2], d[i + 3]); }
            return Vector4.Lerp(Vector4.Lerp(T(y0 + x0), T(y0 + x1), fx), Vector4.Lerp(T(y1 + x0), T(y1 + x1), fx), fy);
        }
    }

    /// <summary>Where the avatar is seen from.</summary>
    internal struct AvatarCamera
    {
        public Vector3 Target;
        public float Yaw, Pitch, Distance;      // radians, metres
        public const float NormalLens = 3.2f;
        public float Lens;                      // focal length in half picture heights: more is a narrower view

        public Vector3 Eye => Target + Distance * new Vector3((float)(Math.Sin(Yaw) * Math.Cos(Pitch)), (float)Math.Sin(Pitch), (float)(Math.Cos(Yaw) * Math.Cos(Pitch)));
    }

    /// <summary>
    /// Draws the avatar into a picture in memory, so it looks the same on every PC and needs no graphics card or extra package.
    /// Every pixel is lit on its own with the game's normal maps; hair, lashes and other see-through parts go on last.
    /// </summary>
    internal static class AvatarRenderer
    {
        private static readonly byte[] ToScreen = MakeScreen();
        private static byte[] MakeScreen() { var t = new byte[4097]; for (int i = 0; i <= 4096; i++) t[i] = (byte)Math.Round(255 * Math.Pow(i / 4096.0, 1 / 2.2)); return t; }

        internal struct Light { public Vector3 Dir, Colour; }

        internal sealed class Draw
        {
            public AvatarMesh M;
            public Vector3[] S, P, N;       // on the screen: x, y, 1 / depth; and in the world
            public AvatarTexture Colour;
            public Vector3 Tint = Vector3.One;
            public float Shine = 0.03f, Gloss = 12, Bump = 1, Wrap = 0;
            public bool Blend, Grey, Cloth;
            public AvatarBlend Mode;
            public Vector2 UvOffset, UvScale = Vector2.One;
        }

        /// <summary>A picture w x h in BGRA; smooth = four samples a pixel. time: seconds, for moving textures.</summary>
        public static Picture Render(AvatarModel model, AvatarFile a, AvatarCamera cam, int w, int h, bool smooth, double time = 0, uint back = 0xFF181818)
        {
            int k = smooth ? 2 : 1, W = w * k, H = h * k;
            var rgb = new Vector3[W * H];
            var depth = new float[W * H];
            var eye = cam.Eye;
            var f = Vector3.Normalize(cam.Target - eye);
            var r = Vector3.Normalize(Vector3.Cross(f, Vector3.UnitY));
            var u = Vector3.Cross(r, f);
            float scale = cam.Lens * H * 0.5f;

            // a soft light behind the shoulders, so dark hair stands out
            float br = AvatarTexture.ToLinear[(back >> 16) & 255], bg = AvatarTexture.ToLinear[(back >> 8) & 255], bb = AvatarTexture.ToLinear[back & 255];
            Parallel.For(0, H, y =>
            {
                for (int x = 0; x < W; x++)
                {
                    float dx = (x - W * 0.5f) / W, dy = (y - H * 0.42f) / H, g = Math.Max(0, 1 - 3.2f * (dx * dx + dy * dy));
                    rgb[y * W + x] = new Vector3(br, bg, bb) * (1 + 3.2f * g * g);
                }
            });

            var lights = new[]
            {
                new Light { Dir = Vector3.Normalize(-0.55f * r + 0.55f * u - 0.8f * f), Colour = new Vector3(1.0f, 0.96f, 0.90f) * 0.86f },
                new Light { Dir = Vector3.Normalize(0.9f * r + 0.05f * u - 0.55f * f), Colour = new Vector3(0.80f, 0.88f, 1.0f) * 0.26f },
                new Light { Dir = Vector3.Normalize(0.5f * r + 0.55f * u + 0.75f * f), Colour = new Vector3(0.9f, 0.95f, 1.0f) * 0.34f },
            };

            Vector3 Colour(int id) { var (cr, cg, cb) = a.GetColour(id); return new Vector3(AvatarTexture.ToLinear[cr], AvatarTexture.ToLinear[cg], AvatarTexture.ToLinear[cb]); }
            var draws = new List<Draw>();
            foreach (var m in model.Meshes)
            {
                var d = new Draw { M = m, S = new Vector3[m.P.Length], P = m.P, N = m.N, Colour = m.Colour };
                switch (m.Surface)
                {
                    case AvatarSurface.HeadSkin: d.Colour = model.Skin.Head; d.Shine = 0.10f; d.Gloss = 14; d.Wrap = 0.18f; d.Bump = 0.9f; break;
                    case AvatarSurface.BodySkin: d.Tint = model.Skin.BodyTint; d.Shine = 0.07f; d.Gloss = 14; d.Wrap = 0.18f; break;
                    case AvatarSurface.Eye: d.Colour = model.Skin.Eye; d.Shine = 0.7f; d.Gloss = 90; d.Wrap = 0.35f; break;
                    case AvatarSurface.Teeth: d.Shine = 0.2f; d.Gloss = 30; break;
                    case AvatarSurface.Lashes: case AvatarSurface.EyeCover: d.Blend = true; d.Shine = 0; d.Wrap = 0.4f; break;
                    case AvatarSurface.Hair: case AvatarSurface.FacialHair:
                        // hair pictures are grey: bright grey is the full colour
                        d.Grey = true; d.Tint = Colour(m.Surface == AvatarSurface.Hair ? 82 : 91) * 2.6f + new Vector3(0.012f); d.Blend = m.Alpha != null || m.CutOut; d.Shine = 0.35f; d.Gloss = 18; d.Wrap = 0.3f; break;
                    case AvatarSurface.Cloth:
                        d.Mode = m.Blend; d.Blend = m.Blend != AvatarBlend.Solid && m.Blend != AvatarBlend.CutOut; d.Cloth = true;
                        if (m.OnlyGlows) d.Colour = m.Glow;
                        if (m.Specular != null) d.Shine = 0.8f;      // the picture says how much, and in its alpha how sharp
                        if (m.Glass) { d.Shine = 0.5f; d.Gloss = 60; }
                        break;
                    default: d.Blend = m.Alpha != null || m.CutOut; break;
                }
                for (int i = 0; i < m.P.Length; i++)
                {
                    var q = m.P[i] - eye;
                    float z = Vector3.Dot(q, f);
                    float iz = z > 0.02f ? 1 / z : 0;
                    d.S[i] = new Vector3(W * 0.5f + Vector3.Dot(q, r) * scale * iz, H * 0.5f - Vector3.Dot(q, u) * scale * iz, iz);
                }
                draws.Add(d);
            }
            // see-through clothes over each other: the furthest first
            if (draws.Count(d => d.Cloth && d.Blend) > 1)
            {
                float Far(Draw d) => d.S.Length == 0 ? 0 : d.S.Average(v => v.Z);
                var far = draws.Where(d => d.Cloth && d.Blend).OrderBy(Far).ToList();
                for (int i = 0, next = 0; i < draws.Count; i++) if (draws[i].Cloth && draws[i].Blend) draws[i] = far[next++];
            }

            var p = new Picture { Rgb = rgb, Depth = depth, W = W, H = H, K = k, Eye = eye, Lights = lights, Out = new byte[w * h * 4], Moving = draws.Where(d => d.M.Animation != null).ToList() };
            p.Draw(draws.Where(d => d.M.Animation == null).ToList(), 0, H);
            p.Frame(time, true);
            return p;
        }

        /// <summary>A finished picture. When something on it has a moving texture, Frame draws only that part again.</summary>
        internal sealed class Picture
        {
            internal Vector3[] Rgb; internal float[] Depth; internal int W, H, K;
            internal Vector3 Eye; internal Light[] Lights;
            internal byte[] Out;
            internal List<Draw> Moving;
            private Vector3[] _rgb; private float[] _depth; private int _x0, _x1, _y0, _y1;     // the picture under the moving parts, and where they are

            public byte[] Pixels => Out;
            public bool Animated => Moving.Count > 0;

            /// <summary>Draws the moving parts as they are at this time into Pixels.</summary>
            public void Frame(double time) => Frame(time, false);

            internal void Frame(double time, bool all)
            {
                if (Animated)
                {
                    if (_rgb == null) Keep();
                    foreach (var d in Moving) (d.UvOffset, d.UvScale) = d.M.Animation.At(time);
                    if (_x1 > _x0 && _y1 > _y0) Draw(Moving, _y0, _y1);
                }
                if (all) Show(0, W / K, 0, H / K);
                else if (_x1 > _x0 && _y1 > _y0) Show(_x0 / K, (_x1 + K - 1) / K, _y0 / K, (_y1 + K - 1) / K);
                if (Animated)
                    for (int y = _y0; y < _y1; y++) { Array.Copy(_rgb, (y - _y0) * (_x1 - _x0), Rgb, y * W + _x0, _x1 - _x0); Array.Copy(_depth, (y - _y0) * (_x1 - _x0), Depth, y * W + _x0, _x1 - _x0); }
            }

            private void Keep()
            {
                float x0 = W, x1 = 0, y0 = H, y1 = 0;
                foreach (var s in Moving.SelectMany(d => d.S))
                {
                    if (s.Z <= 0) { x0 = y0 = 0; x1 = W; y1 = H; break; }
                    x0 = Math.Min(x0, s.X); x1 = Math.Max(x1, s.X); y0 = Math.Min(y0, s.Y); y1 = Math.Max(y1, s.Y);
                }
                int In(float v, int most) => (int)Math.Max(0, Math.Min(most, v));
                _x0 = In(x0 - 2, W) / K * K; _x1 = In(x1 + 3, W); _y0 = In(y0 - 2, H) / K * K; _y1 = In(y1 + 3, H);
                int w = Math.Max(0, _x1 - _x0), h = Math.Max(0, _y1 - _y0);
                _rgb = new Vector3[w * h]; _depth = new float[w * h];
                for (int y = 0; y < h; y++) { Array.Copy(Rgb, (y + _y0) * W + _x0, _rgb, y * w, w); Array.Copy(Depth, (y + _y0) * W + _x0, _depth, y * w, w); }
            }

            internal void Draw(List<Draw> draws, int from, int to)
            {
                int bands = Math.Max(1, Math.Min((to - from) / 16, Environment.ProcessorCount * 3));
                Parallel.For(0, bands, b =>
                {
                    int y0 = from + (int)((long)(to - from) * b / bands), y1 = from + (int)((long)(to - from) * (b + 1) / bands);
                    foreach (var d in draws) if (!d.Blend) Raster(d, Rgb, Depth, W, y0, y1, Eye, Lights, 0);
                    foreach (var d in draws) if (d.Blend && d.M.Surface != AvatarSurface.Lashes && d.M.Surface != AvatarSurface.EyeCover && (!d.Cloth || d.Mode == AvatarBlend.Alpha)) Raster(d, Rgb, Depth, W, y0, y1, Eye, Lights, 1);
                    foreach (var d in draws) if (d.Blend && d.M.Surface == AvatarSurface.EyeCover) Raster(d, Rgb, Depth, W, y0, y1, Eye, Lights, 2);
                    foreach (var d in draws) if (d.Blend && d.M.Surface != AvatarSurface.EyeCover) Raster(d, Rgb, Depth, W, y0, y1, Eye, Lights, 2);
                });
            }

            private void Show(int left, int right, int top, int bottom)
            {
                int w = W / K, k = K;
                Parallel.For(top, Math.Min(bottom, H / K), y =>
                {
                    for (int x = left; x < Math.Min(right, w); x++)
                    {
                        var c = Rgb[y * k * W + x * k];
                        if (k == 2) c = (Tone(c) + Tone(Rgb[y * k * W + x * k + 1]) + Tone(Rgb[(y * k + 1) * W + x * k]) + Tone(Rgb[(y * k + 1) * W + x * k + 1])) * 0.25f;
                        else c = Tone(c);
                        int i = (y * w + x) * 4;
                        Out[i] = ToScreen[(int)(c.Z * 4096)]; Out[i + 1] = ToScreen[(int)(c.Y * 4096)]; Out[i + 2] = ToScreen[(int)(c.X * 4096)]; Out[i + 3] = 255;
                    }
                });
            }
        }

        private static Vector3 Tone(Vector3 c) => Vector3.Clamp(c, Vector3.Zero, Vector3.One);

        /// <summary>Texture coordinate for textures that don't repeat (GCM: 2 mirror, 3 clamp to edge, 4 border, 5 clamp).</summary>
        private static float Edge(float t, int mode, int size)
        {
            if (mode == 2) { float m = Math.Abs(t) % 2; return m > 1 ? 2 - m : m; }
            if (mode > 5) return t;
            float half = 0.5f / size;
            return Math.Max(half, Math.Min(1 - half, t));
        }

        /// <summary>Puts a colour over what is there; only solid parts hide what is behind them.</summary>
        private static void Lay(ref Vector3 there, ref float depth, Vector3 colour, float alpha, float iz, AvatarBlend mode, int pass)
        {
            if (pass != 2) { there = colour; depth = iz; return; }
            switch (mode)
            {
                case AvatarBlend.Add: there += colour; break;
                case AvatarBlend.AddAlpha: there += colour * alpha; break;
                case AvatarBlend.AlphaReady: there = colour + there * (1 - alpha); break;
                default: there = Vector3.Lerp(there, colour, alpha); break;
            }
        }

        /// <summary>Pass 0: solid. 1: only the solid part of something with holes. 2: only its soft edges, mixed over what is there.</summary>
        private static void Raster(Draw d, Vector3[] rgb, float[] depth, int W, int y0, int y1, Vector3 eye, Light[] lights, int pass)
        {
            var m = d.M;
            var tex = d.Colour;
            for (int t = 0; t < m.Tris.Length; t += 3)
            {
                int i0 = m.Tris[t], i1 = m.Tris[t + 1], i2 = m.Tris[t + 2];
                Vector3 a = d.S[i0], b = d.S[i1], c = d.S[i2];
                if (a.Z <= 0 || b.Z <= 0 || c.Z <= 0) continue;
                float minY = Math.Min(a.Y, Math.Min(b.Y, c.Y)), maxY = Math.Max(a.Y, Math.Max(b.Y, c.Y));
                if (maxY < y0 || minY >= y1) continue;
                float area = (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
                if (Math.Abs(area) < 1e-6f) continue;
                if (pass != 0 && d.Cloth && m.OneSided)
                {
                    // see-through and drawn from one side only: skip what faces away
                    var face = Vector3.Cross(d.P[i1] - d.P[i0], d.P[i2] - d.P[i0]);
                    if (Vector3.Dot(face, d.N[i0] + d.N[i1] + d.N[i2]) < 0) face = -face;
                    if (Vector3.Dot(face, eye - d.P[i0]) < 0) continue;
                }
                int xa = Math.Max(0, (int)Math.Ceiling(Math.Min(a.X, Math.Min(b.X, c.X)) - 0.5f)), xb = Math.Min(W - 1, (int)Math.Floor(Math.Max(a.X, Math.Max(b.X, c.X)) - 0.5f));
                int ya = Math.Max(y0, (int)Math.Ceiling(minY - 0.5f)), yb = Math.Min(y1 - 1, (int)Math.Floor(maxY - 0.5f));
                if (xa > xb || ya > yb) continue;

                Vector2 ua = m.UV[i0] * d.UvScale + d.UvOffset, ub = m.UV[i1] * d.UvScale + d.UvOffset, uc = m.UV[i2] * d.UvScale + d.UvOffset, e1 = ub - ua, e2 = uc - ua;
                float det = e1.X * e2.Y - e1.Y * e2.X;
                // each texture has a size of its own, and so its own smaller version that fits
                int Mip(AvatarTexture of) => of == null ? 0 : of.MipFor((float)Math.Sqrt(Math.Abs(det) * of.Width * of.Height / Math.Abs(area)));
                int mip = Mip(tex), nmip = 0, amip = Math.Min(Mip(m.Alpha), 2), smip = Mip(m.Specular), gmip = Math.Min(Mip(m.Glow), 2);
                // which way the texture's u and v run over the surface, for the normal map
                Vector3 T = default, B = default;
                bool bump = m.Normal != null && Math.Abs(det) > 1e-10f;
                if (bump)
                {
                    nmip = Mip(m.Normal);
                    Vector3 p1 = d.P[i1] - d.P[i0], p2 = d.P[i2] - d.P[i0];
                    T = Vector3.Normalize((p1 * e2.Y - p2 * e1.Y) / det); B = Vector3.Normalize((p2 * e1.X - p1 * e2.X) / det);
                }

                float inv = 1 / area, dw0 = (b.Y - c.Y) * inv, dw1 = (c.Y - a.Y) * inv;
                for (int y = ya; y <= yb; y++)
                {
                    float py = y + 0.5f, px = xa + 0.5f;
                    float w0 = ((b.X - px) * (c.Y - py) - (b.Y - py) * (c.X - px)) * inv, w1 = ((c.X - px) * (a.Y - py) - (c.Y - py) * (a.X - px)) * inv;
                    for (int x = xa; x <= xb; x++, w0 += dw0, w1 += dw1)
                    {
                        float w2 = 1 - w0 - w1;
                        if (w0 < 0 || w1 < 0 || w2 < 0) continue;
                        float iz = w0 * a.Z + w1 * b.Z + w2 * c.Z;
                        int at = y * W + x;
                        if (iz <= depth[at] * (pass == 2 ? d.Cloth ? 0.9997f : 0.99995f : 1)) continue;
                        float z = 1 / iz, q0 = w0 * a.Z * z, q1 = w1 * b.Z * z, q2 = w2 * c.Z * z;
                        float tu = q0 * ua.X + q1 * ub.X + q2 * uc.X, tv = q0 * ua.Y + q1 * ub.Y + q2 * uc.Y;
                        if (m.EdgeU > 1 && tex != null) tu = Edge(tu, m.EdgeU, tex.Width);
                        if (m.EdgeV > 1 && tex != null) tv = Edge(tv, m.EdgeV, tex.Height);
                        var s = tex != null ? tex.Sample(tu, tv, mip) : new Vector4(150, 150, 150, 255);
                        float alpha = 1;
                        if (d.Cloth)
                        {
                            if (d.Mode != AvatarBlend.Solid) alpha = m.Alpha != null ? m.Alpha.Sample(tu, tv, amip).X / 255f : s.W / 255f;
                            if (d.Mode == AvatarBlend.CutOut && alpha < m.AlphaRef) continue;
                            if (d.Mode == AvatarBlend.Alpha && (pass == 1 ? alpha < 0.98f : alpha >= 0.98f || alpha < 0.01f)) continue;
                            if (d.Mode == AvatarBlend.Multiply) { rgb[at] *= new Vector3(AvatarTexture.ToLinear[(int)s.X], AvatarTexture.ToLinear[(int)s.Y], AvatarTexture.ToLinear[(int)s.Z]); continue; }
                            if (m.OnlyGlows)
                            {
                                var light = new Vector3(AvatarTexture.ToLinear[(int)s.X], AvatarTexture.ToLinear[(int)s.Y], AvatarTexture.ToLinear[(int)s.Z]);
                                Lay(ref rgb[at], ref depth[at], light, alpha, iz, d.Mode, pass);
                                continue;
                            }
                        }
                        else if (pass != 0)
                        {
                            alpha = m.Alpha != null ? m.Alpha.Sample(tu, tv, amip).X / 255f : s.W / 255f;
                            if (pass == 1 ? alpha < 0.6f : alpha >= 0.6f && !(m.Surface == AvatarSurface.Lashes || m.Surface == AvatarSurface.EyeCover)) continue;
                            if (alpha < 0.02f) continue;
                        }
                        Vector3 albedo;
                        if (d.Grey) { float g = AvatarTexture.ToLinear[(int)((s.X + s.Y + s.Z) / 3)]; albedo = d.Tint * g; }
                        else albedo = new Vector3(AvatarTexture.ToLinear[(int)s.X], AvatarTexture.ToLinear[(int)s.Y], AvatarTexture.ToLinear[(int)s.Z]) * d.Tint;

                        var pos = q0 * d.P[i0] + q1 * d.P[i1] + q2 * d.P[i2];
                        var n = Vector3.Normalize(q0 * d.N[i0] + q1 * d.N[i1] + q2 * d.N[i2]);
                        var view = Vector3.Normalize(eye - pos);
                        if (bump)
                        {
                            var nm = m.Normal.Sample(tu, tv, nmip);
                            n = Vector3.Normalize(n * Math.Max(0.2f, nm.Z / 127.5f - 1) + (T * (nm.X / 127.5f - 1) - B * (nm.Y / 127.5f - 1)) * d.Bump);
                        }
                        if (Vector3.Dot(n, view) < 0 && (d.Blend || m.Surface == AvatarSurface.Cloth)) n = -n;    // the inside of a sleeve or a lock of hair

                        var sheen = Vector3.One;
                        float gloss = d.Gloss;
                        if (d.Cloth && m.Specular != null)
                        {
                            var sp = m.Specular.Sample(tu, tv, smip);
                            if (!m.Glass) { sheen = new Vector3(sp.X, sp.Y, sp.Z) / 255f; gloss = m.Specular.HasHoles ? 18 + 50 * sp.W / 255f : 24; }
                        }
                        float up = n.Y * 0.5f + 0.5f;
                        var lit = new Vector3(0.17f, 0.18f, 0.21f) * up + new Vector3(0.11f, 0.095f, 0.09f) * (1 - up);
                        float shine = 0;
                        foreach (var l in lights)
                        {
                            float nl = (Vector3.Dot(n, l.Dir) + d.Wrap) / (1 + d.Wrap);
                            if (nl <= 0) continue;
                            lit += l.Colour * nl;
                            if (d.Shine > 0) { float nh = Math.Max(0, Vector3.Dot(n, Vector3.Normalize(l.Dir + view))); shine += (float)Math.Pow(nh, gloss) * l.Colour.Y; }
                        }
                        var col = albedo * lit * 1.2f + (d.Grey ? (new Vector3(0.05f) + d.Tint * 0.9f) * shine * d.Shine : sheen * (shine * d.Shine));
                        if (m.Reflects)
                        {
                            // no room around the avatar to mirror: a light ceiling, a darker floor and a bright strip at eye height
                            var away = 2 * Vector3.Dot(n, view) * n - view;
                            float edge = 1 - Math.Max(0, Vector3.Dot(n, view)), sky = away.Y * 0.5f + 0.5f, strip = Math.Max(0, 1 - Math.Abs(away.Y - 0.15f) * 4);
                            col += (m.Specular != null && !m.Glass ? sheen : new Vector3(0.35f)) * (0.10f + 0.45f * sky * sky + 0.4f * strip) * (0.5f + 0.5f * edge * edge);
                        }
                        if (m.Glow != null)
                        {
                            var e = m.Glow.Sample(tu, tv, gmip);
                            col += new Vector3(AvatarTexture.ToLinear[(int)e.X], AvatarTexture.ToLinear[(int)e.Y], AvatarTexture.ToLinear[(int)e.Z]);
                        }
                        if (m.Glass) { float rim = 1 - Math.Abs(Vector3.Dot(n, view)); alpha = Math.Max(alpha, 0.1f + 0.5f * rim * rim * rim); }
                        Lay(ref rgb[at], ref depth[at], col, alpha, iz, d.Mode, pass);
                    }
                }
            }
        }
    }
}
