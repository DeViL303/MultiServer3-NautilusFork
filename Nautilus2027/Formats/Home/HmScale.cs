#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Nautilus2027.Formats.Home
{
    /// <summary>
    /// Uniform scaling of a model about its origin (the point Home places it by): every vertex position and the
    /// bounding spheres. Normals, tangents, UVs, colours, materials and textures stay as they are.
    /// </summary>
    public static class HmScale
    {
        public const double MinPercent = 0.10, MaxPercent = 10000.00;

        public static bool IsIdentity(double factor) => Math.Abs(factor - 1) < 1e-12;

        public static double FactorFromPercent(double percent)
        {
            if (double.IsNaN(percent) || percent < MinPercent - 1e-9 || percent > MaxPercent + 1e-9)
                throw new ArgumentOutOfRangeException(nameof(percent), $"Scale must be {MinPercent:0.00}% to {MaxPercent:0.00}%.");
            if (Math.Abs(percent * 100 - Math.Round(percent * 100)) > 1e-6)
                throw new ArgumentOutOfRangeException(nameof(percent), "Scale takes at most two decimal places.");
            return Math.Round(percent, 2) / 100.0;
        }

        // ---- the scale of the conversion running on this flow (1 when none is set): model, skeleton and animation
        // conversions use it wherever they read geometry, a skeleton or a clip, so everything in one output matches.
        private static readonly System.Threading.AsyncLocal<double> _current = new System.Threading.AsyncLocal<double>();
        public static double Current => _current.Value > 0 ? _current.Value : 1;

        public static IDisposable Use(double factor)
        {
            double previous = _current.Value;
            _current.Value = factor;
            return new Restore(() => _current.Value = previous);
        }

        private sealed class Restore : IDisposable
        {
            private Action _a;
            public Restore(Action a) { _a = a; }
            public void Dispose() { _a?.Invoke(); _a = null; }
        }

        /// <summary>Cloth holds extra position data this doesn't rewrite, so those meshes can't be scaled.
        /// Skinned meshes can: scale their skeleton (SKN) and clips (ANI) by the same amount.</summary>
        public static void CheckScalable(HmModel m)
        {
            if (m.Meshes.Any(me => me.HasDeformers))
                throw new NotSupportedException("This model has cloth, whose extra position data can't be scaled; use 100% for this one.");
        }

        public static bool IsSkinned(HmModel m)
        {
            uint bi = HmCore.HashName("IN.blendIndices"), bw = HmCore.HashName("IN.blendWeights");
            return m.Skeleton != 0 || m.Meshes.Any(me => me.Fields.Any(f => f.Name == bi || f.Name == bw));
        }

        /// <summary>A copy of the skeleton with its bind-pose joint offsets scaled (rotations and joint scales unchanged).</summary>
        public static HmSkeletonFile ScaleSkeleton(HmSkeletonFile sk, double s)
        {
            if (sk == null || IsIdentity(s)) return sk;
            return new HmSkeletonFile
            {
                Key = sk.Key, OwnsMemory = sk.OwnsMemory, HasExtras = sk.HasExtras,
                Joints = sk.Joints.Select(j => new SkJoint
                {
                    Index = j.Index, Hash = j.Hash, Flags = j.Flags, Parent = j.Parent, NextSibling = j.NextSibling, FirstChild = j.FirstChild,
                    Q = (double[])j.Q.Clone(), T = j.T.Select(x => x * s).ToArray(), S = (double[])j.S.Clone(), TW = j.TW, SW = j.SW,
                }).ToList(),
            };
        }

        // ---- playback speed of the clips converted on this flow (1 when none is set)
        public const double MinSpeedPercent = 1, MaxSpeedPercent = 400;
        private static readonly System.Threading.AsyncLocal<double> _speed = new System.Threading.AsyncLocal<double>();
        public static double CurrentSpeed => _speed.Value > 0 ? _speed.Value : 1;

        public static double SpeedFromPercent(double percent)
        {
            if (double.IsNaN(percent) || percent < MinSpeedPercent - 1e-9 || percent > MaxSpeedPercent + 1e-9)
                throw new ArgumentOutOfRangeException(nameof(percent), $"Speed must be {MinSpeedPercent:0}% to {MaxSpeedPercent:0}%.");
            if (Math.Abs(percent * 100 - Math.Round(percent * 100)) > 1e-6)
                throw new ArgumentOutOfRangeException(nameof(percent), "Speed takes at most two decimal places.");
            return Math.Round(percent, 2) / 100.0;
        }

        public static IDisposable UseSpeed(double factor)
        {
            double previous = _speed.Value;
            _speed.Value = factor;
            return new Restore(() => _speed.Value = previous);
        }

        /// <summary>
        /// A copy of the clip played <paramref name="k"/> times as fast: key times and the duration divided by k, tangents
        /// (slopes per second) multiplied by k, so the curve's shape is the same, only quicker. The root-motion block holds
        /// the clip's total movement, which stays the same (the same distance, covered in less time).
        /// </summary>
        public static HmAnimClip SpeedClip(HmAnimClip c, double k)
        {
            if (c == null || IsIdentity(k)) return c;
            if (!(k > 0) || !double.IsFinite(k)) throw new ArgumentOutOfRangeException(nameof(k));
            return new HmAnimClip
            {
                Duration = (float)(c.Duration / k), Flags = c.Flags, Timeblocks = c.Timeblocks, ChannelCount = c.ChannelCount,
                TypeCounts = c.TypeCounts == null ? new int[5] : (int[])c.TypeCounts.Clone(),
                HasLocomotion = c.HasLocomotion, Locomotion = c.Locomotion == null ? null : (float[])c.Locomotion.Clone(),
                Items = c.Items.Select(it => new AniItem
                {
                    Hash = it.Hash,
                    Channels = it.Channels.Select(ch => new AniChannel
                    {
                        Name = ch.Name,
                        Constant = ch.Constant == null ? null : (double[])ch.Constant.Clone(),
                        Keys = ch.Keys.Select(key => new AniKey { T = key.T / k, V = (double[])key.V.Clone(), G = key.G.Select(g => g * k).ToArray() }).ToList(),
                    }).ToList(),
                }).ToList(),
            };
        }

        /// <summary>The clip with this conversion's scale and speed applied.</summary>
        public static HmAnimClip Adjust(HmAnimClip c) => SpeedClip(ScaleClip(c, Current), CurrentSpeed);

        /// <summary>A copy of the clip with its joint translations (values and slopes) and root-motion translations scaled.</summary>
        public static HmAnimClip ScaleClip(HmAnimClip c, double s)
        {
            if (c == null || IsIdentity(s)) return c;
            double[] Mul3(double[] v) { var o = (double[])v.Clone(); for (int k = 0; k < Math.Min(3, o.Length); k++) o[k] *= s; return o; }
            var outC = new HmAnimClip
            {
                Duration = c.Duration, Flags = c.Flags, Timeblocks = c.Timeblocks, ChannelCount = c.ChannelCount,
                TypeCounts = c.TypeCounts == null ? new int[5] : (int[])c.TypeCounts.Clone(),
                HasLocomotion = c.HasLocomotion, Locomotion = c.Locomotion == null ? null : (float[])c.Locomotion.Clone(),
                Items = c.Items.Select(it => new AniItem
                {
                    Hash = it.Hash,
                    Channels = it.Channels.Select(ch =>
                    {
                        bool tr = ch.Name == HmAnimation.HTranslate;
                        return new AniChannel
                        {
                            Name = ch.Name,
                            Constant = ch.Constant == null ? null : tr ? Mul3(ch.Constant) : (double[])ch.Constant.Clone(),
                            Keys = ch.Keys.Select(k => new AniKey { T = k.T, V = tr ? Mul3(k.V) : (double[])k.V.Clone(), G = tr ? Mul3(k.G) : (double[])k.G.Clone() }).ToList(),
                        };
                    }).ToList(),
                }).ToList(),
            };
            if (outC.Locomotion != null && outC.Locomotion.Length == 16)
                foreach (int k in new[] { 4, 5, 6, 12, 13, 14 }) outC.Locomotion[k] = (float)(outC.Locomotion[k] * s);   // start translation, end delta translation
            return outC;
        }

        public static void ScaleModel(HmModel m, double s)
        {
            if (IsIdentity(s)) return;
            CheckScalable(m);
            foreach (var me in m.Meshes) ScaleMesh(me, s);
            if (m.ModelBound != null && m.ModelBound.Length == 4) m.ModelBound = ScaleSphere(m.ModelBound, s);
        }

        private static float[] ScaleSphere(float[] b, double s) =>
            new[] { (float)(b[0] * s), (float)(b[1] * s), (float)(b[2] * s), (float)(b[3] * s) };

        private static void ScaleMesh(HmMesh me, double s)
        {
            var f = me.Fields.FirstOrDefault(x => x.Name == HmCore.HPosition);
            if (f == null) return;
            var d = me.Vertices;
            for (int i = 0; i < me.VertexCount; i++)
            {
                int o = i * me.Stride + f.Offset;
                for (int k = 0; k < Math.Min(3, (int)f.Count); k++)
                {
                    switch (f.Type)
                    {
                        case HmCore.StFloat:
                        {
                            int p = o + 4 * k;
                            float v = BitConverter.Int32BitsToSingle(d[p] << 24 | d[p + 1] << 16 | d[p + 2] << 8 | d[p + 3]);
                            int bits = BitConverter.SingleToInt32Bits((float)(v * s));
                            d[p] = (byte)(bits >> 24); d[p + 1] = (byte)(bits >> 16); d[p + 2] = (byte)(bits >> 8); d[p + 3] = (byte)bits;
                            break;
                        }
                        case HmCore.StHalf:
                        {
                            int p = o + 2 * k;
                            var h = BitConverter.UInt16BitsToHalf((ushort)(d[p] << 8 | d[p + 1]));
                            double nv = (double)h * s;
                            if (Math.Abs(nv) > 65504) throw new InvalidDataException("a vertex position stored as half precision would go out of range at this scale");
                            ushort u = BitConverter.HalfToUInt16Bits((Half)nv);
                            d[p] = (byte)(u >> 8); d[p + 1] = (byte)u;
                            break;
                        }
                        case HmCore.StShort:
                        case HmCore.StShortNorm:
                        {
                            int p = o + 2 * k;
                            short v = (short)(d[p] << 8 | d[p + 1]);
                            double nv = Math.Round(v * s);
                            if (nv < -32767 || nv > 32767) throw new InvalidDataException("a vertex position stored as 16-bit integers would go out of range at this scale");
                            short w = (short)nv;
                            d[p] = (byte)(w >> 8); d[p + 1] = (byte)w;
                            break;
                        }
                        default:
                            throw new NotSupportedException($"vertex positions stored as type {f.Type} can't be scaled");
                    }
                }
            }
            foreach (var sh in me.Shapes)
            {
                for (int i = 0; i < sh.Offsets.Length; i++) sh.Offsets[i] = (float)(sh.Offsets[i] * s);
                sh.Scale = 0;
            }
            if (me.Bound != null && me.Bound.Length == 4) me.Bound = ScaleSphere(me.Bound, s);
        }

        /// <summary>Scales the positions of a model loaded from GLB / FBX / OBJ (refuses skinned parts).</summary>
        public static void ScaleSource(SourceDoc doc, double s, bool allowSkinned)
        {
            if (IsIdentity(s)) return;
            var inner = doc.Collect;
            var done = new HashSet<SourcePart>(ReferenceEqualityComparer.Instance);   // Collect may hand back the same parts again
            doc.Collect = mode =>
            {
                var parts = inner(mode);
                foreach (var p in parts)
                {
                    if (!done.Add(p)) continue;
                    if (p.Skin != null && !allowSkinned) throw new NotSupportedException("This model is skinned: scaled GLB / FBX output would need its skeleton scaled too, which this path doesn't do. Convert it to MDL (then scale its SKN and ANI by the same amount on the ANI / SKN tab), or use 100%.");
                    for (int i = 0; i < p.P.Count; i++) p.P[i] = new V3(p.P[i].X * s, p.P[i].Y * s, p.P[i].Z * s);
                    p.Shapes = p.Shapes?.Select(x => x.Map(d => d * s)).ToList();
                }
                return parts;
            };
        }
    }
}
