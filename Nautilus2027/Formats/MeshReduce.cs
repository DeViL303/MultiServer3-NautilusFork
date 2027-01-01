#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace Nautilus2027.Formats
{
    /// <summary>
    /// Makes a mesh lighter by moving vertices onto a neighbour, the least visible ones first (quadric error). Vertices are only taken away,
    /// never moved, so what is left keeps its texture coordinates, skin weights and blend shapes. Seams and open edges stay where they are.
    /// </summary>
    internal static class MeshReduce
    {
        private struct Quadric
        {
            private double _a, _b, _c, _d, _e, _f, _g, _h, _i, _j;
            public void Plane(Vector3 n, double d, double w)
            {
                _a += w * n.X * n.X; _b += w * n.X * n.Y; _c += w * n.X * n.Z; _d += w * n.X * d; _e += w * n.Y * n.Y; _f += w * n.Y * n.Z; _g += w * n.Y * d; _h += w * n.Z * n.Z; _i += w * n.Z * d; _j += w * d * d;
            }
            public void Add(in Quadric q) { _a += q._a; _b += q._b; _c += q._c; _d += q._d; _e += q._e; _f += q._f; _g += q._g; _h += q._h; _i += q._i; _j += q._j; }
            public double At(Vector3 p) => _a * p.X * p.X + 2 * _b * p.X * p.Y + 2 * _c * p.X * p.Z + 2 * _d * p.X + _e * p.Y * p.Y + 2 * _f * p.Y * p.Z + 2 * _g * p.Y + _h * p.Z * p.Z + 2 * _i * p.Z + _j;
        }

        /// <summary>
        /// The triangles of the lighter mesh, still by the old vertex numbers. weight: how much each vertex matters (1 = plain).
        /// </summary>
        public static int[] Run(Vector3[] p, int[] tris, int wanted, float[] weight = null)
        {
            int count = tris.Length / 3;
            if (count <= wanted) return tris;
            // vertices at the same place are one corner here ("wedges" of it)
            var spot = new int[p.Length];
            var first = new Dictionary<Vector3, int>();
            for (int i = 0; i < p.Length; i++) { if (!first.TryGetValue(p[i], out int s)) first[p[i]] = s = i; spot[i] = s; }
            var t = (int[])tris.Clone();
            var alive = new bool[count];
            var of = new Dictionary<int, HashSet<int>>();        // spot -> its triangles
            HashSet<int> Of(int s) { if (!of.TryGetValue(s, out var l)) of[s] = l = new HashSet<int>(); return l; }
            int left = 0;
            for (int f = 0; f < count; f++)
            {
                int a = spot[t[3 * f]], b = spot[t[3 * f + 1]], c = spot[t[3 * f + 2]];
                if (a == b || b == c || a == c) continue;
                alive[f] = true; left++;
                Of(a).Add(f); Of(b).Add(f); Of(c).Add(f);
            }
            var q = new Dictionary<int, Quadric>();
            void Put(int s, Vector3 n, double d, double w) { q.TryGetValue(s, out var x); x.Plane(n, d, w); q[s] = x; }
            var edges = new Dictionary<(int, int), int>();
            for (int f = 0; f < count; f++)
            {
                if (!alive[f]) continue;
                int[] v = { spot[t[3 * f]], spot[t[3 * f + 1]], spot[t[3 * f + 2]] };
                var n = Vector3.Cross(p[v[1]] - p[v[0]], p[v[2]] - p[v[0]]);
                float area = n.Length();
                if (area < 1e-14f) continue;
                n /= area;
                double d = -Vector3.Dot(n, p[v[0]]);
                foreach (int s in v) Put(s, n, d, area);
                for (int k = 0; k < 3; k++) { var e = v[k] < v[(k + 1) % 3] ? (v[k], v[(k + 1) % 3]) : (v[(k + 1) % 3], v[k]); edges[e] = edges.TryGetValue(e, out int m) ? m + 1 : 1; }
            }
            // an open edge gets a wall, so it isn't eaten away
            for (int f = 0; f < count; f++)
            {
                if (!alive[f]) continue;
                int[] v = { spot[t[3 * f]], spot[t[3 * f + 1]], spot[t[3 * f + 2]] };
                var n = Vector3.Cross(p[v[1]] - p[v[0]], p[v[2]] - p[v[0]]);
                for (int k = 0; k < 3; k++)
                {
                    int a = v[k], b = v[(k + 1) % 3];
                    if (edges[a < b ? (a, b) : (b, a)] != 1) continue;
                    var side = Vector3.Cross(p[b] - p[a], n);
                    float l = side.Length();
                    if (l < 1e-14f) continue;
                    side /= l;
                    double d = -Vector3.Dot(side, p[a]), w = 40 * Vector3.DistanceSquared(p[a], p[b]);
                    Put(a, side, d, w); Put(b, side, d, w);
                }
            }
            float Heavy(int s) => weight == null ? 1 : weight[s];
            double Cost(int from, int to)
            {
                q.TryGetValue(from, out var x);
                return (Math.Max(0, x.At(p[to])) + 1e-9 * Vector3.DistanceSquared(p[from], p[to]) + 1e-16) * Heavy(from);
            }
            var refused = new HashSet<(int, int)>();
            var queue = new PriorityQueue<(int From, int To, int Stamp), double>();
            var stamp = new Dictionary<int, int>();
            int Stamp(int s) => stamp.TryGetValue(s, out int n) ? n : 0;
            void Ask(int s)
            {
                if (!of.TryGetValue(s, out var l) || l.Count == 0) return;
                int best = -1; double cost = double.MaxValue;
                foreach (int f in l) for (int k = 0; k < 3; k++) { int o = spot[t[3 * f + k]]; if (o == s) continue; double c = Cost(s, o); if (c < cost && !refused.Contains((s, o))) { cost = c; best = o; } }
                if (best >= 0) queue.Enqueue((s, best, Stamp(s)), cost);
            }
            foreach (int s in of.Keys.ToList()) Ask(s);
            var wedge = new Dictionary<int, int>();
            while (left > wanted && queue.Count > 0)
            {
                var (from, to, when) = queue.Dequeue();
                if (Stamp(from) != when || !of.TryGetValue(from, out var mine) || mine.Count == 0) continue;
                if (!of.TryGetValue(to, out var other) || other.Count == 0) { stamp[from] = when + 1; Ask(from); continue; }
                // every wedge here must have a partner there, on the same side of a seam
                wedge.Clear();
                bool ok = true;
                foreach (int f in mine)
                {
                    int here = -1, there = -1;
                    for (int k = 0; k < 3; k++) { int v = t[3 * f + k]; if (spot[v] == from) here = v; else if (spot[v] == to) there = v; }
                    if (there < 0) continue;
                    if (wedge.TryGetValue(here, out int had)) { if (had != there) { ok = false; break; } }
                    else wedge[here] = there;
                }
                if (ok)
                    foreach (int f in mine)
                    {
                        int here = -1; bool shared = false;
                        for (int k = 0; k < 3; k++) { int v = t[3 * f + k]; if (spot[v] == from) here = v; else if (spot[v] == to) shared = true; }
                        if (!wedge.ContainsKey(here)) { ok = false; break; }
                        if (shared) continue;
                        // the triangle must not turn over
                        Vector3 A = p[t[3 * f]], B = p[t[3 * f + 1]], C = p[t[3 * f + 2]];
                        var before = Vector3.Cross(B - A, C - A);
                        if (spot[t[3 * f]] == from) A = p[to]; else if (spot[t[3 * f + 1]] == from) B = p[to]; else C = p[to];
                        var after = Vector3.Cross(B - A, C - A);
                        if (Vector3.Dot(before, after) <= 0.25f * before.Length() * after.Length()) { ok = false; break; }
                    }
                if (!ok) { refused.Add((from, to)); stamp[from] = when + 1; Ask(from); continue; }
                foreach (int f in mine.ToList())
                {
                    bool shared = false;
                    for (int k = 0; k < 3; k++) if (spot[t[3 * f + k]] == to) shared = true;
                    if (shared)
                    {
                        alive[f] = false; left--;
                        for (int k = 0; k < 3; k++) Of(spot[t[3 * f + k]]).Remove(f);
                        continue;
                    }
                    for (int k = 0; k < 3; k++) if (spot[t[3 * f + k]] == from) t[3 * f + k] = wedge[t[3 * f + k]];
                    other.Add(f);
                }
                of.Remove(from);
                q.TryGetValue(from, out var qa); q.TryGetValue(to, out var qb); qb.Add(qa); q[to] = qb;
                var around = new HashSet<int> { to };
                foreach (int f in other) for (int k = 0; k < 3; k++) around.Add(spot[t[3 * f + k]]);
                foreach (int s in around) { stamp[s] = Stamp(s) + 1; Ask(s); }
            }
            var o = new List<int>(3 * left);
            for (int f = 0; f < count; f++) if (alive[f]) { o.Add(t[3 * f]); o.Add(t[3 * f + 1]); o.Add(t[3 * f + 2]); }
            return o.ToArray();
        }
    }
}
