// Havok 5 packfile (PS3, big-endian) writer and reader for PlayStation Home collision.
// Format: docs/01_HKX_FORMAT.md. The writer reuses the fixed header / containers of a one-body template HKX
// (template/HKX_TEMPLATE.HKX, exported by the HDK) and appends one rigid body + convex box shape per box.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Mdl2Hkx
{
    public static class HkxWriter
    {
        // offsets inside the template (see docs/01 and template/HKX_TEMPLATE_annotated_dump.txt)
        const int DataStart = 0x6D0;          // absolute file offset of __data__
        const int PrefixSize = 0x500;         // containers we copy unchanged
        const int BodyTpl = 0x500, BodySize = 0x200;
        const int ShapeTpl = 0x720, ShapeSize = 0x60;
        const int TplLocalTable = 0x830, TplLocalEnd = 0x960;
        const int ClsRigidBody = 0xB1, ClsConvexVerticesShape = 0x24C;
        const uint ArrayFlags = 0xC0000000;

        static readonly (int, int)[] PrefixGlobal = { (0x18, 0xB0), (0x28, 0x3A0), (0x38, 0x450), (0x470, 0x480) };
        static readonly (int, int)[] PrefixVirtual = { (0x0, 0x155), (0xB0, 0x5F1), (0x3A0, 0x42C), (0x450, 0x319), (0x480, 0x351) };

        /// <summary>Write boxes (world space, metres, Y up) as a Home collision HKX. Returns the file size.</summary>
        public static int Write(string path, IList<Box> boxes, byte[] template, string namePrefix = "box")
        {
            var bytes = Build(boxes, template, namePrefix); File.WriteAllBytes(path, bytes); return bytes.Length;
        }

        public static byte[] Build(IList<Box> boxes, byte[] T, string namePrefix = "box")
        {
            if (T.Length < DataStart + TplLocalEnd) throw new InvalidDataException("template HKX too small");
            var D = new byte[TplLocalEnd]; Buffer.BlockCopy(T, DataStart, D, 0, D.Length);   // template __data__ incl. its tables
            var data = new List<byte>(PrefixSize + boxes.Count * 1024);
            for (int i = 0; i < PrefixSize; i++) data.Add(D[i]);
            var loc = new List<(int src, int dst)>(); var glo = new List<(int src, int dst)>(); var vir = new List<(int obj, int cls)>();
            // keep the template's local fixups that belong to the prefix, except the rigid-body array pointer (0x488)
            for (int o = TplLocalTable; o + 8 <= TplLocalEnd; o += 8)
            {
                int s = (int)BE.U32(D, o), t = (int)BE.U32(D, o + 4);
                if ((uint)s != 0xFFFFFFFF && s < PrefixSize && s != 0x488) loc.Add((s, t));
            }
            glo.AddRange(PrefixGlobal); vir.AddRange(PrefixVirtual);

            int n = boxes.Count, arr = data.Count;
            loc.Add((0x488, arr)); for (int i = 0; i < 4 * n; i++) data.Add(0); BE.Pad(data);
            BE.PutU32(data, 0x48C, (uint)n); BE.PutU32(data, 0x490, ArrayFlags | (uint)n);   // physics system: rigid body count
            for (int i = 0x4D0; i < 0x4E0; i++) data[i] = 0;                                   // template's old 1-entry array

            for (int i = 0; i < n; i++)
            {
                var bx = boxes[i]; var c = bx.Center; var he = bx.HalfExtents;
                // 8 corners, order x outer, y, z inner (same as the Python writer), relative to the centre
                var lv = new Vec3[8]; int q = 0;
                foreach (var x in new[] { bx.Min.X, bx.Max.X }) foreach (var y in new[] { bx.Min.Y, bx.Max.Y }) foreach (var z in new[] { bx.Min.Z, bx.Max.Z })
                    lv[q++] = new Vec3(x, y, z) - c;

                int body = data.Count;
                for (int k = 0; k < BodySize; k++) data.Add(D[BodyTpl + k]);
                foreach (int o in new[] { 0x110, 0x120, 0x130 })
                { BE.PutF32(data, body + o, (float)c.X); BE.PutF32(data, body + o + 4, (float)c.Y); BE.PutF32(data, body + o + 8, (float)c.Z); }
                BE.PutF32(data, body + 0x180, (float)he.Length);                                  // object radius

                int name = data.Count;
                string nm = namePrefix.Length > 10 ? namePrefix[..10] : namePrefix;
                data.AddRange(Encoding.ASCII.GetBytes($"Collision|{nm}_{i:00000}")); data.Add(0); BE.Pad(data);

                int shp = data.Count;
                for (int k = 0; k < ShapeSize; k++) data.Add(D[ShapeTpl + k]);
                // planes: outward normals, n.p + d = 0, sorted like numpy.unique of the rounded qhull equations
                double r5(double v) => Math.Round(v, 5);
                var planes = new (double, double, double, double)[] {
                    (-1, 0, 0, r5(-he.X)), (0, -1, 0, r5(-he.Y)), (0, 0, -1, r5(-he.Z)),
                    (0, 0, 1, r5(-he.Z)), (0, 1, 0, r5(-he.Y)), (1, 0, 0, r5(-he.X)) };
                int nb = (lv.Length + 3) / 4;
                BE.PutF32(data, shp + 0x20, (float)he.X); BE.PutF32(data, shp + 0x24, (float)he.Y); BE.PutF32(data, shp + 0x28, (float)he.Z); BE.PutF32(data, shp + 0x2C, 0);
                for (int k = 0; k < 4; k++) BE.PutF32(data, shp + 0x30 + 4 * k, 0);
                BE.PutU32(data, shp + 0x44, (uint)nb); BE.PutU32(data, shp + 0x48, ArrayFlags | (uint)nb); BE.PutU32(data, shp + 0x4C, (uint)lv.Length);
                BE.PutU32(data, shp + 0x54, (uint)planes.Length); BE.PutU32(data, shp + 0x58, ArrayFlags | (uint)planes.Length);

                int vo = data.Count;                                                              // FourVectors: x0..x3 y0..y3 z0..z3
                for (int b = 0; b < nb; b++)
                    for (int a = 0; a < 3; a++)
                        for (int k = 0; k < 4; k++) { int vi = Math.Min(b * 4 + k, lv.Length - 1); BE.AddF32(data, (float)lv[vi][a]); }
                int po = data.Count;
                foreach (var p in planes) { BE.AddF32(data, (float)p.Item1); BE.AddF32(data, (float)p.Item2); BE.AddF32(data, (float)p.Item3); BE.AddF32(data, (float)p.Item4); }
                BE.Pad(data);

                loc.Add((body + 0x70, name)); loc.Add((shp + 0x40, vo)); loc.Add((shp + 0x50, po));
                glo.Add((arr + 4 * i, body)); glo.Add((body + 0x10, shp));
                vir.Add((body, ClsRigidBody)); vir.Add((shp, ClsConvexVerticesShape));
            }

            var lt = new List<byte>(); foreach (var (s, t) in loc) { BE.AddU32(lt, (uint)s); BE.AddU32(lt, (uint)t); } PadFF(lt);
            var gt = new List<byte>(); foreach (var (s, t) in glo) { BE.AddU32(gt, (uint)s); BE.AddU32(gt, 1); BE.AddU32(gt, (uint)t); } PadFF(gt);
            var vt = new List<byte>(); foreach (var (o, c) in vir) { BE.AddU32(vt, (uint)o); BE.AddU32(vt, 0); BE.AddU32(vt, (uint)c); } PadFF(vt);
            int o1 = data.Count, o2 = o1 + lt.Count, o3 = o2 + gt.Count, o4 = o3 + vt.Count;

            var outp = new byte[DataStart + o4]; Buffer.BlockCopy(T, 0, outp, 0, DataStart);
            int h = 0x70 + 20; foreach (var v in new[] { DataStart, o1, o2, o3, o4, o4, o4 }) { BE.PutU32(outp, h, (uint)v); h += 4; }
            h = 0xA0 + 20; foreach (var v in new[] { DataStart + o4, 0, 0, 0, 0, 0, 0 }) { BE.PutU32(outp, h, (uint)v); h += 4; }
            data.CopyTo(outp, DataStart); lt.CopyTo(outp, DataStart + o1); gt.CopyTo(outp, DataStart + o2); vt.CopyTo(outp, DataStart + o3);
            return outp;
        }

        /// <summary>
        /// Write already-decoded convex hulls as a Home 5.0.0-r1 packfile. Vertices and
        /// planes are shape-local; body translation is emitted separately. This path is
        /// intentionally separate from the model voxel/box writer so imported hulls retain
        /// their original vertices and plane equations.
        /// </summary>
        public static byte[] BuildConvexHulls(IList<HkxConvexHull> hulls, byte[] template)
        {
            if (hulls == null) throw new ArgumentNullException(nameof(hulls));
            if (hulls.Count == 0) throw new InvalidDataException("At least one convex hull is required.");
            if (hulls.Count > 4096) throw new InvalidDataException("A single Home HKX export cannot contain more than 4,096 convex hull bodies.");
            if (template == null || template.Length < DataStart + TplLocalEnd)
                throw new InvalidDataException("template HKX too small");

            foreach (var hull in hulls) ValidateConvexHull(hull);

            var D = new byte[TplLocalEnd];
            Buffer.BlockCopy(template, DataStart, D, 0, D.Length);
            var data = new List<byte>(PrefixSize + hulls.Count * 2048);
            for (int i = 0; i < PrefixSize; i++) data.Add(D[i]);
            var loc = new List<(int src, int dst)>();
            var glo = new List<(int src, int dst)>();
            var vir = new List<(int obj, int cls)>();

            for (int o = TplLocalTable; o + 8 <= TplLocalEnd; o += 8)
            {
                int source = unchecked((int)BE.U32(D, o));
                int target = unchecked((int)BE.U32(D, o + 4));
                if (source != -1 && source >= 0 && source < PrefixSize && source != 0x488)
                    loc.Add((source, target));
            }
            glo.AddRange(PrefixGlobal);
            vir.AddRange(PrefixVirtual);

            int count = hulls.Count;
            int arrayOffset = data.Count;
            loc.Add((0x488, arrayOffset));
            for (int i = 0; i < checked(4 * count); i++) data.Add(0);
            BE.Pad(data);
            BE.PutU32(data, 0x48C, (uint)count);
            BE.PutU32(data, 0x490, ArrayFlags | (uint)count);
            for (int i = 0x4D0; i < 0x4E0; i++) data[i] = 0;

            for (int i = 0; i < count; i++)
            {
                var hull = hulls[i];
                var translation = hull.BodyTranslation;
                int body = data.Count;
                for (int k = 0; k < BodySize; k++) data.Add(D[BodyTpl + k]);
                foreach (int offset in new[] { 0x110, 0x120, 0x130 })
                {
                    BE.PutF32(data, body + offset, (float)translation.X);
                    BE.PutF32(data, body + offset + 4, (float)translation.Y);
                    BE.PutF32(data, body + offset + 8, (float)translation.Z);
                }
                BE.PutF32(data, body + 0x180, (float)hull.AabbHalfExtents.Length);

                int name = data.Count;
                string safeName = new string((hull.Name ?? "legacy").Where(c =>
                    (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') ||
                    (c >= '0' && c <= '9') || c == '_' || c == '-').Take(10).ToArray());
                if (safeName.Length == 0) safeName = "legacy";
                data.AddRange(Encoding.ASCII.GetBytes($"Collision|{safeName}_{i:00000}"));
                data.Add(0);
                BE.Pad(data);

                int shape = data.Count;
                for (int k = 0; k < ShapeSize; k++) data.Add(D[ShapeTpl + k]);
                int vertexBlocks = (hull.Vertices.Length + 3) / 4;
                BE.PutF32(data, shape + 0x20, (float)hull.AabbHalfExtents.X);
                BE.PutF32(data, shape + 0x24, (float)hull.AabbHalfExtents.Y);
                BE.PutF32(data, shape + 0x28, (float)hull.AabbHalfExtents.Z);
                // hkConvexVerticesShape stores its convex radius in aabbHalfExtents.w.
                // This is distinct from the xyz AABB extents and is used when importing
                // legacy hkSimpleMeshShape.radius into the Home 5 convex approximation.
                BE.PutF32(data, shape + 0x2C, (float)hull.ConvexRadius);
                BE.PutF32(data, shape + 0x30, (float)hull.AabbCenter.X);
                BE.PutF32(data, shape + 0x34, (float)hull.AabbCenter.Y);
                BE.PutF32(data, shape + 0x38, (float)hull.AabbCenter.Z);
                BE.PutF32(data, shape + 0x3C, 0);
                BE.PutU32(data, shape + 0x44, (uint)vertexBlocks);
                BE.PutU32(data, shape + 0x48, ArrayFlags | (uint)vertexBlocks);
                BE.PutU32(data, shape + 0x4C, (uint)hull.Vertices.Length);
                BE.PutU32(data, shape + 0x54, (uint)hull.Planes.Length);
                BE.PutU32(data, shape + 0x58, ArrayFlags | (uint)hull.Planes.Length);

                int vertexOffset = data.Count;
                // hkFourTransposedPoints: four x values, four y values, then four z values.
                for (int block = 0; block < vertexBlocks; block++)
                    for (int axis = 0; axis < 3; axis++)
                        for (int lane = 0; lane < 4; lane++)
                        {
                            int vertexIndex = Math.Min(block * 4 + lane, hull.Vertices.Length - 1);
                            BE.AddF32(data, (float)hull.Vertices[vertexIndex][axis]);
                        }

                int planeOffset = data.Count;
                foreach (var plane in hull.Planes)
                {
                    BE.AddF32(data, (float)plane.Normal.X);
                    BE.AddF32(data, (float)plane.Normal.Y);
                    BE.AddF32(data, (float)plane.Normal.Z);
                    BE.AddF32(data, (float)plane.Distance);
                }
                BE.Pad(data);

                loc.Add((body + 0x70, name));
                loc.Add((shape + 0x40, vertexOffset));
                loc.Add((shape + 0x50, planeOffset));
                glo.Add((arrayOffset + 4 * i, body));
                glo.Add((body + 0x10, shape));
                vir.Add((body, ClsRigidBody));
                vir.Add((shape, ClsConvexVerticesShape));
            }

            var localTable = new List<byte>();
            foreach (var (source, target) in loc)
            {
                BE.AddU32(localTable, (uint)source);
                BE.AddU32(localTable, (uint)target);
            }
            PadFF(localTable);
            var globalTable = new List<byte>();
            foreach (var (source, target) in glo)
            {
                BE.AddU32(globalTable, (uint)source);
                BE.AddU32(globalTable, 1);
                BE.AddU32(globalTable, (uint)target);
            }
            PadFF(globalTable);
            var virtualTable = new List<byte>();
            foreach (var (objectOffset, classOffset) in vir)
            {
                BE.AddU32(virtualTable, (uint)objectOffset);
                BE.AddU32(virtualTable, 0);
                BE.AddU32(virtualTable, (uint)classOffset);
            }
            PadFF(virtualTable);

            int localTableOffset = data.Count;
            int globalTableOffset = localTableOffset + localTable.Count;
            int virtualTableOffset = globalTableOffset + globalTable.Count;
            int tablesEndOffset = virtualTableOffset + virtualTable.Count;
            var output = new byte[DataStart + tablesEndOffset];
            Buffer.BlockCopy(template, 0, output, 0, DataStart);
            int headerOffset = 0x70 + 20;
            foreach (var value in new[] { DataStart, localTableOffset, globalTableOffset,
                virtualTableOffset, tablesEndOffset, tablesEndOffset, tablesEndOffset })
            {
                BE.PutU32(output, headerOffset, (uint)value);
                headerOffset += 4;
            }
            headerOffset = 0xA0 + 20;
            foreach (var value in new[] { DataStart + tablesEndOffset, 0, 0, 0, 0, 0, 0 })
            {
                BE.PutU32(output, headerOffset, (uint)value);
                headerOffset += 4;
            }
            data.CopyTo(output, DataStart);
            localTable.CopyTo(output, DataStart + localTableOffset);
            globalTable.CopyTo(output, DataStart + globalTableOffset);
            virtualTable.CopyTo(output, DataStart + virtualTableOffset);
            return output;
        }

        /// <summary>
        /// Write native Home 5.0 hkpMoppBvTreeShape -> hkpSimpleMeshShape collision bodies.
        /// The root/body container is taken from the established Home writer template; the
        /// expanded class-name/signature table and mesh object layouts are taken from a real
        /// Home 5.0 mesh fixture. Fixture geometry is never copied.
        /// </summary>
        public static byte[] BuildSimpleMeshBodies(IList<HkxSimpleMeshBody> meshes, byte[] baseTemplate, byte[] meshClassTemplate)
        {
            if (meshes == null || meshes.Count == 0) throw new InvalidDataException("At least one simple-mesh body is required.");
            if (meshes.Count > 4096) throw new InvalidDataException("A Home HKX export cannot contain more than 4,096 collision bodies.");
            if (baseTemplate == null || baseTemplate.Length < DataStart + TplLocalEnd) throw new InvalidDataException("The base Home HKX template is too small.");
            const int outputDataStart = 0x7D0;
            if (meshClassTemplate == null || meshClassTemplate.Length < outputDataStart + 0x500 ||
                !Encoding.ASCII.GetString(meshClassTemplate, 0x18, 64).Contains("Havok-5.0.0-r1", StringComparison.Ordinal))
                throw new InvalidDataException("The mesh class template is not a Home Havok-5.0.0-r1 packfile.");
            foreach (var mesh in meshes) ValidateSimpleMesh(mesh);

            var D = new byte[TplLocalEnd];
            Buffer.BlockCopy(baseTemplate, DataStart, D, 0, D.Length);
            var data = new List<byte>(PrefixSize + meshes.Sum(m => 1024 + m.Vertices.Length * 16 + m.Triangles.Length * 16 + m.MoppCode.Length));
            for (int i = 0; i < PrefixSize; i++) data.Add(D[i]);
            var loc = new List<(int src, int dst)>();
            var glo = new List<(int src, int dst)>();
            var vir = new List<(int obj, int cls)>();

            // Keep the original root/container local fixups, replacing only the body-array pointer.
            for (int o = TplLocalTable; o + 8 <= TplLocalEnd; o += 8)
            {
                int src = unchecked((int)BE.U32(D, o));
                int dst = unchecked((int)BE.U32(D, o + 4));
                if (src >= 0 && src < PrefixSize && src != 0x488) loc.Add((src, dst));
            }
            glo.AddRange(PrefixGlobal);
            foreach (var entry in PrefixVirtual)
            {
                string oldName = ReadClassName(baseTemplate, 0xD0 + entry.Item2);
                vir.Add((entry.Item1, FindClassNameOffset(meshClassTemplate, outputDataStart, oldName)));
            }

            int bodyArray = data.Count;
            loc.Add((0x488, bodyArray));
            for (int i = 0; i < meshes.Count * 4; i++) data.Add(0);
            BE.Pad(data);
            BE.PutU32(data, 0x48C, (uint)meshes.Count);
            BE.PutU32(data, 0x490, ArrayFlags | (uint)meshes.Count);
            for (int i = 0x4D0; i < 0x4E0; i++) data[i] = 0;

            int rigidBodyClass = FindClassNameOffset(meshClassTemplate, outputDataStart, "hkpRigidBody");
            int moppShapeClass = FindClassNameOffset(meshClassTemplate, outputDataStart, "hkpMoppBvTreeShape");
            int moppCodeClass = FindClassNameOffset(meshClassTemplate, outputDataStart, "hkpMoppCode");
            int simpleMeshClass = FindClassNameOffset(meshClassTemplate, outputDataStart, "hkpSimpleMeshShape");

            for (int i = 0; i < meshes.Count; i++)
            {
                var mesh = meshes[i];
                int body = data.Count;
                CopyRange(D, BodyTpl, BodySize, data);
                // Geometry has already had the legacy rigid transform baked into its vertices.
                // Clear ALL xyz components of the copied template pose. 0x110 is the rigid
                // transform translation; 0x120 and 0x130 are swept-transform centres.
                // Clearing only the x components (the old step-18 draft) left the template's
                // y/z translation behind and caused the read-back identity-pose check to fail.
                foreach (int offset in new[] { 0x110, 0x120, 0x130 })
                {
                    BE.PutF32(data, body + offset, 0f);
                    BE.PutF32(data, body + offset + 4, 0f);
                    BE.PutF32(data, body + offset + 8, 0f);
                }
                // The broadphase object radius must include the simple-mesh collision margin.
                BE.PutF32(data, body + 0x180, (float)(mesh.Vertices.Max(v => v.Length) + mesh.Radius));
                int name = AppendBodyName(data, mesh.Name, i);

                int moppShape = data.Count;
                CopyRange(meshClassTemplate, outputDataStart + 0x710, 0x40, data);
                int moppCode = data.Count;
                CopyRange(meshClassTemplate, outputDataStart + 0x750, 0x2C, data);
                for (int axis = 0; axis < 4; axis++) BE.PutF32(data, moppCode + 0x10 + axis * 4, (float)mesh.MoppHeaderValues[axis]);
                BE.PutU32(data, moppCode + 0x24, (uint)mesh.MoppCode.Length);
                BE.PutU32(data, moppCode + 0x28, ArrayFlags | (uint)mesh.MoppCode.Length);
                BE.Pad(data);
                int moppData = data.Count;
                data.AddRange(mesh.MoppCode);
                BE.Pad(data);

                int simpleMesh = data.Count;
                CopyRange(meshClassTemplate, outputDataStart + 0x870, 0x44, data);
                BE.PutU32(data, simpleMesh + 0x1C, (uint)mesh.Vertices.Length);
                BE.PutU32(data, simpleMesh + 0x20, ArrayFlags | (uint)mesh.Vertices.Length);
                BE.PutU32(data, simpleMesh + 0x28, (uint)mesh.Triangles.Length);
                BE.PutU32(data, simpleMesh + 0x2C, ArrayFlags | (uint)mesh.Triangles.Length);
                BE.PutU32(data, simpleMesh + 0x34, (uint)mesh.MaterialIndices.Length);
                BE.PutU32(data, simpleMesh + 0x38, mesh.MaterialIndices.Length == 0 ? 0u : ArrayFlags | (uint)mesh.MaterialIndices.Length);
                BE.PutF32(data, simpleMesh + 0x3C, (float)mesh.Radius);
                data[simpleMesh + 0x40] = mesh.WeldingType;

                BE.Pad(data);
                int vertexData = data.Count;
                foreach (var v in mesh.Vertices)
                {
                    BE.AddF32(data, (float)v.X); BE.AddF32(data, (float)v.Y); BE.AddF32(data, (float)v.Z); BE.AddF32(data, 0f);
                }
                BE.Pad(data);
                int triangleData = data.Count;
                foreach (var tri in mesh.Triangles)
                {
                    BE.AddU32(data, (uint)tri[0]); BE.AddU32(data, (uint)tri[1]); BE.AddU32(data, (uint)tri[2]);
                    // Legacy 3.3 triangles have only A/B/C. Home 5 weldingInfo is therefore zeroed.
                    BE.AddU32(data, 0);
                }
                BE.Pad(data);
                int materialData = 0;
                if (mesh.MaterialIndices.Length > 0)
                {
                    materialData = data.Count;
                    data.AddRange(mesh.MaterialIndices);
                    BE.Pad(data);
                }

                loc.Add((body + 0x70, name));
                loc.Add((moppCode + 0x20, moppData));
                loc.Add((simpleMesh + 0x18, vertexData));
                loc.Add((simpleMesh + 0x24, triangleData));
                if (materialData != 0) loc.Add((simpleMesh + 0x30, materialData));
                glo.Add((bodyArray + 4 * i, body));
                glo.Add((body + 0x10, moppShape));
                glo.Add((moppShape + 0x10, moppCode));
                glo.Add((moppShape + 0x34, simpleMesh));
                vir.Add((body, rigidBodyClass));
                vir.Add((moppShape, moppShapeClass));
                vir.Add((moppCode, moppCodeClass));
                vir.Add((simpleMesh, simpleMeshClass));
            }

            loc = loc.OrderBy(x => x.src).ToList();
            glo = glo.OrderBy(x => x.src).ToList();
            vir = vir.OrderBy(x => x.obj).ToList();
            var localTable = new List<byte>();
            foreach (var item in loc) { BE.AddU32(localTable, (uint)item.src); BE.AddU32(localTable, (uint)item.dst); }
            PadFF(localTable);
            var globalTable = new List<byte>();
            foreach (var item in glo) { BE.AddU32(globalTable, (uint)item.src); BE.AddU32(globalTable, 1); BE.AddU32(globalTable, (uint)item.dst); }
            PadFF(globalTable);
            var virtualTable = new List<byte>();
            foreach (var item in vir) { BE.AddU32(virtualTable, (uint)item.obj); BE.AddU32(virtualTable, 0); BE.AddU32(virtualTable, (uint)item.cls); }
            PadFF(virtualTable);

            int localOffset = data.Count;
            int globalOffset = localOffset + localTable.Count;
            int virtualOffset = globalOffset + globalTable.Count;
            int tablesEnd = virtualOffset + virtualTable.Count;
            var output = new byte[outputDataStart + tablesEnd];
            Buffer.BlockCopy(meshClassTemplate, 0, output, 0, outputDataStart);
            int h = 0x70 + 20;
            foreach (int value in new[] { outputDataStart, localOffset, globalOffset, virtualOffset, tablesEnd, tablesEnd, tablesEnd })
            { BE.PutU32(output, h, (uint)value); h += 4; }
            h = 0xA0 + 20;
            foreach (int value in new[] { outputDataStart + tablesEnd, 0, 0, 0, 0, 0, 0 })
            { BE.PutU32(output, h, (uint)value); h += 4; }
            data.CopyTo(output, outputDataStart);
            localTable.CopyTo(output, outputDataStart + localOffset);
            globalTable.CopyTo(output, outputDataStart + globalOffset);
            virtualTable.CopyTo(output, outputDataStart + virtualOffset);
            return output;
        }

        private static void ValidateSimpleMesh(HkxSimpleMeshBody mesh)
        {
            if (mesh == null) throw new InvalidDataException("A simple-mesh body is null.");
            if (mesh.Vertices == null || mesh.Vertices.Length < 3 || mesh.Vertices.Length > 1000000)
                throw new InvalidDataException($"Mesh body '{mesh.Name}' has an invalid vertex count.");
            if (mesh.Triangles == null || mesh.Triangles.Length == 0 || mesh.Triangles.Length > 2000000)
                throw new InvalidDataException($"Mesh body '{mesh.Name}' has an invalid triangle count.");
            if (mesh.MaterialIndices == null || (mesh.MaterialIndices.Length != 0 && mesh.MaterialIndices.Length != mesh.Triangles.Length))
                throw new InvalidDataException($"Mesh body '{mesh.Name}' material-index count must be zero or match its triangle count.");
            if (!double.IsFinite(mesh.Radius) || mesh.Radius < 0 || mesh.Radius > float.MaxValue)
                throw new InvalidDataException($"Mesh body '{mesh.Name}' has an invalid simple-mesh radius.");
            if (mesh.MoppCode == null || mesh.MoppCode.Length == 0 || mesh.MoppCode.Length > 0x3FFFFFFF ||
                mesh.MoppHeaderValues == null || mesh.MoppHeaderValues.Length != 4 || mesh.MoppHeaderValues.Any(v => !double.IsFinite(v) || Math.Abs(v) > float.MaxValue))
                throw new InvalidDataException($"Mesh body '{mesh.Name}' has no valid generated MOPP code/header.");
            for (int i = 0; i < mesh.Vertices.Length; i++)
            {
                var v = mesh.Vertices[i];
                if (!Finite(v) || !FitsFloat(v)) throw new InvalidDataException($"Mesh body '{mesh.Name}' vertex {i} is not finite float32 geometry.");
            }
            for (int i = 0; i < mesh.Triangles.Length; i++)
            {
                var tri = mesh.Triangles[i];
                if (tri == null || tri.Length < 3 || tri[0] < 0 || tri[1] < 0 || tri[2] < 0 ||
                    tri[0] >= mesh.Vertices.Length || tri[1] >= mesh.Vertices.Length || tri[2] >= mesh.Vertices.Length)
                    throw new InvalidDataException($"Mesh body '{mesh.Name}' triangle {i} has an invalid vertex index.");
            }
        }

        private static int AppendBodyName(List<byte> data, string bodyName, int index)
        {
            string safeName = string.IsNullOrWhiteSpace(bodyName) ? "legacy_mesh" : bodyName;
            string truncated = safeName.Length > 10 ? safeName.Substring(0, 10) : safeName;
            int offset = data.Count;
            data.AddRange(Encoding.ASCII.GetBytes($"Collision|{truncated}_{index:00000}"));
            data.Add(0); BE.Pad(data);
            return offset;
        }

        private static void CopyRange(byte[] source, int offset, int count, List<byte> destination)
        {
            if (source == null || offset < 0 || count < 0 || offset > source.Length - count)
                throw new InvalidDataException("A Home HKX template object lies outside its source fixture.");
            for (int i = 0; i < count; i++) destination.Add(source[offset + i]);
        }

        private static string ReadClassName(byte[] template, int absoluteOffset)
        {
            if (template == null || absoluteOffset < 0 || absoluteOffset >= template.Length)
                throw new InvalidDataException("Template virtual fixup has an invalid class-name offset.");
            int end = absoluteOffset;
            while (end < template.Length && template[end] != 0) end++;
            if (end == absoluteOffset || end == template.Length) throw new InvalidDataException("Template class-name record is invalid.");
            return Encoding.ASCII.GetString(template, absoluteOffset, end - absoluteOffset);
        }

        private static int FindClassNameOffset(byte[] classTemplate, int dataStart, string className)
        {
            // Havok 5 class-name pools are records: 4-byte signature, 0x09 marker,
            // then the null-terminated class name. A string's preceding byte is therefore
            // normally 0x09, NOT zero; scanning for a null-preceded string incorrectly
            // reported every class as missing and made the new mesh writer unusable.
            int position = 0xD0;
            while (position + 5 < dataStart)
            {
                uint signature = BE.U32(classTemplate, position);
                if (signature == 0xFFFFFFFF || classTemplate[position + 4] != 0x09)
                    break;
                int nameStart = position + 5;
                int nameEnd = nameStart;
                while (nameEnd < dataStart && classTemplate[nameEnd] != 0) nameEnd++;
                if (nameEnd >= dataStart)
                    throw new InvalidDataException("The Home 5 mesh class-name pool contains an unterminated record.");
                string candidate = Encoding.ASCII.GetString(classTemplate, nameStart, nameEnd - nameStart);
                if (string.Equals(candidate, className, StringComparison.Ordinal))
                    return nameStart - 0xD0;
                position = nameEnd + 1;
            }
            throw new InvalidDataException($"The Home 5 mesh class template does not contain class '{className}'.");
        }

        private static void ValidateConvexHull(HkxConvexHull hull)
        {
            if (hull == null) throw new InvalidDataException("A convex hull entry is null.");
            if (hull.Vertices == null || hull.Vertices.Length < 4 || hull.Vertices.Length > 65536)
                throw new InvalidDataException($"Convex hull '{hull.Name}' must contain between 4 and 65,536 vertices.");
            if (hull.Planes == null || hull.Planes.Length < 4 || hull.Planes.Length > 65536)
                throw new InvalidDataException($"Convex hull '{hull.Name}' must contain between 4 and 65,536 planes.");
            if (!Finite(hull.AabbHalfExtents) || !Finite(hull.AabbCenter) || !Finite(hull.BodyTranslation) ||
                !FitsFloat(hull.AabbHalfExtents) || !FitsFloat(hull.AabbCenter) || !FitsFloat(hull.BodyTranslation) ||
                hull.AabbHalfExtents.X < 0 || hull.AabbHalfExtents.Y < 0 || hull.AabbHalfExtents.Z < 0 ||
                !double.IsFinite(hull.ConvexRadius) || hull.ConvexRadius < 0 || hull.ConvexRadius > float.MaxValue)
                throw new InvalidDataException($"Convex hull '{hull.Name}' has invalid AABB, convex radius or body-transform values.");
            if (hull.AabbHalfExtents.X == 0 || hull.AabbHalfExtents.Y == 0 || hull.AabbHalfExtents.Z == 0)
                throw new InvalidDataException($"Convex hull '{hull.Name}' has a zero AABB half-extent.");

            for (int i = 0; i < hull.Vertices.Length; i++)
            {
                var vertex = hull.Vertices[i];
                if (!Finite(vertex) || !FitsFloat(vertex)) throw new InvalidDataException($"Convex hull '{hull.Name}' vertex {i} is not finite or exceeds the Home HKX float range.");
                const double boundsTolerance = 1e-4;
                if (Math.Abs(vertex.X - hull.AabbCenter.X) > hull.AabbHalfExtents.X + boundsTolerance ||
                    Math.Abs(vertex.Y - hull.AabbCenter.Y) > hull.AabbHalfExtents.Y + boundsTolerance ||
                    Math.Abs(vertex.Z - hull.AabbCenter.Z) > hull.AabbHalfExtents.Z + boundsTolerance)
                    throw new InvalidDataException($"Convex hull '{hull.Name}' vertex {i} falls outside its declared local AABB.");
            }
            for (int i = 0; i < hull.Planes.Length; i++)
            {
                var plane = hull.Planes[i];
                double normalLength = plane.Normal.Length;
                if (!Finite(plane.Normal) || !FitsFloat(plane.Normal) || double.IsNaN(plane.Distance) ||
                    double.IsInfinity(plane.Distance) || Math.Abs(plane.Distance) > float.MaxValue || normalLength < 1e-8)
                    throw new InvalidDataException($"Convex hull '{hull.Name}' plane {i} is invalid.");
                foreach (var vertex in hull.Vertices)
                {
                    double signedDistance = plane.Normal.X * vertex.X + plane.Normal.Y * vertex.Y +
                        plane.Normal.Z * vertex.Z + plane.Distance;
                    if (signedDistance > 2e-4 * Math.Max(1.0, normalLength))
                        throw new InvalidDataException($"Convex hull '{hull.Name}' plane {i} does not enclose all source vertices (expected n·p + d <= 0).");
                }
            }
        }

        private static bool Finite(Vec3 value) =>
            !double.IsNaN(value.X) && !double.IsInfinity(value.X) &&
            !double.IsNaN(value.Y) && !double.IsInfinity(value.Y) &&
            !double.IsNaN(value.Z) && !double.IsInfinity(value.Z);

        private static bool FitsFloat(Vec3 value) =>
            Math.Abs(value.X) <= float.MaxValue && Math.Abs(value.Y) <= float.MaxValue && Math.Abs(value.Z) <= float.MaxValue;

        static void PadFF(List<byte> b) { while (b.Count % 16 != 0) b.Add(0xFF); }

        /// <summary>Predicted file size for n boxes (template prefix + ~913 bytes per box).</summary>
        public static long EstimateSize(int n) => DataStart + PrefixSize + 913L * n;
    }

    /// <summary>Source shape-local convex hull and its separate rigid-body translation.</summary>
    public sealed class HkxConvexHull
    {
        public string Name = "legacy";
        public Vec3[] Vertices = Array.Empty<Vec3>();
        public (Vec3 Normal, double Distance)[] Planes = Array.Empty<(Vec3, double)>();
        public Vec3 AabbHalfExtents;
        public Vec3 AabbCenter;
        public Vec3 BodyTranslation;
        // Home hkpConvexVerticesShape stores the convex margin in AabbHalfExtents.w.
        public double ConvexRadius;
    }

    /// <summary>Native Home 5 simple-mesh body with precompiled MOPP code.</summary>
    public sealed class HkxSimpleMeshBody
    {
        public string Name = "legacy_mesh";
        public Vec3[] Vertices = Array.Empty<Vec3>();
        public int[][] Triangles = Array.Empty<int[]>();
        public byte[] MaterialIndices = Array.Empty<byte>();
        public double Radius;
        public byte WeldingType;
        public byte[] MoppCode = Array.Empty<byte>();
        public double[] MoppHeaderValues = Array.Empty<double>();
    }

    public sealed class HkxBody
    {
        public string Kind = "";                // "convex" or "mesh"
        public string Name = "";
        public Vec3[] Verts = Array.Empty<Vec3>(); // world space (rotation + translation applied)
        public Vec3[] LocalVerts = Array.Empty<Vec3>(); // shape-local coordinates before rigid-body transform
        public Vec3 Translation; // rigid-body world translation
        // Rigid-body rotation matrix in row-major order.
        public double[] RotationMatrix = { 1, 0, 0, 0, 1, 0, 0, 0, 1 };
        public HkxRigidBodyProperties RigidBody = new HkxRigidBodyProperties();
        public int HavokBodyOffset;
        public int HavokShapeOffset;
        public int HavokChildShapeOffset;
        public int HavokMoppCodeOffset;
        public int HavokMoppCodeDataOffset;
        public int HavokMoppCodeByteLength;
        public uint HavokMoppCodeCapacityFlags;
        public int HavokVerticesDataOffset;
        public int HavokPlanesDataOffset;
        public int HavokMeshVerticesDataOffset;
        public int HavokMeshTrianglesDataOffset;
        public int HavokMeshMaterialIndicesDataOffset;
        public string ChildPath = "";
        public List<HkxShapeChainNode> ShapeChain = new List<HkxShapeChainNode>();
        public double[] MoppCodeHeaderValues = Array.Empty<double>();
        public byte[] MoppCodeBytes = Array.Empty<byte>();
        public string ShapeType = "";
        public string ChildShapeType = "";
        public Vec3 ShapeLocalAabbHalfExtents;
        public Vec3 ShapeLocalAabbCenter;
        // hkpBoxShape stores three half-extents in the xyz components of its halfExtents vector.
        // Keep this separate from hkpConvexVerticesShape's AABB metadata.
        public Vec3 BoxHalfExtents;
        // hkpSphereShape inherits its radius from hkSphereRepShape at shape offset +0x10.
        public double SphereRadius;
        // hkpCapsuleShape inherits hkpConvexShape.radius at +0x10 and stores its local endpoints at +0x20/+0x30.
        public double CapsuleRadius;
        public Vec3 CapsuleVertexA;
        public Vec3 CapsuleVertexB;
        // hkpTriangleShape stores inherited convex radius at +0x10 and three local VECTOR4 vertices at +0x20/+0x30/+0x40.
        public double TriangleRadius;
        public Vec3 TriangleVertexA;
        public Vec3 TriangleVertexB;
        public Vec3 TriangleVertexC;
        public ushort TriangleWeldingInfo;
        public byte TriangleWeldingType;
        public byte TriangleIsExtruded;
        public Vec3 TriangleExtrusion;
        // hkpCylinderShape inherited convex radius, cylinder radius, endpoint and projection axes.
        public double CylinderConvexRadius;
        public double CylinderRadius;
        public double CylinderBaseRadiusFactorForHeightFieldCollisions;
        public Vec3 CylinderVertexA;
        public Vec3 CylinderVertexB;
        public Vec3 CylinderPerpendicular1;
        public Vec3 CylinderPerpendicular2;
        // hkpPlaneShape stores plane=(normal.xyz,distance.w), then a local clipping AABB.
        // The clipped polygon is derived preview geometry; all four source vectors remain semantic values.
        public Vec3 PlaneNormal;
        public double PlaneDistance;
        public Vec3 PlaneAabbCenter;
        public Vec3 PlaneAabbHalfExtents;
        // hkpMultiSphereShape stores numSpheres followed by inline VECTOR4 records:
        // xyz is each sphere center and w is its radius. Preview triangles are derived only.
        public (Vec3 Center, double Radius)[] MultiSphereComponents = Array.Empty<(Vec3, double)>();
        public double ShapeConvexRadius;
        public uint ShapeVertexBlockCount;
        public uint ShapeVertexCapacityFlags;
        public uint ShapeVertexCount;
        public uint ShapePlaneCount;
        public uint ShapePlaneCapacityFlags;
        public uint MeshVertexCount;
        public uint MeshTriangleCount;
        public uint MeshMaterialIndexCount;
        public byte[] MeshMaterialIndices = Array.Empty<byte>();
        public double[] MeshVertexW = Array.Empty<double>();
        public int[] MeshTriangleTrailingData = Array.Empty<int>();
        public (int, int, int)[] Tris = Array.Empty<(int, int, int)>();
        public (Vec3 n, double d)[] Planes = Array.Empty<(Vec3, double)>();   // convex only, world space, inside: n.p + d <= 0
        public (Vec3 n, double d)[] LocalPlanes = Array.Empty<(Vec3, double)>(); // convex only, shape-local equations
        public bool Contains(Vec3 p, double eps = 1e-4) { foreach (var (n, d) in Planes) if (n.X * p.X + n.Y * p.Y + n.Z * p.Z + d > eps) return false; return Planes.Length > 0; }
        /// <summary>Triangles for drawing / exporting (outward winding): the mesh's own, or a convex hull's faces from its planes.</summary>
        public List<(int, int, int)> SurfaceTriangles()
        {
            if (Kind == "mesh" || Kind == "sphere" || Kind == "capsule" || Kind == "triangle" ||
                Kind == "cylinder" || Kind == "plane" || Kind == "multiSphere") return new List<(int, int, int)>(Tris);
            var outp = new List<(int, int, int)>();
            static double Dot(Vec3 a, Vec3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
            foreach (var (n, d) in Planes)
            {
                double nl = n.Length; if (nl < 1e-9) continue;
                var nn = n * (1 / nl);
                var on = new List<int>();
                for (int i = 0; i < Verts.Length; i++)
                {
                    var v = Verts[i];
                    if (Math.Abs(Dot(nn, v) + d / nl) > 2e-3) continue;
                    bool dup = false; foreach (int j in on) if ((Verts[j] - v).Length < 1e-6) { dup = true; break; }
                    if (!dup) on.Add(i);
                }
                if (on.Count < 3) continue;
                var c = new Vec3(0, 0, 0); foreach (int i in on) c = c + Verts[i]; c = c * (1.0 / on.Count);
                var u = Vec3.Cross(nn, Math.Abs(nn.X) < 0.9 ? new Vec3(1, 0, 0) : new Vec3(0, 1, 0)); u = u * (1 / u.Length);
                var w = Vec3.Cross(nn, u);
                on.Sort((p, q) => Math.Atan2(Dot(Verts[p] - c, w), Dot(Verts[p] - c, u)).CompareTo(Math.Atan2(Dot(Verts[q] - c, w), Dot(Verts[q] - c, u))));
                for (int k = 1; k + 1 < on.Count; k++)
                {
                    int a = on[0], b = on[k], e = on[k + 1];
                    if (Dot(Vec3.Cross(Verts[b] - Verts[a], Verts[e] - Verts[a]), nn) < 0) (b, e) = (e, b);
                    outp.Add((a, b, e));
                }
            }
            return outp;
        }

        public Box Bounds { get { var a = new Vec3(1e30, 1e30, 1e30); var b = new Vec3(-1e30, -1e30, -1e30);
                foreach (var v in Verts) for (int k = 0; k < 3; k++) { a[k] = Math.Min(a[k], v[k]); b[k] = Math.Max(b[k], v[k]); } return new Box(a, b); } }
    }

    /// <summary>One wrapper/list node on the path from a rigid body to its leaf collision shape.</summary>
    public sealed class HkxShapeChainNode
    {
        public string ClassName = "";
        public int ObjectOffset;
        public int ChildIndex = -1;
        public uint CollisionFilterInfo;
        public int ChildShapeSize;
        public int NumChildShapes;
        public Vec3 Translation;
        // 16 floats retained exactly as decoded for hkpConvexTransformShape's hkTransform.
        public double[] TransformComponents = Array.Empty<double>();
    }

    /// <summary>Rigid-body fields decoded from known Havok 5 offsets.</summary>
    public sealed class HkxRigidBodyProperties
    {
        public double AllowedPenetrationDepth;
        public byte MaterialResponseType;
        public double Friction;
        public double Restitution;
        public uint CollidableFlags0x28;
        public uint CollidableFlags0x30;
        public uint BroadPhaseHandle;
        public double ObjectRadius;
        public double MotionProperty;
        public uint MotionTypeQualityFlags;
        public double TranslationW;
        public double[] RotationColumn0 = Array.Empty<double>();
        public double[] RotationColumn1 = Array.Empty<double>();
        public double[] RotationColumn2 = Array.Empty<double>();
        public double[] SweptTransformCenter0 = Array.Empty<double>();
        public double[] SweptTransformCenter1 = Array.Empty<double>();
        public double[] SweptTransformRotation0 = Array.Empty<double>();
        public double[] SweptTransformRotation1 = Array.Empty<double>();
    }

    public static class HkxReader
    {
        /// <summary>
        /// Every supported collision leaf in a rigid body's shape tree, in world space. Traverses
        /// list, translate and transform wrappers before reading convex hulls or MOPP/simple meshes.
        /// </summary>
        public static List<HkxBody> Read(string path) => Read(File.ReadAllBytes(path));

        /// <summary>
        /// Builds deterministic preview-only geometry for a sphere. These vertices and triangles
        /// are not stored in HKX; only the scalar radius is. The writer uses the same helper to
        /// regenerate the preview after a radius edit and never serializes this tessellation.
        /// </summary>
        public static (Vec3[] Vertices, (int, int, int)[] Triangles) BuildSpherePreviewGeometry(double radius)
        {
            if (double.IsNaN(radius) || double.IsInfinity(radius) || radius <= 0)
                throw new InvalidDataException("hkpSphereShape radius must be finite and positive.");

            const int longitudeSegments = 16;
            const int latitudeSegments = 8;
            var vertices = new List<Vec3>(2 + (latitudeSegments - 1) * longitudeSegments)
            {
                new Vec3(0, radius, 0)
            };
            for (int latitude = 1; latitude < latitudeSegments; latitude++)
            {
                double theta = Math.PI * latitude / latitudeSegments;
                double sinTheta = Math.Sin(theta);
                double cosTheta = Math.Cos(theta);
                for (int longitude = 0; longitude < longitudeSegments; longitude++)
                {
                    double phi = 2.0 * Math.PI * longitude / longitudeSegments;
                    vertices.Add(new Vec3(radius * sinTheta * Math.Cos(phi),
                        radius * cosTheta, radius * sinTheta * Math.Sin(phi)));
                }
            }
            int southPole = vertices.Count;
            vertices.Add(new Vec3(0, -radius, 0));

            var triangles = new List<(int, int, int)>(longitudeSegments * (latitudeSegments - 2) * 2 + longitudeSegments * 2);
            for (int longitude = 0; longitude < longitudeSegments; longitude++)
            {
                int next = (longitude + 1) % longitudeSegments;
                // Outward winding at the north pole.
                triangles.Add((0, 1 + next, 1 + longitude));
            }
            for (int latitude = 0; latitude < latitudeSegments - 2; latitude++)
            {
                int upper = 1 + latitude * longitudeSegments;
                int lower = upper + longitudeSegments;
                for (int longitude = 0; longitude < longitudeSegments; longitude++)
                {
                    int next = (longitude + 1) % longitudeSegments;
                    int upperA = upper + longitude;
                    int upperB = upper + next;
                    int lowerA = lower + longitude;
                    int lowerB = lower + next;
                    triangles.Add((upperA, upperB, lowerA));
                    triangles.Add((upperB, lowerB, lowerA));
                }
            }
            int lastRing = 1 + (latitudeSegments - 2) * longitudeSegments;
            for (int longitude = 0; longitude < longitudeSegments; longitude++)
            {
                int next = (longitude + 1) % longitudeSegments;
                // Outward winding at the south pole.
                triangles.Add((southPole, lastRing + longitude, lastRing + next));
            }
            return (vertices.ToArray(), triangles.ToArray());
        }

        /// <summary>
        /// Builds a bounded preview polygon for hkpPlaneShape. Havok stores an infinite plane
        /// equation plus an AABB used to bound collision queries; the AABB intersection below is
        /// only a deterministic display clipping operation and is never written to HKX.
        /// Plane equation convention: normal dot position + distance = 0.
        /// </summary>
        public static (Vec3[] Vertices, (int, int, int)[] Triangles) BuildPlanePreviewGeometry(
            Vec3 normal, double distance, Vec3 aabbCenter, Vec3 aabbHalfExtents)
        {
            static bool Finite(Vec3 v) => double.IsFinite(v.X) && double.IsFinite(v.Y) && double.IsFinite(v.Z);
            static double Dot(Vec3 a, Vec3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
            if (!Finite(normal) || !Finite(aabbCenter) || !Finite(aabbHalfExtents) ||
                !double.IsFinite(distance) || normal.Length < 1e-8 ||
                aabbHalfExtents.X <= 0 || aabbHalfExtents.Y <= 0 || aabbHalfExtents.Z <= 0)
                throw new InvalidDataException("hkpPlaneShape plane/AABB values must be finite with a non-zero normal and positive half-extents.");

            var corners = new Vec3[8];
            for (int i = 0; i < 8; i++)
                corners[i] = new Vec3(
                    aabbCenter.X + ((i & 1) == 0 ? -aabbHalfExtents.X : aabbHalfExtents.X),
                    aabbCenter.Y + ((i & 2) == 0 ? -aabbHalfExtents.Y : aabbHalfExtents.Y),
                    aabbCenter.Z + ((i & 4) == 0 ? -aabbHalfExtents.Z : aabbHalfExtents.Z));

            int[,] edges =
            {
                { 0, 1 }, { 1, 3 }, { 3, 2 }, { 2, 0 },
                { 4, 5 }, { 5, 7 }, { 7, 6 }, { 6, 4 },
                { 0, 4 }, { 1, 5 }, { 2, 6 }, { 3, 7 }
            };
            double scale = Math.Max(1.0, Math.Max(aabbHalfExtents.Length, aabbCenter.Length));
            double epsilon = 1e-6 * scale * Math.Max(1.0, normal.Length);
            var points = new List<Vec3>(6);
            void AddUnique(Vec3 point)
            {
                foreach (var existing in points)
                    if ((existing - point).Length <= epsilon) return;
                points.Add(point);
            }
            double[] signed = corners.Select(point => Dot(normal, point) + distance).ToArray();
            for (int i = 0; i < edges.GetLength(0); i++)
            {
                int a = edges[i, 0], b = edges[i, 1];
                double da = signed[a], db = signed[b];
                if (Math.Abs(da) <= epsilon) AddUnique(corners[a]);
                if (Math.Abs(db) <= epsilon) AddUnique(corners[b]);
                if ((da < -epsilon && db > epsilon) || (da > epsilon && db < -epsilon))
                {
                    double t = da / (da - db);
                    AddUnique(corners[a] + (corners[b] - corners[a]) * t);
                }
            }
            if (points.Count < 3) return (Array.Empty<Vec3>(), Array.Empty<(int, int, int)>());

            var center = new Vec3(0, 0, 0);
            foreach (var point in points) center = center + point;
            center = center * (1.0 / points.Count);
            var n = normal * (1.0 / normal.Length);
            Vec3 reference = Math.Abs(n.X) <= Math.Abs(n.Y) && Math.Abs(n.X) <= Math.Abs(n.Z)
                ? new Vec3(1, 0, 0)
                : (Math.Abs(n.Y) <= Math.Abs(n.Z) ? new Vec3(0, 1, 0) : new Vec3(0, 0, 1));
            var u = Vec3.Cross(reference, n);
            u = u * (1.0 / u.Length);
            var v = Vec3.Cross(n, u);
            points.Sort((left, right) =>
            {
                var dl = left - center; var dr = right - center;
                double al = Math.Atan2(Dot(dl, v), Dot(dl, u));
                double ar = Math.Atan2(Dot(dr, v), Dot(dr, u));
                return al.CompareTo(ar);
            });

            var triangles = new List<(int, int, int)>(points.Count - 2);
            for (int i = 1; i + 1 < points.Count; i++)
            {
                int b = i, c = i + 1;
                if (Dot(Vec3.Cross(points[b] - points[0], points[c] - points[0]), n) < 0) (b, c) = (c, b);
                triangles.Add((0, b, c));
            }
            return (points.ToArray(), triangles.ToArray());
        }

        /// <summary>
        /// Builds a concatenated preview mesh for hkpMultiSphereShape. Each stored VECTOR4 is
        /// interpreted as center.xyz and radius.w. The sphere tessellations are derived display
        /// geometry and are never serialized back as mesh arrays.
        /// </summary>
        public static (Vec3[] Vertices, (int, int, int)[] Triangles) BuildMultiSpherePreviewGeometry(
            IReadOnlyList<(Vec3 Center, double Radius)> spheres)
        {
            if (spheres == null || spheres.Count == 0 || spheres.Count > 512)
                throw new InvalidDataException("hkpMultiSphereShape must contain between 1 and 512 spheres for preview decoding.");
            var vertices = new List<Vec3>();
            var triangles = new List<(int, int, int)>();
            foreach (var sphere in spheres)
            {
                if (!double.IsFinite(sphere.Center.X) || !double.IsFinite(sphere.Center.Y) || !double.IsFinite(sphere.Center.Z) ||
                    !double.IsFinite(sphere.Radius) || sphere.Radius <= 0 || sphere.Radius > float.MaxValue)
                    throw new InvalidDataException("hkpMultiSphereShape sphere centers/radii must be finite float32 values with positive radii.");
                var preview = BuildSpherePreviewGeometry(sphere.Radius);
                int vertexBase = vertices.Count;
                vertices.AddRange(preview.Vertices.Select(v => v + sphere.Center));
                triangles.AddRange(preview.Triangles.Select(t => (t.Item1 + vertexBase, t.Item2 + vertexBase, t.Item3 + vertexBase)));
            }
            return (vertices.ToArray(), triangles.ToArray());
        }

        /// <summary>
        /// Builds deterministic preview-only capsule geometry. Havok stores only radius and two
        /// endpoint VECTOR4 values; the tessellated surface is derived and is never serialized.
        /// </summary>
        public static (Vec3[] Vertices, (int, int, int)[] Triangles) BuildCapsulePreviewGeometry(
            Vec3 vertexA, Vec3 vertexB, double radius)
        {
            if (!double.IsFinite(radius) || radius <= 0 || radius > float.MaxValue ||
                !double.IsFinite(vertexA.X) || !double.IsFinite(vertexA.Y) || !double.IsFinite(vertexA.Z) ||
                !double.IsFinite(vertexB.X) || !double.IsFinite(vertexB.Y) || !double.IsFinite(vertexB.Z) ||
                Math.Abs(vertexA.X) > float.MaxValue || Math.Abs(vertexA.Y) > float.MaxValue || Math.Abs(vertexA.Z) > float.MaxValue ||
                Math.Abs(vertexB.X) > float.MaxValue || Math.Abs(vertexB.Y) > float.MaxValue || Math.Abs(vertexB.Z) > float.MaxValue)
                throw new InvalidDataException("hkpCapsuleShape radius and endpoints must be finite float32 values; radius must be positive.");

            Vec3 axis = vertexB - vertexA;
            double axisLength = axis.Length;
            if (axisLength < 1e-8)
            {
                var sphere = BuildSpherePreviewGeometry(radius);
                return (sphere.Vertices.Select(v => v + vertexA).ToArray(), sphere.Triangles);
            }

            Vec3 w = axis * (1.0 / axisLength);
            Vec3 reference = Math.Abs(w.X) < 0.7 ? new Vec3(1, 0, 0) : new Vec3(0, 1, 0);
            Vec3 u = Vec3.Cross(reference, w);
            u = u * (1.0 / u.Length);
            Vec3 v = Vec3.Cross(w, u);

            const int longitudeSegments = 16;
            const int capSegments = 8;
            var vertices = new List<Vec3>(2 + 2 * capSegments * longitudeSegments)
            {
                vertexA - w * radius
            };
            var rings = new List<int[]>(2 * capSegments);

            void AddRing(Vec3 center, double ringRadius)
            {
                var ring = new int[longitudeSegments];
                for (int longitude = 0; longitude < longitudeSegments; longitude++)
                {
                    double phi = 2.0 * Math.PI * longitude / longitudeSegments;
                    Vec3 radial = u * Math.Cos(phi) + v * Math.Sin(phi);
                    ring[longitude] = vertices.Count;
                    vertices.Add(center + radial * ringRadius);
                }
                rings.Add(ring);
            }

            // Lower hemisphere, from the A pole toward A's equator.
            for (int j = 1; j <= capSegments; j++)
            {
                double theta = Math.PI - j * (Math.PI / 2.0 / capSegments);
                AddRing(vertexA + w * (radius * Math.Cos(theta)), radius * Math.Sin(theta));
            }
            // Upper hemisphere begins with B's equator, leaving the rings between A and B as the cylinder.
            for (int j = 0; j < capSegments; j++)
            {
                double theta = Math.PI / 2.0 - j * (Math.PI / 2.0 / capSegments);
                AddRing(vertexB + w * (radius * Math.Cos(theta)), radius * Math.Sin(theta));
            }

            int topPole = vertices.Count;
            vertices.Add(vertexB + w * radius);
            var triangles = new List<(int, int, int)>(longitudeSegments * (2 * capSegments * 2));

            int[] first = rings[0];
            for (int longitude = 0; longitude < longitudeSegments; longitude++)
            {
                int next = (longitude + 1) % longitudeSegments;
                triangles.Add((0, first[next], first[longitude]));
            }
            for (int ringIndex = 0; ringIndex + 1 < rings.Count; ringIndex++)
            {
                int[] lower = rings[ringIndex];
                int[] upper = rings[ringIndex + 1];
                for (int longitude = 0; longitude < longitudeSegments; longitude++)
                {
                    int next = (longitude + 1) % longitudeSegments;
                    triangles.Add((lower[longitude], lower[next], upper[longitude]));
                    triangles.Add((lower[next], upper[next], upper[longitude]));
                }
            }
            int[] last = rings[rings.Count - 1];
            for (int longitude = 0; longitude < longitudeSegments; longitude++)
            {
                int next = (longitude + 1) % longitudeSegments;
                triangles.Add((last[longitude], last[next], topPole));
            }
            return (vertices.ToArray(), triangles.ToArray());
        }

        /// <summary>Builds preview-only capped cylinder geometry from Havok's endpoints/radius.
        /// The stored perpendicular vectors orient the preview basis; the tessellation is never written to HKX.</summary>
        public static (Vec3[] Vertices, (int, int, int)[] Triangles) BuildCylinderPreviewGeometry(
            Vec3 vertexA, Vec3 vertexB, double radius, Vec3 perpendicular1, Vec3 perpendicular2)
        {
            static double Dot(Vec3 a, Vec3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
            static bool Finite(Vec3 v) => double.IsFinite(v.X) && double.IsFinite(v.Y) && double.IsFinite(v.Z);
            if (!double.IsFinite(radius) || radius <= 0 || radius > float.MaxValue ||
                !Finite(vertexA) || !Finite(vertexB) ||
                Math.Abs(vertexA.X) > float.MaxValue || Math.Abs(vertexA.Y) > float.MaxValue || Math.Abs(vertexA.Z) > float.MaxValue ||
                Math.Abs(vertexB.X) > float.MaxValue || Math.Abs(vertexB.Y) > float.MaxValue || Math.Abs(vertexB.Z) > float.MaxValue)
                throw new InvalidDataException("hkpCylinderShape radius and endpoints must be finite float32 values; radius must be positive.");

            Vec3 axis = vertexB - vertexA;
            double axisLength = axis.Length;
            if (axisLength < 1e-8)
                throw new InvalidDataException("hkpCylinderShape vertexA and vertexB must define a non-zero axis.");
            Vec3 w = axis * (1.0 / axisLength);

            // Prefer the Havok-provided perpendicular axes. Project them onto the plane normal
            // to the cylinder axis, then orthonormalize; if the stored basis is degenerate, use
            // a deterministic fallback. This affects preview orientation only, not HKX bytes.
            Vec3 u = perpendicular1 - w * Dot(perpendicular1, w);
            if (!Finite(u) || u.Length < 1e-8)
                u = perpendicular2 - w * Dot(perpendicular2, w);
            if (!Finite(u) || u.Length < 1e-8)
            {
                Vec3 reference = Math.Abs(w.X) < 0.7 ? new Vec3(1, 0, 0) : new Vec3(0, 1, 0);
                u = reference - w * Dot(reference, w);
            }
            u = u * (1.0 / u.Length);
            Vec3 v = Vec3.Cross(w, u);
            v = v * (1.0 / v.Length);
            if (Finite(perpendicular2) && perpendicular2.Length > 1e-8 && Dot(v, perpendicular2) < 0) v = v * -1.0;

            const int segments = 32;
            var vertices = new List<Vec3>(segments * 2 + 2);
            for (int end = 0; end < 2; end++)
            {
                Vec3 center = end == 0 ? vertexA : vertexB;
                for (int i = 0; i < segments; i++)
                {
                    double angle = 2.0 * Math.PI * i / segments;
                    vertices.Add(center + (u * Math.Cos(angle) + v * Math.Sin(angle)) * radius);
                }
            }
            int bottomCenter = vertices.Count; vertices.Add(vertexA);
            int topCenter = vertices.Count; vertices.Add(vertexB);
            var triangles = new List<(int, int, int)>(segments * 4);
            for (int i = 0; i < segments; i++)
            {
                int next = (i + 1) % segments;
                // Side faces, outward winding.
                triangles.Add((i, next, segments + i));
                triangles.Add((next, segments + next, segments + i));
                // Bottom cap faces -axis; top cap faces +axis.
                triangles.Add((bottomCenter, next, i));
                triangles.Add((topCenter, segments + i, segments + next));
            }
            return (vertices.ToArray(), triangles.ToArray());
        }

        public static List<HkxBody> Read(byte[] d)
        {
            if (d == null || d.Length < 0xD0) throw new InvalidDataException("HKX file is too small to contain Havok sections.");
            if (d[0x11] != 0) throw new NotSupportedException("Collision geometry decoding currently supports big-endian PlayStation Home Havok packfiles. The structural JSON export can still preserve a little-endian packfile.");
            // PlayStation Home's collision packfiles are big-endian Havok 5 packfiles.
            int CB = (int)BE.U32(d, 0x40 + 20);
            int B0 = (int)BE.U32(d, 0x70 + 20);
            int o1 = (int)BE.U32(d, 0x70 + 24), o2 = (int)BE.U32(d, 0x70 + 28);
            int o3 = (int)BE.U32(d, 0x70 + 32), o4 = (int)BE.U32(d, 0x70 + 36);
            if (B0 < 0 || o1 < 0 || o2 < o1 || o3 < o2 || o4 < o3 || (long)B0 + o4 > d.Length)
                throw new InvalidDataException("HKX __data__ section or fixup tables have invalid bounds.");

            var loc = new Dictionary<int, int>();
            var glo = new Dictionary<int, int>();
            var cls = new SortedDictionary<int, string>();
            for (int o = o1; o + 8 <= o2; o += 8)
            {
                uint source = BE.U32(d, B0 + o);
                if (source != 0xFFFFFFFF && source <= int.MaxValue)
                    loc[(int)source] = (int)BE.U32(d, B0 + o + 4);
            }
            for (int o = o2; o + 12 <= o3; o += 12)
            {
                uint source = BE.U32(d, B0 + o);
                if (source != 0xFFFFFFFF && source <= int.MaxValue)
                    glo[(int)source] = (int)BE.U32(d, B0 + o + 8);
            }
            for (int o = o3; o + 12 <= o4; o += 12)
            {
                uint source = BE.U32(d, B0 + o);
                if (source == 0xFFFFFFFF || source > int.MaxValue) continue;
                uint classOffset = BE.U32(d, B0 + o + 8);
                if (classOffset <= int.MaxValue)
                    cls[(int)source] = BE.CStr(d, CB + (int)classOffset);
            }

            int dataEnd = o1; // object payload ends where __data__ local fixups begin
            bool HasData(int relativeOffset, int length) => relativeOffset >= 0 && length >= 0 &&
                (long)relativeOffset + length <= dataEnd && (long)B0 + relativeOffset + length <= d.Length;
            var virtualObjectOffsets = cls.Keys.OrderBy(offset => offset).ToArray();
            bool HasObjectData(int objectOffset, int length)
            {
                if (!HasData(objectOffset, length)) return false;
                int nextObjectOffset = dataEnd;
                foreach (int candidate in virtualObjectOffsets)
                    if (candidate > objectOffset) { nextObjectOffset = candidate; break; }
                return (long)objectOffset + length <= nextObjectOffset;
            }
            float F(int relativeOffset) => HasData(relativeOffset, 4) ? BE.F32(d, B0 + relativeOffset) : 0f;
            uint U(int relativeOffset) => HasData(relativeOffset, 4) ? BE.U32(d, B0 + relativeOffset) : 0u;
            int I(int relativeOffset) => unchecked((int)U(relativeOffset));
            bool Local(int source, out int target) => loc.TryGetValue(source, out target) && target >= 0 && target < dataEnd;
            bool Global(int source, out int target) => glo.TryGetValue(source, out target) && target >= 0 && target < dataEnd;

            static Vec3 Rotate(double[,] r, Vec3 v) => new Vec3(
                r[0, 0] * v.X + r[0, 1] * v.Y + r[0, 2] * v.Z,
                r[1, 0] * v.X + r[1, 1] * v.Y + r[1, 2] * v.Z,
                r[2, 0] * v.X + r[2, 1] * v.Y + r[2, 2] * v.Z);
            static double[,] Identity()
            {
                var r = new double[3, 3]; r[0, 0] = r[1, 1] = r[2, 2] = 1; return r;
            }
            static double[,] Compose(double[,] a, double[,] b)
            {
                var r = new double[3, 3];
                for (int row = 0; row < 3; row++)
                    for (int col = 0; col < 3; col++)
                        for (int k = 0; k < 3; k++) r[row, col] += a[row, k] * b[k, col];
                return r;
            }
            static double[] Flatten(double[,] r) => new[]
            {
                r[0, 0], r[0, 1], r[0, 2], r[1, 0], r[1, 1], r[1, 2], r[2, 0], r[2, 1], r[2, 2]
            };

            var outp = new List<HkxBody>();
            foreach (var (bodyOffset, className) in cls)
            {
                if (className != "hkpRigidBody" || !HasData(bodyOffset, 0x200)) continue;
                var bodyRotation = new double[3, 3];
                for (int col = 0; col < 3; col++)
                    for (int row = 0; row < 3; row++) bodyRotation[row, col] = F(bodyOffset + 0xE0 + 0x10 * col + 4 * row);
                double determinant = bodyRotation[0, 0] * (bodyRotation[1, 1] * bodyRotation[2, 2] - bodyRotation[1, 2] * bodyRotation[2, 1])
                    - bodyRotation[0, 1] * (bodyRotation[1, 0] * bodyRotation[2, 2] - bodyRotation[1, 2] * bodyRotation[2, 0])
                    + bodyRotation[0, 2] * (bodyRotation[1, 0] * bodyRotation[2, 1] - bodyRotation[1, 1] * bodyRotation[2, 0]);
                if (double.IsNaN(determinant) || Math.Abs(determinant) < .5) bodyRotation = Identity();
                var bodyTranslation = new Vec3(F(bodyOffset + 0x110), F(bodyOffset + 0x114), F(bodyOffset + 0x118));
                string bodyName = Local(bodyOffset + 0x70, out int nameOffset) ? BE.CStr(d, B0 + nameOffset) : "";
                if (string.IsNullOrWhiteSpace(bodyName)) bodyName = "RigidBody_" + bodyOffset.ToString("X");

                var rigidBody = new HkxRigidBodyProperties
                {
                    AllowedPenetrationDepth = F(bodyOffset + 0x58),
                    MaterialResponseType = HasData(bodyOffset + 0x80, 1) ? d[B0 + bodyOffset + 0x80] : (byte)0,
                    Friction = F(bodyOffset + 0x84),
                    Restitution = F(bodyOffset + 0x88),
                    CollidableFlags0x28 = U(bodyOffset + 0x28),
                    CollidableFlags0x30 = U(bodyOffset + 0x30),
                    BroadPhaseHandle = U(bodyOffset + 0x44),
                    ObjectRadius = F(bodyOffset + 0x180),
                    MotionProperty = F(bodyOffset + 0x188),
                    MotionTypeQualityFlags = U(bodyOffset + 0x18C),
                    TranslationW = F(bodyOffset + 0x11C),
                    RotationColumn0 = new double[] { F(bodyOffset + 0xE0), F(bodyOffset + 0xE4), F(bodyOffset + 0xE8), F(bodyOffset + 0xEC) },
                    RotationColumn1 = new double[] { F(bodyOffset + 0xF0), F(bodyOffset + 0xF4), F(bodyOffset + 0xF8), F(bodyOffset + 0xFC) },
                    RotationColumn2 = new double[] { F(bodyOffset + 0x100), F(bodyOffset + 0x104), F(bodyOffset + 0x108), F(bodyOffset + 0x10C) },
                    SweptTransformCenter0 = new double[] { F(bodyOffset + 0x120), F(bodyOffset + 0x124), F(bodyOffset + 0x128), F(bodyOffset + 0x12C) },
                    SweptTransformCenter1 = new double[] { F(bodyOffset + 0x130), F(bodyOffset + 0x134), F(bodyOffset + 0x138), F(bodyOffset + 0x13C) },
                    SweptTransformRotation0 = new double[] { F(bodyOffset + 0x140), F(bodyOffset + 0x144), F(bodyOffset + 0x148), F(bodyOffset + 0x14C) },
                    SweptTransformRotation1 = new double[] { F(bodyOffset + 0x150), F(bodyOffset + 0x154), F(bodyOffset + 0x158), F(bodyOffset + 0x15C) }
                };

                if (!Global(bodyOffset + 0x10, out int rootShapeOffset) || !cls.TryGetValue(rootShapeOffset, out string rootShapeClass))
                    continue;

                void WalkShape(int shapeOffset, string shapeClass, double[,] rotation, Vec3 translation,
                    List<HkxShapeChainNode> chain, string childPath, HashSet<int> ancestors, int depth)
                {
                    if (depth > 20 || !ancestors.Add(shapeOffset)) return;
                    try
                    {
                        if (shapeClass == "hkpConvexTranslateShape")
                        {
                            if (!HasData(shapeOffset, 0x2C) || !Global(shapeOffset + 0x18, out int child) || !cls.TryGetValue(child, out string childClass)) return;
                            var childTranslation = new Vec3(F(shapeOffset + 0x20), F(shapeOffset + 0x24), F(shapeOffset + 0x28));
                            var node = new HkxShapeChainNode { ClassName = shapeClass, ObjectOffset = shapeOffset, Translation = childTranslation };
                            var nextChain = new List<HkxShapeChainNode>(chain) { node };
                            WalkShape(child, childClass, rotation, translation + Rotate(rotation, childTranslation), nextChain, childPath, ancestors, depth + 1);
                            return;
                        }

                        if (shapeClass == "hkpConvexTransformShape")
                        {
                            if (!HasData(shapeOffset, 0x60) || !Global(shapeOffset + 0x18, out int child) || !cls.TryGetValue(child, out string childClass)) return;
                            // hkTransform in Havok 5 stores three padded basis vectors followed by a translation vector.
                            // The low three components of each basis vector are matrix columns; the fourth is SIMD padding.
                            var childRotation = new double[3, 3];
                            var transformValues = new double[16];
                            for (int i = 0; i < 16; i++) transformValues[i] = F(shapeOffset + 0x20 + i * 4);
                            for (int col = 0; col < 3; col++)
                                for (int row = 0; row < 3; row++) childRotation[row, col] = transformValues[col * 4 + row];
                            var childTranslation = new Vec3(transformValues[12], transformValues[13], transformValues[14]);
                            var node = new HkxShapeChainNode
                            {
                                ClassName = shapeClass, ObjectOffset = shapeOffset,
                                Translation = childTranslation, TransformComponents = transformValues
                            };
                            var nextChain = new List<HkxShapeChainNode>(chain) { node };
                            WalkShape(child, childClass, Compose(rotation, childRotation), translation + Rotate(rotation, childTranslation),
                                nextChain, childPath, ancestors, depth + 1);
                            return;
                        }

                        if (shapeClass == "hkpConvexListShape")
                        {
                            // ELF-backed Havok 5 registry: childShapes is an hkArray<POINTER>
                            // with its owner pointer at +0x44, count at +0x48 and capacity/flags at +0x4C.
                            // Treat it as a read-only child container; the semantic writer validates its
                            // pointer graph and blocks child geometry/chain edits until cached-AABB rebuilding exists.
                            if (!HasData(shapeOffset, 0x50)) return;
                            int childCount = I(shapeOffset + 0x48);
                            uint capacityFlags = U(shapeOffset + 0x4C);
                            uint capacity = capacityFlags & 0x3FFFFFFFu;
                            if (childCount <= 0 || childCount > 10000 || capacity < (uint)childCount ||
                                !Local(shapeOffset + 0x44, out int childArrayOffset)) return;
                            long childArrayEnd = (long)childArrayOffset + childCount * 4L;
                            if (childArrayOffset < 0 || childArrayEnd > dataEnd) return;
                            var childTargets = new List<(int Offset, string ClassName)>(childCount);
                            for (int i = 0; i < childCount; i++)
                            {
                                int pointerSource = childArrayOffset + i * 4;
                                if (!HasData(pointerSource, 4) || !Global(pointerSource, out int child) ||
                                    !cls.TryGetValue(child, out string childClass)) return;
                                childTargets.Add((child, childClass));
                            }
                            for (int i = 0; i < childTargets.Count; i++)
                            {
                                var node = new HkxShapeChainNode
                                {
                                    ClassName = shapeClass,
                                    ObjectOffset = shapeOffset,
                                    ChildIndex = i
                                };
                                var nextChain = new List<HkxShapeChainNode>(chain) { node };
                                string nextPath = childPath.Length == 0 ? i.ToString() : childPath + "/" + i;
                                WalkShape(childTargets[i].Offset, childTargets[i].ClassName, rotation, translation,
                                    nextChain, nextPath, ancestors, depth + 1);
                            }
                            return;
                        }

                        if (shapeClass == "hkpListShape")
                        {
                            if (!HasData(shapeOffset, 0x54)) return;
                            int childCount = (int)U(shapeOffset + 0x1C);
                            if (childCount < 0 || childCount > 10000 || !Local(shapeOffset + 0x18, out int childInfoArray)) return;
                            for (int i = 0; i < childCount; i++)
                            {
                                int infoOffset = childInfoArray + i * 16;
                                if (!HasData(infoOffset, 16) || !Global(infoOffset, out int child) || !cls.TryGetValue(child, out string childClass)) continue;
                                var node = new HkxShapeChainNode
                                {
                                    ClassName = shapeClass,
                                    ObjectOffset = shapeOffset,
                                    ChildIndex = i,
                                    CollisionFilterInfo = U(infoOffset + 4),
                                    ChildShapeSize = I(infoOffset + 8),
                                    NumChildShapes = I(infoOffset + 12)
                                };
                                var nextChain = new List<HkxShapeChainNode>(chain) { node };
                                string nextPath = childPath.Length == 0 ? i.ToString() : childPath + "/" + i;
                                WalkShape(child, childClass, rotation, translation, nextChain, nextPath, ancestors, depth + 1);
                            }
                            return;
                        }

                        if (shapeClass == "hkpSphereShape")
                        {
                            // hkSphereRepShape::radius is inherited by hkpSphereShape and is
                            // stored as a REAL at +0x10. hkpSphereShape::pad16 follows at +0x14.
                            // The latter is deliberately not treated as part of the radius.
                            if (!HasData(shapeOffset, 0x18)) return;
                            double radius = F(shapeOffset + 0x10);
                            if (double.IsNaN(radius) || double.IsInfinity(radius) || radius <= 0) return;
                            var preview = BuildSpherePreviewGeometry(radius);
                            var worldVertices = preview.Vertices.Select(v => Rotate(rotation, v) + translation).ToArray();
                            outp.Add(new HkxBody
                            {
                                // The preview tessellation is derived from the scalar sphere radius.
                                // It is never written back as a mesh or convex-vertices array.
                                Kind = "sphere", Name = childPath.Length == 0 ? bodyName : bodyName + "/" + childPath,
                                ChildPath = childPath, ShapeChain = new List<HkxShapeChainNode>(chain),
                                Verts = worldVertices, LocalVerts = preview.Vertices,
                                Tris = preview.Triangles,
                                Translation = translation, RotationMatrix = Flatten(rotation), RigidBody = rigidBody,
                                HavokBodyOffset = bodyOffset, HavokShapeOffset = shapeOffset,
                                ShapeType = shapeClass, SphereRadius = radius
                            });
                            return;
                        }

                        if (shapeClass == "hkpPlaneShape")
                        {
                            // ELF-backed Havok 5 registry: plane VECTOR4 +0x10, aabbCenter +0x20,
                            // aabbHalfExtents +0x30. VECTOR4.w on plane is retained as signed distance.
                            // The finite preview polygon is the plane/AABB intersection only.
                            if (!HasObjectData(shapeOffset, 0x40)) return;
                            var planeVector = new double[]
                            {
                                F(shapeOffset + 0x10), F(shapeOffset + 0x14),
                                F(shapeOffset + 0x18), F(shapeOffset + 0x1C)
                            };
                            var planeNormal = new Vec3(planeVector[0], planeVector[1], planeVector[2]);
                            double planeDistance = planeVector[3];
                            var aabbCenter = new Vec3(F(shapeOffset + 0x20), F(shapeOffset + 0x24), F(shapeOffset + 0x28));
                            var aabbHalfExtents = new Vec3(F(shapeOffset + 0x30), F(shapeOffset + 0x34), F(shapeOffset + 0x38));
                            if (!double.IsFinite(planeDistance) || planeNormal.Length < 1e-8 ||
                                !double.IsFinite(aabbCenter.X) || !double.IsFinite(aabbCenter.Y) || !double.IsFinite(aabbCenter.Z) ||
                                !double.IsFinite(aabbHalfExtents.X) || !double.IsFinite(aabbHalfExtents.Y) || !double.IsFinite(aabbHalfExtents.Z) ||
                                aabbHalfExtents.X <= 0 || aabbHalfExtents.Y <= 0 || aabbHalfExtents.Z <= 0) return;
                            var preview = BuildPlanePreviewGeometry(planeNormal, planeDistance, aabbCenter, aabbHalfExtents);
                            var worldVertices = preview.Vertices.Select(v => Rotate(rotation, v) + translation).ToArray();
                            var worldNormal = Rotate(rotation, planeNormal);
                            double worldDistance = planeDistance -
                                (worldNormal.X * translation.X + worldNormal.Y * translation.Y + worldNormal.Z * translation.Z);
                            outp.Add(new HkxBody
                            {
                                Kind = "plane", Name = childPath.Length == 0 ? bodyName : bodyName + "/" + childPath,
                                ChildPath = childPath, ShapeChain = new List<HkxShapeChainNode>(chain),
                                Verts = worldVertices, LocalVerts = preview.Vertices, Tris = preview.Triangles,
                                Translation = translation, RotationMatrix = Flatten(rotation), RigidBody = rigidBody,
                                HavokBodyOffset = bodyOffset, HavokShapeOffset = shapeOffset, ShapeType = shapeClass,
                                PlaneNormal = planeNormal, PlaneDistance = planeDistance,
                                PlaneAabbCenter = aabbCenter, PlaneAabbHalfExtents = aabbHalfExtents,
                                LocalPlanes = new[] { (planeNormal, planeDistance) },
                                Planes = new[] { (worldNormal, worldDistance) }
                            });
                            return;
                        }

                        if (shapeClass == "hkpMultiSphereShape")
                        {
                            // ELF-backed Havok 5 registry: numSpheres INT32 +0x10 and inline
                            // VECTOR4 sphere records beginning +0x20. Each record is center.xyz/radius.w.
                            if (!HasObjectData(shapeOffset, 0x20)) return;
                            int sphereCount = I(shapeOffset + 0x10);
                            if (sphereCount <= 0 || sphereCount > 512) return;
                            int vectorBytes = checked(sphereCount * 16);
                            if (!HasObjectData(shapeOffset, checked(0x20 + vectorBytes))) return;
                            var components = new (Vec3 Center, double Radius)[sphereCount];
                            for (int i = 0; i < sphereCount; i++)
                            {
                                int at = shapeOffset + 0x20 + i * 16;
                                var center = new Vec3(F(at), F(at + 4), F(at + 8));
                                double radius = F(at + 12);
                                if (!double.IsFinite(center.X) || !double.IsFinite(center.Y) || !double.IsFinite(center.Z) ||
                                    !double.IsFinite(radius) || radius <= 0) return;
                                components[i] = (center, radius);
                            }
                            var preview = BuildMultiSpherePreviewGeometry(components);
                            var worldVertices = preview.Vertices.Select(v => Rotate(rotation, v) + translation).ToArray();
                            outp.Add(new HkxBody
                            {
                                Kind = "multiSphere", Name = childPath.Length == 0 ? bodyName : bodyName + "/" + childPath,
                                ChildPath = childPath, ShapeChain = new List<HkxShapeChainNode>(chain),
                                Verts = worldVertices, LocalVerts = preview.Vertices, Tris = preview.Triangles,
                                Translation = translation, RotationMatrix = Flatten(rotation), RigidBody = rigidBody,
                                HavokBodyOffset = bodyOffset, HavokShapeOffset = shapeOffset, ShapeType = shapeClass,
                                MultiSphereComponents = components
                            });
                            return;
                        }

                        if (shapeClass == "hkpCapsuleShape")
                        {
                            // ELF-backed Havok 5 registry: hkpConvexShape::radius is REAL at +0x10;
                            // hkpCapsuleShape::vertexA and vertexB are VECTOR4 at +0x20 and +0x30.
                            // Endpoint W components are preserved in raw section bytes and are not spatial axes.
                            if (!HasData(shapeOffset, 0x40)) return;
                            double radius = F(shapeOffset + 0x10);
                            var vertexA = new Vec3(F(shapeOffset + 0x20), F(shapeOffset + 0x24), F(shapeOffset + 0x28));
                            var vertexB = new Vec3(F(shapeOffset + 0x30), F(shapeOffset + 0x34), F(shapeOffset + 0x38));
                            if (!double.IsFinite(radius) || radius <= 0 ||
                                !double.IsFinite(vertexA.X) || !double.IsFinite(vertexA.Y) || !double.IsFinite(vertexA.Z) ||
                                !double.IsFinite(vertexB.X) || !double.IsFinite(vertexB.Y) || !double.IsFinite(vertexB.Z)) return;
                            var preview = BuildCapsulePreviewGeometry(vertexA, vertexB, radius);
                            var worldVertices = preview.Vertices.Select(v => Rotate(rotation, v) + translation).ToArray();
                            outp.Add(new HkxBody
                            {
                                // The capsule preview is derived from its three authoritative shape values.
                                Kind = "capsule", Name = childPath.Length == 0 ? bodyName : bodyName + "/" + childPath,
                                ChildPath = childPath, ShapeChain = new List<HkxShapeChainNode>(chain),
                                Verts = worldVertices, LocalVerts = preview.Vertices, Tris = preview.Triangles,
                                Translation = translation, RotationMatrix = Flatten(rotation), RigidBody = rigidBody,
                                HavokBodyOffset = bodyOffset, HavokShapeOffset = shapeOffset,
                                ShapeType = shapeClass, CapsuleRadius = radius, CapsuleVertexA = vertexA, CapsuleVertexB = vertexB
                            });
                            return;
                        }

                        if (shapeClass == "hkpCylinderShape")
                        {
                            // ELF-backed Havok 5 registry: inherited convex radius +0x10;
                            // cylRadius +0x14, base-radius factor +0x18, endpoints +0x20/+0x30,
                            // perpendicular projection axes +0x40/+0x50. Preview geometry is derived only.
                            if (!HasData(shapeOffset, 0x60)) return;
                            double convexRadius = F(shapeOffset + 0x10);
                            double cylinderRadius = F(shapeOffset + 0x14);
                            double baseRadiusFactor = F(shapeOffset + 0x18);
                            var vertexA = new Vec3(F(shapeOffset + 0x20), F(shapeOffset + 0x24), F(shapeOffset + 0x28));
                            var vertexB = new Vec3(F(shapeOffset + 0x30), F(shapeOffset + 0x34), F(shapeOffset + 0x38));
                            var perpendicular1 = new Vec3(F(shapeOffset + 0x40), F(shapeOffset + 0x44), F(shapeOffset + 0x48));
                            var perpendicular2 = new Vec3(F(shapeOffset + 0x50), F(shapeOffset + 0x54), F(shapeOffset + 0x58));
                            if (!double.IsFinite(convexRadius) || convexRadius < 0 || !double.IsFinite(baseRadiusFactor) ||
                                !double.IsFinite(cylinderRadius) || cylinderRadius <= 0 ||
                                (vertexB - vertexA).Length < 1e-8) return;
                            var preview = BuildCylinderPreviewGeometry(vertexA, vertexB, cylinderRadius, perpendicular1, perpendicular2);
                            var worldVertices = preview.Vertices.Select(v => Rotate(rotation, v) + translation).ToArray();
                            outp.Add(new HkxBody
                            {
                                Kind = "cylinder", Name = childPath.Length == 0 ? bodyName : bodyName + "/" + childPath,
                                ChildPath = childPath, ShapeChain = new List<HkxShapeChainNode>(chain),
                                Verts = worldVertices, LocalVerts = preview.Vertices, Tris = preview.Triangles,
                                Translation = translation, RotationMatrix = Flatten(rotation), RigidBody = rigidBody,
                                HavokBodyOffset = bodyOffset, HavokShapeOffset = shapeOffset, ShapeType = shapeClass,
                                CylinderConvexRadius = convexRadius, CylinderRadius = cylinderRadius,
                                CylinderBaseRadiusFactorForHeightFieldCollisions = baseRadiusFactor,
                                CylinderVertexA = vertexA, CylinderVertexB = vertexB,
                                CylinderPerpendicular1 = perpendicular1, CylinderPerpendicular2 = perpendicular2
                            });
                            return;
                        }

                        if (shapeClass == "hkpTriangleShape")
                        {
                            // ELF-backed Havok 5 registry: inherited hkpConvexShape.radius at +0x10;
                            // weldingInfo +0x14, weldingType +0x16, isExtruded +0x17;
                            // vertexA/B/C VECTOR4 at +0x20/+0x30/+0x40, extrusion VECTOR4 at +0x50.
                            // This preview displays the authored base triangle only. Welding/extrusion
                            // metadata is retained explicitly and all W/padding bytes remain raw-only.
                            if (!HasData(shapeOffset, 0x60)) return;
                            double radius = F(shapeOffset + 0x10);
                            ushort weldingInfo = BE.U16(d, B0 + shapeOffset + 0x14);
                            byte weldingType = d[B0 + shapeOffset + 0x16];
                            byte isExtruded = d[B0 + shapeOffset + 0x17];
                            var vertexA = new Vec3(F(shapeOffset + 0x20), F(shapeOffset + 0x24), F(shapeOffset + 0x28));
                            var vertexB = new Vec3(F(shapeOffset + 0x30), F(shapeOffset + 0x34), F(shapeOffset + 0x38));
                            var vertexC = new Vec3(F(shapeOffset + 0x40), F(shapeOffset + 0x44), F(shapeOffset + 0x48));
                            var extrusion = new Vec3(F(shapeOffset + 0x50), F(shapeOffset + 0x54), F(shapeOffset + 0x58));
                            if (!double.IsFinite(radius) || radius < 0 ||
                                !double.IsFinite(vertexA.X) || !double.IsFinite(vertexA.Y) || !double.IsFinite(vertexA.Z) ||
                                !double.IsFinite(vertexB.X) || !double.IsFinite(vertexB.Y) || !double.IsFinite(vertexB.Z) ||
                                !double.IsFinite(vertexC.X) || !double.IsFinite(vertexC.Y) || !double.IsFinite(vertexC.Z) ||
                                Vec3.Cross(vertexB - vertexA, vertexC - vertexA).Length < 1e-8) return;
                            var localVertices = new[] { vertexA, vertexB, vertexC };
                            var worldVertices = localVertices.Select(v => Rotate(rotation, v) + translation).ToArray();
                            outp.Add(new HkxBody
                            {
                                Kind = "triangle", Name = childPath.Length == 0 ? bodyName : bodyName + "/" + childPath,
                                ChildPath = childPath, ShapeChain = new List<HkxShapeChainNode>(chain),
                                Verts = worldVertices, LocalVerts = localVertices, Tris = new[] { (0, 1, 2) },
                                Translation = translation, RotationMatrix = Flatten(rotation), RigidBody = rigidBody,
                                HavokBodyOffset = bodyOffset, HavokShapeOffset = shapeOffset, ShapeType = shapeClass,
                                TriangleRadius = radius, TriangleVertexA = vertexA, TriangleVertexB = vertexB,
                                TriangleVertexC = vertexC, TriangleWeldingInfo = weldingInfo,
                                TriangleWeldingType = weldingType, TriangleIsExtruded = isExtruded, TriangleExtrusion = extrusion
                            });
                            return;
                        }

                        if (shapeClass == "hkpBoxShape")
                        {
                            // hkpBoxShape::halfExtents is a VECTOR4 at byte offset 0x20.
                            // The xyz components define the local box; the fourth component is
                            // retained untouched in the source section and is not a spatial axis.
                            if (!HasData(shapeOffset, 0x30)) return;
                            var halfExtents = new Vec3(F(shapeOffset + 0x20), F(shapeOffset + 0x24), F(shapeOffset + 0x28));
                            if (double.IsNaN(halfExtents.X) || double.IsInfinity(halfExtents.X) || halfExtents.X <= 0 ||
                                double.IsNaN(halfExtents.Y) || double.IsInfinity(halfExtents.Y) || halfExtents.Y <= 0 ||
                                double.IsNaN(halfExtents.Z) || double.IsInfinity(halfExtents.Z) || halfExtents.Z <= 0)
                                return;

                            var localVertices = new[]
                            {
                                new Vec3(-halfExtents.X, -halfExtents.Y, -halfExtents.Z),
                                new Vec3( halfExtents.X, -halfExtents.Y, -halfExtents.Z),
                                new Vec3( halfExtents.X,  halfExtents.Y, -halfExtents.Z),
                                new Vec3(-halfExtents.X,  halfExtents.Y, -halfExtents.Z),
                                new Vec3(-halfExtents.X, -halfExtents.Y,  halfExtents.Z),
                                new Vec3( halfExtents.X, -halfExtents.Y,  halfExtents.Z),
                                new Vec3( halfExtents.X,  halfExtents.Y,  halfExtents.Z),
                                new Vec3(-halfExtents.X,  halfExtents.Y,  halfExtents.Z)
                            };
                            var worldVertices = localVertices.Select(v => Rotate(rotation, v) + translation).ToArray();
                            var localPlanes = new (Vec3 n, double d)[]
                            {
                                (new Vec3( 1, 0, 0), -halfExtents.X),
                                (new Vec3(-1, 0, 0), -halfExtents.X),
                                (new Vec3( 0, 1, 0), -halfExtents.Y),
                                (new Vec3( 0,-1, 0), -halfExtents.Y),
                                (new Vec3( 0, 0, 1), -halfExtents.Z),
                                (new Vec3( 0, 0,-1), -halfExtents.Z)
                            };
                            var worldPlanes = localPlanes.Select(p =>
                            {
                                var n = Rotate(rotation, p.n);
                                return (n, p.d - (n.X * translation.X + n.Y * translation.Y + n.Z * translation.Z));
                            }).ToArray();

                            outp.Add(new HkxBody
                            {
                                // A box is a convex leaf for viewing/preview, but it does not have
                                // convex-vertices arrays. The writer handles hkpBoxShape separately
                                // and refuses arbitrary vertex/plane edits rather than patching the
                                // wrong object layout.
                                Kind = "convex", Name = childPath.Length == 0 ? bodyName : bodyName + "/" + childPath,
                                ChildPath = childPath, ShapeChain = new List<HkxShapeChainNode>(chain),
                                Verts = worldVertices, LocalVerts = localVertices,
                                Translation = translation, RotationMatrix = Flatten(rotation), RigidBody = rigidBody,
                                HavokBodyOffset = bodyOffset, HavokShapeOffset = shapeOffset,
                                ShapeType = shapeClass, BoxHalfExtents = halfExtents,
                                Planes = worldPlanes, LocalPlanes = localPlanes
                            });
                            return;
                        }

                        if (shapeClass == "hkpConvexVerticesShape")
                        {
                            if (!HasData(shapeOffset, 0x60) || !Local(shapeOffset + 0x40, out int vertexData)) return;
                            int blockCount = (int)U(shapeOffset + 0x44), vertexCount = (int)U(shapeOffset + 0x4C);
                            if (blockCount < 0 || blockCount > 100000 || vertexCount < 0 || vertexCount > 400000 ||
                                (long)vertexData + blockCount * 48L > dataEnd) return;
                            var localVertices = new Vec3[vertexCount];
                            for (int block = 0; block < blockCount; block++)
                                for (int k = 0; k < 4; k++)
                                {
                                    int index = block * 4 + k;
                                    if (index >= vertexCount) continue;
                                    localVertices[index] = new Vec3(F(vertexData + block * 48 + 4 * k),
                                        F(vertexData + block * 48 + 16 + 4 * k), F(vertexData + block * 48 + 32 + 4 * k));
                                }
                            var worldVertices = new Vec3[vertexCount];
                            for (int i = 0; i < vertexCount; i++) worldVertices[i] = Rotate(rotation, localVertices[i]) + translation;

                            var localPlanes = new List<(Vec3 n, double d)>();
                            var worldPlanes = new List<(Vec3 n, double d)>();
                            int planeCount = (int)U(shapeOffset + 0x54);
                            if (planeCount > 0 && planeCount <= 100000 && Local(shapeOffset + 0x50, out int planeData) && (long)planeData + planeCount * 16L <= dataEnd)
                            {
                                for (int i = 0; i < planeCount; i++)
                                {
                                    var normal = new Vec3(F(planeData + i * 16), F(planeData + i * 16 + 4), F(planeData + i * 16 + 8));
                                    double distance = F(planeData + i * 16 + 12);
                                    var worldNormal = Rotate(rotation, normal);
                                    localPlanes.Add((normal, distance));
                                    worldPlanes.Add((worldNormal, distance - (worldNormal.X * translation.X + worldNormal.Y * translation.Y + worldNormal.Z * translation.Z)));
                                }
                            }

                            var body = new HkxBody
                            {
                                Kind = "convex", Name = childPath.Length == 0 ? bodyName : bodyName + "/" + childPath,
                                ChildPath = childPath, ShapeChain = new List<HkxShapeChainNode>(chain),
                                Verts = worldVertices, LocalVerts = localVertices,
                                Translation = translation, RotationMatrix = Flatten(rotation), RigidBody = rigidBody,
                                HavokBodyOffset = bodyOffset, HavokShapeOffset = shapeOffset,
                                HavokVerticesDataOffset = vertexData,
                                HavokPlanesDataOffset = loc.TryGetValue(shapeOffset + 0x50, out int pData) ? pData : 0,
                                ShapeType = shapeClass,
                                ShapeLocalAabbHalfExtents = new Vec3(F(shapeOffset + 0x20), F(shapeOffset + 0x24), F(shapeOffset + 0x28)),
                                ShapeLocalAabbCenter = new Vec3(F(shapeOffset + 0x30), F(shapeOffset + 0x34), F(shapeOffset + 0x38)),
                                ShapeConvexRadius = F(shapeOffset + 0x2C),
                                ShapeVertexBlockCount = U(shapeOffset + 0x44), ShapeVertexCapacityFlags = U(shapeOffset + 0x48),
                                ShapeVertexCount = U(shapeOffset + 0x4C), ShapePlaneCount = U(shapeOffset + 0x54),
                                ShapePlaneCapacityFlags = U(shapeOffset + 0x58),
                                Planes = worldPlanes.ToArray(), LocalPlanes = localPlanes.ToArray()
                            };
                            outp.Add(body);
                            return;
                        }

                        if (shapeClass == "hkpMoppBvTreeShape" || shapeClass == "hkpSimpleMeshShape")
                        {
                            int meshShapeOffset = shapeOffset;
                            string meshClass = shapeClass;
                            int moppCode = 0, moppData = 0, moppLength = 0;
                            uint moppCapacity = 0;
                            var moppHeader = Array.Empty<double>();
                            byte[] moppBytes = Array.Empty<byte>();
                            var nextChain = new List<HkxShapeChainNode>(chain);
                            if (shapeClass == "hkpMoppBvTreeShape")
                            {
                                nextChain.Add(new HkxShapeChainNode { ClassName = shapeClass, ObjectOffset = shapeOffset });
                                if (Global(shapeOffset + 0x10, out int mc) && cls.TryGetValue(mc, out string moppClass) && moppClass == "hkpMoppCode")
                                {
                                    moppCode = mc;
                                    if (Local(moppCode + 0x20, out int codeData))
                                    {
                                        moppData = codeData;
                                        uint codeSize = U(moppCode + 0x24);
                                        if (codeSize <= int.MaxValue) moppLength = (int)codeSize;
                                        moppCapacity = U(moppCode + 0x28);
                                        moppHeader = new[] { (double)F(moppCode + 0x10), F(moppCode + 0x14), F(moppCode + 0x18), F(moppCode + 0x1C) };
                                        if (moppLength >= 0 && (long)moppData + moppLength <= dataEnd)
                                        {
                                            moppBytes = new byte[moppLength];
                                            Buffer.BlockCopy(d, B0 + moppData, moppBytes, 0, moppLength);
                                        }
                                    }
                                }
                                if (!Global(shapeOffset + 0x34, out meshShapeOffset) || !cls.TryGetValue(meshShapeOffset, out meshClass) || meshClass != "hkpSimpleMeshShape") return;
                            }
                            if (!HasData(meshShapeOffset, 0x44) || !Local(meshShapeOffset + 0x18, out int vertexData) || !Local(meshShapeOffset + 0x24, out int triangleData)) return;
                            int vertexCount = (int)U(meshShapeOffset + 0x1C), triangleCount = (int)U(meshShapeOffset + 0x28);
                            uint materialCountRaw = U(meshShapeOffset + 0x34);
                            if (vertexCount < 0 || vertexCount > 1000000 || triangleCount < 0 || triangleCount > 2000000 ||
                                materialCountRaw > 2000000 || (long)vertexData + vertexCount * 16L > dataEnd ||
                                (long)triangleData + triangleCount * 16L > dataEnd) return;
                            int materialCount = (int)materialCountRaw, materialData = 0;
                            bool hasMaterialPointer = Local(meshShapeOffset + 0x30, out materialData);
                            if (materialCount > 0 && (!hasMaterialPointer ||
                                (long)materialData + materialCount > dataEnd)) return;
                            var materialIndices = new byte[materialCount];
                            for (int i = 0; i < materialCount; i++) materialIndices[i] = d[B0 + materialData + i];
                            var localVertices = new Vec3[vertexCount];
                            var worldVertices = new Vec3[vertexCount];
                            var vertexW = new double[vertexCount];
                            for (int i = 0; i < vertexCount; i++)
                            {
                                localVertices[i] = new Vec3(F(vertexData + i * 16), F(vertexData + i * 16 + 4), F(vertexData + i * 16 + 8));
                                vertexW[i] = F(vertexData + i * 16 + 12);
                                worldVertices[i] = Rotate(rotation, localVertices[i]) + translation;
                            }
                            var triangles = new (int, int, int)[triangleCount];
                            var triangleTrailing = new int[triangleCount];
                            for (int i = 0; i < triangleCount; i++)
                            {
                                triangles[i] = (I(triangleData + i * 16), I(triangleData + i * 16 + 4), I(triangleData + i * 16 + 8));
                                triangleTrailing[i] = I(triangleData + i * 16 + 12);
                            }
                            outp.Add(new HkxBody
                            {
                                Kind = "mesh", Name = childPath.Length == 0 ? bodyName : bodyName + "/" + childPath,
                                ChildPath = childPath, ShapeChain = nextChain,
                                Verts = worldVertices, LocalVerts = localVertices, Tris = triangles,
                                Translation = translation, RotationMatrix = Flatten(rotation), RigidBody = rigidBody,
                                HavokBodyOffset = bodyOffset, HavokShapeOffset = shapeOffset,
                                HavokChildShapeOffset = meshShapeOffset,
                                HavokMoppCodeOffset = moppCode, HavokMoppCodeDataOffset = moppData,
                                HavokMoppCodeByteLength = moppLength, HavokMoppCodeCapacityFlags = moppCapacity,
                                HavokMeshVerticesDataOffset = vertexData, HavokMeshTrianglesDataOffset = triangleData,
                                HavokMeshMaterialIndicesDataOffset = materialData,
                                MoppCodeHeaderValues = moppHeader, MoppCodeBytes = moppBytes,
                                ShapeType = shapeClass, ChildShapeType = meshClass,
                                MeshVertexCount = (uint)vertexCount, MeshTriangleCount = (uint)triangleCount,
                                MeshMaterialIndexCount = (uint)materialCount, MeshMaterialIndices = materialIndices,
                                MeshVertexW = vertexW, MeshTriangleTrailingData = triangleTrailing
                            });
                            return;
                        }
                    }
                    finally
                    {
                        ancestors.Remove(shapeOffset);
                    }
                }

                WalkShape(rootShapeOffset, rootShapeClass, bodyRotation, bodyTranslation,
                    new List<HkxShapeChainNode>(), "", new HashSet<int>(), 0);
            }
            return outp;
        }
    }
}
