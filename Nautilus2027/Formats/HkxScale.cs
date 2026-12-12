#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Nautilus2027.Formats
{
    /// <summary>
    /// Uniform scaling of a Havok collision packfile about the world origin, in place: every length in the rigid
    /// bodies and their shapes is multiplied by the factor and nothing else changes (object graph, names, materials,
    /// filters, MOPP bytecode). MOPP code needs no rebuild: its quantisation origin is scaled and its scale divided, so
    /// the same bytecode describes the scaled triangles exactly.
    ///
    /// Member offsets: Havok 5.0.0-r1 from the Home Developer Package ELF registry, Havok 3.3.0-b2 from the reflection
    /// in the shipped 3.3 files. A shape class this doesn't know stops the scaling rather than being left unscaled.
    /// </summary>
    internal static class HkxScale
    {
        private sealed class Packfile
        {
            public byte[] D;
            public int Version, DataAbs;
            public Dictionary<int, int> Local = new Dictionary<int, int>();
            public Dictionary<int, (int Sec, int Off)> Global = new Dictionary<int, (int, int)>();
            public List<(int Off, string Class)> Objects = new List<(int, string)>();
            public int DataIndex;
        }

        private static uint U32(byte[] d, int o) => (uint)(d[o] << 24 | d[o + 1] << 16 | d[o + 2] << 8 | d[o + 3]);

        private static Packfile Parse(byte[] bytes)
        {
            var p = new Packfile { D = bytes };
            if (U32(bytes, 0) != 0x57E0E057 || U32(bytes, 4) != 0x10C0C010) throw new InvalidDataException("not a Havok packfile");
            p.Version = (int)U32(bytes, 0x0C);
            if (bytes[0x10] != 4 || bytes[0x11] != 0) throw new NotSupportedException("only big-endian 32-bit Havok packfiles (PS3 Home) can be scaled");
            int n = (int)U32(bytes, 0x14);
            int cnAbs = -1, cnLen = 0;
            for (int i = 0; i < n; i++)
            {
                int h = 0x40 + 0x30 * i;
                string tag = Encoding.ASCII.GetString(bytes, h, 20).Split('\0')[0];
                int abs = (int)U32(bytes, h + 0x14);
                if (tag == "__classnames__") { cnAbs = abs; cnLen = (int)U32(bytes, h + 0x18); }
                if (tag == "__data__")
                {
                    p.DataIndex = i;
                    p.DataAbs = abs;
                    int loc = (int)U32(bytes, h + 0x18), glob = (int)U32(bytes, h + 0x1C), virt = (int)U32(bytes, h + 0x20), imp = (int)U32(bytes, h + 0x28);
                    for (int o = abs + loc; o + 8 <= abs + glob; o += 8) if (U32(bytes, o) != 0xFFFFFFFF) p.Local[(int)U32(bytes, o)] = (int)U32(bytes, o + 4);
                    for (int o = abs + glob; o + 12 <= abs + virt; o += 12) if (U32(bytes, o) != 0xFFFFFFFF) p.Global[(int)U32(bytes, o)] = ((int)U32(bytes, o + 4), (int)U32(bytes, o + 8));
                    for (int o = abs + virt; o + 12 <= abs + imp; o += 12) if (U32(bytes, o) != 0xFFFFFFFF) p.Objects.Add(((int)U32(bytes, o), U32(bytes, o + 8).ToString()));
                }
            }
            if (cnAbs < 0 || p.DataAbs <= 0) throw new InvalidDataException("the packfile has no class names or data section");
            var names = new Dictionary<int, string>();
            for (int q = cnAbs; q < cnAbs + cnLen && bytes[q] != 0xFF;)
            {
                if (p.Version >= 5) q += 5;   // 4-byte signature + 0x09 before each name
                int e = Array.IndexOf(bytes, (byte)0, q);
                if (e < 0) break;
                names[q - cnAbs] = Encoding.ASCII.GetString(bytes, q, e - q);
                q = e + 1;
            }
            p.Objects = p.Objects.Select(o => (o.Off, names.TryGetValue(int.Parse(o.Class), out var c) ? c : "?")).ToList();
            return p;
        }

        public static byte[] Scale(byte[] source, double s, List<string> notes)
        {
            var bytes = (byte[])source.Clone();
            var p = Parse(bytes);
            bool v5 = p.Version >= 5;
            int A = p.DataAbs;
            void Mul(int off, int count = 1) { for (int k = 0; k < count; k++) { int o = A + off + 4 * k; float v = BitConverter.Int32BitsToSingle((int)U32(bytes, o)); Put(bytes, o, (float)(v * s)); } }
            void Div(int off) { int o = A + off; float v = BitConverter.Int32BitsToSingle((int)U32(bytes, o)); Put(bytes, o, (float)(v / s)); }
            float Get(int off) => BitConverter.Int32BitsToSingle((int)U32(bytes, A + off));
            (int Ptr, int Count) Arr(int field)
            {
                int count = (int)U32(bytes, A + field + 4);
                if (count == 0) return (0, 0);
                if (!p.Local.TryGetValue(field, out int ptr)) throw new InvalidDataException($"array at 0x{field:X} has no data pointer");
                return (ptr, count);
            }
            var counts = new Dictionary<string, int>();
            var unknown = new SortedSet<string>();
            foreach (var (o, cls) in p.Objects)
            {
                counts[cls] = counts.TryGetValue(cls, out int c0) ? c0 + 1 : 1;
                if (v5)
                {
                    switch (cls)
                    {
                        case "hkpRigidBody":
                            if (Get(o + 88) > 0 && Get(o + 88) < 1e30f) Mul(o + 88);             // allowedPenetrationDepth (FLT_MAX = default)
                            Mul(o + 272, 3);                                                     // motion state transform translation
                            Mul(o + 288, 3); Mul(o + 304, 3); Mul(o + 352, 3);                   // swept centre of mass 0 / 1, local centre of mass
                            Mul(o + 384);                                                        // object radius
                            Mul(o + 448, 3); Mul(o + 464, 3);                                    // deactivation reference positions
                            break;
                        case "hkpConvexVerticesShape":
                        {
                            Mul(o + 16); Mul(o + 32, 3); Mul(o + 48, 3);
                            var (vp, vn) = Arr(o + 64);
                            for (int i = 0; i < vn; i++) Mul(vp + 48 * i, 12);
                            var (pp, pn) = Arr(o + 80);
                            for (int i = 0; i < pn; i++) Mul(pp + 16 * i + 12);
                            break;
                        }
                        case "hkpBoxShape": Mul(o + 16); Mul(o + 32, 3); break;
                        case "hkpSphereShape": Mul(o + 16); break;
                        case "hkpCapsuleShape": Mul(o + 16); Mul(o + 32, 3); Mul(o + 48, 3); break;
                        case "hkpTriangleShape": Mul(o + 16); Mul(o + 32, 3); Mul(o + 48, 3); Mul(o + 64, 3); Mul(o + 80, 3); break;
                        case "hkpConvexTranslateShape": Mul(o + 16); Mul(o + 32, 3); break;
                        case "hkpConvexTransformShape": Mul(o + 16); Mul(o + 80, 3); break;
                        case "hkpListShape": Mul(o + 48, 3); Mul(o + 64, 3); break;
                        case "hkpMoppBvTreeShape": Mul(o + 32, 3); Div(o + 44); break;          // codeInfoCopy
                        case "hkpMoppCode": Mul(o + 16, 3); Div(o + 28); break;               // info.offset: origin xyz, quantisation scale w
                        case "hkpSimpleMeshShape":
                        {
                            var (vp, vn) = Arr(o + 24);
                            for (int i = 0; i < vn; i++) Mul(vp + 16 * i, 3);
                            Mul(o + 60);
                            break;
                        }
                        default:
                            if (cls.StartsWith("hkp", StringComparison.Ordinal) && cls.EndsWith("Shape", StringComparison.Ordinal)) unknown.Add(cls);
                            if (cls == "hkpWorldCinfo" || cls.Contains("Constraint") || cls.Contains("Phantom")) unknown.Add(cls);
                            break;
                    }
                }
                else
                {
                    switch (cls)
                    {
                        case "hkRigidBody":
                            if (Get(o + 60) > 0 && Get(o + 60) < 1e30f) Mul(o + 60);
                            break;
                        case "hkFixedRigidMotion":
                        case "hkKeyframedRigidMotion":
                            Mul(o + 64, 3); Mul(o + 80, 3); Mul(o + 96, 3); Mul(o + 144, 3); Mul(o + 176);
                            break;
                        case "hkConvexVerticesShape":
                        {
                            Mul(o + 12); Mul(o + 16, 3); Mul(o + 32, 3);
                            var (vp, vn) = Arr(o + 48);
                            for (int i = 0; i < vn; i++) Mul(vp + 48 * i, 12);
                            var (pp, pn) = Arr(o + 64);
                            for (int i = 0; i < pn; i++) Mul(pp + 16 * i + 12);
                            break;
                        }
                        case "hkMoppBvTreeShape": break;
                        case "hkMoppCode": Mul(o + 16, 3); Div(o + 28); break;
                        case "hkSimpleMeshShape":
                        {
                            var (vp, vn) = Arr(o + 16);
                            for (int i = 0; i < vn; i++) Mul(vp + 16 * i, 3);
                            Mul(o + 52);
                            break;
                        }
                        default:
                            if (cls.StartsWith("hk", StringComparison.Ordinal) && !cls.StartsWith("hkx", StringComparison.Ordinal) && cls.EndsWith("Shape", StringComparison.Ordinal)) unknown.Add(cls);
                            if (cls.Contains("Constraint") || cls.Contains("Phantom")) unknown.Add(cls);
                            break;
                    }
                }
            }
            if (unknown.Count > 0)
                throw new NotSupportedException("This collision uses " + string.Join(", ", unknown) + ", which the scaler doesn't know the lengths of; it was not scaled. Use 100% for this file.");
            string Count(string cls) => counts.TryGetValue(cls, out int c) ? c.ToString() : "0";
            notes?.Add(v5
                ? $"scaled to {s * 100:0.##}% about the world origin in place: {Count("hkpRigidBody")} rigid body(ies) (positions, centres of mass, radii) and their shapes; MOPP origins and scales adjusted, so the MOPP code itself is unchanged; names, materials and filters untouched"
                : $"scaled to {s * 100:0.##}% about the world origin in place: {Count("hkRigidBody")} rigid body(ies) and their motions and shapes; MOPP origins and scales adjusted, so the MOPP code itself is unchanged");
            if (counts.Keys.Any(k => k.StartsWith("hkx", StringComparison.Ordinal) && k != "hkxScene" && k != "hkxEnvironment"))
                notes?.Add("the file's Scene Data (a Maya scene copy that Home doesn't use for collision) was left as it was");
            return bytes;
        }

        private static void Put(byte[] b, int o, float v)
        {
            int bits = BitConverter.SingleToInt32Bits(v);
            b[o] = (byte)(bits >> 24); b[o + 1] = (byte)(bits >> 16); b[o + 2] = (byte)(bits >> 8); b[o + 3] = (byte)bits;
        }
    }
}
