// Large scenes: keep the voxel grid to a size that fits in memory.
//
// Home scene models often carry a few enormous flat ground / shadow planes (two triangles kilometres across)
// around a level that is only a few hundred metres wide. Voxelising their bounding box would need trillions of
// voxels. Those planes are clipped to the area that holds the level's normal-sized geometry, which keeps the
// part of them that lies under the level as floor. If the level itself is still too large for the chosen
// complexity, it is written as triangle-mesh collision (hkpSimpleMeshShape + MOPP), as Home's own large scenes are.
using System;
using System.Collections.Generic;
using System.Linq;

namespace Mdl2Hkx
{
    public static class LargeScene
    {
        /// <summary>A triangle with an edge longer than this (metres) is treated as a backdrop / ground plane when
        /// finding the level's extent. Such triangles are still used, clipped to that extent.</summary>
        public const double MaxDetailEdge = 64.0;
        /// <summary>Largest floor footprint (m², X by Z) that box collision is used for; larger levels get mesh collision.
        /// Box collision suits apartments and rooms; a 100 x 57 m plaza already needs ~17,000 boxes.</summary>
        public const double MaxBoxFootprint = 2500;
        /// <summary>Space kept around the level's normal-sized geometry when clipping (metres).</summary>
        public const double CropMargin = 4.0;

        public sealed class Plan
        {
            public List<CollisionMesh> Meshes = new();
            public double Voxel;
            public long Voxels;
            public Box? Crop;
            public int ClippedTriangles, DroppedTriangles;
            /// <summary>Too large for box collision: write the filtered triangles as simple-mesh bodies.</summary>
            public bool UseMeshCollision;
            public List<string> Notes = new();
        }

        /// <summary>Voxels the converter allocates for this extent (its grid has a 3-voxel border).</summary>
        public static long VoxelCount(Box b, double v)
        {
            double n = 1;
            for (int a = 0; a < 3; a++) n *= Math.Ceiling((b.Max[a] - b.Min[a]) / v + 6);
            return n > long.MaxValue ? long.MaxValue : (long)n;
        }

        /// <summary>Extent of the triangles the converter will actually use (after the material filter).</summary>
        public static Box? UsedBounds(IList<CollisionMesh> meshes, ConversionSettings s, bool detailOnly)
        {
            var filter = new MeshFilter(s);
            var lo = new Vec3(double.MaxValue, double.MaxValue, double.MaxValue);
            var hi = new Vec3(double.MinValue, double.MinValue, double.MinValue);
            bool any = false;
            foreach (var me in meshes)
            {
                if (filter.SkipReason(me) != null) continue;
                var P = me.Positions;
                foreach (var (a, b, c) in me.Triangles)
                {
                    if (a < 0 || b < 0 || c < 0 || a >= P.Length || b >= P.Length || c >= P.Length) continue;
                    if (s.MinY.HasValue && Math.Max(P[a].Y, Math.Max(P[b].Y, P[c].Y)) < s.MinY.Value) continue;
                    if (detailOnly && Math.Max((P[a] - P[b]).Length, Math.Max((P[b] - P[c]).Length, (P[c] - P[a]).Length)) > MaxDetailEdge) continue;
                    foreach (var p in new[] { P[a], P[b], P[c] })
                        for (int k = 0; k < 3; k++) { lo[k] = Math.Min(lo[k], p[k]); hi[k] = Math.Max(hi[k], p[k]); }
                    any = true;
                }
            }
            return any ? new Box(lo, hi) : null;
        }

        /// <summary>
        /// Decide the triangles and voxel size for a conversion: unchanged when the preset fits the budget,
        /// otherwise clipped to the level's extent and, if still too large, marked for triangle-mesh collision.
        /// </summary>
        public static Plan Prepare(IList<CollisionMesh> meshes, ConversionSettings s, long voxelBudget)
        {
            var plan = new Plan { Meshes = meshes.ToList(), Voxel = s.Voxel };
            var used = UsedBounds(meshes, s, false) ?? throw new InvalidOperationException("The model has no collision geometry after the material filter.");
            plan.Voxels = VoxelCount(used, s.Voxel);
            if (plan.Voxels <= voxelBudget && (used.Max.X - used.Min.X) * (used.Max.Z - used.Min.Z) <= MaxBoxFootprint) return plan;

            var area = used;
            var detail = UsedBounds(meshes, s, true);
            if (detail.HasValue)
            {
                var lo = detail.Value.Min; var hi = detail.Value.Max;
                if (s.Spawn.HasValue)
                    for (int k = 0; k < 3; k++) { lo[k] = Math.Min(lo[k], s.Spawn.Value[k]); hi[k] = Math.Max(hi[k], s.Spawn.Value[k]); }
                for (int k = 0; k < 3; k++) { lo[k] -= CropMargin; hi[k] += CropMargin; }
                var crop = new Box(lo, hi);
                // Only crop when it actually shrinks the extent.
                if (VoxelCount(crop, s.Voxel) < plan.Voxels)
                {
                    plan.Meshes = Clip(meshes, crop, out plan.ClippedTriangles, out plan.DroppedTriangles);
                    plan.Crop = crop;
                    area = UsedBounds(plan.Meshes, s, false) ?? crop;
                    var e = used.Max - used.Min; var c = area.Max - area.Min;
                    plan.Notes.Add($"large backdrop / ground planes clipped to the level area: model extent {e.X:0} x {e.Y:0} x {e.Z:0} m reduced to {c.X:0} x {c.Y:0} x {c.Z:0} m " +
                                   $"({plan.ClippedTriangles:N0} triangle(s) clipped, {plan.DroppedTriangles:N0} outside the area left out)");
                }
            }

            plan.Voxels = VoxelCount(area, s.Voxel);
            double footprint = (area.Max.X - area.Min.X) * (area.Max.Z - area.Min.Z);
            if (plan.Voxels <= voxelBudget && footprint <= MaxBoxFootprint) return plan;
            if (plan.Voxels <= voxelBudget)
            {
                var a = area.Max - area.Min;
                plan.UseMeshCollision = true;
                plan.Notes.Add($"the level covers {a.X:0} x {a.Z:0} m ({footprint:N0} m²); box collision is made for room-sized spaces (up to {MaxBoxFootprint:N0} m²) " +
                               "and would need thousands of boxes here, so triangle-mesh collision was written instead, like Home's own large scenes");
                return plan;
            }

            // Still too large to voxelise at this complexity. Coarser voxels do not help: a level this size
            // becomes tens of thousands of boxes. Home's own large levels use triangle-mesh collision instead.
            var size = area.Max - area.Min;
            plan.UseMeshCollision = true;
            plan.Notes.Add($"the level ({size.X:0} x {size.Y:0} x {size.Z:0} m) needs about {plan.Voxels / 1e6:N0} M voxels for box collision at this complexity " +
                           $"(limit {voxelBudget / 1e6:N0} M), so triangle-mesh collision was written instead, like Home's own large scenes");
            return plan;
        }

        /// <summary>Largest voxel grid the coarse reachability pass of mesh collision may use.</summary>
        public const long ReachVoxelBudget = 80_000_000;

        /// <summary>
        /// Mesh collision: keep only triangles an avatar can touch. The same reachability as box collision is
        /// worked out on a coarse grid (standable floors flooded from the spawn, or from the largest floor, with
        /// the generous FloodStep), and a triangle is kept when it passes through the band from just below those
        /// floors to Reach above them, widened by Margin (plus one voxel for the coarse grid). Skipped meshes are
        /// returned unchanged; the caller's material filter leaves them out.
        /// </summary>
        public static List<CollisionMesh> TrimToReach(IList<CollisionMesh> meshes, ConversionSettings s, List<string> notes)
        {
            var filter = new MeshFilter(s);
            var tris = new List<Tri>();
            foreach (var me in meshes)
            {
                if (filter.SkipReason(me) != null) continue;
                var P = me.Positions;
                foreach (var (a, b, c) in me.Triangles)
                    if (a >= 0 && b >= 0 && c >= 0 && a < P.Length && b < P.Length && c < P.Length)
                        tris.Add(new Tri { A = P[a], B = P[b], C = P[c], Mesh = me.Index });
            }
            if (tris.Count == 0 || s.Reach <= 0) return meshes.ToList();

            var lo = new Vec3(double.MaxValue, double.MaxValue, double.MaxValue); var hi = new Vec3(double.MinValue, double.MinValue, double.MinValue);
            foreach (var t in tris) foreach (var p in new[] { t.A, t.B, t.C }) for (int k = 0; k < 3; k++) { lo[k] = Math.Min(lo[k], p[k]); hi[k] = Math.Max(hi[k], p[k]); }
            double V = Math.Max(0.15, s.Voxel);
            while (VoxelCount(new Box(lo, hi), V) > ReachVoxelBudget) V *= 1.1;

            VoxelSpace vs; Grid3 band;
            try
            {
                vs = Voxelizer.Build(tris, V);
                int hc = Math.Max(1, (int)Math.Round(ConversionSettings.AvatarHeight / V));
                var floor = Reachability.Floors(vs.Occ, hc);
                var start = Reachability.StartCell(floor, vs, s.Spawn);
                var seen = Reachability.Flood(floor, start, Math.Max(1, (int)Math.Floor(s.FloodStep / V + 1e-6)));
                band = Morphology.Dilate6(Reachability.Band(seen, (int)Math.Ceiling(s.Reach / V), (int)Math.Ceiling(s.Margin / V)));
            }
            catch (InvalidOperationException ex)
            {
                notes?.Add("reachability trim skipped (" + ex.Message + "); all triangles kept");
                return meshes.ToList();
            }

            bool Touchable(Vec3 a, Vec3 b, Vec3 c)
            {
                Vec3 e1 = b - a, e2 = c - a;
                double L = Math.Max(e1.Length, Math.Max(e2.Length, (c - b).Length));
                int n = (int)Math.Ceiling(L / (V * 0.45)) + 1;
                for (int iu = 0; iu <= n; iu++)
                    for (int iw = 0; iu + iw <= n; iw++)
                    {
                        var p = a + e1 * ((double)iu / n) + e2 * ((double)iw / n);
                        var (i, j, k) = vs.Cell(p);
                        if (band.In(i, j, k) && band[i, j, k]) return true;
                    }
                return false;
            }

            int before = 0, after = 0;
            var result = new List<CollisionMesh>(meshes.Count);
            foreach (var me in meshes)
            {
                if (filter.SkipReason(me) != null) { result.Add(me); continue; }
                var P = me.Positions;
                var keep = new List<(int, int, int)>(me.Triangles.Count);
                foreach (var t in me.Triangles)
                {
                    if (t.a < 0 || t.b < 0 || t.c < 0 || t.a >= P.Length || t.b >= P.Length || t.c >= P.Length) continue;
                    before++;
                    if (Touchable(P[t.a], P[t.b], P[t.c])) { keep.Add(t); after++; }
                }
                result.Add(new CollisionMesh
                {
                    Index = me.Index, Positions = P, Triangles = keep, MaterialType = me.MaterialType,
                    Names = me.Names, ColourTexture = me.ColourTexture, Problem = me.Problem,
                });
            }
            notes?.Add($"reachability trim: kept {after:N0} of {before:N0} triangles within reach of the floors walkable from the {(s.Spawn.HasValue ? "spawn" : "largest floor")} " +
                       $"(up to {s.Reach:0.0} m above them, {s.Margin:0.0} m to the side; {V * 100:0} cm grid)");
            return result;
        }

        /// <summary>Every mesh with its triangles clipped to the box (Sutherland-Hodgman, re-triangulated as a fan).</summary>
        public static List<CollisionMesh> Clip(IList<CollisionMesh> meshes, Box box, out int clipped, out int dropped)
        {
            clipped = dropped = 0;
            var result = new List<CollisionMesh>(meshes.Count);
            foreach (var me in meshes)
            {
                if (me.Problem != null || me.Positions.Length == 0) { result.Add(me); continue; }
                var P = me.Positions;
                bool Inside(Vec3 p) => p.X >= box.Min.X && p.X <= box.Max.X && p.Y >= box.Min.Y && p.Y <= box.Max.Y && p.Z >= box.Min.Z && p.Z <= box.Max.Z;
                if (P.All(Inside)) { result.Add(me); continue; }

                var pos = new List<Vec3>(P.Length);
                var map = new Dictionary<int, int>();
                int Old(int i) { if (!map.TryGetValue(i, out int n)) { n = pos.Count; pos.Add(P[i]); map[i] = n; } return n; }
                var tris = new List<(int, int, int)>(me.Triangles.Count);
                foreach (var (a, b, c) in me.Triangles)
                {
                    if (a < 0 || b < 0 || c < 0 || a >= P.Length || b >= P.Length || c >= P.Length) continue;
                    if (Inside(P[a]) && Inside(P[b]) && Inside(P[c])) { tris.Add((Old(a), Old(b), Old(c))); continue; }
                    var poly = ClipPolygon(new List<Vec3> { P[a], P[b], P[c] }, box);
                    if (poly.Count < 3) { dropped++; continue; }
                    clipped++;
                    int first = pos.Count;
                    pos.AddRange(poly);
                    for (int k = 1; k + 1 < poly.Count; k++) tris.Add((first, first + k, first + k + 1));
                }
                result.Add(new CollisionMesh
                {
                    Index = me.Index, Positions = pos.ToArray(), Triangles = tris, MaterialType = me.MaterialType,
                    Names = me.Names, ColourTexture = me.ColourTexture, Problem = me.Problem,
                });
            }
            return result;
        }

        private static List<Vec3> ClipPolygon(List<Vec3> poly, Box box)
        {
            for (int axis = 0; axis < 3 && poly.Count > 0; axis++)
            {
                poly = ClipAgainst(poly, axis, box.Min[axis], true);
                if (poly.Count > 0) poly = ClipAgainst(poly, axis, box.Max[axis], false);
            }
            return poly;
        }

        private static List<Vec3> ClipAgainst(List<Vec3> poly, int axis, double limit, bool keepAbove)
        {
            var outp = new List<Vec3>(poly.Count + 2);
            bool In(Vec3 p) => keepAbove ? p[axis] >= limit : p[axis] <= limit;
            for (int i = 0; i < poly.Count; i++)
            {
                Vec3 cur = poly[i], prev = poly[(i + poly.Count - 1) % poly.Count];
                bool ci = In(cur), pi = In(prev);
                if (ci != pi)
                {
                    double t = (limit - prev[axis]) / (cur[axis] - prev[axis]);
                    var x = prev + (cur - prev) * t; x[axis] = limit;
                    outp.Add(x);
                }
                if (ci) outp.Add(cur);
            }
            return outp;
        }
    }
}

namespace Mdl2Hkx
{
    /// <summary>
    /// Collision-mesh simplification by vertex clustering. Vertices are merged per grid cell; each merged vertex is
    /// placed at the point that best fits the planes of the triangles around it (quadric error, regularised towards
    /// the cell's mean), so flat floors and walls stay where they are. Triangles that collapse are dropped and
    /// duplicates removed. The error is bounded by the cell size; features thinner than a cell collapse to a
    /// single surface, and rods thinner than a cell disappear.
    /// </summary>
    public static class MeshSimplifier
    {
        /// <summary>Cluster cell (metres) for each complexity 1..5; 0 = exact.</summary>
        public static readonly double[] CellForComplexity = { 0.25, 0.15, 0.10, 0.05, 0.0 };

        public static (Vec3[] Vertices, List<int[]> Triangles) Simplify(IList<Vec3> verts, IList<int[]> tris, double cell)
        {
            if (cell <= 0) return (verts.ToArray(), tris.Select(t => (int[])t.Clone()).ToList());
            var clusterOf = new int[verts.Count];
            var cells = new Dictionary<(long, long, long), int>();
            var sum = new List<Vec3>(); var count = new List<int>();
            for (int i = 0; i < verts.Count; i++)
            {
                var v = verts[i];
                var key = ((long)Math.Floor(v.X / cell), (long)Math.Floor(v.Y / cell), (long)Math.Floor(v.Z / cell));
                if (!cells.TryGetValue(key, out int c)) { c = sum.Count; cells[key] = c; sum.Add(new Vec3()); count.Add(0); }
                clusterOf[i] = c; sum[c] = sum[c] + v; count[c]++;
            }
            int n = sum.Count;
            // quadric per cluster: A (sym 3x3), b, from area-weighted planes of incident triangles
            var Q = new double[n, 9];
            foreach (var t in tris)
            {
                Vec3 a = verts[t[0]], b = verts[t[1]], cc = verts[t[2]];
                var nrm = Vec3.Cross(b - a, cc - a); double len = nrm.Length;
                if (len < 1e-12) continue;
                double w = len * 0.5; var u = nrm * (1 / len); double d = -(u.X * a.X + u.Y * a.Y + u.Z * a.Z);
                foreach (int vi in t)
                {
                    int c = clusterOf[vi];
                    Q[c, 0] += w * u.X * u.X; Q[c, 1] += w * u.X * u.Y; Q[c, 2] += w * u.X * u.Z;
                    Q[c, 3] += w * u.Y * u.Y; Q[c, 4] += w * u.Y * u.Z; Q[c, 5] += w * u.Z * u.Z;
                    Q[c, 6] += w * u.X * d; Q[c, 7] += w * u.Y * d; Q[c, 8] += w * u.Z * d;
                }
            }
            var pos = new Vec3[n];
            for (int c = 0; c < n; c++)
            {
                var mean = sum[c] * (1.0 / count[c]);
                double scale = Q[c, 0] + Q[c, 3] + Q[c, 5];
                double eps = 1e-3 * Math.Max(scale, 1e-12);
                // minimise x^T A x + 2 b^T x + eps |x - mean|^2  =>  (A + eps I) x = eps*mean - b
                double a00 = Q[c, 0] + eps, a01 = Q[c, 1], a02 = Q[c, 2], a11 = Q[c, 3] + eps, a12 = Q[c, 4], a22 = Q[c, 5] + eps;
                double r0 = eps * mean.X - Q[c, 6], r1 = eps * mean.Y - Q[c, 7], r2 = eps * mean.Z - Q[c, 8];
                double det = a00 * (a11 * a22 - a12 * a12) - a01 * (a01 * a22 - a12 * a02) + a02 * (a01 * a12 - a11 * a02);
                Vec3 x = mean;
                if (Math.Abs(det) > 1e-30 && scale > 0)
                {
                    x = new Vec3(
                        (r0 * (a11 * a22 - a12 * a12) - a01 * (r1 * a22 - a12 * r2) + a02 * (r1 * a12 - a11 * r2)) / det,
                        (a00 * (r1 * a22 - a12 * r2) - r0 * (a01 * a22 - a12 * a02) + a02 * (a01 * r2 - r1 * a02)) / det,
                        (a00 * (a11 * r2 - r1 * a12) - a01 * (a01 * r2 - r1 * a02) + r0 * (a01 * a12 - a11 * a02)) / det);
                    // stay near the cell: an ill-fitting solution falls back to the mean
                    if (!(double.IsFinite(x.X) && double.IsFinite(x.Y) && double.IsFinite(x.Z)) || (x - mean).Length > cell * 1.5) x = mean;
                }
                pos[c] = x;
            }
            var outTris = new List<int[]>(tris.Count / 2);
            var seen = new HashSet<(int, int, int)>();
            foreach (var t in tris)
            {
                int a = clusterOf[t[0]], b = clusterOf[t[1]], c = clusterOf[t[2]];
                if (a == b || b == c || a == c) continue;
                if (Vec3.Cross(pos[b] - pos[a], pos[c] - pos[a]).Length < 1e-8) continue;
                var k = a < b ? (b < c ? (a, b, c) : a < c ? (a, c, b) : (c, a, b)) : (a < c ? (b, a, c) : b < c ? (b, c, a) : (c, b, a));
                if (!seen.Add(k)) continue;   // the same surface twice (e.g. both sides of a thin panel)
                outTris.Add(t.Length > 3 ? new[] { a, b, c, t[3] } : new[] { a, b, c });   // a 4th value (owner tag) is carried through
            }
            // compact to the referenced clusters
            var remap = new int[n]; Array.Fill(remap, -1); var outV = new List<Vec3>();
            foreach (var t in outTris) for (int q = 0; q < 3; q++) { if (remap[t[q]] < 0) { remap[t[q]] = outV.Count; outV.Add(pos[t[q]]); } t[q] = remap[t[q]]; }
            return (outV.ToArray(), outTris);
        }
    }
}
