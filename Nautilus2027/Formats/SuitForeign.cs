#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.RegularExpressions;
using Nautilus2027.Formats.Home;

namespace Nautilus2027.Formats
{
    /// <summary>
    /// Animations from other programs for a full body suit: finds those in a model and in the files next to it, and moves them from the skeleton they were made for (Mixamo and the
    /// others BoneNames knows) onto the avatar's. Every bone turns as far from its rest pose as it did there; the rest poses (T, A) are brought together by the way the limbs point.
    /// </summary>
    internal static class ForeignMoves
    {
        public static readonly string[] Files = { ".glb", ".gltf", ".fbx" };
        private const long Biggest = 120L * 1024 * 1024;

        /// <summary>An animation that was found but not yet moved onto the avatar.</summary>
        internal sealed class Found
        {
            public string Name, File;               // to show; the file it is in
            public bool Beside;                     // in a file next to the model, not in the model
            public float Length;
            public HmAnimClip Clip;                 // null for one that is on the avatar's skeleton already
            public HmSkeletonFile Bones;
            public ForeignFaces.Names Face;         // what its face shapes are, when it moves them
            public bool OnlyFace;                   // it moves nothing else: Home's idle body goes with it
            public AniChoice Ready;
        }

        // ------------------------------------------------------------------ finding them

        /// <summary>The animations in a model and in the files beside it (or in a folder called Animations there) that are made for the same bones, or for the avatar's.</summary>
        public static List<Found> Look(string model)
        {
            var o = new List<Found>();
            GltfAnimDoc own = null;
            if (Files.Contains(Path.GetExtension(model).ToLowerInvariant()))
                try { own = AnimationConverter.ParseOpen(model); }
                catch (Exception ex) when (!(ex is OutOfMemoryException)) { DebugLog.Write("Suit animations", $"{model}: no bones or animations to be read ({ex.Message})"); }
            var bones = Labels(own?.Skeleton);
            if (own != null) Add(o, own, model, false, null, bones.Count > 0);
            string folder = Path.GetDirectoryName(Path.GetFullPath(model));
            var files = new List<string>();
            try
            {
                files.AddRange(Directory.EnumerateFiles(folder));
                foreach (string d in Directory.EnumerateDirectories(folder).Where(d => Regex.IsMatch(Path.GetFileName(d), "^(ani|anims?|animations?|motions?|moves|clips|dances?|emotes?)$", RegexOptions.IgnoreCase))) files.AddRange(Directory.EnumerateFiles(d));
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
            int left = 80; var clock = System.Diagnostics.Stopwatch.StartNew();
            foreach (string f in files.Where(f => !string.Equals(Path.GetFullPath(f), Path.GetFullPath(model), StringComparison.OrdinalIgnoreCase)).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                string ext = Path.GetExtension(f).ToLowerInvariant();
                if (ext != ".ani" && (bones.Count == 0 || !Files.Contains(ext)) || new FileInfo(f).Length > Biggest || left-- <= 0 || clock.ElapsedMilliseconds > 12000) continue;       // a folder full of everything
                try
                {
                    if (ext == ".ani") { foreach (var c in SuitAnimations.In(f)) o.Add(new Found { Name = c.Name, File = f, Beside = true, Length = c.Length, Ready = c }); continue; }
                    var doc = AnimationConverter.ParseOpen(f);
                    var its = Labels(doc.Skeleton);
                    if (its.Count >= 8 && its.Count(bones.Contains) > 0.7f * Math.Min(its.Count, bones.Count)) Add(o, doc, f, true, own.Skeleton);
                }
                catch (Exception ex) when (!(ex is OutOfMemoryException)) { DebugLog.Write("Suit animations", $"{f}: {ex.Message}"); }
            }
            return o;
        }

        /// <summary>All animations in one GLB or FBX, on the avatar's skeleton. Throws when it can't be read.</summary>
        public static List<AniChoice> In(string file, bool female)
        {
            var o = new List<Found>();
            var doc = AnimationConverter.ParseOpen(file);
            bool person = Labels(doc.Skeleton).Count >= 8;
            Add(o, doc, file, false, null, person);
            if (o.Count == 0 && !person) throw new InvalidDataException("its bones aren't those of a person, or have names Nautilus doesn't know");
            return Move(o, female);
        }

        private static HashSet<string> Labels(HmSkeletonFile s)
        {
            if (s == null) return new HashSet<string>();
            var names = s.Joints.Select(j => j.Label ?? j.Name).ToList();
            var kinds = BoneNames.Of(names, s.Joints.Select(j => (int)j.Parent).ToList());
            return new HashSet<string>(names.Where((n, i) => kinds[i].Bone != BodyBone.None && kinds[i].Bone < BodyBone.Eye), StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>usual: the model's own skeleton; a file with only an animation may not say what the pose at rest is.</summary>
        private static void Add(List<Found> to, GltfAnimDoc doc, string file, bool beside, HmSkeletonFile usual, bool person = true)
        {
            var bones = doc.Skeleton;
            if (usual != null && doc.RestPoseFromCurrentPose)
            {
                var by = usual.Joints.GroupBy(j => j.Label ?? j.Name).ToDictionary(g => g.Key, g => g.First());
                if (bones.Joints.All(j => by.ContainsKey(j.Label ?? j.Name))) bones = usual;
            }
            var hashes = new HashSet<uint>(doc.Skeleton.Joints.Select(j => j.Hash));
            ForeignFaces.Names face = null;
            ForeignFaces.Join(doc);
            int all = doc.Clips.Count + doc.FaceOnly.Count;
            if (doc.Clips.Concat(doc.FaceOnly).Any(c => ForeignFaces.Moves(c.Clip)))
                try { face = ForeignFaces.Read(file, doc.Clips.Concat(doc.FaceOnly).Select(c => c.Clip)); }
                catch (Exception ex) when (!(ex is OutOfMemoryException)) { DebugLog.Write("Suit animations", $"{file}: its face shapes couldn't be read ({ex.Message})"); }
            foreach (var (name, clip) in doc.Clips.Concat(doc.FaceOnly))
            {
                // a T-pose is no animation
                int moving = clip.Items.Count(i => hashes.Contains(i.Hash) && i.Get(HmAnimation.HRotate) is { IsConstant: false });
                var its = ForeignFaces.Moves(clip) ? face : null;
                if (clip.Duration < 0.2f || (moving < 3 || !person) && its == null) continue;
                to.Add(new Found { Name = Called(name, file, all), File = file, Beside = beside, Length = clip.Duration, Clip = clip, Face = its, OnlyFace = moving < 3 || !person, Bones = ReferenceEquals(bones, usual) ? Rename(usual, doc.Skeleton) : bones });
            }
        }

        /// <summary>The first skeleton's pose with the second one's joint numbers, for a clip of the second.</summary>
        private static HmSkeletonFile Rename(HmSkeletonFile pose, HmSkeletonFile numbers)
        {
            var o = new HmSkeletonFile { Key = pose.Key };
            foreach (var j in pose.Joints)
            {
                var n = numbers.Joints.FirstOrDefault(x => (x.Label ?? x.Name) == (j.Label ?? j.Name));
                o.Joints.Add(new SkJoint { Index = j.Index, Parent = j.Parent, Flags = j.Flags, Q = j.Q, T = j.T, S = j.S, Label = j.Label ?? j.Name, Hash = n?.Hash ?? j.Hash });
            }
            return o;
        }

        /// <summary>A name for people: Mixamo calls all of them "mixamo.com", Blender puts "Armature|" in front.</summary>
        internal static string Called(string name, string file, int many)
        {
            string stem = Path.GetFileNameWithoutExtension(file).Replace('_', ' ').Trim();
            foreach (string part in (name ?? "").Split('|').Reverse())
            {
                string p = part.Replace('_', ' ').Trim();
                if (p.Length == 0 || Regex.IsMatch(p, "^(mixamo\\.com|take ?\\d*|key|base ?|layer ?\\d*|base ?layer|scene|armature|animation[ .]?\\d*|anim|default|root|unreal take|action)$", RegexOptions.IgnoreCase)) continue;
                if (many == 1 && Regex.IsMatch(p, "armature|mixamo", RegexOptions.IgnoreCase)) continue;
                return char.ToUpperInvariant(p[0]) + p.Substring(1);
            }
            var at = stem.LastIndexOf('@');          // Unity: Model@Animation
            return at >= 0 && at < stem.Length - 1 ? stem.Substring(at + 1) : stem;
        }

        // ------------------------------------------------------------------ which box

        /// <summary>What an animation is for by its name; null when that says nothing.</summary>
        internal static SuitUse? UseOf(string name)
        {
            string n = " " + Regex.Replace(Regex.Replace(name ?? "", "([a-z])([A-Z])", "$1 $2"), "[^A-Za-z]+", " ").ToLowerInvariant() + " ";
            bool Has(string words) => Regex.IsMatch(n, " (" + words + ") ");
            bool left = Has("left|l"), right = Has("right|r");
            if (Regex.IsMatch(n, "danc|samba|salsa|rumba|tango|cha cha|hip ?hop|twerk|breakdance|macarena|shuffl|gangnam|thriller|ymca|capoeira|floss|moonwalk|disco|rave|ballet|flair|headspin|robot|locking|popping|house|swing|bboy|jazz|krump|running man")) return SuitUse.Dance;
            if (Has("turn|turning") && (left || right)) return left ? SuitUse.TurnLeft : SuitUse.TurnRight;
            bool odd = Has("back|backward|backwards|strafe|strafing|side|sideways|crouch|crouching|crouched|sneak|sneaking|jump|jumping|injured|limping|stop|start|to|sit|sitting|crawl|death|dying|hit|fall|falling|aim|aiming|rifle|pistol|sword|attack|swim|climb|climbing|left|right");
            if (!odd && (Has("fast walk|brisk walk|power walk|jog|jogging|trot") || Has("walk|walking") && Has("fast|brisk|quick"))) return SuitUse.FastWalk;
            if (!odd && Has("walk|walking|walks|walkcycle|stroll|strut|strutting|catwalk")) return SuitUse.Walk;
            if (!odd && Has("run|running|runs|runcycle|sprint|sprinting")) return SuitUse.Run;
            if (Has("idle|idling|standing|stand|breathing|breath|waiting|rest") && !Has("sit|sitting|crouch|crouching|jump|jumping|rifle|pistol|sword|to")) return left ? SuitUse.IdleLeft : right ? SuitUse.IdleRight : SuitUse.Idle;
            return null;
        }

        /// <summary>Puts them in the boxes: walk, run and idle by their names, more idles as other ways to stand, and the rest in the emote menu. Gives what found no place.</summary>
        public static List<AniChoice> Sort(List<AniChoice> all, bool female, Action<int, SuitMove> put)
        {
            var taken = new HashSet<int>(); var over = new List<AniChoice>();
            bool Try(AniChoice c, SuitUse use)
            {
                int box = use == SuitUse.Dance ? Enumerable.Range(Single, Dances).Where(b => !taken.Contains(b)).DefaultIfEmpty(-1).First() : Array.IndexOf(SuitBoxes.Single, use);
                if (box < 0 || !taken.Add(box)) return false;
                put(box, c.ToMove(use, female));
                return true;
            }
            var later = new List<AniChoice>();
            foreach (var c in all)
            {
                var use = UseOf(c.Name);
                if (use == null || use == SuitUse.Dance) { later.Add(c); continue; }
                if (Try(c, use.Value)) continue;
                if (use == SuitUse.Idle && (Try(c, SuitUse.IdleLeft) || Try(c, SuitUse.IdleRight)) || use == SuitUse.Walk && Try(c, SuitUse.FastWalk)) continue;
                over.Add(c);
            }
            foreach (var c in later.OrderBy(c => UseOf(c.Name) == SuitUse.Dance ? 0 : 1)) if (!Try(c, SuitUse.Dance)) over.Add(c);
            return over;
        }
        private static int Single => SuitBoxes.Single.Length;
        private const int Dances = SuitBoxes.Dances;

        // ------------------------------------------------------------------ onto the avatar's skeleton

        /// <summary>All of them as clips for this body; ones that don't work out are left out.</summary>
        public static List<AniChoice> Move(List<Found> found, bool female, Action<string> say = null)
        {
            var o = new AniChoice[found.Count];
            System.Threading.Tasks.Parallel.For(0, found.Count, n =>
            {
                var f = found[n];
                if (f.Ready != null) { o[n] = f.Ready; return; }
                say?.Invoke($"moving {f.Name} onto the avatar");
                try
                {
                    float speed = 0;
                    var clip = f.OnlyFace ? ForeignFaces.Still(female, f.Length) : OntoAvatar(f.Clip, f.Bones, female, out speed);
                    if (clip == null) return;
                    byte[] face = null;
                    try { face = ForeignFaces.Ani(f.Clip, f.OnlyFace ? null : f.Bones, f.Face, female, clip.Duration); }
                    catch (Exception ex) when (ex is InvalidDataException || ex is IOException) { DebugLog.Write("Suit animations", $"{f.File} {f.Name}: its face: {ex.Message}"); }
                    if (f.OnlyFace && face == null) return;
                    o[n] = new AniChoice { Name = f.Name, File = f.File, Kind = Kind(UseOf(f.Name)), Male = !female, Female = female, Body = HmAnimation.Write(clip, HmAnimation.AniEncoding.Packed), Face = face, Length = clip.Duration, Speed = speed > 0 ? speed : SuitAnimations.StepSpeed(clip) };
                }
                catch (InvalidDataException ex) { DebugLog.Write("Suit animations", $"{f.File} {f.Name}: {ex.Message}"); }
            });
            return o.Where(c => c != null).ToList();
        }
        private static string Kind(SuitUse? u) => u == null ? "" : u <= SuitUse.Run ? "Walking" : u == SuitUse.Dance ? "Emote" : u >= SuitUse.TurnLeft ? "Turning" : "Standing";

        private static Quaternion Q(double[] q) => Quaternion.Normalize(new Quaternion((float)q[0], (float)q[1], (float)q[2], (float)q[3]));
        private static Vector3 V(double[] v) => new Vector3((float)v[0], (float)v[1], (float)v[2]);
        private static Vector3 Unit(Vector3 v) { float l = v.Length(); return l > 1e-9f ? v / l : Vector3.UnitY; }
        private static Quaternion Back(Quaternion q) => Quaternion.Conjugate(q);
        /// <summary>The least turn from one direction to another.</summary>
        private static Quaternion Least(Vector3 a, Vector3 b)
        {
            a = Unit(a); b = Unit(b);
            float d = Vector3.Dot(a, b);
            if (d < -0.9999f) return Quaternion.CreateFromAxisAngle(Unit(Vector3.Cross(a, Math.Abs(a.X) < 0.9f ? Vector3.UnitX : Vector3.UnitY)), (float)Math.PI);
            return Quaternion.Normalize(new Quaternion(Vector3.Cross(a, b), 1 + d));
        }
        private static Quaternion Frame(Vector3 up, Vector3 side)
        {
            var y = Unit(up); var z = Unit(Vector3.Cross(side, y)); var x = Vector3.Cross(y, z);
            return Quaternion.CreateFromRotationMatrix(new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1));
        }
        private static Quaternion Part(Quaternion q, float k) => Quaternion.Slerp(Quaternion.Identity, q.W < 0 ? Quaternion.Negate(q) : q, k);
        private static Quaternion Twist(Quaternion q, Vector3 about)
        {
            var r = new Quaternion(about * Vector3.Dot(new Vector3(q.X, q.Y, q.Z), about), q.W);
            return r.LengthSquared() < 1e-9f ? Quaternion.Identity : Quaternion.Normalize(r);
        }

        /// <summary>A skeleton as it hangs together: positions and turns of all joints for their local ones.</summary>
        private sealed class Pose
        {
            public readonly Quaternion[] Turn; public readonly Vector3[] At; private readonly Matrix4x4[] _m;
            private readonly HmSkeletonFile _s;
            public Pose(HmSkeletonFile s) { _s = s; Turn = new Quaternion[s.Joints.Count]; At = new Vector3[s.Joints.Count]; _m = new Matrix4x4[s.Joints.Count]; }
            public Pose Set(Func<int, (Vector3 T, Quaternion Q, Vector3 S)> local)
            {
                for (int i = 0; i < At.Length; i++)
                {
                    var (t, q, s) = local(i);
                    int p = _s.Joints[i].Parent;
                    var m = Matrix4x4.CreateScale(s) * Matrix4x4.CreateFromQuaternion(q); m.Translation = t;
                    _m[i] = p >= 0 ? m * _m[p] : m;
                    At[i] = _m[i].Translation; Turn[i] = p >= 0 ? Quaternion.Normalize(Turn[p] * q) : q;
                }
                return this;
            }
        }

        // how the avatar's helper joints follow the limb they belong to (measured from the game's own animations): all of its swing, and this much of its twist
        private static readonly (uint Joint, string Limb, float Twist)[] Helpers =
        {
            (0x8f31f052, "leftupleg", 0.25f), (0x1638a1e8, "leftupleg", 0.6f), (0x7304e0f3, "rightupleg", 0.25f), (0xea0db149, "rightupleg", 0.6f),
            (0xa0503013, "leftarm", 1), (0x395961a9, "leftarm", 1), (0xebf1984d, "rightarm", 1), (0x72f8c9f7, "rightarm", 1),
        };
        // the forearm turns with the hand in two halves
        private static readonly (uint Joint, string Hand)[] Forearms = { (0x354b5d07, "lefthand"), (0xac420cbd, "lefthand"), (0x9fe03cfe, "righthand"), (0x06e96d44, "righthand") };
        private static readonly string[] FingerNames = { "thumb", "index", "middle", "ring", "pinky" };

        /// <summary>A clip of another skeleton as one of the avatar's. speed: how fast it went forward, in metres a second (it is made to stay in place).</summary>
        internal static HmAnimClip OntoAvatar(HmAnimClip clip, HmSkeletonFile bones, bool female, out float speed)
        {
            var names = bones.Joints.Select(j => j.Label ?? j.Name).ToList();
            var kinds = BoneNames.Of(names, bones.Joints.Select(j => (int)j.Parent).ToList());
            int First(BodyBone b, char side) => Array.FindIndex(kinds, k => k.Bone == b && k.Side == side);
            var items = clip.Items.GroupBy(i => i.Hash).ToDictionary(g => g.Key, g => g.First());
            var rest = new Pose(bones).Set(i => (V(bones.Joints[i].T), Q(bones.Joints[i].Q), V(bones.Joints[i].S)));
            int head = First(BodyBone.Head, ' ');
            foreach (char c in "lr") foreach (var b in new[] { BodyBone.UpperArm, BodyBone.Forearm, BodyBone.Thigh, BodyBone.Shin }) if (First(b, c) < 0) throw new InvalidDataException("not all arms and legs are there");
            // the hips are where the legs and the back come together: some rigs have more bones above that
            bool Above(int a, int b) { for (int k = b; k >= 0; k = bones.Joints[k].Parent) if (k == a) return true; return false; }
            int hips = bones.Joints[First(BodyBone.Thigh, 'l')].Parent;
            while (hips >= 0 && !(Above(hips, First(BodyBone.Thigh, 'r')) && Above(hips, First(BodyBone.UpperArm, 'l')))) hips = bones.Joints[hips].Parent;
            if (hips < 0) hips = First(BodyBone.Hips, ' ');       // legs and back side by side, with nothing above both
            if (hips < 0) throw new InvalidDataException("the hips aren't there");
            // the line up the back: from the hips to the head
            List<int> Line(BodyBone b) => Enumerable.Range(0, kinds.Length).Where(i => kinds[i].Bone == b && kinds[i].Side == ' ').OrderBy(i => { int n = 0; for (int k = i; k >= 0; k = bones.Joints[k].Parent) n++; return n; }).ToList();
            var spine = Line(BodyBone.Spine).Where(i => i != hips).ToList(); var neck = Line(BodyBone.Neck);
            int chest = spine.Count > 0 ? spine[spine.Count - 1] : hips;

            // which way up and round it stands: straight along the axes unless it leans a lot
            var up = Unit((head >= 0 ? rest.At[head] : rest.At[First(BodyBone.UpperArm, 'l')] / 2 + rest.At[First(BodyBone.UpperArm, 'r')] / 2) - rest.At[hips]);
            var side = Unit(rest.At[First(BodyBone.Thigh, 'l')] - rest.At[First(BodyBone.Thigh, 'r')]);
            Vector3 Straight(Vector3 v) { var a = Vector3.Abs(v); return a.X > 0.9f ? new Vector3(Math.Sign(v.X), 0, 0) : a.Y > 0.9f ? new Vector3(0, Math.Sign(v.Y), 0) : a.Z > 0.9f ? new Vector3(0, 0, Math.Sign(v.Z)) : v; }
            var home = Back(Frame(Straight(up), Straight(side)));
            Vector3 H(int j) => Vector3.Transform(rest.At[j], home);

            // the avatar
            var body = RigBody.Of(female).Skeleton;
            var own = new Pose(body).Set(i => (V(body.Joints[i].T), Q(body.Joints[i].Q), V(body.Joints[i].S)));
            int Of(string joint) => body.IndexOf(HmCore.HashName(joint));
            Vector3 A(string joint) => own.At[Of(joint)];

            // for each joint of the avatar: whose turn it takes, and how the two rest poses differ
            var from = new Dictionary<int, (int A, int B, float Share)>();       // from one joint's turn to another's
            var pose = new Dictionary<int, Quaternion>();
            void Take(string joint, int source, Quaternion differs) { from[Of(joint)] = (source, source, 0); pose[Of(joint)] = differs; }
            Take("pelvis", hips, Quaternion.Identity);
            void Along(int[] line, string[] joints)
            {
                for (int k = 0; k < joints.Length; k++)
                {
                    float at = (k + 1f) / joints.Length * (line.Length - 1); int i = Math.Min(line.Length - 1, (int)at), j = Math.Min(line.Length - 1, i + 1);
                    from[Of(joints[k])] = (line[i], line[j], at - i); pose[Of(joints[k])] = Quaternion.Identity;
                }
            }
            if (spine.Count > 0) Along(new[] { hips }.Concat(spine).ToArray(), new[] { "spine", "spine1", "spine2" });
            var above = new[] { chest }.Concat(neck).ToList();
            if (neck.Count == 0 && head >= 0) above.Add(head);
            if (above.Count > 1) { Along(above.ToArray(), new[] { "neck", "neck1" }); if (neck.Count == 0) { from[Of("neck")] = (chest, head, 0.35f); from[Of("neck1")] = (chest, head, 0.7f); } }
            if (head >= 0) Take("head", head, Quaternion.Identity);
            foreach (char c in "lr")
            {
                string s = c == 'l' ? "left" : "right";
                int collar = First(BodyBone.Shoulder, c), arm = First(BodyBone.UpperArm, c), fore = First(BodyBone.Forearm, c), hand = First(BodyBone.Hand, c), thigh = First(BodyBone.Thigh, c), shin = First(BodyBone.Shin, c), foot = First(BodyBone.Foot, c), toe = First(BodyBone.Toe, c);
                if (collar >= 0) Take(s + "shoulder", collar, Quaternion.Identity);
                var q = Least(A(s + "forearm") - A(s + "arm"), H(fore) - H(arm));
                Take(s + "arm", arm, q);
                Vector3 End(int j) { int child = bones.Joints.FindIndex(x => x.Parent == j); return child >= 0 ? H(child) : H(j) + (H(j) - H(bones.Joints[j].Parent)); }
                Vector3 Next(string a, string b) => Vector3.Transform(A(b) - A(a), q);
                q = Quaternion.Normalize(Least(Next(s + "forearm", s + "hand"), (hand >= 0 ? H(hand) : End(fore)) - H(fore)) * q);
                Take(s + "forearm", fore, q);
                if (hand >= 0)
                {
                    int middle = First(BodyBone.Middle1, c), index = First(BodyBone.Index1, c), pinky = First(BodyBone.Pinky1, c);
                    if (middle < 0) middle = index;
                    if (pinky < 0) pinky = First(BodyBone.Ring1, c);
                    if (middle >= 0)
                        q = index >= 0 && pinky >= 0 && index != pinky ? Quaternion.Normalize(Frame(H(middle) - H(hand), H(index) - H(pinky)) * Back(Frame(A(s + "middle1") - A(s + "hand"), A(s + "index1") - A(s + (First(BodyBone.Pinky1, c) >= 0 ? "pinky1" : "ring1")))))
                            : Quaternion.Normalize(Least(Next(s + "hand", s + "middle1"), H(middle) - H(hand)) * q);
                    Take(s + "hand", hand, q);
                    var palm = q;
                    for (int f = 0; f < 5; f++)
                    {
                        q = palm;
                        for (int k = 0; k < 3; k++)
                        {
                            int joint = First(BodyBone.Thumb1 + 3 * f + k, c), after = k < 2 ? First(BodyBone.Thumb1 + 3 * f + k + 1, c) : -1;
                            if (joint < 0) break;
                            int to = Of(s + FingerNames[f] + (k + 1));
                            var way = own.At[to + 1] - own.At[to];
                            q = Quaternion.Normalize(Least(Vector3.Transform(way, q), (after >= 0 ? H(after) : End(joint)) - H(joint)) * q);
                            Take(s + FingerNames[f] + (k + 1), joint, q);
                        }
                    }
                }
                q = Least(A(s + "leg") - A(s + "upleg"), H(shin) - H(thigh));
                Take(s + "upleg", thigh, q);
                q = Quaternion.Normalize(Least(Next(s + "leg", s + "foot"), (foot >= 0 ? H(foot) : End(shin)) - H(shin)) * q);
                Take(s + "leg", shin, q);
                if (foot >= 0)
                {
                    // flat on the floor in both: only the way it points can differ
                    Vector3 mine = A(s + "toes") - A(s + "foot"), its = (toe >= 0 ? H(toe) : End(foot)) - H(foot); mine.Y = its.Y = 0;
                    q = its.Length() > 0.02f * (H(foot) - H(shin)).Length() ? Least(mine, its) : Quaternion.Identity;
                    Take(s + "foot", foot, q);
                    if (toe >= 0) Take(s + "toes", toe, q);
                }
            }

            // sizes: by the length of the legs
            float Leg(Func<char, float> of) => (of('l') + of('r')) / 2;
            float legs = Leg(c => Vector3.Distance(H(First(BodyBone.Thigh, c)), H(First(BodyBone.Shin, c))) + (First(BodyBone.Foot, c) is int f && f >= 0 ? Vector3.Distance(H(First(BodyBone.Shin, c)), H(f)) : Vector3.Distance(H(First(BodyBone.Thigh, c)), H(First(BodyBone.Shin, c)))));
            float mineLegs = Vector3.Distance(A("leftupleg"), A("leftleg")) + Vector3.Distance(A("leftleg"), A("leftfoot")), size = mineLegs / Math.Max(1e-9f, legs);

            // frame by frame
            const float Fps = 30;
            int frames = Math.Max(2, (int)Math.Round(clip.Duration * Fps) + 1);
            if (frames > 60 * 30 * 10) throw new InvalidDataException("longer than ten minutes");
            var local = new Quaternion[frames][]; var move = new Vector3[frames];
            var now = new Pose(bones); var world = new Quaternion[body.Joints.Count];
            int pelvis = Of("pelvis");
            float low = float.MaxValue;
            var stood = new Pose(body);
            float toes = Math.Min(A("lefttoes").Y, A("righttoes").Y), ankles = Math.Min(A("leftfoot").Y, A("rightfoot").Y);
            for (int n = 0; n < frames; n++)
            {
                double time = clip.Duration * n / (frames - 1.0);
                now.Set(i =>
                {
                    var j = bones.Joints[i];
                    var p = items.TryGetValue(j.Hash, out var item) ? AvatarMotion.PoseOf(item, time) : default;
                    return (p.T ?? V(j.T), p.Q != null ? Quaternion.Normalize(p.Q.Value) : Q(j.Q), p.S ?? V(j.S));
                });
                Quaternion Turned(int j) => Quaternion.Normalize(home * now.Turn[j] * Back(rest.Turn[j]) * Back(home));
                var l = local[n] = new Quaternion[world.Length];
                for (int i = 0; i < world.Length; i++)
                {
                    int p = body.Joints[i].Parent;
                    var before = p >= 0 ? world[p] : Quaternion.Identity;
                    l[i] = Q(body.Joints[i].Q);
                    if (from.TryGetValue(i, out var s))
                    {
                        var d = s.Share > 0 ? Quaternion.Slerp(Turned(s.A), Turned(s.B), s.Share) : Turned(s.A);
                        l[i] = Quaternion.Normalize(Back(before) * (d * pose[i] * own.Turn[i]));
                    }
                    world[i] = Quaternion.Normalize(before * l[i]);
                }
                foreach (var (joint, limb, twist) in Helpers)
                {
                    int i = body.IndexOf(joint), k = Of(limb);
                    if (i < 0) continue;
                    var turn = l[k] * Back(Q(body.Joints[k].Q));
                    var about = Unit(Vector3.Transform(V(body.Joints[k + 1].T), Q(body.Joints[k].Q)));
                    var t = Twist(turn, about);
                    l[i] = Quaternion.Normalize(turn * Back(t) * Part(t, twist) * Q(body.Joints[i].Q));
                }
                foreach (var (joint, limb) in Forearms)
                {
                    int i = body.IndexOf(joint), k = Of(limb);
                    if (i >= 0) l[i] = Quaternion.Normalize(Part(Twist(l[k] * Back(Q(body.Joints[k].Q)), Unit(V(body.Joints[k].T))), 0.5f) * Q(body.Joints[i].Q));
                }
                move[n] = Vector3.Transform(now.At[hips] - rest.At[hips], home) * size;
                stood.Set(i => (i == pelvis ? V(body.Joints[i].T) + move[n] : V(body.Joints[i].T), l[i], Vector3.One));
                foreach (string s in new[] { "left", "right" }) low = Math.Min(low, Math.Min(stood.At[Of(s + "toes")].Y - toes, stood.At[Of(s + "foot")].Y - ankles));
            }
            // it stays in place: a steady way forward is what the game does itself
            var way0 = move[frames - 1] - move[0]; way0.Y = 0;
            bool goes = way0.Length() > 0.35f;
            speed = goes ? way0.Length() / clip.Duration : 0;
            var mean = Vector3.Zero;
            for (int n = 0; n < frames; n++) { if (goes) move[n] -= way0 * (n / (frames - 1f)); mean += move[n] / frames; }
            for (int n = 0; n < frames; n++) { move[n].X -= mean.X; move[n].Z -= mean.Z; if (Math.Abs(low) < 0.35f) move[n].Y -= low; }

            // as curves
            var made = new HmAnimClip { Duration = clip.Duration };
            double step = clip.Duration / (frames - 1.0);
            AniChannel Curve(uint name, Func<int, double[]> value, double still)
            {
                var v = Enumerable.Range(0, frames).Select(value).ToArray();
                if (name == HmAnimation.HRotate) for (int n = 1; n < frames; n++) if (v[n].Zip(v[n - 1], (a, b) => a * b).Sum() < 0) for (int k = 0; k < 4; k++) v[n][k] = -v[n][k];
                if (v.All(x => Enumerable.Range(0, 4).All(k => Math.Abs(x[k] - v[0][k]) < still))) return new AniChannel { Name = name, Constant = v[0] };
                var c = new AniChannel { Name = name };
                for (int n = 0; n < frames; n++)
                {
                    int a = Math.Max(0, n - 1), b = Math.Min(frames - 1, n + 1);
                    c.Keys.Add(new AniKey { T = n * step, V = v[n], G = Enumerable.Range(0, 4).Select(k => (v[b][k] - v[a][k]) / ((b - a) * step)).ToArray() });
                }
                return c;
            }
            for (int i = 0; i < body.Joints.Count; i++)
            {
                int at = i; var j = body.Joints[i];
                var item = new AniItem { Hash = j.Hash };
                item.Channels.Add(at == pelvis ? Curve(HmAnimation.HTranslate, n => new double[] { j.T[0] + move[n].X, j.T[1] + move[n].Y, j.T[2] + move[n].Z, 0 }, 1e-4) : new AniChannel { Name = HmAnimation.HTranslate, Constant = new double[] { j.T[0], j.T[1], j.T[2], 0 } });
                item.Channels.Add(Curve(HmAnimation.HRotate, n => { var q = local[n][at]; return new double[] { q.X, q.Y, q.Z, q.W }; }, 1e-4));
                made.Items.Add(item);
            }
            AniKeyReducer.Reduce(made, 2);
            return made;
        }
    }
}
