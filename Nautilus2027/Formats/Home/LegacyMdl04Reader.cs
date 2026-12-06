#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Buffers.Binary;

namespace Nautilus2027.Formats.Home
{
    /// <summary>
    /// Reader for the pre-HM PlayStation Home model resource used by the older HDK.
    /// The resource is big-endian and uses signed, field-relative FwOffset pointers.
    /// Geometry and materials are projected onto the common HmModel representation so
    /// the existing preview and GLB / FBX / OBJ exporters can be reused.
    /// </summary>
    public static class LegacyMdl04Reader
    {
        public const uint Signature = 0x4D523034; // "MR04"
        private const int ModelResourceSize = 56;
        private const int MeshInstResourceSize = 16;
        private const int MeshResourceSize = 20;
        private const int SubMeshResourceSize = 52;
        private const int MaterialResourceSize = 56;
        private const int TextureResourceSize = 24;

        public static bool LooksLike(byte[] bytes) => bytes != null && bytes.Length >= 4 && U32(bytes, 0) == Signature;

        /// <summary>Read an MR04 model. Non-geometry runtime data is reported in notes rather than silently implied to be converted.</summary>
        public static HmModel Read(byte[] data, out List<string> notes)
        {
            if (!LooksLike(data))
                throw new InvalidDataException("not a legacy MR04 model resource");

            notes = new List<string>();
            try
            {
                return ReadCore(data, notes);
            }
            catch (IndexOutOfRangeException)
            {
                throw new InvalidDataException("the legacy model is truncated (a table or string points past the end of the file)");
            }
            catch (ArgumentOutOfRangeException)
            {
                throw new InvalidDataException("the legacy model is truncated (a table or string points past the end of the file)");
            }
        }

        private static HmModel ReadCore(byte[] d, List<string> notes)
        {
            void Require(int offset, long length, string what)
            {
                if (offset < 0 || length < 0 || (long)offset + length > d.Length)
                    throw new InvalidDataException($"{what} points outside the model file (0x{offset:X})");
            }

            int Relative(int fieldOffset)
            {
                Require(fieldOffset, 4, "relative pointer");
                int relative = S32(d, fieldOffset);
                if (relative == 0) return 0;
                long target = (long)fieldOffset + relative;
                if (target < 0 || target >= d.Length)
                    throw new InvalidDataException($"relative pointer at 0x{fieldOffset:X} points outside the model file");
                return (int)target;
            }

            int Count(int offset, int maximum, string what)
            {
                uint value = U32(d, offset);
                if (value > maximum)
                    throw new InvalidDataException($"{what} count {value:N0} is not plausible");
                return (int)value;
            }

            int RequiredArray(int pointerField, int count, int stride, string what)
            {
                int ptr = Relative(pointerField);
                if (count == 0) return ptr;
                if (ptr == 0) throw new InvalidDataException($"{what} table is null but its count is {count}");
                Require(ptr, (long)count * stride, what);
                return ptr;
            }

            string CString(int pointerField)
            {
                int ptr = Relative(pointerField);
                if (ptr == 0) return "";
                int end = ptr;
                int limit = Math.Min(d.Length, ptr + 65536);
                while (end < limit && d[end] != 0) end++;
                if (end == limit && (end == d.Length || d[end - 1] != 0))
                    throw new InvalidDataException($"string at 0x{ptr:X} is unterminated or too long");
                return Encoding.Latin1.GetString(d, ptr, end - ptr);
            }

            Require(0, ModelResourceSize, "MR04 header");
            int meshInstCount = Count(16, 100000, "mesh instance");
            int meshInstTable = RequiredArray(20, meshInstCount, MeshInstResourceSize, "mesh instance");
            int subMeshCount = Count(28, 100000, "submesh");
            int subMeshTable = RequiredArray(32, subMeshCount, SubMeshResourceSize, "submesh");
            int materialCount = Count(36, 100000, "material");
            int materialTable = RequiredArray(40, materialCount, MaterialResourceSize, "material");
            int inverseBindCount = Count(8, 100000, "inverse-bind matrix");
            int staticInstanceCount = Count(44, 100000, "static instance");
            int inverseBindTable = RequiredArray(12, inverseBindCount, 64, "inverse-bind matrix");
            int staticInstanceTable = RequiredArray(48, staticInstanceCount, 64, "static instance");
            _ = Relative(52); // opaque runtime data block

            var model = new HmModel { Version = 0x0103, Skeleton = U32(d, 4), Word8 = 0 };
            if (inverseBindCount > 0)
                notes.Add($"legacy file contains {inverseBindCount} inverse-bind matrix/matrices; the legacy skinning data is not reconstructed by this static-mesh reader");
            if (staticInstanceCount > 0)
                notes.Add($"legacy file contains {staticInstanceCount} static transform instance(s); scene-instance transforms are not applied by this reader");
            if (model.Skeleton != 0)
                notes.Add($"legacy model references skeleton 0x{model.Skeleton:X8}; the old skinning/animation binding is not reconstructed by this reader");

            // Resolve mesh-instance names to their submesh records. The root submesh table is
            // the authoritative flat array used below; MeshResource only supplies grouping.
            var meshNames = new Dictionary<int, uint>();
            var blendTargetSubmeshes = new HashSet<int>();
            int groupedSubmeshCount = 0;
            bool hasBlendTargets = false;
            for (int i = 0; i < meshInstCount; i++)
            {
                int ib = meshInstTable + i * MeshInstResourceSize;
                uint nameHash = U32(d, ib);
                int transformIndex = S32(d, ib + 8);
                if (transformIndex >= 0)
                    notes.Add($"mesh instance {i} uses transform index {transformIndex}; its transform is not applied by this reader");
                int meshResource = Relative(ib + 12);
                if (meshResource == 0) continue;
                Require(meshResource, MeshResourceSize, "mesh resource");
                int blendTargetCount = Count(meshResource, 100000, "blend target");
                int blendTargetTable = Relative(meshResource + 4);
                if (blendTargetCount > 0)
                {
                    hasBlendTargets = true;
                    if (blendTargetTable == 0) throw new InvalidDataException($"mesh instance {i} has blend targets but no blend-target table");
                }
                _ = Relative(meshResource + 16); // opaque mesh-resource runtime payload
                int childCount = Count(meshResource + 8, 100000, "mesh resource submesh");
                int childTable = RequiredArray(meshResource + 12, childCount, SubMeshResourceSize, "mesh resource submesh");
                groupedSubmeshCount += childCount;
                for (int j = 0; j < childCount; j++)
                {
                    int childOffset = childTable + j * SubMeshResourceSize;
                    if (!meshNames.ContainsKey(childOffset)) meshNames[childOffset] = nameHash;
                    if (blendTargetCount > 0) blendTargetSubmeshes.Add(childOffset);
                }
            }
            if (groupedSubmeshCount != subMeshCount)
                notes.Add($"mesh-instance groups reference {groupedSubmeshCount} submesh entries while the root table contains {subMeshCount}; the root table was used for geometry");
            if (hasBlendTargets)
                notes.Add("legacy model contains blend targets; morph/deformation data is not reconstructed by this reader");

            // Material resources use a compact 56-byte legacy record. The fields shared with
            // HM are copied exactly; the newer HM-only reserved words remain zero.
            for (int i = 0; i < materialCount; i++)
            {
                int b = materialTable + i * MaterialResourceSize;
                var mt = new HmMaterial
                {
                    SourceFile = CString(b),
                    Type = U32(d, b + 4),
                    Instance = U32(d, b + 8),
                    Flags = U32(d, b + 36),
                    BlendSrc = U16(d, b + 40),
                    BlendDst = U16(d, b + 42),
                    AlphaFunc = U32(d, b + 44),
                    AlphaRef = F32(d, b + 48),
                    Reserved = new byte[16],
                };
                int constantCount = Count(b + 12, 10000, $"material {i} constant");
                int constantNames = RequiredArray(b + 16, constantCount, 4, $"material {i} constant names");
                int constantValues = RequiredArray(b + 20, constantCount, 16, $"material {i} constant values");
                for (int k = 0; k < constantCount; k++)
                {
                    int v = constantValues + k * 16;
                    mt.Constants.Add((U32(d, constantNames + k * 4), new[] { F32(d, v), F32(d, v + 4), F32(d, v + 8), F32(d, v + 12) }));
                }
                int textureCount = Count(b + 24, 256, $"material {i} texture");
                int textureSlots = RequiredArray(b + 28, textureCount, 4, $"material {i} texture slots");
                int textureTable = RequiredArray(b + 32, textureCount, TextureResourceSize, $"material {i} textures");
                for (int k = 0; k < textureCount; k++)
                {
                    int t = textureTable + k * TextureResourceSize;
                    mt.Textures.Add(new HmTexture
                    {
                        Slot = U32(d, textureSlots + k * 4),
                        Filename = CString(t),
                        WrapBits = U32(d, t + 4),
                        BorderColour = U32(d, t + 8),
                        LodMin = F32(d, t + 12),
                        LodMax = F32(d, t + 16),
                        LodBias = F32(d, t + 20),
                    });
                }
                // The old m_data pointer is an HDK runtime payload, not the HM Extra record.
                _ = Relative(b + 52);
                model.Materials.Add(mt);
            }

            for (int i = 0; i < subMeshCount; i++)
            {
                int b = subMeshTable + i * SubMeshResourceSize;
                int indexCount = Count(b + 4, 20000000, $"submesh {i} index");
                if (indexCount < 3) throw new InvalidDataException($"submesh {i} has fewer than three indices");
                int indexTable = RequiredArray(b + 8, indexCount, 2, $"submesh {i} indices");
                int vertexCount = Count(b + 12, 5000000, $"submesh {i} vertex");
                int stride = Count(b + 16, 4096, $"submesh {i} vertex stride");
                if (vertexCount == 0 || stride == 0)
                    throw new InvalidDataException($"submesh {i} has no vertex data");
                int vertexTable = RequiredArray(b + 20, checked(vertexCount), stride, $"submesh {i} vertex data");
                int fieldCount = Count(b + 24, 256, $"submesh {i} vertex field");
                int fieldTable = RequiredArray(b + 28, fieldCount, 8, $"submesh {i} vertex fields");
                int materialPointer = Relative(b + 32);
                _ = Relative(b + 48); // opaque legacy submesh runtime payload
                int materialIndex = -1;
                if (materialPointer != 0)
                {
                    long delta = (long)materialPointer - materialTable;
                    if (materialCount == 0 || delta < 0 || delta % MaterialResourceSize != 0 || delta / MaterialResourceSize >= materialCount)
                        throw new InvalidDataException($"submesh {i} material pointer does not reference the model material table");
                    materialIndex = (int)(delta / MaterialResourceSize);
                }

                bool hasDeformers = blendTargetSubmeshes.Contains(b);
                foreach (int field in new[] { 36, 40, 44 })
                    if (Relative(b + field) != 0) hasDeformers = true;
                if (hasDeformers)
                    notes.Add($"submesh {i} has skinning/blend-shaping/progressive-mesh data; only its base vertex stream is previewed/exported");

                var mesh = new HmMesh
                {
                    Name = meshNames.TryGetValue(b, out uint meshName) && meshName != 0 ? meshName : HmCore.HashName("legacy_mesh_" + i),
                    Prim = U32(d, b),
                    Indices = new ushort[indexCount],
                    VertexCount = vertexCount,
                    Stride = stride,
                    Vertices = d.AsSpan(vertexTable, checked(vertexCount * stride)).ToArray(),
                    Material = materialIndex,
                    HasDeformers = hasDeformers,
                };
                for (int k = 0; k < indexCount; k++)
                {
                    ushort index = U16(d, indexTable + k * 2);
                    if (index >= vertexCount)
                        throw new InvalidDataException($"submesh {i} index {k} refers to vertex {index}, but the mesh has {vertexCount} vertices");
                    mesh.Indices[k] = index;
                }
                for (int k = 0; k < fieldCount; k++)
                {
                    int f = fieldTable + k * 8;
                    var field = new HmField { Name = U32(d, f), Offset = d[f + 4], Type = d[f + 5], Count = d[f + 6], Normalised = d[f + 7] };
                    int elementSize = field.Type switch
                    {
                        HmCore.StShortNorm => 2,
                        HmCore.StFloat => 4,
                        HmCore.StHalf => 2,
                        HmCore.StUByteNorm => 1,
                        HmCore.StShort => 2,
                        HmCore.StPacked => 4,
                        HmCore.StUByte => 1,
                        _ => 0,
                    };
                    if (elementSize == 0 || field.Count == 0 || (int)field.Offset + elementSize * field.Count > stride)
                        throw new InvalidDataException($"submesh {i} contains an invalid vertex field descriptor (field {k})");
                    mesh.Fields.Add(field);
                }
                if (HmCore.MeshAttribute(mesh, HmCore.HPosition) == null)
                    throw new InvalidDataException($"submesh {i} has no supported IN.position attribute");
                if (mesh.Prim != HmCore.PrimTriangles && mesh.Prim != HmCore.PrimStrip)
                    throw new NotSupportedException($"submesh {i} uses legacy primitive type {mesh.Prim}; this preview/export path currently supports triangle lists and strips");
                model.Meshes.Add(mesh);
            }

            if (model.Meshes.Count == 0)
                throw new InvalidDataException("the legacy model contains no submeshes");
            if (model.Materials.Count == 0)
            {
                model.Materials.Add(HmCore.NewMaterial());
                foreach (var mesh in model.Meshes) mesh.Material = 0;
                notes.Add("the legacy model has no material table; a default material was supplied for export");
            }
            else
            {
                bool assignedFallback = false;
                foreach (var mesh in model.Meshes)
                    if (mesh.Material < 0)
                    {
                        mesh.Material = 0;
                        assignedFallback = true;
                    }
                if (assignedFallback)
                    notes.Add("one or more submeshes have no material reference; material 0 was assigned for export");
            }

            if (model.Meshes.Any(m => m.HasDeformers) && notes.All(n => !n.Contains("skinning/blend-shaping/progressive-mesh", StringComparison.Ordinal)))
                notes.Add("legacy deformation data is not reconstructed by this reader");
            return model;
        }

        private static uint U32(byte[] d, int o) => BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(o, 4));
        private static int S32(byte[] d, int o) => BinaryPrimitives.ReadInt32BigEndian(d.AsSpan(o, 4));
        private static ushort U16(byte[] d, int o) => BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(o, 2));
        private static float F32(byte[] d, int o) => BitConverter.Int32BitsToSingle(S32(d, o));
    }
}
