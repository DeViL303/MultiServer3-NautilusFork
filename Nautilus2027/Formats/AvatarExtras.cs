#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;

namespace Nautilus2027.Formats
{
    /// <summary>
    /// What the Revamped EBOOT adds to an avatar: sizes and shapes (its settings 132 to 149) and a skin and an eye colour of its own. The file has
    /// no room for them, so they are in the lowest bits of ordinary settings, where they don't show:
    ///   3 bits of each make-up colour (88-90, 97-105), 1 bit of the face and body sliders 9-58 and 72-81, a 4th bit of the make-up colours and 1 bit
    ///   of 59-64: a mark of 16 bits, then 18 numbers of 6 or 5 bits (EBOOT v28 and later). Files of v17 to v27 have another mark and only the first 96 bits.
    ///   the hair, facial hair and eyebrow colours (82-84, 91-96): the skin colour (5 bits each of red, green, blue) and the eye colour (4 bits each).
    /// Without a mark there are none, and nothing in the file is touched. AvatarFile.Set and SetColour keep these bits when something else is changed.
    /// The bust's size and lift and the rear's size are the settings 85 to 87, whole numbers.
    /// </summary>
    public static class AvatarExtras
    {
        /// <summary>The Avatar tab offers and shows all this (R held for five seconds). Off: only what Home itself has; the rest is kept in the file all the same.</summary>
        public static bool Shown;

        public const int First = 132, Count = 18, Last = First + Count - 1;
        public const int HeadSize = 132, NeckLength = 133, NoseLength = 134, BodyWidth = 135, BustSide = 136, BustUneven = 137, NoseTilt = 138, NeckThickness = 139, NeckBulk = 140,
            FeetSize = 141, HandSize = 142, BustApart = 143, BodyTall = 144, RearLift = 145, RearWidth = 146, RearUneven = 147, FeetSide = 148, HandSide = 149;
        public const int SkinColour = 126, EyeColour = 129;     // red; green and blue follow

        public enum Layout { None, Old, New }

        private const int Mark = 0x6B59, OldMark = 0xAD6, OldMark2 = 0x5B9;
        private static readonly (int At, int Many, int Shift, int Bits)[] Runs = { (88, 3, 0, 3), (97, 9, 0, 3), (9, 50, 0, 1), (72, 10, 0, 1), (88, 3, 3, 1), (97, 9, 3, 1), (59, 6, 0, 1) };
        private const int OldRuns = 4;
        private static readonly int[] Six = { HeadSize, NeckLength, NoseLength, BodyWidth, BodyTall, BustApart, RearLift, RearWidth };
        private static readonly int[] Five = { BustSide, BustUneven, NoseTilt, NeckThickness, NeckBulk, FeetSize, HandSize, RearUneven, FeetSide, HandSide };

        public static bool IsExtra(int id) => id >= First && id <= Last;
        public static bool IsOwnColour(int id) => id == SkinColour || id == EyeColour;

        /// <summary>How many steps a value has each way: 100 is this many.</summary>
        public static int Steps(int id) => Array.IndexOf(Six, id) >= 0 ? 31 : 15;

        private static int Round(int n, int by) => n < 0 ? -((-n + by / 2) / by) : (n + by / 2) / by;
        private static int Limit(int v) => Math.Max(-100, Math.Min(100, v));
        private static int ToSteps(int id, int value) => Round(Limit(value) * Steps(id), 100);
        /// <summary>The value the file can hold that is nearest to this one.</summary>
        public static int Nearest(int id, int value) => Round(ToSteps(id, value) * 100, Steps(id));

        // ------------------------------------------------------------------ the bits

        private static List<bool> Bits(byte[] c, int runs)
        {
            var b = new List<bool>(114);
            for (int r = 0; r < runs; r++)
                for (int i = 0; i < Runs[r].Many; i++)
                    for (int k = Runs[r].Bits - 1; k >= 0; k--) b.Add((c[Runs[r].At + i] >> (Runs[r].Shift + k) & 1) != 0);
            return b;
        }

        private static void Put(byte[] c, List<bool> b)
        {
            int at = 0;
            foreach (var r in Runs)
                for (int i = 0; i < r.Many; i++)
                {
                    int v = c[r.At + i];
                    for (int k = r.Bits - 1; k >= 0; k--) v = b[at++] ? v | 1 << (r.Shift + k) : v & ~(1 << (r.Shift + k));
                    c[r.At + i] = (byte)(v == 101 && r.Bits == 1 && r.Shift == 0 ? 99 : v);     // a slider stops at 100
                }
        }

        private static int Take(List<bool> b, ref int at, int bits)
        {
            int v = 0;
            while (bits-- > 0) v = v << 1 | (b[at++] ? 1 : 0);
            return v;
        }

        public static Layout LayoutOf(byte[] c)
        {
            var b = Bits(c, 2);
            int at = 0;
            int first = Take(b, ref at, 16);
            return first == Mark ? Layout.New : first >> 4 == OldMark ? Layout.Old : Layout.None;
        }

        /// <summary>All 18 values (index = setting - First), 0 where there are none.</summary>
        public static int[] Read(byte[] c) => Read(c, out _);

        public static int[] Read(byte[] c, out Layout layout)
        {
            var v = new int[Count];
            layout = LayoutOf(c);
            if (layout == Layout.None) return v;
            var b = Bits(c, layout == Layout.New ? Runs.Length : OldRuns);
            int at;
            if (layout == Layout.New)
            {
                at = 16;
                foreach (int id in Six) v[id - First] = Value(Take(b, ref at, 6) - 32, 31);
                foreach (int id in Five) v[id - First] = Value(Take(b, ref at, 5) - 16, 15);
                return v;
            }
            at = 12;
            for (int i = 0; i < 4; i++) v[i] = Value(Take(b, ref at, 6) - 32, 31);
            v[BodyTall - First] = v[BodyWidth - First];                 // there was one size for the body
            if (Take(b, ref at, 12) != OldMark2) return v;
            for (int i = 4; i < 12; i++) v[i] = Value(Take(b, ref at, 6) - 32, 31);
            v[BustUneven - First] = -v[BustUneven - First];             // it said how much more the other side had
            return v;
        }

        private static int Value(int steps, int of) => Limit(Round(steps * 100, of));

        /// <summary>Puts these values in, in the new layout.</summary>
        public static void Write(byte[] c, int[] v)
        {
            var b = new List<bool>(114);
            void Add(int n, int bits) { while (bits-- > 0) b.Add((n >> bits & 1) != 0); }
            Add(Mark, 16);
            foreach (int id in Six) Add(ToSteps(id, v[id - First]) + 32, 6);
            foreach (int id in Five) Add(ToSteps(id, v[id - First]) + 16, 5);
            Put(c, b);
        }

        /// <summary>An avatar of the old layout in the new one; any other as it is.</summary>
        public static byte[] Modern(byte[] c)
        {
            c = (byte[])c.Clone();
            var v = Read(c, out var layout);
            if (layout != Layout.Old) return c;
            c[AvatarBust.LiftId] = unchecked((byte)(sbyte)Limit((sbyte)c[AvatarBust.LiftId] - v[BustUneven - First]));   // was the left side's, is both sides' now
            Write(c, v);
            return c;
        }

        public static int Get(byte[] c, int id) => Read(c)[id - First];

        /// <summary>One value changed. The first one ever puts the mark in; an old layout becomes a new one.</summary>
        public static void Set(byte[] c, int id, int value)
        {
            int now = Read(c, out var layout)[id - First];
            if (now == value || layout != Layout.Old && ToSteps(id, now) == ToSteps(id, value)) return;       // the old layout had more steps for some
            var m = Modern(c);
            var v = Read(m);
            v[id - First] = value;
            if (id == BustUneven && ToSteps(id, value) == 0) v[BustSide - First] = 0;       // even again: also in size, as in Home
            Write(m, v);
            Array.Copy(m, c, c.Length);
        }

        // ------------------------------------------------------------------ skin and eye colour

        /// <summary>The colours that the 12 skin tones and the 6 eye colours look like.</summary>
        public static readonly int[] Tones = { 0x291808, 0x392918, 0x4A3921, 0x5A4231, 0x6B5242, 0x7B634A, 0x8C735A, 0x9C846B, 0xAD9473, 0xBD9C84, 0xCEAD94, 0xDEBD9C };
        public static readonly int[] Eyes = { 0x29316B, 0xA5CED6, 0x4A1810, 0xC6AD5A, 0x8C4221, 0x63A563 };

        private static int OwnMark(byte[] c) { int m = 0; for (int k = 0; k < 3; k++) m = m << 4 | (c[91 + k] & 1) << 3 | c[94 + k] & 7; return m; }

        /// <summary>The avatar's own colour (0xRRGGBB), or null when it uses a ready-made one.</summary>
        public static int? OwnColour(byte[] c, int id)
        {
            int mark = OwnMark(c);
            bool both = (mark & 0x777) == 0x253, eyes = (mark & 0x777) == 0x536, skin = mark == 0xD2E;
            if (id == SkinColour ? !both && !skin : !both && !eyes) return null;
            int rgb = 0;
            for (int k = 0; k < 3; k++)
            {
                int a = c[82 + k], b = c[91 + k], d = c[94 + k];
                int five = id == SkinColour ? (a & 7) << 2 | b >> 1 & 3 : (a >> 3 & 1) << 4 | (b >> 3 & 1) << 3 | (d >> 3 & 1) << 2 | (b & 1) << 1 | a >> 3 & 1;
                rgb = rgb << 8 | five << 3 | five >> 2;
            }
            return rgb;
        }

        public static void SetOwnColour(byte[] c, int id, int? rgb)
        {
            int? skin = id == SkinColour ? rgb : OwnColour(c, SkinColour), eyes = id == EyeColour ? rgb : OwnColour(c, EyeColour);
            if (skin == null && eyes == null)
            {
                if (OwnColour(c, id) != null) c[94] ^= 1;       // only the mark goes
                return;
            }
            int[] marks = skin != null && eyes != null ? new[] { 2, 5, 3 } : skin != null ? new[] { 13, 2, 14 } : new[] { 5, 3, 6 };
            for (int k = 0; k < 3; k++)
            {
                int a = c[82 + k], b = c[91 + k], d = c[94 + k] & ~7 | marks[k] & 7;
                if (skin != null)
                {
                    int v = ((skin.Value >> (16 - 8 * k) & 255) * 31 + 127) / 255;
                    a = a & ~7 | v >> 2;
                    b = b & ~7 | (v & 3) << 1 | (eyes == null ? marks[k] >> 3 : 0);
                }
                if (eyes != null)
                {
                    int v = ((eyes.Value >> (16 - 8 * k) & 255) * 15 + 127) / 255;
                    a = a & ~8 | v & 8;
                    b = b & ~9 | (v & 4) << 1 | v & 1;
                    d = d & ~8 | (v & 2) << 2;
                }
                c[82 + k] = (byte)a; c[91 + k] = (byte)b; c[94 + k] = (byte)d;
            }
        }

        // ------------------------------------------------------------------ changing the settings these are in

        /// <summary>Which bits of a colour belong to something else.</summary>
        public static int KeptInColour(byte[] c, int id)
        {
            if (id >= 82 && id <= 84 || id >= 91 && id <= 96) return OwnColour(c, EyeColour) != null ? 15 : OwnColour(c, SkinColour) != null ? 7 : 0;
            if (id >= 88 && id <= 90 || id >= 97 && id <= 105) { var l = LayoutOf(c); return l == Layout.New ? 15 : l == Layout.Old ? 7 : 0; }
            return 0;
        }

        /// <summary>The nearest colour value that leaves those bits alone.</summary>
        public static byte ColourValue(byte[] c, int id, int value)
        {
            int mask = KeptInColour(c, id);
            if (mask == 0) return (byte)value;
            int v = value & ~mask | c[id] & mask;
            if (v - value > (mask + 1) / 2 && v - mask - 1 >= 0) v -= mask + 1;
            else if (value - v > (mask + 1) / 2 && v + mask + 1 <= 255) v += mask + 1;
            return (byte)v;
        }

        /// <summary>A slider whose lowest bit is part of the values above goes to the next number that has the same bit.</summary>
        public static int SliderValue(byte[] c, int id, int value)
        {
            bool old = id >= 9 && id <= 58 || id >= 72 && id <= 81, wrinkle = id >= 59 && id <= 64;
            if (!old && !wrinkle) return value;
            int now = unchecked((sbyte)c[id]);
            if (((now ^ value) & 1) == 0) return value;
            var l = LayoutOf(c);
            if (l == Layout.None || wrinkle && l == Layout.Old) return value;
            int v = value > now ? value + 1 : value - 1, top = Math.Abs(value) > 100 ? 127 : 100;
            if (v > top || v < -top || wrinkle && v < 0) v = value > now ? value - 1 : value + 1;
            return v;
        }

        /// <summary>True when two versions of a setting only differ by these bits having come or gone.</summary>
        public static bool SameToSee(byte[] a, byte[] b, int id)
        {
            if (a[id] == b[id]) return true;
            if (id >= 82 && id <= 84 || id >= 91 && id <= 96) return OwnMark(a) != OwnMark(b) && a[id] >> 4 == b[id] >> 4;
            if (LayoutOf(a) == LayoutOf(b)) return false;
            if (id >= 88 && id <= 90 || id >= 97 && id <= 105) return a[id] >> 4 == b[id] >> 4;
            return id >= 9 && id <= 81 && Math.Abs((sbyte)a[id] - (sbyte)b[id]) == 1;
        }

        /// <summary>A mix of two avatars' values and colours (0 = a, 100 = b), put into r, the mix of everything else.</summary>
        internal static void Blend(byte[] a, byte[] b, double t, byte[] r)
        {
            int[] x = Read(a, out var la), y = Read(b, out var lb);
            if (la != Layout.None || lb != Layout.None) Write(r, x.Zip(y, (p, q) => (int)Math.Round(p + (q - p) * t)).ToArray());
            else if (LayoutOf(r) != Layout.None) r[88] ^= 1;            // a mark by chance
            int? Mix(int id)
            {
                int? p = OwnColour(a, id), q = OwnColour(b, id);
                if (p == null || q == null) return t < 0.5 ? p : q;
                int o = 0;
                for (int s = 16; s >= 0; s -= 8) o |= (int)Math.Round((p.Value >> s & 255) + ((q.Value >> s & 255) - (p.Value >> s & 255)) * t) << s;
                return o;
            }
            int? skin = Mix(SkinColour), eyes = Mix(EyeColour);
            SetOwnColour(r, SkinColour, skin);
            SetOwnColour(r, EyeColour, eyes);
        }

        // ------------------------------------------------------------------ what they do

        /// <summary>The numbers the EBOOT gives the body for an avatar (Person::Update there), 1 = 100.</summary>
        public sealed class Effect
        {
            public float BustLeft, BustRight, LiftLeft, LiftRight, Apart, Rear, RearLiftLeft, RearLiftRight, RearWidth;
            public float Width = 1, Tall = 1;                                    // times
            public float FootLeft = 1, FootRight = 1, HandLeft = 1, HandRight = 1;
            public readonly Dictionary<int, float> Rig = new Dictionary<int, float>();      // more on the head rig's own settings
        }

        public static Effect EffectOf(AvatarFile a)
        {
            var v = Read(a.Controls, out var layout);
            int X(int id) => v[id - First];
            float P(int n) => Limit(n) / 100f;
            float Part(int id, float up, float down) { float f = X(id) / 100f; return f * (f < 0 ? down : up); }
            int size = a.Get(AvatarBust.SizeId), lift = a.Get(AvatarBust.LiftId) - (layout == Layout.Old ? X(BustUneven) : 0);
            var e = new Effect
            {
                BustLeft = P(size), BustRight = P(size + 2 * X(BustSide)), LiftLeft = P(lift + X(BustUneven)), LiftRight = P(lift - X(BustUneven)), Apart = P(X(BustApart)),
                Rear = P(a.Get(AvatarBust.RearId)), RearLiftLeft = P(X(RearLift) + X(RearUneven)), RearLiftRight = P(X(RearLift) - X(RearUneven)), RearWidth = P(X(RearWidth)),
                Width = 1 + Part(BodyWidth, 0.5f, 0.5f), Tall = 1 + Part(BodyTall, 0.5f, 0.5f),
            };
            float Foot(int n) { float f = P(n); return 1 + f * (f < 0 ? 0.4f : 1f); }
            float Hand(int n) { float f = P(n); return 1 + f * (f < 0 ? 0.4f : 0.8f); }
            e.FootLeft = Foot(X(FeetSize) + X(FeetSide)); e.FootRight = Foot(X(FeetSize) - X(FeetSide));
            e.HandLeft = Hand(X(HandSize) + X(HandSide)); e.HandRight = Hand(X(HandSize) - X(HandSide));
            float head = Part(HeadSize, 10, 7);
            void More(int setting, float by) { if (by != 0) e.Rig[setting] = by; }
            More(11, head); More(12, head); More(73, head < 0 ? head * 0.4285714f : head);      // a smaller head loses less depth, so it keeps its shape
            More(44, Part(NeckLength, 8, 2)); More(43, Part(NeckThickness, 4, 2)); More(9, Part(NeckBulk, 1.5f, 1.2f));
            More(32, Part(NoseLength, 3, 2)); More(31, Part(NoseTilt, 5, 5));
            return e;
        }
    }
}
