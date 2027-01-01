#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace Nautilus2027.Formats
{
    /// <summary>
    /// A model cut into small cubes, to measure distances inside it: from a hand to the hip the way goes through the arm, not across the gap. Works on models
    /// made of many loose parts and with holes: a cube counts as inside when there is surface in at least five of the six directions.
    /// </summary>
    internal sealed class RigVoxels
    {
        public readonly int Nx, Ny, Nz;
        public readonly float Cell;
        public readonly Vector3 Low;
        public readonly bool[] Solid;

        public RigVoxels(IEnumerable<(Vector3[] P, int[] Tris)> parts, int tall)
        {
            var list = parts.ToList();
            Vector3 lo = new Vector3(float.MaxValue), hi = new Vector3(float.MinValue);
            foreach (var (p, tris) in list) foreach (int t in tris) { lo = Vector3.Min(lo, p[t]); hi = Vector3.Max(hi, p[t]); }
            var size = hi - lo;
            Cell = Math.Max(1e-9f, Math.Max(size.Y, Math.Max(size.X, size.Z)) / tall);
            Low = lo - new Vector3(1.5f * Cell);
            Nx = (int)(size.X / Cell) + 4; Ny = (int)(size.Y / Cell) + 4; Nz = (int)(size.Z / Cell) + 4;
            var skin = new bool[Nx * Ny * Nz];
            foreach (var (p, tris) in list)
                for (int i = 0; i + 2 < tris.Length; i += 3)
                {
                    Vector3 a = p[tris[i]], b = p[tris[i + 1]] - a, c = p[tris[i + 2]] - a;
                    int n = Math.Min(400, 1 + (int)(Math.Max(b.Length(), Math.Max(c.Length(), (b - c).Length())) / (0.6f * Cell)));
                    for (int u = 0; u <= n; u++)
                        for (int v = 0; v <= n - u; v++) skin[At(a + b * ((float)u / n) + c * ((float)v / n))] = true;
                }
            var hits = new byte[skin.Length];
            void Sweep(int count, int other1, int step1, int other2, int step2, int step)
            {
                for (int i = 0; i < other1; i++)
                    for (int j = 0; j < other2; j++)
                    {
                        int at = i * step1 + j * step2;
                        bool seen = false;
                        for (int k = 0; k < count; k++, at += step) { if (seen) hits[at]++; seen |= skin[at]; }
                        seen = false; at -= step;
                        for (int k = 0; k < count; k++, at -= step) { if (seen) hits[at]++; seen |= skin[at]; }
                    }
            }
            Sweep(Nx, Ny, Nx, Nz, Nx * Ny, 1); Sweep(Ny, Nx, 1, Nz, Nx * Ny, Nx); Sweep(Nz, Nx, 1, Ny, Nx, Nx * Ny);
            Solid = new bool[skin.Length];
            for (int i = 0; i < skin.Length; i++) Solid[i] = skin[i] || hits[i] >= 5;
        }

        private static int In(float v, int n) => v < 0 ? 0 : v >= n ? n - 1 : (int)v;
        public int At(Vector3 p) { p = (p - Low) / Cell; return In(p.X, Nx) + Nx * (In(p.Y, Ny) + Ny * In(p.Z, Nz)); }
        public Vector3 Middle(int i) => Low + new Vector3(i % Nx + 0.5f, i / Nx % Ny + 0.5f, i / (Nx * Ny) + 0.5f) * Cell;

        /// <summary>The way from the nearest of these lines to each cube, through the inside; float.MaxValue where there is none.</summary>
        public float[] From(IEnumerable<(Vector3 A, Vector3 B)> lines)
        {
            var seeds = new HashSet<int>();
            foreach (var (a, b) in lines)
            {
                int n = 1 + (int)((b - a).Length() / (0.5f * Cell));
                for (int i = 0; i <= n; i++) seeds.Add(At(Vector3.Lerp(a, b, (float)i / n)));
            }
            return From(seeds);
        }

        public float[] From(IEnumerable<int> seeds)
        {
            // steps of 10, 14 and 17 tenths of a cube; one bucket for each distance
            var far = new int[Solid.Length];
            Array.Fill(far, int.MaxValue);
            var ring = Enumerable.Range(0, 32).Select(_ => new Stack<int>()).ToArray();
            int waiting = 0;
            foreach (int s in seeds) if (far[s] != 0) { far[s] = 0; ring[0].Push(s); waiting++; }
            for (int d = 0; waiting > 0; d++)
            {
                var now = ring[d & 31];
                while (now.Count > 0)
                {
                    int at = now.Pop(); waiting--;
                    if (far[at] != d) continue;
                    int x = at % Nx, y = at / Nx % Ny, z = at / (Nx * Ny);
                    for (int c = z > 0 ? -1 : 0; c <= (z < Nz - 1 ? 1 : 0); c++)
                        for (int b = y > 0 ? -1 : 0; b <= (y < Ny - 1 ? 1 : 0); b++)
                            for (int a = x > 0 ? -1 : 0; a <= (x < Nx - 1 ? 1 : 0); a++)
                            {
                                int to = at + a + Nx * (b + Ny * c), many = Math.Abs(a) + Math.Abs(b) + Math.Abs(c);
                                if (many == 0 || !Solid[to]) continue;
                                int way = d + (many == 1 ? 10 : many == 2 ? 14 : 17);
                                if (way >= far[to]) continue;
                                far[to] = way; ring[way & 31].Push(to); waiting++;
                            }
                }
            }
            return far.Select(f => f == int.MaxValue ? float.MaxValue : f * 0.1f * Cell).ToArray();
        }
    }

    /// <summary>Finds the nearest of many points.</summary>
    internal sealed class NearPoints
    {
        private readonly Vector3[] _p;
        private readonly Dictionary<(int, int, int), List<int>> _in = new Dictionary<(int, int, int), List<int>>();
        private readonly float _cell;

        public NearPoints(Vector3[] p, float cell)
        {
            _p = p; _cell = cell;
            for (int i = 0; i < p.Length; i++) { var k = Key(p[i]); if (!_in.TryGetValue(k, out var l)) _in[k] = l = new List<int>(); l.Add(i); }
        }
        private (int, int, int) Key(Vector3 v) => ((int)Math.Floor(v.X / _cell), (int)Math.Floor(v.Y / _cell), (int)Math.Floor(v.Z / _cell));

        /// <summary>Up to <paramref name="many"/> of them, the nearest first; looks no further than reach.</summary>
        public List<(int At, float Far)> Find(Vector3 v, int many, float reach)
        {
            var best = new List<(int, float)>();
            void Try(int i)
            {
                float d = Vector3.Distance(v, _p[i]);
                if (d > reach || best.Count == many && d >= best[many - 1].Item2) return;
                int k = best.FindIndex(q => q.Item2 > d);
                best.Insert(k < 0 ? best.Count : k, (i, d));
                if (best.Count > many) best.RemoveAt(many);
            }
            var (x, y, z) = Key(v);
            int most = (int)Math.Ceiling(reach / _cell);
            for (int r = 0; r <= most; r++)
            {
                if (best.Count == many && best[many - 1].Item2 <= (r - 1) * _cell) break;
                if (r > 3) { best.Clear(); for (int i = 0; i < _p.Length; i++) Try(i); break; }      // far from all of them: looking at each is quicker
                for (int c = -r; c <= r; c++) for (int b = -r; b <= r; b++) for (int a = -r; a <= r; a++)
                {
                    if (Math.Max(Math.Abs(a), Math.Max(Math.Abs(b), Math.Abs(c))) != r || !_in.TryGetValue((x + a, y + b, z + c), out var l)) continue;
                    foreach (int i in l) Try(i);
                }
            }
            return best;
        }
    }

    /// <summary>A smooth bend of space that takes a set of points exactly to others (a thin-plate spline).</summary>
    internal sealed class RigWarp
    {
        private readonly Vector3[] _from;
        private readonly double[][] _w;         // per axis: one for each point, then 1, x, y, z

        public RigWarp(Vector3[] from, Vector3[] to)
        {
            _from = from;
            int n = from.Length, m = n + 4;
            var a = new double[m, m + 3];
            for (int i = 0; i < n; i++)
            {
                for (int j = 0; j < n; j++) a[i, j] = Vector3.Distance(from[i], from[j]);
                a[i, n] = a[n, i] = 1; a[i, n + 1] = a[n + 1, i] = from[i].X; a[i, n + 2] = a[n + 2, i] = from[i].Y; a[i, n + 3] = a[n + 3, i] = from[i].Z;
                a[i, m] = to[i].X; a[i, m + 1] = to[i].Y; a[i, m + 2] = to[i].Z;
            }
            for (int c = 0; c < m; c++)
            {
                int p = c;
                for (int r = c + 1; r < m; r++) if (Math.Abs(a[r, c]) > Math.Abs(a[p, c])) p = r;
                if (Math.Abs(a[p, c]) < 1e-12) continue;
                if (p != c) for (int k = 0; k < m + 3; k++) (a[c, k], a[p, k]) = (a[p, k], a[c, k]);
                for (int r = 0; r < m; r++)
                {
                    if (r == c) continue;
                    double f = a[r, c] / a[c, c];
                    if (f != 0) for (int k = c; k < m + 3; k++) a[r, k] -= f * a[c, k];
                }
            }
            _w = Enumerable.Range(0, 3).Select(x => Enumerable.Range(0, m).Select(i => Math.Abs(a[i, i]) < 1e-12 ? 0 : a[i, m + x] / a[i, i]).ToArray()).ToArray();
        }

        public Vector3 At(Vector3 p)
        {
            int n = _from.Length;
            double x = 0, y = 0, z = 0;
            for (int i = 0; i < n; i++) { double d = Vector3.Distance(p, _from[i]); x += d * _w[0][i]; y += d * _w[1][i]; z += d * _w[2][i]; }
            double L(double[] w) => w[n] + w[n + 1] * p.X + w[n + 2] * p.Y + w[n + 3] * p.Z;
            return new Vector3((float)(x + L(_w[0])), (float)(y + L(_w[1])), (float)(z + L(_w[2])));
        }
    }
}
