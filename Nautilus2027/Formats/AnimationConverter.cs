#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Nautilus2027.Formats.Home;

namespace Nautilus2027.Formats
{
    /// <summary>
    /// ANI / SKN tab: Home .ANI clips and .SKN skeletons to GLB (lossless) and FBX (baked), and GLB back to
    /// ANI / SKN. Skinned MDLs that use the skeleton are included so the result can be looked at and edited in Blender.
    /// </summary>
    public static class AnimationConverter
    {
        public static readonly string[] AnimationExtensions = { ".ani", ".glb", ".gltf", ".fbx" };
        public static readonly string[] SkeletonExtensions = { ".skn", ".glb", ".gltf", ".fbx" };

        private static string Ext(string p) => Path.GetExtension(p).ToLowerInvariant();

        /// <summary>Skeleton + clips from a GLB / glTF or a binary FBX.</summary>
        internal static GltfAnimDoc ParseOpen(string path, byte[] data = null)
        {
            data ??= File.ReadAllBytes(path);
            var doc = Ext(path) == ".fbx" ? FbxImport.ParseAnimation(data) : GltfAnimImport.Parse(data, new FileResolver(path));
            if (doc.Skeleton != null && (!doc.KeyFromFile || !doc.JointFlagsFromFile || doc.RestPoseFromCurrentPose)) MatchReferenceSkeleton(doc, path);
            if (doc.Skeleton != null && doc.RestPoseFromCurrentPose)
                doc.Notes.Add("the FBX has no bind pose (no skinned mesh in it), so the skeleton's rest pose is the pose it was saved in; export with the mesh, or use GLB, to keep the real bind pose");
            return doc;
        }

        /// <summary>
        /// A GLB / FBX that lost its Home data on the way through another program (Blender keeps none of it unless
        /// Custom Properties is ticked on export): when its joints and hierarchy are exactly those of an SKN beside the
        /// file or of a bundled avatar rig, take that skeleton's key, joint order and joint flags, so models made for it
        /// still match.
        /// </summary>
        private static void MatchReferenceSkeleton(GltfAnimDoc doc, string path)
        {
            var sk = doc.Skeleton;
            var candidates = new List<string>();
            try { candidates.AddRange(Directory.EnumerateFiles(Path.GetDirectoryName(Path.GetFullPath(path)), "*.*").Where(f => Ext(f) == ".skn").Take(50)); } catch (Exception) { }
            try { candidates.AddRange(HomeObjects.BuiltInSkeletons()); } catch (Exception) { }
            try { candidates.AddRange(Directory.EnumerateFiles(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dependencies", "skeleton_profiles"), "*.skn", HomeObjects.CI)); } catch (Exception) { }
            var ownParent = sk.Joints.ToDictionary(j => j.Hash, j => j.Parent >= 0 ? sk.Joints[j.Parent].Hash : 0u);
            foreach (var cand in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                HmSkeletonFile r;
                try { r = HmSkeleton.Read(File.ReadAllBytes(cand)); } catch (Exception) { continue; }
                if (r.Joints.Count != sk.Joints.Count) continue;
                bool same = r.Joints.All(j => ownParent.TryGetValue(j.Hash, out uint p) && p == (j.Parent >= 0 ? r.Joints[j.Parent].Hash : 0u));
                if (!same) continue;

                // reorder to the reference (joint indices are what models are skinned to)
                var byHash = sk.Joints.Select((j, i) => (j, i)).ToDictionary(x => x.j.Hash, x => x.i);
                var newJoints = new List<SkJoint>(); var newNodes = new List<int>();
                bool reordered = false;
                for (int i = 0; i < r.Joints.Count; i++)
                {
                    int old = byHash[r.Joints[i].Hash];
                    reordered |= old != i;
                    var j = sk.Joints[old];
                    j.Index = i;
                    j.Parent = r.Joints[i].Parent;
                    if (!doc.JointFlagsFromFile) { j.Flags = r.Joints[i].Flags; j.TW = r.Joints[i].TW; j.SW = r.Joints[i].SW; }
                    if (doc.RestPoseFromCurrentPose) { j.T = (double[])r.Joints[i].T.Clone(); j.Q = (double[])r.Joints[i].Q.Clone(); j.S = (double[])r.Joints[i].S.Clone(); }
                    newJoints.Add(j);
                    if (old < doc.JointNodes.Count) newNodes.Add(doc.JointNodes[old]);
                }
                sk.Joints = newJoints;
                if (newNodes.Count == newJoints.Count) doc.JointNodes = newNodes;
                HmSkeleton.RebuildLinks(sk);
                string label = HomeObjects.IsBuiltIn(cand) ? HomeObjects.BuiltInLabel(cand) : Path.GetFileName(cand);
                var parts = new List<string>();
                if (!doc.KeyFromFile)
                {
                    doc.Notes.RemoveAll(n => n.StartsWith("new skeleton key"));
                    sk.Key = r.Key; sk.OwnsMemory = r.OwnsMemory;
                    parts.Add($"key 0x{r.Key:x8}");
                }
                if (!doc.JointFlagsFromFile) parts.Add("joint flags");
                if (doc.RestPoseFromCurrentPose) { parts.Add("bind pose"); doc.RestPoseFromCurrentPose = false; }
                if (reordered) parts.Add("joint order");
                doc.Notes.Add($"the file lacks some of its Home skeleton data, but its joints match {label}: {string.Join(", ", parts)} taken from it");
                return;
            }
        }

        // ------------------------------------------------------------------ finding related files

        private static IEnumerable<string> Nearby(string path, string pattern, int levels)
        {
            string dir = Path.GetDirectoryName(Path.GetFullPath(path));
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int l = 0; l <= levels && !string.IsNullOrEmpty(dir); l++, dir = Path.GetDirectoryName(dir))
            {
                IEnumerable<string> files;
                // a few levels below each parent only: from a file on the Desktop, "two levels up, all subfolders" is the whole Users tree
                var opts = new EnumerationOptions { RecurseSubdirectories = l > 0, MaxRecursionDepth = l > 0 ? 3 : 0, IgnoreInaccessible = true, MatchCasing = MatchCasing.CaseInsensitive };
                try { files = Directory.EnumerateFiles(dir, pattern, opts).Take(400).ToList(); }
                catch (Exception) { continue; }
                foreach (var f in files) if (seen.Add(f)) yield return f;
            }
        }

        /// <summary>Files anywhere in the Home object the file is in (the folder with OBJECT.XML), if it is in one.</summary>
        private static IEnumerable<string> InObject(string path, string pattern)
        {
            string root = HomeObjects.ObjectRoot(path);
            if (root == null) return Enumerable.Empty<string>();
            try { return Directory.EnumerateFiles(root, pattern, HomeObjects.CIDeep).Take(2000).ToList(); }
            catch (Exception) { return Enumerable.Empty<string>(); }
        }

        /// <summary>Skeleton candidates: beside the file, nearby, in its object, then the built-in avatar rigs.</summary>
        private static IEnumerable<string> SkeletonCandidates(string path) =>
            Nearby(path, "*.skn", 2).Concat(InObject(path, "*.skn")).Concat(HomeObjects.BuiltInSkeletons());

        private static string SameStem(string path, string ext)
        {
            string c = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path)) ?? "", Path.GetFileNameWithoutExtension(path) + ext);
            return File.Exists(c) ? c : null;
        }

        /// <summary>The skeleton a clip was made for: same name beside it, else the nearby SKN whose joints cover most of the clip.</summary>
        public static string FindSkeletonFor(string aniPath, HmAnimClip clip, out HmSkeletonFile sk)
        {
            sk = null;
            string same = SameStem(aniPath, ".skn");
            if (same != null)
            {
                try { sk = HmSkeleton.Read(File.ReadAllBytes(same)); return same; }
                catch (Exception) { sk = null; }
            }
            string best = null;
            int bestHits = 0;
            var want = new HashSet<uint>(clip.Items.Select(i => i.Hash));
            foreach (var f in SkeletonCandidates(aniPath).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    var s = HmSkeleton.Read(File.ReadAllBytes(f));
                    int hits = s.Joints.Count(j => want.Contains(j.Hash));
                    if (hits > bestHits) { bestHits = hits; best = f; sk = s; }
                }
                catch (Exception) { }
            }
            if (best != null && bestHits * 2 < want.Count) { sk = null; return null; }   // a poor match is worse than none
            return best;
        }

        /// <summary>A nearby skinned MDL that uses this skeleton (same name first).</summary>
        public static string FindModelFor(string path, uint skeletonKey)
        {
            var cands = new List<string>();
            string same = SameStem(path, ".mdl");
            if (same != null) cands.Add(same);
            cands.AddRange(Nearby(path, "*.mdl", 0));
            // in an object: its models too, best LOD first (LOD1 / no LOD before LOD2, LOD3, _LO)
            cands.AddRange(InObject(path, "*.mdl").OrderBy(f =>
            {
                string n = Path.GetFileNameWithoutExtension(f).ToUpperInvariant();
                return n.EndsWith("_LOD1") ? 0 : System.Text.RegularExpressions.Regex.IsMatch(n, "_LOD\\d+$") || n.EndsWith("_LO") ? 2 : 1;
            }));
            foreach (var f in cands.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    var head = new byte[16];
                    using (var fs = File.OpenRead(f)) if (fs.Read(head, 0, 16) < 16) continue;
                    if (head[0] == 0x48 && head[1] == 0x4D && HmCoreBE.U32(head, 4) == skeletonKey) return f;
                }
                catch (Exception) { }
            }
            return null;
        }

        /// <summary>Nearby skeleton with this key (same name first), for a skinned MDL.</summary>
        public static string FindSkeletonByKey(string path, uint key, out HmSkeletonFile sk)
        {
            sk = null;
            var cands = new List<string>();
            string same = SameStem(path, ".skn");
            if (same != null) cands.Add(same);
            cands.AddRange(SkeletonCandidates(path));
            foreach (var f in cands.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    var s = HmSkeleton.Read(File.ReadAllBytes(f));
                    if (s.Key == key) { sk = s; return f; }
                }
                catch (Exception) { }
            }
            return null;
        }

        // ------------------------------------------------------------------ building scenes

        /// <summary>Joints of a skeleton (with Home data for the round trip) added to a scene.</summary>
        public static void AddSkeleton(ExportScene scene, HmSkeletonFile sk)
        {
            sk = HmScale.ScaleSkeleton(sk, HmScale.Current);   // the conversion's scale (1 = as is)
            var bind = HmSkeleton.BindWorld(sk);
            for (int i = 0; i < sk.Joints.Count; i++)
            {
                var j = sk.Joints[i];
                scene.Joints.Add(new ExportJoint
                {
                    Name = j.Name,
                    Parent = j.Parent,
                    T = (double[])j.T.Clone(),
                    R = (double[])j.Q.Clone(),
                    S = (double[])j.S.Clone(),
                    InverseBind = HmSkeleton.Inverse(bind[i]),
                    Extras = new Dictionary<string, object> { ["hash"] = j.Hash, ["index"] = i, ["flags"] = (int)j.Flags, ["tw"] = j.TW, ["sw"] = j.SW },
                });
            }
            scene.SkeletonExtras = new Dictionary<string, object> { ["key"] = sk.Key, ["ownsMemory"] = (int)sk.OwnsMemory };
            // also on the root joint: Blender keeps bone custom properties but not glTF skin extras
            if (scene.Joints.Count > 0) { scene.Joints[0].Extras["key"] = sk.Key; scene.Joints[0].Extras["ownsMemory"] = (int)sk.OwnsMemory; }
        }

        /// <summary>Skin weights of an MDL's elements onto the scene's meshes (made by SceneFromModel).</summary>
        public static int AttachSkin(ExportScene scene, HmModel model)
        {
            int skinned = 0;
            foreach (var m in scene.Meshes)
            {
                if (m.SourceIndex < 0 || m.SourceIndex >= model.Meshes.Count) continue;
                var s = HmSkinning.Decode(model.Meshes[m.SourceIndex]);
                if (s == null) continue;
                var (J, W) = s.Value;
                if (J.Any(j => j < 0 || j >= scene.Joints.Count)) continue;
                m.Joints = J;
                m.Weights = W;
                skinned++;
            }
            return skinned;
        }

        /// <summary>A clip as a glTF animation on the scene's joints. Joints the skeleton doesn't have are added as extra roots.</summary>
        /// <summary>
        /// The channel's keys plus a key on every frame of a longer span, each on the curve with its exact slope.
        /// Splitting a Hermite span that way leaves the curve exactly as it was (and the import drops the extra keys
        /// again), but Blender ignores glTF tangents and puts automatic handles on the keys it gets: with a key every
        /// frame its curve stays on ours instead of sagging through long holds.
        /// </summary>
        /// <summary>A key time within 20 microseconds of a frame at a common rate (1/1200 s covers 24 to 240 fps) on
        /// that frame: Home's times (0.8999991 for 0.9) otherwise land a hair before the frame in Blender, which drops it.</summary>
        private static double SnapTime(double t)
        {
            double f = Math.Round(t * 1200);
            return Math.Abs(t * 1200 - f) < 0.024 ? f / 1200 : t;
        }

        private static List<AniKey> Densify(AniChannel ch, double fps)
        {
            var keys = ch.Keys;
            if (keys.Count < 2) return keys;
            var outL = new List<AniKey> { keys[0] };
            for (int k = 1; k < keys.Count; k++)
            {
                double a = keys[k - 1].T, b = keys[k].T;
                if (b - a > 1.5 / fps)
                {
                    for (long f = (long)Math.Floor(a * fps) + 1; f / fps < b - 0.5 / fps; f++)
                    {
                        double t = f / fps;
                        if (t - a < 0.5 / fps) continue;
                        // evaluate on this span only (a key time shared by two keys is a step)
                        var span = new AniChannel { Keys = new List<AniKey> { keys[k - 1], keys[k] } };
                        var v = span.Evaluate(t, out var g);
                        outL.Add(new AniKey { T = t, V = v, G = g });
                    }
                }
                outL.Add(keys[k]);
            }
            return outL;
        }

        public static void AddClip(ExportScene scene, HmAnimClip clip, string name, List<string> notes)
        {
            clip = HmScale.Adjust(clip);
            var byHash = new Dictionary<uint, int>();
            for (int i = 0; i < scene.Joints.Count; i++)
                if (scene.Joints[i].Extras != null && scene.Joints[i].Extras.TryGetValue("hash", out var h) && h is uint hu) byHash[hu] = i;
            var an = new ExportAnimation { Name = name, Extras = new Dictionary<string, object> { ["duration"] = clip.Duration, ["flags"] = clip.Flags } };
            // the clip's key rate: Blender imports at its scene frame rate (24 by default) and resamples on export
            var gaps = clip.Items.SelectMany(i => i.Channels).Where(c => !c.IsConstant && c.Keys.Count > 2)
                           .SelectMany(c => c.Keys.Zip(c.Keys.Skip(1), (a, b) => b.T - a.T)).Where(g => g > 1e-6).OrderBy(g => g).ToList();
            if (gaps.Count > 0)
            {
                double fpsGuess = 1 / gaps[gaps.Count / 2];
                int fpsRound = (int)Math.Round(fpsGuess);
                if (fpsRound >= 10 && fpsRound <= 120 && Math.Abs(fpsGuess - fpsRound) < 0.05)
                    notes?.Add($"{name}: keyed at {fpsRound} fps; set Blender's (or your editor's) frame rate to {fpsRound} before importing, or it will resample the motion on export");
            }
            if (clip.Locomotion != null) an.Extras["locomotion"] = clip.Locomotion;
            // user channels (Maya's visibility and the like) have no glTF / FBX curve: keep them in the clip's Home data
            var user = HmAnimation.UserChannelsData(clip);
            if (user != null) an.Extras["user"] = user;
            // also on the root joint by animation name: Blender drops animation extras but keeps bone custom properties
            if (scene.Joints.Count > 0 && scene.Joints[0].Extras != null && true)
            {
                if (!(scene.Joints[0].Extras.TryGetValue("clips", out var co) && co is Dictionary<string, object> clips))
                    scene.Joints[0].Extras["clips"] = clips = new Dictionary<string, object>();
                clips[name] = new Dictionary<string, object>(an.Extras);
            }
            int added = 0;
            foreach (var item in clip.Items)
            {
                if (!byHash.TryGetValue(item.Hash, out int ji))
                {
                    ji = scene.Joints.Count;
                    scene.Joints.Add(new ExportJoint { Name = item.Name, Extras = new Dictionary<string, object> { ["hash"] = item.Hash, ["index"] = ji } });
                    byHash[item.Hash] = ji;
                    added++;
                }
                foreach (var ch in item.Channels)
                {
                    string path = ch.Name == HmAnimation.HRotate ? "rotation" : ch.Name == HmAnimation.HTranslate ? "translation" : ch.Name == HmAnimation.HScale ? "scale" : null;
                    if (path == null) continue;
                    int comps = path == "rotation" ? 4 : 3;
                    var keys = ch.IsConstant ? new List<AniKey> { new AniKey { T = 0, V = ch.Constant } } : Densify(ch, 30);
                    // packed game clips store slightly shortened quaternions (|q| down to 0.86; Home normalises after evaluating).
                    // glTF needs unit rotations: normalise each key and give it the derivative of the normalised curve.
                    if (path == "rotation") keys = keys.Select(HmAnimation.UnitRotationKey).ToList();
                    var c = new ExportAnimChannel
                    {
                        Joint = ji,
                        Path = path,
                        Times = keys.Select(k => (float)SnapTime(k.T)).ToArray(),
                        Values = keys.SelectMany(k => k.V.Take(comps).Select(v => (float)v)).ToArray(),
                        Tangents = keys.SelectMany(k => k.G.Take(comps).Select(v => (float)v)).ToArray(),
                    };
                    an.Channels.Add(c);
                    // a constant channel is also the joint's pose for viewers that don't play the animation
                    if (ch.IsConstant && !scene.Joints[ji].Extras.ContainsKey("flags"))
                    {
                        if (path == "rotation") scene.Joints[ji].R = ch.Constant.Take(4).ToArray();
                        else if (path == "translation") scene.Joints[ji].T = ch.Constant.Take(3).ToArray();
                        else scene.Joints[ji].S = ch.Constant.Take(3).ToArray();
                    }
                }
            }
            if (added > 0)
                notes.Add(added == clip.Items.Count
                    ? $"no skeleton found for {name}: its {added} joints were exported without a hierarchy (put the .SKN next to the .ANI to get the real skeleton)"
                    : $"{added} joint(s) of {name} aren't in the skeleton; added as loose joints");
            scene.Animations.Add(an);
        }

        // ------------------------------------------------------------------ conversions

        private static ModelConverter.Result Write(ExportScene scene, string target, string outputDir, string baseName, OverwriteBehavior overwrite)
        {
            if (target == "FBX" && scene.Animations.Count > 0)
                scene.Notes.Add("FBX curves are baked at 30 frames per second; use GLB for an exact round trip back to ANI");
            var r = ModelConverter.WriteScene(scene, target, outputDir, baseName, overwrite);
            if (r == null) return null;
            r.Summary = $"{scene.Joints.Count} joint(s), {scene.Animations.Sum(a => a.Channels.Count)} animation channel(s), {scene.Meshes.Count(m => m.Joints != null)} skinned mesh(es)";
            r.Details.AddRange(scene.Notes.Distinct());
            return r;
        }

        /// <summary>Scene for a skeleton, with a skinned MDL that uses it when one is nearby (and its textures).</summary>
        internal static ExportScene SkeletonScene(string anchorPath, HmSkeletonFile sk, string name, bool withModel, int maxTextureSize, List<string> notes)
        {
            ExportScene scene = null;
            string mdl = withModel ? FindModelFor(anchorPath, sk.Key) : null;
            if (mdl != null)
            {
                try
                {
                    scene = ModelConverter.MdlScene(mdl, true, maxTextureSize, out var model, notes);
                    scene.Name = name;
                    AddSkeleton(scene, sk);
                    int n = AttachSkin(scene, model);
                    notes.Add($"included {Path.GetFileName(mdl)} ({n} skinned mesh(es)) so you can see the animation on the model");
                }
                catch (Exception ex)
                {
                    notes.Add($"{Path.GetFileName(mdl)} could not be included: {ex.Message}");
                    scene = null;
                }
            }
            if (scene == null)
            {
                scene = new ExportScene { Name = name };
                AddSkeleton(scene, sk);
            }
            return scene;
        }

        /// <summary>
        /// Re-encode an existing AC11 clip to either full-Hermite or packed-Hermite channel storage.
        /// The reader expands indexed constants, half-Hermite and packed-Hermite channels into a common key model first.
        /// Locomotion payloads are refused because this reader currently records only their presence, not their data.
        /// </summary>
        private static ModelConverter.Result ReencodeAnimation(string input, HmAnimClip clip, string outputDir, OverwriteBehavior overwrite, HmAnimation.AniEncoding encoding, int keyReduction)
        {
            bool packedOutput = encoding == HmAnimation.AniEncoding.PackedExact;

            Directory.CreateDirectory(outputDir);
            string encodingSuffix = EncodingSuffix(encoding);
            string baseName = Path.GetFileNameWithoutExtension(input).ToUpperInvariant() + encodingSuffix;
            string outName = ModelConverter.ReserveName(baseName, n => Path.Combine(outputDir, n + ".ANI"), overwrite, out bool renamed);
            if (outName == null) return null;
            string outputPath = Path.Combine(outputDir, outName + ".ANI");

            // Never replace the source in place, even when the user's general overwrite setting is Overwrite.
            if (string.Equals(Path.GetFullPath(outputPath), Path.GetFullPath(input), StringComparison.OrdinalIgnoreCase))
            {
                outName = ModelConverter.ReserveName(baseName, n => Path.Combine(outputDir, n + ".ANI"), OverwriteBehavior.Rename, out bool forceRenamed);
                if (outName == null) return null;
                renamed |= forceRenamed;
                outputPath = Path.Combine(outputDir, outName + ".ANI");
            }

            int sourceTypeCounts = clip.TypeCounts?.Length ?? 0;
            int expandedChannels = sourceTypeCounts == 5 ? clip.TypeCounts[1] + clip.TypeCounts[3] + clip.TypeCounts[4] : 0;
            var toWrite = CloneAnimation(clip);
            var (keysBefore, keysAfter) = AniKeyReducer.Reduce(toWrite, keyReduction);
            byte[] bytes = HmAnimation.Write(toWrite, encoding);
            var decoded = HmAnimation.Read(bytes);
            if (encoding == HmAnimation.AniEncoding.Half || encoding == HmAnimation.AniEncoding.Packed || keyReduction > 0) VerifyApproximateClip(clip, decoded, encoding, keyReduction);
            else VerifyReencodedClip(clip, decoded, packedOutput);

            File.WriteAllBytes(outputPath, bytes);
            int animatedChannels = decoded.Items.Sum(i => i.Channels.Count(c => !c.IsConstant));
            int keyCount = decoded.Items.Sum(i => i.Channels.Sum(c => c.Keys.Count));
            var details = packedOutput
                ? new List<string>
                {
                    "Output encoding: AC11 type-4 packed-Hermite with exact IEEE-754 single-precision components.",
                    "The packed bitstream retains full float precision at 256 bits per key. This is format-compatible but not size-optimised; supplied game-packed clips use much smaller per-channel bit counts. Values, timings and tangents are checked after writing."
                }
                : encoding == HmAnimation.AniEncoding.Packed
                ? new List<string>
                {
                    $"Output encoding: AC11 packed Hermite, quantised the way game clips are (principal-axis transforms, per-component bit counts, rebuilt quaternion components): {decoded.TypeCounts[4]} channel(s) packed, {decoded.TypeCounts[3]} half, {decoded.TypeCounts[2]} full.",
                    "Every channel stays within about 0.06 degrees / 0.5 mm of the source; the written curves are checked after writing."
                }
                : encoding == HmAnimation.AniEncoding.Half
                ? new List<string>
                {
                    $"Output encoding: AC11 half-Hermite (16 bytes per key): {decoded.TypeCounts[3]} channel(s) half precision, {decoded.TypeCounts[2]} kept full because half precision would change them.",
                    "The written curves are checked against the source after writing."
                }
                : new List<string>
                {
                    "Output encoding: AC11 type-2 full-Hermite with constant channels.",
                    "Indexed constants and compressed key encodings are expanded; animation values, timings and tangents are checked after writing."
                };
            if (keyReduction > 0) details.Add($"Key reduction ({AniKeyReducer.LevelNames[keyReduction]}): {keysBefore:N0} -> {keysAfter:N0} keys.");
            if (clip.Locomotion != null) details.Add("The locomotion (root motion) block was carried over.");
            if (expandedChannels > 0)
                details.Add($"Expanded {expandedChannels} indexed-constant / half-Hermite / packed-Hermite source channel(s) before writing the selected encoding.");
            details.Add("The source file was not modified. Keep the original as a backup until the converted clip is tested in-game.");

            return new ModelConverter.Result
            {
                OutputPath = outputPath,
                Renamed = renamed,
                Summary = $"Re-encoded AC11, {clip.Duration:0.###} s, {decoded.Items.Count} animated item(s), {animatedChannels} animated channel(s), {keyCount:N0} key(s), {bytes.Length:N0} bytes",
                Details = details,
            };
        }

        private static HmAnimClip CloneAnimation(HmAnimClip source) => new HmAnimClip
        {
            Duration = source.Duration,
            Flags = source.Flags,
            Timeblocks = source.Timeblocks,
            ChannelCount = source.ChannelCount,
            TypeCounts = source.TypeCounts == null ? new int[5] : (int[])source.TypeCounts.Clone(),
            HasLocomotion = source.HasLocomotion,
            Locomotion = source.Locomotion == null ? null : (float[])source.Locomotion.Clone(),
            Items = source.Items.Select(item => new AniItem
            {
                Hash = item.Hash,
                Channels = item.Channels.Select(channel => new AniChannel
                {
                    Name = channel.Name,
                    Constant = channel.Constant == null ? null : (double[])channel.Constant.Clone(),
                    Keys = channel.Keys.Select(key => new AniKey
                    {
                        T = key.T,
                        V = (double[])key.V.Clone(),
                        G = (double[])key.G.Clone(),
                    }).ToList(),
                }).ToList(),
            }).ToList(),
        };

        private static void VerifyReencodedClip(HmAnimClip source, HmAnimClip result, bool packedOutput)
        {
            static bool Near(double a, double b, double tolerance = 2e-5) =>
                double.IsFinite(a) && double.IsFinite(b) && Math.Abs(a - b) <= tolerance * Math.Max(1.0, Math.Max(Math.Abs(a), Math.Abs(b)));

            static void CheckVector(double[] a, double[] b, string where)
            {
                if (a == null || b == null || a.Length != b.Length)
                    throw new InvalidDataException($"ANI re-encode verification failed at {where}: vector layout changed");
                for (int i = 0; i < a.Length; i++)
                    if (!Near(a[i], b[i]))
                        throw new InvalidDataException($"ANI re-encode verification failed at {where}[{i}]: value changed ({a[i]} -> {b[i]})");
            }

            if (source.Flags != result.Flags || !Near(source.Duration, result.Duration, 1e-6))
                throw new InvalidDataException("ANI re-encode verification failed: clip flags or duration changed");
            if (source.Items.Count != result.Items.Count)
                throw new InvalidDataException("ANI re-encode verification failed: animated item count changed");

            var resultItems = result.Items.ToDictionary(i => i.Hash);
            foreach (var srcItem in source.Items)
            {
                if (!resultItems.TryGetValue(srcItem.Hash, out var dstItem))
                    throw new InvalidDataException($"ANI re-encode verification failed: item 0x{srcItem.Hash:x8} was lost");
                if (srcItem.Channels.Count != dstItem.Channels.Count)
                    throw new InvalidDataException($"ANI re-encode verification failed: channel count changed for item 0x{srcItem.Hash:x8}");

                for (int c = 0; c < srcItem.Channels.Count; c++)
                {
                    var a = srcItem.Channels[c];
                    var b = dstItem.Channels[c];
                    if (a.Name != b.Name)
                        throw new InvalidDataException($"ANI re-encode verification failed: channel ordering/name changed for item 0x{srcItem.Hash:x8}");

                    // A one-key animated channel is equivalent to a constant in AC11; the writer canonicalises it.
                    if (a.IsConstant || a.Keys.Count <= 1)
                    {
                        CheckVector(a.Evaluate(0), b.Evaluate(0), $"{srcItem.Hash:x8}/{HmAnimation.ChannelLabel(a.Name)}@0");
                        CheckVector(a.Evaluate(source.Duration), b.Evaluate(source.Duration), $"{srcItem.Hash:x8}/{HmAnimation.ChannelLabel(a.Name)}@end");
                        continue;
                    }

                    if (!b.IsConstant && a.Keys.Count != b.Keys.Count && result.Timeblocks > 1)
                    {
                        // split into timeblocks: each block repeats the curve at its edges, so compare the curves, not the key lists
                        foreach (var k in a.Keys)
                        {
                            CheckVector(a.Evaluate(k.T), b.Evaluate(k.T), $"{srcItem.Hash:x8}/{HmAnimation.ChannelLabel(a.Name)}@{k.T:0.####}");
                            double mid = k.T + 0.37 * 0.004;
                            if (mid < a.Keys[a.Keys.Count - 1].T) CheckVector(a.Evaluate(mid), b.Evaluate(mid), $"{srcItem.Hash:x8}/{HmAnimation.ChannelLabel(a.Name)}@{mid:0.####}");
                        }
                        continue;
                    }
                    if (b.IsConstant || a.Keys.Count != b.Keys.Count)
                        throw new InvalidDataException($"ANI re-encode verification failed: key count changed for item 0x{srcItem.Hash:x8}");
                    for (int k = 0; k < a.Keys.Count; k++)
                    {
                        if (!Near(a.Keys[k].T, b.Keys[k].T, 1e-5))
                            throw new InvalidDataException($"ANI re-encode verification failed: key time changed for item 0x{srcItem.Hash:x8}");
                        CheckVector(a.Keys[k].V, b.Keys[k].V, $"{srcItem.Hash:x8}/{HmAnimation.ChannelLabel(a.Name)}/key{k}/value");
                        CheckVector(a.Keys[k].G, b.Keys[k].G, $"{srcItem.Hash:x8}/{HmAnimation.ChannelLabel(a.Name)}/key{k}/tangent");
                    }
                }
            }
            int expectedAnimated = source.Items.SelectMany(i => i.Channels).Count(c => !c.IsConstant && c.Keys.Count > 1);
            bool wrongEncoding = packedOutput
                ? result.TypeCounts[2] != 0 || result.TypeCounts[3] != 0 || result.TypeCounts[4] != expectedAnimated
                : result.TypeCounts[3] != 0 || result.TypeCounts[4] != 0 || result.TypeCounts[2] != expectedAnimated;
            if (wrongEncoding)
                throw new InvalidDataException("ANI re-encode verification failed: output channel encoding does not match the selected profile");
            VerifyLocomotion(source, result);
        }

        private static string EncodingSuffix(HmAnimation.AniEncoding e) =>
            e == HmAnimation.AniEncoding.Packed ? "_PACKED" : e == HmAnimation.AniEncoding.PackedExact ? "_PACKED_EXACT" : e == HmAnimation.AniEncoding.Half ? "_HALF" : "_FULL";

        private static void VerifyLocomotion(HmAnimClip source, HmAnimClip result)
        {
            bool same = source.Locomotion == null ? result.Locomotion == null
                : result.Locomotion != null && source.Locomotion.Zip(result.Locomotion, (a, b) => a == b || (float.IsNaN(a) && float.IsNaN(b))).All(x => x);
            if (!same) throw new InvalidDataException("ANI verification failed: the locomotion (root motion) block was not carried over");
        }

        /// <summary>Half precision or key reduction: the written clip must follow the source curves within the tolerances.</summary>
        private static void VerifyApproximateClip(HmAnimClip source, HmAnimClip result, HmAnimation.AniEncoding encoding, int keyReduction)
        {
            if (source.Flags != result.Flags || Math.Abs(source.Duration - result.Duration) > 1e-6)
                throw new InvalidDataException("ANI verification failed: clip flags or duration changed");
            VerifyLocomotion(source, result);
            var resultItems = result.Items.ToDictionary(i => i.Hash);
            double worst = 0; string where = null;
            foreach (var si in source.Items)
            {
                if (!resultItems.TryGetValue(si.Hash, out var ri)) throw new InvalidDataException($"ANI verification failed: item 0x{si.Hash:x8} was lost");
                foreach (var sc in si.Channels)
                {
                    var rc = ri.Get(sc.Name) ?? throw new InvalidDataException($"ANI verification failed: a channel of 0x{si.Hash:x8} was lost");
                    double tol = AniKeyReducer.Tolerance(sc.Name, keyReduction) + (encoding == HmAnimation.AniEncoding.Half ? 2 * HmAnimation.HalfTolerance(sc.Name) : encoding == HmAnimation.AniEncoding.Packed ? 2 * HmAnimation.PackTolerance : 0) + 2e-5;
                    bool rot = sc.Name == HmAnimation.HRotate;
                    var times = sc.IsConstant ? new List<double> { 0, source.Duration } : sc.Keys.Select(k => k.T).ToList();
                    if (!sc.IsConstant) for (int k = 0; k + 1 < sc.Keys.Count; k++) times.Add((sc.Keys[k].T + sc.Keys[k + 1].T) / 2);
                    foreach (double t in times)
                    {
                        var a = sc.Evaluate(t); var b = rc.Evaluate(t);
                        if (rot)
                        {
                            // Home normalises rotations after evaluating them: compare the rotations, not the raw quaternions
                            double la = Math.Sqrt(a.Sum(x => x * x)), lb = Math.Sqrt(b.Sum(x => x * x)), dot = 0;
                            for (int q = 0; q < 4; q++) { a[q] /= Math.Max(la, 1e-12); b[q] /= Math.Max(lb, 1e-12); dot += a[q] * b[q]; }
                            if (dot < 0) for (int q = 0; q < 4; q++) b[q] = -b[q];
                        }
                        for (int q = 0; q < 4; q++)
                        {
                            double e = Math.Abs(a[q] - b[q]) / tol;
                            if (e > worst) { worst = e; where = $"{HmSkeleton.JointLabel(si.Hash)}/{HmAnimation.ChannelLabel(sc.Name)} at {t:0.###} s"; }
                        }
                    }
                }
            }
            if (worst > 1) throw new InvalidDataException($"ANI verification failed: {where} is off by {worst:0.0}x the tolerance");
        }

        /// <param name="scalePercent">0.10 to 10000: joint translations and root motion scaled (to go with a model and skeleton scaled the same).</param>
        public static ModelConverter.Result ConvertAnimation(string input, string target, string outputDir, OverwriteBehavior overwrite, int maxTextureSize, bool packedAniOutput,
            HmAnimation.AniEncoding? encodingChoice, int keyReduction, double scalePercent) =>
            ConvertAnimation(input, target, outputDir, overwrite, maxTextureSize, packedAniOutput, encodingChoice, keyReduction, scalePercent, 100);

        /// <param name="speedPercent">1 to 400: how fast the clip plays (100 = as is, 200 = twice as fast, half as long).</param>
        public static ModelConverter.Result ConvertAnimation(string input, string target, string outputDir, OverwriteBehavior overwrite, int maxTextureSize, bool packedAniOutput,
            HmAnimation.AniEncoding? encodingChoice, int keyReduction, double scalePercent, double speedPercent)
        {
            using (HmScale.Use(HmScale.FactorFromPercent(scalePercent)))
            using (HmScale.UseSpeed(HmScale.SpeedFromPercent(speedPercent)))
            {
                var r = ConvertAnimation(input, target, outputDir, overwrite, maxTextureSize, packedAniOutput, encodingChoice, keyReduction);
                if (r != null && !HmScale.IsIdentity(HmScale.Current))
                    r.Details.Add($"scaled to {HmScale.Current * 100:0.##}%: joint translations and root motion (rotations and joint scales unchanged); use the same % for its skeleton and model");
                if (r != null && !HmScale.IsIdentity(HmScale.CurrentSpeed))
                    r.Details.Add($"speed {HmScale.CurrentSpeed * 100:0.##}%: plays {(HmScale.CurrentSpeed > 1 ? "faster" : "slower")}, " +
                                  $"{1 / HmScale.CurrentSpeed:0.###}x as long; key times and slopes rescaled (same poses), root motion covers the same distance in the new time");
                return r;
            }
        }

        public static ModelConverter.Result ConvertAnimation(string input, string target, string outputDir, OverwriteBehavior overwrite, int maxTextureSize = 0, bool packedAniOutput = false,
            HmAnimation.AniEncoding? encodingChoice = null, int keyReduction = 0)
        {
            var encoding = encodingChoice ?? (packedAniOutput ? HmAnimation.AniEncoding.Packed : HmAnimation.AniEncoding.Full);
            string ext = Ext(input);
            target = target.ToUpperInvariant();
            string name = Path.GetFileNameWithoutExtension(input);
            var notes = new List<string>();

            if (ext == ".ani")
            {
                var clip = HmAnimation.Read(File.ReadAllBytes(input));
                if (target == "ANI")
                    return ReencodeAnimation(input, HmScale.Adjust(clip), outputDir, overwrite, encoding, keyReduction);
                string sknPath = FindSkeletonFor(input, clip, out var sk);
                var scene = sk != null ? SkeletonScene(input, sk, name, true, maxTextureSize, notes) : new ExportScene { Name = name };
                if (sknPath != null) notes.Insert(0, $"skeleton: {Path.GetFileName(sknPath)} ({sk.Joints.Count} joints){(HomeObjects.IsBuiltIn(sknPath) ? ", " + HomeObjects.BuiltInLabel(sknPath) : "")}");
                AddClip(scene, clip, name, notes);
                scene.Notes.InsertRange(0, notes);
                var r = Write(scene, target, outputDir, name, overwrite);
                if (r != null) r.Summary = $"{clip.Duration / HmScale.CurrentSpeed:0.###} s, {clip.Items.Count} joint(s) animated; " + r.Summary;
                return r;
            }

            // GLB / FBX -> ANI (one per animation), or -> GLB / FBX through the Home conversion
            var doc = ParseOpen(input);
            if (doc.Clips.Count == 0) throw new InvalidDataException("the file has no animations");
            if (target == "ANI")
            {
                Directory.CreateDirectory(outputDir);
                var res = new ModelConverter.Result { Details = new List<string>(doc.Notes) };
                var outs = new List<string>();
                foreach (var (an, clip) in doc.Clips)
                {
                    string encodingSuffix = EncodingSuffix(encoding);
                    string baseName = (doc.Clips.Count == 1 ? name : name + "_" + HmConvert.SafeFileName(an)) + encodingSuffix;
                    string outName = ModelConverter.ReserveName(baseName.ToUpperInvariant(), n => Path.Combine(outputDir, n + ".ANI"), overwrite, out bool renamed);
                    if (outName == null) { res.Details.Add($"{an}: skipped (exists)"); continue; }
                    var scaledClip = HmScale.Adjust(clip);
                    var toWrite = CloneAnimation(scaledClip);
                    var (keysBefore, keysAfter) = AniKeyReducer.Reduce(toWrite, keyReduction);
                    var bytes = HmAnimation.Write(toWrite, encoding);
                    var back = HmAnimation.Read(bytes);   // read-back check
                    if (encoding == HmAnimation.AniEncoding.Half || encoding == HmAnimation.AniEncoding.Packed || keyReduction > 0) VerifyApproximateClip(scaledClip, back, encoding, keyReduction);
                    else VerifyReencodedClip(scaledClip, back, encoding == HmAnimation.AniEncoding.PackedExact);
                    if (keyReduction > 0) res.Details.Add($"{an}: key reduction ({AniKeyReducer.LevelNames[keyReduction]}) {keysBefore:N0} -> {keysAfter:N0} keys");
                    if (encoding == HmAnimation.AniEncoding.Half) res.Details.Add($"{an}: {back.TypeCounts[3]} channel(s) half precision, {back.TypeCounts[2]} kept full (values too large or precise for half)");
                    if (encoding == HmAnimation.AniEncoding.Packed) res.Details.Add($"{an}: {back.TypeCounts[4]} channel(s) packed, {back.TypeCounts[3]} half, {back.TypeCounts[2]} full");
                    if ((clip.Flags & 1) != 0 && clip.Locomotion == null) res.Details.Add($"{an}: marked as locomoting but has no locomotion block, so Home won't apply root motion");
                    if (back.Items.Count != clip.Items.Count) throw new InvalidDataException("read-back check failed");
                    string p = Path.Combine(outputDir, outName + ".ANI");
                    File.WriteAllBytes(p, bytes);
                    outs.Add(p);
                    res.Renamed |= renamed;
                    res.Details.Add($"{an} -> {Path.GetFileName(p)}: {scaledClip.Duration:0.###} s, {clip.Items.Count} joint(s), {clip.Items.Sum(i => i.Channels.Count(c => !c.IsConstant))} animated channel(s), {encoding} Hermite, {bytes.Length:N0} bytes{(clip.Locomotion != null ? ", root motion kept" : "")}");
                }
                if (outs.Count == 0) return null;
                res.OutputPath = outs.Count == 1 ? outs[0] : outputDir;
                res.Summary = $"{outs.Count} clip(s) for a {doc.Skeleton.Joints.Count}-joint skeleton (key 0x{doc.Skeleton.Key:x8})";
                res.Details.Add("the clip animates joints by name: use it with the skeleton it was made for (convert the same GLB on the Skeleton side to get that .SKN)");
                return res;
            }
            var sc = new ExportScene { Name = name };
            AddSkeleton(sc, doc.Skeleton);
            foreach (var (an, clip) in doc.Clips) AddClip(sc, clip, an, notes);
            sc.Notes.AddRange(doc.Notes.Concat(notes));
            return Write(sc, target, outputDir, name, overwrite);
        }

        /// <summary>UI-thread preflight message for a face-rig downgrade that removes joints.</summary>
        public static string SkeletonProfileConfirmationMessage(string input, string target, string faceRigTarget)
        {
            if (Ext(input) != ".skn" || !string.Equals(target, "SKN", StringComparison.OrdinalIgnoreCase) ||
                string.IsNullOrWhiteSpace(faceRigTarget) || faceRigTarget == HmSkeletonProfiles.Preserve)
                return null;
            var source = HmSkeleton.Read(File.ReadAllBytes(input));
            var plan = HmSkeletonProfiles.Plan(source, faceRigTarget);
            if (plan.RemovedJointCount <= 0 || !plan.IsExactCanonicalSource) return null;
            string model = FindModelFor(input, source.Key);
            return $"Downgrade {Path.GetFileName(input)} from {plan.SourceLabel} to {plan.TargetLabel}?\n\n" +
                   $"This will remove {plan.RemovedJointCount} extended face joint(s) and change the skeleton key from 0x{plan.SourceKey:x8} to 0x{plan.TargetKey:x8}.\n\n" +
                   "Animations that target those joints will no longer animate them, and any skinned model that uses those joints may lose valid skin influences. " +
                   "The linked ANI / MDL files are not changed by this operation.\n\n" +
                   (model != null ? $"A nearby model uses the source key: {Path.GetFileName(model)}. Its skeleton reference will need separate attention.\n\n" : "") +
                   "Keep the original file as a backup. Do you want to continue?";
        }

        /// <param name="scalePercent">0.10 to 10000: bind-pose joint offsets scaled (to go with a model and clips scaled the same).</param>
        public static ModelConverter.Result ConvertSkeleton(string input, string target, string outputDir, OverwriteBehavior overwrite, int maxTextureSize, string faceRigTarget, double scalePercent)
        {
            using (HmScale.Use(HmScale.FactorFromPercent(scalePercent)))
            {
                var r = ConvertSkeleton(input, target, outputDir, overwrite, maxTextureSize, faceRigTarget);
                if (r != null && !HmScale.IsIdentity(HmScale.Current))
                    r.Details.Add($"scaled to {HmScale.Current * 100:0.##}%: joint offsets of the bind pose (rotations and joint scales unchanged); use the same % for its model and clips");
                return r;
            }
        }

        public static ModelConverter.Result ConvertSkeleton(string input, string target, string outputDir, OverwriteBehavior overwrite, int maxTextureSize = 0, string faceRigTarget = "PRESERVE")
        {
            string ext = Ext(input);
            target = target.ToUpperInvariant();
            string name = Path.GetFileNameWithoutExtension(input);
            var notes = new List<string>();

            if (ext == ".skn")
            {
                var sk = HmSkeleton.Read(File.ReadAllBytes(input));
                if (target == "SKN")
                {
                    HmSkeletonFile converted;
                    HmSkeletonProfiles.ConversionPlan plan = null;
                    byte[] bytes;
                    if (string.Equals(faceRigTarget, HmSkeletonProfiles.Preserve, StringComparison.OrdinalIgnoreCase) && !HmScale.IsIdentity(HmScale.Current))
                    {
                        if (sk.HasExtras) throw new NotSupportedException("this skeleton has optional LOD / procedural-joint data that the SKN writer doesn't rewrite, so it can't be scaled");
                        converted = HmScale.ScaleSkeleton(sk, HmScale.Current);
                        bytes = HmSkeleton.Write(converted);
                    }
                    else if (string.Equals(faceRigTarget, HmSkeletonProfiles.Preserve, StringComparison.OrdinalIgnoreCase))
                    {
                        // Preserve the complete source container, including any optional data not understood by this writer.
                        converted = sk;
                        bytes = File.ReadAllBytes(input);
                        notes.Add("source SKN preserved byte-for-byte; select Legacy face or Extended face to request a recognised face-profile conversion");
                    }
                    else
                    {
                        converted = HmSkeletonProfiles.ConvertFaceRig(sk, faceRigTarget, out plan, out notes);
                        converted = HmScale.ScaleSkeleton(converted, HmScale.Current);
                        bytes = HmSkeleton.Write(converted);
                    }

                    var back = HmSkeleton.Read(bytes);
                    if (back.Key != converted.Key || back.Joints.Count != converted.Joints.Count)
                        throw new InvalidDataException("SKN profile conversion read-back check failed");

                    Directory.CreateDirectory(outputDir);
                    string suffix = plan == null || plan.IsBodyRig ? "" : (faceRigTarget == HmSkeletonProfiles.LegacyFace ? "_FACE_LEGACY" : "_FACE_EXTENDED");
                    string outStem = name;
                    if (!string.IsNullOrEmpty(suffix))
                    {
                        // FACE_LEGACY -> FACE_EXTENDED, not FACE_LEGACY_FACE_EXTENDED
                        foreach (var old in new[] { "_FACE_LEGACY", "_FACE_EXTENDED" })
                            if (outStem.EndsWith(old, StringComparison.OrdinalIgnoreCase)) outStem = outStem.Substring(0, outStem.Length - old.Length);
                        outStem += suffix;
                    }
                    string outName = ModelConverter.ReserveName(outStem.ToUpperInvariant(), n => Path.Combine(outputDir, n + ".SKN"), overwrite, out bool renamed);
                    if (outName == null) return null;
                    string p = Path.Combine(outputDir, outName + ".SKN");
                    File.WriteAllBytes(p, bytes);
                    if (plan != null && plan.IsBodyRig) notes.Add("no rig conversion was needed: the supplied female / male body SKNs are identical across the two asset generations");
                    if (plan != null && plan.IsNoOp && !plan.IsBodyRig) notes.Add("the input already uses the selected face-rig profile; the SK08 skeleton data is preserved");
                    string mdl = FindModelFor(input, sk.Key);
                    if (mdl != null && sk.Key != converted.Key)
                        notes.Add($"nearby model {Path.GetFileName(mdl)} still stores the source skeleton key 0x{sk.Key:x8}; update its matching model reference separately to 0x{converted.Key:x8}");
                    if (!string.Equals(faceRigTarget, HmSkeletonProfiles.Preserve, StringComparison.OrdinalIgnoreCase))
                        notes.Add("the SKN container remains SK08; this operation changes the face-rig profile, not the binary file-format version");
                    return new ModelConverter.Result
                    {
                        OutputPath = p,
                        Renamed = renamed,
                        Summary = $"{back.Joints.Count} joint(s), key 0x{back.Key:x8}, {bytes.Length:N0} bytes, {(plan == null ? HmSkeletonProfiles.Describe(back) : plan.TargetLabel)}",
                        Details = notes,
                    };
                }

                if (sk.HasExtras) notes.Add("the skeleton has optional / extension header data, which this exporter does not preserve");
                var scene = SkeletonScene(input, sk, name, true, maxTextureSize, notes);
                scene.Notes.InsertRange(0, notes);
                return Write(scene, target, outputDir, name, overwrite);
            }

            var doc = ParseOpen(input);
            if (target == "SKN")
            {
                if (!string.IsNullOrWhiteSpace(faceRigTarget) && faceRigTarget != HmSkeletonProfiles.Preserve)
                    notes.Add("Face rig profile selection applies only to a recognised SKN input; this GLB / FBX skeleton is written as provided");
                Directory.CreateDirectory(outputDir);
                string outName = ModelConverter.ReserveName(name.ToUpperInvariant(), n => Path.Combine(outputDir, n + ".SKN"), overwrite, out bool renamed);
                if (outName == null) return null;
                if (doc.Skeleton.Joints.Count > HmAnimation.MaxAnimatedSkeletonJoints)
                    throw new InvalidDataException($"the skeleton has {doc.Skeleton.Joints.Count} joints; Home's animator supports at most {HmAnimation.MaxAnimatedSkeletonJoints} " +
                                                   "(3 channels per joint within its 512-channel limit). Remove helper or unused bones before exporting.");
                var bytes = HmSkeleton.Write(HmScale.ScaleSkeleton(doc.Skeleton, HmScale.Current));
                var back = HmSkeleton.Read(bytes);
                if (back.Joints.Count != doc.Skeleton.Joints.Count) throw new InvalidDataException("read-back check failed");
                string p = Path.Combine(outputDir, outName + ".SKN");
                File.WriteAllBytes(p, bytes);
                var r = new ModelConverter.Result
                {
                    OutputPath = p,
                    Renamed = renamed,
                    Summary = $"{doc.Skeleton.Joints.Count} joint(s), key 0x{doc.Skeleton.Key:x8}, {bytes.Length:N0} bytes",
                    Details = new List<string>(doc.Notes),
                };
                if (!doc.HadSkin) r.Details.Add(ext == ".fbx" ? "the file has no skin, so the joints are its bones (or animated objects) as they are posed in the file"
                                                              : "the file has no skin, so the joints are its animated nodes and their parents");
                return r;
            }
            var sc = new ExportScene { Name = name };
            AddSkeleton(sc, doc.Skeleton);
            sc.Notes.AddRange(doc.Notes);
            return Write(sc, target, outputDir, name, overwrite);
        }

        // ------------------------------------------------------------------ inspect

        /// <summary>", keyed at N fps" when the clip's keys sit on a regular frame grid.</summary>
        private static string KeyRate(HmAnimClip c)
        {
            var gaps = c.Items.SelectMany(i => i.Channels).Where(ch => !ch.IsConstant && ch.Keys.Count > 2)
                           .SelectMany(ch => ch.Keys.Zip(ch.Keys.Skip(1), (a, b) => b.T - a.T)).Where(g => g > 1e-6).OrderBy(g => g).ToList();
            if (gaps.Count == 0) return "";
            double f = 1 / gaps[gaps.Count / 2];
            return Math.Abs(f - Math.Round(f)) < 0.05 && f >= 1 ? $", keyed at {Math.Round(f)} fps" : $", median key spacing {gaps[gaps.Count / 2] * 1000:0.#} ms";
        }

        private static string RootMotion(HmAnimClip c)
        {
            if (c.Locomotion == null || c.Locomotion.Length < 16)
                return (c.Flags & 1) != 0 ? "marked as locomoting, but has no root-motion block (plays in place)" : "no root motion (plays in place)";
            double d = Math.Sqrt(c.Locomotion[12] * c.Locomotion[12] + c.Locomotion[13] * c.Locomotion[13] + c.Locomotion[14] * c.Locomotion[14]);
            double w = Math.Min(1, Math.Abs(c.Locomotion[11]));
            return $"root motion: moves {d:0.###} m and turns {2 * Math.Acos(w) * 180 / Math.PI:0.#} degrees per loop";
        }

        private static IEnumerable<string> LimitWarnings(HmAnimClip c)
        {
            int channels = c.Items.Sum(i => i.Channels.Count);
            if (c.Items.Count > HmAnimation.MaxItems) yield return $"animates {c.Items.Count} joints; Home allows {HmAnimation.MaxItems} per clip";
            if (channels > HmAnimation.MaxChannels) yield return $"{channels} channels; Home allows {HmAnimation.MaxChannels}";
        }

        public static string Describe(string path)
        {
            var sb = new StringBuilder();
            var data = File.ReadAllBytes(path);
            sb.AppendLine($"-- {Path.GetFileName(path)} ({data.Length:N0} bytes)");
            string ext = Ext(path);
            if (ext == ".skn")
            {
                var sk = HmSkeleton.Read(data);
                int roots = sk.Joints.Count(j => j.Parent < 0), depth = 0;
                foreach (var j in sk.Joints) { int d = 0; for (int p = j.Parent; p >= 0; p = sk.Joints[p].Parent) d++; depth = Math.Max(depth, d); }
                sb.AppendLine($"     Home skeleton (SK08), {sk.Joints.Count} joint(s), {roots} root(s), {depth + 1} level(s), key 0x{sk.Key:x8}");
                sb.AppendLine("     Rig profile: " + HmSkeletonProfiles.Describe(sk));
                sb.AppendLine("     File-format note: all supplied generations use the same SK08 container; the face-rig change is a joint-profile change, not a header version");
                sb.AppendLine("     Joints: " + string.Join(", ", sk.Joints.Take(24).Select(j => j.Name)) + (sk.Joints.Count > 24 ? $", ... ({sk.Joints.Count - 24} more)" : ""));
                string mdl = FindModelFor(path, sk.Key);
                if (mdl != null) sb.AppendLine($"     Used by {Path.GetFileName(mdl)} (same key)");
                var clips = Nearby(path, "*.ani", 0).Where(f =>
                {
                    try { var c = HmAnimation.Read(File.ReadAllBytes(f)); return c.Items.Count > 0 && c.Items.Count(i => sk.IndexOf(i.Hash) >= 0) * 2 >= c.Items.Count; }
                    catch (Exception) { return false; }
                }).Select(Path.GetFileName).ToList();
                if (clips.Count > 0) sb.AppendLine("     Clips beside it for this skeleton: " + string.Join(", ", clips));
                if (sk.HasExtras) sb.AppendLine("     Has optional / extension header data that this exporter does not preserve");
                if (sk.Joints.Count > HmAnimation.MaxAnimatedSkeletonJoints)
                    sb.AppendLine($"     WARNING: more than {HmAnimation.MaxAnimatedSkeletonJoints} joints; Home's animator can't animate this skeleton");
            }
            else if (ext == ".ani")
            {
                var c = HmAnimation.Read(data);
                int animated = c.Items.Sum(i => i.Channels.Count(ch => !ch.IsConstant)), keys = c.Items.Sum(i => i.Channels.Sum(ch => ch.Keys.Count));
                string[] tn = { "constant", "constant (indexed)", "hermite", "half hermite", "packed hermite" };
                sb.AppendLine($"     Home animation clip (AC11), {c.Duration:0.###} s, {c.Items.Count} joint(s), {c.ChannelCount} channel(s): " +
                              string.Join(", ", Enumerable.Range(0, 5).Where(i => c.TypeCounts[i] > 0).Select(i => $"{c.TypeCounts[i]} {tn[i]}")));
                sb.AppendLine($"     {animated} animated channel(s), {keys:N0} key(s), {c.Timeblocks} timeblock(s){KeyRate(c)}");
                sb.AppendLine("     " + RootMotion(c));
                foreach (var w in LimitWarnings(c)) sb.AppendLine("     WARNING: " + w);
                string skn = FindSkeletonFor(path, c, out var sk);
                sb.AppendLine(skn != null ? $"     Skeleton: {Path.GetFileName(skn)}{(HomeObjects.IsBuiltIn(skn) ? " (" + HomeObjects.BuiltInLabel(skn) + ")" : "")} ({c.Items.Count(i => sk.IndexOf(i.Hash) >= 0)} of {c.Items.Count} joints match)"
                                          : "     Skeleton: none found nearby, in the object or among the built-in avatar rigs");
                if (sk != null)
                {
                    var missing = c.Items.Where(i => sk.IndexOf(i.Hash) < 0).Select(i => i.Name).ToList();
                    if (missing.Count > 0) sb.AppendLine($"     Joints the skeleton doesn't have (ignored in game): {string.Join(", ", missing.Take(10))}{(missing.Count > 10 ? ", ..." : "")}");
                }
                sb.AppendLine("     Joints: " + string.Join(", ", c.Items.Take(16).Select(i => i.Name + "(" + string.Join("/", i.Channels.Select(ch => HmAnimation.ChannelLabel(ch.Name)[0] + (ch.IsConstant ? "=" : "~"))) + ")")) +
                              (c.Items.Count > 16 ? $", ... ({c.Items.Count - 16} more)" : "") + "   (t/r/s, = constant, ~ animated)");
            }
            else if (ext == ".glb" || ext == ".gltf" || ext == ".fbx")
            {
                var doc = ParseOpen(path, data);
                sb.AppendLine($"     Skeleton: {doc.Skeleton.Joints.Count} joint(s){(doc.HadSkin ? "" : " (no skin: animated nodes)")}, key 0x{doc.Skeleton.Key:x8}");
                if (doc.Skeleton.Joints.Count > HmAnimation.MaxAnimatedSkeletonJoints)
                    sb.AppendLine($"     WARNING: more than {HmAnimation.MaxAnimatedSkeletonJoints} joints; Home's animator can't animate this skeleton");
                foreach (var (n, c) in doc.Clips)
                {
                    sb.AppendLine($"     Animation {n}: {c.Duration:0.###} s, {c.Items.Count} joint(s), {c.Items.Sum(i => i.Channels.Count(ch => !ch.IsConstant))} animated channel(s), {c.Items.Sum(i => i.Channels.Sum(ch => ch.Keys.Count)):N0} key(s){KeyRate(c)}; {RootMotion(c)}");
                    foreach (var w in LimitWarnings(c)) sb.AppendLine("       WARNING: " + w);
                }
                if (doc.Clips.Count == 0) sb.AppendLine("     No animations");
                foreach (var n in doc.Notes) sb.AppendLine("     Note: " + n);
            }
            return sb.ToString();
        }
    }
}
