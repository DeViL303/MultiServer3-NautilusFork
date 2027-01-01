#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Nautilus2027.Formats.Home
{
    /// <summary>
    /// Profiles observed in the supplied Home skeleton sets. These are rig generations, not different SKN
    /// container versions: every inspected file uses the same SK08 header and section layout.
    /// The face rigs have an extended profile with 15 additional joints; body rigs are identical across sets.
    /// </summary>
    public static class HmSkeletonProfiles
    {
        public const string Preserve = "PRESERVE";
        public const string LegacyFace = "LEGACY";
        public const string ExtendedFace = "EXTENDED";

        public sealed class ConversionPlan
        {
            public string Gender;
            public string SourceLabel;
            public string TargetLabel;
            public string TargetProfile;
            public uint SourceKey;
            public uint TargetKey;
            public int AddedJointCount;
            public int RemovedJointCount;
            public bool IsBodyRig;
            public bool IsNoOp;
            public bool IsExactCanonicalSource;
            public int ReparentedJointCount;
        }

        private sealed class Profile
        {
            public string Id;
            public string Gender;
            public string Kind;
            public string Label;
            public string FileName;
            public HmSkeletonFile Skeleton;
        }

        private static readonly Lazy<List<Profile>> Profiles = new Lazy<List<Profile>>(LoadProfiles, true);

        private static List<Profile> LoadProfiles()
        {
            var definitions = new[]
            {
                ("F_BODY", "Female", "BODY", "female body rig", "female_body.skn"),
                ("M_BODY", "Male", "BODY", "male body rig", "male_body.skn"),
                ("M_BIND", "Male", "BIND", "male bind skeleton", "male_bind.skn"),
                ("F_FACE_LEGACY", "Female", "FACE_LEGACY", "female face rig – legacy (77 joints)", "female_face_legacy.skn"),
                ("M_FACE_LEGACY", "Male", "FACE_LEGACY", "male face rig – legacy (78 joints)", "male_face_legacy.skn"),
                ("F_FACE_EXTENDED", "Female", "FACE_EXTENDED", "female face rig – extended (92 joints)", "female_face_extended.skn"),
                ("M_FACE_EXTENDED", "Male", "FACE_EXTENDED", "male face rig – extended (93 joints)", "male_face_extended.skn"),
            };

            var result = new List<Profile>();
            foreach (var d in definitions)
            {
                string path = Path.Combine(AppContext.BaseDirectory, "dependencies", "skeleton_profiles", d.Item5);
                if (!File.Exists(path))
                    throw new FileNotFoundException("The bundled SKN rig reference is missing. Restore the project's dependencies/skeleton_profiles folder.", path);
                var sk = HmSkeleton.Read(File.ReadAllBytes(path));
                result.Add(new Profile { Id = d.Item1, Gender = d.Item2, Kind = d.Item3, Label = d.Item4, FileName = d.Item5, Skeleton = sk });
            }
            return result;
        }

        private static HashSet<uint> HashSetOf(HmSkeletonFile sk) => new HashSet<uint>(sk.Joints.Select(j => j.Hash));

        private static Profile FindProfile(HmSkeletonFile sk)
        {
            if (sk == null || sk.Joints == null || sk.Joints.Count == 0) return null;
            var hashes = HashSetOf(sk);
            foreach (var p in Profiles.Value)
            {
                if (p.Skeleton.Joints.Count == sk.Joints.Count && hashes.SetEquals(HashSetOf(p.Skeleton)))
                    return p;
            }
            return null;
        }

        /// <summary>
        /// The avatar rig with exactly these joints (its key and joint order), or null. A model made on the avatar's skeleton in
        /// an editor has to use that key and order, or the game can't put it on the avatar; a default Blender export has lost both.
        /// </summary>
        public static (uint Key, List<uint> Order, string Label)? AvatarRig(IReadOnlyCollection<uint> hashes, out string hint)
        {
            hint = null;
            try
            {
                var set = new HashSet<uint>(hashes);
                foreach (var p in Profiles.Value)
                    if (p.Skeleton.Joints.Count == hashes.Count && set.SetEquals(HashSetOf(p.Skeleton)))
                        return (p.Skeleton.Key, p.Skeleton.Joints.Select(j => j.Hash).ToList(), p.Label);
                foreach (var p in Profiles.Value.Where(p => p.Kind == "BODY"))
                {
                    int common = HashSetOf(p.Skeleton).Count(set.Contains), all = p.Skeleton.Joints.Count;
                    if (common < all * 3 / 4) continue;
                    hint = $"the skeleton is nearly the {p.Label}, but {all - common} of its {all} joints are missing and {set.Count - common} are extra; avatar clothing needs exactly the avatar's joints";
                    break;
                }
            }
            catch (IOException) { }   // the reference rigs aren't there
            return null;
        }

        /// <summary>Human-readable classification for Inspect; unknown SK08 rigs are still valid generic skeletons.</summary>
        public static string Describe(HmSkeletonFile sk)
        {
            var p = FindProfile(sk);
            if (p == null) return "unclassified SK08 rig (no matching supplied reference profile)";
            if (p.Kind == "BODY") return $"{p.Label} (81 joints; byte-identical across the two supplied generations)";
            if (p.Kind == "BIND") return $"{p.Label} (74 joints; no newer counterpart was supplied)";
            return p.Label;
        }

        public static ConversionPlan Plan(HmSkeletonFile source, string targetProfile)
        {
            targetProfile = (targetProfile ?? Preserve).ToUpperInvariant();
            if (targetProfile != LegacyFace && targetProfile != ExtendedFace)
                throw new NotSupportedException("Choose Legacy face or Extended face to convert a supplied face-rig profile.");
            if (source == null || source.Joints == null) throw new InvalidDataException("the source skeleton is empty");
            for (int i = 0; i < source.Joints.Count; i++)
                if (source.Joints[i].Parent < -1 || source.Joints[i].Parent >= i)
                    throw new InvalidDataException($"joint {i} has an invalid or forward parent link; profile conversion requires parent-first joint order");
            if (source.HasExtras) throw new NotSupportedException("this skeleton contains non-zero optional / extension header data that this profile converter does not preserve");

            var current = FindProfile(source);
            if (current == null)
                throw new NotSupportedException("this SKN does not match one of the supplied canonical body / face / bind rig profiles; no version conversion will be guessed");

            var plan = new ConversionPlan
            {
                Gender = current.Gender,
                SourceLabel = current.Label,
                SourceKey = source.Key,
                TargetProfile = targetProfile,
                TargetLabel = targetProfile == LegacyFace
                    ? (current.Gender == "Female" ? "female face rig – legacy (77 joints)" : "male face rig – legacy (78 joints)")
                    : (current.Gender == "Female" ? "female face rig – extended (92 joints)" : "male face rig – extended (93 joints)"),
                IsBodyRig = current.Kind == "BODY",
            };

            if (current.Kind == "BODY")
            {
                plan.TargetKey = source.Key;
                plan.TargetLabel = current.Label;
                plan.IsNoOp = true;
                return plan;
            }
            if (current.Kind == "BIND")
                throw new NotSupportedException("BIND_SKELETON_MALE is a separate 74-joint rig; no matching newer bind-skeleton sample was supplied, so it cannot be converted safely");
            if (current.Kind != "FACE_LEGACY" && current.Kind != "FACE_EXTENDED")
                throw new NotSupportedException("only the supplied female / male face-rig profiles have a verified legacy-to-extended mapping");

            string wantedKind = targetProfile == LegacyFace ? "FACE_LEGACY" : "FACE_EXTENDED";
            var target = Profiles.Value.FirstOrDefault(p => p.Gender == current.Gender && p.Kind == wantedKind);
            if (target == null) throw new InvalidDataException("the target face-rig reference is missing");

            plan.TargetKey = target.Skeleton.Key;
            plan.IsNoOp = current.Kind == target.Kind;
            if (plan.IsNoOp) return plan;

            var sourceHashes = HashSetOf(source);
            var targetHashes = HashSetOf(target.Skeleton);
            plan.AddedJointCount = targetHashes.Except(sourceHashes).Count();
            plan.RemovedJointCount = sourceHashes.Except(targetHashes).Count();
            plan.ReparentedJointCount = CountParentHashChanges(source, target.Skeleton, sourceHashes.Intersect(targetHashes));
            plan.IsExactCanonicalSource = IsSameCanonicalSkeleton(source, current.Skeleton);
            return plan;
        }

        /// <summary>
        /// Convert only between the supplied female / male face profiles. The converter deliberately requires
        /// the canonical source bind pose / hierarchy because these supplied generations change the parent of
        /// one shared facial joint; modified custom rigs are refused rather than silently altered.
        /// </summary>
        public static HmSkeletonFile ConvertFaceRig(HmSkeletonFile source, string targetProfile, out ConversionPlan plan, out List<string> notes)
        {
            notes = new List<string>();
            plan = Plan(source, targetProfile);
            if (plan.IsBodyRig)
            {
                notes.Add("body skeletons in the supplied legacy and newer sets are byte-identical; the SK08 data and skeleton key are preserved without conversion");
                return Clone(source);
            }

            string wantedKind = plan.TargetProfile == LegacyFace ? "FACE_LEGACY" : "FACE_EXTENDED";
            // An out parameter cannot be captured inside a lambda. Copy the value to a local first.
            string targetGender = plan.Gender;
            var targetProfileData = Profiles.Value.First(p => p.Gender == targetGender && p.Kind == wantedKind);
            var target = Clone(targetProfileData.Skeleton);
            target.OwnsMemory = source.OwnsMemory;
            target.HasExtras = false;

            if (plan.IsNoOp)
            {
                notes.Add("the input already matches the selected face-rig profile; its joints and key are preserved");
                return Clone(source);
            }

            if (plan.IsExactCanonicalSource)
            {
                notes.Add("the source matches the supplied canonical rig; the output uses the exact target reference bind pose, hierarchy, joint order and skeleton key");
            }
            else
            {
                throw new NotSupportedException("the joint set matches a supplied face-rig profile, but its bind pose or parent hierarchy has been modified from the reference. Automatic profile conversion is limited to the validated reference layouts so custom skeleton data is not silently replaced");
            }

            HmSkeleton.RebuildLinks(target);
            if (plan.AddedJointCount > 0) notes.Add($"added {plan.AddedJointCount} target-profile joint(s)");
            if (plan.RemovedJointCount > 0) notes.Add($"removed {plan.RemovedJointCount} joint(s) that do not exist in the target profile");
            if (plan.ReparentedJointCount > 0) notes.Add($"{plan.ReparentedJointCount} shared joint(s) use a different parent relationship in the target profile");
            if (source.Key != target.Key) notes.Add($"skeleton key changed 0x{source.Key:x8} -> 0x{target.Key:x8}; any MDL that stores the old key must be updated separately");
            return target;
        }

        /// <summary>
        /// Count shared joints whose parent joint (identified by its stable hash, not its array index)
        /// differs between two skeleton profiles. A root parent is represented by null.
        /// </summary>
        private static int CountParentHashChanges(HmSkeletonFile source, HmSkeletonFile target, IEnumerable<uint> sharedJointHashes)
        {
            if (source == null || target == null || sharedJointHashes == null)
                throw new ArgumentNullException(source == null ? nameof(source) : target == null ? nameof(target) : nameof(sharedJointHashes));

            var sourceByHash = source.Joints.ToDictionary(j => j.Hash);
            var targetByHash = target.Joints.ToDictionary(j => j.Hash);

            uint? ParentHash(HmSkeletonFile skeleton, SkJoint joint)
            {
                if (joint.Parent < 0) return null;
                if (joint.Parent >= skeleton.Joints.Count)
                    throw new InvalidDataException($"joint {joint.Index} has an invalid parent index");
                return skeleton.Joints[joint.Parent].Hash;
            }

            int changes = 0;
            foreach (uint hash in sharedJointHashes.Distinct())
            {
                if (!sourceByHash.TryGetValue(hash, out var sourceJoint) || !targetByHash.TryGetValue(hash, out var targetJoint))
                    continue;
                if (ParentHash(source, sourceJoint) != ParentHash(target, targetJoint))
                    changes++;
            }
            return changes;
        }

        private static bool IsSameCanonicalSkeleton(HmSkeletonFile a, HmSkeletonFile b)
        {
            // The skeleton key is intentionally ignored: it can be regenerated independently of the rig data.
            if (a.OwnsMemory != b.OwnsMemory || a.Joints.Count != b.Joints.Count || a.HasExtras != b.HasExtras) return false;
            for (int i = 0; i < a.Joints.Count; i++)
            {
                var x = a.Joints[i]; var y = b.Joints[i];
                if (x.Hash != y.Hash || x.Flags != y.Flags || x.Parent != y.Parent) return false;
                if (x.Q.Concat(x.T).Concat(new[] { (double)x.TW }).Concat(x.S).Concat(new[] { (double)x.SW })
                    .Zip(y.Q.Concat(y.T).Concat(new[] { (double)y.TW }).Concat(y.S).Concat(new[] { (double)y.SW }), (u, v) => Math.Abs(u - v))
                    .Any(delta => delta > 1e-7)) return false;
            }
            return true;
        }

        private static HmSkeletonFile Clone(HmSkeletonFile source) => new HmSkeletonFile
        {
            Key = source.Key,
            OwnsMemory = source.OwnsMemory,
            HasExtras = source.HasExtras,
            Joints = source.Joints.Select(j => new SkJoint
            {
                Index = j.Index, Hash = j.Hash, Flags = j.Flags, Parent = j.Parent, NextSibling = j.NextSibling, FirstChild = j.FirstChild,
                Q = (double[])j.Q.Clone(), T = (double[])j.T.Clone(), S = (double[])j.S.Clone(), TW = j.TW, SW = j.SW,
            }).ToList(),
        };
    }
}
