#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mdl2Hkx;
using Nautilus2027.Formats.Home;

namespace Nautilus2027.Formats
{
    /// <summary>One drawable mesh for the preview window: world-space triangles, optional normals / UVs / texture.</summary>
    public sealed class PreviewMesh
    {
        public string Name;
        public float[] P;          // xyz per vertex
        public float[] N;          // xyz per vertex, or null (smooth normals are made by the viewer)
        public float[] UV;         // uv per vertex, v = 0 at the top, or null
        public int[] Tris;
        /// <summary>Colour texture as PNG / JPEG bytes, or as pixels; both null = untextured.</summary>
        public byte[] ImageBytes;
        public RgbaImage Image;
        /// <summary>Base colour 0xAARRGGBB used without a texture.</summary>
        public uint Colour = 0xFFB4B4B4;
        public bool Emissive;
        /// <summary>Set when the material scrolls its texture or plays it as frames.</summary>
        public UvAnimation Animation;
    }

    /// <summary>A group of meshes the viewer can show / hide as one (the model, its collision, the original collision...).</summary>
    public sealed class PreviewLayer
    {
        public string Name;
        public List<PreviewMesh> Meshes = new List<PreviewMesh>();
        /// <summary>Colour 0xAARRGGBB for the whole layer (alpha &lt; 255 = see-through); null = each mesh's own colour / texture.</summary>
        public uint? Tint;
        public bool Visible = true;
    }

    public sealed class PreviewData
    {
        public string Title;
        public List<PreviewLayer> Layers = new List<PreviewLayer>();
        public List<string> Info = new List<string>();
        /// <summary>Optional preferred camera bounds [minX,minY,minZ,maxX,maxY,maxZ], independent of helper markers.</summary>
        public double[] FrameBounds;
        /// <summary>Spawn point (Home coordinates), if a scene gave one.</summary>
        public double[] Spawn;
        /// <summary>Something that moves (particles, a skeleton playing a clip), drawn on top of the layers; null = still.</summary>
        public PreviewAnimation Animation;
    }

    /// <summary>Where the preview camera is, for camera-facing sprites and ribbons (unit vectors, Home coordinates).</summary>
    public sealed class PreviewCamera
    {
        public double[] Eye = { 0, 0, 5 }, Forward = { 0, 0, -1 }, Right = { 1, 0, 0 }, Up = { 0, 1, 0 };
    }

    /// <summary>
    /// An animation for the Preview window: it calls <see cref="Frame"/> on the UI thread whenever the time or the camera
    /// changes and draws the meshes it returns, in order (so see-through ones can be returned back to front). A mesh's
    /// Colour alpha fades it; meshes with the same ImageBytes / Image share one texture.
    /// </summary>
    public sealed class PreviewAnimation
    {
        public string Name = "Animation";
        /// <summary>Length in seconds (the slider's range).</summary>
        public double Duration = 1;
        public bool Loop = true;
        public bool AutoPlay = true;
        /// <summary>Show the play bar (false for something that only faces the camera, like a skeleton in its bind pose).</summary>
        public bool ShowControls = true;
        public Func<double, PreviewCamera, List<PreviewMesh>> Frame;
        /// <summary>Box the animation stays in (min x, y, z, max x, y, z), for framing the view; null = the layers' box.</summary>
        public double[] Bounds;
        /// <summary>Lines for the status text under the view.</summary>
        public List<string> Info = new List<string>();
    }

    /// <summary>Builds what the Preview window draws: models with their colour textures, and collisions as shapes.</summary>
    public static class ModelPreview
    {
        private const int PreviewTextureSize = 1024;

        /// <summary>A model (MDL, GLB / glTF, FBX, OBJ) with its colour textures.</summary>
        public static PreviewData ForModel(string path)
        {
            var data = new PreviewData { Title = Path.GetFileName(path) };
            data.Layers.Add(ModelLayer(path, data.Info));
            Stats(data);
            return data;
        }

        /// <summary>
        /// A collision HKX as shapes; or, for a model, the model plus the collision the Collision converter would make from
        /// it at this complexity (and the scene's original collision, hidden, when one is found).
        /// </summary>
        public static PreviewData ForCollision(string path, int complexity, int maxTriangles = 0)
        {
            var data = new PreviewData { Title = Path.GetFileName(path) };
            string ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext == ".hkx")
            {
                data.Layers.Add(HkxLayer("Collision", File.ReadAllBytes(path), 0xFFE08A3C, data.Info, Path.GetFileName(path)));
                Stats(data);
                return data;
            }
            if (ext == ".json")
            {
                var document = HkxCollisionJson.ReadDocument(path);
                if (string.Equals(document?.Packfile?.ContentsVersion, "Havok-3.3.0-b2", StringComparison.Ordinal))
                    data.Layers.Add(HkxLegacy33Layer("Collision JSON", document, 0xFFE08A3C, data.Info));
                else
                    data.Layers.Add(HkxLayer("Collision JSON", HkxCollisionJson.ReadBodies(path), 0xFFE08A3C, data.Info));
                Stats(data);
                return data;
            }

            var model = ModelLayer(path, data.Info);
            model.Name = "Model";
            data.Layers.Add(model);

            complexity = Math.Clamp(complexity, 1, 5);
            var notes = new List<string>();
            var meshes = CollisionTools.MeshesFrom(path, out string sceneSearch, notes);
            var s = ConversionSettings.Preset(complexity);
            var scene = CollisionTools.FindScene(sceneSearch);
            if (scene?.Spawn != null)
            {
                s.Spawn = scene.Spawn;
                var sp = scene.Spawn.Value;
                data.Spawn = new[] { sp.X, sp.Y, sp.Z };
            }
            if (meshes.Any(m => m.Positions.Length > 0))
            {
                LargeScene.Plan plan = null;
                try { plan = LargeScene.Prepare(meshes, s, CollisionTools.VoxelBudget); }
                catch (Exception ex) { data.Info.Add("collision not previewed: " + ex.Message); }
                if (plan != null)
                {
                    meshes = plan.Meshes;
                    s.Voxel = plan.Voxel;
                    notes.InsertRange(0, plan.Notes);
                    try
                    {
                        if (plan.UseMeshCollision)
                        {
                            var meshBytes = CollisionTools.BuildMeshCollision(meshes, s, out var meshDetails, plan.Crop, complexity, maxTriangles);
                            data.Layers.Add(HkxLayer("Collision (triangle mesh)", meshBytes, 0x99E08A3C, null));
                            data.Info.Add("collision preview: triangle-mesh collision, " + meshDetails[0]);
                        }
                        else
                        {
                        var R = Converter.Run(meshes, s);
                        if (R.Boxes.Count + R.EdgeWalls.Count > CollisionTools.MaxBoxBodies)
                        {
                            var meshBytes = CollisionTools.BuildMeshCollision(meshes, s, out var meshDetails, plan.Crop, complexity, maxTriangles);
                            data.Layers.Add(HkxLayer("Collision (triangle mesh)", meshBytes, 0x99E08A3C, null));
                            data.Info.Add($"collision preview: box collision needed {R.Boxes.Count + R.EdgeWalls.Count:N0} bodies, so triangle-mesh collision is shown instead: " + meshDetails[0]);
                        }
                        else if (R.Boxes.Count + R.EdgeWalls.Count == 0) data.Info.Add("the collision converter made no boxes (nothing reachable from the spawn?)");
                        else
                        {
                            var bytes = Converter.BuildChecked(R);
                            var layer = HkxLayer($"Collision ({CollisionTools.ComplexityNames[complexity - 1]})", bytes, 0x99E08A3C, null);
                            data.Layers.Add(layer);
                            data.Info.Add($"collision preview: {R.Boxes.Count} boxes + {R.EdgeWalls.Count} edge walls at {CollisionTools.ComplexityNames[complexity - 1]}");
                        }
                        }
                    }
                    catch (OutOfMemoryException) { data.Info.Add("collision not previewed: out of memory at this complexity"); }
                    catch (Exception ex) { data.Info.Add("collision not previewed: " + ex.Message); }
                }
            }
            if (scene?.CollisionPath != null && File.Exists(scene.CollisionPath))
            {
                try
                {
                    var orig = HkxLayer("Original collision (" + Path.GetFileName(scene.CollisionPath) + ")", File.ReadAllBytes(scene.CollisionPath), 0x993C8AE0, null);
                    orig.Visible = false;
                    data.Layers.Add(orig);
                }
                catch (Exception ex) { data.Info.Add("original collision could not be read: " + ex.Message); }
            }
            data.Info.AddRange(notes.Take(6));
            Stats(data);
            return data;
        }

        /// <summary>A scene built in memory (sky, effect shapes), grouped into layers by mesh name.</summary>
        public static PreviewData FromScene(ExportScene scene, string title)
        {
            var data = new PreviewData { Title = title };
            string LayerOf(string n)
            {
                n ??= "";
                if (n == "SkyDome" || n == "Sun") return "Sky";
                if (n.StartsWith("SpriteCloud", StringComparison.Ordinal)) return "Sprite clouds";
                if (n.StartsWith("ParticleCloud", StringComparison.Ordinal)) return "Particle clouds";
                if (n.EndsWith("_Texture", StringComparison.Ordinal)) return "Group textures";
                if (n.StartsWith("G", StringComparison.Ordinal) && n.Contains("_E")) return "Emitters";
                return "Model";
            }
            var layers = new Dictionary<string, PreviewLayer>();
            foreach (var m in scene.Meshes)
            {
                if (m.P == null || m.Tris == null || m.Tris.Length == 0) continue;
                string ln = LayerOf(m.Name);
                if (!layers.TryGetValue(ln, out var layer)) { layer = new PreviewLayer { Name = ln }; layers[ln] = layer; data.Layers.Add(layer); }
                var pm = new PreviewMesh { Name = m.Name, P = m.P, N = m.N, UV = m.UV, Tris = m.Tris };
                if (m.Material >= 0 && m.Material < scene.Materials.Count)
                {
                    var mt = scene.Materials[m.Material];
                    pm.Emissive = mt.Kind == "emissive";
                    int? ti = mt.Colour ?? mt.Emissive;
                    if (ti.HasValue && ti.Value >= 0 && ti.Value < scene.Textures.Count) pm.ImageBytes = scene.Textures[ti.Value].Bytes;
                    else if (mt.Kind == "default") pm.Colour = 0xFF5AA0E6;
                }
                layer.Meshes.Add(pm);
            }
            Stats(data);
            return data;
        }

        // ------------------------------------------------------------------ layers

        private static PreviewLayer HkxLayer(string name, byte[] bytes, uint tint, List<string> info, string originalFileName = null)
        {
            if (bytes == null || bytes.Length == 0)
                throw new InvalidDataException("The HKX preview source is empty.");

            var packfile = HkxPackfile.Read(bytes);
            if (string.Equals(packfile.ContentsVersion, "Havok-3.3.0-b2", StringComparison.Ordinal))
            {
                var document = HkxCollisionJson.ReadDocument(bytes, originalFileName ?? name + ".HKX");
                return HkxLegacy33Layer(name, document, tint, info);
            }

            return HkxLayer(name, HkxReader.Read(bytes), tint, info);
        }

        private static PreviewLayer HkxLegacy33Layer(string name, HkxCollisionDocument document, uint tint, List<string> info)
        {
            if (document?.Packfile == null ||
                !string.Equals(document.Packfile.ContentsVersion, "Havok-3.3.0-b2", StringComparison.Ordinal))
                throw new InvalidDataException("The legacy preview source is not a Havok 3.3.0-b2 collision document.");

            var bodies = ReadLegacy33PreviewBodies(document, info, out int expectedBodies);
            if (bodies.Count == 0)
                throw new InvalidDataException("The Havok 3.3 file contains no supported collision geometry for preview. " +
                    (document.GeometryDecodeStatus ?? "Legacy geometry was not decoded."));

            var layer = HkxLayer(name, bodies, tint, info);
            int directConvex = document.LegacyCollisionBodies?.Count ?? 0;
            int simpleMeshes = document.LegacyCollisionMeshBodies?.Count ?? 0;
            info?.Add($"Legacy 3.3 preview: {directConvex} direct convex body/bodies and {simpleMeshes} MOPP/simple-mesh body/bodies ({bodies.Count} of {expectedBodies} rigid bodies decoded); rigid-body transforms applied to world-space preview geometry.");
            info?.Add("MOPP bytecode is used for collision acceleration in the source file; preview draws the decoded hkSimpleMeshShape triangles. Material/filter/dynamic simulation data is not rendered.");
            return layer;
        }

        // Shared by the preview and the HKX -> GLB / FBX / OBJ exporter so legacy rigid-body
        // transforms and the bounded MOPP/simple-mesh geometry are interpreted identically.
        internal static List<HkxBody> ReadLegacy33PreviewBodies(HkxCollisionDocument document, List<string> info, out int expectedBodies)
        {
            var result = new List<HkxBody>();
            var entries = new List<(int Offset, HkxJsonLegacyCollisionBody Convex, HkxJsonLegacyCollisionMeshBody Mesh)>();
            foreach (var body in document.LegacyCollisionBodies ?? new List<HkxJsonLegacyCollisionBody>())
                if (body != null) entries.Add((body.BodyObjectOffset, body, null));
            foreach (var body in document.LegacyCollisionMeshBodies ?? new List<HkxJsonLegacyCollisionMeshBody>())
                if (body != null) entries.Add((body.BodyObjectOffset, null, body));

            foreach (var entry in entries.OrderBy(item => item.Offset))
            {
                string bodyName = entry.Convex?.BodyName ?? entry.Mesh?.BodyName ?? $"legacy_body_{entry.Offset:X}";
                try
                {
                    var motionRaw = entry.Convex?.MotionTransformRawFloats ?? entry.Mesh?.MotionTransformRawFloats;
                    var transform = ParseLegacy33PreviewTransform(motionRaw, bodyName);
                    if (entry.Convex != null)
                    {
                        var geometry = entry.Convex.ShapeLocalGeometry;
                        if (!string.Equals(entry.Convex.BodyClassName, "hkRigidBody", StringComparison.Ordinal) ||
                            !string.Equals(entry.Convex.ShapeClassName, "hkConvexVerticesShape", StringComparison.Ordinal) ||
                            geometry == null || geometry.Vertices == null || geometry.Vertices.Count < 4 ||
                            geometry.Vertices.Count != geometry.DeclaredVertexCount || geometry.PlaneEquations == null ||
                            geometry.PlaneEquations.Count < 4 || geometry.PlaneEquations.Count != geometry.PlaneCount)
                            throw new InvalidDataException("the direct convex body has incomplete or unsupported vertex/plane data");

                        var localVertices = geometry.Vertices.Select(v =>
                        {
                            if (v == null || !double.IsFinite(v.X) || !double.IsFinite(v.Y) || !double.IsFinite(v.Z))
                                throw new InvalidDataException("the convex vertex list contains a non-finite value");
                            return new Vec3(v.X, v.Y, v.Z);
                        }).ToArray();
                        var worldVertices = localVertices.Select(v => TransformLegacy33PreviewPoint(transform.Rotation, transform.Translation, v)).ToArray();
                        var localPlanes = new List<(Vec3 n, double d)>();
                        var worldPlanes = new List<(Vec3 n, double d)>();
                        foreach (var plane in geometry.PlaneEquations)
                        {
                            if (plane == null || plane.Count != 4 || plane.Any(v => !double.IsFinite(v)))
                                throw new InvalidDataException("a convex plane is not a finite four-component equation");
                            var localNormal = new Vec3(plane[0], plane[1], plane[2]);
                            if (localNormal.Length < 1e-8) throw new InvalidDataException("a convex plane has a zero normal");
                            double localDistance = plane[3];
                            var worldNormal = TransformLegacy33PreviewDirection(transform.Rotation, localNormal);
                            double worldDistance = localDistance - DotLegacy33Preview(worldNormal, transform.Translation);
                            localPlanes.Add((localNormal, localDistance));
                            worldPlanes.Add((worldNormal, worldDistance));
                        }

                        ValidateLegacy33PreviewPlanes(bodyName, worldVertices, worldPlanes);
                        result.Add(new HkxBody
                        {
                            Kind = "convex",
                            Name = bodyName,
                            LocalVerts = localVertices,
                            Verts = worldVertices,
                            Translation = transform.Translation,
                            RotationMatrix = FlattenLegacy33PreviewRotation(transform.Rotation),
                            LocalPlanes = localPlanes.ToArray(),
                            Planes = worldPlanes.ToArray(),
                            ShapeType = "hkConvexVerticesShape"
                        });
                    }
                    else
                    {
                        var meshBody = entry.Mesh;
                        var geometry = meshBody.MeshLocalGeometry;
                        if (!string.Equals(meshBody.BodyClassName, "hkRigidBody", StringComparison.Ordinal) ||
                            !string.Equals(meshBody.ShapeCollectionClassName, "hkSimpleMeshShape", StringComparison.Ordinal) ||
                            !string.Equals(meshBody.MoppCodeClassName, "hkMoppCode", StringComparison.Ordinal) ||
                            geometry == null || geometry.VerticesVector4 == null || geometry.VerticesVector4.Count != geometry.VertexCount ||
                            geometry.VertexCount < 3 || geometry.Triangles == null || geometry.Triangles.Count != geometry.TriangleCount ||
                            geometry.TriangleCount == 0)
                            throw new InvalidDataException("the MOPP/simple-mesh body has incomplete or unsupported vertex/triangle data");

                        var localVertices = new Vec3[geometry.VerticesVector4.Count];
                        for (int i = 0; i < localVertices.Length; i++)
                        {
                            var value = geometry.VerticesVector4[i];
                            if (value == null || value.Count != 4 || value.Any(v => !double.IsFinite(v)))
                                throw new InvalidDataException($"mesh vertex {i} is not a finite VECTOR4");
                            if (Math.Abs(value[3]) > 1e-5)
                                throw new InvalidDataException($"mesh vertex {i} has a non-zero homogeneous W lane");
                            localVertices[i] = new Vec3(value[0], value[1], value[2]);
                        }
                        var worldVertices = localVertices.Select(v => TransformLegacy33PreviewPoint(transform.Rotation, transform.Translation, v)).ToArray();
                        var triangles = new (int, int, int)[geometry.Triangles.Count];
                        for (int i = 0; i < triangles.Length; i++)
                        {
                            var triangle = geometry.Triangles[i];
                            if (triangle == null || triangle.A < 0 || triangle.B < 0 || triangle.C < 0 ||
                                triangle.A >= localVertices.Length || triangle.B >= localVertices.Length || triangle.C >= localVertices.Length)
                                throw new InvalidDataException($"mesh triangle {i} references a vertex outside the decoded vertex array");
                            triangles[i] = (triangle.A, triangle.B, triangle.C);
                        }
                        result.Add(new HkxBody
                        {
                            Kind = "mesh",
                            Name = bodyName,
                            LocalVerts = localVertices,
                            Verts = worldVertices,
                            Translation = transform.Translation,
                            RotationMatrix = FlattenLegacy33PreviewRotation(transform.Rotation),
                            Tris = triangles,
                            MeshVertexCount = (uint)localVertices.Length,
                            MeshTriangleCount = (uint)triangles.Length,
                            ShapeType = "hkSimpleMeshShape",
                            ChildShapeType = "hkMoppBvTreeShape"
                        });
                    }
                }
                catch (Exception ex) when (ex is InvalidDataException || ex is NotSupportedException || ex is OverflowException)
                {
                    info?.Add($"Legacy preview skipped body '{bodyName}' at 0x{entry.Offset:X}: {ex.Message}");
                }
            }

            expectedBodies = document.Packfile.VirtualObjects?.Count(o => o != null &&
                (string.Equals(o.ClassName, "hkRigidBody", StringComparison.Ordinal) ||
                 string.Equals(o.ClassName, "hkpRigidBody", StringComparison.Ordinal))) ?? entries.Count;
            if (result.Count != expectedBodies)
                info?.Add($"Legacy preview decoded {result.Count} of {expectedBodies} rigid bodies. {Math.Max(0, expectedBodies - entries.Count)} body/bodies have no supported direct-convex or MOPP/simple-mesh geometry view; details for skipped decoded bodies are listed above.");
            return result;
        }

        private static (double[,] Rotation, Vec3 Translation) ParseLegacy33PreviewTransform(List<double> raw, string bodyName)
        {
            if (raw == null || raw.Count != 16 || raw.Any(v => !double.IsFinite(v)))
                throw new NotSupportedException($"body '{bodyName}' has a missing or incomplete motion transform");
            const double tolerance = 2e-4;
            if (Math.Abs(raw[3]) > tolerance || Math.Abs(raw[7]) > tolerance ||
                Math.Abs(raw[11]) > tolerance || Math.Abs(raw[15] - 1.0) > tolerance)
                throw new NotSupportedException($"body '{bodyName}' has a non-affine or unrecognized Havok hkTransform");

            var rotation = new double[3, 3];
            for (int row = 0; row < 3; row++)
                for (int column = 0; column < 3; column++)
                    rotation[row, column] = raw[column * 4 + row];
            for (int a = 0; a < 3; a++)
            for (int b = 0; b < 3; b++)
            {
                double dot = 0;
                for (int row = 0; row < 3; row++) dot += rotation[row, a] * rotation[row, b];
                if (Math.Abs(dot - (a == b ? 1.0 : 0.0)) > tolerance)
                    throw new NotSupportedException($"body '{bodyName}' has scale, shear or a non-orthonormal motion basis");
            }
            double determinant =
                rotation[0, 0] * (rotation[1, 1] * rotation[2, 2] - rotation[1, 2] * rotation[2, 1]) -
                rotation[0, 1] * (rotation[1, 0] * rotation[2, 2] - rotation[1, 2] * rotation[2, 0]) +
                rotation[0, 2] * (rotation[1, 0] * rotation[2, 1] - rotation[1, 1] * rotation[2, 0]);
            if (Math.Abs(determinant - 1.0) > tolerance)
                throw new NotSupportedException($"body '{bodyName}' has a reflected or invalid motion basis (determinant {determinant:G6})");
            return (rotation, new Vec3(raw[12], raw[13], raw[14]));
        }

        private static Vec3 TransformLegacy33PreviewPoint(double[,] rotation, Vec3 translation, Vec3 point) => new Vec3(
            rotation[0, 0] * point.X + rotation[0, 1] * point.Y + rotation[0, 2] * point.Z + translation.X,
            rotation[1, 0] * point.X + rotation[1, 1] * point.Y + rotation[1, 2] * point.Z + translation.Y,
            rotation[2, 0] * point.X + rotation[2, 1] * point.Y + rotation[2, 2] * point.Z + translation.Z);

        private static Vec3 TransformLegacy33PreviewDirection(double[,] rotation, Vec3 direction) => new Vec3(
            rotation[0, 0] * direction.X + rotation[0, 1] * direction.Y + rotation[0, 2] * direction.Z,
            rotation[1, 0] * direction.X + rotation[1, 1] * direction.Y + rotation[1, 2] * direction.Z,
            rotation[2, 0] * direction.X + rotation[2, 1] * direction.Y + rotation[2, 2] * direction.Z);

        private static double DotLegacy33Preview(Vec3 a, Vec3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;

        private static double[] FlattenLegacy33PreviewRotation(double[,] rotation) => new[]
        {
            rotation[0, 0], rotation[0, 1], rotation[0, 2],
            rotation[1, 0], rotation[1, 1], rotation[1, 2],
            rotation[2, 0], rotation[2, 1], rotation[2, 2]
        };

        private static void ValidateLegacy33PreviewPlanes(string bodyName, Vec3[] vertices, List<(Vec3 n, double d)> planes)
        {
            if (vertices == null || vertices.Length < 4 || planes == null || planes.Count < 4)
                throw new InvalidDataException($"body '{bodyName}' convex hull has fewer than four vertices or planes");
            foreach (var plane in planes)
            foreach (var vertex in vertices)
            {
                double signed = DotLegacy33Preview(plane.n, vertex) + plane.d;
                if (signed > 2e-3 * Math.Max(1.0, plane.n.Length))
                    throw new InvalidDataException($"body '{bodyName}' transformed convex plane does not enclose all vertices");
            }
        }

        private static PreviewLayer HkxLayer(string name, List<HkxBody> bodies, uint tint, List<string> info)
        {
            var scene = CollisionTools.SceneFromHkx(name, bodies, out int tris);
            var layer = new PreviewLayer { Name = name, Tint = tint };
            foreach (var m in scene.Meshes)
                layer.Meshes.Add(new PreviewMesh { Name = m.Name, P = m.P, N = m.N, Tris = m.Tris, Colour = tint | 0xFF000000 });
            info?.Add($"{bodies.Count} collision bod(ies), {tris:N0} triangles");
            return layer;
        }

        private static PreviewLayer ModelLayer(string path, List<string> info)
        {
            var layer = new PreviewLayer { Name = "Model" };
            string ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext == ".mdl")
            {
                var notes = new List<string>();
                var scene = ModelConverter.MdlScene(path, false, PreviewTextureSize, out var model, notes);
                foreach (var m in scene.Meshes)
                {
                    var pm = new PreviewMesh { Name = m.Name, P = m.P, N = m.N, UV = m.UV, Tris = m.Tris };
                    if (m.Material >= 0 && m.Material < scene.Materials.Count)
                    {
                        var mt = scene.Materials[m.Material];
                        pm.Emissive = mt.Kind == "emissive";
                        int? ti = mt.Colour ?? mt.Emissive;
                        if (ti.HasValue && ti.Value >= 0 && ti.Value < scene.Textures.Count) pm.ImageBytes = scene.Textures[ti.Value].Bytes;
                    }
                    if (m.SourceIndex >= 0 && m.SourceIndex < model.Meshes.Count && model.Meshes[m.SourceIndex].Material is int hm && hm >= 0 && hm < model.Materials.Count) pm.Animation = UvAnimation.From(model.Materials[hm].Extra);
                    layer.Meshes.Add(pm);
                }
                foreach (string a in layer.Meshes.Where(m => m.Animation != null).Select(m => m.Animation.ToString()).Distinct().Take(6)) info.Add("moving texture: " + a);
                if (model.Skeleton != 0) info.Add("skinned model, shown in its bind pose");
                info.AddRange(notes.Where(n => n.StartsWith("texture not found", StringComparison.OrdinalIgnoreCase)
                                             || n.StartsWith("legacy MR04", StringComparison.OrdinalIgnoreCase)
                                             || n.Contains("not applied", StringComparison.OrdinalIgnoreCase)
                                             || n.Contains("not reconstructed", StringComparison.OrdinalIgnoreCase)).Take(10));
                return layer;
            }

            var doc = ModelConverter.LoadSource(path);
            bool fbx = doc.Format != null && doc.Format.StartsWith("FBX", StringComparison.Ordinal);
            foreach (var part in doc.Collect("full"))
            {
                int n = part.P.Count;
                var pm = new PreviewMesh { Name = part.Name, P = new float[n * 3], Tris = new int[part.Tris.Count * 3] };
                for (int i = 0; i < n; i++) { pm.P[3 * i] = (float)part.P[i].X; pm.P[3 * i + 1] = (float)part.P[i].Y; pm.P[3 * i + 2] = (float)part.P[i].Z; }
                int k = 0;
                foreach (var t in part.Tris)
                {
                    bool ok = t.Length >= 3 && t[0] >= 0 && t[1] >= 0 && t[2] >= 0 && t[0] < n && t[1] < n && t[2] < n;
                    for (int c = 0; c < 3; c++) pm.Tris[k++] = ok ? t[c] : 0;
                }
                if (part.N != null && part.N.Count == n)
                {
                    pm.N = new float[n * 3];
                    for (int i = 0; i < n; i++) { pm.N[3 * i] = (float)part.N[i].X; pm.N[3 * i + 1] = (float)part.N[i].Y; pm.N[3 * i + 2] = (float)part.N[i].Z; }
                }
                // the FBX reader already gives Home-data parts top-down V (see ModelConverter.RebuildMdl)
                bool flip = doc.DefaultFlipV && !(fbx && part.HomeJson != null);
                if (part.U.Count == n)
                {
                    pm.UV = new float[n * 2];
                    for (int i = 0; i < n; i++) { pm.UV[2 * i] = (float)part.U[i].U; pm.UV[2 * i + 1] = (float)(flip ? 1 - part.U[i].V : part.U[i].V); }
                }
                if (part.Material >= 0 && part.Material < doc.Materials.Count)
                {
                    var sm = doc.Materials[part.Material];
                    var bc = sm.BaseColor ?? new double[] { 1, 1, 1, 1 };
                    uint B(double x) => (uint)Math.Clamp((int)Math.Round(x * 255), 0, 255);
                    pm.Colour = (B(bc.Length > 3 ? bc[3] : 1) << 24) | (B(bc[0]) << 16) | (B(bc[1]) << 8) | B(bc[2]);
                    if ((pm.Colour & 0x00FFFFFF) == 0) pm.Colour |= 0x00B4B4B4;
                    pm.Emissive = sm.Textures.ContainsKey("emissiveMap") && !sm.Textures.ContainsKey("colourMap");
                    int ti = sm.Textures.TryGetValue("colourMap", out int a) ? a : sm.Textures.TryGetValue("emissiveMap", out int b) ? b : -1;
                    if (ti >= 0 && ti < doc.Images.Count)
                    {
                        var img = doc.Images[ti];
                        string mime = img.Bytes != null ? ImageCodec.WebMime(img.Bytes) : null;
                        if (mime != null) pm.ImageBytes = img.Bytes;
                        else
                        {
                            var rgba = img.Rgba;
                            if (rgba != null && (rgba.Width > PreviewTextureSize || rgba.Height > PreviewTextureSize)) rgba = Dds.Prepare(rgba, false, PreviewTextureSize);
                            pm.Image = rgba;
                        }
                    }
                }
                layer.Meshes.Add(pm);
            }
            info.AddRange(doc.Notes.Take(5));
            return layer;
        }

        private static void Stats(PreviewData data)
        {
            foreach (var l in data.Layers)
            {
                int tris = l.Meshes.Sum(m => m.Tris.Length / 3), verts = l.Meshes.Sum(m => m.P.Length / 3);
                var lo = new[] { float.MaxValue, float.MaxValue, float.MaxValue };
                var hi = new[] { float.MinValue, float.MinValue, float.MinValue };
                foreach (var m in l.Meshes)
                    for (int i = 0; i + 2 < m.P.Length; i += 3)
                        for (int c = 0; c < 3; c++) { lo[c] = Math.Min(lo[c], m.P[i + c]); hi[c] = Math.Max(hi[c], m.P[i + c]); }
                if (verts == 0) { data.Info.Insert(0, $"{l.Name}: empty"); continue; }
                float sx = hi[0] - lo[0], sy = hi[1] - lo[1], sz = hi[2] - lo[2];
                data.Info.Insert(0, $"{l.Name}: {l.Meshes.Count} mesh(es), {verts:N0} vertices, {tris:N0} triangles, size {sx:0.###} x {sy:0.###} x {sz:0.###} m");
            }
        }
    }
}
