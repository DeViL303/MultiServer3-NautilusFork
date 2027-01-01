#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Nautilus2027.Formats.Home;

namespace Nautilus2027.Formats
{
    /// <summary>
    /// Model and collision conversion for the MDL / HKX tab, built on the C# port of the HOME_DEV_KIT
    /// model tools (Formats/Home): Home MDL read/write, GLB / FBX / OBJ import and export, DDS textures.
    /// </summary>
    public static class ModelConverter
    {
        /// <summary>
        /// HKX output profile. PreserveSource retains the imported profile. The 3.3-to-Home-5
        /// path writes native hkpSimpleMeshShape/MOPP objects for legacy triangle meshes and
        /// direct convex shapes for legacy convex bodies. The reverse Home-5-to-3.3 path
        /// currently supports direct convex bodies; mesh bodies are explicitly refused until
        /// a native 3.3 MOPP/simple-mesh writer is available.
        /// </summary>
        public enum HkxExportTargetVersion
        {
            PreserveSource = 0,
            HomeHavok500R1 = 1,
            LegacyHavok330B2 = 2,
        }

        private const string HomeHkxContentsVersion = "Havok-5.0.0-r1";
        private const string Legacy33HkxContentsVersion = "Havok-3.3.0-b2";
        /// <summary>Files accepted on the model side.</summary>
        public static readonly string[] ModelExtensions = { ".mdl", ".glb", ".fbx", ".obj" };

        /// <summary>Files accepted on the collision side: HKX, Nautilus collision JSON, plus every model format.</summary>
        public static readonly string[] CollisionExtensions = { ".hkx", ".json", ".mdl", ".glb", ".fbx", ".obj" };


        public sealed class Result
        {
            public string OutputPath;
            public string Summary;
            public bool Renamed;
            /// <summary>Extra report lines (notes, warnings, what was written).</summary>
            public List<string> Details = new List<string>();
        }

        private static string Ext(string path) => Path.GetExtension(path).ToLowerInvariant();

        // ------------------------------------------------------------------ loading

        /// <summary>Import a GLB / glTF / FBX / OBJ file. Textures and .mtl / .bin files are looked up next to it.</summary>
        public static SourceDoc LoadSource(string path)
        {
            var bytes = File.ReadAllBytes(path);
            var files = new FileResolver(path);
            switch (Ext(path))
            {
                case ".glb":
                case ".gltf":
                    return GltfImport.Parse(bytes, files);
                case ".fbx":
                    return FbxImport.Parse(bytes, files);
                case ".obj":
                    return ObjImport.Parse(bytes, files);
                default:
                    throw new NotSupportedException($"{Ext(path)} files can't be imported.");
            }
        }

        // ------------------------------------------------------------------ model -> model

        /// <summary>
        /// Convert a model. <paramref name="maxTextureSize"/> limits the longest texture side (0 = keep the source size).
        /// Returns null when the output exists and the overwrite setting says skip.
        /// </summary>
        /// <summary>Pass as the model version to write the old MR04 model type (the older HDK's, as THE_HUB.MDL).</summary>
        public const ushort LegacyMr04Version = 0x0004;

        // Scale of the conversion running on this flow (1 = as is), set by ConvertModel for the duration of one file.
        private static double ModelScale => HmScale.Current;

        /// <param name="scalePercent">1 to 1000: the model is scaled about its origin (positions and bounds), whatever the output type.</param>
        public static Result ConvertModel(string input, string target, string outputDir, OverwriteBehavior overwrite, int maxTextureSize = 0, ushort modelVersion = 0x0103, double scalePercent = 100, RigJob rig = null)
        {
            if (rig?.Keep == RigKeep.Avatar) scalePercent = 100;      // on the avatar's skeleton there is only one size
            else if (rig?.Percent != null) scalePercent = rig.Percent.Value;
            using (HmScale.Use(HmScale.FactorFromPercent(scalePercent)))
            {
                var r = ConvertModelScaled(input, target, outputDir, overwrite, maxTextureSize, modelVersion, rig);
                if (r != null && string.Equals(target, "MDL", StringComparison.OrdinalIgnoreCase))
                    try
                    {
                        if (ModelSize.Of(r.OutputPath).At(100) is V3 size)
                            r.Details.Insert(0, $"in Home: {ModelSize.Text(size)}" + (scalePercent == 100 ? "" : $", scaled to {scalePercent.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)}% (its collision needs the same)"));
                    }
                    catch (Exception ex) when (!(ex is OutOfMemoryException)) { DebugLog.Write("Model Converter", $"{r.OutputPath}: its size couldn't be read back: {ex.Message}"); }
                return r;
            }
        }

        private static Result ConvertModelScaled(string input, string target, string outputDir, OverwriteBehavior overwrite, int maxTextureSize, ushort modelVersion, RigJob rig)
        {
            string ext = Ext(input);
            target = target.ToUpperInvariant();
            bool legacy = modelVersion == LegacyMr04Version;
            if (legacy) modelVersion = 0x0103;   // built like HM 1.03 (the closest), written as MR04
            if (modelVersion < 0x0101 || modelVersion > 0x0104)
                throw new ArgumentOutOfRangeException(nameof(modelVersion), "Home MDL output version must be 1.01, 1.02, 1.03, 1.04 or old (MR04).");
            // MR04 and HM are different model families, so MDL -> MDL converts between them.
            if (ext == ".mdl" && target == "MDL")
            {
                byte[] sourceBytes = File.ReadAllBytes(input);
                bool sourceLegacy = LegacyMdl04Reader.LooksLike(sourceBytes);
                if (sourceLegacy && !legacy)
                    return LegacyMdl04ToHm(input, sourceBytes, outputDir, overwrite, modelVersion);
                if (!sourceLegacy && legacy)
                    return HmToLegacyMdl04(input, sourceBytes, outputDir, overwrite);
                if (!HmScale.IsIdentity(ModelScale))
                    return ScaleSameTypeMdl(input, sourceBytes, sourceLegacy, outputDir, overwrite);
                throw new NotSupportedException(sourceLegacy ? "The file is already an old-type (MR04) MDL." : "The file is already HM MDL.");
            }
            if (ext == "." + target.ToLowerInvariant())
                throw new NotSupportedException($"The file is already {target}.");
            if (!ModelExtensions.Contains(ext))
                throw new NotSupportedException($"{ext} files can't be converted.");

            if (ext == ".mdl")
                return MdlToModel(input, target, outputDir, overwrite, maxTextureSize);

            if (target != "MDL") rig = null;
            var doc = rig?.Keep == RigKeep.Avatar ? rig.Doc : LoadSource(input);
            HmScale.ScaleSource(doc, ModelScale, target == "MDL" || target == "OBJ");
            if (target != "MDL") return SourceToModel(input, doc, target, outputDir, overwrite, maxTextureSize);
            if (rig?.Keep == RigKeep.None) Still(doc);
            // face shapes of other programs, on a model that is on the avatar's skeleton
            else if (rig?.Keep != RigKeep.Avatar && doc.SkeletonKey is uint key && HmFaceShapes.IsAvatarSkeleton(key))
            {
                var collect = doc.Collect;
                doc.Collect = mode => { var parts = collect(mode); var said = new List<string>(); FaceNames.Apply(parts, said); foreach (string s in said) if (!doc.Notes.Contains(s)) doc.Notes.Add(s); return parts; };
            }
            string level = rig?.Keep == RigKeep.Avatar && rig.Further.Count > 0 ? "_LOD1" : "";
            var r = SourceToMdl(input, doc, outputDir, overwrite, maxTextureSize, modelVersion, legacy, level);
            if (r == null || rig == null) return r;
            if (level.Length > 0)
            {
                // for further away: the same textures, fewer triangles
                int Count(string f) => HmCore.ReadMdl(File.ReadAllBytes(f)).Meshes.Sum(m => HmCore.DecodeTriangles(m.Indices, m.Prim).Count);
                var said = new List<string> { $"{Path.GetFileName(r.OutputPath)}: {Count(r.OutputPath):N0} triangles" };
                for (int i = 0; i < rig.Further.Count; i++)
                {
                    string at = r.OutputPath.Substring(0, r.OutputPath.Length - "_LOD1.MDL".Length) + $"_LOD{i + 2}.MDL";
                    var settings = SettingsFor(rig.Further[i], Path.GetFileName(Path.GetDirectoryName(at)), maxTextureSize, modelVersion, legacy);
                    var built = HmConvert.Build(PlanFor(rig.Further[i], settings), n => ImageAt(rig.Further[i], n));
                    if (built.Errors.Count > 0) throw new InvalidDataException($"level {i + 2} failed its checks: " + string.Join("; ", built.Errors));
                    File.WriteAllBytes(at, built.Mdl);
                    said.Add($"{Path.GetFileName(at)}: {Count(at):N0}");
                }
                rig.Notes.Insert(0, string.Join(", ", said));
            }
            r.Details.InsertRange(0, rig.Notes);
            if (rig.Keep == RigKeep.Avatar) r.Details.RemoveAll(d => d.Contains("make the matching .SKN"));
            if (rig.Keep == RigKeep.Own && doc.Skeleton != null)
            {
                string skn = Path.ChangeExtension(r.OutputPath, ".SKN");
                File.WriteAllBytes(skn, HmSkeleton.Write(HmScale.ScaleSkeleton(doc.Skeleton, ModelScale)));
                r.Details.Insert(0, $"its skeleton is beside it: {Path.GetFileName(skn)} ({doc.Skeleton.Joints.Count} joints)");
                // and its animations, from the file and from those that lie next to it
                string anis = Path.Combine(Path.GetDirectoryName(r.OutputPath), "ANIMATIONS");
                int at = 1;
                foreach (string f in new[] { input }.Concat(rig.Beside).Where(f => Array.IndexOf(ForeignMoves.Files, Ext(f)) >= 0))
                {
                    try
                    {
                        var clips = AnimationConverter.ParseOpen(f);
                        if (clips.Clips.Concat(clips.FaceOnly).Any(c => ForeignFaces.Moves(c.Clip))) r.Details.Insert(at, $"the face movement in {Path.GetFileName(f)} is left out: Home only moves the faces of avatars");
                        if (clips.Clips.Count == 0) continue;
                        var a = AnimationConverter.ConvertAnimation(f, "ANI", anis, overwrite, 0, false, HmAnimation.AniEncoding.Packed);
                        if (a != null) r.Details.Insert(at++, $"animations from {Path.GetFileName(f)}: {a.Summary}, in the ANIMATIONS folder");
                    }
                    catch (Exception ex) when (ex is InvalidDataException || ex is IOException || ex is NotSupportedException) { r.Details.Insert(at++, $"WARNING: the animations in {Path.GetFileName(f)} couldn't be converted: {ex.Message}"); }
                }
            }
            return r;
        }

        /// <summary>Without bones or face shapes.</summary>
        private static void Still(SourceDoc doc)
        {
            var collect = doc.Collect;
            doc.Collect = mode => { var parts = collect(mode); foreach (var p in parts) { p.Skin = null; p.Shapes = null; p.HomeJson = null; } return parts; };
            doc.SkeletonKey = null; doc.SkeletonJoints = 0; doc.Skeleton = null; doc.HomeJson = null;
            doc.Notes.RemoveAll(n => n.StartsWith("skin weights read", StringComparison.Ordinal) || n.StartsWith("the skeleton is ", StringComparison.Ordinal) || n.Contains("blend shape"));
        }

        /// <summary>An imported model on the avatar's skeleton, built like any other: for a full body suit.</summary>
        internal static BuildResult BuildForSuit(SourceDoc doc, string name)
        {
            var plan = PlanFor(doc, SettingsFor(doc, name, 1024));
            var built = HmConvert.Build(plan, i => ImageAt(doc, i));
            if (built.Errors.Count > 0) throw new InvalidDataException("the built MDL failed its checks: " + string.Join("; ", built.Errors));
            return built;
        }

        private static string HomeModelName(string input)
        {
            string n = Regex.Replace(Path.GetFileNameWithoutExtension(input).Trim(), "[^A-Za-z0-9_\\-]+", "_").Trim('_');
            return (n.Length > 0 ? n : "MODEL").ToUpperInvariant();
        }

        private static HmConvertSettings SettingsFor(SourceDoc doc, string modelName, int maxTextureSize, ushort modelVersion = 0x0103, bool legacyMr04 = false) => new HmConvertSettings
        {
            LegacyMr04 = legacyMr04,
            ModelName = modelName,
            FlipV = doc.DefaultFlipV,
            MaxSize = Math.Max(0, maxTextureSize),
            Version = modelVersion,
        };

        private static ConversionPlan PlanFor(SourceDoc doc, HmConvertSettings settings)
        {
            var plan = HmConvert.Plan(doc, settings, i =>
            {
                var img = i >= 0 && i < doc.Images.Count ? doc.Images[i].Rgba : null;
                return img != null ? HmConvert.AnalyzeImage(img) : null;
            });
            if (plan.Parts.Count == 0)
                throw new InvalidDataException("The model has no triangles to convert.");
            return plan;
        }

        private static RgbaImage ImageAt(SourceDoc doc, int i) => i >= 0 && i < doc.Images.Count ? doc.Images[i].Rgba : null;

        private static void AddSourceNotes(Result r, SourceDoc doc, ConversionPlan plan)
        {
            if (!string.IsNullOrEmpty(plan.Note)) r.Details.Add(plan.Note);
            foreach (var n in doc.Notes) r.Details.Add(n);
            foreach (var img in doc.Images)
                if (img.Rgba == null && img.Bytes != null)
                    r.Details.Add($"image {img.Name} could not be read: {img.Error}");
            foreach (var m in plan.Materials)
                r.Details.Add($"material {m.Name}: {HmCore.Presets[m.Preset].Label} ({m.Reason})");
        }

        /// <summary>The .home.json written next to an export from an MDL.</summary>
        public static string SidecarPath(string exportPath) => Path.Combine(Path.GetDirectoryName(exportPath) ?? "", Path.GetFileNameWithoutExtension(exportPath) + ".home.json");

        private static HomeMetaModel LoadSidecar(string input)
        {
            string p = SidecarPath(input);
            if (!File.Exists(p)) return null;
            try { return HmRoundTrip.Parse<HomeMetaModel>(File.ReadAllText(p)); }
            catch (Exception) { return null; }
        }

        private sealed class ExactPart
        {
            public SourcePart Part;
            public HomeMetaMesh Mesh;
            public HomeMetaMaterial Material;
        }

        /// <summary>Parts of a GLB exported from an MDL that carry Home data (glTF extras, or the .home.json beside it).</summary>
        private static List<ExactPart> MatchHomeData(string input, SourceDoc doc, List<SourcePart> parts, out HomeMetaModel modelMeta, out HomeMetaModel sidecar)
        {
            sidecar = LoadSidecar(input);
            modelMeta = HmRoundTrip.Parse<HomeMetaModel>(doc.HomeJson) ?? sidecar;
            var sc = sidecar;
            var outL = new List<ExactPart>();
            foreach (var part in parts)
            {
                var mesh = HmRoundTrip.Parse<HomeMetaMesh>(part.HomeJson)
                           ?? HmRoundTrip.FindByName(sc?.Meshes, part.Name, x => x.Name, x => x.Index);
                HomeMetaMaterial mat = null;
                if (part.Material >= 0 && part.Material < doc.Materials.Count)
                {
                    var sm = doc.Materials[part.Material];
                    mat = HmRoundTrip.Parse<HomeMetaMaterial>(sm.HomeJson) ?? HmRoundTrip.FindByName(sc?.Materials, sm.Name, x => x.Name, x => x.Index);
                }
                if (mat == null && mesh != null && sc?.Materials != null)
                    mat = sc.Materials.FirstOrDefault(x => x.Index == mesh.Material);
                if (mesh == null || mat == null)
                {
                    outL.Add(new ExactPart { Part = part });
                    continue;
                }
                // the sidecar knows where the original DDS files are
                var scMat = sc?.Materials?.FirstOrDefault(x => x.Index == mat.Index);
                if (scMat != null)
                    foreach (var t in mat.Textures)
                        if (string.IsNullOrEmpty(t.SourceDds))
                            t.SourceDds = scMat.Textures.FirstOrDefault(x => string.Equals(x.Path, t.Path, StringComparison.OrdinalIgnoreCase))?.SourceDds;
                outL.Add(new ExactPart { Part = part, Mesh = mesh, Material = mat });
            }
            return outL;
        }

        /// <summary>GLB / FBX / OBJ -> Home MDL + DDS textures in OUTPUT\NAME\NAME.MDL and OUTPUT\NAME\TEXTURES\.</summary>
        private static Result SourceToMdl(string input, SourceDoc doc, string outputDir, OverwriteBehavior overwrite, int maxTextureSize, ushort modelVersion, bool legacyMr04 = false, string level = "")
        {
            string name = ReserveName(HomeModelName(input), n => Path.Combine(outputDir, n, n + level + ".MDL"), overwrite, out bool renamed);
            if (name == null)
                return null;

            if (doc.Format == "glTF" || doc.Format.StartsWith("FBX", StringComparison.Ordinal))
            {
                var allParts = doc.Collect("full").Where(p => p.Tris.Count > 0).ToList();
                var matched = MatchHomeData(input, doc, allParts, out var modelMeta, out var sidecar);
                if (matched.Any(m => m.Mesh != null))
                    return RebuildMdl(input, doc, matched, modelMeta, sidecar, name, renamed, outputDir, maxTextureSize, modelVersion, legacyMr04);
            }

            var settings = SettingsFor(doc, name, maxTextureSize, modelVersion, legacyMr04);
            var plan = PlanFor(doc, settings);
            var built = HmConvert.Build(plan, i => ImageAt(doc, i));
            if (built.Errors.Count > 0)
                throw new InvalidDataException("the built MDL failed its checks: " + string.Join("; ", built.Errors));

            string dir = Path.Combine(outputDir, name);
            string texDir = Path.Combine(dir, "TEXTURES");
            Directory.CreateDirectory(texDir);
            string mdlPath = Path.Combine(dir, name + level + ".MDL");
            File.WriteAllBytes(mdlPath, built.Mdl);
            var written = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var t in built.Textures)
            {
                string f = t.FileName.ToUpperInvariant();
                if (!written.Add(f)) continue;
                File.WriteAllBytes(Path.Combine(texDir, f), t.Bytes);
            }

            var r = new Result
            {
                OutputPath = mdlPath,
                Renamed = renamed,
                Summary = $"{built.Model.Meshes.Count} element(s), {built.Model.Materials.Count} material(s), {written.Count} texture(s)",
            };
            AddSourceNotes(r, doc, plan);
            r.Details.AddRange(built.Log);
            r.Details.Add($"textures are referenced as {HmConvert.ResolvePrefix(settings).ToUpperInvariant()}<NAME>.DDS - keep that folder layout when adding the model to a scene or object");
            return r;
        }

        /// <summary>
        /// MDL rebuilt from a GLB that was exported from an MDL: materials, texture slots and paths, element names, flags
        /// and vertex layouts come from the Home data; geometry, UVs, vertex colours and tangents from the GLB. Textures
        /// keep their original Home paths and are written under OUTPUT\NAME\ in the same folder layout as the game's.
        /// Parts without Home data (added in an editor) go through the normal conversion and are appended.
        /// </summary>
        private static Result RebuildMdl(string input, SourceDoc doc, List<ExactPart> parts, HomeMetaModel modelMeta, HomeMetaModel sidecar,
            string name, bool renamed, string outputDir, int maxTextureSize, ushort modelVersion, bool legacyMr04 = false)
        {
            var log = new List<string>();
            var model = new HmModel
            {
                Version = modelVersion,
                LegacyMr04 = legacyMr04,
                Skeleton = modelMeta?.Skeleton ?? 0,
                Word8 = modelMeta?.Word8 ?? 0,
            };

            // material table: the original's (from the sidecar) plus any described only in the GLB, in original order
            var metas = new SortedDictionary<int, HomeMetaMaterial>();
            if (sidecar?.Materials != null)
                foreach (var m in sidecar.Materials) metas[m.Index] = m;
            foreach (var p in parts.Where(p => p.Material != null)) metas[p.Material.Index] = p.Material;
            var matPos = new Dictionary<int, int>();
            var glbMaterialFor = new Dictionary<int, SourceMaterial>();
            foreach (var p in parts.Where(p => p.Material != null))
                if (!glbMaterialFor.ContainsKey(p.Material.Index) && p.Part.Material >= 0 && p.Part.Material < doc.Materials.Count)
                    glbMaterialFor[p.Material.Index] = doc.Materials[p.Part.Material];
            foreach (var kv in metas)
            {
                matPos[kv.Key] = model.Materials.Count;
                model.Materials.Add(HmRoundTrip.ToMaterial(kv.Value));
            }

            // geometry
            var generic = new List<SourcePart>();
            int exact = 0;
            foreach (var p in parts)
            {
                HmMesh me = null;
                // the FBX reader gives parts with Home data in the file top-down V already; the others (matched by name) and the generic path have it bottom-up
                bool topDown = !doc.DefaultFlipV || p.Part.HomeJson != null;
                void FlipV() => p.Part.U = p.Part.U.Select(u => new V2(u.U, 1 - u.V)).ToList();
                if (p.Mesh != null && !topDown) { FlipV(); topDown = true; }
                if (p.Mesh != null) me = HmRoundTrip.BuildExact(p.Part, p.Mesh, matPos[p.Material.Index], log);
                if (me != null) { model.Meshes.Add(me); exact++; }
                else
                {
                    if (topDown && doc.DefaultFlipV) FlipV();
                    generic.Add(p.Part);
                }
            }
            if (model.Skeleton == 0 && doc.SkeletonKey.HasValue && model.Meshes.Any(HmSkinning.IsSkinned))
            {
                model.Skeleton = doc.SkeletonKey.Value;
                model.Word8 = (uint)doc.SkeletonJoints;
            }
            if (parts.Any(p => p.Mesh != null && p.Mesh.HasDeformers) && !model.Meshes.Any(HmSkinning.IsSkinned))
            {
                model.Skeleton = 0;
                model.Word8 = 0;
            }

            // parts added in an editor: the normal conversion, appended
            var written = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string dir = Path.Combine(outputDir, name);
            Directory.CreateDirectory(dir);
            if (generic.Count > 0)
            {
                var sub = new SourceDoc { Format = doc.Format, Images = doc.Images, Materials = doc.Materials, DefaultFlipV = doc.DefaultFlipV, Collect = _ => generic, SkeletonKey = doc.SkeletonKey, SkeletonJoints = doc.SkeletonJoints };
                var settings = SettingsFor(sub, name, maxTextureSize, model.Version);
                var plan = HmConvert.Plan(sub, settings, i =>
                {
                    var img = ImageAt(doc, i);
                    return img != null ? HmConvert.AnalyzeImage(img) : null;
                });
                if (plan.Parts.Count > 0)
                {
                    var built = HmConvert.Build(plan, i => ImageAt(doc, i));
                    int off = model.Materials.Count;
                    model.Materials.AddRange(built.Model.Materials);
                    foreach (var me in built.Model.Meshes) { me.Material += off; model.Meshes.Add(me); }
                    string texDir = Path.Combine(dir, "TEXTURES");
                    Directory.CreateDirectory(texDir);
                    foreach (var t in built.Textures)
                        if (written.Add(Path.Combine(texDir, t.FileName.ToUpperInvariant())))
                            File.WriteAllBytes(Path.Combine(texDir, t.FileName.ToUpperInvariant()), t.Bytes);
                    log.Add($"{generic.Count} part(s) without Home data were converted the normal way: " + string.Join(", ", generic.Select(g => g.Name).Distinct().Take(10)));
                    log.AddRange(built.Log.Where(l => !l.StartsWith("MDL verified") && !l.Contains("blend shape(s) written")));
                }
            }
            if (model.Meshes.Count == 0)
                throw new InvalidDataException("The model has no triangles to convert.");
            HmFaceShapes.Arrange(model, null, log);
            HmFaceShapes.Report(model, log);

            if (modelMeta == null ? model.Version < 0x0104 : modelMeta.ModelBound != null)
            {
                var pts = new List<V3>();
                foreach (var me in model.Meshes)
                {
                    var pm = HmCore.MeshAttribute(me, HmCore.HPosition);
                    foreach (int k in new HashSet<int>(me.Indices.Select(x => (int)x))) pts.Add(new V3(pm[k][0], pm[k][1], pm[k][2]));
                }
                model.ModelBound = HmRoundTrip.KeepOrCompute(modelMeta?.ModelBound, pts);
            }

            if (!HmScale.IsIdentity(ModelScale))
            {
                // the Home data's stored spheres are for the unscaled model: fit them to the scaled geometry
                var all = new List<V3>();
                foreach (var me in model.Meshes)
                {
                    var pm = HmCore.MeshAttribute(me, HmCore.HPosition);
                    var used = new HashSet<int>(me.Indices.Select(x => (int)x)).Select(k => new V3(pm[k][0], pm[k][1], pm[k][2])).ToList();
                    if (used.Count > 0) me.Bound = HmCore.BoundingSphere(used);
                    all.AddRange(used);
                }
                if (model.ModelBound != null && all.Count > 0) model.ModelBound = HmCore.BoundingSphere(all);
            }
            string mdlPath = Path.Combine(dir, name + ".MDL");
            var mdl = HmCore.WriteMdl(model);
            File.WriteAllBytes(mdlPath, mdl);
            var errs = HmCore.Verify(mdl);
            foreach (var e in errs) log.Add("check: " + e + " (the original may do the same)");

            // textures: original paths, original DDS where unchanged
            int copied = 0, encoded = 0, notWritten = 0;
            var textureNotes = new List<string>();
            foreach (var kv in metas)
            {
                glbMaterialFor.TryGetValue(kv.Key, out var gm);
                foreach (var t in kv.Value.Textures)
                {
                    if (string.IsNullOrEmpty(t.Path)) continue;
                    string rel = t.Path.Replace('/', '\\').TrimStart('\\').Replace('\\', Path.DirectorySeparatorChar).ToUpperInvariant();
                    string dest = Path.Combine(dir, rel);
                    if (written.Contains(dest)) continue;
                    RgbaImage img = null;
                    var si = !string.IsNullOrEmpty(t.Image) ? doc.Images.FirstOrDefault(x => string.Equals(x.Name, t.Image, StringComparison.OrdinalIgnoreCase))
                                                              ?? doc.Images.FirstOrDefault(x => string.Equals(Path.GetFileNameWithoutExtension(x.Name ?? ""), t.Image, StringComparison.OrdinalIgnoreCase)) : null;
                    if (si == null && gm != null && t.SlotName != null && gm.Textures.TryGetValue(t.SlotName, out int ii) && ii < doc.Images.Count) si = doc.Images[ii];
                    if (si != null) img = si.Rgba;
                    byte[] bytes;
                    string note;
                    try { bytes = HmRoundTrip.TextureBytes(t, img, maxTextureSize, out note); }
                    catch (Exception ex) { bytes = null; note = ex.Message; }
                    if (bytes == null)
                    {
                        notWritten++;
                        textureNotes.Add($"{t.Path}: {note}");
                        written.Add(dest);
                        continue;
                    }
                    Directory.CreateDirectory(Path.GetDirectoryName(dest));
                    File.WriteAllBytes(dest, bytes);
                    written.Add(dest);
                    if (note == null) copied++;
                    else
                    {
                        encoded++;
                        textureNotes.Add($"{t.Path}: {note}");
                    }
                }
            }

            var r = new Result
            {
                OutputPath = mdlPath,
                Renamed = renamed,
                Summary = $"rebuilt from Home data: {exact} of {model.Meshes.Count} element(s) exactly, {model.Materials.Count} material(s); textures: {copied} original, {encoded} re-encoded, {notWritten} left to the game's copy",
            };
            r.Details.Add("textures keep their original Home paths and are written under " + dir + " in the game's folder layout");
            if (sidecar == null)
                r.Details.Add("no .home.json next to the GLB, so unchanged textures were re-encoded rather than copied from the originals");
            r.Details.AddRange(doc.Notes.Where(n => n.Contains("blend shape") || n.StartsWith("the skeleton is ")));
            r.Details.AddRange(log.Distinct());
            r.Details.AddRange(textureNotes.Take(40));
            if (textureNotes.Count > 40) r.Details.Add($"... and {textureNotes.Count - 40} more texture notes");
            return r;
        }

        /// <summary>GLB / FBX / OBJ -> GLB / FBX / OBJ, through the same Home conversion (what you see is what the MDL would be).</summary>
        private static Result SourceToModel(string input, SourceDoc doc, string target, string outputDir, OverwriteBehavior overwrite, int maxTextureSize)
        {
            string baseName = Path.GetFileNameWithoutExtension(input);
            var settings = SettingsFor(doc, HomeModelName(input), maxTextureSize);
            settings.Pow2 = false;   // exported textures keep their proportions
            var plan = PlanFor(doc, settings);
            var built = HmConvert.Build(plan, i => ImageAt(doc, i), encode: false);
            var byPath = new Dictionary<string, BuiltTexture>(StringComparer.OrdinalIgnoreCase);
            foreach (var t in built.Textures) byPath[t.Path] = t;

            ExportTextureSource TexFor(string homePath)
            {
                if (!byPath.TryGetValue(homePath, out var bt)) return null;
                string nm = Regex.Replace(bt.FileName, "\\.dds$", "", RegexOptions.IgnoreCase);
                var src = bt.Source;
                if (src.Kind == "image" && src.Tint == null && !(bt.Role == "normalMap" && settings.FlipNormalGreen) && src.Image < doc.Images.Count)
                {
                    var si = doc.Images[src.Image];
                    string mime = ImageCodec.WebMime(si.Bytes);
                    var rgba = si.Rgba;
                    bool fits = maxTextureSize <= 0 || (rgba != null && rgba.Width <= maxTextureSize && rgba.Height <= maxTextureSize);
                    if (mime != null && fits)
                        return new ExportTextureSource { Name = nm, Bytes = si.Bytes, Mime = mime, Ext = mime == "image/jpeg" ? "jpg" : "png" };
                }
                return new ExportTextureSource { Name = nm, Rgba = bt.Preview };
            }

            var scene = HmExport.SceneFromModel(baseName, built.Model, TexFor, built.MeshNames, plan.Materials.Select(m => m.Name).ToList());
            var r = WriteScene(scene, target, outputDir, baseName, overwrite);
            if (r == null)
                return null;
            AddSourceNotes(r, doc, plan);
            r.Details.AddRange(built.Log.Where(l => !l.StartsWith("MDL verified")));
            return r;
        }

        /// <summary>Write an HM model as the old MR04 model type (static models).</summary>
        /// <summary>An MDL scaled and written back as the same type (and HM version) it came in as.</summary>
        private static Result ScaleSameTypeMdl(string input, byte[] bytes, bool legacy, string outputDir, OverwriteBehavior overwrite)
        {
            var notes = new List<string>();
            HmModel model;
            if (legacy)
            {
                model = LegacyMdl04Reader.Read(bytes, out notes);
                if (model.Meshes.Any(m => m.HasDeformers) || notes.Any(n => n.Contains("inverse-bind matrix", StringComparison.OrdinalIgnoreCase)
                    || n.Contains("static transform instance", StringComparison.OrdinalIgnoreCase) || n.Contains("uses transform index", StringComparison.OrdinalIgnoreCase)
                    || n.Contains("blend targets", StringComparison.OrdinalIgnoreCase)))
                    throw new NotSupportedException("This MR04 model has skinning, morph data or scene transforms, which the MR04 writer doesn't write; it can't be scaled.");
                model.LegacyMr04 = true;
            }
            else model = HmCore.ReadMdl(bytes);
            HmScale.ScaleModel(model, ModelScale);
            string name = ReserveName(HomeModelName(input), n => Path.Combine(outputDir, n, n + ".MDL"), overwrite, out bool renamed);
            if (name == null) return null;
            byte[] mdl = HmCore.WriteMdl(model);
            var errs = HmCore.Verify(mdl);
            if (errs.Count > 0) throw new InvalidDataException("the scaled MDL failed its checks: " + string.Join("; ", errs.Take(5)));
            string dir = Path.Combine(outputDir, name);
            Directory.CreateDirectory(dir);
            string mdlPath = Path.Combine(dir, name + ".MDL");
            File.WriteAllBytes(mdlPath, mdl);
            var r = new Result
            {
                OutputPath = mdlPath,
                Renamed = renamed,
                Summary = $"{(legacy ? "MR04" : $"HM 0x{model.Version:X4}")} scaled to {ModelScale * 100:0.##}%: {model.Meshes.Count} element(s), {model.Meshes.Sum(m => m.VertexCount):N0} vertices",
            };
            r.Details.Add("scaled about the model's origin: vertex positions and bounding spheres; materials, textures, normals and UVs are unchanged; texture files are not copied");
            if (HmScale.IsSkinned(model)) r.Details.Add("skinned model: scale its skeleton (SKN) and animations (ANI) by the same % on the ANI / SKN tab, or the mesh won't sit on its bones");
            return r;
        }

        private static Result HmToLegacyMdl04(string input, byte[] bytes, string outputDir, OverwriteBehavior overwrite)
        {
            var model = HmCore.ReadMdl(bytes);
            HmScale.ScaleModel(model, ModelScale);
            model.LegacyMr04 = true;
            string baseName = HomeModelName(input);
            string name = ReserveName(baseName, n => Path.Combine(outputDir, n, n + ".MDL"), overwrite, out bool renamed);
            if (name == null) return null;
            byte[] mdl = HmCore.WriteMdl(model);   // checked by reading it back
            string dir = Path.Combine(outputDir, name);
            Directory.CreateDirectory(dir);
            string mdlPath = Path.Combine(dir, name + ".MDL");
            File.WriteAllBytes(mdlPath, mdl);
            var result = new Result
            {
                OutputPath = mdlPath,
                Renamed = renamed,
                Summary = $"HM 0x{model.Version:X4} written as old type (MR04): {model.Meshes.Count} element(s), {model.Meshes.Sum(m => m.VertexCount):N0} vertices, {model.Materials.Count} material(s)",
            };
            result.Details.Add("materials, texture paths and vertex data are carried over unchanged; texture files are not copied (the paths point at the game's assets)");
            if (model.Materials.Any(m => m.Extra != null && m.Extra.Count > 0))
                result.Details.Add("HM-only material extras have no place in the old type and were left out");
            return result;
        }

        /// <summary>Upgrade a legacy MR04 model resource to the selected modern HM MDL version.</summary>
        private static Result LegacyMdl04ToHm(string input, byte[] bytes, string outputDir, OverwriteBehavior overwrite, ushort modelVersion)
        {
            var model = LegacyMdl04Reader.Read(bytes, out var notes);
            if (model.Meshes.Any(m => m.HasDeformers)
                || notes.Any(n => n.Contains("inverse-bind matrix", StringComparison.OrdinalIgnoreCase)
                              || n.Contains("static transform instance", StringComparison.OrdinalIgnoreCase)
                              || n.Contains("uses transform index", StringComparison.OrdinalIgnoreCase)
                              || n.Contains("blend targets", StringComparison.OrdinalIgnoreCase)))
                throw new NotSupportedException("This MR04 model contains skinning, morph/deformation data or scene transforms. It can be previewed as its base mesh, but that extra data cannot yet be written to HM MDL.");
            HmScale.ScaleModel(model, ModelScale);
            model.Version = modelVersion;
            int tangentsAdded = PrepareLegacyModelForHmWrite(model, out int windingFlipped);
            if (tangentsAdded > 0)
                notes.Add($"generated a fallback tangent stream for {tangentsAdded} submesh(es) that did not have legacy IN.tangent data; the old format does not store a tangent stream on every submesh");
            if (windingFlipped > 0)
                notes.Add($"flipped triangle winding in {windingFlipped} submesh(es) where the legacy faces predominantly pointed away from their vertex normals");
            string baseName = HomeModelName(input);
            string name = ReserveName(baseName, n => Path.Combine(outputDir, n, n + ".MDL"), overwrite, out bool renamed);
            if (name == null) return null;
            string dir = Path.Combine(outputDir, name);
            Directory.CreateDirectory(dir);
            string mdlPath = Path.Combine(dir, name + ".MDL");
            byte[] mdl = HmCore.WriteMdl(model);
            var verify = HmCore.Verify(mdl);
            if (verify.Count > 0)
                throw new InvalidDataException("the converted HM MDL failed verification: " + string.Join("; ", verify));
            File.WriteAllBytes(mdlPath, mdl);
            var result = new Result
            {
                OutputPath = mdlPath,
                Renamed = renamed,
                Summary = $"legacy MR04 upgraded to HM 0x{modelVersion:X4}: {model.Meshes.Count} element(s), {model.Meshes.Sum(m => m.VertexCount):N0} vertices, {model.Meshes.Sum(m => HmCore.DecodeTriangles(m.Indices, m.Prim).Count):N0} triangles, {model.Materials.Count} material(s)",
            };
            result.Details.Add("material definitions and original texture paths are retained; texture files are not copied because MR04 stores game-relative asset references");
            result.Details.AddRange(notes);
            return result;
        }

        /// <summary>
        /// The HM writer/validator expects a bounding sphere and tangent field on every mesh.
        /// MR04 submeshes omit tangents in many scene assets, so create a stable orthogonal
        /// fallback only for the explicit MR04 -> HM upgrade path.
        /// </summary>
        private static int PrepareLegacyModelForHmWrite(HmModel model, out int windingFlipped)
        {
            int tangentsAdded = 0;
            windingFlipped = 0;
            foreach (var mesh in model.Meshes)
            {
                var positions = HmCore.MeshAttribute(mesh, HmCore.HPosition);
                var normals = HmCore.MeshAttribute(mesh, HmCore.HNormal);
                if (positions == null || normals == null || positions.Count != mesh.VertexCount || normals.Count != mesh.VertexCount)
                    throw new InvalidDataException("legacy mesh is missing readable position or normal data");

                // Bounds are not part of the legacy SubMeshResource record. Recompute the
                // sphere from its position stream so HM validation and culling have a valid bound.
                // Match the HM build pipeline: if most clear faces oppose their normals,
                // invert the winding. A strip is expanded to a triangle list only in this case.
                int agree = 0, considered = 0;
                var triangles = HmCore.DecodeTriangles(mesh.Indices, mesh.Prim);
                foreach (var tri in triangles)
                {
                    V3 a = new V3(positions[tri[0]][0], positions[tri[0]][1], positions[tri[0]][2]);
                    V3 b = new V3(positions[tri[1]][0], positions[tri[1]][1], positions[tri[1]][2]);
                    V3 c = new V3(positions[tri[2]][0], positions[tri[2]][1], positions[tri[2]][2]);
                    V3 face = V3.Cross(b - a, c - a);
                    V3 normal = new V3(normals[tri[0]][0] + normals[tri[1]][0] + normals[tri[2]][0],
                                       normals[tri[0]][1] + normals[tri[1]][1] + normals[tri[2]][1],
                                       normals[tri[0]][2] + normals[tri[1]][2] + normals[tri[2]][2]);
                    double lf = face.Length, ln = normal.Length;
                    if (lf < 1e-12 || ln < 1e-6) continue;
                    double facing = V3.Dot(face, normal) / (lf * ln);
                    if (Math.Abs(facing) < 0.3) continue;
                    considered++;
                    if (facing > 0) agree++;
                }
                if (considered > 0 && agree < considered * 0.5)
                {
                    mesh.Indices = triangles.SelectMany(t => new[] { (ushort)t[0], (ushort)t[2], (ushort)t[1] }).ToArray();
                    mesh.Prim = HmCore.PrimTriangles;
                    windingFlipped++;
                }

                var meshPoints = positions.Select(p => new V3(p[0], p[1], p[2])).ToList();
                mesh.Bound = HmCore.BoundingSphere(meshPoints);

                if (mesh.Fields.Any(f => f.Name == HmCore.HTangent)) continue;
                if (mesh.Stride + 12 > byte.MaxValue)
                    throw new InvalidDataException("legacy mesh vertex stride is too large to add the HM tangent field");
                int oldStride = mesh.Stride;
                byte[] expanded = new byte[mesh.VertexCount * (oldStride + 12)];
                for (int i = 0; i < mesh.VertexCount; i++)
                {
                    Buffer.BlockCopy(mesh.Vertices, i * oldStride, expanded, i * (oldStride + 12), oldStride);
                    double nx = normals[i][0], ny = normals[i][1], nz = normals[i][2];
                    // Cross the normal with an axis that is not nearly parallel to it.
                    double ax = Math.Abs(ny) < 0.9 ? 0 : 1;
                    double ay = Math.Abs(ny) < 0.9 ? 1 : 0;
                    double tx = ny * 0 - nz * ay;
                    double ty = nz * ax - nx * 0;
                    double tz = nx * ay - ny * ax;
                    double len = Math.Sqrt(tx * tx + ty * ty + tz * tz);
                    if (len < 1e-12) { tx = 1; ty = 0; tz = 0; len = 1; }
                    int at = i * (oldStride + 12) + oldStride;
                    HmCore.PutF32(expanded, at, (float)(tx / len));
                    HmCore.PutF32(expanded, at + 4, (float)(ty / len));
                    HmCore.PutF32(expanded, at + 8, (float)(tz / len));
                }
                mesh.Vertices = expanded;
                mesh.Stride = oldStride + 12;
                mesh.Fields.Add(new HmField { Name = HmCore.HTangent, Offset = (byte)oldStride, Type = HmCore.StFloat, Count = 3, Normalised = 0 });
                tangentsAdded++;
            }
            if (model.Version < 0x0104)
            {
                var allPoints = new List<V3>();
                foreach (var mesh in model.Meshes)
                {
                    var positions = HmCore.MeshAttribute(mesh, HmCore.HPosition);
                    foreach (int index in new HashSet<int>(mesh.Indices.Select(x => (int)x)))
                        allPoints.Add(new V3(positions[index][0], positions[index][1], positions[index][2]));
                }
                model.ModelBound = HmCore.BoundingSphere(allPoints);
            }
            return tangentsAdded;
        }

        /// <summary>Home MDL -> GLB / FBX / OBJ. Textures are found from the MDL's own paths (see FindHomeTexture).</summary>
        /// <summary>
        /// Export scene of an MDL with its textures (found from the MDL's own paths). With <paramref name="homeData"/> it carries
        /// everything needed to rebuild the MDL. Missing textures are listed in <paramref name="notes"/>.
        /// </summary>
        internal static ExportScene MdlScene(string input, bool homeData, int maxTextureSize, out HmModel model, List<string> notes)
        {
            byte[] mdlBytes = File.ReadAllBytes(input);
            bool legacyMr04 = LegacyMdl04Reader.LooksLike(mdlBytes);
            if (legacyMr04)
            {
                model = LegacyMdl04Reader.Read(mdlBytes, out var legacyNotes);
                notes.AddRange(legacyNotes);
                notes.Add("legacy MR04 model: static geometry and material/texture references are read from the old HDK resource format");
            }
            else
            {
                model = HmCore.ReadMdl(mdlBytes, false);
            }
            HmScale.ScaleModel(model, ModelScale);   // 1 outside a scaled conversion (preview, animation export)
            var missing = new List<string>();
            var resolver = new FileResolver(input);
            // inside a Home object, clothing materials take their textures from the object's bindings
            var overrides = legacyMr04 ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) : HomeObjects.TextureOverrides(input, model, notes);
            ExportTextureSource TexFor(string homePath)
            {
                string found = homePath != null && overrides.TryGetValue(homePath, out var bound) && File.Exists(bound) ? bound : FindHomeTexture(input, homePath, resolver);
                if (found == null) { missing.Add(homePath); return null; }
                var bytes = File.ReadAllBytes(found);
                var info = Dds.ReadInfo(bytes);
                var src = new ExportTextureSource { Name = Path.GetFileNameWithoutExtension(found), SourcePath = found, Info = info };
                if (info != null && info.Cube)
                    return src;   // cube maps (reflections) have no glTF form; the MDL keeps pointing at the original
                var img = ImageCodec.Decode(bytes, found);
                if (maxTextureSize > 0) img = Dds.Prepare(img, false, maxTextureSize);
                src.Rgba = img;
                return src;
            }
            var scene = HmExport.SceneFromModel(Path.GetFileNameWithoutExtension(input), model, TexFor, homeData: homeData);
            if (scene.Meshes.Count == 0)
                throw new InvalidDataException("The MDL has no meshes that can be exported.");
            foreach (var p in missing.Distinct(StringComparer.OrdinalIgnoreCase))
                notes.Add("texture not found: " + p);
            if (missing.Count > 0)
                notes.Add("put the MDL inside its extracted scene/object folder (or its DDS files next to it or in a TEXTURES folder) so its textures can be found");
            return scene;
        }

        /// <summary>Home MDL -> GLB / FBX / OBJ. Skinned models get their skeleton (and a clip of the same name) when found beside them.</summary>
        private static Result MdlToModel(string input, string target, string outputDir, OverwriteBehavior overwrite, int maxTextureSize)
        {
            if (target == "MDL")
                throw new NotSupportedException("The file is already MDL.");
            string baseName = Path.GetFileNameWithoutExtension(input);
            var notes = new List<string>();
            bool homeData = target == "GLB" || target == "FBX";   // GLB and FBX carry everything needed to rebuild the MDL
            var scene = MdlScene(input, homeData, maxTextureSize, out var model, notes);

            bool skinned = model.Meshes.Any(HmSkinning.IsSkinned);
            if (skinned && target != "OBJ")
            {
                string skn = AnimationConverter.FindSkeletonByKey(input, model.Skeleton, out var sk);
                if (sk != null)
                {
                    AnimationConverter.AddSkeleton(scene, sk);
                    int n = AnimationConverter.AttachSkin(scene, model);
                    notes.Add($"skeleton {Path.GetFileName(skn)} ({sk.Joints.Count} joints) attached to {n} skinned mesh(es)");
                    if (HomeObjects.IsBuiltIn(skn)) notes.Add($"the skeleton is the {HomeObjects.BuiltInLabel(skn)} (clothing objects don't carry the avatar skeleton)");
                    var clips = new List<string>();
                    string ani = Path.ChangeExtension(skn, ".ani");
                    if (!File.Exists(ani)) ani = Path.ChangeExtension(input, ".ani");
                    if (File.Exists(ani)) clips.Add(ani);
                    // in a Home object: every clip in it made for this skeleton (a companion's idle / walk / run ...)
                    string objRoot = HomeObjects.ObjectRoot(input);
                    if (objRoot != null && target != "OBJ")
                    {
                        var joints = new HashSet<uint>(sk.Joints.Select(j => j.Hash));
                        IEnumerable<string> anis;
                        try { anis = Directory.EnumerateFiles(objRoot, "*.ani", HomeObjects.CIDeep).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList(); }
                        catch (Exception) { anis = Enumerable.Empty<string>(); }
                        foreach (var f in anis)
                        {
                            if (clips.Count >= 64) { notes.Add("more than 64 clips in the object; the first 64 were included"); break; }
                            if (clips.Contains(f, StringComparer.OrdinalIgnoreCase)) continue;
                            try
                            {
                                var c = HmAnimation.Read(File.ReadAllBytes(f));
                                if (c.Items.Count > 0 && c.Items.Count(i => joints.Contains(i.Hash)) * 10 >= c.Items.Count * 9) clips.Add(f);
                            }
                            catch (Exception) { }
                        }
                    }
                    foreach (var f in clips)
                    {
                        try
                        {
                            AnimationConverter.AddClip(scene, HmAnimation.Read(File.ReadAllBytes(f)), Path.GetFileNameWithoutExtension(f), notes);
                        }
                        catch (Exception ex) { notes.Add($"{Path.GetFileName(f)} could not be read: {ex.Message}"); }
                    }
                    if (clips.Count > 0) notes.Add($"{clips.Count} animation(s) included: " + string.Join(", ", clips.Select(Path.GetFileNameWithoutExtension).Take(12)) + (clips.Count > 12 ? ", ..." : ""));
                }
                else notes.Add($"the model is skinned (skeleton key 0x{model.Skeleton:x8}, {model.Word8} joints) but no .SKN with that key was found nearby, so it has no bones in the export; its skin weights are still kept as Home data for converting back. Put the .SKN next to the MDL to get the bones");
            }
            else if (skinned) notes.Add("the model is skinned; OBJ has no skeletons, so it was exported in its bind pose");

            var r = WriteScene(scene, target, outputDir, baseName, overwrite);
            if (r == null)
                return null;
            if (scene.Home != null)
            {
                scene.Home.SourceMdl = Path.GetFullPath(input);
                string sidecar = SidecarPath(r.OutputPath);
                File.WriteAllText(sidecar, System.Text.Json.JsonSerializer.Serialize(scene.Home, HmRoundTrip.JsonIndented), new UTF8Encoding(false));
                string fmt = target == "FBX" ? "FBX" : "GLB";
                r.Details.Add($"Home data saved in the {fmt} and in {Path.GetFileName(sidecar)} - converting this {fmt} back to MDL rebuilds the original materials, texture slots, vertex layout and skin (keep the .home.json next to the {fmt} if you edit it in Blender)");
                if (target == "FBX") r.Details.Add("FBX: lightmap UVs, vertex colours, tangents and skin weights are in the file; the original strips and extra vertex fields are in extra nodes that only this tool reads (Blender drops them on re-export, and they are then recalculated)");
            }
            r.Details.AddRange(scene.Notes);
            r.Details.AddRange(notes);
            int shapeCount = model.Meshes.Sum(m => m.Shapes.Count);
            if (shapeCount > 0)
                r.Details.Add(target == "OBJ" ? "the model has blend shapes, which OBJ can't hold; use FBX or GLB to keep them"
                    : $"{shapeCount} blend shape(s) included as {(target == "FBX" ? "shape keys" : "morph targets")}, under the names the game uses where they are known");
            if (model.Meshes.Any(m => m.HasDeformers))
                r.Details.Add("some elements have cloth or other deformer data, which isn't exported");
            return r;
        }

        /// <summary>
        /// Find a texture an MDL refers to (e.g. \ENVIRONMENTS\...\TEXTURES\NAME_C.DDS): the full path under any folder
        /// above the MDL, then the file name next to the MDL, in a TEXTURES folder beside or above it, or nearby.
        /// </summary>
        public static string FindHomeTexture(string mdlPath, string homePath, FileResolver resolver = null)
        {
            if (string.IsNullOrWhiteSpace(homePath)) return null;
            string rel = homePath.Replace('/', '\\').TrimStart('\\').Replace('\\', Path.DirectorySeparatorChar);
            string file = FileResolver.BaseName(homePath);
            string dir = Path.GetDirectoryName(Path.GetFullPath(mdlPath));
            try
            {
                for (string d = dir; !string.IsNullOrEmpty(d); d = Path.GetDirectoryName(d))
                {
                    string c = Path.Combine(d, rel);
                    if (File.Exists(c)) return c;
                }
                foreach (var c in new[]
                {
                    Path.Combine(dir, file),
                    Path.Combine(dir, "TEXTURES", file),
                    Path.Combine(Path.GetDirectoryName(dir) ?? dir, "TEXTURES", file),
                    Path.Combine(Path.GetDirectoryName(dir) ?? dir, file),
                })
                    if (File.Exists(c)) return c;
            }
            catch (Exception)
            {
                // invalid characters in the stored path: fall through to the name search
            }
            return (resolver ?? new FileResolver(mdlPath)).FindPath(file, true);
        }

        private static void ValidateHkxExportTargetVersion(string sourceContentsVersion, HkxExportTargetVersion targetVersion)
        {
            if (string.IsNullOrWhiteSpace(sourceContentsVersion))
                throw new InvalidDataException("The imported HKX does not declare a readable Havok contents version.");

            if (targetVersion == HkxExportTargetVersion.PreserveSource)
                return;

            bool sourceHome5 = string.Equals(sourceContentsVersion, HomeHkxContentsVersion, StringComparison.Ordinal);
            bool sourceLegacy33 = string.Equals(sourceContentsVersion, Legacy33HkxContentsVersion, StringComparison.Ordinal);
            if (targetVersion == HkxExportTargetVersion.HomeHavok500R1 && (sourceHome5 || sourceLegacy33))
                return;
            if (targetVersion == HkxExportTargetVersion.LegacyHavok330B2 && (sourceHome5 || sourceLegacy33))
                return;

            if (targetVersion == HkxExportTargetVersion.HomeHavok500R1)
                throw new NotSupportedException(
                    $"Cross-version HKX export from '{sourceContentsVersion}' to '{HomeHkxContentsVersion}' is not supported. " +
                    "Supported source profiles are PlayStation Home Havok 5.0.0-r1 and Havok 3.3.0-b2.");
            if (targetVersion == HkxExportTargetVersion.LegacyHavok330B2)
                throw new NotSupportedException(
                    $"Cross-version HKX export from '{sourceContentsVersion}' to '{Legacy33HkxContentsVersion}' is not supported. " +
                    "Supported source profiles are PlayStation Home Havok 5.0.0-r1 and Havok 3.3.0-b2.");

            throw new NotSupportedException($"HKX export target '{targetVersion}' is not supported.");
        }

        private static int CountHome5RigidBodies(byte[] bytes, HkxPackfile packfile)
        {
            static uint ReadU32(byte[] data, int offset) =>
                ((uint)data[offset] << 24) | ((uint)data[offset + 1] << 16) |
                ((uint)data[offset + 2] << 8) | data[offset + 3];

            var classSection = packfile.Sections.FirstOrDefault(section => section.Tag == "__classnames__");
            var dataSection = packfile.Sections.FirstOrDefault(section => section.Tag == "__data__");
            if (classSection == null || dataSection == null)
                throw new InvalidDataException("Home Havok 5 rigid-body inventory requires __classnames__ and __data__ sections.");

            var classNames = new Dictionary<uint, string>();
            int classPos = classSection.AbsoluteDataStart;
            int classEnd = checked(classPos + classSection.LocalFixupsOffset);
            if (classPos < 0 || classEnd < classPos || classEnd > bytes.Length)
                throw new InvalidDataException("Home Havok 5 class-name pool bounds are invalid.");
            while (classPos + 5 < classEnd)
            {
                uint signature = ReadU32(bytes, classPos);
                if (signature == uint.MaxValue || bytes[classPos + 4] != 0x09) break;
                int nameStart = classPos + 5;
                int nameEnd = Array.IndexOf(bytes, (byte)0, nameStart, classEnd - nameStart);
                if (nameEnd < 0) throw new InvalidDataException("Home Havok 5 class-name pool contains an unterminated entry.");
                string name = Encoding.ASCII.GetString(bytes, nameStart, nameEnd - nameStart);
                classNames[(uint)(nameStart - classSection.AbsoluteDataStart)] = name;
                classPos = nameEnd + 1;
            }

            int virtualStart = checked(dataSection.AbsoluteDataStart + dataSection.VirtualFixupsOffset);
            int virtualEnd = checked(dataSection.AbsoluteDataStart + dataSection.ImportsOffset);
            if (virtualStart < dataSection.AbsoluteDataStart || virtualEnd < virtualStart || virtualEnd > bytes.Length)
                throw new InvalidDataException("Home Havok 5 class-name or virtual-fixup table bounds are invalid.");
            int rigidBodyCount = 0;
            for (int offset = virtualStart; offset + 12 <= virtualEnd; offset += 12)
            {
                uint objectOffset = ReadU32(bytes, offset);
                if (objectOffset == uint.MaxValue) continue;
                uint classNameOffset = ReadU32(bytes, offset + 8);
                if (classNames.TryGetValue(classNameOffset, out string className) && className == "hkpRigidBody")
                    rigidBodyCount++;
            }
            return rigidBodyCount;
        }

        private static byte[] BuildLegacy33HkxFromHome5(byte[] sourceBytes, string outputName)
        {
            var sourcePackfile = HkxPackfile.Read(sourceBytes);
            if (!string.Equals(sourcePackfile.ContentsVersion, HomeHkxContentsVersion, StringComparison.Ordinal) ||
                sourcePackfile.LittleEndian || sourcePackfile.PointerSize != 4 || sourcePackfile.FileVersion != 5)
                throw new NotSupportedException("The Havok 5 to 3.3 converter requires a big-endian, 32-bit PlayStation Home Havok-5.0.0-r1 packfile.");

            int sourceRigidBodyCount = CountHome5RigidBodies(sourceBytes, sourcePackfile);
            var sourceBodies = Mdl2Hkx.HkxReader.Read(sourceBytes);
            int decodedRigidBodyCount = sourceBodies.Select(body => body.HavokBodyOffset).Where(offset => offset > 0).Distinct().Count();
            if (sourceRigidBodyCount == 0 || decodedRigidBodyCount != sourceRigidBodyCount)
                throw new NotSupportedException(
                    $"The Home Havok 5 reader decoded collision geometry for {decodedRigidBodyCount} of {sourceRigidBodyCount} rigid bodies. " +
                    "The 3.3 conversion was stopped to avoid silently omitting a source collision body.");
            // Meshes (and anything that isn't a plain convex hull): native 3.3 MOPP / simple-mesh bodies, triangles kept.
            if (sourceBodies.Any(b => !string.Equals(b.Kind, "convex", StringComparison.OrdinalIgnoreCase) || b.Planes == null || b.Planes.Length < 4))
                return BuildLegacy33MeshHkx(sourceBodies, outputName, null);
            byte[] written = Mdl2Hkx.HkxLegacy33Writer.BuildFromHome5(sourceBodies, outputName);
            ValidateWrittenHkxVersion(written, Legacy33HkxContentsVersion);

            // Re-open with Nautilus' independent legacy reflection/geometry reader. A source
            // mesh may become several spatial convex pieces, but every source triangle must
            // be enclosed by at least one piece carrying that source body's name.
            var readBack = HkxCollisionJson.ReadDocument(written, Path.GetFileNameWithoutExtension(outputName) + ".HKX");
            var convertedBodies = readBack.LegacyCollisionBodies ?? new List<HkxJsonLegacyCollisionBody>();
            if (convertedBodies.Count < sourceBodies.Count || (readBack.LegacyCollisionMeshBodies?.Count ?? 0) > 0)
                throw new InvalidDataException(
                    $"Havok 3.3 read-back found {convertedBodies.Count} direct convex bodies and {readBack.LegacyCollisionMeshBodies?.Count ?? 0} mesh bodies; expected at least {sourceBodies.Count} direct convex pieces.");

            foreach (var convertedBody in convertedBodies)
            {
                var geometry = convertedBody.ShapeLocalGeometry;
                if (geometry == null || geometry.Vertices == null || geometry.Vertices.Count < 4 ||
                    geometry.PlaneEquations == null || geometry.PlaneEquations.Count < 4)
                    throw new InvalidDataException($"Havok 3.3 read-back did not recover a valid convex hull for body '{convertedBody.BodyName}'.");
                foreach (var plane in geometry.PlaneEquations)
                    if (plane == null || plane.Count < 4 || plane.Any(v => double.IsNaN(v) || double.IsInfinity(v)))
                        throw new InvalidDataException($"Havok 3.3 read-back body '{convertedBody.BodyName}' contains an invalid plane equation.");
            }

            int matchedPieceCount = 0;
            for (int sourceBodyIndex = 0; sourceBodyIndex < sourceBodies.Count; sourceBodyIndex++)
            {
                var sourceBody = sourceBodies[sourceBodyIndex];
                string sourceName = sourceBody.Name ?? string.Empty;
                // The writer encodes the stable source-body index before the readable name,
                // so names with shared prefixes cannot be mistaken for each other.
                string targetNamePrefix = $"Collision|b{sourceBodyIndex:D4}_";
                var matchingPieces = convertedBodies.Where(body => !string.IsNullOrEmpty(body.BodyName) &&
                    body.BodyName.StartsWith(targetNamePrefix, StringComparison.OrdinalIgnoreCase)).ToList();
                if (matchingPieces.Count == 0)
                    throw new InvalidDataException($"Havok 3.3 read-back did not retain an identifiable target piece for source body '{sourceName}'.");
                matchedPieceCount += matchingPieces.Count;

                bool PieceContains(HkxJsonLegacyCollisionBody piece, Mdl2Hkx.Vec3 point)
                {
                    var planes = piece.ShapeLocalGeometry.PlaneEquations;
                    foreach (var plane in planes)
                    {
                        double normalLength = Math.Sqrt(plane[0] * plane[0] + plane[1] * plane[1] + plane[2] * plane[2]);
                        double signedDistance = plane[0] * point.X + plane[1] * point.Y + plane[2] * point.Z + plane[3];
                        if (signedDistance > 0.01 * Math.Max(1.0, normalLength)) return false;
                    }
                    return true;
                }

                if (string.Equals(sourceBody.Kind, "convex", StringComparison.OrdinalIgnoreCase))
                {
                    if (matchingPieces.Count != 1)
                        throw new InvalidDataException($"Source convex body '{sourceName}' should remain one target hull, but read-back found {matchingPieces.Count} pieces.");
                    var geometry = matchingPieces[0].ShapeLocalGeometry;
                    if (geometry.Vertices.Count != sourceBody.Verts.Length)
                        throw new InvalidDataException($"Havok 3.3 read-back changed the vertex count of source convex body '{sourceName}'.");
                    for (int v = 0; v < sourceBody.Verts.Length; v++)
                    {
                        var expected = sourceBody.Verts[v];
                        var actual = geometry.Vertices[v];
                        if (Math.Abs(expected.X - actual.X) > 1e-4 || Math.Abs(expected.Y - actual.Y) > 1e-4 || Math.Abs(expected.Z - actual.Z) > 1e-4)
                            throw new InvalidDataException($"Havok 3.3 read-back changed source convex vertex {v} in body '{sourceName}'.");
                    }
                    foreach (var vertex in sourceBody.Verts)
                        if (!PieceContains(matchingPieces[0], vertex))
                            throw new InvalidDataException($"Havok 3.3 read-back hull for '{sourceName}' does not enclose one of its original convex vertices.");
                }
                else if (sourceBody.Tris != null && sourceBody.Tris.Length > 0)
                {
                    // Validate triangle coverage, not just per-vertex coverage: all three
                    // corners of every source triangle must lie in the same target piece.
                    for (int ti = 0; ti < sourceBody.Tris.Length; ti++)
                    {
                        var triangle = sourceBody.Tris[ti];
                        var a = sourceBody.Verts[triangle.Item1];
                        var b = sourceBody.Verts[triangle.Item2];
                        var c = sourceBody.Verts[triangle.Item3];
                        if (triangle.Item1 == triangle.Item2 || triangle.Item2 == triangle.Item3 || triangle.Item3 == triangle.Item1 ||
                            Mdl2Hkx.Vec3.Cross(b - a, c - a).Length <= 1e-12)
                            continue; // Zero-area source triangles have no collision surface.
                        if (!matchingPieces.Any(piece => PieceContains(piece, a) && PieceContains(piece, b) && PieceContains(piece, c)))
                            throw new InvalidDataException($"Havok 3.3 read-back pieces for '{sourceName}' do not enclose source triangle {ti} in one convex piece.");
                    }
                }
                else
                {
                    foreach (var vertex in sourceBody.Verts)
                        if (!matchingPieces.Any(piece => PieceContains(piece, vertex)))
                            throw new InvalidDataException($"Havok 3.3 read-back pieces for '{sourceName}' do not enclose source vertex ({vertex.X}, {vertex.Y}, {vertex.Z}).");
                }
            }
            if (matchedPieceCount != convertedBodies.Count)
                throw new InvalidDataException($"Havok 3.3 read-back contains {convertedBodies.Count - matchedPieceCount} target body/ies that could not be associated with a source rigid body.");

            return written;
        }

        /// <summary>Home 5 bodies as native Havok 3.3 MOPP mesh bodies, read back and compared triangle by triangle.</summary>
        private static byte[] BuildLegacy33MeshHkx(IList<Mdl2Hkx.HkxBody> sourceBodies, string outputName, List<string> notes)
        {
            var meshes = HkxLegacy33MeshWriter.FromBodies(sourceBodies, notes);
            if (meshes.Count == 0) throw new InvalidDataException("The source has no collision triangles to write.");
            byte[] written = HkxLegacy33MeshWriter.Build(meshes);
            ValidateWrittenHkxVersion(written, Legacy33HkxContentsVersion);
            var back = HkxCollisionJson.ReadDocument(written, Path.GetFileNameWithoutExtension(outputName) + ".HKX");
            var mb = back.LegacyCollisionMeshBodies ?? new List<HkxJsonLegacyCollisionMeshBody>();
            if (mb.Count != meshes.Count || (back.LegacyCollisionBodies?.Count ?? 0) != 0)
                throw new InvalidDataException($"Havok 3.3 read-back found {mb.Count} mesh bodies; expected {meshes.Count}.");
            for (int i = 0; i < meshes.Count; i++)
            {
                var g = mb[i].MeshLocalGeometry;
                var m = meshes[i];
                if (g == null || g.VertexCount != m.Vertices.Count || g.TriangleCount != m.Triangles.Count)
                    throw new InvalidDataException($"Havok 3.3 read-back changed body '{m.Name}'.");
                for (int v = 0; v < m.Vertices.Count; v++)
                    if (Math.Abs(g.VerticesVector4[v][0] - (float)m.Vertices[v].X) > 1e-6 || Math.Abs(g.VerticesVector4[v][1] - (float)m.Vertices[v].Y) > 1e-6 || Math.Abs(g.VerticesVector4[v][2] - (float)m.Vertices[v].Z) > 1e-6)
                        throw new InvalidDataException($"Havok 3.3 read-back changed a vertex of body '{m.Name}'.");
                for (int k = 0; k < m.Triangles.Count; k++)
                {
                    var tr = g.Triangles[k];
                    if (tr.A != m.Triangles[k][0] || tr.B != m.Triangles[k][1] || tr.C != m.Triangles[k][2])
                        throw new InvalidDataException($"Havok 3.3 read-back changed a triangle of body '{m.Name}'.");
                }
                if (mb[i].MoppCodeDataByteCount <= 0) throw new InvalidDataException($"Havok 3.3 read-back body '{m.Name}' has no MOPP code.");
            }
            notes?.Add($"{meshes.Count} static hkRigidBody / hkMoppBvTreeShape / hkSimpleMeshShape body(ies), {meshes.Sum(m => m.Triangles.Count):N0} triangles, laid out like THE_HUB.HKX; vertices in world space with an identity fixed motion; MOPP code generated and checked against every triangle");
            return written;
        }

        private static List<string> BuildLegacy33ConversionDetails(byte[] sourceBytes, byte[] outputBytes)
        {
            var sourceBodies = Mdl2Hkx.HkxReader.Read(sourceBytes);
            var outDoc = HkxCollisionJson.ReadDocument(outputBytes, "converted.HKX");
            if ((outDoc.LegacyCollisionMeshBodies?.Count ?? 0) > 0)
            {
                var notes = new List<string>();
                HkxLegacy33MeshWriter.FromBodies(sourceBodies, notes);
                notes.Add($"Wrote {outDoc.LegacyCollisionMeshBodies.Count} native Havok 3.3 MOPP mesh body(ies) ({outDoc.LegacyCollisionMeshBodies.Sum(b => b.MeshLocalGeometry?.TriangleCount ?? 0):N0} triangles) from {sourceBodies.Count} source body(ies): the triangles are kept as they are, in world space, with an identity fixed motion; the MOPP code was regenerated and checked against every triangle.");
                notes.Add("Physics materials, collision filters and dynamic motion are not carried over: every body is static, as in the shipped 3.3 collision files.");
                return notes;
            }
            var targetDocument = HkxCollisionJson.ReadDocument(outputBytes, "converted.HKX");
            var targetBodies = targetDocument.LegacyCollisionBodies ?? new List<HkxJsonLegacyCollisionBody>();
            var details = new List<string>();
            int directConvexCount = sourceBodies.Count(body => string.Equals(body.Kind, "convex", StringComparison.OrdinalIgnoreCase));
            int meshCount = sourceBodies.Count(body => string.Equals(body.Kind, "mesh", StringComparison.OrdinalIgnoreCase));
            int meshPieceCount = 0;
            int degenerateTriangleCount = 0;

            details.Add($"Created {targetBodies.Count} separate static hkRigidBody / hkConvexVerticesShape pieces from {sourceBodies.Count} source rigid bodies ({directConvexCount} direct convex bodies and {meshCount} decomposed mesh bodies).");
            details.Add($"Convex hull builder: {Mdl2Hkx.HkxLegacy33Writer.HullAlgorithmRevision}; exact duplicate positions are welded and triangle connectivity is determined by shared geometric edges. Near-planar classification uses max(0.00005 m, cluster diagonal × 1e-6); incremental hulls that miss a source point by more than 0.5 mm are rebuilt from verified supporting planes.");
            for (int sourceBodyIndex = 0; sourceBodyIndex < sourceBodies.Count; sourceBodyIndex++)
            {
                var sourceBody = sourceBodies[sourceBodyIndex];
                string targetPrefix = $"Collision|b{sourceBodyIndex:D4}_";
                int pieceCount = targetBodies.Count(body => !string.IsNullOrEmpty(body.BodyName) &&
                    body.BodyName.StartsWith(targetPrefix, StringComparison.OrdinalIgnoreCase));
                if (string.Equals(sourceBody.Kind, "mesh", StringComparison.OrdinalIgnoreCase))
                {
                    meshPieceCount += pieceCount;
                    if (sourceBody.Tris != null)
                    {
                        foreach (var triangle in sourceBody.Tris)
                        {
                            var a = sourceBody.Verts[triangle.Item1];
                            var b = sourceBody.Verts[triangle.Item2];
                            var c = sourceBody.Verts[triangle.Item3];
                            if (triangle.Item1 == triangle.Item2 || triangle.Item2 == triangle.Item3 || triangle.Item3 == triangle.Item1 ||
                                Mdl2Hkx.Vec3.Cross(b - a, c - a).Length <= 1e-12)
                                degenerateTriangleCount++;
                        }
                    }
                }
                details.Add($"Source body {sourceBodyIndex + 1} '{sourceBody.Name}': {pieceCount} target convex piece(s).");
            }
            details.Add($"Mesh decomposition produced {meshPieceCount} convex pieces. Exact duplicate vertex positions are welded first; edge-connected surface components are then split by deterministic adjacency-grown local clusters, capped at 48 triangles / 64 welded positions per piece.");
            details.Add("Direct convex source bodies retain their decoded world-space vertices and plane equations. Mesh pieces are convex approximations of their assigned source triangles; concavities within a piece may be filled and neighbouring pieces may overlap.");
            details.Add("MOPP bytecode, original mesh triangle topology, materials, filters, constraints and dynamic motion behaviour are not preserved. Every emitted target body is static/fixed, and source transforms are baked into world-space vertices and planes.");
            details.Add("Planar/near-planar clusters are extruded to at least 2 mm total (±1 mm minimum along the fitted plane normal, with allowance for source deviation) so the legacy target receives a closed 3-D convex shape.");
            if (degenerateTriangleCount > 0)
                details.Add($"Omitted {degenerateTriangleCount} repeated-index / zero-area mesh triangle(s); these have no collision surface.");
            details.Add("The legacy hkPhysicsSystem.rigidBodies array and all local/global/virtual fixups were rebuilt. Read-back requires every non-degenerate source mesh triangle to fit within one target piece; incomplete or undecodable source geometry aborts conversion.");
            return details;
        }

        private static bool Legacy33ClassDerivesFrom(HkxCollisionDocument document, string className, string baseClassName)
        {
            if (document?.Packfile?.ClassSchemas == null || string.IsNullOrWhiteSpace(className) || string.IsNullOrWhiteSpace(baseClassName))
                return false;
            var schemas = document.Packfile.ClassSchemas.Where(s => s != null && !string.IsNullOrWhiteSpace(s.Name))
                .GroupBy(s => s.Name, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            var visited = new HashSet<string>(StringComparer.Ordinal);
            string current = className;
            while (!string.IsNullOrWhiteSpace(current) && visited.Add(current))
            {
                if (string.Equals(current, baseClassName, StringComparison.Ordinal)) return true;
                if (!schemas.TryGetValue(current, out var schema)) return false;
                current = schema.ParentClassName;
            }
            return false;
        }

        private static void RequireLegacy33FixedMotion(HkxCollisionDocument document, int bodyOffset,
            int? motionOffset, string motionClassName, string bodyName)
        {
            // Fixed/keyframed motion subclasses may carry the same reflected motionState.transform.
            // We accept a class only when its schema proves it derives from hkMotion, the source
            // body explicitly has both fixed flags set, and the parser extracted the complete matrix.
            if (!Legacy33ClassDerivesFrom(document, motionClassName, "hkMotion"))
                throw new NotSupportedException(
                    $"Legacy body '{bodyName}' uses motion class '{motionClassName ?? "(unknown)"}', which is not reflected as an hkMotion subclass.");

            var bodyObjects = document.Packfile.VirtualObjects?.Where(o => o != null &&
                o.ObjectOffset == (uint)bodyOffset && string.Equals(o.ClassName, "hkRigidBody", StringComparison.Ordinal)).ToList();
            if (bodyObjects == null || bodyObjects.Count != 1 || bodyObjects[0].DecodedFields == null)
                throw new NotSupportedException(
                    $"Legacy body '{bodyName}' has no unique decoded hkRigidBody field record; fixed-body semantics cannot be verified.");
            if (!motionOffset.HasValue || document.Packfile.VirtualObjects?.Count(o => o != null &&
                o.SectionIndex == bodyObjects[0].SectionIndex && o.ObjectOffset == (uint)motionOffset.Value &&
                string.Equals(o.ClassName, motionClassName, StringComparison.Ordinal)) != 1)
                throw new InvalidDataException($"Legacy body '{bodyName}' does not resolve to exactly one same-section '{motionClassName}' object.");

            foreach (string fixedFlagName in new[] { "fixed", "isFixedOrKeyframed" })
            {
                var fixedFlags = bodyObjects[0].DecodedFields.Where(f =>
                    string.Equals(f.Name, fixedFlagName, StringComparison.Ordinal) &&
                    string.Equals(f.DeclaringClass, "hkEntity", StringComparison.Ordinal) &&
                    string.Equals(f.Type, "BOOL", StringComparison.Ordinal)).ToList();
                if (fixedFlags.Count != 1 || !string.Equals(fixedFlags[0].RawBytesHex, "01", StringComparison.Ordinal))
                    throw new NotSupportedException(
                        $"Legacy body '{bodyName}' does not explicitly declare '{fixedFlagName}=true'. " +
                        "Only fixed/keyframed legacy bodies can be normalized to static Home convex bodies.");
            }
        }

        private static (double[,] Rotation, Mdl2Hkx.Vec3 Translation) ParseLegacy33RigidTransform(
            List<double> raw, string bodyName)
        {
            if (raw == null || raw.Count != 16 || raw.Any(v => double.IsNaN(v) || double.IsInfinity(v)))
                throw new NotSupportedException($"Legacy body '{bodyName}' has no complete finite 4x4 motion transform.");
            const double tolerance = 2e-4;
            if (Math.Abs(raw[3]) > tolerance || Math.Abs(raw[7]) > tolerance ||
                Math.Abs(raw[11]) > tolerance || Math.Abs(raw[15] - 1.0) > tolerance)
                throw new NotSupportedException($"Legacy body '{bodyName}' has a non-affine or unrecognized hkTransform layout.");

            // Havok hkTransform stores the three basis columns followed by translation.
            var rotation = new double[3, 3];
            for (int row = 0; row < 3; row++)
                for (int column = 0; column < 3; column++)
                    rotation[row, column] = raw[column * 4 + row];

            for (int a = 0; a < 3; a++)
            for (int b = 0; b < 3; b++)
            {
                double dot = 0;
                for (int row = 0; row < 3; row++) dot += rotation[row, a] * rotation[row, b];
                double expected = a == b ? 1.0 : 0.0;
                if (Math.Abs(dot - expected) > tolerance)
                    throw new NotSupportedException(
                        $"Legacy body '{bodyName}' has scale, shear or a non-orthonormal motion basis; only rigid transforms are supported.");
            }
            double determinant =
                rotation[0, 0] * (rotation[1, 1] * rotation[2, 2] - rotation[1, 2] * rotation[2, 1]) -
                rotation[0, 1] * (rotation[1, 0] * rotation[2, 2] - rotation[1, 2] * rotation[2, 0]) +
                rotation[0, 2] * (rotation[1, 0] * rotation[2, 1] - rotation[1, 1] * rotation[2, 0]);
            if (Math.Abs(determinant - 1.0) > tolerance)
                throw new NotSupportedException($"Legacy body '{bodyName}' has a reflected or invalid motion basis (determinant {determinant:G6}).");

            return (rotation, new Mdl2Hkx.Vec3(raw[12], raw[13], raw[14]));
        }

        private static Mdl2Hkx.Vec3 TransformLegacy33Point(double[,] rotation,
            Mdl2Hkx.Vec3 translation, Mdl2Hkx.Vec3 point) => new Mdl2Hkx.Vec3(
                rotation[0, 0] * point.X + rotation[0, 1] * point.Y + rotation[0, 2] * point.Z + translation.X,
                rotation[1, 0] * point.X + rotation[1, 1] * point.Y + rotation[1, 2] * point.Z + translation.Y,
                rotation[2, 0] * point.X + rotation[2, 1] * point.Y + rotation[2, 2] * point.Z + translation.Z);

        private static Mdl2Hkx.Vec3 TransformLegacy33Direction(double[,] rotation, Mdl2Hkx.Vec3 direction) => new Mdl2Hkx.Vec3(
            rotation[0, 0] * direction.X + rotation[0, 1] * direction.Y + rotation[0, 2] * direction.Z,
            rotation[1, 0] * direction.X + rotation[1, 1] * direction.Y + rotation[1, 2] * direction.Z,
            rotation[2, 0] * direction.X + rotation[2, 1] * direction.Y + rotation[2, 2] * direction.Z);

        private static Mdl2Hkx.Vec3 TransformLegacy33PlaneNormal(double[,] rotation, Mdl2Hkx.Vec3 normal) =>
            TransformLegacy33Direction(rotation, normal);

        private static (Mdl2Hkx.Vec3 Center, Mdl2Hkx.Vec3 HalfExtents) CalculateLegacy33Aabb(IList<Mdl2Hkx.Vec3> vertices, string bodyName)
        {
            if (vertices == null || vertices.Count < 4)
                throw new InvalidDataException($"Legacy body '{bodyName}' has too few transformed vertices to form a Home convex hull.");
            var min = new Mdl2Hkx.Vec3(double.PositiveInfinity, double.PositiveInfinity, double.PositiveInfinity);
            var max = new Mdl2Hkx.Vec3(double.NegativeInfinity, double.NegativeInfinity, double.NegativeInfinity);
            foreach (var vertex in vertices)
            {
                if (!double.IsFinite(vertex.X) || !double.IsFinite(vertex.Y) || !double.IsFinite(vertex.Z))
                    throw new InvalidDataException($"Legacy body '{bodyName}' contains a non-finite transformed vertex.");
                min = new Mdl2Hkx.Vec3(Math.Min(min.X, vertex.X), Math.Min(min.Y, vertex.Y), Math.Min(min.Z, vertex.Z));
                max = new Mdl2Hkx.Vec3(Math.Max(max.X, vertex.X), Math.Max(max.Y, vertex.Y), Math.Max(max.Z, vertex.Z));
            }
            var center = (min + max) * 0.5;
            var half = (max - min) * 0.5;
            if (half.X <= 0 || half.Y <= 0 || half.Z <= 0)
                throw new InvalidDataException($"Legacy body '{bodyName}' has a zero-width transformed AABB and cannot be serialized as a 3-D convex hull.");
            return (center, half);
        }

        private static byte[] BuildHomeHkxFromLegacy33(HkxCollisionDocument document, out List<string> conversionDetails)
        {
            conversionDetails = new List<string>();
            if (document?.Packfile == null ||
                !string.Equals(document.Packfile.ContentsVersion, Legacy33HkxContentsVersion, StringComparison.Ordinal))
                throw new InvalidDataException("The source document is not a Havok 3.3.0-b2 packfile.");

            var legacyBodies = document.LegacyCollisionBodies ?? new List<HkxJsonLegacyCollisionBody>();
            var legacyMeshBodies = document.LegacyCollisionMeshBodies ?? new List<HkxJsonLegacyCollisionMeshBody>();
            if (legacyBodies.Any(body => body == null) || legacyMeshBodies.Any(body => body == null))
                throw new InvalidDataException("The legacy collision views contain a null body record.");
            if (legacyBodies.Count == 0 && legacyMeshBodies.Count == 0)
                throw new NotSupportedException("Havok 3.3 to Home 5 conversion requires supported direct convex or MOPP/simple-mesh collision bodies; none were found.");

            // Every rigid-body object must map to exactly one recognized legacy geometry view.
            int sourceRigidBodyCount = document.Packfile.VirtualObjects?.Count(o =>
                o != null && (string.Equals(o.ClassName, "hkRigidBody", StringComparison.Ordinal) ||
                              string.Equals(o.ClassName, "hkpRigidBody", StringComparison.Ordinal))) ?? 0;
            int decodedBodyCount = legacyBodies.Count + legacyMeshBodies.Count;
            if (sourceRigidBodyCount == 0 || sourceRigidBodyCount != decodedBodyCount)
                throw new NotSupportedException(
                    $"Havok 3.3 to Home 5 conversion stopped: the packfile contains {sourceRigidBodyCount} rigid-body objects, " +
                    $"but only {decodedBodyCount} are represented by supported direct-convex or MOPP/simple-mesh readers. Refusing a partial conversion.");
            if (legacyBodies.Select(b => b.BodyObjectOffset).Concat(legacyMeshBodies.Select(b => b.BodyObjectOffset)).Distinct().Count() != decodedBodyCount)
                throw new InvalidDataException("The legacy collision views contain duplicate rigid-body object references.");

            var hulls = new List<Mdl2Hkx.HkxConvexHull>();
            var meshBodies = new List<Mdl2Hkx.HkxSimpleMeshBody>();
            double identityPlaneTolerance = 2e-3;
            int unreferencedMeshVertices = 0;
            var sourceBodyOrdinals = legacyBodies.Select(b => b.BodyObjectOffset)
                .Concat(legacyMeshBodies.Select(b => b.BodyObjectOffset))
                .OrderBy(offset => offset).Select((offset, index) => new { offset, index })
                .ToDictionary(item => item.offset, item => item.index);

            foreach (var legacyBody in legacyBodies.OrderBy(b => b.BodyObjectOffset))
            {
                int sourceBodyIndex = sourceBodyOrdinals[legacyBody.BodyObjectOffset];
                string bodyName = string.IsNullOrWhiteSpace(legacyBody.BodyName) ? $"legacy_convex_{sourceBodyIndex}" : legacyBody.BodyName;
                if (!string.Equals(legacyBody.BodyClassName, "hkRigidBody", StringComparison.Ordinal) ||
                    !string.Equals(legacyBody.ShapeClassName, "hkConvexVerticesShape", StringComparison.Ordinal))
                    throw new NotSupportedException($"Legacy body '{bodyName}' is not an hkRigidBody directly referencing hkConvexVerticesShape.");

                bool linkedShapeExists = document.Packfile.VirtualObjects?.Any(o => o != null &&
                    o.SectionIndex == legacyBody.ShapeSectionIndex && o.ObjectOffset == (uint)legacyBody.ShapeObjectOffset &&
                    string.Equals(o.ClassName, "hkConvexVerticesShape", StringComparison.Ordinal)) == true;
                if (!linkedShapeExists)
                    throw new InvalidDataException($"Legacy body '{bodyName}' does not resolve to its declared hkConvexVerticesShape object.");

                RequireLegacy33FixedMotion(document, legacyBody.BodyObjectOffset, legacyBody.MotionObjectOffset,
                    legacyBody.MotionClassName, bodyName);
                var transform = ParseLegacy33RigidTransform(legacyBody.MotionTransformRawFloats, bodyName);

                var geometry = legacyBody.ShapeLocalGeometry;
                if (geometry == null || !string.Equals(geometry.GeometryType, "hkConvexVerticesShape", StringComparison.Ordinal) ||
                    !string.Equals(geometry.CoordinateSpace, "shape-local", StringComparison.Ordinal))
                    throw new NotSupportedException($"Legacy body '{bodyName}' has no supported shape-local convex geometry.");
                if (geometry.Vertices == null || geometry.Vertices.Count != geometry.DeclaredVertexCount || geometry.Vertices.Count < 4 ||
                    geometry.PlaneEquations == null || geometry.PlaneEquations.Count != geometry.PlaneCount || geometry.PlaneEquations.Count < 4)
                    throw new InvalidDataException($"Legacy body '{bodyName}' has incomplete vertex or plane arrays.");
                if (geometry.AabbHalfExtents == null || geometry.AabbHalfExtents.Count != 4 ||
                    geometry.AabbCenter == null || geometry.AabbCenter.Count != 4 ||
                    geometry.AabbHalfExtents.Any(v => !double.IsFinite(v)) || geometry.AabbCenter.Any(v => !double.IsFinite(v)) ||
                    Math.Abs(geometry.AabbCenter[3]) > 1e-7 || geometry.AabbHalfExtents[3] < 0)
                    throw new InvalidDataException($"Legacy body '{bodyName}' has unsupported four-vector AABB or convex-radius metadata.");

                var vertices = geometry.Vertices.Select(v =>
                {
                    if (v == null || !double.IsFinite(v.X) || !double.IsFinite(v.Y) || !double.IsFinite(v.Z))
                        throw new InvalidDataException($"Legacy body '{bodyName}' contains a null or non-finite vertex.");
                    return TransformLegacy33Point(transform.Rotation, transform.Translation, new Mdl2Hkx.Vec3(v.X, v.Y, v.Z));
                }).ToArray();
                var planes = geometry.PlaneEquations.Select((plane, index) =>
                {
                    if (plane == null || plane.Count != 4 || plane.Any(v => !double.IsFinite(v)))
                        throw new InvalidDataException($"Legacy body '{bodyName}' plane {index} is not a finite four-component equation.");
                    var localNormal = new Mdl2Hkx.Vec3(plane[0], plane[1], plane[2]);
                    if (localNormal.Length < 1e-8)
                        throw new InvalidDataException($"Legacy body '{bodyName}' plane {index} has a zero normal.");
                    var worldNormal = TransformLegacy33PlaneNormal(transform.Rotation, localNormal);
                    double worldDistance = plane[3] - (worldNormal.X * transform.Translation.X +
                        worldNormal.Y * transform.Translation.Y + worldNormal.Z * transform.Translation.Z);
                    return (Normal: worldNormal, Distance: worldDistance);
                }).ToArray();
                foreach (var plane in planes)
                foreach (var vertex in vertices)
                {
                    double signed = plane.Normal.X * vertex.X + plane.Normal.Y * vertex.Y + plane.Normal.Z * vertex.Z + plane.Distance;
                    if (signed > identityPlaneTolerance * Math.Max(1.0, plane.Normal.Length))
                        throw new InvalidDataException($"Transformed plane does not enclose all vertices in legacy convex body '{bodyName}'.");
                }
                var bounds = CalculateLegacy33Aabb(vertices, bodyName);
                hulls.Add(new Mdl2Hkx.HkxConvexHull
                {
                    Name = $"s{sourceBodyIndex:D4}_{bodyName}",
                    Vertices = vertices,
                    Planes = planes,
                    AabbHalfExtents = bounds.HalfExtents,
                    AabbCenter = bounds.Center,
                    BodyTranslation = new Mdl2Hkx.Vec3(0, 0, 0),
                    ConvexRadius = geometry.AabbHalfExtents[3]
                });
            }

            foreach (var meshBody in legacyMeshBodies.OrderBy(b => b.BodyObjectOffset))
            {
                int sourceBodyIndex = sourceBodyOrdinals[meshBody.BodyObjectOffset];
                string bodyName = string.IsNullOrWhiteSpace(meshBody.BodyName) ? $"legacy_mesh_{sourceBodyIndex}" : meshBody.BodyName;
                if (!string.Equals(meshBody.BodyClassName, "hkRigidBody", StringComparison.Ordinal) ||
                    !string.Equals(meshBody.ShapeCollectionClassName, "hkSimpleMeshShape", StringComparison.Ordinal) ||
                    !string.Equals(meshBody.MoppCodeClassName, "hkMoppCode", StringComparison.Ordinal))
                    throw new NotSupportedException($"Legacy body '{bodyName}' does not use the observed hkMoppBvTreeShape -> hkSimpleMeshShape / hkMoppCode chain.");
                bool moppShapeExists = document.Packfile.VirtualObjects?.Count(o => o != null &&
                    o.SectionIndex == meshBody.MoppShapeSectionIndex && o.ObjectOffset == (uint)meshBody.MoppShapeObjectOffset &&
                    string.Equals(o.ClassName, "hkMoppBvTreeShape", StringComparison.Ordinal)) == 1;
                bool meshObjectExists = document.Packfile.VirtualObjects?.Count(o => o != null &&
                    o.SectionIndex == meshBody.MeshSectionIndex && o.ObjectOffset == (uint)meshBody.MeshObjectOffset &&
                    string.Equals(o.ClassName, "hkSimpleMeshShape", StringComparison.Ordinal)) == 1;
                bool moppCodeExists = document.Packfile.VirtualObjects?.Count(o => o != null &&
                    o.SectionIndex == meshBody.MoppCodeSectionIndex && o.ObjectOffset == (uint)meshBody.MoppCodeObjectOffset &&
                    string.Equals(o.ClassName, "hkMoppCode", StringComparison.Ordinal)) == 1;
                if (!moppShapeExists || !meshObjectExists || !moppCodeExists)
                    throw new InvalidDataException($"Legacy body '{bodyName}' has an unresolved MOPP shape, simple-mesh or MOPP-code object reference.");

                // Motion state is deliberately not transferred as dynamic behaviour in this first
                // topology-preserving writer. Its finite rigid transform is baked into the mesh
                // vertices so the visible collision remains in the same pose; the emitted body is static.
                var transform = ParseLegacy33RigidTransform(meshBody.MotionTransformRawFloats, bodyName);
                var mesh = meshBody.MeshLocalGeometry;
                if (mesh == null || !string.Equals(mesh.GeometryType, "hkSimpleMeshShape", StringComparison.Ordinal) ||
                    mesh.VerticesVector4 == null || mesh.VerticesVector4.Count != mesh.VertexCount || mesh.VertexCount < 3 ||
                    mesh.Triangles == null || mesh.Triangles.Count != mesh.TriangleCount || mesh.TriangleCount == 0)
                    throw new InvalidDataException($"Legacy MOPP body '{bodyName}' has incomplete simple-mesh geometry arrays.");
                int materialIndexCount = mesh.MaterialIndices?.Count ?? 0;
                if (mesh.MaterialIndexCount != materialIndexCount)
                    throw new InvalidDataException($"Legacy MOPP body '{bodyName}' declares {mesh.MaterialIndexCount} material-index bytes but decoded {materialIndexCount}.");
                if (materialIndexCount != 0 && materialIndexCount != mesh.TriangleCount)
                    throw new NotSupportedException($"Legacy MOPP body '{bodyName}' has {materialIndexCount} material-index bytes for {mesh.TriangleCount} triangles; exact per-triangle mapping is not known.");
                if (!double.IsFinite(mesh.Radius) || mesh.Radius < 0 || mesh.Radius > float.MaxValue)
                    throw new InvalidDataException($"Legacy MOPP body '{bodyName}' has an invalid simple-mesh radius.");

                var vertices = new List<Mdl2Hkx.Vec3>(mesh.VerticesVector4.Count);
                for (int i = 0; i < mesh.VerticesVector4.Count; i++)
                {
                    var value = mesh.VerticesVector4[i];
                    if (value == null || value.Count != 4 || value.Any(v => !double.IsFinite(v)))
                        throw new InvalidDataException($"Legacy MOPP body '{bodyName}' vertex {i} is not a finite VECTOR4.");
                    if (Math.Abs(value[3]) > 1e-5)
                        throw new NotSupportedException($"Legacy MOPP body '{bodyName}' vertex {i} has a non-zero homogeneous W lane; this variant is not mapped.");
                    vertices.Add(TransformLegacy33Point(transform.Rotation, transform.Translation,
                        new Mdl2Hkx.Vec3(value[0], value[1], value[2])));
                }
                var triangles = new List<int[]>(mesh.Triangles.Count);
                var referencedVertices = new HashSet<int>();
                foreach (var triangle in mesh.Triangles)
                {
                    if (triangle == null || triangle.A < 0 || triangle.B < 0 || triangle.C < 0 ||
                        triangle.A >= vertices.Count || triangle.B >= vertices.Count || triangle.C >= vertices.Count)
                        throw new InvalidDataException($"Legacy MOPP body '{bodyName}' contains a triangle index outside its vertex array.");
                    triangles.Add(new[] { triangle.A, triangle.B, triangle.C });
                    referencedVertices.Add(triangle.A);
                    referencedVertices.Add(triangle.B);
                    referencedVertices.Add(triangle.C);
                }
                unreferencedMeshVertices += vertices.Count - referencedVertices.Count;

                // 3.3 MOPP bytecode is not copied. The triangle topology is authoritative;
                // compile new Home 5 MOPP code against the exact float32 vertices being written.
                var compilerVertices = vertices.Select(v => new HkxJsonVector3((float)v.X, (float)v.Y, (float)v.Z)).ToList();
                var compiledMopp = HkxMoppCompiler.Compile(compilerVertices, triangles);
                var materialIndices = (mesh.MaterialIndices ?? new List<int>()).Select((value, index) =>
                {
                    if (value < 0 || value > 255)
                        throw new InvalidDataException($"Legacy MOPP body '{bodyName}' material index {index} is outside the UINT8 range.");
                    return (byte)value;
                }).ToArray();
                meshBodies.Add(new Mdl2Hkx.HkxSimpleMeshBody
                {
                    Name = $"s{sourceBodyIndex:D4}_{bodyName}",
                    Vertices = vertices.ToArray(),
                    Triangles = triangles.ToArray(),
                    MaterialIndices = materialIndices,
                    Radius = mesh.Radius,
                    WeldingType = 0, // legacy 3.3 triangle records contain no explicit welding type/info
                    MoppCode = compiledMopp.Code,
                    MoppHeaderValues = compiledMopp.HeaderValues
                });
                conversionDetails.Add($"Source body {sourceBodyIndex + 1} '{bodyName}': native hkpSimpleMeshShape with {mesh.VertexCount} vertices / {mesh.TriangleCount} original triangles; MOPP bytecode regenerated.");
            }

            if (hulls.Count > 0 && meshBodies.Count > 0)
                throw new NotSupportedException("This build writes native Home simple meshes and legacy direct convex bodies separately; a single source file containing both shape families is not yet supported without a mixed-shape packfile writer.");
            if (hulls.Count == 0 && meshBodies.Count == 0)
                throw new InvalidDataException("No Home collision geometry was generated from the legacy 3.3 input.");

            byte[] written = meshBodies.Count > 0
                ? Mdl2Hkx.HkxWriter.BuildSimpleMeshBodies(meshBodies, Mdl2Hkx.HkxTemplate.Bytes, Mdl2Hkx.HkxTemplate.MeshClassTemplateBytes)
                : Mdl2Hkx.HkxWriter.BuildConvexHulls(hulls, Mdl2Hkx.HkxTemplate.Bytes);
            ValidateWrittenHkxVersion(written, HomeHkxContentsVersion);
            var readBack = Mdl2Hkx.HkxReader.Read(written);
            int expectedBodyCount = hulls.Count + meshBodies.Count;
            if (readBack.Count != expectedBodyCount)
                throw new InvalidDataException($"Home HKX read-back validation found {readBack.Count} bodies; expected {expectedBodyCount}.");

            if (meshBodies.Count > 0)
            {
                int totalTriangles = 0;
                for (int i = 0; i < meshBodies.Count; i++)
                {
                    var expected = meshBodies[i];
                    var actual = readBack[i];
                    if (actual.Kind != "mesh" || actual.LocalVerts.Length != expected.Vertices.Length ||
                        actual.Tris.Length != expected.Triangles.Length || actual.MoppCodeBytes == null || actual.MoppCodeBytes.Length == 0)
                        throw new InvalidDataException($"Home HKX read-back failed to recover native mesh geometry/MOPP for '{expected.Name}'.");
                    if (actual.Translation.Length > 1e-5 || actual.RotationMatrix.Length != 9 ||
                        actual.RotationMatrix.Where((value, index) => !double.IsFinite(value) || Math.Abs(value - (index % 4 == 0 ? 1.0 : 0.0)) > 1e-5).Any())
                        throw new InvalidDataException($"Home HKX read-back changed the static identity body transform for '{expected.Name}'.");
                    for (int v = 0; v < expected.Vertices.Length; v++)
                    {
                        var e = expected.Vertices[v]; var a = actual.LocalVerts[v];
                        if (Math.Abs(a.X - (float)e.X) > 1e-6 || Math.Abs(a.Y - (float)e.Y) > 1e-6 || Math.Abs(a.Z - (float)e.Z) > 1e-6)
                            throw new InvalidDataException($"Home HKX read-back changed mesh vertex {v} in '{expected.Name}'.");
                    }
                    for (int t = 0; t < expected.Triangles.Length; t++)
                    {
                        var e = expected.Triangles[t]; var a = actual.Tris[t];
                        if (a.Item1 != e[0] || a.Item2 != e[1] || a.Item3 != e[2])
                            throw new InvalidDataException($"Home HKX read-back changed triangle {t} connectivity/order in '{expected.Name}'.");
                    }
                    if (actual.MeshMaterialIndices == null || !actual.MeshMaterialIndices.SequenceEqual(expected.MaterialIndices))
                        throw new InvalidDataException($"Home HKX read-back changed per-triangle material indices in '{expected.Name}'.");
                    totalTriangles += expected.Triangles.Length;
                }
                conversionDetails.Insert(0, $"Converted {meshBodies.Count} legacy 3.3 MOPP/simple-mesh bodies to native Home Havok 5.0 hkpSimpleMeshShape bodies, preserving {meshBodies.Sum(m => m.Vertices.Length)} vertex records and {totalTriangles} triangle records without convex decomposition.");
                conversionDetails.Add("Triangle order, all three vertex indices per triangle, vertex order/positions (float32), simple-mesh radius and one-per-triangle material indices are checked against the Home 5 read-back. New MOPP BVH bytecode is compiled from the written geometry.");
                conversionDetails.Add("Legacy 3.3 welding metadata is not present in the source triangle records; Home 5 weldingInfo values are initialized to zero and weldingType to the fixture's zero/default value.");
                conversionDetails.Add("Rigid transforms are baked into the mesh vertex positions for the current pose. Dynamic motion properties/velocities are not transferred; output rigid bodies use the static template and identity transform.");
                if (unreferencedMeshVertices > 0)
                    conversionDetails.Add($"Preserved {unreferencedMeshVertices} decoded vertex record(s) that are not referenced by any triangle; they define no collision surface but remain in the output vertex array.");
            }
            else
            {
                for (int i = 0; i < hulls.Count; i++)
                {
                    if (readBack[i].Kind != "convex" || readBack[i].LocalVerts.Length != hulls[i].Vertices.Length ||
                        readBack[i].LocalPlanes.Length != hulls[i].Planes.Length)
                        throw new InvalidDataException($"Home HKX read-back validation failed for converted body {i} ('{hulls[i].Name}').");
                    for (int v = 0; v < hulls[i].Vertices.Length; v++)
                        if ((readBack[i].LocalVerts[v] - hulls[i].Vertices[v]).Length > 1e-5)
                            throw new InvalidDataException($"Home HKX read-back changed vertex {v} in convex body '{hulls[i].Name}'.");
                }
                conversionDetails.Insert(0, $"Converted {hulls.Count} legacy direct convex body/bodies to Home Havok 5.0 convex shapes.");
            }
            return written;
        }

        private static void ValidateWrittenHkxVersion(byte[] bytes, string expectedContentsVersion)
        {
            var written = HkxPackfile.Read(bytes);
            if (!string.Equals(written.ContentsVersion, expectedContentsVersion, StringComparison.Ordinal))
                throw new InvalidDataException(
                    $"HKX export profile mismatch: expected '{expectedContentsVersion}', wrote '{written.ContentsVersion}'.");

            if (string.Equals(expectedContentsVersion, HomeHkxContentsVersion, StringComparison.Ordinal) &&
                (written.LittleEndian || written.PointerSize != 4 || written.FileVersion != 5))
                throw new InvalidDataException(
                    $"The Home Havok 5.0.0-r1 writer profile must be big-endian, 32-bit pointers, file version 5; " +
                    $"received byteOrder={written.ByteOrder}, pointerSize={written.PointerSize}, fileVersion={written.FileVersion}.");

            if (string.Equals(expectedContentsVersion, Legacy33HkxContentsVersion, StringComparison.Ordinal) &&
                (written.LittleEndian || written.PointerSize != 4 || written.FileVersion != 3))
                throw new InvalidDataException(
                    $"The Home Havok 3.3.0-b2 writer profile must be big-endian, 32-bit pointers, file version 3; " +
                    $"received byteOrder={written.ByteOrder}, pointerSize={written.PointerSize}, fileVersion={written.FileVersion}.");
        }

        // ------------------------------------------------------------------ anything -> collision

        /// <summary>
        /// Convert a collision file, or turn a model into a collision mesh: one welded, triangle-only mesh in world space
        /// with no materials or UVs.
        /// </summary>
        /// <param name="scalePercent">1 to 1000: the collision is scaled about the world origin, whatever the output type.
        /// The HKX (converted, or generated from a model at its own size, so nothing is trimmed differently) is scaled
        /// in place: every body and shape length, MOPP origins / scales; nothing else changes.</param>
        public static Result ConvertToCollision(string input, string target, string outputDir, OverwriteBehavior overwrite,
            int complexity, HkxExportTargetVersion hkxTargetVersion, int maxTriangles, double scalePercent)
        {
            double sc = HmScale.FactorFromPercent(scalePercent);
            if (HmScale.IsIdentity(sc))
                return ConvertToCollision(input, target, outputDir, overwrite, complexity, hkxTargetVersion, maxTriangles);
            string ext = Ext(input);
            target = target.ToUpperInvariant();
            bool model = ModelExtensions.Contains(ext);
            if (ext != ".hkx" && ext != ".json" && !model)
                return ConvertToCollision(input, target, outputDir, overwrite, complexity, hkxTargetVersion, maxTriangles);

            string temp = Path.Combine(AppTemp.Root, "hkx-scale_" + Guid.NewGuid().ToString("N"));   // Nautilus's Temp folder (v1.38)
            try
            {
                Directory.CreateDirectory(temp);
                var notes = new List<string>();
                if (target == "HKX")
                {
                    // convert (or copy) first, then scale the HKX that comes out
                    var r = ConvertToCollision(input, "HKX", Path.Combine(temp, "out"), OverwriteBehavior.Overwrite, complexity, hkxTargetVersion, maxTriangles);
                    if (r == null) return null;
                    byte[] scaled = HkxScale.Scale(File.ReadAllBytes(r.OutputPath), sc, notes);
                    CheckScaledHkx(scaled);
                    Directory.CreateDirectory(outputDir);
                    string name = ReserveName(Path.GetFileNameWithoutExtension(r.OutputPath), n => Path.Combine(outputDir, n + ".HKX"), overwrite, out bool renamed);
                    if (name == null) return null;
                    string path = Path.Combine(outputDir, name + ".HKX");
                    File.WriteAllBytes(path, scaled);
                    r.OutputPath = path;
                    r.Renamed = renamed;
                    r.Summary = (r.Summary ?? "") + $"; scaled to {sc * 100:0.##}%";
                    r.Details.InsertRange(0, notes);
                    return r;
                }
                // other outputs: scale the HKX, then export it
                string hkxPath = input;
                if (ext == ".json" || model)
                {
                    var r0 = ConvertToCollision(input, "HKX", Path.Combine(temp, "json"), OverwriteBehavior.Overwrite, complexity, model ? HkxExportTargetVersion.HomeHavok500R1 : HkxExportTargetVersion.PreserveSource, maxTriangles);
                    if (r0 == null) return null;
                    hkxPath = r0.OutputPath;
                }
                byte[] scaledSource = HkxScale.Scale(File.ReadAllBytes(hkxPath), sc, notes);
                CheckScaledHkx(scaledSource);
                Directory.CreateDirectory(Path.Combine(temp, "scaled"));
                string scaledPath = Path.Combine(temp, "scaled", Path.GetFileNameWithoutExtension(input) + ".HKX");
                File.WriteAllBytes(scaledPath, scaledSource);
                var res = ConvertToCollision(scaledPath, target, outputDir, overwrite, complexity, hkxTargetVersion, maxTriangles);
                if (res != null) res.Details.InsertRange(0, notes);
                return res;
            }
            finally
            {
                try { if (Directory.Exists(temp)) Directory.Delete(temp, true); } catch { }
            }
        }

        /// <summary>A scaled HKX must still read: packfile, collision bodies (Home 5) or the legacy document (3.3).</summary>
        private static void CheckScaledHkx(byte[] bytes)
        {
            var pf = HkxPackfile.Read(bytes);
            if (string.Equals(pf.ContentsVersion, Legacy33HkxContentsVersion, StringComparison.Ordinal))
                HkxCollisionJson.ReadDocument(bytes, "scaled.HKX");
            else if (Mdl2Hkx.HkxReader.Read(bytes).Count == 0)
                throw new InvalidDataException("the scaled HKX has no readable collision bodies");
        }

        public static Result ConvertToCollision(string input, string target, string outputDir, OverwriteBehavior overwrite,
            int complexity = 5, HkxExportTargetVersion hkxTargetVersion = HkxExportTargetVersion.HomeHavok500R1, int maxTriangles = 0)
        {
            string ext = Ext(input);
            target = target.ToUpperInvariant();

            // Nautilus collision JSON can be restored to HKX or exported to a viewable mesh.
            if (ext == ".json")
            {
                if (target == "HKX")
                {
                    var sourceDocument = HkxCollisionJson.ReadDocument(input);
                    string sourceContentsVersion = sourceDocument.Packfile?.ContentsVersion;
                    ValidateHkxExportTargetVersion(sourceContentsVersion, hkxTargetVersion);

                    // Cross-version conversions always start from the immutable original HKX bytes.
                    // JSON edits cannot bypass source-profile guards or change the imported object graph.
                    byte[] outputBytes;
                    string originalFileName;
                    List<string> legacyToHomeDetails = null;
                    bool homeToLegacy33 = hkxTargetVersion == HkxExportTargetVersion.LegacyHavok330B2 &&
                        string.Equals(sourceContentsVersion, HomeHkxContentsVersion, StringComparison.Ordinal);
                    bool legacy33ToHome = hkxTargetVersion == HkxExportTargetVersion.HomeHavok500R1 &&
                        string.Equals(sourceContentsVersion, Legacy33HkxContentsVersion, StringComparison.Ordinal);
                    byte[] sourceBytes = HkxCollisionJson.RestoreOriginalHkx(input, out originalFileName);
                    if (homeToLegacy33)
                        outputBytes = BuildLegacy33HkxFromHome5(sourceBytes, Path.GetFileNameWithoutExtension(originalFileName));
                    else if (legacy33ToHome)
                    {
                        var sourceBinaryDocument = HkxCollisionJson.ReadDocument(sourceBytes, originalFileName);
                        outputBytes = BuildHomeHkxFromLegacy33(sourceBinaryDocument, out legacyToHomeDetails);
                    }
                    else
                    {
                        outputBytes = sourceBytes;
                        ValidateWrittenHkxVersion(outputBytes, sourceContentsVersion);
                    }
                    string outputBaseName = Path.GetFileNameWithoutExtension(originalFileName);
                    Directory.CreateDirectory(outputDir);
                    string restoredName = ReserveName(outputBaseName, n => Path.Combine(outputDir, n + ".HKX"), overwrite, out bool restoredRenamed);
                    if (restoredName == null) return null;
                    string restoredPath = Path.Combine(outputDir, restoredName + ".HKX");
                    File.WriteAllBytes(restoredPath, outputBytes);
                    var result = new Result
                    {
                        OutputPath = restoredPath,
                        Renamed = restoredRenamed,
                        Summary = homeToLegacy33
                            ? $"converted {sourceContentsVersion} to '{Legacy33HkxContentsVersion}': {outputBytes.Length:N0} bytes, triangles kept (native 3.3 bodies)"
                            : legacy33ToHome
                                ? $"converted {sourceContentsVersion} to '{HomeHkxContentsVersion}': {legacyToHomeDetails?.FirstOrDefault() ?? "legacy convex conversion"}; {outputBytes.Length:N0} bytes; Home HKX read-back validated"
                                : $"rebuilt HKX from JSON in '{sourceContentsVersion}' profile, {outputBytes.Length:N0} bytes; original profile retained and read-back validated"
                    };
                    if (homeToLegacy33)
                        result.Details.AddRange(BuildLegacy33ConversionDetails(sourceBytes, outputBytes));
                    else if (legacy33ToHome && legacyToHomeDetails != null)
                        result.Details.AddRange(legacyToHomeDetails);
                    return result;
                }

                if (target == "OBJ" || target == "GLB" || target == "FBX")
                {
                    var exportNotes = new List<string>();
                    var jsonDocument = HkxCollisionJson.ReadDocument(input);
                    List<Mdl2Hkx.HkxBody> jsonBodies;
                    int expectedLegacyBodies = 0;
                    bool legacy33Json = string.Equals(jsonDocument.Packfile?.ContentsVersion, Legacy33HkxContentsVersion, StringComparison.Ordinal);
                    if (legacy33Json)
                    {
                        jsonBodies = ModelPreview.ReadLegacy33PreviewBodies(jsonDocument, exportNotes, out expectedLegacyBodies);
                        ValidateCompleteLegacy33Geometry(jsonBodies, expectedLegacyBodies, exportNotes, Path.GetFileName(input));
                    }
                    else
                    {
                        // ReadBodies performs the supported Home 5 semantic rebuild checks before export.
                        jsonBodies = HkxCollisionJson.ReadBodies(input);
                    }
                    if (jsonBodies.Count == 0)
                        throw new InvalidDataException("The JSON contains no supported collision geometry.");
                    string jsonName = Path.GetFileNameWithoutExtension(input);
                    var jsonScene = CollisionTools.SceneFromHkx(jsonName, jsonBodies, out int jsonTris);
                    if (jsonTris == 0)
                        throw new InvalidDataException("The collision bodies contain no drawable triangles.");
                    var jsonResult = WriteScene(jsonScene, target, outputDir, jsonName, overwrite);
                    if (jsonResult == null) return null;
                    jsonResult.Summary = $"{jsonBodies.Count} bodies ({jsonBodies.Count(b => b.Kind == "convex")} convex, {jsonBodies.Count(b => b.Kind == "mesh")} mesh), {jsonTris:N0} triangles";
                    if (legacy33Json)
                    {
                        jsonResult.Details.Add("Legacy Havok 3.3 geometry exported in world space with rigid-body transforms baked into vertices. This is a static geometry export; MOPP bytecode, physics material/filter settings and dynamic simulation properties are not represented.");
                        int sourceTriangles = jsonBodies.Sum(b => b.SurfaceTriangles().Count);
                        if (sourceTriangles > jsonTris) jsonResult.Details.Add($"Omitted {sourceTriangles - jsonTris:N0} degenerate/zero-area triangle(s) from the viewable mesh.");
                        jsonResult.Details.AddRange(exportNotes);
                    }
                    return jsonResult;
                }

                throw new NotSupportedException("For a Nautilus collision JSON input, choose HKX to restore it or OBJ / GLB / FBX to export its geometry.");
            }

            // JSON is a first-class output format in the same Convert workflow as HKX / OBJ / GLB.
            if (target == "JSON")
                return ConvertCollisionToJson(input, ext, outputDir, overwrite, complexity, maxTriangles);

            if (ext == ".hkx")
            {
                if (target == "HKX")
                {
                    byte[] sourceBytes = File.ReadAllBytes(input);
                    var targetPackfile = HkxPackfile.Read(sourceBytes);
                    ValidateHkxExportTargetVersion(targetPackfile.ContentsVersion, hkxTargetVersion);
                    bool homeToLegacy33 = hkxTargetVersion == HkxExportTargetVersion.LegacyHavok330B2 &&
                        string.Equals(targetPackfile.ContentsVersion, HomeHkxContentsVersion, StringComparison.Ordinal);
                    bool legacy33ToHome = hkxTargetVersion == HkxExportTargetVersion.HomeHavok500R1 &&
                        string.Equals(targetPackfile.ContentsVersion, Legacy33HkxContentsVersion, StringComparison.Ordinal);
                    byte[] outputBytes;
                    List<string> legacyToHomeDetails = null;
                    if (homeToLegacy33)
                        outputBytes = BuildLegacy33HkxFromHome5(sourceBytes, Path.GetFileNameWithoutExtension(input));
                    else if (legacy33ToHome)
                    {
                        var sourceDocument = HkxCollisionJson.ReadDocument(sourceBytes, Path.GetFileName(input));
                        outputBytes = BuildHomeHkxFromLegacy33(sourceDocument, out legacyToHomeDetails);
                    }
                    else
                    {
                        ValidateWrittenHkxVersion(sourceBytes, targetPackfile.ContentsVersion);
                        outputBytes = sourceBytes;
                    }

                    Directory.CreateDirectory(outputDir);
                    string sourceBaseName = Path.GetFileNameWithoutExtension(input);
                    string outputName = ReserveName(sourceBaseName, n => Path.Combine(outputDir, n + ".HKX"), overwrite, out bool renamed);
                    if (outputName == null) return null;
                    string outputPath = Path.Combine(outputDir, outputName + ".HKX");
                    File.WriteAllBytes(outputPath, outputBytes);
                    var result = new Result
                    {
                        OutputPath = outputPath,
                        Renamed = renamed,
                        Summary = homeToLegacy33
                            ? $"converted {targetPackfile.ContentsVersion} to '{Legacy33HkxContentsVersion}': {outputBytes.Length:N0} bytes, triangles kept (native 3.3 bodies)"
                            : legacy33ToHome
                                ? $"converted {targetPackfile.ContentsVersion} to '{HomeHkxContentsVersion}': output {outputBytes.Length:N0} bytes; Home HKX read-back validated"
                                : $"HKX copied/re-exported losslessly in '{targetPackfile.ContentsVersion}' profile ({outputBytes.Length:N0} bytes); no cross-version rewrite was performed"
                    };
                    if (homeToLegacy33)
                        result.Details.AddRange(BuildLegacy33ConversionDetails(sourceBytes, outputBytes));
                    else if (legacy33ToHome && legacyToHomeDetails != null)
                        result.Details.AddRange(legacyToHomeDetails);
                    return result;
                }
                if (target != "OBJ" && target != "GLB" && target != "FBX")
                    throw new NotSupportedException($"{target} isn't a collision export format. Choose HKX, OBJ, GLB, FBX or JSON.");

                // Collision -> OBJ / GLB / FBX. Home 5 uses the modern rigid-body reader;
                // Havok 3.3 uses its separately reflected, bounded MOPP/simple-mesh reader.
                byte[] hkxBytes = File.ReadAllBytes(input);
                var sourcePackfile = HkxPackfile.Read(hkxBytes);
                var exportNotes = new List<string>();
                List<Mdl2Hkx.HkxBody> bodies;
                int expectedLegacyBodies = 0;
                bool legacy33Hkx = string.Equals(sourcePackfile.ContentsVersion, Legacy33HkxContentsVersion, StringComparison.Ordinal);
                if (legacy33Hkx)
                {
                    var legacyDocument = HkxCollisionJson.ReadDocument(hkxBytes, Path.GetFileName(input));
                    bodies = ModelPreview.ReadLegacy33PreviewBodies(legacyDocument, exportNotes, out expectedLegacyBodies);
                    ValidateCompleteLegacy33Geometry(bodies, expectedLegacyBodies, exportNotes, Path.GetFileName(input));
                }
                else
                {
                    bodies = Mdl2Hkx.HkxReader.Read(hkxBytes);
                }
                if (bodies.Count == 0)
                    throw new InvalidDataException("No supported rigid-body collision geometry was found in the HKX.");
                string hkxName = Path.GetFileNameWithoutExtension(input);
                var hkxScene = CollisionTools.SceneFromHkx(hkxName, bodies, out int hkxTris);
                if (hkxTris == 0)
                    throw new InvalidDataException("The collision bodies contain no drawable triangles.");
                var hr = WriteScene(hkxScene, target, outputDir, hkxName, overwrite);
                if (hr == null)
                    return null;
                hr.Summary = $"{bodies.Count} bodies ({bodies.Count(b => b.Kind == "convex")} convex, {bodies.Count(b => b.Kind == "mesh")} mesh), {hkxTris:N0} triangles";
                if (legacy33Hkx)
                {
                    hr.Details.Add("Legacy Havok 3.3 geometry exported in world space with rigid-body transforms baked into vertices. This is a static geometry export; MOPP bytecode, physics material/filter settings and dynamic simulation properties are not represented.");
                    int sourceTriangles = bodies.Sum(b => b.SurfaceTriangles().Count);
                    if (sourceTriangles > hkxTris) hr.Details.Add($"Omitted {sourceTriangles - hkxTris:N0} degenerate/zero-area triangle(s) from the viewable mesh.");
                    hr.Details.AddRange(exportNotes);
                }
                return hr;
            }
            if (target == "HKX")
            {
                // A model has no imported Havok profile; "same as source" therefore means the Home 5.0 profile.
                var generated = CollisionTools.ToHkx(input, outputDir, overwrite, complexity, maxTriangles);
                if (generated != null && File.Exists(generated.OutputPath))
                {
                    byte[] home5 = File.ReadAllBytes(generated.OutputPath);
                    ValidateWrittenHkxVersion(home5, HomeHkxContentsVersion);
                    if (hkxTargetVersion == HkxExportTargetVersion.LegacyHavok330B2)
                    {
                        // generated as Home 5.0, then written natively as 3.3 (same triangles, MOPP regenerated)
                        var legacyNotes = new List<string>();
                        byte[] legacy = BuildLegacy33MeshHkx(Mdl2Hkx.HkxReader.Read(home5), Path.GetFileNameWithoutExtension(generated.OutputPath), legacyNotes);
                        File.WriteAllBytes(generated.OutputPath, legacy);
                        generated.Summary = (generated.Summary ?? "") + " (written as Havok 3.3)";
                        generated.Details.AddRange(legacyNotes);
                    }
                }
                return generated;
            }
            if (target != "OBJ" && target != "GLB" && target != "FBX")
                throw new NotSupportedException($"{target} isn't a collision output format.");

            var positions = new List<V3>();
            var tris = new List<int[]>();
            var notes = new List<string>();
            if (ext == ".mdl")
            {
                var mdlBytes = File.ReadAllBytes(input);
                HmModel model;
                if (LegacyMdl04Reader.LooksLike(mdlBytes))
                {
                    model = LegacyMdl04Reader.Read(mdlBytes, out var legacyNotes);
                    notes.Add("older MR04 model read with the legacy model reader");
                    notes.AddRange(legacyNotes);
                }
                else model = HmCore.ReadMdl(mdlBytes, false);
                foreach (var me in model.Meshes)
                {
                    var P = HmCore.MeshAttribute(me, HmCore.HPosition);
                    if (P == null) continue;
                    int off = positions.Count;
                    positions.AddRange(P.Select(p => new V3(p[0], p[1], p[2])));
                    foreach (var t in HmCore.DecodeTriangles(me.Indices, me.Prim))
                        if (t.All(x => x < P.Count)) tris.Add(new[] { t[0] + off, t[1] + off, t[2] + off });
                }
            }
            else if (ModelExtensions.Contains(ext))
            {
                var doc = LoadSource(input);
                notes.AddRange(doc.Notes.Where(n => !n.StartsWith("texture", StringComparison.OrdinalIgnoreCase)));
                foreach (var part in doc.Collect("full"))
                {
                    int off = positions.Count;
                    positions.AddRange(part.P);
                    foreach (var t in part.Tris)
                        if (t.All(x => x >= 0 && x < part.P.Count)) tris.Add(new[] { t[0] + off, t[1] + off, t[2] + off });
                }
            }
            else
            {
                throw new NotSupportedException($"{ext} files can't be converted.");
            }

            // weld identical positions and drop degenerate triangles
            var index = new Dictionary<(float, float, float), int>();
            var welded = new List<V3>();
            var outTris = new List<int>();
            int Weld(V3 v)
            {
                var key = ((float)v.X, (float)v.Y, (float)v.Z);
                if (!index.TryGetValue(key, out int i))
                {
                    i = welded.Count;
                    welded.Add(new V3(key.Item1, key.Item2, key.Item3));
                    index[key] = i;
                }
                return i;
            }
            foreach (var t in tris)
            {
                int a = Weld(positions[t[0]]), b = Weld(positions[t[1]]), c = Weld(positions[t[2]]);
                if (a == b || b == c || a == c) continue;
                outTris.Add(a); outTris.Add(b); outTris.Add(c);
            }
            if (outTris.Count == 0)
                throw new InvalidDataException("The model has no triangles to build a collision mesh from.");

            // area-weighted vertex normals (OBJ / GLB viewers expect some)
            var normals = new V3[welded.Count];
            for (int k = 0; k < outTris.Count; k += 3)
            {
                var fn = V3.Cross(welded[outTris[k + 1]] - welded[outTris[k]], welded[outTris[k + 2]] - welded[outTris[k]]);
                for (int j = 0; j < 3; j++) normals[outTris[k + j]] += fn;
            }
            string baseName = Path.GetFileNameWithoutExtension(input) + "_collision";
            var mesh = new ExportMesh
            {
                Name = baseName,
                Material = -1,
                P = welded.SelectMany(v => new[] { (float)v.X, (float)v.Y, (float)v.Z }).ToArray(),
                N = normals.Select(n => n.Normalized()).SelectMany(n => new[] { (float)n.X, (float)n.Y, (float)n.Z }).ToArray(),
                UV = new float[welded.Count * 2],
                Tris = outTris.ToArray(),
            };
            var scene = new ExportScene { Name = baseName, Meshes = { mesh } };
            var r = WriteScene(scene, target, outputDir, baseName, overwrite);
            if (r == null)
                return null;
            r.Summary = $"collision mesh: {welded.Count:N0} vertices, {outTris.Count / 3:N0} triangles";
            r.Details.AddRange(notes);
            return r;
        }

        private static void ValidateCompleteLegacy33Geometry(List<Mdl2Hkx.HkxBody> bodies, int expectedBodies, List<string> diagnostics, string fileName)
        {
            int decoded = bodies?.Count ?? 0;
            if (expectedBodies <= 0 || decoded != expectedBodies)
            {
                string detail = diagnostics == null || diagnostics.Count == 0
                    ? "No per-body decode diagnostics were produced."
                    : string.Join(" | ", diagnostics.Take(8));
                throw new InvalidDataException(
                    $"Legacy Havok 3.3 export was stopped for '{fileName}': decoded {decoded} of {expectedBodies} rigid bodies. " +
                    "The exporter will not silently omit unsupported or malformed collision bodies. " + detail);
            }
        }

        /// <summary>
        /// Build a collision HKX from a model when needed, then write a readable JSON description
        /// alongside an exact source-byte payload for lossless restoration.
        /// </summary>
        private static Result ConvertCollisionToJson(string input, string ext, string outputDir, OverwriteBehavior overwrite, int complexity, int maxTriangles = 0)
        {
            byte[] hkxBytes;
            string hkxFileName;
            string tempDirectory = null;

            if (ext == ".hkx")
            {
                hkxBytes = File.ReadAllBytes(input);
                hkxFileName = Path.GetFileName(input);
            }
            else if (ModelExtensions.Contains(ext))
            {
                tempDirectory = Path.Combine(AppTemp.Root, "hkx-json_" + Guid.NewGuid().ToString("N"));
                try
                {
                    Directory.CreateDirectory(tempDirectory);
                    var generated = CollisionTools.ToHkx(input, tempDirectory, OverwriteBehavior.Overwrite, complexity, maxTriangles);
                    if (generated == null || !File.Exists(generated.OutputPath))
                        throw new InvalidDataException("The collision converter did not produce an HKX for JSON export.");
                    hkxBytes = File.ReadAllBytes(generated.OutputPath);
                    hkxFileName = Path.GetFileName(generated.OutputPath);
                }
                finally
                {
                    try { if (Directory.Exists(tempDirectory)) Directory.Delete(tempDirectory, true); } catch { }
                }
            }
            else
            {
                throw new NotSupportedException($"{ext} files can't be exported as collision JSON.");
            }

            string json = HkxCollisionJson.ExportToJson(hkxBytes, hkxFileName);
            string baseName = Path.GetFileNameWithoutExtension(hkxFileName);
            Directory.CreateDirectory(outputDir);
            string name = ReserveName(baseName, n => Path.Combine(outputDir, n + ".json"), overwrite, out bool renamed);
            if (name == null) return null;

            string outputPath = Path.Combine(outputDir, name + ".json");
            File.WriteAllText(outputPath, json, new UTF8Encoding(false));

            // The Home Havok 5 geometry reader is not a universal Havok reader. In particular,
            // legacy 3.3 JSON export uses the bounded reflection/shape-local views, and newer or
            // little-endian packfiles may be preserved structurally without decoded collision geometry.
            var sourcePackfile = HkxPackfile.Read(hkxBytes);
            if (!sourcePackfile.LittleEndian &&
                string.Equals(sourcePackfile.ContentsVersion, HomeHkxContentsVersion, StringComparison.Ordinal))
            {
                var bodies = Mdl2Hkx.HkxReader.Read(hkxBytes);
                int triangles = bodies.Sum(b => b.SurfaceTriangles().Count);
                return new Result
                {
                    OutputPath = outputPath,
                    Renamed = renamed,
                    Summary = $"readable collision JSON: {bodies.Count} bodies, {bodies.Sum(b => b.Verts.Length):N0} world vertices, {triangles:N0} triangles; original HKX bytes retained for exact restoration"
                };
            }

            var structuralDocument = HkxCollisionJson.ReadDocument(outputPath);
            if (string.Equals(sourcePackfile.ContentsVersion, "Havok-3.3.0-b2", StringComparison.Ordinal))
            {
                int convexCount = structuralDocument.LegacyCollisionBodies?.Count ?? 0;
                int meshCount = structuralDocument.LegacyCollisionMeshBodies?.Count ?? 0;
                return new Result
                {
                    OutputPath = outputPath,
                    Renamed = renamed,
                    Summary = $"Havok 3.3 structural JSON: {structuralDocument.Packfile.VirtualFixups?.Count ?? 0} virtual objects, {convexCount} direct convex bodies and {meshCount} read-only MOPP/simple-mesh bodies; shape-local geometry retained, motion transforms uninterpreted, original HKX bytes retained"
                };
            }

            return new Result
            {
                OutputPath = outputPath,
                Renamed = renamed,
                Summary = $"structural HKX JSON for '{sourcePackfile.ContentsVersion}'; no matching collision-geometry reader is enabled for this profile, and original HKX bytes are retained for restoration"
            };
        }

        // ------------------------------------------------------------------ writing

        /// <summary>Write a scene as GLB, FBX or OBJ. OBJ with materials goes in its own folder with .mtl and TEXTURES\.</summary>
        internal static Result WriteScene(ExportScene scene, string target, string outputDir, string baseName, OverwriteBehavior overwrite)
        {
            Directory.CreateDirectory(outputDir);
            bool objFolder = target == "OBJ" && (scene.Materials.Count > 0 || scene.Textures.Count > 0);
            string PathFor(string n) => target switch
            {
                "GLB" => Path.Combine(outputDir, n + ".glb"),
                "FBX" => Path.Combine(outputDir, n + ".fbx"),
                _ => objFolder ? Path.Combine(outputDir, n, n + ".obj") : Path.Combine(outputDir, n + ".obj"),
            };
            string name = ReserveName(baseName, PathFor, overwrite, out bool renamed);
            if (name == null)
                return null;
            scene.Name = name;
            string outPath = PathFor(name);
            Directory.CreateDirectory(Path.GetDirectoryName(outPath));
            switch (target)
            {
                case "GLB":
                    File.WriteAllBytes(outPath, HmExport.WriteGlb(scene));
                    break;
                case "FBX":
                    File.WriteAllBytes(outPath, HmExport.WriteFbx(scene));
                    break;
                case "OBJ":
                {
                    var (obj, mtl) = HmExport.WriteObj(scene, "TEXTURES");
                    var utf8 = new UTF8Encoding(false);
                    File.WriteAllText(outPath, obj, utf8);
                    if (objFolder)
                    {
                        string dir = Path.GetDirectoryName(outPath);
                        File.WriteAllText(Path.Combine(dir, name + ".mtl"), mtl, utf8);
                        if (scene.Textures.Count > 0)
                        {
                            string texDir = Path.Combine(dir, "TEXTURES");
                            Directory.CreateDirectory(texDir);
                            foreach (var t in scene.Textures)
                                File.WriteAllBytes(Path.Combine(texDir, t.Name + "." + t.Ext), t.Bytes);
                        }
                    }
                    break;
                }
                default:
                    throw new NotSupportedException($"{target} export isn't supported.");
            }
            int verts = scene.Meshes.Sum(m => m.P.Length / 3), triangles = scene.Meshes.Sum(m => m.Tris.Length / 3);
            return new Result
            {
                OutputPath = outPath,
                Renamed = renamed,
                Summary = $"{scene.Meshes.Count} mesh(es), {verts:N0} vertices, {triangles:N0} triangles, {scene.Materials.Count} material(s), {scene.Textures.Count} texture(s)",
            };
        }

        /// <summary>Output name for <paramref name="baseName"/> after applying the overwrite setting (null = skip).</summary>
        internal static string ReserveName(string baseName, Func<string, string> pathFor, OverwriteBehavior overwrite, out bool renamed)
        {
            renamed = false;
            if (!File.Exists(pathFor(baseName)))
                return baseName;
            switch (overwrite)
            {
                case OverwriteBehavior.Skip:
                    return null;
                case OverwriteBehavior.Rename:
                    for (int i = 1; ; i++)
                    {
                        string candidate = $"{baseName}_{i:D2}";
                        if (!File.Exists(pathFor(candidate)))
                        {
                            renamed = true;
                            return candidate;
                        }
                    }
                default:
                    return baseName;
            }
        }

        // ------------------------------------------------------------------ inspect

        /// <summary>Human-readable details for any supported file.</summary>
        public static string Describe(string path)
        {
            string ext = Ext(path);
            var sb = new StringBuilder();
            var info = new FileInfo(path);
            sb.AppendLine($"-- {info.Name} ({info.Length:N0} bytes)");

            if (ext == ".mdl")
            {
                var bytes = File.ReadAllBytes(path);
                HmModel model = null;
                string error = null;
                bool legacy = LegacyMdl04Reader.LooksLike(bytes);
                List<string> legacyNotes = null;
                try
                {
                    if (legacy) model = LegacyMdl04Reader.Read(bytes, out legacyNotes);
                    else model = HmCore.ReadMdl(bytes, false);
                }
                catch (Exception ex) { error = ex.Message; }
                if (model != null)
                {
                    if (legacy) DescribeLegacyMdl04(sb, path, model, legacyNotes);
                    else DescribeMdl(sb, path, model);
                }
                else
                {
                    var mdl = HomeModelFile.Read(bytes);
                    sb.AppendLine($"     Could not read the model: {error}");
                    string version = mdl.VersionByte.HasValue ? $"0x{mdl.VersionByte.Value:X2}" : "?";
                    sb.AppendLine(mdl.HasKnownSignature ? $"     Signature {mdl.Signature}, version byte {version}" : "     Signature not recognised - may not be a Home model");
                    sb.AppendLine($"     Header: {HomeModelFile.HexDump(mdl.Header.Take(16).ToArray())}");
                    AppendList(sb, "Referenced files", mdl.ReferencedPaths);
                }
            }
            else if (ext == ".hkx")
            {
                byte[] hkxBytes = File.ReadAllBytes(path);
                try
                {
                    var hkx = HkxPackfile.Read(hkxBytes);
                    sb.AppendLine($"     {(hkx.ContentsVersion.Length > 0 ? hkx.ContentsVersion : "Havok (unknown version)")}, packfile v{hkx.FileVersion}, {hkx.ByteOrder}, {hkx.PointerSize}-byte pointers");
                    sb.AppendLine($"     Root object: {(string.IsNullOrEmpty(hkx.RootClassName) ? "?" : hkx.RootClassName)}");
                    sb.AppendLine($"     Looks like: {hkx.DescribeContents()}");
                    sb.AppendLine($"     Sections: {string.Join(", ", hkx.Sections.Select(s => $"{s.Tag} {s.EndOffset:N0} B"))}");
                    if (hkx.ClassNames.Count > 0)
                        sb.AppendLine($"     Classes ({hkx.ClassNames.Count}): {string.Join(", ", hkx.ClassNames)}");
                }
                catch (Exception ex)
                {
                    string signature = BitConverter.ToString(hkxBytes.Take(Math.Min(24, hkxBytes.Length)).ToArray());
                    sb.AppendLine($"     HKX structural header: FAILED ({ex.GetType().Name}: {ex.Message})");
                    sb.AppendLine($"     Raw prefix: {signature}");
                    sb.AppendLine("     The inspector will still attempt bounded reflection/geometry diagnostics.");
                }
                CollisionTools.DescribeHkx(sb, path, hkxBytes);
            }
            else if (ext == ".json")
            {
                var json = HkxCollisionJson.ReadDocument(path);
                int convex = json.Bodies.Count(b => b.Kind == "convex");
                int mesh = json.Bodies.Count(b => b.Kind == "mesh");
                sb.AppendLine($"     Nautilus HKX collision JSON v{json.SchemaVersion}");
                sb.AppendLine($"     Original: {json.Source.FileName} ({json.Source.ByteLength:N0} bytes, SHA-256 verified)");
                sb.AppendLine($"     Havok: {json.Packfile.ContentsVersion}, packfile v{json.Packfile.FileVersion}, {json.Packfile.ByteOrder}");
                sb.AppendLine($"     Bodies: {json.Bodies.Count} ({convex} convex, {mesh} mesh)");
                sb.AppendLine($"     Classes: {json.Packfile.ClassNames.Count}; sections: {json.Packfile.Sections.Count}");
                sb.AppendLine("     Geometry: readable local/world coordinates, transforms, triangles, planes and bounds");
            }
            else if (ModelExtensions.Contains(ext))
            {
                var doc = LoadSource(path);
                var parts = doc.Collect("full");
                int verts = parts.Sum(p => p.P.Count), tris = parts.Sum(p => p.Tris.Count);
                sb.AppendLine($"     {doc.Format}{(string.IsNullOrEmpty(doc.Generator) ? "" : $" from {doc.Generator}")}");
                sb.AppendLine($"     {parts.Count} part(s), {verts:N0} vertices, {tris:N0} triangles, {(parts.All(p => p.N != null) ? "has normals" : "normals will be generated")}");
                if (parts.Count > 0)
                {
                    var mn = new V3(parts.SelectMany(p => p.P).Min(v => v.X), parts.SelectMany(p => p.P).Min(v => v.Y), parts.SelectMany(p => p.P).Min(v => v.Z));
                    var mx = new V3(parts.SelectMany(p => p.P).Max(v => v.X), parts.SelectMany(p => p.P).Max(v => v.Y), parts.SelectMany(p => p.P).Max(v => v.Z));
                    var size = mx - mn;
                    sb.AppendLine($"     Size: {size.X:0.###} x {size.Y:0.###} x {size.Z:0.###} units (Home uses metres, Y up)");
                }
                sb.AppendLine($"     {doc.Materials.Count} material(s), {doc.Images.Count} texture image(s){(doc.JointNames.Count > 0 ? $", rigged ({doc.JointNames.Count} joints)" : "")}");
                foreach (var m in doc.Materials)
                    sb.AppendLine($"       {m.Name}: {m.AlphaMode.ToLowerInvariant()}{(m.DoubleSided ? ", double-sided" : "")}" +
                                  (m.Textures.Count > 0 ? ", " + string.Join(", ", m.Textures.Select(t => $"{t.Key} = {doc.Images[t.Value].FileName ?? doc.Images[t.Value].Name}")) : ", no textures"));
                int homeMats = doc.Materials.Count(m => m.HomeJson != null), homeMeshes = parts.Count(p => p.HomeJson != null);
                bool sidecar = File.Exists(SidecarPath(path));
                if (homeMats > 0 || homeMeshes > 0 || sidecar)
                    sb.AppendLine($"     Home round-trip data: {homeMeshes} mesh(es), {homeMats} material(s) in the file{(sidecar ? ", plus " + Path.GetFileName(SidecarPath(path)) : "")} - converting to MDL rebuilds the original");
                foreach (var n in doc.Notes)
                    sb.AppendLine($"     Note: {n}");
            }
            else
            {
                sb.AppendLine("     Unsupported file type.");
            }
            return sb.ToString();
        }

        private static void DescribeLegacyMdl04(StringBuilder sb, string path, HmModel model, List<string> notes)
        {
            int verts = model.Meshes.Sum(m => m.VertexCount);
            int tris = model.Meshes.Sum(m => HmCore.DecodeTriangles(m.Indices, m.Prim).Count);
            sb.AppendLine($"     Legacy HDK model resource MR04, {model.Meshes.Count} submesh(es), {verts:N0} vertices, {tris:N0} triangles");
            sb.AppendLine($"     Materials: {model.Materials.Count}; mesh instances are static in this scene-file family");
            var resolver = new FileResolver(path);
            for (int i = 0; i < model.Materials.Count; i++)
            {
                var mt = model.Materials[i];
                int users = model.Meshes.Count(m => m.Material == i);
                sb.AppendLine($"     Material {i}: {HmCore.NameOf(mt.Type)} ({users} submesh(es))");
                foreach (var t in mt.Textures)
                {
                    bool found = FindHomeTexture(path, t.Filename, resolver) != null;
                    sb.AppendLine($"       {HmCore.NameOf(t.Slot)}: {t.Filename}{(found ? "" : "  (not found here)")}");
                }
            }
            foreach (var n in notes ?? new List<string>()) sb.AppendLine("     Note: " + n);
        }

        private static void DescribeMdl(StringBuilder sb, string path, HmModel model)
        {
            int verts = model.Meshes.Sum(m => m.VertexCount);
            int tris = model.Meshes.Sum(m => HmCore.DecodeTriangles(m.Indices, m.Prim).Count);
            sb.AppendLine($"     Home model, version 0x{model.Version:X4}, {model.Meshes.Count} element(s), {verts:N0} vertices, {tris:N0} triangles");
            var shapes = model.Meshes.SelectMany(m => m.Shapes.Select(s => s.Name)).Distinct().Select(HmCore.NameOf).ToList();
            if (shapes.Count > 0)
                sb.AppendLine($"     Blend shapes: {shapes.Count} ({string.Join(", ", shapes.Take(12))}{(shapes.Count > 12 ? ", ..." : "")})");
            if (model.Skeleton != 0 || model.Meshes.Any(m => m.HasDeformers))
            {
                sb.AppendLine($"     Skinned: skeleton 0x{model.Skeleton:x8}, {model.Word8} joint(s)");
                string skn = AnimationConverter.FindSkeletonByKey(path, model.Skeleton, out _);
                sb.AppendLine(skn == null ? "     Skeleton file: not found beside the model, in its object or among the built-in rigs"
                    : $"     Skeleton file: {Path.GetFileName(skn)}{(HomeObjects.IsBuiltIn(skn) ? " (" + HomeObjects.BuiltInLabel(skn) + ")" : "")}");
            }
            string objRoot = HomeObjects.ObjectRoot(path);
            if (objRoot != null) sb.AppendLine($"     In Home object {Path.GetFileName(objRoot)}");
            if (ModelSize.Of(model).At(100) is V3 size) sb.AppendLine($"     In Home: {ModelSize.Text(size)}");
            var overrides = HomeObjects.TextureOverrides(path, model, null);
            if (model.ModelBound != null)
                sb.AppendLine($"     Bounding sphere radius {model.ModelBound[3]:0.###}");
            var resolver = new FileResolver(path);
            for (int i = 0; i < model.Materials.Count; i++)
            {
                var mt = model.Materials[i];
                int users = model.Meshes.Count(m => m.Material == i);
                sb.AppendLine($"     Material {i}: {HmCore.NameOf(mt.Type)} ({HmExport.KindOf(mt)}), {users} element(s)");
                foreach (var t in mt.Textures)
                {
                    if (overrides.TryGetValue(t.Filename ?? "", out var bound))
                    {
                        sb.AppendLine($"       {HmCore.NameOf(t.Slot)}: {t.Filename}  -> object uses {Path.GetFileName(bound)}");
                        continue;
                    }
                    bool found = FindHomeTexture(path, t.Filename, resolver) != null;
                    sb.AppendLine($"       {HmCore.NameOf(t.Slot)}: {t.Filename}{(found ? "" : "  (not found here)")}");
                }
            }
        }

        private static void AppendList(StringBuilder sb, string title, List<string> items)
        {
            if (items.Count == 0)
            {
                sb.AppendLine($"     {title}: none found");
                return;
            }
            sb.AppendLine($"     {title} ({items.Count}):");
            foreach (var item in items)
                sb.AppendLine($"       {item}");
        }
    }
}
