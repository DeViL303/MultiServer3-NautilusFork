#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Nautilus2027.Formats
{
    /// <summary>
    /// Native Havok 3.3.0-b2 collision writer for triangle meshes: each body becomes a static hkRigidBody with an
    /// hkMoppBvTreeShape over an hkSimpleMeshShape, the way the shipped 3.3 collision (THE_HUB.HKX) stores it.
    ///
    /// The class descriptors, the root container / hkPhysicsData / hkPhysicsSystem objects and one prototype body
    /// group come from LEGACY33_MOPP_TEMPLATE.HKX (a copy of THE_HUB.HKX cut down to one body, Physics Data only).
    /// Every output body is that group with its own name, vertices, triangles and MOPP code, and an identity fixed
    /// motion (vertices are written in world space). The MOPP code comes from the same compiler as the 5.0 writer:
    /// the 3.3 files use the same bytecode and the same 8-bit top-level quantisation (offset.w = 254 * 65536 / extent).
    /// </summary>
    internal static class HkxLegacy33MeshWriter
    {
        private const uint Sentinel = 0xFFFFFFFF;
        private const uint ArrayFlags = 0xC0000000;
        private const byte PadByte = 0x7F;   // what the shipped 3.3 files pad with

        internal sealed class MeshBody
        {
            public string Name;
            public List<Mdl2Hkx.Vec3> Vertices;
            public List<int[]> Triangles;
        }

        private sealed class Sec
        {
            public string Tag;
            public int Header, Abs, Local, Global, Virtual, Imports;
        }

        private static byte[] _template;
        private static byte[] Template
        {
            get
            {
                if (_template != null) return _template;
                using var s = typeof(Mdl2Hkx.HkxLegacy33Writer).Assembly.GetManifestResourceStream("Mdl2Hkx.LEGACY33_MOPP_TEMPLATE.HKX")
                    ?? throw new InvalidOperationException("The legacy Havok 3.3 MOPP template resource is missing.");
                using var m = new MemoryStream();
                s.CopyTo(m);
                return _template = m.ToArray();
            }
        }

        public static byte[] Build(IList<MeshBody> bodies)
        {
            if (bodies == null || bodies.Count == 0) throw new InvalidDataException("No collision bodies to write.");
            byte[] t = Template;
            static uint U32(byte[] b, int o) => (uint)(b[o] << 24 | b[o + 1] << 16 | b[o + 2] << 8 | b[o + 3]);
            if (U32(t, 0) != 0x57E0E057 || U32(t, 0x0C) != 3) throw new InvalidDataException("The 3.3 MOPP template is not a Havok 3 packfile.");
            var secs = new List<Sec>();
            for (int i = 0; i < (int)U32(t, 0x14); i++)
            {
                int h = 0x40 + 0x30 * i;
                secs.Add(new Sec
                {
                    Tag = Encoding.ASCII.GetString(t, h, 20).Split('\0')[0], Header = h, Abs = (int)U32(t, h + 0x14),
                    Local = (int)U32(t, h + 0x18), Global = (int)U32(t, h + 0x1C), Virtual = (int)U32(t, h + 0x20), Imports = (int)U32(t, h + 0x28)
                });
            }
            if (!secs.Select(s => s.Tag).SequenceEqual(new[] { "__classnames__", "__classindex__", "__dataindex__", "__data__", "__types__" }))
                throw new InvalidDataException("The 3.3 MOPP template does not have the expected sections.");
            Sec cn = secs[0], di = secs[2], ds = secs[3];
            int A = ds.Abs;

            var classNames = new Dictionary<uint, string>();
            for (int p = cn.Abs; p < cn.Abs + cn.Local && t[p] != 0xFF;)
            {
                int e = Array.IndexOf(t, (byte)0, p);
                classNames[(uint)(p - cn.Abs)] = Encoding.ASCII.GetString(t, p, e - p);
                p = e + 1;
            }
            var locals = new List<(uint S, uint T)>();
            for (int o = A + ds.Local; o + 8 <= A + ds.Global; o += 8) if (U32(t, o) != Sentinel) locals.Add((U32(t, o), U32(t, o + 4)));
            var globals = new List<(uint S, uint Sec, uint T)>();
            for (int o = A + ds.Global; o + 12 <= A + ds.Virtual; o += 12) if (U32(t, o) != Sentinel) globals.Add((U32(t, o), U32(t, o + 4), U32(t, o + 8)));
            var virtuals = new List<(uint S, uint Sec, uint T)>();
            for (int o = A + ds.Virtual; o + 12 <= A + ds.Imports; o += 12) if (U32(t, o) != Sentinel) virtuals.Add((U32(t, o), U32(t, o + 4), U32(t, o + 8)));
            var dataIndex = new List<(uint Sec, uint Off, uint Cls)>();
            for (int o = di.Abs; o + 12 <= di.Abs + di.Local; o += 12)
            {
                uint s = U32(t, o);
                if (s == Sentinel && U32(t, o + 4) == Sentinel) break;
                dataIndex.Add((s, U32(t, o + 4), U32(t, o + 8)));
            }

            int Obj(string cls) => (int)virtuals.Single(v => classNames[v.T] == cls).S;
            int system = Obj("hkPhysicsSystem"), body = Obj("hkRigidBody"), mopp = Obj("hkMoppBvTreeShape"),
                mesh = Obj("hkSimpleMeshShape"), code = Obj("hkMoppCode"), motion = Obj("hkFixedRigidMotion");
            uint VClass(int o) => virtuals.Single(v => v.S == o).T;
            uint DClass(int o) => dataIndex.Single(e => e.Sec == 3 && e.Off == o).Cls;
            uint LocalT(int src) => locals.Single(l => l.S == src).T;
            string CStr(int o) => Encoding.ASCII.GetString(t, A + o, Array.IndexOf(t, (byte)0, A + o) - (A + o));
            if (!(system < body && body < mopp && mopp < mesh && mesh < code && code < motion))
                throw new InvalidDataException("The 3.3 MOPP template objects are not in the expected order.");

            // ---- data section: the template up to the physics system, then the system and the bodies
            var d = new List<byte>(t.Skip(A).Take(system));
            var L = locals.Where(l => l.S < system).ToList();
            var G = globals.Where(g => g.S < system).ToList();
            var V = virtuals.Where(v => v.S < system).ToList();
            var newIndex = new List<(uint Sec, uint Off, uint Cls)>();
            void Pad() { while (d.Count % 16 != 0) d.Add(PadByte); }
            void Put(int o, uint v) { d[o] = (byte)(v >> 24); d[o + 1] = (byte)(v >> 16); d[o + 2] = (byte)(v >> 8); d[o + 3] = (byte)v; }
            void PutF(int o, float v) => Put(o, (uint)BitConverter.SingleToInt32Bits(v));
            void AddU32(uint v) { d.Add((byte)(v >> 24)); d.Add((byte)(v >> 16)); d.Add((byte)(v >> 8)); d.Add((byte)v); }
            void AddF(float v) => AddU32((uint)BitConverter.SingleToInt32Bits(v));
            int Copy(int from, int len) { Pad(); int at = d.Count; d.AddRange(t.Skip(A + from).Take(len)); return at; }

            Pad();
            if (d.Count != system) throw new InvalidDataException("The 3.3 MOPP template's physics system is not 16-byte aligned.");
            string systemName = CStr((int)LocalT(system + 56));
            int sysOff = Copy(system, 64);
            Put(sysOff + 12, (uint)bodies.Count);
            Put(sysOff + 16, ArrayFlags | (uint)bodies.Count);
            Pad();
            int arrOff = d.Count;
            for (int i = 0; i < bodies.Count; i++) AddU32(0);
            Pad();
            int sysNameOff = d.Count;
            d.AddRange(Encoding.ASCII.GetBytes(systemName)); d.Add(0);
            L.Add(((uint)sysOff + 8, (uint)arrOff));
            L.Add(((uint)sysOff + 56, (uint)sysNameOff));
            V.Add(((uint)sysOff, 0, VClass(system)));
            newIndex.Add((3, (uint)sysOff, DClass(system)));
            if (locals.Any(l => l.S >= system && l.S < system + 64 && l.S != system + 8 && l.S != system + 56) ||
                globals.Any(g => g.S >= system && g.S < system + 64))
                throw new InvalidDataException("The 3.3 MOPP template's physics system has pointers this writer doesn't handle.");

            int bodyNameField = body + 16, bodyShapeField = body + 28, bodyMotionField = body + 88;
            if (locals.Count(l => l.S >= body && l.S < mopp) != 1 || LocalT(bodyNameField) < body ||
                globals.Count(g => g.S >= body && g.S < mopp) != 2 ||
                globals.Single(g => g.S == bodyShapeField).T != mopp || globals.Single(g => g.S == bodyMotionField).T != motion)
                throw new InvalidDataException("The 3.3 MOPP template's rigid body has pointers this writer doesn't handle.");

            var used = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < bodies.Count; i++)
            {
                var b = bodies[i];
                if (b.Vertices == null || b.Vertices.Count < 3 || b.Triangles == null || b.Triangles.Count == 0)
                    throw new InvalidDataException($"collision body '{b.Name}' has no triangles");
                var mc = HkxMoppCompiler.Compile(b.Vertices.Select(v => new HkxJsonVector3(v.X, v.Y, v.Z)).ToList(), b.Triangles);

                // rigid body + its name
                int bo = Copy(body, 208);
                string name = Sanitize(string.IsNullOrWhiteSpace(b.Name) ? "Collision" : b.Name);
                string unique = name; for (int k = 2; !used.Add(unique); k++) unique = name + "_" + k;
                int nameOff = d.Count;
                d.AddRange(Encoding.ASCII.GetBytes(unique)); d.Add(0);
                // MOPP shape
                int mo = Copy(mopp, mesh - mopp);
                // simple mesh: vertices (VECTOR4), triangles (3 x INT32), no material indices
                int me = Copy(mesh, 56);
                Pad();
                int vo = d.Count;
                foreach (var v in b.Vertices) { AddF((float)v.X); AddF((float)v.Y); AddF((float)v.Z); AddF(0); }
                int to = d.Count;
                foreach (var tri in b.Triangles) { AddU32((uint)tri[0]); AddU32((uint)tri[1]); AddU32((uint)tri[2]); }
                Put(me + 20, (uint)b.Vertices.Count); Put(me + 24, ArrayFlags | (uint)b.Vertices.Count);
                Put(me + 32, (uint)b.Triangles.Count); Put(me + 36, ArrayFlags | (uint)b.Triangles.Count);
                Put(me + 16, 0); Put(me + 28, 0); Put(me + 40, 0); Put(me + 44, 0); Put(me + 48, ArrayFlags);
                // MOPP code
                int co = Copy(code, 48);
                for (int k = 0; k < 4; k++) PutF(co + 16 + 4 * k, (float)mc.HeaderValues[k]);
                Pad();
                int cdo = d.Count;
                d.AddRange(mc.Code);
                Put(co + 32, 0); Put(co + 36, (uint)mc.Code.Length); Put(co + 40, ArrayFlags | (uint)mc.Code.Length);
                // fixed motion at the origin (vertices are in world space)
                int mt = Copy(motion, 256);
                for (int k = 64; k < 112; k++) d[mt + k] = 0;
                PutF(mt + 76, 1f);
                for (int k = 144; k < 160; k++) d[mt + k] = 0;
                double radius = b.Vertices.Max(v => Math.Sqrt(v.X * v.X + v.Y * v.Y + v.Z * v.Z));
                PutF(mt + 176, (float)radius);

                L.Add(((uint)bo + 16, (uint)nameOff));
                L.Add(((uint)me + 16, (uint)vo));
                L.Add(((uint)me + 28, (uint)to));
                L.Add(((uint)co + 32, (uint)cdo));
                G.Add(((uint)bo + 28, 3, (uint)mo));
                G.Add(((uint)bo + 88, 3, (uint)mt));
                G.Add(((uint)mo + 12, 3, (uint)me));
                G.Add(((uint)mo + 16, 3, (uint)co));
                G.Add(((uint)arrOff + 4 * (uint)i, 3, (uint)bo));
                foreach (var (o, src) in new[] { (bo, body), (mo, mopp), (me, mesh), (co, code), (mt, motion) })
                {
                    V.Add(((uint)o, 0, VClass(src)));
                    newIndex.Add((3, (uint)o, DClass(src)));
                }
            }
            Pad();

            // fixup tables
            var dataSec = new List<byte>(d);
            int lo = dataSec.Count;
            foreach (var (s, tt) in L.OrderBy(x => x.S)) { AddTo(dataSec, s); AddTo(dataSec, tt); }
            while (dataSec.Count % 16 != 0) dataSec.Add(0xFF);
            int go = dataSec.Count;
            foreach (var (s, sec, tt) in G.OrderBy(x => x.S)) { AddTo(dataSec, s); AddTo(dataSec, sec); AddTo(dataSec, tt); }
            while (dataSec.Count % 16 != 0) dataSec.Add(0xFF);   // sentinel padding, as in the shipped files
            int vo2 = dataSec.Count;
            foreach (var (s, sec, tt) in V.OrderBy(x => x.S)) { AddTo(dataSec, s); AddTo(dataSec, sec); AddTo(dataSec, tt); }
            while (dataSec.Count % 16 != 0) dataSec.Add(0xFF);
            int imp = dataSec.Count;

            // data index: the template's entries, the old system / body entries replaced by the new ones
            var idx = new List<byte>();
            bool placed = false;
            foreach (var e in dataIndex)
            {
                if (e.Sec == 3 && e.Off >= system)
                {
                    if (!placed) { foreach (var n in newIndex) { AddTo(idx, n.Sec); AddTo(idx, n.Off); AddTo(idx, n.Cls); } placed = true; }
                    continue;
                }
                AddTo(idx, e.Sec); AddTo(idx, e.Off); AddTo(idx, e.Cls);
            }
            while (idx.Count % 16 != 0) idx.Add(0xFF);

            // file
            var f = new List<byte>(t.Take(secs[0].Abs));
            for (int i = 0; i < secs.Count; i++)
            {
                IEnumerable<byte> blob = i == 2 ? idx : i == 3 ? dataSec : t.Skip(secs[i].Abs).Take(secs[i].Imports);
                while (f.Count % 16 != 0) f.Add(0xFF);
                int abs = f.Count;
                f.AddRange(blob);
                SetTo(f, secs[i].Header + 0x14, (uint)abs);
                if (i == 2) foreach (int k in new[] { 0x18, 0x1C, 0x20, 0x24, 0x28 }) SetTo(f, secs[i].Header + k, (uint)idx.Count);
                if (i == 3)
                {
                    SetTo(f, secs[i].Header + 0x18, (uint)lo); SetTo(f, secs[i].Header + 0x1C, (uint)go); SetTo(f, secs[i].Header + 0x20, (uint)vo2);
                    SetTo(f, secs[i].Header + 0x24, Sentinel); SetTo(f, secs[i].Header + 0x28, (uint)imp); SetTo(f, secs[i].Header + 0x2C, Sentinel);
                }
            }
            while (f.Count % 16 != 0) f.Add(0xFF);
            return f.ToArray();
        }

        private static void AddTo(List<byte> b, uint v) { b.Add((byte)(v >> 24)); b.Add((byte)(v >> 16)); b.Add((byte)(v >> 8)); b.Add((byte)v); }
        private static void SetTo(List<byte> b, int o, uint v) { b[o] = (byte)(v >> 24); b[o + 1] = (byte)(v >> 16); b[o + 2] = (byte)(v >> 8); b[o + 3] = (byte)v; }

        private static string Sanitize(string s)
        {
            var sb = new StringBuilder();
            foreach (char c in s) sb.Append(c >= 0x20 && c < 0x7F ? c : '_');
            return sb.Length > 120 ? sb.ToString(0, 120) : sb.ToString();
        }

        /// <summary>World-space triangle meshes for the 3.3 writer from decoded Home 5 bodies (convex and primitive
        /// shapes as their closed surfaces). Zero-area triangles are left out; meshes over the MOPP limit are split.</summary>
        public static List<MeshBody> FromBodies(IList<Mdl2Hkx.HkxBody> bodies, List<string> notes)
        {
            var list = new List<MeshBody>();
            int converted = 0, dropped = 0;
            foreach (var b in bodies)
            {
                var tris = b.SurfaceTriangles();
                if (!string.Equals(b.Kind, "mesh", StringComparison.OrdinalIgnoreCase)) converted++;
                var keep = new List<int[]>();
                foreach (var (x, y, z) in tris)
                {
                    if (x == y || y == z || x == z || x < 0 || y < 0 || z < 0 || x >= b.Verts.Length || y >= b.Verts.Length || z >= b.Verts.Length) { dropped++; continue; }
                    var e1 = b.Verts[y] - b.Verts[x]; var e2 = b.Verts[z] - b.Verts[x];
                    if (Mdl2Hkx.Vec3.Cross(e1, e2).Length <= 1e-12) { dropped++; continue; }
                    keep.Add(new[] { x, y, z });
                }
                if (keep.Count == 0) continue;
                const int maxTris = 60000;
                for (int start = 0, part = 0; start < keep.Count; start += maxTris, part++)
                {
                    var chunk = keep.Skip(start).Take(maxTris).ToList();
                    // compact the vertex list to the ones this piece uses
                    var map = new Dictionary<int, int>();
                    var verts = new List<Mdl2Hkx.Vec3>();
                    var outTris = new List<int[]>();
                    foreach (var tri in chunk)
                    {
                        var nt = new int[3];
                        for (int k = 0; k < 3; k++)
                        {
                            if (!map.TryGetValue(tri[k], out int ni)) { ni = verts.Count; map[tri[k]] = ni; verts.Add(b.Verts[tri[k]]); }
                            nt[k] = ni;
                        }
                        outTris.Add(nt);
                    }
                    list.Add(new MeshBody { Name = keep.Count > maxTris ? $"{b.Name}_{part + 1}" : b.Name, Vertices = verts, Triangles = outTris });
                }
            }
            if (converted > 0) notes?.Add($"{converted} convex / primitive body(ies) written as closed triangle meshes (the 3.3 output uses MOPP mesh bodies only, as THE_HUB.HKX does)");
            if (dropped > 0) notes?.Add($"left out {dropped:N0} zero-area triangle(s): they have no collision surface");
            return list;
        }
    }
}
