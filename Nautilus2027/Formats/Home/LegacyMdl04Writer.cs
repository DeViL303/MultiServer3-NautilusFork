#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Nautilus2027.Formats.Home
{
    /// <summary>
    /// Writer for the old "MR04" model resource (Hub::ModelResource of the older HDK, the type THE_HUB.MDL uses).
    /// Record layouts are from the designers' build debug info:
    ///   ModelResource 56 B, MeshInstResource 16 B, MeshResource 20 B, SubMeshResource 52 B,
    ///   MaterialResource 56 B, MaterialResource::Texture 24 B, GcStreamField 8 B; all pointers are FwOffset
    ///   (signed, relative to the pointer's own address), big-endian.
    /// Layout follows the shipped files: header, mesh instances, mesh resources, submeshes, materials; each mesh
    /// resource's m_data and the model's m_data hold a bounding sphere (centre, radius); then per submesh its indices,
    /// vertex fields and vertex data (16-byte aligned). Static geometry only: skinning, blend shapes and progressive
    /// meshes have their own records in this format and are refused rather than written half-way.
    /// </summary>
    public static class LegacyMdl04Writer
    {
        public static byte[] Write(HmModel m)
        {
            if (m.Meshes.Count == 0) throw new InvalidDataException("the model has no meshes");
            uint blendIdx = HmCore.HashName("IN.blendIndices"), blendW = HmCore.HashName("IN.blendWeights");
            if (m.Skeleton != 0 || m.Meshes.Any(me => me.HasDeformers || me.Shapes.Count > 0 || me.Fields.Any(f => f.Name == blendIdx || f.Name == blendW)))
                throw new NotSupportedException("The old (MR04) model type is written for static models only: this model is skinned (or has blend shapes / cloth), which the old type stores in separate skinning records that this converter doesn't write. Use an HM version (1.01 - 1.04) for it.");
            for (int i = 0; i < m.Meshes.Count; i++)
            {
                var me = m.Meshes[i];
                if (!(me.Material >= 0 && me.Material < m.Materials.Count)) throw new InvalidDataException($"mesh {i} has no valid material");
                if (me.VertexCount < 1 || me.VertexCount > 65536) throw new InvalidDataException($"mesh {i} has {me.VertexCount} vertices (1 to 65,536 allowed)");
                if (me.Vertices.Length != me.VertexCount * me.Stride) throw new InvalidDataException($"mesh {i} vertex size mismatch");
                if (me.Indices.Length < 3) throw new InvalidDataException($"mesh {i} has fewer than three indices");
                if (me.Prim != HmCore.PrimTriangles && me.Prim != HmCore.PrimStrip) throw new NotSupportedException($"mesh {i} uses primitive type {me.Prim}");
                if (HmCore.MeshAttribute(me, HmCore.HPosition) == null) throw new InvalidDataException($"mesh {i} has no IN.position");
            }

            // mesh instances: runs of consecutive meshes with the same name become one instance with several submeshes
            var groups = new List<(uint Name, int First, int Count)>();
            for (int i = 0; i < m.Meshes.Count; i++)
            {
                if (groups.Count > 0 && groups[^1].Name == m.Meshes[i].Name) groups[^1] = (groups[^1].Name, groups[^1].First, groups[^1].Count + 1);
                else groups.Add((m.Meshes[i].Name, i, 1));
            }

            var w = new List<byte>(1 << 20);
            void Pad(int a) { while (w.Count % a != 0) w.Add(0); }
            void Reserve(int n) { for (int i = 0; i < n; i++) w.Add(0); }
            void SetU32(int o, uint v) { w[o] = (byte)(v >> 24); w[o + 1] = (byte)(v >> 16); w[o + 2] = (byte)(v >> 8); w[o + 3] = (byte)v; }
            void SetU16(int o, ushort v) { w[o] = (byte)(v >> 8); w[o + 1] = (byte)v; }
            void SetF32(int o, float v) => SetU32(o, (uint)BitConverter.SingleToInt32Bits(v));
            void SetRel(int field, int target) => SetU32(field, target == 0 ? 0u : (uint)(target - field));
            void AddU32(uint v) { w.Add((byte)(v >> 24)); w.Add((byte)(v >> 16)); w.Add((byte)(v >> 8)); w.Add((byte)v); }
            void AddF32(float v) => AddU32((uint)BitConverter.SingleToInt32Bits(v));
            var strings = new Dictionary<string, int>();
            var stringRefs = new List<(int Field, string Text)>();

            // header (56 bytes, padded to 64 as in the shipped files)
            Reserve(64);
            SetU32(0, LegacyMdl04Reader.Signature);
            SetU32(4, 0);                       // m_skeletonKey: static
            SetU32(8, 0);                       // m_inverseBindMatrixCount
            SetU32(16, (uint)groups.Count);     // m_meshInstCount
            SetU32(24, 0);                      // m_subMeshInstanceCount
            SetU32(28, (uint)m.Meshes.Count);   // m_subMeshCount
            SetU32(36, (uint)m.Materials.Count);
            SetU32(44, 0);                      // m_staticInstanceCount

            int instTab = w.Count;
            Reserve(16 * groups.Count);
            int meshResTab = w.Count;
            Reserve(20 * groups.Count);
            int subTab = w.Count;
            Reserve(52 * m.Meshes.Count);
            Pad(16);
            int matTab = w.Count;
            Reserve(56 * m.Materials.Count);
            SetRel(20, instTab);
            SetRel(32, subTab);
            SetRel(40, matTab);
            // empty inverse-bind and static-instance arrays point at the material table, as in the shipped files
            SetRel(12, matTab);
            SetRel(48, matTab);

            for (int g = 0; g < groups.Count; g++)
            {
                int ib = instTab + 16 * g, mr = meshResTab + 20 * g;
                SetU32(ib, groups[g].Name);
                SetU32(ib + 4, 0);              // m_flags
                SetU32(ib + 8, 0xFFFFFFFF);     // m_transformIndex: none
                SetRel(ib + 12, mr);
                SetU32(mr, 0);                  // no blend targets
                SetU32(mr + 4, 0);
                SetU32(mr + 8, (uint)groups[g].Count);
                SetRel(mr + 12, subTab + 52 * groups[g].First);
            }

            // materials
            for (int i = 0; i < m.Materials.Count; i++)
            {
                var mt = m.Materials[i];
                int b = matTab + 56 * i;
                stringRefs.Add((b, mt.SourceFile ?? ""));
                SetU32(b + 4, mt.Type);
                SetU32(b + 8, mt.Instance);
                SetU32(b + 12, (uint)mt.Constants.Count);
                SetU32(b + 24, (uint)mt.Textures.Count);
                SetU32(b + 36, mt.Flags);
                SetU16(b + 40, mt.BlendSrc);
                SetU16(b + 42, mt.BlendDst);
                SetU32(b + 44, mt.AlphaFunc);
                SetF32(b + 48, mt.AlphaRef);
                SetU32(b + 52, 0);              // m_data: none
            }
            for (int i = 0; i < m.Materials.Count; i++)
            {
                var mt = m.Materials[i];
                int b = matTab + 56 * i;
                if (mt.Constants.Count > 0)
                {
                    Pad(4);
                    SetRel(b + 16, w.Count);
                    foreach (var c in mt.Constants) AddU32(c.Hash);
                    Pad(16);
                    SetRel(b + 20, w.Count);
                    foreach (var c in mt.Constants)
                        for (int k = 0; k < 4; k++) AddF32(c.Value != null && k < c.Value.Length ? c.Value[k] : 0f);
                }
                if (mt.Textures.Count > 0)
                {
                    Pad(4);
                    SetRel(b + 28, w.Count);
                    foreach (var t in mt.Textures) AddU32(t.Slot);
                    Pad(4);
                    SetRel(b + 32, w.Count);
                    foreach (var t in mt.Textures)
                    {
                        int tb = w.Count;
                        Reserve(24);
                        stringRefs.Add((tb, t.Filename ?? ""));
                        SetU32(tb + 4, t.WrapBits);
                        SetU32(tb + 8, t.BorderColour);
                        SetF32(tb + 12, t.LodMin);
                        SetF32(tb + 16, t.LodMax);
                        SetF32(tb + 20, t.LodBias);
                    }
                }
            }

            // bounding spheres: each mesh instance's, then the model's
            Pad(16);
            var positions = m.Meshes.Select(me => HmCore.MeshAttribute(me, HmCore.HPosition)).ToList();
            for (int g = 0; g < groups.Count; g++)
            {
                SetRel(meshResTab + 20 * g + 16, w.Count);
                var s = Sphere(Enumerable.Range(groups[g].First, groups[g].Count).SelectMany(i => positions[i]));
                foreach (var v in s) AddF32(v);
            }
            SetRel(52, w.Count);
            var ms = m.ModelBound != null && m.ModelBound.Length == 4 && m.ModelBound[3] > 0 ? m.ModelBound : Sphere(positions.SelectMany(p => p));
            foreach (var v in ms) AddF32(v);

            // strings
            foreach (var (field, text) in stringRefs)
            {
                if (!strings.TryGetValue(text, out int at))
                {
                    at = w.Count;
                    w.AddRange(Encoding.Latin1.GetBytes(text));
                    w.Add(0);
                    strings[text] = at;
                }
                SetRel(field, at);
            }

            // submeshes: indices, fields, vertices
            for (int i = 0; i < m.Meshes.Count; i++)
            {
                var me = m.Meshes[i];
                int b = subTab + 52 * i;
                SetU32(b, me.Prim);
                SetU32(b + 4, (uint)me.Indices.Length);
                SetU32(b + 12, (uint)me.VertexCount);
                SetU32(b + 16, (uint)me.Stride);
                SetU32(b + 24, (uint)me.Fields.Count);
                SetRel(b + 32, matTab + 56 * me.Material);
                // +36 blend shaping, +40 skinning, +44 progressive mesh, +48 m_data: none
                Pad(16);
                SetRel(b + 8, w.Count);
                foreach (var ix in me.Indices) { w.Add((byte)(ix >> 8)); w.Add((byte)ix); }
                Pad(16);
                SetRel(b + 28, w.Count);
                foreach (var f in me.Fields)
                {
                    AddU32(f.Name);
                    w.Add(f.Offset); w.Add(f.Type); w.Add(f.Count); w.Add(f.Normalised);
                }
                Pad(16);
                SetRel(b + 20, w.Count);
                w.AddRange(me.Vertices);
            }
            Pad(16);
            var bytes = w.ToArray();

            // read it back: the same geometry, fields and materials must come out
            var errs = Compare(m, bytes);
            if (errs.Count > 0) throw new InvalidDataException("the written MR04 model failed its check: " + string.Join("; ", errs.Take(5)));
            return bytes;
        }

        /// <summary>Structural check of an MR04 file (it reads, its tables and spheres are sane).</summary>
        public static List<string> Verify(byte[] bytes)
        {
            var errs = new List<string>();
            try
            {
                var m = LegacyMdl04Reader.Read(bytes, out _);
                if (bytes.Length % 16 != 0) errs.Add("file size not a multiple of 16");
                if (m.Meshes.Count == 0) errs.Add("no submeshes");
            }
            catch (Exception e) { errs.Add("parse error: " + e.Message); }
            return errs;
        }

        private static List<string> Compare(HmModel src, byte[] bytes)
        {
            var errs = Verify(bytes);
            if (errs.Count > 0) return errs;
            var back = LegacyMdl04Reader.Read(bytes, out _);
            if (back.Meshes.Count != src.Meshes.Count) { errs.Add($"submesh count {back.Meshes.Count} != {src.Meshes.Count}"); return errs; }
            if (back.Materials.Count != src.Materials.Count) errs.Add("material count changed");
            for (int i = 0; i < src.Meshes.Count; i++)
            {
                HmMesh a = src.Meshes[i], b = back.Meshes[i];
                if (a.Name != 0 && a.Name != b.Name) errs.Add($"submesh {i} name changed");
                if (a.Prim != b.Prim || a.Material != b.Material) errs.Add($"submesh {i} primitive / material changed");
                if (!a.Indices.SequenceEqual(b.Indices)) errs.Add($"submesh {i} indices changed");
                if (a.Stride != b.Stride || a.VertexCount != b.VertexCount || !a.Vertices.AsSpan().SequenceEqual(b.Vertices)) errs.Add($"submesh {i} vertices changed");
                if (a.Fields.Count != b.Fields.Count || a.Fields.Zip(b.Fields).Any(p => p.First.Name != p.Second.Name || p.First.Offset != p.Second.Offset || p.First.Type != p.Second.Type || p.First.Count != p.Second.Count || p.First.Normalised != p.Second.Normalised))
                    errs.Add($"submesh {i} vertex fields changed");
            }
            for (int i = 0; i < Math.Min(src.Materials.Count, back.Materials.Count); i++)
            {
                HmMaterial a = src.Materials[i], b = back.Materials[i];
                if ((a.SourceFile ?? "") != b.SourceFile || a.Type != b.Type || a.Instance != b.Instance || a.Flags != b.Flags || a.BlendSrc != b.BlendSrc || a.BlendDst != b.BlendDst || a.AlphaFunc != b.AlphaFunc || a.AlphaRef != b.AlphaRef)
                    errs.Add($"material {i} changed");
                if (a.Textures.Count != b.Textures.Count || a.Textures.Zip(b.Textures).Any(p => p.First.Slot != p.Second.Slot || (p.First.Filename ?? "") != p.Second.Filename || p.First.WrapBits != p.Second.WrapBits))
                    errs.Add($"material {i} textures changed");
                if (a.Constants.Count != b.Constants.Count) errs.Add($"material {i} constants changed");
            }
            return errs;
        }

        /// <summary>Centre of the bounding box and the distance to the farthest point (as the shipped files store).</summary>
        private static float[] Sphere(IEnumerable<double[]> pts)
        {
            var list = pts.ToList();
            if (list.Count == 0) return new float[4];
            double[] lo = { double.MaxValue, double.MaxValue, double.MaxValue }, hi = { double.MinValue, double.MinValue, double.MinValue };
            foreach (var p in list) for (int a = 0; a < 3; a++) { lo[a] = Math.Min(lo[a], p[a]); hi[a] = Math.Max(hi[a], p[a]); }
            double cx = (lo[0] + hi[0]) / 2, cy = (lo[1] + hi[1]) / 2, cz = (lo[2] + hi[2]) / 2, r = 0;
            foreach (var p in list) r = Math.Max(r, Math.Sqrt((p[0] - cx) * (p[0] - cx) + (p[1] - cy) * (p[1] - cy) + (p[2] - cz) * (p[2] - cz)));
            return new[] { (float)cx, (float)cy, (float)cz, (float)(r * 1.0001 + 1e-4) };
        }
    }
}
