#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Linq;
using Mdl2Hkx;
using Nautilus2027.Formats.Home;

namespace Nautilus2027.Formats
{
    /// <summary>
    /// Collision (.HKX) for the MDL / HKX tab, built on the mdl2hkx port (BackendProcess/Mdl2Hkx):
    /// box collision from a model with complexity presets, HKX read-back and walk tests, HKX to OBJ / GLB for viewing.
    /// </summary>
    public static class CollisionTools
    {
        /// <summary>Complexity presets, index 0 = complexity 1. UI defaults to preset 5 (As is / highest detail); preset 2 remains the in-game-verified lower-detail option.</summary>
        public static readonly string[] ComplexityNames =
        {
            "1 - Lowest", "2 - Simple (in-game verified)", "3 - Balanced", "4 - Detailed", "5 - As is (highest detail; slow)",
        };

        public sealed class SceneInfo
        {
            public string ScenePath;
            public Vec3? Spawn;
            /// <summary>The scene's collision HKX as found on disk, or null.</summary>
            public string CollisionPath;
            /// <summary>True when the scene's environment model is the file being converted.</summary>
            public bool MatchesModel;
        }

        // ------------------------------------------------------------------ .SCENE

        /// <summary>
        /// Look for a .SCENE beside the model (or up to three folders above) and read its spawn point and collision asset.
        /// A scene whose environment model has the same file name as the model wins.
        /// </summary>
        public static SceneInfo FindScene(string modelPath)
        {
            string dir = Path.GetDirectoryName(Path.GetFullPath(modelPath));
            string modelName = Path.GetFileName(modelPath);
            SceneInfo fallback = null;
            for (int level = 0; level < 4 && !string.IsNullOrEmpty(dir); level++, dir = Path.GetDirectoryName(dir))
            {
                IEnumerable<string> scenes;
                try { scenes = Directory.EnumerateFiles(dir, "*.scene", SearchOption.TopDirectoryOnly).ToList(); }
                catch (Exception) { continue; }
                foreach (var sp in scenes)
                {
                    var info = ReadScene(sp, modelName);
                    if (info == null) continue;
                    if (info.MatchesModel) return info;
                    if (fallback == null && info.Spawn.HasValue) fallback = info;
                }
            }
            return fallback;
        }

        private static SceneInfo ReadScene(string scenePath, string modelName)
        {
            XDocument doc;
            try { doc = XDocument.Load(scenePath); }
            catch (Exception) { return null; }
            XNamespace xsi = "http://www.w3.org/2001/XMLSchema-instance";
            var info = new SceneInfo { ScenePath = scenePath };
            foreach (var go in doc.Descendants().Where(e => e.Name.LocalName == "gameObject"))
            {
                if ((string)go.Attribute(xsi + "type") != "spawnPointType") continue;
                var tr = go.Elements().FirstOrDefault(e => e.Name.LocalName == "translate");
                var p = tr?.Value.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
                if (p != null && p.Length >= 3
                    && double.TryParse(p[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double x)
                    && double.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double y)
                    && double.TryParse(p[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double z))
                {
                    info.Spawn = new Vec3(x, y, z);
                    break;
                }
            }
            foreach (var asset in doc.Descendants().Where(e => e.Name.LocalName == "asset"))
            {
                string name = (string)asset.Attribute("name") ?? "", src = (string)asset.Attribute("source") ?? "";
                string rel = AssetRelativePath(src);
                if (rel == null) continue;
                if (string.Equals(Path.GetFileName(rel), modelName, StringComparison.OrdinalIgnoreCase)) info.MatchesModel = true;
                if (name.Equals("collision", StringComparison.OrdinalIgnoreCase) && info.CollisionPath == null)
                    info.CollisionPath = ModelConverter.FindHomeTexture(scenePath, rel);
            }
            return info;
        }

        /// <summary>"file:///resource_root/build/Environments/x/y.mdl" -> "Environments\x\y.mdl".</summary>
        private static string AssetRelativePath(string src)
        {
            if (string.IsNullOrWhiteSpace(src)) return null;
            string s = src.Replace('/', '\\');
            int i = s.IndexOf("resource_root\\", StringComparison.OrdinalIgnoreCase);
            if (i >= 0) s = s.Substring(i + "resource_root\\".Length);
            if (s.StartsWith("build\\", StringComparison.OrdinalIgnoreCase)) s = s.Substring("build\\".Length);
            return s.TrimStart('\\');
        }

        // ------------------------------------------------------------------ input meshes

        /// <summary>Meshes for the converter from an MDL, or from a GLB / FBX / OBJ through the model importers.</summary>
        public static List<CollisionMesh> MeshesFrom(string input, out string sceneSearchPath, List<string> notes)
        {
            sceneSearchPath = input;
            string ext = Path.GetExtension(input).ToLowerInvariant();
            if (ext == ".mdl")
                return CollisionMesh.FromMdl(MdlModel.Load(input));

            var doc = ModelConverter.LoadSource(input);
            notes.AddRange(doc.Notes.Where(n => !n.StartsWith("texture", StringComparison.OrdinalIgnoreCase)));
            // a GLB exported from an MDL remembers where that MDL was: look for its scene there
            string sidecar = ModelConverter.SidecarPath(input);
            if (File.Exists(sidecar))
            {
                var meta = HmRoundTrip.Parse<HomeMetaModel>(File.ReadAllText(sidecar));
                if (meta?.SourceMdl != null && File.Exists(meta.SourceMdl)) sceneSearchPath = meta.SourceMdl;
            }
            uint hDefault = HmCore.HashName("default"), hEmissive = HmCore.HashName("emissive");
            var outp = new List<CollisionMesh>();
            int index = 0;
            foreach (var part in doc.Collect("full"))
            {
                var sm = part.Material >= 0 && part.Material < doc.Materials.Count ? doc.Materials[part.Material] : null;
                var cm = new CollisionMesh
                {
                    Index = index++,
                    Positions = part.P.Select(v => new Vec3(v.X, v.Y, v.Z)).ToArray(),
                    Triangles = part.Tris.Select(t => (t[0], t[1], t[2])).ToList(),
                    MaterialType = hDefault,
                };
                if (sm != null)
                {
                    var home = HmRoundTrip.Parse<HomeMetaMaterial>(sm.HomeJson);
                    if (home != null) cm.MaterialType = home.Type;
                    else if (sm.Textures.ContainsKey("emissiveMap") && !sm.Textures.ContainsKey("colourMap")) cm.MaterialType = hEmissive;
                    cm.Names.Add(sm.Name);
                    foreach (var kv in sm.Textures)
                        if (kv.Value >= 0 && kv.Value < doc.Images.Count)
                            cm.Names.Add(doc.Images[kv.Value].FileName ?? doc.Images[kv.Value].Name);
                    if (sm.Textures.TryGetValue("colourMap", out int ci) && ci < doc.Images.Count)
                        cm.ColourTexture = doc.Images[ci].FileName ?? doc.Images[ci].Name;
                }
                cm.Names.Add(part.Name);
                outp.Add(cm);
            }
            return outp;
        }

        // ------------------------------------------------------------------ model -> HKX

        /// <summary>Box collision for a model. Writes OUTPUT\NAME.HKX and NAME_report.txt. Null = skipped (exists).</summary>
        public static ModelConverter.Result ToHkx(string input, string outputDir, OverwriteBehavior overwrite, int complexity)
        {
            complexity = Math.Clamp(complexity, 1, 5);
            var notes = new List<string>();
            var meshes = MeshesFrom(input, out string sceneSearch, notes);
            var s = ConversionSettings.Preset(complexity);
            var scene = FindScene(sceneSearch);
            if (scene?.Spawn != null) s.Spawn = scene.Spawn;

            // memory / time guard (docs/04 section 3)
            var pts = meshes.SelectMany(m => m.Positions).ToList();
            if (pts.Count == 0) throw new InvalidDataException("The model has no geometry.");
            double voxels = 1;
            for (int a = 0; a < 3; a++) voxels *= Math.Ceiling((pts.Max(p => p[a]) - pts.Min(p => p[a])) / s.Voxel + 6);
            if (voxels > 450e6)
                throw new NotSupportedException($"at complexity {complexity} this model needs about {voxels / 1e6:N0} M voxels, which is too much memory - choose a lower complexity");
            if (voxels > 150e6) notes.Add($"large job: about {voxels / 1e6:N0} M voxels at this complexity (needs several GB of memory)");

            string name = Path.GetFileNameWithoutExtension(input).ToUpperInvariant();
            Directory.CreateDirectory(outputDir);
            string outName = ModelConverter.ReserveName(name, n => Path.Combine(outputDir, n + ".HKX"), overwrite, out bool renamed);
            if (outName == null)
                return null;
            string outPath = Path.Combine(outputDir, outName + ".HKX");

            ConversionResult R;
            try { R = Converter.Run(meshes, s); }
            catch (OutOfMemoryException) { throw new InvalidOperationException($"ran out of memory at complexity {complexity}; choose a lower complexity"); }
            if (R.Boxes.Count + R.EdgeWalls.Count == 0)
                throw new InvalidDataException("no collision boxes were produced (nothing reachable from the spawn?)");
            var bytes = Converter.BuildChecked(R);
            File.WriteAllBytes(outPath, bytes);
            File.WriteAllText(Path.Combine(outputDir, outName + "_report.txt"), R.ReportText(), new UTF8Encoding(false));

            var r = new ModelConverter.Result
            {
                OutputPath = outPath,
                Renamed = renamed,
                Summary = $"{R.Boxes.Count} boxes + {R.EdgeWalls.Count} edge walls, {bytes.Length:N0} bytes, {ComplexityNames[complexity - 1]}, read-back OK",
            };
            r.Details.Add(scene?.Spawn != null
                ? $"spawn {scene.Spawn.Value} from {Path.GetFileName(scene.ScenePath)}"
                : "no .SCENE with a spawn point found near the model: started from the largest floor (put the MDL in its extracted scene folder to use the real spawn)");
            if (!double.IsNaN(R.MainFloor)) r.Details.Add($"main floor level {R.MainFloor:0.000} m");
            var skipped = R.Meshes.Where(m => m.Decision != "kept").ToList();
            if (skipped.Count > 0)
                r.Details.Add($"left out {skipped.Count} mesh(es): " + string.Join(", ", skipped.GroupBy(m => m.Decision).Select(g => $"{g.Count()} {g.Key}")));
            r.Details.AddRange(notes);
            r.Details.AddRange(R.Log.Select(l => "step: " + l));

            if (s.Spawn.HasValue)
            {
                try
                {
                    var wr = WalkTest.Run(HkxReader.Read(bytes), s.Spawn.Value);
                    r.Details.Add("walk test (new): " + wr + (wr.FallOffPoints > 0 ? "  <- there are places to walk off into a hole" : ""));
                    if (scene?.CollisionPath != null && File.Exists(scene.CollisionPath)
                        && !string.Equals(Path.GetFullPath(scene.CollisionPath), Path.GetFullPath(outPath), StringComparison.OrdinalIgnoreCase))
                    {
                        var wo = WalkTest.Run(HkxReader.Read(File.ReadAllBytes(scene.CollisionPath)), s.Spawn.Value);
                        r.Details.Add($"walk test (original {Path.GetFileName(scene.CollisionPath)}): {wo}");
                    }
                }
                catch (Exception ex)
                {
                    r.Details.Add("walk test could not run: " + ex.Message);
                }
            }
            r.Details.Add($"full report: {Path.Combine(outputDir, outName + "_report.txt")}");
            return r;
        }

        // ------------------------------------------------------------------ HKX -> viewable mesh

        /// <summary>One flat-shaded mesh of every body in a collision HKX (boxes, Sony's hulls and meshes).</summary>
        public static ExportScene SceneFromHkx(string name, List<HkxBody> bodies, out int triangles)
        {
            var P = new List<float>();
            var N = new List<float>();
            var T = new List<int>();
            foreach (var b in bodies)
                foreach (var (i0, i1, i2) in b.SurfaceTriangles())
                {
                    if (i0 < 0 || i1 < 0 || i2 < 0 || i0 >= b.Verts.Length || i1 >= b.Verts.Length || i2 >= b.Verts.Length) continue;
                    Vec3 a = b.Verts[i0], c = b.Verts[i1], d = b.Verts[i2];
                    var n = Vec3.Cross(c - a, d - a);
                    double l = n.Length;
                    if (l < 1e-12) continue;
                    n = n * (1 / l);
                    foreach (var v in new[] { a, c, d })
                    {
                        T.Add(P.Count / 3);
                        P.Add((float)v.X); P.Add((float)v.Y); P.Add((float)v.Z);
                        N.Add((float)n.X); N.Add((float)n.Y); N.Add((float)n.Z);
                    }
                }
            triangles = T.Count / 3;
            var mesh = new ExportMesh { Name = name, Material = -1, P = P.ToArray(), N = N.ToArray(), UV = new float[P.Count / 3 * 2], Tris = T.ToArray() };
            return new ExportScene { Name = name, Meshes = { mesh } };
        }

        // ------------------------------------------------------------------ inspect

        /// <summary>
        /// Detailed, read-only inspection for both supported serialization generations.
        /// Structural reflection is reported before geometry so a legacy file still gives a useful
        /// report when the Home-5 geometry reader cannot consume it.
        /// </summary>
        public static void DescribeHkx(StringBuilder sb, string path, byte[] bytes)
        {
            HkxCollisionDocument document = null;
            try
            {
                document = HkxCollisionJson.ReadDocument(bytes, path);
                AppendHkxReflectionInspection(sb, document);
            }
            catch (Exception ex)
            {
                sb.AppendLine($"     Structural inspection: could not complete ({ex.GetType().Name}: {ex.Message})");
                sb.AppendLine("     Geometry inspection will still be attempted independently.");
            }

            string detectedContentsVersion = document?.Packfile?.ContentsVersion;
            if (string.IsNullOrWhiteSpace(detectedContentsVersion))
            {
                // A failed rich reflection decode must not cause a structurally valid legacy
                // packfile to fall through into the Home 5 geometry reader.
                try { detectedContentsVersion = HkxPackfile.Read(bytes).ContentsVersion; }
                catch { /* the structural header failure is already reported by ModelConverter */ }
            }
            bool legacy33 = string.Equals(detectedContentsVersion, "Havok-3.3.0-b2", StringComparison.Ordinal);
            if (legacy33)
            {
                if (document != null)
                    AppendLegacy33GeometryInspection(sb, document);
                else
                    sb.AppendLine("     Legacy 3.3 geometry inspection: the packfile profile was detected, but the bounded legacy reflection/geometry document could not be built. Home 5 geometry decoding was intentionally skipped.");
                return;
            }

            List<HkxBody> bodies;
            try { bodies = HkxReader.Read(bytes); }
            catch (Exception ex)
            {
                sb.AppendLine($"     Home collision geometry: could not decode ({ex.GetType().Name}: {ex.Message})");
                if (document != null)
                    sb.AppendLine($"     Geometry status: {document.GeometryDecodeStatus}");
                return;
            }

            int convex = bodies.Count(b => b.Kind == "convex"), mesh = bodies.Count(b => b.Kind == "mesh");
            int boxes = bodies.Count(b => b.Kind == "convex" && b.Verts.Length == 8 && Enumerable.Range(0, 3).All(a => b.Verts.Select(v => Math.Round(v[a], 4)).Distinct().Count() == 2));
            sb.AppendLine($"     Home collision bodies: {bodies.Count} ({convex} convex, of which {boxes} axis-aligned boxes; {mesh} triangle mesh{(mesh == 1 ? "" : "es")} with {bodies.Where(b => b.Kind == "mesh").Sum(b => b.Tris.Length):N0} triangles)");
            var all = bodies.SelectMany(b => b.Verts).ToList();
            if (all.Count > 0)
                sb.AppendLine($"     Home world bounds: x {all.Min(v => v.X):0.00} .. {all.Max(v => v.X):0.00}, y {all.Min(v => v.Y):0.00} .. {all.Max(v => v.Y):0.00}, z {all.Min(v => v.Z):0.00} .. {all.Max(v => v.Z):0.00}");
            var scene = FindScene(path);
            if (scene?.Spawn != null && bodies.Count > 0)
            {
                try { sb.AppendLine($"     Walk test from the {Path.GetFileName(scene.ScenePath)} spawn: {WalkTest.Run(bodies, scene.Spawn.Value)}"); }
                catch (Exception ex) { sb.AppendLine($"     Walk test could not run: {ex.Message}"); }
            }
        }

        private static void AppendHkxReflectionInspection(StringBuilder sb, HkxCollisionDocument document)
        {
            var packfile = document?.Packfile;
            if (packfile == null) return;
            bool legacy33 = string.Equals(packfile.ContentsVersion, "Havok-3.3.0-b2", StringComparison.Ordinal);
            bool home50 = string.Equals(packfile.ContentsVersion, "Havok-5.0.0-r1", StringComparison.Ordinal);
            string profile = legacy33 ? "Legacy Havok 3.3.0-b2" : home50 ? "PlayStation Home Havok 5.0.0-r1" : "Unclassified Havok profile";
            sb.AppendLine($"     Inspect profile: {profile}");
            sb.AppendLine($"     Serialization ABI: {packfile.PointerSize}-byte pointers, {packfile.ByteOrder}, {packfile.FileVersion}; root={packfile.RootClassName ?? "?"}");

            if (legacy33)
            {
                sb.AppendLine("     DWARF cross-check: HubPS3 designers (GNU C++ 4.0.2 / CELL 4.1.x, DWARF2, 4-byte pointers) confirms hkClass=36 B, hkClassMember=20 B, hkClassEnum=12 B and enum item=8 B.");
                sb.AppendLine("     Legacy hkClass: name +0, parent +4, objectSize +8, interfaceCount +12, enums +16/count +20, members +24/count +28, defaults +32; no attributes/flags/describedVersion fields.");
                sb.AppendLine("     Legacy hkClassMember: name +0, class +4, enum +8, type +12, subtype +13, cArraySize +14, flags +16, offset +18; no attributes pointer (20-byte record).");
                sb.AppendLine("     Legacy hkClassEnum: name +0, items +4, itemCount +8 (12-byte record); enum item is 8 bytes.");
                sb.AppendLine("     Legacy member type range: 0..28; 29 is TYPE_MAX (not CSTRING). Type 29+ is treated as unknown/reserved for this profile.");
                sb.AppendLine("     hkMotionState DWARF layout (176 B): transform +0/64, sweptTransform +64/80, deltaAngle +144/16, objectRadius +160, maxLinearVelocity float +164, maxAngularVelocity float +168, deactivationClass uint16 +172, deactivationCounter uint16 +174.");
                sb.AppendLine("     Auxiliary hkRigidBodyCinfo ABI (192 B; constructor/configuration structure, not proof of an on-disk hkRigidBody layout): filterInfo +0, shape pointer +4, response +8, callback delay +10, position +16, rotation +32, linear/angular velocity +48/+64, inertia +80, centreOfMass +128, mass +144, damping/friction/restitution +148..+160, velocity limits +164/+168, penetration +172, motion/deactivation/solver/quality enums +176..+179, autoRemoveLevel +180.");
                sb.AppendLine("     hkRigidBodyCinfo::SolverDeactivation values: INVALID=0, OFF=1, LOW=2, MEDIUM=3, HIGH=4, MAX=5.");
                sb.AppendLine("     Legacy DWARF enum hints: hkMotion::MotionType INVALID=0, DYNAMIC=1, SPHERE_INERTIA=2, STABILIZED_SPHERE_INERTIA=3, BOX_INERTIA=4, STABILIZED_BOX_INERTIA=5, KEYFRAMED=6, FIXED=7, THIN_BOX_INERTIA=8, MAX_ID=9; hkCollidableQualityType INVALID=0, FIXED=1, KEYFRAMED=2, DEBRIS=3, MOVING=4, CRITICAL=5, BULLET=6, USER=7, MAX=8; hkMaterial::ResponseType INVALID=0, SIMPLE_CONTACT=1, REPORTING=2, NONE=3, MAX_ID=4.");
            }
            else if (home50)
            {
                sb.AppendLine("     DWARF cross-check: Home Developer Package 1.82.09 (GNU C++ 4.1.1 / SDK420, DWARF2, 4-byte pointers) confirms hkClass=48 B, hkClassMember=24 B, hkClassEnum=20 B and enum item=8 B.");
                sb.AppendLine("     Home hkClass: legacy common fields through defaults +32, then attributes +36, flags +40, describedVersion +44 (48-byte record).");
                sb.AppendLine("     Home hkClassMember: common 20-byte prefix plus attributes pointer +20 (24-byte record); member flags +16 and member offset +18.");
                sb.AppendLine("     Home hkClassEnum: name +0, items +4, itemCount +8, attributes +12, flags +16 (20-byte record); enum item is 8 bytes.");
                sb.AppendLine("     Home member type range: 0..31; 29=CSTRING, 30=ULONG, 31=FLAGS, 32=TYPE_MAX. Do not decode these codes using the legacy 3.3 table.");
                sb.AppendLine("     hkMotionState DWARF layout (176 B): transform +0/64, sweptTransform +64/80, deltaAngle +144/16, objectRadius +160, linearDamping +164, angularDamping +168, packed UFloat8 maxLinearVelocity +172, maxAngularVelocity +173, deactivationClass uint8 +174, pad +175.");
                sb.AppendLine("     EDGE CASE: hkMotionState is 176 B in both builds, but fields +164..+175 are semantically incompatible. Never decode/copy those bytes across profiles using size alone.");
                sb.AppendLine("     Auxiliary hkpRigidBodyCinfo ABI (192 B; constructor/configuration structure): common physics fields align with the legacy cinfo through autoRemoveLevel +180; Home additionally has numUserDatasInContactPointProperties +181 and forceCollideOntoPpu +182, then 9 bytes of padding. Do not treat this cinfo as the serialized rigid-body object layout.");
                sb.AppendLine("     hkpRigidBodyCinfo::SolverDeactivation values: INVALID=0, OFF=1, LOW=2, MEDIUM=3, HIGH=4, MAX=5.");
                sb.AppendLine("     Home DWARF enum hints: hkpCollidableQualityType INVALID=0, FIXED=1, KEYFRAMED=2, DEBRIS=3, MOVING=4, CRITICAL=5, BULLET=6, USER=7, CHARACTER=8, KEYFRAMED_REPORTING=9, MAX=10; hkpMaterial::ResponseType INVALID=0, SIMPLE_CONTACT=1, REPORTING=2, NONE=3, MAX_ID=4.");
            }
            else
            {
                sb.AppendLine("     DWARF ABI note: no exact profile match; Havok-specific field offsets are not inferred from either supplied debug build.");
            }

            var objects = packfile.VirtualObjects ?? new List<HkxJsonObjectRecord>();
            var schemas = packfile.ClassSchemas ?? new List<HkxJsonClassSchema>();
            var schemaByName = schemas.Where(c => !string.IsNullOrWhiteSpace(c.Name))
                .GroupBy(c => c.Name, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            int decodedFieldCount = objects.Sum(o => EnumerateHkxInspectFields(o.DecodedFields).Count());
            int objectsWithDecodedFields = objects.Count(o => EnumerateHkxInspectFields(o.DecodedFields).Any());
            int warnings = schemas.Count(c => !string.IsNullOrWhiteSpace(c.SchemaWarning));
            int noSchemaObjects = objects.Where(o => !string.IsNullOrWhiteSpace(o.ClassName))
                .Select(o => o.ClassName).Distinct(StringComparer.Ordinal).Count(n => !schemaByName.ContainsKey(n));
            sb.AppendLine($"     Reflection: {schemas.Count} class schema(s), {packfile.EnumSchemas?.Count ?? 0} enum(s), {objects.Count} virtual object(s), {decodedFieldCount:N0} decoded field value(s), including nested values, across {objectsWithDecodedFields:N0} objects.");
            if (!string.IsNullOrWhiteSpace(packfile.FieldSchemaSource))
                sb.AppendLine($"     Reflection source: {packfile.FieldSchemaSource}");
            if (!string.IsNullOrWhiteSpace(packfile.FieldSchemaStatus))
                sb.AppendLine($"     Reflection status: {ClipHkxInspect(packfile.FieldSchemaStatus, 360)}");
            sb.AppendLine($"     Fixups: {packfile.LocalFixups?.Count ?? 0:N0} local, {packfile.GlobalFixups?.Count ?? 0:N0} global, {packfile.VirtualFixups?.Count ?? 0:N0} virtual; class-name records={packfile.ClassNameRecords?.Count ?? 0:N0}; strings={packfile.Strings?.Count ?? 0:N0}.");

            var classCounts = objects.Where(o => !string.IsNullOrWhiteSpace(o.ClassName))
                .GroupBy(o => o.ClassName, StringComparer.Ordinal)
                .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal).ToList();
            if (classCounts.Count > 0)
            {
                sb.AppendLine("     Object inventory (most common):");
                foreach (var group in classCounts.Take(16))
                    sb.AppendLine($"       {group.Key}: {group.Count()}");
            }

            string[] priorityClasses =
            {
                "hkPhysicsData", "hkpPhysicsData", "hkPhysicsSystem", "hkpPhysicsSystem",
                "hkRigidBody", "hkpRigidBody", "hkWorldObject", "hkpWorldObject",
                "hkMotionState", "hkFixedRigidMotion", "hkpFixedRigidMotion",
                "hkRigidBodyCinfo", "hkpRigidBodyCinfo", "hkWorld", "hkpWorld",
                "hkConstraintInstance", "hkpConstraintInstance", "hkConstraintData", "hkpConstraintData",
                "hkpBallAndSocketConstraintData", "hkpHingeConstraintData", "hkpLimitedHingeConstraintData",
                "hkpRagdollConstraintData", "hkpPrismaticConstraintData", "hkpStiffSpringConstraintData",
                "hkpBreakableConstraintData", "hkpMalleableConstraintData", "hkpGenericConstraintData",
                "hkpConstraintAtom", "hkpModifierConstraintAtom", "hkpConstraintMotor",
                "hkShape", "hkpShape", "hkConvexVerticesShape", "hkpConvexVerticesShape",
                "hkSimpleMeshShape", "hkpSimpleMeshShape", "hkMoppBvTreeShape", "hkpMoppBvTreeShape",
                "hkpStorageMeshShape", "hkpExtendedMeshShape", "hkpStorageExtendedMeshShape", "hkpMeshShape",
                "hkpPackedConvexVerticesShape", "hkpConvexListShape", "hkpConvexTransformShape", "hkpConvexTranslateShape",
                "hkBoxShape", "hkpBoxShape", "hkSphereShape", "hkpSphereShape", "hkpCapsuleShape",
                "hkpCylinderShape", "hkpTriangleShape", "hkpPlaneShape", "hkpMultiSphereShape",
                "hkListShape", "hkpListShape", "hkTransformShape", "hkpTransformShape",
                "hkpShapeCollection", "hkpSingleShapeContainer", "hkpPhantom", "hkpShapePhantom",
                "hkpAction", "hkpUnaryAction", "hkpBinaryAction", "hkpArrayAction", "hkpMotorAction",
                "hkxScene", "hkxEnvironment", "hkRootLevelContainer"
            };
            int printedSchemas = 0;
            var printedSchemaNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (string className in priorityClasses.Distinct(StringComparer.Ordinal))
            {
                if (!schemaByName.TryGetValue(className, out var schema)) continue;
                int objectCount = objects.Count(o => string.Equals(o.ClassName, className, StringComparison.Ordinal));
                sb.AppendLine($"     Type {schema.Name}: size={schema.ObjectSize} B, parent={schema.ParentClassName ?? "(none/unknown)"}, members={schema.Members?.Count ?? 0}/{schema.DeclaredMemberCount}, source={schema.Origin ?? "unknown"}, instances={objectCount}.");
                if (!string.IsNullOrWhiteSpace(schema.SchemaWarning))
                    sb.AppendLine($"       WARNING: {schema.SchemaWarning}");
                foreach (var member in (schema.Members ?? new List<HkxJsonClassMemberSchema>()).OrderBy(m => m.Offset).ThenBy(m => m.Index).Take(28))
                {
                    string subtype = member.SubTypeCode != 0 ? $"<{member.SubType}>" : "";
                    string reference = !string.IsNullOrWhiteSpace(member.ClassReferenceName) ? $" -> {member.ClassReferenceName}" :
                        !string.IsNullOrWhiteSpace(member.LegacyEnumReferenceName) ? $" enum {member.LegacyEnumReferenceName}" : "";
                    sb.AppendLine($"       +0x{member.Offset:X4} {member.Name}: {member.Type}{subtype} (code {member.TypeCode}/{member.SubTypeCode}, flags 0x{member.Flags:X4}){reference}");
                }
                if ((schema.Members?.Count ?? 0) > 28)
                    sb.AppendLine($"       ... {schema.Members.Count - 28} more declared members");
                printedSchemaNames.Add(schema.Name);
                printedSchemas++;
            }
            if (printedSchemas == 0)
                sb.AppendLine("     Key type schemas: none of the known physics/shape/container types were resolved for this file; use the object inventory and raw section data.");

            // Also expose schemas for classes actually instantiated in this file, not just the
            // fixed list of familiar Havok physics types. This is especially useful for old Home
            // content with exporter-specific hkx* classes or generation-specific shape wrappers.
            var additionalSchemaGroups = classCounts
                .Where(g => !printedSchemaNames.Contains(g.Key) && schemaByName.ContainsKey(g.Key))
                .Take(20).ToList();
            foreach (var group in additionalSchemaGroups)
            {
                var schema = schemaByName[group.Key];
                sb.AppendLine($"     File-specific type {schema.Name}: size={schema.ObjectSize} B, parent={schema.ParentClassName ?? "(none/unknown)"}, members={schema.Members?.Count ?? 0}/{schema.DeclaredMemberCount}, source={schema.Origin ?? "unknown"}, instances={group.Count()}.");
                foreach (var member in (schema.Members ?? new List<HkxJsonClassMemberSchema>()).OrderBy(m => m.Offset).ThenBy(m => m.Index).Take(20))
                {
                    string subtype = member.SubTypeCode != 0 ? $"<{member.SubType}>" : "";
                    string reference = !string.IsNullOrWhiteSpace(member.ClassReferenceName) ? $" -> {member.ClassReferenceName}" :
                        !string.IsNullOrWhiteSpace(member.LegacyEnumReferenceName) ? $" enum {member.LegacyEnumReferenceName}" : "";
                    sb.AppendLine($"       +0x{member.Offset:X4} {member.Name}: {member.Type}{subtype} (code {member.TypeCode}/{member.SubTypeCode}, flags 0x{member.Flags:X4}){reference}");
                }
                if ((schema.Members?.Count ?? 0) > 20)
                    sb.AppendLine($"       ... {schema.Members.Count - 20} more declared members");
                printedSchemaNames.Add(schema.Name);
            }
            int additionalSchemaCount = classCounts.Count(g => schemaByName.ContainsKey(g.Key) && !printedSchemaNames.Contains(g.Key));
            if (additionalSchemaCount > 0)
                sb.AppendLine($"     Additional instantiated class schemas omitted from this text report: {additionalSchemaCount} (full schemas remain available in the JSON inspect document).");
            int attributedMembers = schemas.Sum(c => (c.Members ?? new List<HkxJsonClassMemberSchema>()).Count(m => m.AttributesOffset >= 0));
            if (attributedMembers > 0)
                sb.AppendLine($"     Reflection extensions: {attributedMembers} member(s) have linked custom-attribute records in the Home hkClassMember extension area.");

            var noSchemaNames = objects.Where(o => !string.IsNullOrWhiteSpace(o.ClassName))
                .Select(o => o.ClassName).Distinct(StringComparer.Ordinal)
                .Where(n => !schemaByName.ContainsKey(n)).OrderBy(n => n, StringComparer.Ordinal).Take(16).ToList();
            if (noSchemaObjects > 0)
                sb.AppendLine($"     Schema coverage gap: {noSchemaObjects} distinct object class(es) have no field schema. Examples: {string.Join(", ", noSchemaNames)}.");

            if (warnings > 0)
            {
                sb.AppendLine($"     Reflection warnings ({warnings}):");
                foreach (var schema in schemas.Where(c => !string.IsNullOrWhiteSpace(c.SchemaWarning)).Take(12))
                    sb.AppendLine($"       {schema.Name}: {schema.SchemaWarning}");
            }

            int truncatedArrays = 0, unknownTypeFields = 0, reservedTypeFields = 0, unresolvedValues = 0;
            var allDecodedFields = objects.SelectMany(o => EnumerateHkxInspectFields(o.DecodedFields)).ToList();
            var objectFieldBoundsWarnings = allDecodedFields.Where(f =>
                (f.DecodeWarning ?? "").StartsWith("OBJECT_FIELD_BOUNDS:", StringComparison.Ordinal) ||
                (f.DecodeWarning ?? "").StartsWith("ARRAY_HEADER_OBJECT_BOUNDS:", StringComparison.Ordinal)).ToList();
            var flagsStorageWarnings = allDecodedFields.Where(f =>
                (f.DecodeWarning ?? "").StartsWith("FLAGS_STORAGE_UNKNOWN:", StringComparison.Ordinal)).ToList();
            foreach (var field in allDecodedFields)
            {
                if (field.ElementsTruncated) truncatedArrays++;
                if ((field.Type ?? "").StartsWith("UNKNOWN_", StringComparison.Ordinal)) unknownTypeFields++;
                if ((legacy33 && field.TypeCode >= 29) || (home50 && field.TypeCode >= 32)) reservedTypeFields++;
                if ((field.ValueText ?? "").IndexOf("unresolved", StringComparison.OrdinalIgnoreCase) >= 0) unresolvedValues++;
            }

            // Arrays need more detailed reporting than ElementsTruncated alone: an array can
            // be incomplete without being truncated (unknown stride, unresolved fixup, or a
            // header/data pointer outside the payload). DecodeWarning is runtime-only and does
            // not alter schema-13 JSON or semantic write-back identity.
            var arrayFields = allDecodedFields.Where(f => f.TypeCode == 22 || f.TypeCode == 23 || f.TypeCode == 26 || f.TypeCode == 27).ToList();
            int arraysWithKnownCount = arrayFields.Count(f => f.ElementCount.HasValue);
            int arraysWithDecodedElements = arrayFields.Count(f => f.ElementsDecodedCount > 0);
            int arraysWithNonEmptyCountButNoElements = arrayFields.Count(f => f.ElementCount.GetValueOrDefault() > 0 && f.ElementsDecodedCount == 0);
            int arraysWithDecodeWarnings = arrayFields.Count(f => !string.IsNullOrWhiteSpace(f.DecodeWarning));
            // The high-bit/low-30-bit capacity convention is used by the verified Home hkArray
            // writer (type 22). Do not apply that assumption to Havok 3.3 or other array kinds.
            int capacityBelowCount = home50 ? arrayFields.Count(f => f.TypeCode == 22 && f.ElementCount.HasValue && f.CapacityFlags.HasValue &&
                (f.CapacityFlags.Value & 0x3FFFFFFFu) < f.ElementCount.Value) : 0;
            sb.AppendLine($"     Array inspection: {arrayFields.Count:N0} array field(s); {arraysWithKnownCount:N0} have a readable count, {arraysWithDecodedElements:N0} expanded at least one element, {arraysWithNonEmptyCountButNoElements:N0} declare elements but have none expanded, {truncatedArrays:N0} are sample/payload truncated, {arraysWithDecodeWarnings:N0} carry a specific decode warning.");
            if (capacityBelowCount > 0)
            {
                sb.AppendLine($"     HOME hkArray CAPACITY WARNING: {capacityBelowCount} type-22 hkArray field(s) declare more live elements than the encoded capacity (capacity word masked with 0x3FFFFFFF).");
                foreach (var field in arrayFields.Where(f => f.TypeCode == 22 && f.ElementCount.HasValue && f.CapacityFlags.HasValue &&
                    (f.CapacityFlags.Value & 0x3FFFFFFFu) < f.ElementCount.Value).Take(8))
                    sb.AppendLine($"       {field.DeclaringClass}.{field.Name}: count={field.ElementCount}, capacity={(field.CapacityFlags.Value & 0x3FFFFFFFu)}, flags=0x{field.CapacityFlags.Value:X8}");
            }
            if (arraysWithDecodeWarnings > 0)
            {
                sb.AppendLine("     Array decode warnings (first 10):");
                foreach (var field in arrayFields.Where(f => !string.IsNullOrWhiteSpace(f.DecodeWarning)).Take(10))
                    sb.AppendLine($"       {field.DeclaringClass}.{field.Name} @ +0x{field.Offset:X}: {ClipHkxInspect(field.DecodeWarning, 230)}");
            }
            if (objectFieldBoundsWarnings.Count > 0)
            {
                sb.AppendLine($"     OBJECT FIELD BOUNDS WARNING: {objectFieldBoundsWarnings.Count} reflected member/header read(s) were refused because they cross the owning virtual-object boundary.");
                foreach (var field in objectFieldBoundsWarnings.Take(8))
                    sb.AppendLine($"       {field.DeclaringClass}.{field.Name} @ +0x{field.Offset:X}: {ClipHkxInspect(field.DecodeWarning, 210)}");
            }
            var otherFieldDecodeWarnings = allDecodedFields.Where(f => !string.IsNullOrWhiteSpace(f.DecodeWarning) &&
                !objectFieldBoundsWarnings.Contains(f) && !arrayFields.Contains(f)).ToList();
            if (otherFieldDecodeWarnings.Count > 0)
            {
                sb.AppendLine($"     REFLECTED FIELD DECODE WARNING: {otherFieldDecodeWarnings.Count} non-array field(s) carry an explicit decode warning.");
                foreach (var field in otherFieldDecodeWarnings.Take(8))
                    sb.AppendLine($"       {field.DeclaringClass}.{field.Name} @ +0x{field.Offset:X}: {ClipHkxInspect(field.DecodeWarning, 210)}");
            }
            if (truncatedArrays + unknownTypeFields + reservedTypeFields + unresolvedValues + objectFieldBoundsWarnings.Count + flagsStorageWarnings.Count > 0)
                sb.AppendLine($"     Decode edge cases: {truncatedArrays} truncated array(s), {unknownTypeFields} unknown type-code field(s), {reservedTypeFields} reserved/out-of-profile type code(s), {unresolvedValues} unresolved value(s), {objectFieldBoundsWarnings.Count} object-boundary read(s) refused, {flagsStorageWarnings.Count} unknown FLAGS storage subtype(s). Inspect rawBytesHex and section bytes before editing these fields.");

            var sections = packfile.Sections ?? new List<HkxJsonSection>();
            int invalidGlobalTargets = (packfile.GlobalFixups ?? new List<HkxJsonFixupRecord>())
                .Count(f => f.TargetSectionIndex < 0 || f.TargetSectionIndex >= sections.Count);
            int invalidVirtualTargets = (packfile.VirtualFixups ?? new List<HkxJsonFixupRecord>())
                .Count(f => f.TargetSectionIndex < 0 || f.TargetSectionIndex >= sections.Count);
            int invalidLocalOffsets = (packfile.LocalFixups ?? new List<HkxJsonFixupRecord>())
                .Count(f => f.SourceSectionIndex < 0 || f.SourceSectionIndex >= sections.Count ||
                    f.SourceOffset >= (uint)(f.SourceSectionIndex >= 0 && f.SourceSectionIndex < sections.Count ? sections[f.SourceSectionIndex].DataLength : 0) ||
                    f.TargetOffset >= (uint)(f.SourceSectionIndex >= 0 && f.SourceSectionIndex < sections.Count ? sections[f.SourceSectionIndex].DataLength : 0));
            int invalidGlobalOffsets = (packfile.GlobalFixups ?? new List<HkxJsonFixupRecord>())
                .Count(f => f.SourceSectionIndex < 0 || f.SourceSectionIndex >= sections.Count ||
                    f.SourceOffset >= (uint)(f.SourceSectionIndex >= 0 && f.SourceSectionIndex < sections.Count ? sections[f.SourceSectionIndex].DataLength : 0) ||
                    f.TargetSectionIndex >= 0 && f.TargetSectionIndex < sections.Count && f.TargetOffset >= (uint)sections[f.TargetSectionIndex].DataLength);
            int invalidVirtualOffsets = (packfile.VirtualFixups ?? new List<HkxJsonFixupRecord>())
                .Count(f => f.SourceSectionIndex < 0 || f.SourceSectionIndex >= sections.Count ||
                    f.SourceOffset >= (uint)(f.SourceSectionIndex >= 0 && f.SourceSectionIndex < sections.Count ? sections[f.SourceSectionIndex].DataLength : 0) ||
                    f.TargetSectionIndex >= 0 && f.TargetSectionIndex < sections.Count && f.TargetOffset >= (uint)sections[f.TargetSectionIndex].DataLength);
            int invalidObjects = objects.Count(o => o.SectionIndex < 0 || o.SectionIndex >= sections.Count ||
                o.SectionIndex >= 0 && o.SectionIndex < sections.Count && o.ObjectOffset >= (uint)sections[o.SectionIndex].DataLength);
            int invalidSchemas = schemas.Count(c => c.ObjectSize < 0 || c.Members == null ||
                c.DeclaredMemberCount != 0 && (uint)c.Members.Count != c.DeclaredMemberCount);
            int outOfBoundsMembers = schemas.Sum(c => (c.Members ?? new List<HkxJsonClassMemberSchema>())
                .Count(m => m.Offset < 0 || c.ObjectSize > 0 && m.Offset >= c.ObjectSize));
            if (invalidGlobalTargets + invalidVirtualTargets > 0)
                sb.AppendLine($"     FIXUP WARNING: {invalidGlobalTargets} global and {invalidVirtualTargets} virtual fixup target(s) use an invalid section index.");
            if (invalidLocalOffsets + invalidGlobalOffsets + invalidVirtualOffsets > 0)
                sb.AppendLine($"     FIXUP BOUNDS WARNING: {invalidLocalOffsets} local, {invalidGlobalOffsets} global and {invalidVirtualOffsets} virtual fixup(s) have source/target offsets outside their section payload.");
            if (invalidObjects > 0)
                sb.AppendLine($"     OBJECT BOUNDS WARNING: {invalidObjects} virtual object record(s) start outside their section payload.");
            if (invalidSchemas > 0 || outOfBoundsMembers > 0)
                sb.AppendLine($"     SCHEMA WARNING: {invalidSchemas} schema(s) have inconsistent member counts/size metadata; {outOfBoundsMembers} member offset(s) are negative or outside the owning class size.");

            int badSectionRanges = sections.Count(s => s.AbsoluteDataStart < 0 || s.DataLength < 0 ||
                (long)s.AbsoluteDataStart + s.DataLength > document.Source.ByteLength);
            if (badSectionRanges > 0)
                sb.AppendLine($"     SECTION BOUNDS WARNING: {badSectionRanges} section(s) point outside the source file byte range.");

            if (packfile.EnumSchemas != null && packfile.EnumSchemas.Count > 0)
            {
                sb.AppendLine("     Reflected enums (first 12):");
                foreach (var enumeration in packfile.EnumSchemas.Take(12))
                {
                    string items = string.Join(", ", (enumeration.Items ?? new List<HkxJsonEnumItem>()).Take(8).Select(i => $"{i.Name ?? "?"}={i.Value}"));
                    sb.AppendLine($"       {enumeration.Name ?? "(unnamed enum)"}: {enumeration.ItemCount} item(s)" + (items.Length == 0 ? "" : $" [{items}]") );
                }
            }

            // Show concrete decoded values for a few representative physics/container objects.
            string[] sampleObjectClasses = { "hkxScene", "hkxEnvironment", "hkpPhysicsData", "hkpPhysicsSystem", "hkpRigidBody", "hkRigidBody" };
            foreach (string className in sampleObjectClasses)
            {
                foreach (var obj in objects.Where(o => o.ClassName == className).Take(2))
                {
                    var fields = obj.DecodedFields ?? new List<HkxJsonDecodedField>();
                    sb.AppendLine($"     Object {className} @ {obj.Section}+0x{obj.ObjectOffset:X}: {fields.Count} decoded field(s)");
                    foreach (var field in fields.Take(10))
                    {
                        string value = ClipHkxInspect(field.ValueText ?? field.EnumValueName ?? "(raw/compound)", 130);
                        string target = field.TargetClassName == null ? "" : $" -> {field.TargetClassName} @ section {field.TargetSectionIndex}+0x{field.TargetOffset:X}";
                        sb.AppendLine($"       {field.Name} +0x{field.Offset:X}: {field.Type} = {value}{target}");
                    }
                }
            }
        }

        private static void AppendLegacy33GeometryInspection(StringBuilder sb, HkxCollisionDocument document)
        {
            var convexBodies = document.LegacyCollisionBodies ?? new List<HkxJsonLegacyCollisionBody>();
            var meshBodies = document.LegacyCollisionMeshBodies ?? new List<HkxJsonLegacyCollisionMeshBody>();
            int vertices = convexBodies.Sum(b => b.ShapeLocalGeometry?.Vertices?.Count ?? 0) +
                meshBodies.Sum(b => b.MeshLocalGeometry?.VertexCount ?? 0);
            int planes = convexBodies.Sum(b => b.ShapeLocalGeometry?.PlaneCount ?? 0);
            int triangles = meshBodies.Sum(b => b.MeshLocalGeometry?.TriangleCount ?? 0);
            int moppBytes = meshBodies.Sum(b => b.MoppCodeDataByteCount);
            sb.AppendLine($"     Legacy 3.3 read-only geometry: {convexBodies.Count} direct convex body/bodies ({planes:N0} plane(s)); {meshBodies.Count} MOPP/simple-mesh body/bodies ({triangles:N0} triangles, {vertices:N0} total vertices, {moppBytes:N0} MOPP byte(s)).");
            if (convexBodies.Count == 0 && meshBodies.Count == 0)
                sb.AppendLine($"     Legacy geometry status: {document.GeometryDecodeStatus}");
            foreach (var body in convexBodies.Take(12))
            {
                var geometry = body.ShapeLocalGeometry;
                sb.AppendLine($"       {body.BodyName ?? "(unnamed)"}: {body.BodyClassName} -> {body.ShapeClassName}, {geometry?.DeclaredVertexCount ?? 0} declared vertex/vertices, {geometry?.Vertices?.Count ?? 0} decoded, {geometry?.PlaneCount ?? 0} planes; motion={body.MotionClassName ?? "?"}.");
                sb.AppendLine($"         coordinates: {body.CoordinateSpace}");
            }
            foreach (var body in meshBodies.Take(16))
            {
                var mesh = body.MeshLocalGeometry;
                sb.AppendLine($"       {body.BodyName ?? "(unnamed)"}: {body.ShapeCollectionClassName ?? body.MoppShapeObjectOffset.ToString("X")} -> {mesh?.GeometryType ?? "mesh"}, {mesh?.VertexCount ?? 0} vertices, {mesh?.TriangleCount ?? 0} triangles, {body.MoppCodeDataByteCount:N0} MOPP bytes, sha256={body.MoppCodeDataSha256 ?? "?"}.");
                sb.AppendLine($"         coordinates: {body.CoordinateSpace}; motion={body.MotionClassName ?? "?"} (transform retained raw, not applied).");
            }
        }

        private static IEnumerable<HkxJsonDecodedField> EnumerateHkxInspectFields(IEnumerable<HkxJsonDecodedField> fields)
        {
            if (fields == null) yield break;
            foreach (var field in fields)
            {
                if (field == null) continue;
                yield return field;
                foreach (var child in EnumerateHkxInspectFields(field.Children))
                    yield return child;
                foreach (var element in field.Elements ?? new List<HkxJsonArrayElement>())
                    foreach (var nested in EnumerateHkxInspectFields(element.Fields))
                        yield return nested;
            }
        }

        private static string ClipHkxInspect(string value, int maximumLength)
        {
            if (string.IsNullOrEmpty(value) || value.Length <= maximumLength) return value ?? "";
            return value.Substring(0, Math.Max(0, maximumLength - 3)) + "...";
        }
    }
}
