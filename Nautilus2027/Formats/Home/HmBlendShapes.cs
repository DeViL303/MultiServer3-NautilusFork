#nullable disable
using System;
using System.Collections.Generic;
using System.IO;

// MDL blend shapes ("blend targets"), from Hub::HomSubMeshDef in the 1.82.09 developer build and the avatar head models:
//   mesh record +40  number of shapes
//   mesh record +44  -> { name hash, shape number } sorted by hash
//   mesh record +48  -> count, stride, field hash (IN.position), 5 x 0, then per shape { vertices, scale (float), -> data }
//   shape data       { u16 vertex, s16 dx, dy, dz } : offset = d / 32767 * scale
// Names used by avatars: the head's heritage and lip shapes, and "fatshape" / "thinshape" on the body and its clothing.
namespace Nautilus2027.Formats.Home
{
    public sealed class HmBlendShape
    {
        public uint Name;
        public int[] Vertices;
        public float[] Offsets;     // xyz per listed vertex
    }

    public static class HmBlendShapes
    {
        /// <summary>The blend shapes of one mesh of an HM model (empty if it has none).</summary>
        public static List<HmBlendShape> Read(byte[] d, int mesh)
        {
            int S(int o) => HmCoreBE.S32(d, o);
            int Rel(int o)
            {
                int v = S(o);
                if (v == 0) return 0;
                long t = (long)o + v;
                if (t < 0 || t >= d.Length) throw new InvalidDataException("a blend shape offset points outside the model");
                return (int)t;
            }
            var list = new List<HmBlendShape>();
            try
            {
                int b = Rel(16) + 76 * mesh, count = S(b + 40);
                int names = Rel(b + 44), data = Rel(b + 48);
                if (count <= 0 || count > 4096 || names == 0 || data == 0) return list;
                if (S(data) != count || HmCoreBE.U32(d, data + 8) != HmCore.HPosition) return list;
                int verts = S(b + 16);
                for (int i = 0; i < count; i++)
                {
                    int n = S(names + 8 * i + 4);
                    if (n < 0 || n >= count) continue;
                    int e = data + 32 + 12 * n, size = S(e), at = Rel(e + 8);
                    float scale = HmCoreBE.F32(d, e + 4) / 32767f;
                    if (size < 0 || size > verts) throw new InvalidDataException("a blend shape lists more vertices than the mesh has");
                    var s = new HmBlendShape { Name = HmCoreBE.U32(d, names + 8 * i), Vertices = new int[size], Offsets = new float[size * 3] };
                    for (int k = 0; k < size; k++)
                    {
                        int o = at + 8 * k, v = HmCoreBE.U16(d, o);
                        s.Vertices[k] = v < verts ? v : 0;
                        for (int c = 0; c < 3; c++) s.Offsets[3 * k + c] = v < verts ? HmCoreBE.S16(d, o + 2 + 2 * c) * scale : 0;
                    }
                    list.Add(s);
                }
                return list;
            }
            catch (ArgumentOutOfRangeException) { throw new InvalidDataException("the model's blend shapes are cut short"); }
        }
    }
}
