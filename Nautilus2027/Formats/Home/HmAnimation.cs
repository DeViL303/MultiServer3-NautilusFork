#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

// Home animation clips (.ANI, FpAnimClipDef 'AC11'). Layout from the HDK eboot's debug info (FpAnimClipDef, FpAnimItem,
// FpAnimChannelInfo, FpAnimTimeblockIndex, FpAnimTimeblock, FpAnimTimeblockChannelHeader) and the HOME_DEV_KIT reader
// (ws/mdlb/src/11.js) / writer (ws/fanwork/ac11.py, verified in game):
//   +0 'AC11' +4 flags +8 duration +12 item count +14 timeblock count +16 channel count
//   +20 constants (vec4) +24 constant index array +28 timeblock index (timeMin, start, end) +32 locomotion info
//   +36 end of SPU DMA +40 channel-name hashes +44 channel infos +48 items (joint hash, channel count, channel infos)
//   +52 hermite keys (value, tangent vec4) +56 half hermite +60 packed bitstream +64 packing specs +68 spec index
//   +72 key transforms +76 transform index +80 channel count per type +90 first channel per type
//   (types: 0 constant, 1 constant-indexed, 2 hermite, 3 half hermite, 4 packed hermite).
// A timeblock: u16 time type (0 float / 1 byte / 2 short), s16 animated channel count, f32 time offset, f32 time step,
// then 8 B per animated channel (s32 first-key bit index, s16 key count - 1, s16 first time index), then the times.
// Keys are joined with cubic Hermite curves; tangents are per second. Rotations are quaternions, normalised after evaluation.
namespace Nautilus2027.Formats.Home
{
    public sealed class AniKey
    {
        public double T;
        public double[] V = new double[4];
        public double[] G = new double[4];
    }

    public sealed class AniChannel
    {
        public uint Name;            // hash of rotate / translate / scale (or a user channel)
        /// <summary>Value of a constant channel; null for an animated one.</summary>
        public double[] Constant;
        public List<AniKey> Keys = new List<AniKey>();
        public bool IsConstant => Constant != null;

        /// <summary>Value at time t (cubic Hermite between keys, held before the first / after the last key).</summary>
        public double[] Evaluate(double t) => Evaluate(t, out _);

        public double[] Evaluate(double t, out double[] derivative)
        {
            derivative = new double[4];
            if (Constant != null) return (double[])Constant.Clone();
            int n = Keys.Count;
            if (n == 0) return new double[] { 0, 0, 0, 1 };
            if (n == 1 || t <= Keys[0].T) return (double[])(t <= Keys[0].T && n > 1 ? Keys[0].V : Keys[n - 1].V).Clone();
            if (t >= Keys[n - 1].T) return (double[])Keys[n - 1].V.Clone();
            int lo = 0, hi = n - 1;
            while (hi - lo > 1) { int mid = (lo + hi) / 2; if (Keys[mid].T <= t) lo = mid; else hi = mid; }
            var a = Keys[lo]; var b = Keys[lo + 1];
            double dt = b.T - a.T;
            if (!(dt > 0)) return (double[])a.V.Clone();
            double u = (t - a.T) / dt, u2 = u * u, u3 = u2 * u;
            double h00 = 2 * u3 - 3 * u2 + 1, h10 = (u3 - 2 * u2 + u) * dt, h01 = -2 * u3 + 3 * u2, h11 = (u3 - u2) * dt;
            double d00 = (6 * u2 - 6 * u) / dt, d10 = 3 * u2 - 4 * u + 1, d01 = (-6 * u2 + 6 * u) / dt, d11 = 3 * u2 - 2 * u;
            var r = new double[4];
            for (int i = 0; i < 4; i++)
            {
                r[i] = h00 * a.V[i] + h10 * a.G[i] + h01 * b.V[i] + h11 * b.G[i];
                derivative[i] = d00 * a.V[i] + d10 * a.G[i] + d01 * b.V[i] + d11 * b.G[i];
            }
            return r;
        }
    }

    public sealed class AniItem
    {
        public uint Hash;
        /// <summary>Channels of this item in file order.</summary>
        public List<AniChannel> Channels = new List<AniChannel>();
        public string Name => HmSkeleton.JointLabel(Hash);

        public AniChannel Get(uint name) => Channels.FirstOrDefault(c => c.Name == name);
    }

    public sealed class HmAnimClip
    {
        public float Duration;
        public int Flags;
        public List<AniItem> Items = new List<AniItem>();
        /// <summary>Facts about the source file, for Inspect.</summary>
        public int Timeblocks, ChannelCount;
        public int[] TypeCounts = new int[5];
        public bool HasLocomotion;
        /// <summary>FpAnimClipDef::LocomotionInfo (16 floats: start rotation xyzw, start translation xyzw, end delta rotation xyzw,
        /// end delta translation xyzw), or null. GpAnimation enables root motion when a clip has this block.</summary>
        public float[] Locomotion;
        /// <summary>From a GLB or FBX: how much of each face shape there is over time. An ANI has no such thing; ForeignFaces turns it into face controls.</summary>
        public Dictionary<string, ShapeCurve> Shapes;

        public AniItem Item(uint hash) => Items.FirstOrDefault(i => i.Hash == hash);
    }

    /// <summary>The weight of a blend shape over time.</summary>
    public sealed class ShapeCurve
    {
        public double[] T, V;       // seconds, 0 to 1
        public bool Step;
        public bool Moves => V.Length > 1 && V.Max() - V.Min() > 0.02;

        public double At(double t)
        {
            if (t <= T[0]) return V[0];
            int hi = Array.BinarySearch(T, t);
            if (hi >= 0) return V[hi];
            hi = ~hi;
            if (hi >= T.Length) return V[V.Length - 1];
            return Step ? V[hi - 1] : V[hi - 1] + (V[hi] - V[hi - 1]) * (t - T[hi - 1]) / Math.Max(1e-9, T[hi] - T[hi - 1]);
        }

        /// <summary>The head, the teeth and the lashes can all have the same shape: the one that moves most counts.</summary>
        public static void Add(Dictionary<string, ShapeCurve> to, string name, ShapeCurve c)
        {
            if (c.T.Length > 0 && (!to.TryGetValue(name, out var was) || c.V.Max() - c.V.Min() > was.V.Max() - was.V.Min())) to[name] = c;
        }
    }

    public static class HmAnimation
    {
        public static readonly uint HRotate = HmCore.HashName("rotate");
        public static readonly uint HTranslate = HmCore.HashName("translate");
        public static readonly uint HScale = HmCore.HashName("scale");

        /// <summary>Maya's "visibility" attribute: exported on every joint of most avatar clips (constant 1).</summary>
        public static readonly uint HVisibility = HmCore.HashName("visibility");

        public static string ChannelLabel(uint h) => h == HRotate ? "rotate" : h == HTranslate ? "translate" : h == HScale ? "scale" : h == HVisibility ? "visibility" : "0x" + h.ToString("x8");

        /// <summary>A rotation key scaled to unit length, its tangent made the derivative of the normalised curve.</summary>
        public static AniKey UnitRotationKey(AniKey k)
        {
            double n = Math.Sqrt(k.V.Take(4).Sum(x => x * x));
            if (!(n > 1e-9) || Math.Abs(n - 1) < 1e-7) return k;
            var v = k.V.Take(4).Select(x => x / n).ToArray();
            double dot = 0;
            for (int i = 0; i < 4; i++) dot += v[i] * k.G[i];
            var g = new double[4];
            for (int i = 0; i < 4; i++) g[i] = (k.G[i] - v[i] * dot) / n;
            return new AniKey { T = k.T, V = v, G = g };
        }

        public static bool IsTrs(uint h) => h == HRotate || h == HTranslate || h == HScale;

        /// <summary>The clip's user channels (anything but rotate / translate / scale, such as Maya's visibility) as plain data,
        /// so they can ride along in a GLB / FBX file's Home extras and come back on import. Null when there are none.</summary>
        public static List<object> UserChannelsData(HmAnimClip clip)
        {
            var list = new List<object>();
            foreach (var it in clip.Items)
                foreach (var ch in it.Channels.Where(c => !IsTrs(c.Name)))
                {
                    var d = new Dictionary<string, object> { ["joint"] = it.Hash, ["channel"] = ch.Name };
                    if (ChannelLabel(ch.Name)[0] != '0') d["label"] = ChannelLabel(ch.Name);
                    if (ch.IsConstant) d["value"] = ch.Constant.Take(4).ToArray();
                    else
                    {
                        d["times"] = ch.Keys.Select(k => k.T).ToArray();
                        d["values"] = ch.Keys.SelectMany(k => k.V.Take(4)).ToArray();
                        d["tangents"] = ch.Keys.SelectMany(k => k.G.Take(4)).ToArray();
                    }
                    list.Add(d);
                }
            return list.Count > 0 ? list : null;
        }

        /// <summary>Puts user channels written by <see cref="UserChannelsData"/> back into a clip (after its rotate / translate / scale).
        /// Joints the clip doesn't have are added. Returns how many channels were restored.</summary>
        public static int ApplyUserChannels(System.Text.Json.JsonElement data, HmAnimClip clip)
        {
            if (data.ValueKind != System.Text.Json.JsonValueKind.Array) return 0;
            static uint? U(System.Text.Json.JsonElement e, string n) =>
                e.TryGetProperty(n, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.Number && v.TryGetDouble(out double d) && d >= 0 && d <= uint.MaxValue ? (uint)d : (uint?)null;
            static double[] A(System.Text.Json.JsonElement e, string n) =>
                e.TryGetProperty(n, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.Array
                    ? v.EnumerateArray().Select(x => x.ValueKind == System.Text.Json.JsonValueKind.Number ? x.GetDouble() : 0).ToArray() : null;
            int n = 0;
            foreach (var e in data.EnumerateArray())
            {
                if (e.ValueKind != System.Text.Json.JsonValueKind.Object) continue;
                uint? joint = U(e, "joint"), name = U(e, "channel");
                if (joint == null || name == null || IsTrs(name.Value)) continue;
                var ch = new AniChannel { Name = name.Value };
                var value = A(e, "value");
                if (value != null && value.Length == 4) ch.Constant = value;
                else
                {
                    double[] t = A(e, "times"), v = A(e, "values"), g = A(e, "tangents");
                    if (t == null || v == null || t.Length == 0 || v.Length != 4 * t.Length) continue;
                    for (int k = 0; k < t.Length; k++)
                        ch.Keys.Add(new AniKey { T = t[k], V = v.Skip(4 * k).Take(4).ToArray(), G = g != null && g.Length == v.Length ? g.Skip(4 * k).Take(4).ToArray() : new double[4] });
                }
                var item = clip.Item(joint.Value);
                if (item == null) clip.Items.Add(item = new AniItem { Hash = joint.Value });
                item.Channels.RemoveAll(c => c.Name == ch.Name);
                item.Channels.Add(ch);
                n++;
            }
            return n;
        }

        public static bool LooksLikeAni(byte[] b) => b != null && b.Length > 112 && b[0] == 0x41 && b[1] == 0x43 && b[2] == 0x31 && b[3] == 0x31;

        private static readonly int[] Bias = { 0x80, 0x7f, 0x7e, 0x7c, 0x78, 0x70, 0x60, 0x40, 0x0, -0x80, -0x180 };

        // ------------------------------------------------------------------ reader

        public static HmAnimClip Read(byte[] d)
        {
            if (!LooksLikeAni(d)) throw new InvalidDataException("not a Home animation (AC11)");
            try
            {
                return ReadUnchecked(d);
            }
            catch (ArgumentOutOfRangeException)
            {
                throw new InvalidDataException("the animation is truncated or corrupt");
            }
            catch (IndexOutOfRangeException)
            {
                throw new InvalidDataException("the animation is truncated or corrupt");
            }
        }

        private static HmAnimClip ReadUnchecked(byte[] d)
        {
            ushort U16(int o) => HmCoreBE.U16(d, o);
            short S16(int o) => HmCoreBE.S16(d, o);
            uint U32(int o) => HmCoreBE.U32(d, o);
            float F(int o) => HmCoreBE.F32(d, o);
            int Rel(int o) { int v = HmCoreBE.S32(d, o); return v == 0 ? 0 : o + v; }
            double[] Vec(int o) => new double[] { F(o), F(o + 4), F(o + 8), F(o + 12) };

            var clip = new HmAnimClip { Flags = HmCoreBE.S32(d, 4), Duration = F(8) };
            int nItems = S16(12), nTb = S16(14), nCh = S16(16);
            if (nItems < 0 || nTb < 0 || nCh < 0) throw new InvalidDataException("counts are not plausible");
            int cnst = Rel(20), cIdx = Rel(24), tbIdx = Rel(28), names = Rel(40), items = Rel(48), herm = Rel(52), half = Rel(56), bits = Rel(60),
                specs = Rel(64), specIdx = Rel(68), xf = Rel(72), xfIdx = Rel(76);
            int loco = Rel(32);
            clip.HasLocomotion = loco != 0;
            if (loco != 0) clip.Locomotion = Enumerable.Range(0, 16).Select(k => F(loco + 4 * k)).ToArray();
            var tcount = new int[5];
            var tstart = new int[5];
            for (int i = 0; i < 5; i++) { tcount[i] = U16(80 + 2 * i); tstart[i] = U16(90 + 2 * i); }
            clip.TypeCounts = tcount;
            clip.Timeblocks = nTb;
            clip.ChannelCount = nCh;
            int CType(int c) { for (int t = 4; t >= 0; t--) if (tcount[t] > 0 && c >= tstart[t]) return t; return 0; }

            // MSB-first bit reader for packed keys
            long Bits(int byteAddr, long pos, int n)
            {
                long v = 0, p = (long)byteAddr * 8 + pos;
                for (int i = 0; i < n; i++, p++) v = v * 2 + ((d[p >> 3] >> (7 - (int)(p & 7))) & 1);
                return v;
            }
            double[][] DecodePacked(int spec, long pos)
            {
                var outV = new double[2][];
                for (int part = 0; part < 2; part++)
                {
                    int sb = spec + (part == 1 ? 7 : 2);
                    var comps = new double[4];
                    for (int c = 0; c < 4; c++)
                    {
                        int h = (int)Bits(sb, 10 * c, 10), sg = h >> 9, ne = (h >> 5) & 15, nm = h & 31, tot = sg + ne + nm;
                        long v = tot > 0 ? Bits(bits, pos, tot) : 0;
                        pos += tot;
                        if (ne > 0)
                        {
                            long mantMask = (1L << nm) - 1, mant = v & mantMask;
                            mant = nm <= 23 ? mant << (23 - nm) : mant >> (nm - 23);
                            int e = (int)((((v >> nm) & ((1L << ne) - 1)) + Bias[ne]) & 0xff);
                            int sign = sg > 0 ? (int)((v >> (ne + nm)) & 1) : 0;
                            comps[c] = BitConverter.Int32BitsToSingle((sign << 31) | (e << 23) | (int)mant);
                        }
                        else if (nm == 0) comps[c] = 0;
                        else
                        {
                            long mask = (1L << nm) - 1;
                            if (sg > 0 && v >= (1L << nm)) v -= 1L << (nm + 1);
                            comps[c] = (double)v / mask;
                        }
                    }
                    outV[part] = comps;
                }
                return outV;
            }
            double[] Xform(int xi, double[] v, bool tangent)
            {
                if (xi == 0) return v;
                int o = xf + 48 * xi;
                var r = tangent ? new double[4] : Vec(o + 32);
                for (int i = 0; i < 4; i++)
                    for (int k = 0; k < 4; k++) r[k] += S16(o + 2 * (4 * i + k)) / 32767.0 * v[i];
                return r;
            }
            double[] Rebuild(int mode, double[] v)
            {
                int ci = mode == 24 ? 0 : mode == 20 ? 1 : mode == 18 ? 2 : mode == 17 ? 3 : -1;
                if (ci < 0) return v;
                double s = 0;
                for (int k = 0; k < 4; k++) if (k != ci) s += v[k] * v[k];
                var r = (double[])v.Clone();
                r[ci] = (v[ci] >= 0 ? 1 : -1) * Math.Sqrt(Math.Max(0, 1 - s));
                return r;
            }

            var channels = new AniChannel[nCh];
            for (int c = 0; c < nCh; c++)
            {
                int ty = CType(c);
                if (ty == 0) channels[c] = new AniChannel { Constant = Vec(cnst + 16 * c) };
                else if (ty == 1) channels[c] = new AniChannel { Constant = Vec(cnst + 16 * U16(cIdx + 2 * (c - tstart[1]))) };
                else channels[c] = new AniChannel();
            }
            int animatedStart = tcount[0] + tcount[1];
            for (int b = 0; b < nTb; b++)
            {
                int tb = Rel(tbIdx + 12 * b + 4), hdr0 = (tb + 15) & ~3, nAnim = S16(tb + 2), type = U16(tb);
                float toff = F(tb + 4), tstep = F(tb + 8);
                int times0 = (hdr0 + nAnim * 8 + 15) & ~15;
                for (int c = animatedStart; c < nCh && c - animatedStart < nAnim; c++)
                {
                    int hdr = hdr0 + (c - animatedStart) * 8, ty = CType(c);
                    int n = S16(hdr + 4) + 1, first = S16(hdr + 6), bitIdx = HmCoreBE.S32(d, hdr);
                    var list = channels[c].Keys;
                    for (int i = 0; i < n; i++)
                    {
                        double t = type == 0 ? F(times0 + 4 * (first + i)) : toff + (type == 1 ? d[times0 + first + i] : U16(times0 + 2 * (first + i))) * tstep;
                        var key = new AniKey { T = t };
                        if (ty == 2)
                        {
                            int o = herm + (bitIdx >> 3) + 32 * i;
                            key.V = Vec(o);
                            key.G = Vec(o + 16);
                        }
                        else if (ty == 3)
                        {
                            int o = half + (bitIdx >> 3) + 16 * i;
                            for (int q = 0; q < 4; q++) { key.V[q] = Half(U16(o + 2 * q)); key.G[q] = Half(U16(o + 8 + 2 * q)); }
                        }
                        else
                        {
                            int spec = specs + 12 * U16(specIdx + 2 * (c - tstart[4])), xi = U16(xfIdx + 2 * (c - tstart[4]));
                            int nb = U16(spec) & 0x1ff, mode = (U16(spec) >> 9) & 31;
                            var vg = DecodePacked(spec, (long)bitIdx + (long)i * nb);
                            key.V = Rebuild(mode, Xform(xi, vg[0], false));
                            key.G = Xform(xi, vg[1], true);
                        }
                        // the closing key of a block repeats the first key of the next one
                        if (list.Count > 0 && t <= list[list.Count - 1].T + 2e-5) continue;   // (block times are float steps: a few microseconds apart)
                        list.Add(key);
                    }
                }
            }

            for (int i = 0; i < nItems; i++)
            {
                int o = items + 12 * i, cnt = HmCoreBE.S32(d, o + 4), ci = Rel(o + 8);
                var item = new AniItem { Hash = U32(o) };
                for (int k = 0; k < cnt; k++)
                {
                    int p = ci + 3 * k;
                    uint nh = U32(names + 4 * d[p]);
                    int g = (d[p + 1] << 8) | d[p + 2];
                    if (g < 0 || g >= nCh) continue;
                    var src = channels[g];
                    // channels can be shared between items in principle: give each item its own copy
                    item.Channels.Add(new AniChannel { Name = nh, Constant = src.Constant, Keys = src.Keys });
                }
                clip.Items.Add(item);
            }
            return clip;
        }

        private static double Half(ushort h)
        {
            int s = h >> 15, e = (h >> 10) & 31, m = h & 1023;
            double v = e == 0 ? m * Math.Pow(2, -24) : e == 31 ? (m != 0 ? double.NaN : double.PositiveInfinity) : (1 + m / 1024.0) * Math.Pow(2, e - 15);
            return s != 0 ? -v : v;
        }

        // ------------------------------------------------------------------ writer

        /// <summary>Runtime limits from the HDK eboot: FpAnimClipDef::kMaxItems, kMaxChannels, GpAnimatorUpdate::kAnimClipDefMaxSize
        /// (the clip header block, up to m_endSpuDmaIn, that the SPU copies in).</summary>
        public const int MaxItems = 128, MaxChannels = 512, MaxSpuDmaIn = 16384;

        /// <summary>Most joints a skeleton can have and still be animated: the animator asserts
        /// FwAlign(16 * 3 * joints, 128) / 16 + user channels &lt; kMaxChannels.</summary>
        public const int MaxAnimatedSkeletonJoints = 168;

        public enum AniEncoding
        {
            /// <summary>Type 2: float value + tangent, 32 bytes per key.</summary>
            Full,
            /// <summary>Type 3: half-float value + tangent, 16 bytes per key; channels that half precision would change
            /// by more than the tolerance stay Full.</summary>
            Half,
            /// <summary>Type 4 with exact 32-bit components (256 bits per key): no smaller than Full.</summary>
            PackedExact,
            /// <summary>Type 4 quantised like the game's own clips (principal-axis transforms, per-component bit counts,
            /// rebuilt quaternion components): the smallest. Each channel stays within <see cref="PackTolerance"/> of the
            /// source; a channel that can't be packed is written half or full.</summary>
            Packed,
        }

        /// <summary>Largest change packing may make to a channel's curve (quaternion components after normalising, about
        /// 0.06 degrees; metres; scale).</summary>
        public const double PackTolerance = 0.0005;

        /// <summary>Write with the chosen key encoding.</summary>
        public static byte[] Write(HmAnimClip clip, AniEncoding encoding) => WriteInternal(clip, encoding);

        /// <summary>Largest change half precision may make to a channel's values before it is kept as full Hermite.</summary>
        public static double HalfTolerance(uint channelName) => 0.0005;   // quaternion components (about 0.06 degrees), metres, scale

        /// <summary>True when every key of the channel survives half precision within <see cref="HalfTolerance"/>.</summary>
        public static bool FitsHalf(AniChannel ch)
        {
            double tol = HalfTolerance(ch.Name);
            foreach (var k in ch.Keys)
                for (int q = 0; q < 4; q++)
                {
                    double v = (double)(float)(Half)(float)k.V[q], g = (double)(float)(Half)(float)k.G[q];
                    if (!double.IsFinite(v) || !double.IsFinite(g) || Math.Abs(v - k.V[q]) > tol) return false;
                    // tangents scale with the key spacing: judge their effect on the value over that spacing
                    if (Math.Abs(g - k.G[q]) * 0.1 > tol) return false;
                }
            return true;
        }

        private static byte[] WriteInternal(HmAnimClip clip, AniEncoding encoding)
        {
            bool exactPacked = encoding == AniEncoding.PackedExact, quantPacked = encoding == AniEncoding.Packed;
            foreach (var it in clip.Items) it.Channels.RemoveAll(c => !c.IsConstant && c.Keys.Count == 0);
            var items = clip.Items.Where(i => i.Channels.Count > 0).OrderBy(i => i.Hash).ToList();
            if (items.Select(i => i.Hash).Distinct().Count() != items.Count) throw new InvalidDataException("two items animate the same joint");
            var consts = new List<(int Item, AniChannel Ch)>();
            var anim = new List<(int Item, AniChannel Ch)>();
            for (int i = 0; i < items.Count; i++)
                foreach (var ch in items[i].Channels)
                {
                    if (ch.IsConstant || ch.Keys.Count <= 1) consts.Add((i, ch));
                    else anim.Add((i, ch));
                }
            int nC = consts.Count + anim.Count;
            if (items.Count > MaxItems) throw new InvalidDataException($"the clip animates {items.Count} joints; Home allows at most {MaxItems} per clip (FpAnimClipDef::kMaxItems)");
            if (nC > MaxChannels) throw new InvalidDataException($"the clip has {nC} channels; Home allows at most {MaxChannels} (FpAnimClipDef::kMaxChannels)");

            // timeblocks first (packing needs each block's edge keys), then the key type of each animated channel
            // key times may move onto a regular grid by up to 20 microseconds in the approximate encodings
            double timeTol = encoding == AniEncoding.Half || encoding == AniEncoding.Packed ? 2e-5 : 2e-6;
            double grid = TimeGrid(anim.Select(h => h.Ch.Keys.Select(k => k.T).ToList()).ToList(), 0, timeTol);
            var blocks0 = SplitBlocks(anim.Select(h => h.Ch).ToList(), clip.Duration, grid);
            var kind = new int[anim.Count];          // 2 full, 3 half, 4 packed
            var packs = new AniPackedChannel[anim.Count];
            if (quantPacked)       // the slow part, and each curve is on its own
                System.Threading.Tasks.Parallel.For(0, anim.Count, c => packs[c] = AniPacker.Pack(anim[c].Ch, blocks0.SelectMany(b => b.Keys[c]).ToList(), anim[c].Ch.Name == HRotate, PackTolerance));
            for (int c = 0; c < anim.Count; c++)
            {
                var ch = anim[c].Ch;
                if (exactPacked || packs[c] != null) { kind[c] = 4; continue; }
                kind[c] = (encoding == AniEncoding.Half || quantPacked) && FitsHalf(ch) ? 3 : 2;
            }
            // channel order: full (type 2), half (type 3), packed (type 4)
            var order = Enumerable.Range(0, anim.Count).OrderBy(c => kind[c]).ThenBy(c => c).ToList();
            var herms = order.Select(c => anim[c]).ToList();
            var hk = order.Select(c => kind[c]).ToArray();
            var hp = order.Select(c => packs[c]).ToArray();
            var blocks = blocks0.Select(b => new Block { T0 = b.T0, T1 = b.T1, Keys = order.Select(c => b.Keys[c]).ToList() }).ToList();
            int nFull = hk.Count(k => k == 2), nHalf = hk.Count(k => k == 3), nPacked = hk.Count(k => k == 4);

            // repeated constant values (scale 1, visibility 1, zero offsets...) are stored once: the repeats are
            // constant-indexed channels (type 1) pointing at the first, as in game clips
            var constVal = new Func<AniChannel, double[]>(ch => ch.IsConstant ? ch.Constant : ch.Keys[0].V);
            var firstOf = new Dictionary<string, int>();
            var unique = new List<(int Item, AniChannel Ch)>();
            var repeats = new List<((int Item, AniChannel Ch) C, int Ref)>();
            foreach (var cc in consts)
            {
                string key = string.Join(",", constVal(cc.Ch).Take(4).Select(x => BitConverter.SingleToInt32Bits((float)x)));
                if (firstOf.TryGetValue(key, out int r)) repeats.Add((cc, r));
                else { firstOf[key] = unique.Count; unique.Add(cc); }
            }
            if (repeats.Count * 14 <= 16) repeats.Clear();   // not worth an index table
            if (repeats.Count == 0) unique = consts;
            var chanOf = new Dictionary<AniChannel, int>();
            for (int k = 0; k < unique.Count; k++) chanOf[unique[k].Ch] = k;
            for (int k = 0; k < repeats.Count; k++) chanOf[repeats[k].C.Ch] = unique.Count + k;
            for (int k = 0; k < herms.Count; k++) chanOf[herms[k].Ch] = consts.Count + k;

            var nameOrder = new List<uint> { HTranslate, HRotate, HScale };
            foreach (var it in items) foreach (var ch in it.Channels) if (!nameOrder.Contains(ch.Name)) nameOrder.Add(ch.Name);
            if (nameOrder.Count > 255) throw new InvalidDataException("too many channel names");

            var buf = new List<byte>(4096);
            void Pad(int a) { while (buf.Count % a != 0) buf.Add(0); }
            void AddU32(uint v) { buf.Add((byte)(v >> 24)); buf.Add((byte)(v >> 16)); buf.Add((byte)(v >> 8)); buf.Add((byte)v); }
            void AddF32(double v) => AddU32((uint)BitConverter.SingleToInt32Bits((float)v));
            void AddU16(ushort v) { buf.Add((byte)(v >> 8)); buf.Add((byte)v); }
            void SetU32(int o, uint v) { buf[o] = (byte)(v >> 24); buf[o + 1] = (byte)(v >> 16); buf[o + 2] = (byte)(v >> 8); buf[o + 3] = (byte)v; }
            void SetU16(int o, int v) { buf[o] = (byte)(v >> 8); buf[o + 1] = (byte)v; }
            void SetRel(int o, int target) => SetU32(o, target != 0 ? (uint)(target - o) : 0);

            buf.AddRange(new byte[0x70]);
            buf[0] = 0x41; buf[1] = 0x43; buf[2] = 0x31; buf[3] = 0x31;
            SetU32(4, (uint)clip.Flags);
            SetU32(8, (uint)BitConverter.SingleToInt32Bits(clip.Duration));
            SetU16(12, items.Count);
            SetU16(14, blocks.Count);
            SetU16(16, nC);
            int[] tcount = { unique.Count, repeats.Count, nFull, nHalf, nPacked };
            int[] tstart = { 0, unique.Count, consts.Count, consts.Count + nFull, consts.Count + nFull + nHalf };
            for (int i = 0; i < 5; i++) { SetU16(0x50 + 2 * i, tcount[i]); SetU16(0x5A + 2 * i, tstart[i]); }

            int cnst = buf.Count;
            foreach (var (_, ch) in unique) { var v = constVal(ch); for (int k = 0; k < 4; k++) AddF32(v[k]); }
            int cIdx = 0;
            if (repeats.Count > 0)
            {
                cIdx = buf.Count;
                foreach (var r in repeats) AddU16((ushort)r.Ref);
                Pad(16);
            }
            int loco = 0;
            if (clip.Locomotion != null && clip.Locomotion.Length == 16)
            {
                Pad(16);
                loco = buf.Count;
                foreach (var f in clip.Locomotion) AddF32(f);
            }
            int tbi = buf.Count;
            buf.AddRange(new byte[12 * blocks.Count]);

            // packing specs and transforms: inside the header block the SPU copies in (before the items), as in game clips
            int specs = 0, specIdx = 0, xf = 0, xfIdx = 0;
            if (nPacked > 0)
            {
                Pad(16);
                specs = buf.Count;
                var specOf = new int[herms.Count];
                var specKeys = new List<string>();
                for (int c = nFull + nHalf; c < herms.Count; c++)
                {
                    var spec = new List<byte>();
                    if (exactPacked)
                    {
                        spec.Add(1); spec.Add(0);   // 256 bits per key, mode 0
                        const int ieee = (1 << 9) | (8 << 5) | 23;
                        var w = new AniBitWriter();
                        for (int q = 0; q < 8; q++) w.WriteBits(ieee, 10);
                        spec.AddRange(w.ToArray());
                    }
                    else
                    {
                        var p = hp[c];
                        int head = (p.Mode << 9) | p.BitsPerKey;
                        spec.Add((byte)(head >> 8)); spec.Add((byte)head);
                        var w = new AniBitWriter();
                        foreach (var d in p.Val.Concat(p.Tan)) w.WriteBits((ulong)((d.S << 9) | (d.E << 5) | d.M), 10);
                        spec.AddRange(w.ToArray());
                    }
                    string key = Convert.ToBase64String(spec.ToArray());
                    int si = specKeys.IndexOf(key);
                    if (si < 0) { si = specKeys.Count; specKeys.Add(key); buf.AddRange(spec); }
                    specOf[c] = si;
                }
                Pad(4);
                specIdx = buf.Count;
                for (int c = nFull + nHalf; c < herms.Count; c++) AddU16((ushort)specOf[c]);
                Pad(16);
                xf = buf.Count;
                // entry 0: identity (channels with no transform)
                for (int r = 0; r < 4; r++) for (int k = 0; k < 4; k++) AddU16((ushort)(r == k ? 32767 : 0));
                for (int k = 0; k < 4; k++) AddF32(0);
                var xfOf = new int[herms.Count];
                int nx = 1;
                for (int c = nFull + nHalf; c < herms.Count; c++)
                {
                    var p = hp[c];
                    if (p == null || p.Matrix == null) continue;
                    foreach (var m in p.Matrix) AddU16(unchecked((ushort)m));
                    foreach (var o in p.Offset) AddF32(o);
                    xfOf[c] = nx++;
                }
                xfIdx = buf.Count;
                for (int c = nFull + nHalf; c < herms.Count; c++) AddU16((ushort)xfOf[c]);
            }
            Pad(16);
            int itab = buf.Count;
            buf.AddRange(new byte[12 * items.Count]);
            int names = buf.Count;
            foreach (var h in nameOrder) AddU32(h);
            int ci0 = buf.Count;
            for (int i = 0; i < items.Count; i++)
            {
                SetU32(itab + 12 * i, items[i].Hash);
                SetU32(itab + 12 * i + 4, (uint)items[i].Channels.Count);
                SetRel(itab + 12 * i + 8, buf.Count);
                foreach (var ch in items[i].Channels)
                {
                    int g = chanOf[ch];
                    buf.Add((byte)nameOrder.IndexOf(ch.Name));
                    buf.Add((byte)(g >> 8));
                    buf.Add((byte)g);
                }
            }
            Pad(16);
            int herm = 0, halfArr = 0, bitsArr = 0;
            var bitIdx = new int[blocks.Count, herms.Count];
            if (nFull > 0)
            {
                herm = buf.Count;
                // type-2 keys: block by block, channel by channel, value then tangent as vec4 float
                for (int b = 0; b < blocks.Count; b++)
                    for (int c = 0; c < nFull; c++)
                    {
                        bitIdx[b, c] = checked((buf.Count - herm) * 8);
                        foreach (var k in blocks[b].Keys[c]) { for (int q = 0; q < 4; q++) AddF32(k.V[q]); for (int q = 0; q < 4; q++) AddF32(k.G[q]); }
                    }
            }
            if (nHalf > 0)
            {
                Pad(16);
                halfArr = buf.Count;
                // type-3 keys: 4 half values then 4 half tangents (16 bytes, so every channel starts 128-bit aligned)
                for (int b = 0; b < blocks.Count; b++)
                    for (int c = nFull; c < nFull + nHalf; c++)
                    {
                        bitIdx[b, c] = checked((buf.Count - halfArr) * 8);
                        foreach (var k in blocks[b].Keys[c])
                        {
                            for (int q = 0; q < 4; q++) AddU16(BitConverter.HalfToUInt16Bits((Half)(float)k.V[q]));
                            for (int q = 0; q < 4; q++) AddU16(BitConverter.HalfToUInt16Bits((Half)(float)k.G[q]));
                        }
                    }
            }
            if (nPacked > 0)
            {
                Pad(16);
                bitsArr = buf.Count;
                var packed = new AniBitWriter();
                var used = new int[herms.Count];
                for (int b = 0; b < blocks.Count; b++)
                    for (int c = nFull + nHalf; c < herms.Count; c++)
                    {
                        packed.AlignTo(128);   // FpAnimClipDef: (m_bitIdxFirstKeyframe & 127) == 0
                        bitIdx[b, c] = packed.BitCount;
                        foreach (var k in blocks[b].Keys[c])
                        {
                            if (exactPacked)
                            {
                                for (int q = 0; q < 4; q++) packed.WriteFloat32(k.V[q]);
                                for (int q = 0; q < 4; q++) packed.WriteFloat32(k.G[q]);
                                continue;
                            }
                            var p = hp[c];
                            var f = p.Fields[used[c]++];
                            var d = p.Val.Concat(p.Tan).ToArray();
                            for (int q = 0; q < 8; q++)
                            {
                                int tot = d[q].S + d[q].E + d[q].M;
                                if (tot > 0) packed.WriteBits((ulong)f[q], tot);
                            }
                        }
                    }
                packed.AlignTo(128);
                buf.AddRange(packed.ToArray());
                buf.AddRange(new byte[16]);   // the SPU reads keys a quadword at a time
            }
            for (int b = 0; b < blocks.Count; b++)
            {
                Pad(128);
                int tb = buf.Count;
                // key times: byte or short steps on a regular grid (as game clips), else floats
                var allT = blocks[b].Keys.SelectMany(l => l.Select(k => k.T)).ToList();
                float toff = (float)blocks[b].T0;
                double step = TimeGrid(blocks[b].Keys.Select(l => l.Select(k => k.T).ToList()).ToList(), toff, timeTol);
                int maxIdx = step > 0 && allT.Count > 0 ? allT.Max(t => (int)Math.Round((t - toff) / step)) : 0;
                int ttype = step > 0 && allT.All(t => t >= toff - 1e-6) ? (maxIdx <= 255 ? 1 : maxIdx <= 65535 ? 2 : 0) : 0;
                buf.AddRange(new byte[12]);
                SetU16(tb, ttype);
                SetU16(tb + 2, herms.Count);
                SetU32(tb + 4, (uint)BitConverter.SingleToInt32Bits(ttype == 0 ? 0f : toff));
                SetU32(tb + 8, (uint)BitConverter.SingleToInt32Bits(ttype == 0 ? 0.0010681152f : (float)step));
                int hdr0 = (tb + 15) & ~3;
                while (buf.Count < hdr0) buf.Add(0);
                int first = 0;
                for (int c = 0; c < herms.Count; c++)
                {
                    int n = blocks[b].Keys[c].Count;
                    AddU32((uint)bitIdx[b, c]);
                    buf.Add((byte)((n - 1) >> 8)); buf.Add((byte)(n - 1));
                    buf.Add((byte)(first >> 8)); buf.Add((byte)first);
                    first += n;
                }
                int times0 = (buf.Count + 15) & ~15;
                while (buf.Count < times0) buf.Add(0);
                foreach (var t in blocks[b].Keys.SelectMany(l => l.Select(k => k.T)))
                {
                    int idx = ttype == 0 ? 0 : (int)Math.Round((t - toff) / step);
                    if (ttype == 0) AddF32(t);
                    else if (ttype == 1) buf.Add((byte)idx);
                    else AddU16((ushort)idx);
                }
                Pad(16);
                int end = buf.Count;
                SetU32(tbi + 12 * b, (uint)BitConverter.SingleToInt32Bits((float)blocks[b].T0));
                SetRel(tbi + 12 * b + 4, tb);
                SetRel(tbi + 12 * b + 8, end);
            }
            // header pointers: the same targets as the kit's writer (and the shipped clips it was matched to)
            foreach (var (o, t) in new[] { (0x14, cnst), (0x18, cIdx != 0 ? cIdx : tbi), (0x1C, tbi), (0x20, loco), (0x24, itab), (0x28, names), (0x2C, ci0), (0x30, itab), (0x34, herm),
                                          (0x38, halfArr), (0x3C, bitsArr), (0x40, specs), (0x44, specIdx), (0x48, xf), (0x4C, xfIdx) })
                SetRel(o, t);
            if (itab > MaxSpuDmaIn)
                throw new InvalidDataException($"the clip's header block is {itab:N0} bytes; Home's animator copies at most {MaxSpuDmaIn:N0} (GpAnimatorUpdate::kAnimClipDefMaxSize)");
            return buf.ToArray();
        }

        /// <summary>The largest regular step every time sits on (t = offset + i * step, in float as the runtime computes it),
        /// or 0 when there is none.</summary>
        private static double TimeGrid(List<List<double>> channels, float offset, double tol)
        {
            var ts = channels.SelectMany(c => c).Distinct().OrderBy(t => t).ToList();
            if (ts.Count < 2) return 0;
            double minGap = double.MaxValue;
            for (int i = 1; i < ts.Count; i++) if (ts[i] - ts[i - 1] > 1e-6) minGap = Math.Min(minGap, ts[i] - ts[i - 1]);
            var cands = new List<double> { 1 / 24.0, 1 / 25.0, 1 / 30.0, 1 / 48.0, 1 / 50.0, 1 / 60.0, 1 / 120.0, 1 / 240.0 };
            if (minGap < double.MaxValue) for (int d = 1; d <= 8; d++) cands.Add(minGap / d);
            foreach (double s0 in cands.Where(c => c > 1e-4).Distinct().OrderByDescending(c => c))
            {
                // refine the step on the times themselves (game clips use steps like 0.0083332 rather than 1/120)
                double num = 0, den = 0;
                foreach (var t in ts) { double i0 = Math.Round((t - offset) / s0); num += i0 * (t - offset); den += i0 * i0; }
                double s = den > 0 ? num / den : s0;
                if (Math.Abs(s / s0 - 1) > 1e-3) s = s0;
                float sf = (float)s;
                bool ok = true;
                // two keys of one channel on one step (a step key a hair after the one before) can't be told apart
                foreach (var ch in channels)
                {
                    for (int k = 1; k < ch.Count && ok; k++)
                        if (Math.Round((ch[k] - offset) / sf) <= Math.Round((ch[k - 1] - offset) / sf)) ok = false;
                    if (!ok) break;
                }
                foreach (var t in ts)
                {
                    if (!ok) break;
                    double i = Math.Round((t - offset) / sf);
                    if (i < 0 || i > 65535 || Math.Abs(offset + (float)i * sf - t) > tol) { ok = false; break; }
                }
                if (ok) return sf;
            }
            return 0;
        }

        private sealed class AniBitWriter
        {
            private readonly List<byte> _bytes = new List<byte>();
            public int BitCount { get; private set; }

            public void WriteBits(ulong value, int count)
            {
                if (count < 0 || count > 32) throw new ArgumentOutOfRangeException(nameof(count));
                for (int bit = count - 1; bit >= 0; bit--)
                {
                    if ((BitCount & 7) == 0) _bytes.Add(0);
                    if (((value >> bit) & 1UL) != 0)
                        _bytes[BitCount >> 3] |= (byte)(1 << (7 - (BitCount & 7)));
                    BitCount++;
                }
            }

            public void AlignTo(int bits)
            {
                while (BitCount % bits != 0) WriteBits(0, Math.Min(32, bits - BitCount % bits));
            }

            public void WriteFloat32(double value)
            {
                float f = (float)value;
                if (!float.IsFinite(f)) throw new InvalidDataException("cannot write a non-finite value in packed-Hermite animation data");
                WriteBits(unchecked((uint)BitConverter.SingleToInt32Bits(f)), 32);
            }

            public byte[] ToArray() => _bytes.ToArray();
        }

        private sealed class Block
        {
            public double T0, T1;
            public List<List<AniKey>> Keys = new List<List<AniKey>>();
        }

        /// <summary>One timeblock, or several when the key / time counts would overflow a block's 16-bit indices.</summary>
        private static List<Block> SplitBlocks(List<AniChannel> herms, double duration, double grid = 0)
        {
            long total = herms.Sum(h => (long)h.Keys.Count);
            int maxPerChannel = herms.Count == 0 ? 0 : herms.Max(h => h.Keys.Count);
            int nb = (int)Math.Max(1, Math.Max(Math.Ceiling(total / 30000.0), Math.Ceiling(maxPerChannel / 30000.0)));
            if (nb == 1)
                return new List<Block> { new Block { T0 = 0, T1 = duration, Keys = herms.Select(h => h.Keys).ToList() } };
            double end = Math.Max(duration, herms.Max(h => h.Keys[h.Keys.Count - 1].T));
            var blocks = new List<Block>();
            for (int b = 0; b < nb; b++)
            {
                double t0 = end * b / nb, t1 = end * (b + 1) / nb;
                // block edges on the key grid, so each block's times stay byte / short steps
                if (grid > 0) { t0 = (float)(Math.Round(t0 / grid) * (float)grid); t1 = b == nb - 1 ? t1 : (float)(Math.Round(t1 / grid) * (float)grid); }
                var blk = new Block { T0 = t0, T1 = t1 };
                foreach (var h in herms)
                {
                    var list = new List<AniKey>();
                    AniKey At(double t) { var v = h.Evaluate(t, out var g); return new AniKey { T = t, V = v, G = g }; }
                    if (h.Keys[0].T > t0 + 1e-9 || !h.Keys.Any(k => Math.Abs(k.T - t0) < 1e-9)) list.Add(At(t0));
                    list.AddRange(h.Keys.Where(k => k.T >= t0 - 1e-9 && k.T < t1 - 1e-9));
                    var closing = h.Keys.FirstOrDefault(k => Math.Abs(k.T - t1) < 1e-9) ?? At(t1);
                    list.Add(closing);
                    blk.Keys.Add(list);
                }
                blocks.Add(blk);
            }
            return blocks;
        }
    }
}

namespace Nautilus2027.Formats.Home
{
    /// <summary>
    /// Removes keys a Hermite curve through the remaining keys reproduces within a tolerance. The kept keys keep
    /// their exact values and tangents; a removed key's span is checked at every original key time and midpoint.
    /// Baked exports (a key every frame) typically shrink several-fold.
    /// </summary>
    public static class AniKeyReducer
    {
        /// <summary>0 = off, 1 = fine, 2 = normal, 3 = strong.</summary>
        public static readonly string[] LevelNames = { "Off", "Fine", "Normal", "Strong" };
        private static readonly double[] Scale = { 0, 0.25, 1, 4 };

        /// <summary>Tolerance per channel at level "normal": quaternion components, metres, scale factor.</summary>
        public static double Tolerance(uint channelName, int level)
        {
            double baseTol = channelName == HmAnimation.HTranslate ? 0.001 : 0.0005;
            return baseTol * Scale[Math.Clamp(level, 0, 3)];
        }

        public static (int Before, int After) Reduce(HmAnimClip clip, int level)
        {
            int before = 0, after = 0;
            if (level <= 0) return (0, 0);
            foreach (var it in clip.Items)
                foreach (var ch in it.Channels)
                {
                    if (ch.IsConstant || ch.Keys.Count <= 2) { before += ch.Keys.Count; after += ch.Keys.Count; continue; }
                    before += ch.Keys.Count;
                    ch.Keys = ReduceChannel(ch.Keys, Tolerance(ch.Name, level));
                    after += ch.Keys.Count;
                }
            return (before, after);
        }

        public static List<AniKey> ReduceChannel(List<AniKey> keys, double tol)
        {
            int n = keys.Count;
            var keep = new bool[n];
            keep[0] = keep[n - 1] = true;
            var stack = new Stack<(int A, int B)>();
            stack.Push((0, n - 1));
            while (stack.Count > 0)
            {
                var (a, b) = stack.Pop();
                if (b - a < 2) continue;
                int worst = -1; double worstErr = tol;
                for (int k = a + 1; k < b; k++)
                {
                    // at the original key and halfway to the next one
                    double e = Math.Max(Error(keys, a, b, keys[k].T, keys[k].V),
                                        Error(keys, a, b, (keys[k].T + keys[k + 1].T) / 2, Original(keys, k, (keys[k].T + keys[k + 1].T) / 2)));
                    if (e > worstErr) { worstErr = e; worst = k; }
                }
                if (worst < 0)
                {
                    // also the midpoint of the first original span
                    double tm = (keys[a].T + keys[a + 1].T) / 2;
                    if (Error(keys, a, b, tm, Original(keys, a, tm)) <= tol) continue;
                    worst = a + 1;
                }
                keep[worst] = true;
                stack.Push((a, worst));
                stack.Push((worst, b));
            }
            var outL = new List<AniKey>();
            for (int k = 0; k < n; k++) if (keep[k]) outL.Add(keys[k]);
            return outL;
        }

        private static double[] Original(List<AniKey> keys, int k, double t) => Hermite(keys[k], keys[k + 1], t);

        private static double Error(List<AniKey> keys, int a, int b, double t, double[] target)
        {
            var v = Hermite(keys[a], keys[b], t);
            double e = 0;
            for (int q = 0; q < 4; q++) e = Math.Max(e, Math.Abs(v[q] - target[q]));
            return e;
        }

        private static double[] Hermite(AniKey a, AniKey b, double t)
        {
            double dt = b.T - a.T;
            var r = new double[4];
            if (!(dt > 0)) { Array.Copy(a.V, r, 4); return r; }
            double u = (t - a.T) / dt, u2 = u * u, u3 = u2 * u;
            double h00 = 2 * u3 - 3 * u2 + 1, h10 = (u3 - 2 * u2 + u) * dt, h01 = -2 * u3 + 3 * u2, h11 = (u3 - u2) * dt;
            for (int q = 0; q < 4; q++) r[q] = h00 * a.V[q] + h10 * a.G[q] + h01 * b.V[q] + h11 * b.G[q];
            return r;
        }
    }
}
