#nullable disable
using System;
using System.Collections.Generic;
using System.Numerics;
using Nautilus2027.Formats.Home;

namespace Nautilus2027.Formats
{
    /// <summary>
    /// The shape of the bust / chest and the rear. Home has no sliders for them: these are the shapes the Revamped EBOOT makes for all clothes as they
    /// load, from where the vertices are: size and lift of each side of the bust, apart, the rear, lift of each side of it, and its width. They work like
    /// the Build shapes. The sums here and the ones in the EBOOT have to stay the same.
    /// </summary>
    public static class AvatarBust
    {
        public const int SizeId = 85, LiftId = 86, RearId = 87;
        // skin under clothes has its own names, because it follows a little less, so that it doesn't come through them; the other side's names are ^ 1
        private static readonly uint Size = HmCore.HashName("bustshape"), SkinSize = HmCore.HashName("bustskin"), Lift = HmCore.HashName("bustlift"), SkinLift = HmCore.HashName("bustliftskin"),
            ManSize = HmCore.HashName("chestshape"), SkinManSize = HmCore.HashName("chestskin"), Rear = HmCore.HashName("rearshape"), SkinRear = HmCore.HashName("rearskin"),
            Apart = 0x5a17b3c5, RearLift = 0x5a17b3c9, RearWide = 0x5a17b3cd;
        private static readonly uint FatShape = HmCore.HashName("fatshape");

        //                                        beside  height  wide   up     down   from   back   front  strength lift
        private static readonly float[] Woman = { 0.070f, 1.325f, 0.100f, 0.115f, 0.090f, 0.045f, 0.020f, 0.080f, 0.38f, 0.030f };
        private static readonly float[] Man = { 0.080f, 1.355f, 0.115f, 0.100f, 0.130f, 0.045f, 0.020f, 0.080f, 0.46f, 0.045f };
        private const float Spread = 0.65f, Middle = 0.4f, Fuller = 0.008f;

        /// <summary>The shapes for one mesh of an item worn on the body: only the ones that move any of it, and none if it doesn't follow Build.</summary>
        public static IEnumerable<HmBlendShape> Make(Vector3[] rest, List<HmBlendShape> own, bool female, bool skin)
        {
            if (!own.Exists(s => s.Name == FatShape) || own.Exists(s => s.Name == Size)) yield break;
            var c = female ? Woman : Man;
            float height = female ? 0.88f : 0.90f;
            uint size = female ? skin ? SkinSize : Size : skin ? SkinManSize : ManSize, lift = skin ? SkinLift : Lift;
            foreach (var (shape, name) in new[]
            {
                (Side(rest, Make(rest, c, false), 1), size), (Side(rest, Make(rest, c, false), -1), size ^ 1), (Side(rest, Make(rest, c, true), 1), lift), (Side(rest, Make(rest, c, true), -1), lift ^ 1),
                (Round(rest, height), skin ? SkinRear : Rear), (Spreading(rest, c), Apart), (Side(rest, More(rest, height, true), 1), RearLift), (Side(rest, More(rest, height, true), -1), RearLift ^ 1), (More(rest, height, false), RearWide),
            })
                if (shape != null) { shape.Name = name; yield return shape; }
        }

        /// <summary>The part of a shape on one side: 1 = the avatar's left (x above 0), -1 = its right. The middle 5 cm belong to both.</summary>
        private static HmBlendShape Side(Vector3[] rest, HmBlendShape s, int side)
        {
            if (s == null) return null;
            var at = new List<int>();
            var by = new List<float>();
            for (int k = 0; k < s.Vertices.Length; k++)
            {
                float w = Math.Min(1, 0.5f + side * 20 * rest[s.Vertices[k]].X);
                if (w <= 0) continue;
                at.Add(s.Vertices[k]);
                for (int i = 0; i < 3; i++) by.Add(s.Offsets[3 * k + i] * w);
            }
            return at.Count == 0 ? null : new HmBlendShape { Vertices = at.ToArray(), Offsets = by.ToArray() };
        }

        /// <summary>The bust apart: only sideways, 3 cm.</summary>
        private static HmBlendShape Spreading(Vector3[] rest, float[] c)
        {
            var at = new List<int>();
            var by = new List<float>();
            for (int i = 0; i < rest.Length; i++)
            {
                var p = rest[i];
                float side = Math.Abs(p.X), x = (side - c[0]) / c[2], dy = p.Y - c[1], y = dy / (dy > 0 ? c[3] : c[4]);
                float near = 1 - x * x - y * y, front = Math.Min(1, (p.Z - c[6]) / (c[7] - c[6]));
                if (near <= 0 || front <= 0) continue;
                at.Add(i);
                by.Add(near * near * (3 - 2 * near) * front * 0.03f * Math.Min(1, side / c[0]) * (p.X < 0 ? -1 : 1)); by.Add(0); by.Add(0);
            }
            return at.Count == 0 ? null : new HmBlendShape { Vertices = at.ToArray(), Offsets = by.ToArray() };
        }

        /// <summary>The rear lifted (up 4 cm, fuller above and less below) or wider (out 4 cm).</summary>
        private static HmBlendShape More(Vector3[] rest, float height, bool lift)
        {
            var at = new List<int>();
            var by = new List<float>();
            for (int i = 0; i < rest.Length; i++)
            {
                var p = rest[i];
                float side = Math.Abs(p.X), x = (side - 0.075f) / 0.135f, dy = p.Y - height, y = dy / (dy > 0 ? 0.125f : 0.140f);
                if (x < 0) x *= 0.55f;
                float near = 1 - x * x - y * y, back = Math.Min(1, -p.Z / 0.070f);
                if (near <= 0 || back <= 0) continue;
                float f = near * near * (3 - 2 * near) * back;
                at.Add(i);
                by.Add(lift ? 0 : 0.04f * f * Math.Min(1, side / 0.075f) * (p.X < 0 ? -1 : 1)); by.Add(lift ? 0.04f * f : 0); by.Add(lift ? -0.025f * y * f : 0);
            }
            return at.Count == 0 ? null : new HmBlendShape { Vertices = at.ToArray(), Offsets = by.ToArray() };
        }

        private static HmBlendShape Make(Vector3[] rest, float[] c, bool lift)
        {
            var at = new List<int>();
            var by = new List<float>();
            for (int i = 0; i < rest.Length; i++)
            {
                var p = rest[i];
                float side = Math.Abs(p.X), x = (side - c[0]) / c[2], dy = p.Y - c[1], y = dy / (dy > 0 ? c[3] : c[4]);
                if (lift && x < 0) x *= Middle;                                                          // the middle goes along
                float near = 1 - x * x - y * y, front = Math.Min(1, (p.Z - c[6]) / (c[7] - c[6]));
                if (near <= 0 || front <= 0) continue;
                float f = near * near * (3 - 2 * near) * front;
                at.Add(i);
                if (lift) { by.Add(0); by.Add(c[9] * f); by.Add(Fuller * y * f); continue; }        // fuller above when lifted, below when dropped
                f *= c[8];
                by.Add((side - c[0]) * f * Spread * Math.Min(1, side / c[0]) * (p.X < 0 ? -1 : 1)); // nothing sideways in the middle
                by.Add(dy * f * Spread);
                by.Add((p.Z - c[5]) * f);
            }
            return at.Count == 0 ? null : new HmBlendShape { Vertices = at.ToArray(), Offsets = by.ToArray() };
        }

        /// <summary>The rear: like the chest, but backwards, with a fuller curve.</summary>
        private static HmBlendShape Round(Vector3[] rest, float height)
        {
            const float Side = 0.075f, Wide = 0.135f, Up = 0.125f, Down = 0.140f, From = 0.010f, Behind = 0.070f, Strength = 0.56f, Out = 0.8f, Inner = 0.55f;
            var at = new List<int>();
            var by = new List<float>();
            for (int i = 0; i < rest.Length; i++)
            {
                var p = rest[i];
                float side = Math.Abs(p.X), x = (side - Side) / Wide, dy = p.Y - height, y = dy / (dy > 0 ? Up : Down);
                if (x < 0) x *= Inner;
                float near = 1 - x * x - y * y, back = Math.Min(1, -p.Z / Behind);
                if (near <= 0 || back <= 0) continue;
                float f = 0.5f * near * (near * (3 - 2 * near) + 2 - near) * back * Strength;
                at.Add(i);
                by.Add((side - Side) * f * Out * Math.Min(1, side / Side) * (p.X < 0 ? -1 : 1));
                by.Add(dy * f * Out);
                by.Add((p.Z + From) * f);
            }
            return at.Count == 0 ? null : new HmBlendShape { Vertices = at.ToArray(), Offsets = by.ToArray() };
        }

        /// <summary>How much of each shape shows. Every woman's bust is a little bigger from the start.</summary>
        public static void Weights(AvatarExtras.Effect e, Dictionary<uint, float> d)
        {
            void Put(uint cloth, uint skin, float w) { if (w != 0) { d[cloth] = w; d[skin] = w * (w > 0 ? 0.86f : 1.14f); } }
            void Bust(float size, float lift, uint side)
            {
                float big = Math.Max(0, size);
                Put(Size ^ side, SkinSize ^ side, 0.5f + size * (size > 0 ? 1.15f : 1.1f));
                Put(ManSize ^ side, SkinManSize ^ side, size * (size > 0 ? 1.5f : 0.6f));
                if (lift != 0) { d[Lift ^ side] = lift > 0 ? lift : lift * (1 + 0.5f * big); d[SkinLift ^ side] = lift > 0 ? lift * (1 - 0.25f * big) : d[Lift ^ side]; }
            }
            Bust(e.BustLeft, e.LiftLeft, 0);
            Bust(e.BustRight, e.LiftRight, 1);
            Put(Rear, SkinRear, e.Rear * (e.Rear > 0 ? 0.75f : 0.35f));
            if (e.Apart != 0) d[Apart] = e.Apart;
            if (e.RearLiftLeft != 0) d[RearLift] = e.RearLiftLeft;
            if (e.RearLiftRight != 0) d[RearLift ^ 1] = e.RearLiftRight;
            if (e.RearWidth != 0) d[RearWide] = e.RearWidth;
        }
    }
}
