#nullable disable
using System;
using System.IO;
using System.Linq;
using System.Numerics;
using Nautilus2027.Formats.Home;

namespace Nautilus2027.Formats
{
    /// <summary>
    /// Paints the avatar's head texture and eyes for its settings. Skin and eyebrows are the game's own pictures (the eyebrow layers
    /// from the body objects lie straight on the head texture). The game's layers for make-up, freckles and wrinkles aren't in those
    /// objects, so these are painted here in the same places; skin tones are measured from the game's preset pictures.
    /// </summary>
    internal sealed class AvatarSkin
    {
        /// <summary>Skin tone 0-11, dark to light, measured from the pictures of the game's preset avatars (0 and 1 continue the line).</summary>
        public static readonly int[] Tones = { 0x3E2411, 0x4B2D16, 0x58361A, 0x643E20, 0x784E2A, 0x8E6036, 0xA06F40, 0xB07D4B, 0xBE8A54, 0xCF9B62, 0xE8B078, 0xF4BA82 };

        /// <summary>Eye colours in the game's order (its eye textures: dark blue, light blue, dark brown, light brown, brown, green), then eyebrow styles.</summary>
        public static readonly string[] EyeNames = { "dark blue", "light blue", "dark brown", "light brown", "brown", "green" };
        public static readonly string[] MaleBrows = { "Thin", "Mono", "Medium", "Thick" }, FemaleBrows = { "Thin", "Drawn", "Medium", "Thick" };
        private static readonly Vector3[] Iris = { new Vector3(26, 52, 104), new Vector3(96, 152, 196), new Vector3(70, 30, 14), new Vector3(150, 94, 44), new Vector3(104, 58, 26), new Vector3(78, 118, 62) };

        public readonly AvatarTexture Head, Eye;
        public Vector3 BodyTint = Vector3.One;

        private const int S = 512;
        private readonly byte[] _base, _eye;
        private readonly int _eyeSize;
        private readonly byte[][] _brows;
        private readonly float[] _lips, _liner, _shadow, _blush, _freckles, _dark, _crow, _mouthLines, _neckLines, _browLines, _beard, _moustache, _goatee, _sideburns;
        private string _painted;

        public AvatarSkin(string folder, bool female, AvatarMesh head)
        {
            RgbaImage Dds1(string pattern) => Dds.Decode(File.ReadAllBytes(Directory.EnumerateFiles(folder, pattern).First()));
            var skin = Dds1("*_SKIN_HEAD_WHITE_C.DDS");
            if (skin.Width != S || skin.Height != S) skin = Dds.Resize(skin, S, S);
            _base = skin.Data;
            Head = new AvatarTexture(S, S, (byte[])_base.Clone());
            var eye = Dds1("GENERIC01_EYE_*_C.DDS".Replace("*", "BROWNDARK"));
            _eye = eye.Data; _eyeSize = eye.Width;
            Eye = new AvatarTexture(eye.Width, eye.Height, (byte[])_eye.Clone());
            _brows = (female ? FemaleBrows : MaleBrows).Select(n =>
            {
                string f = Directory.EnumerateFiles(folder, "*_EYEBROWS_" + n.ToUpperInvariant() + "_LOD1.AGF").FirstOrDefault();
                if (f == null) return null;
                var a = HmAgf.Read(File.ReadAllBytes(f));
                if (a.Width != S || a.Height != S) return null;
                var o = new byte[S * S];
                for (int i = 0; i < o.Length; i++) o[i] = (byte)(a.Palette[a.Pixels[i]] >> 8);     // a grey picture: how much hair
                return o;
            }).ToArray();

            // where things are on the head texture (the same layout for both bodies, give or take a few pixels)
            float ex0 = female ? 196 : 198, ex1 = female ? 317 : 315, ey = 163, lx = female ? 255 : 257, ly = female ? 270 : 271;
            float Sq(float v) => v * v;
            float Fall(float d, float inner, float outer) { float t = Math.Max(0, Math.Min(1, (outer - d) / (outer - inner))); return t * t * (3 - 2 * t); }
            float[] Map(Func<int, int, float> f) { var o = new float[S * S]; for (int y = 0; y < S; y++) for (int x = 0; x < S; x++) o[y * S + x] = Math.Max(0, Math.Min(1, f(x, y))); return o; }
            float Ell(float x, float y, float cx, float cy, float rx, float ry) => (float)Math.Sqrt(Sq((x - cx) / rx) + Sq((y - cy) / ry));
            float Eyes(int x, int y, Func<float, float, float, float> f) => x < 256 ? f(ex0 - x, y - ey, 0) : f(x - ex1, y - ey, 0);      // x grows outwards from each eye's middle

            _lips = Map((x, y) =>
            {
                float e = Ell(x, y, lx, ly, 47, 23);
                if (e > 1.15f) return 0;
                int i = (y * S + x) * 4;
                float red = (_base[i] - _base[i + 1]) / 255f - 0.25f * (_base[i + 1] - _base[i + 2]) / 255f;
                return Fall(e, 0.72f, 1.05f) * Math.Max(Fall(e, 0.35f, 0.9f) * 0.75f, Math.Min(1, (red - (female ? 0.15f : 0.15f)) * 12));
            });
            // the eye is a flat slit in the texture; the line follows its edges, with a small wing at the outer corner
            _liner = Map((x, y) => Eyes(x, y, (ox, oy, _) =>
            {
                float wing = Math.Max(0, ox - 17);
                float up = Fall(Math.Abs(oy + 2.5f + wing * 0.35f), 1.2f, 3.6f) * Fall(Math.Abs(ox - 2), 21, 29), low = Fall(Math.Abs(oy - 4.5f), 0.6f, 2.4f) * Fall(Math.Abs(ox - 2), 16, 23) * 0.65f;
                return Math.Max(up, low);
            }));
            _shadow = Map((x, y) => Eyes(x, y, (ox, oy, _) => Fall(Ell(ox, oy, 3, -13, 34, 17), 0.15f, 1f)));
            _dark = Map((x, y) => Eyes(x, y, (ox, oy, _) => Fall(Ell(ox, oy, -3, 15, 27, 10), 0.1f, 1f)));
            _blush = Map((x, y) => Fall(Ell(x < 256 ? x : 511 - x, y, 160, 226, 44, 34), 0f, 1f));
            var rng = new Random(11);
            _freckles = new float[S * S];
            for (int k = 0; k < 420; k++)
            {
                double u = (rng.NextDouble() + rng.NextDouble() + rng.NextDouble()) / 1.5 - 1;
                float fx = 256 + (float)u * 118, fy = 214 + (float)(rng.NextDouble() + rng.NextDouble() - 1) * 34, rad = 0.8f + (float)rng.NextDouble() * 1.3f, s = 0.35f + 0.6f * (float)rng.NextDouble();
                for (int y = (int)fy - 3; y <= fy + 3; y++) for (int x = (int)fx - 3; x <= fx + 3; x++) _freckles[y * S + x] = Math.Max(_freckles[y * S + x], s * Fall((float)Math.Sqrt(Sq(x - fx) + Sq(y - fy)), rad * 0.4f, rad + 0.8f));
            }
            // a crease is a dark line with a light edge below it
            float Crease(float d) => Fall(Math.Abs(d), 0, 2.4f);
            _crow = Map((x, y) => Eyes(x, y, (ox, oy, _) => { float o = 0; for (int i = -1; i <= 1; i++) o = Math.Max(o, Crease(oy - 1 - i * (3 + (ox - 28) * 0.42f)) * Fall(Math.Abs(ox - 41), 5, 14)); return o; }));
            _mouthLines = Map((x, y) => { float ox = Math.Abs(x - lx), oy = y - ly; return Math.Max(Crease((ox - (43 + 0.42f * (oy + 20) + 0.004f * oy * oy)) * 0.8f) * Fall(Math.Abs(oy + 14), 16, 34), Crease((ox - (49 - 0.25f * (oy - 12))) * 0.9f) * Fall(Math.Abs(oy - 20), 4, 14) * 0.7f); });
            _browLines = Map((x, y) => { float o = 0, ox = x - 256; for (int i = 0; i < 4; i++) o = Math.Max(o, Crease(y - (104 - i * 13) - 4 * (float)Math.Sin(ox * 0.045f + i) - 0.0008f * ox * ox) * Fall(Math.Abs(ox), 38, 84 - i * 6)); return Math.Max(o, Crease(Math.Abs(ox) - 7 - 0.02f * (y - 140)) * Fall(Math.Abs(y - 140), 4, 15) * 0.8f); });
            _neckLines = Map((x, y) => { float o = 0, ox = x - 256; for (int i = 0; i < 4; i++) o = Math.Max(o, Crease((y - (392 + i * 22) - 6 * (float)Math.Cos(ox * 0.02f + i)) * 0.7f) * Fall(Math.Abs(ox), 70, 150)); return o; });
            _beard = Map((x, y) =>
            {
                float ox = Math.Abs(x - lx), oy = y - ly;
                float o = Fall(Ell(ox, oy, 0, 30, 112, 62), 0.78f, 1f) * Fall(-oy - 22, -6, 6) * (1 - Fall(Ell(ox, oy, 0, 0, 50, 17), 0.9f, 1.15f)) * (1 - Fall(Ell(ox, oy, 62, -28, 34, 26), 0.6f, 1.1f));
                return o;
            });
            _moustache = Map((x, y) => Fall(Ell(Math.Abs(x - lx), y - (ly - 25) - 0.004f * Sq(x - lx), 0, 0, 46, 9), 0.5f, 1f));
            _goatee = Map((x, y) => { float ox = Math.Abs(x - lx), oy = y - ly; return Fall(Ell(ox, oy, 0, 38, 32, 22), 0.7f, 1f); });
            _sideburns = Map((x, y) => { float ox = Math.Abs(x - 256); return Fall(Math.Abs(ox - 128), 8, 17) * Fall(Math.Abs(y - 205), 38, 52); });
            var grain = new Random(5);
            for (int i = 0; i < _beard.Length; i++)
            {
                float g = 0.35f + 0.65f * (float)grain.NextDouble();
                _beard[i] *= g; _sideburns[i] *= g; _moustache[i] *= 0.4f + 0.6f * g; _goatee[i] *= 0.3f + 0.7f * g;
            }
        }

        /// <summary>Repaints when something that shows changed. realBeard: the worn facial hair has its own model.</summary>
        public void Paint(AvatarFile a, bool realBeard)
        {
            // facial hair is an item; without its model, its name says where to paint it
            string kind = realBeard || !AvatarClothing.IsLoaded ? null : a.Clothing.Select(AvatarClothing.Find).FirstOrDefault(x => x?.Slot == "FacialHair")?.Name.ToUpperInvariant();
            bool Named(params string[] w) => kind != null && w.Any(kind.Contains);
            bool tache = Named("MOUSTACHE", "MUSTACHE", "TACHE", "HANDLEBAR", "FU MANCHU"), chin = Named("GOATEE", "SOUL PATCH", "CHIN", "VAN DYKE", "VAN DYCK", "TUFT");
            float[] beard = kind == null ? null : tache && !Named("BEARD") && !chin ? _moustache : chin ? _goatee : Named("SIDEBURN") ? _sideburns : _beard;
            string now = string.Join(",", new[] { 0, 59, 60, 61, 62, 63, 64, 65, 66, 67, 68, 69, 70, 71 }.Select(a.Get)) + "|" + string.Join(",", Enumerable.Range(82, 24).Select(i => a.Controls[i])) + kind + AvatarExtras.Shown;
            if (now == _painted) return;
            _painted = now;

            Vector3 Rgb(int v) => new Vector3((v >> 16) & 255, (v >> 8) & 255, v & 255);
            var tone = Rgb(Tones[Math.Max(0, Math.Min(11, a.Get(0)))]) / Rgb(Tones[11]);
            int? ownSkin = AvatarExtras.Shown ? AvatarExtras.OwnColour(a.Controls, AvatarExtras.SkinColour) : null, ownEyes = AvatarExtras.Shown ? AvatarExtras.OwnColour(a.Controls, AvatarExtras.EyeColour) : null;
            if (ownSkin != null) tone = Rgb(ownSkin.Value) / Rgb(AvatarExtras.Tones[11]);
            bool madeUp = a.IsFemale || AvatarExtras.Shown;     // Home itself has no make-up on men
            // the pictures were lit, so the darker tones come out a little too dark in linear light: ease them
            const double Ease = 0.86;
            var mul = new Vector3((float)Math.Pow(tone.X, Ease), (float)Math.Pow(tone.Y, Ease), (float)Math.Pow(tone.Z, Ease)) * new Vector3(1.02f, 0.98f, 0.89f);
            BodyTint = new Vector3((float)Math.Pow(mul.X, 2.2), (float)Math.Pow(mul.Y, 2.2), (float)Math.Pow(mul.Z, 2.2));

            Vector3 C(int id) { var (r, g, b) = a.GetColour(id); return new Vector3(r, g, b); }
            float V(int id) => Math.Max(0, Math.Min(1, a.Get(id) / 100f));
            Vector3 brow = C(94), lip = C(88), liner = C(97), shadow = C(100), blush = C(103), whisker = C(91);
            float fr = V(59), cr = V(60), mo = V(61), ne = V(62), br = V(63), da = V(64), oLip = madeUp ? V(70) : 0, gloss = madeUp ? V(71) : 0, oLiner = madeUp ? V(68) : 0, oShadow = madeUp ? V(67) : 0, oBlush = madeUp ? V(69) : 0;
            byte[] brows = _brows[Math.Max(0, Math.Min(_brows.Length - 1, a.Get(65)))];

            var d = new byte[S * S * 4];
            for (int i = 0; i < S * S; i++)
            {
                var c = new Vector3(_base[4 * i], _base[4 * i + 1], _base[4 * i + 2]) * mul;
                float k;
                if (fr > 0 && (k = _freckles[i]) > 0) c = Vector3.Lerp(c, c * new Vector3(0.66f, 0.5f, 0.38f), k * fr * 0.75f);
                k = Math.Max(Math.Max(_crow[i] * cr, _mouthLines[i] * mo), Math.Max(_neckLines[i] * ne, _browLines[i] * br));
                if (k > 0) c *= 1 - 0.22f * k;
                if (da > 0 && (k = _dark[i]) > 0) c = Vector3.Lerp(c, c * new Vector3(0.52f, 0.42f, 0.5f), k * da * 0.9f);
                if (oBlush > 0 && (k = _blush[i]) > 0) c = Vector3.Lerp(c, c * (new Vector3(0.45f) + 0.6f * blush / 255f), k * oBlush * 0.8f);
                if (oShadow > 0 && (k = _shadow[i]) > 0) c = Vector3.Lerp(c, shadow * (0.3f + 0.7f * mul.X), k * oShadow * 0.6f);
                if (oLip > 0 && (k = _lips[i]) > 0)
                {
                    float shade = (_base[4 * i] * 0.4f + _base[4 * i + 1] * 0.6f) / 140f;      // keep the lips' own modelling
                    c = Vector3.Lerp(c, lip * Math.Min(1.1f, 0.3f + 0.6f * shade) * (0.45f + 0.55f * mul.X), k * oLip * 0.9f);
                }
                if (gloss > 0 && (k = _lips[i]) > 0) c += new Vector3(26) * k * gloss;
                if (oLiner > 0 && (k = _liner[i]) > 0) c = Vector3.Lerp(c, liner, k * oLiner);
                if (beard != null && (k = beard[i]) > 0) c = Vector3.Lerp(c, whisker * (0.4f + 0.35f * mul.X), k * 0.9f);
                if (brows != null && brows[i] > 0) c = Vector3.Lerp(c, brow, brows[i] / 255f);
                c = Vector3.Clamp(c, Vector3.Zero, new Vector3(255));
                d[4 * i] = (byte)c.X; d[4 * i + 1] = (byte)c.Y; d[4 * i + 2] = (byte)c.Z; d[4 * i + 3] = 255;
            }
            Head.Set(S, S, d);

            // the iris of the game's dark brown eye in the chosen colour, keeping its rings
            var e = (byte[])_eye.Clone();
            int eyeColour = Math.Max(0, Math.Min(5, a.Get(66)));
            for (int y = 0; y < _eyeSize; y++)
                for (int x = 0; x < _eyeSize; x++)
                {
                    int i = (y * _eyeSize + x) * 4;
                    float r = (float)Math.Sqrt((x - _eyeSize * 0.5f) * (x - _eyeSize * 0.5f) + (y - _eyeSize * 0.5f) * (y - _eyeSize * 0.5f)) / _eyeSize;
                    e[i + 3] = 255;
                    if (r > 0.215f) continue;
                    float light = Math.Min(1.7f, (_eye[i] * 0.6f + _eye[i + 1] * 0.3f + _eye[i + 2] * 0.1f) / 42f), pupil = Math.Max(0, Math.Min(1, (r - 0.085f) / 0.02f)), rim = Math.Max(0, Math.Min(1, (0.215f - r) / 0.03f));
                    var c = (ownEyes != null ? Rgb(ownEyes.Value) * 0.7f : Iris[eyeColour]) * light * pupil * (0.45f + 0.55f * rim);
                    if (eyeColour == 2 && ownEyes == null) continue;
                    c = Vector3.Clamp(c, Vector3.Zero, new Vector3(255));
                    e[i] = (byte)c.X; e[i + 1] = (byte)c.Y; e[i + 2] = (byte)c.Z;
                }
            Eye.Set(_eyeSize, _eyeSize, e);
        }
    }
}
