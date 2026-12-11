using System;
using System.Collections.Generic;
using System.Linq;

// Quantised packed-Hermite (AC11 channel type 4) encoder, laid out like the game's own packed clips:
//  - a per-channel transform (FpAnimKeyframeTransform: s16 4x4 matrix / 32767 + float offset) holding the principal
//    axes of the channel's keys, so a rotation that turns about one axis needs one or two stored numbers, not four;
//  - per-component bit counts (FpAnimKeyframePackingSpec: sign / exponent / mantissa bits for values and tangents):
//    fixed point for values, fixed point or small floats for tangents;
//  - for rotations, optionally one quaternion component rebuilt from the unit length (spec modes 24 / 20 / 18 / 17).
// Each channel is checked against its source curve and given more bits until it is within the tolerance; a channel
// that can't be packed (a translation spanning more than 2 m along an axis, say) is left to half / full Hermite.
namespace Nautilus2027.Formats.Home
{
    public sealed class AniPackedChannel
    {
        public int Mode;                                   // 0, or 24 / 20 / 18 / 17: rebuild component 0 / 1 / 2 / 3
        public (int S, int E, int M)[] Val = new (int, int, int)[4];
        public (int S, int E, int M)[] Tan = new (int, int, int)[4];
        public short[] Matrix;                             // row-major 4x4, value = Offset + sum_i u_i * row_i; null = identity
        public float[] Offset;
        public int BitsPerKey;
        /// <summary>Largest difference from the source curve (quaternion components after normalising, metres, scale).</summary>
        public double Error;

        internal double[] Rows(int i) => Matrix == null ? Enumerable.Range(0, 4).Select(k => k == i ? 1.0 : 0.0).ToArray()
                                                         : Enumerable.Range(0, 4).Select(k => Matrix[4 * i + k] / 32767.0).ToArray();
        // per key: the raw field of each of the 8 components (4 values, 4 tangents)
        internal List<long[]> Fields = new List<long[]>();
        internal double[] Center = new double[4], Scale = new double[4];
        internal double[][] Axes;
        internal bool[] Unsigned = new bool[4];
    }

    public static class AniPacker
    {
        private static readonly int[] Bias = { 0x80, 0x7f, 0x7e, 0x7c, 0x78, 0x70, 0x60, 0x40, 0x0, -0x80, -0x180 };

        /// <summary>Encode a channel's keys (all of them, including timeblock edge keys) within <paramref name="tol"/> of
        /// the source curve; null when it can't be packed.</summary>
        public static AniPackedChannel Pack(AniChannel source, List<AniKey> keys, bool rotation, double tol)
        {
            if (keys.Count < 2) return null;
            var ks = keys.Select(k => new AniKey { T = k.T, V = (double[])k.V.Clone(), G = (double[])k.G.Clone() }).ToList();
            if (rotation)
            {
                for (int k = 0; k < ks.Count; k++) ks[k] = HmAnimation.UnitRotationKey(ks[k]);
                for (int k = 1; k < ks.Count; k++)
                    if (Dot(ks[k].V, ks[k - 1].V) < 0) { Neg(ks[k].V); Neg(ks[k].G); }
            }
            // the source curve at the check times (keys, and points inside each span)
            var checkT = new List<double>();
            var srcKeysT = source.Keys.Select(k => k.T).ToList();
            for (int k = 0; k < ks.Count; k++)
            {
                checkT.Add(ks[k].T);
                if (k + 1 < ks.Count) foreach (double f in new[] { 0.21, 0.5, 0.79 }) checkT.Add(ks[k].T + f * (ks[k + 1].T - ks[k].T));
            }
            var want = checkT.Select(t => { var v = source.Evaluate(t); if (rotation) Normalise(v); return v; }).ToList();

            AniPackedChannel best = null;
            var modes = new List<int> { -1 };
            if (rotation)
                for (int c = 0; c < 4; c++)
                {
                    int sign = Math.Sign(ks[0].V[c]);
                    if (sign != 0 && ks.All(k => Math.Sign(k.V[c]) == sign && Math.Abs(k.V[c]) >= 0.25)) modes.Add(c);
                }
            foreach (int rebuild in modes)
            {
                var keysM = ks;
                if (rebuild >= 0 && ks[0].V[rebuild] < 0)
                    keysM = ks.Select(k => { var n = new AniKey { T = k.T, V = (double[])k.V.Clone(), G = (double[])k.G.Clone() }; Neg(n.V); Neg(n.G); return n; }).ToList();
                for (int variant = 0; variant < 3; variant++)
                {
                    var p = TryPack(keysM, rotation, rebuild, tol, checkT, want, variant);
                    if (p != null && (best == null || Cost(p, ks.Count) < Cost(best, ks.Count))) best = p;
                }
            }
            return best;
        }

        /// <summary>Bytes the channel costs: its keys, and its transform when it has one.</summary>
        private static double Cost(AniPackedChannel p, int keys) => p.BitsPerKey * keys / 8.0 + (p.Matrix != null ? 48 : 0);

        // variant 0: principal axes + offset; 1: the x / y / z / w axes + offset; 2: no transform (values used as they are)
        private static AniPackedChannel TryPack(List<AniKey> ks, bool rotation, int rebuild, double tol, List<double> checkT, List<double[]> want, int variant)
        {
            int n = ks.Count;
            var mean = new double[4];
            if (variant < 2) foreach (var k in ks) for (int c = 0; c < 4; c++) mean[c] += k.V[c] / n;
            double[][] axes;
            if (variant == 0)
            {
                // principal axes of the key values
                var cov = new double[4, 4];
                foreach (var k in ks)
                    for (int a = 0; a < 4; a++)
                        for (int b = 0; b < 4; b++) cov[a, b] += (k.V[a] - mean[a]) * (k.V[b] - mean[b]);
                axes = Eigen(cov);
                if (rebuild >= 0)
                {
                    // the axis dropped for the rebuilt component: the one most along that component
                    int drop = Enumerable.Range(0, 4).OrderByDescending(i => Math.Abs(axes[i][rebuild])).First();
                    axes = axes.Where((x, i) => i != drop).Append(axes[drop]).ToArray();
                }
            }
            else
            {
                axes = Enumerable.Range(0, 4).Select(i => Enumerable.Range(0, 4).Select(k => k == i ? 1.0 : 0.0).ToArray()).ToArray();
                if (rebuild >= 0) axes = axes.Where((x, i) => i != rebuild).Append(axes[rebuild]).ToArray();
            }
            var pc = new AniPackedChannel { Axes = axes };
            if (rebuild >= 0) pc.Mode = rebuild == 0 ? 24 : rebuild == 1 ? 20 : rebuild == 2 ? 18 : 17;
            var off = (double[])mean.Clone();
            var active = new bool[4];
            for (int i = 0; i < 4; i++)
            {
                double lo = double.MaxValue, hi = double.MinValue;
                foreach (var k in ks) { double pr = Dot(Sub(k.V, mean), axes[i]); lo = Math.Min(lo, pr); hi = Math.Max(hi, pr); }
                double range = hi - lo;
                if (variant == 2)
                {
                    // no transform: the component itself, in [-1, 1] (or [0, 1])
                    if (lo < -1 || hi > 1) return null;
                    if ((rebuild >= 0 && i == 3) || (Math.Abs(lo) <= 0.1 * tol && Math.Abs(hi) <= 0.1 * tol)) continue;
                    active[i] = true;
                    pc.Unsigned[i] = lo >= 0;
                    pc.Scale[i] = 1;
                    continue;
                }
                // the last axis is the one the rebuilt component stands in for
                if (range <= 0.1 * tol || (rebuild >= 0 && i == 3))
                {
                    for (int c = 0; c < 4; c++) off[c] += 0.5 * (lo + hi) * axes[i][c];
                    continue;
                }
                if (range > 2) return null;   // the matrix can't scale up: needs values outside [-1, 1]
                active[i] = true;
                pc.Unsigned[i] = range <= 1;
                double scale = pc.Unsigned[i] ? range : range / 2;
                double basePr = pc.Unsigned[i] ? lo : 0.5 * (lo + hi);
                pc.Scale[i] = Math.Min(1, scale);
                for (int c = 0; c < 4; c++) off[c] += basePr * axes[i][c];
            }
            if (variant == 2) { pc.Matrix = null; pc.Offset = new float[4]; }
            else
            {
            pc.Matrix = new short[16];
            for (int i = 0; i < 4; i++)
                for (int c = 0; c < 4; c++)
                    pc.Matrix[4 * i + c] = (short)Math.Max(-32767, Math.Min(32767, Math.Round((active[i] ? pc.Scale[i] : 0) * axes[i][c] * 32767)));
            pc.Offset = off.Select(x => (float)x).ToArray();
            }
            var offF = pc.Offset.Select(x => (double)x).ToArray();

            // coordinates of each key along the (quantised) rows: solve the 4x4 system so matrix rounding doesn't add error
            var rows = Enumerable.Range(0, 4).Select(pc.Rows).ToArray();
            var u = new double[n][];
            var ut = new double[n][];
            for (int k = 0; k < n; k++)
            {
                u[k] = new double[4];
                ut[k] = new double[4];
                var dv = Sub(ks[k].V, offF);
                for (int i = 0; i < 4; i++)
                    if (active[i])
                    {
                        double rr = Dot(rows[i], rows[i]);
                        u[k][i] = rr > 0 ? Dot(dv, rows[i]) / rr : 0;
                        ut[k][i] = rr > 0 ? Dot(ks[k].G, rows[i]) / rr : 0;
                    }
            }
            var spans = new List<double>();
            for (int k = 0; k + 1 < n; k++) spans.Add(ks[k + 1].T - ks[k].T);
            spans.Sort();
            double span = Math.Max(spans.Count > 0 ? spans[(int)(spans.Count * 0.9)] : 0, 1e-3);

            // first guess at the bits from the tolerance, then add bits where they help most until the curve is within it
            var vm = new int[4];
            var tdesc = new (int S, int E, int M)[4];
            var tmaxA = new double[4];
            var tnegA = new bool[4];
            for (int i = 0; i < 4; i++)
            {
                if (!active[i]) continue;
                vm[i] = Math.Max(1, (int)Math.Ceiling(Math.Log(pc.Scale[i] / tol + 1, 2)));
                tmaxA[i] = ut.Max(x => Math.Abs(x[i]));
                tnegA[i] = ut.Any(x => x[i] < 0);
                tdesc[i] = TangentDesc(tmaxA[i], tnegA[i], 0.5 * tol / (0.15 * span) / Math.Max(pc.Scale[i], 1e-6), 0);
            }

            double Evaluate()
            {
                for (int i = 0; i < 4; i++)
                {
                    pc.Val[i] = active[i] ? (pc.Unsigned[i] ? 0 : 1, 0, Math.Min(31, vm[i])) : (0, 0, 0);
                    pc.Tan[i] = active[i] ? tdesc[i] : (0, 0, 0);
                }
                pc.BitsPerKey = pc.Val.Concat(pc.Tan).Sum(d => d.S + d.E + d.M);
                pc.Fields.Clear();
                var dec = new List<AniKey>(n);
                for (int k = 0; k < n; k++)
                {
                    var f = new long[8];
                    var uq = new double[4];
                    var gq = new double[4];
                    for (int i = 0; i < 4; i++)
                    {
                        (f[i], uq[i]) = Quantise(u[k][i], pc.Val[i]);
                        (f[4 + i], gq[i]) = Quantise(ut[k][i], pc.Tan[i]);
                    }
                    pc.Fields.Add(f);
                    dec.Add(Decode(pc, uq, gq, ks[k].T, offF, rows));
                }
                var ch = new AniChannel { Keys = dec };
                double err = 0;
                for (int j = 0; j < checkT.Count; j++)
                {
                    var v = ch.Evaluate(checkT[j]);
                    if (rotation) { Normalise(v); if (Dot(v, want[j]) < 0) Neg(v); }
                    for (int c = 0; c < 4; c++) err = Math.Max(err, Math.Abs(v[c] - want[j][c]));
                }
                return pc.Error = err;
            }

            double e = Evaluate();
            for (int step = 0; step < 48 && e > tol; step++)
            {
                if (pc.BitsPerKey > 511) return null;
                // try one more bit on each value and each tangent component; keep the change that lowers the error most
                int bestK = -1; double bestE = e;
                for (int k = 0; k < 8; k++)
                {
                    int i = k & 3;
                    if (!active[i]) continue;
                    var saveV = vm[i]; var saveT = tdesc[i];
                    if (k < 4) { if (vm[i] >= 31) continue; vm[i]++; }
                    else
                    {
                        var t = tdesc[i];
                        if (t.M == 0) tdesc[i] = TangentDesc(tmaxA[i], tnegA[i], 0, 3);
                        else if (t.M >= (t.E > 0 ? 23 : 31)) continue;
                        else tdesc[i] = (t.S, t.E, t.M + 1);
                    }
                    double ek = Evaluate();
                    vm[i] = saveV; tdesc[i] = saveT;
                    if (ek < bestE - 1e-12) { bestE = ek; bestK = k; }
                }
                if (bestK < 0)
                {
                    // no single bit helps (both errors matter): one more bit everywhere
                    for (int i = 0; i < 4; i++)
                        if (active[i])
                        {
                            vm[i] = Math.Min(31, vm[i] + 1);
                            var t = tdesc[i];
                            tdesc[i] = t.M == 0 ? TangentDesc(tmaxA[i], tnegA[i], 0, 3) : (t.S, t.E, Math.Min(t.E > 0 ? 23 : 31, t.M + 1));
                        }
                }
                else if (bestK < 4) vm[bestK]++;
                else
                {
                    int i = bestK & 3; var t = tdesc[i];
                    tdesc[i] = t.M == 0 ? TangentDesc(tmaxA[i], tnegA[i], 0, 3) : (t.S, t.E, t.M + 1);
                }
                e = Evaluate();
            }
            return e <= tol && pc.BitsPerKey <= 511 ? pc : null;
        }

        /// <summary>Descriptor for a tangent component up to tmax: none when it is below tTol, fixed point when it fits
        /// [-1, 1], else a small float wide enough for tmax and fine enough near zero.</summary>
        private static (int S, int E, int M) TangentDesc(double tmax, bool neg, double tTol, int minBits)
        {
            if (tmax <= tTol && minBits == 0) return (0, 0, 0);
            if (tTol <= 0) tTol = tmax * 1e-2 + 1e-9;
            if (tmax <= 1)
                return (neg ? 1 : 0, 0, Math.Max(Math.Max(1, minBits), Math.Min(31, (int)Math.Ceiling(Math.Log(1 / tTol + 1, 2)))));
            int ne = 3;
            while (ne < 8 && (Math.Pow(2, Bias[ne] - 127) > tTol || Math.Pow(2, Bias[ne] - 127 + (1 << ne)) <= tmax)) ne++;
            int nm = Math.Max(Math.Max(1, minBits), (int)Math.Ceiling(Math.Log(tmax / tTol, 2)) - 1);
            return (neg ? 1 : 0, ne, Math.Min(23, nm));
        }

        /// <summary>Raw field and the value the runtime will read back for x under descriptor d (the reader's DecodePacked).</summary>
        private static (long Field, double Value) Quantise(double x, (int S, int E, int M) d)
        {
            int tot = d.S + d.E + d.M;
            if (tot == 0) return (0, 0);
            if (d.E == 0)
            {
                long mask = (1L << d.M) - 1;
                if (d.M == 0) return (0, 0);
                long q = (long)Math.Round(x * mask);
                if (d.S == 0) q = Math.Max(0, Math.Min(mask, q));
                else q = Math.Max(-mask, Math.Min(mask, q));
                long field = q < 0 ? q + (1L << (d.M + 1)) : q;
                return (field, (double)q / mask);
            }
            // small float: (1 + m / 2^M) * 2^(e - 127), e = field + Bias[E]
            int sign = x < 0 && d.S > 0 ? 1 : 0;
            double ax = Math.Abs(x);
            int eLo = Bias[d.E], eHi = Bias[d.E] + (1 << d.E) - 1;
            long best = 0; double bestV = 0, bestErr = double.MaxValue;
            int e0 = ax > 0 ? (int)Math.Floor(Math.Log(ax, 2)) + 127 : eLo;
            for (int e = Math.Max(eLo, e0 - 1); e <= Math.Min(eHi, e0 + 1); e++)
            {
                double p = Math.Pow(2, e - 127);
                long m = (long)Math.Round((ax / p - 1) * (1L << d.M));
                m = Math.Max(0, Math.Min((1L << d.M) - 1, m));
                // what the runtime makes of it: the mantissa widened to 23 bits, as a float
                int mant = d.M <= 23 ? (int)(m << (23 - d.M)) : (int)(m >> (d.M - 23));
                double v = BitConverter.Int32BitsToSingle(((e & 0xff) << 23) | mant);
                if (Math.Abs(v - ax) < bestErr) { bestErr = Math.Abs(v - ax); bestV = v; best = ((long)(e - eLo) << d.M) | m; }
            }
            if (ax == 0 || Math.Pow(2, eLo - 127) > ax)
            {
                // below the smallest magnitude: the smallest one (the decoder has no zero in float mode)
                long m = 0; double v = Math.Pow(2, eLo - 127);
                if (Math.Abs(v - ax) < bestErr) { bestErr = Math.Abs(v - ax); bestV = v; best = m; }
            }
            long fieldF = ((long)sign << (d.E + d.M)) | best;
            return (fieldF, sign != 0 ? -bestV : bestV);
        }

        private static AniKey Decode(AniPackedChannel pc, double[] u, double[] g, double t, double[] off, double[][] rows)
        {
            var v = (double[])off.Clone();
            var gg = new double[4];
            for (int i = 0; i < 4; i++)
                for (int c = 0; c < 4; c++) { v[c] += rows[i][c] * u[i]; gg[c] += rows[i][c] * g[i]; }
            int ci = pc.Mode == 24 ? 0 : pc.Mode == 20 ? 1 : pc.Mode == 18 ? 2 : pc.Mode == 17 ? 3 : -1;
            if (ci >= 0)
            {
                double s = 0;
                for (int c = 0; c < 4; c++) if (c != ci) s += v[c] * v[c];
                v[ci] = (v[ci] >= 0 ? 1 : -1) * Math.Sqrt(Math.Max(0, 1 - s));
            }
            return new AniKey { T = t, V = v, G = gg };
        }

        // ---- small linear algebra

        private static double Dot(double[] a, double[] b) { double s = 0; for (int i = 0; i < 4; i++) s += a[i] * b[i]; return s; }
        private static double[] Sub(double[] a, double[] b) => Enumerable.Range(0, 4).Select(i => a[i] - b[i]).ToArray();
        private static void Neg(double[] a) { for (int i = 0; i < a.Length; i++) a[i] = -a[i]; }
        private static void Normalise(double[] v) { double l = Math.Sqrt(Dot(v, v)); if (l > 1e-12) for (int i = 0; i < 4; i++) v[i] /= l; }

        /// <summary>Eigenvectors of a symmetric 4x4 matrix (Jacobi), largest eigenvalue first.</summary>
        private static double[][] Eigen(double[,] m)
        {
            var a = (double[,])m.Clone();
            var v = new double[4, 4];
            for (int i = 0; i < 4; i++) v[i, i] = 1;
            for (int sweep = 0; sweep < 60; sweep++)
            {
                double offd = 0;
                for (int p = 0; p < 4; p++) for (int q = p + 1; q < 4; q++) offd += a[p, q] * a[p, q];
                if (offd < 1e-30) break;
                for (int p = 0; p < 4; p++)
                    for (int q = p + 1; q < 4; q++)
                    {
                        if (Math.Abs(a[p, q]) < 1e-300) continue;
                        double th = 0.5 * Math.Atan2(2 * a[p, q], a[q, q] - a[p, p]);
                        double c = Math.Cos(th), s = Math.Sin(th);
                        for (int k = 0; k < 4; k++)
                        {
                            double akp = a[k, p], akq = a[k, q];
                            a[k, p] = c * akp - s * akq; a[k, q] = s * akp + c * akq;
                        }
                        for (int k = 0; k < 4; k++)
                        {
                            double apk = a[p, k], aqk = a[q, k];
                            a[p, k] = c * apk - s * aqk; a[q, k] = s * apk + c * aqk;
                        }
                        for (int k = 0; k < 4; k++)
                        {
                            double vkp = v[k, p], vkq = v[k, q];
                            v[k, p] = c * vkp - s * vkq; v[k, q] = s * vkp + c * vkq;
                        }
                    }
            }
            return Enumerable.Range(0, 4).OrderByDescending(i => a[i, i])
                             .Select(i => Enumerable.Range(0, 4).Select(k => v[k, i]).ToArray()).ToArray();
        }
    }
}
