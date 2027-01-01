#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Nautilus2027.Formats.Home;

namespace Nautilus2027.Formats
{
    /// <summary>The points a model is rigged by. All but the ones in the middle come twice: left (x above 0, the avatar's own left) and right.</summary>
    public enum RigPoint { Hips, Chest, Neck, Head, Top, Shoulder, Elbow, Wrist, Fingers, Hip, Knee, Ankle, Toe, Nose, LipTop, Lips, LipLow, Chin, EyeIn, EyeOut, LidTop, LidLow, Brow, Mouth }

    /// <summary>Where the face's movements come from.</summary>
    public enum RigFace { FileThenAvatar, File, Avatar, None }

    public enum RigKeep { Own, Avatar, None }

    /// <summary>What becomes of an imported model's bones: it keeps its own skeleton (an SKN is written too), it has been put on the avatar's (Doc is the result), or it gets none.</summary>
    public sealed class RigJob
    {
        public RigKeep Keep;
        public SourceDoc Doc;
        public List<string> Notes = new List<string>();
        /// <summary>For Keep.Avatar: the same for further away, levels 2 and 3.</summary>
        public List<SourceDoc> Further = new List<SourceDoc>();
        /// <summary>For Keep.Own: files next to the model with animations for its bones, to be converted too.</summary>
        public List<string> Beside = new List<string>();
        /// <summary>For Keep.Own and Keep.None: a Scale % for this model alone, instead of the tab's.</summary>
        public double? Percent;
        /// <summary>The full body suit that was made of it instead of an MDL, or null.</summary>
        public string Suit;
    }

    /// <summary>
    /// Puts a model from anywhere on the avatar's body skeleton: finds its hips, elbows, eyes and so on (from its bones, its face shapes or its form), bends it from the pose it was
    /// made in into the avatar's, gives every vertex its joints, and copies the avatar's face movements onto its face. The points can be moved by hand in between (Shared\RigWindow.cs).
    /// </summary>
    internal sealed partial class RigFit
    {
        public sealed class Part
        {
            public SourcePart Source;
            public Vector3[] P, N;                  // as it stands now (turned the right way round), in its own units
            public int[] Tris;
            public bool Used = true;                // goes into the result
            public bool Moves;                      // moves with the face
            public Quaternion Turned = Quaternion.Identity;      // since the file
            internal readonly Dictionary<int, int[]> Lighter = new Dictionary<int, int[]>();      // its triangles when there may only be this many; shared by the copies
            internal List<(int[] Vertices, int Id)> Loose;
            internal (int[] Same, List<int>[] Next)? Near;
            internal Part Copy() => (Part)MemberwiseClone();
            public int Vertices => P.Length;
            public string Name => Source.Name ?? "part";
        }

        public sealed class Bone { public string Name; public BodyBone Is; public char Side; public int Parent; public Vector3 P; }

        public readonly SourceDoc Doc;
        public List<Part> Parts { get; private set; } = new List<Part>();
        public readonly List<Bone> Bones = new List<Bone>();
        public Dictionary<(RigPoint, bool Right), Vector3> Points { get; private set; } = new Dictionary<(RigPoint, bool), Vector3>();
        public bool Female;
        public bool OwnWeights;                     // the file's weights, where its bones are known
        public bool Fingers;                        // fingers move one by one
        public RigFace Face = RigFace.FileThenAvatar;
        public readonly bool HasBones;              // enough known ones to go by
        public readonly bool HasFingers;
        public readonly int FaceShapes;             // how many of Home's movements the file has shapes for
        public readonly string Maker;
        internal readonly Dictionary<int, AvatarTexture> Pictures = new Dictionary<int, AvatarTexture>();
        private readonly bool _flipped;

        public static bool Paired(RigPoint p) => p >= RigPoint.Shoulder && p <= RigPoint.Toe || p >= RigPoint.EyeIn;
        public static bool OnFace(RigPoint p) => p >= RigPoint.Nose;

        /// <summary>What a file has that somebody should decide about, or null: bones that aren't the avatar's, face shapes, or the form of a person.</summary>
        public static (int Bones, string Maker, bool Person, int Shapes, int Face, bool Female)? Ask(SourceDoc doc)
        {
            if (doc.SkeletonKey is uint key && HmFaceShapes.IsAvatarSkeleton(key)) return null;
            var parts = doc.Collect("full").Where(p => p.Tris.Count > 0).ToList();
            if (parts.Count == 0 || parts.Any(p => p.HomeJson != null) || doc.HomeJson != null) return null;      // came from an MDL and goes back to the same
            int bones = doc.Skeleton != null && parts.Any(p => p.Skin != null) ? doc.Skeleton.Joints.Count : 0;
            var names = doc.Skeleton?.Joints.Select(j => j.Label ?? j.Name).ToList() ?? new List<string>();
            var kinds = names.Select(n => BoneNames.Of(n)).ToList();
            bool body = "lr".All(c => kinds.Any(k => k == (BodyBone.Forearm, c)) && kinds.Any(k => k == (BodyBone.Shin, c)));
            var shapes = parts.Where(p => p.Shapes != null).SelectMany(p => p.Shapes.Select(s => s.Name)).Distinct().ToList();
            int face = FaceNames.Count(shapes);
            var (lo, hi) = (new Vector3(float.MaxValue), new Vector3(float.MinValue));
            foreach (var v in parts.SelectMany(p => p.P)) { lo = Vector3.Min(lo, V(v)); hi = Vector3.Max(hi, V(v)); }
            var size = hi - lo;
            string words = string.Join(" ", parts.Select(p => p.Name).Concat(doc.Materials.Select(m => m.Name))).ToLowerInvariant();
            int hints = new[] { "head|face", "body|torso|chest", "arm|sleeve", "leg|pants|trouser|jeans", "hand|glove", "foot|feet|shoe|boot", "hair", "eye", "teeth|tongue|mouth", "shirt|jacket|dress|suit", "skin", "character|avatar|male|girl|woman" }.Count(w => Regex.IsMatch(words, "(?<![a-z])(" + w + ")"));
            // an animal's legs have the names of arms and legs too, but it is much longer than it is wide, or lies along X
            if (body && (size.X < 0.6f * Math.Min(size.Y, size.Z) || size.X > 1.6f * Math.Max(size.Y, size.Z))) body = false;
            bool person = body || hints >= 2 && Math.Max(size.Y, size.Z) > 0.75f * size.X && (size.Y > 1.6f * size.Z || size.Z > 1.6f * size.Y);
            if (bones < 2 && face < 3 && !person) return null;
            return (bones, BoneNames.Maker(names), person || face >= 3, shapes.Count, face, Regex.IsMatch(words, "(?<![a-z])(female|woman|girl)"));
        }

        // ------------------------------------------------------------------ reading

        public RigFit(SourceDoc doc)
        {
            Doc = doc;
            foreach (var s in doc.Collect("full").Where(p => p.Tris.Count > 0 && p.P.Count > 0))
                Parts.Add(new Part { Source = s, P = s.P.Select(V).ToArray(), Tris = Real(s) });
            // files often don't say that the picture has holes
            foreach (var m in doc.Materials.Where(m => m.AlphaMode == "OPAQUE" && Regex.IsMatch(m.Name ?? "", "hair|lash|brow|beard|fringe|bangs", RegexOptions.IgnoreCase) && m.Textures.TryGetValue("colourMap", out int c) && c >= 0 && c < doc.Images.Count))
            {
                var img = doc.Images[m.Textures["colourMap"]].Rgba;
                if (img == null) continue;
                int clear = 0, all = img.Data.Length / 4;
                for (int k = 3; k < img.Data.Length; k += 4) if (img.Data[k] < 32) clear++;
                if (clear > 0.05 * all) m.AlphaMode = "MASK";
            }
            foreach (var p in Parts) p.N = p.Source.N != null && p.Source.N.Count == p.P.Length ? p.Source.N.Select(V).ToArray() : Normals(p.P, p.Tris);
            if (Parts.Count == 0) throw new System.IO.InvalidDataException("The model has no triangles to convert.");
            FaceShapes = FaceNames.Count(Parts.Where(p => p.Source.Shapes != null).SelectMany(p => p.Source.Shapes.Select(s => s.Name)));
            if (doc.Skeleton != null)
            {
                var at = HmSkeleton.BindWorld(doc.Skeleton).Select(m => new Vector3((float)m[12], (float)m[13], (float)m[14])).ToArray();
                var names = doc.Skeleton.Joints.Select(j => j.Label ?? j.Name).ToList();
                var kinds = BoneNames.Of(names, doc.Skeleton.Joints.Select(j => (int)j.Parent).ToList());
                // the same units as the mesh?
                var (lo, hi) = Box();
                Vector3 blo = at.Aggregate(Vector3.Min), bhi = at.Aggregate(Vector3.Max);
                float r = (bhi - blo).Length() > 0 ? (hi - lo).Length() / (bhi - blo).Length() : 1, by = r > 5 || r < 0.2f ? (float)Math.Pow(10, Math.Round(Math.Log10(r))) : 1;
                for (int i = 0; i < at.Length; i++) Bones.Add(new Bone { Name = names[i], Is = kinds[i].Bone, Side = kinds[i].Side, Parent = doc.Skeleton.Joints[i].Parent, P = at[i] * by });
                OntoMesh();
                Maker = BoneNames.Maker(names);
                HasBones = Get(BodyBone.Hips, ' ') != null && "lr".All(c => new[] { BodyBone.UpperArm, BodyBone.Forearm, BodyBone.Hand, BodyBone.Thigh, BodyBone.Shin, BodyBone.Foot }.All(b => Get(b, c) != null));
                HasFingers = HasBones && "lr".All(c => Get(BodyBone.Index1, c) != null && Get(BodyBone.Index2, c) != null && Get(BodyBone.Thumb1, c) != null);
                if (HasBones)
                {
                    // its left on our left? If not, it looks the other way (or its names are the other way round: then both turn out right as well)
                    Upright();
                    if (Get(BodyBone.Thigh, 'l').P.X < Get(BodyBone.Thigh, 'r').P.X)
                    {
                        if (Ahead() < 0) Turn(Quaternion.CreateFromAxisAngle(Vector3.UnitY, (float)Math.PI));
                        else { foreach (var b in Bones) b.Side = b.Side == 'l' ? 'r' : b.Side == 'r' ? 'l' : b.Side; _flipped = true; }
                    }
                    OwnWeights = Parts.Any(p => p.Source.Skin != null);
                    Fingers = HasFingers && OwnWeights;
                }
            }
            if (!HasBones) { Upright(); if (Ahead() < 0) Turn(Quaternion.CreateFromAxisAngle(Vector3.UnitY, (float)Math.PI)); }
            Female = LooksFemale();
            Guess();
        }

        /// <summary>Some files turn the model by something above its skeleton. The bones should lie where the skin is that they hold.</summary>
        private void OntoMesh()
        {
            var sum = new Vector3[Bones.Count]; var much = new float[Bones.Count];
            foreach (var p in Parts.Where(p => p.Source.Skin != null))
                for (int v = 0; v < p.P.Length && v < p.Source.Skin.J.Count; v++)
                    for (int k = 0; k < 4; k++) { int j = p.Source.Skin.J[v][k]; float w = (float)p.Source.Skin.W[v][k]; if (w > 0.3f && j >= 0 && j < sum.Length) { sum[j] += p.P[v] * w; much[j] += w; } }
            var on = Enumerable.Range(0, sum.Length).Where(j => much[j] > 0).ToArray();
            if (on.Length < 6) return;
            var skin = on.Select(j => sum[j] / much[j]).ToArray(); var bone = on.Select(j => Bones[j].P).ToArray();
            Vector3 ms = skin.Aggregate((a, b) => a + b) / on.Length, mb = bone.Aggregate((a, b) => a + b) / on.Length;
            float Off(Quaternion q) => Enumerable.Range(0, on.Length).Sum(i => Vector3.DistanceSquared(Vector3.Transform(bone[i] - mb, q), skin[i] - ms));
            var turns = new List<Quaternion>();
            const float R = (float)Math.PI / 2;
            for (int x = 0; x < 4; x++) for (int y = 0; y < 4; y++) for (int z = 0; z < 4; z++) turns.Add(Quaternion.CreateFromAxisAngle(Vector3.UnitZ, z * R) * Quaternion.CreateFromAxisAngle(Vector3.UnitY, y * R) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, x * R));
            var best = turns.OrderBy(Off).First();
            float size = (float)Math.Sqrt(skin.Sum(v => (v - ms).LengthSquared()));
            bool turn = Off(best) < 0.4f * Off(Quaternion.Identity);
            if (!turn) best = Quaternion.Identity;
            bool shift = (ms - (turn ? Vector3.Transform(mb, best) : mb)).Length() > 0.35f * size / (float)Math.Sqrt(on.Length);
            if (!turn && !shift) return;
            foreach (var b in Bones) b.P = shift ? Vector3.Transform(b.P - mb, best) + ms : Vector3.Transform(b.P, best);
        }

        /// <summary>The triangles that have a surface: strips are strung together with ones that haven't.</summary>
        private static int[] Real(SourcePart s)
        {
            bool At(int a, int b) { var (p, q) = (s.P[a], s.P[b]); return a == b || p.X == q.X && p.Y == q.Y && p.Z == q.Z; }
            return s.Tris.Where(t => !At(t[0], t[1]) && !At(t[1], t[2]) && !At(t[0], t[2])).SelectMany(t => t.Take(3)).ToArray();
        }

        private static Vector3 V(V3 v) => new Vector3((float)v.X, (float)v.Y, (float)v.Z);
        private static V3 D(Vector3 v) => new V3(v.X, v.Y, v.Z);
        private static Vector3 Unit(Vector3 v) { float l = v.Length(); return l > 1e-12f ? v / l : Vector3.UnitY; }
        private Bone Get(BodyBone b, char side) => Bones.FirstOrDefault(x => x.Is == b && x.Side == side);

        public (Vector3 Low, Vector3 High) Box()
        {
            Vector3 lo = new Vector3(float.MaxValue), hi = new Vector3(float.MinValue);
            foreach (var p in Parts.Where(p => p.Used)) foreach (var v in p.P) { lo = Vector3.Min(lo, v); hi = Vector3.Max(hi, v); }
            return (lo, hi);
        }

        /// <summary>For each vertex the first one in the same place (as good as: skinning leaves the last digits different).</summary>
        private static int[] Same(Vector3[] p)
        {
            if (p.Length == 0) return Array.Empty<int>();
            Vector3 lo = p.Aggregate(Vector3.Min), hi = p.Aggregate(Vector3.Max);
            float by = 60000 / Math.Max(1e-12f, (hi - lo).Length());
            var first = new Dictionary<(int, int, int), int>();
            return p.Select((v, i) => { var k = ((int)Math.Round((v.X - lo.X) * by), (int)Math.Round((v.Y - lo.Y) * by), (int)Math.Round((v.Z - lo.Z) * by)); return first.TryGetValue(k, out int f) ? f : first[k] = i; }).ToArray();
        }

        private static Vector3[] Normals(Vector3[] p, int[] tris)
        {
            var at = Same(p);
            var n = new Vector3[p.Length];
            for (int i = 0; i < tris.Length; i += 3)
            {
                var c = Vector3.Cross(p[tris[i + 1]] - p[tris[i]], p[tris[i + 2]] - p[tris[i]]);
                n[at[tris[i]]] += c; n[at[tris[i + 1]]] += c; n[at[tris[i + 2]]] += c;
            }
            return at.Select(k => Unit(n[k])).ToArray();
        }

        // ------------------------------------------------------------------ the right way up and round

        /// <summary>Turns everything about the model's middle. The points are found again.</summary>
        public void Turn(Quaternion q)
        {
            foreach (var p in Parts) { for (int i = 0; i < p.P.Length; i++) { p.P[i] = Vector3.Transform(p.P[i], q); p.N[i] = Vector3.TransformNormal(p.N[i], Matrix4x4.CreateFromQuaternion(q)); } p.Turned = Quaternion.Normalize(q * p.Turned); }
            foreach (var b in Bones) b.P = Vector3.Transform(b.P, q);
            _voxels = null;
        }

        private void Upright()
        {
            var x90 = Quaternion.CreateFromAxisAngle(Vector3.UnitX, -(float)Math.PI / 2);
            if (HasBones)
            {
                var up = (Get(BodyBone.Head, ' ') ?? Get(BodyBone.Neck, ' ') ?? Get(BodyBone.Spine, ' '))?.P - Get(BodyBone.Hips, ' ').P;
                if (up is { } u && Math.Abs(u.Z) > 2 * Math.Abs(u.Y)) Turn(u.Z > 0 ? x90 : Quaternion.Inverse(x90));
                return;
            }
            // lying down, as a file from a program where z is up
            var (lo, hi) = Box();
            var s = hi - lo;
            if (s.Z > 1.6f * s.Y && s.Z > 0.8f * s.X) Turn(x90);
        }

        /// <summary>Above 0 when the feet point to where we look from.</summary>
        private float Ahead()
        {
            if (HasBones)
            {
                float a = 0;
                foreach (char c in "lr") if (Get(BodyBone.Toe, c) is { } t) a += t.P.Z - Get(BodyBone.Foot, c).P.Z;
                if (Math.Abs(a) > 1e-6f) return a;
            }
            var (lo, hi) = Box();
            float h = hi.Y - lo.Y, legs = 0, feet = 0; int nl = 0, nf = 0;
            foreach (var p in Parts.Where(p => p.Used))
                foreach (var v in p.P)
                {
                    float y = (v.Y - lo.Y) / h;
                    if (y < 0.035f) { feet += v.Z; nf++; } else if (y > 0.09f && y < 0.2f) { legs += v.Z; nl++; }
                }
            return nf == 0 || nl == 0 ? 1 : feet / nf - legs / nl > -0.012f * h ? 1 : -1;
        }

        private bool LooksFemale()
        {
            if (Bones.Any(b => Regex.IsMatch(b.Name, "bust|breast|boob", RegexOptions.IgnoreCase))) return true;
            string names = string.Join(" ", Parts.Select(p => p.Name)) + " " + string.Join(" ", Doc.Materials.Select(m => m.Name).Where(n => !EyeName.IsMatch(n)));
            if (Regex.IsMatch(names, "(?<!fe)male|(?<!wo)man(?![a-z])|\\bboy", RegexOptions.IgnoreCase)) return false;
            return Regex.IsMatch(names, "female|woman|girl|lady|bikini|(?<![a-z])(dress|skirt|bra)(?![a-z])", RegexOptions.IgnoreCase);
        }

        // ------------------------------------------------------------------ finding the points

        private RigVoxels _voxels;
        private RigVoxels Voxels => _voxels ??= new RigVoxels(Parts.Where(p => p.Used).Select(p => (p.P, p.Tris)), 120);
        private Vector3 this[RigPoint p, bool right = false] { get => Points[(p, right)]; set => Points[(p, right)] = value; }

        /// <summary>Works out all points again.</summary>
        public void Guess()
        {
            Points.Clear();
            if (HasBones) FromBones(); else FromForm();
            PickFaceParts();
            GuessFace();
            if (HasBones) return;
            // now the chin is known, the neck is too
            float nose = this[RigPoint.Nose].Y, chin = this[RigPoint.Chin].Y;
            var (n, t) = (this[RigPoint.Neck], this[RigPoint.Head]);
            float tall = this[RigPoint.Top].Y - Math.Min(this[RigPoint.Toe].Y, this[RigPoint.Toe, true].Y), wanted = Math.Max(chin - Math.Min(0.9f * (nose - chin), 0.035f * tall), (this[RigPoint.Shoulder].Y + this[RigPoint.Shoulder, true].Y) / 2);
            this[RigPoint.Neck] = new Vector3(n.X, wanted, n.Z);
            this[RigPoint.Head] = new Vector3(t.X, Math.Max(chin + 0.5f * (nose - chin), wanted + 0.02f * tall), t.Z);
            this[RigPoint.Chest] = new Vector3(n.X, Between(RigPoint.Hips, RigPoint.Neck, 0.574f).Y, this[RigPoint.Chest].Z);
        }

        private Vector3 Between(RigPoint a, RigPoint b, float t) => Vector3.Lerp(this[a], this[b], t);

        private void FromBones()
        {
            var (lo, hi) = Box();
            foreach (bool r in new[] { false, true })
            {
                char c = r ? 'r' : 'l';
                this[RigPoint.Shoulder, r] = Get(BodyBone.UpperArm, c).P; this[RigPoint.Elbow, r] = Get(BodyBone.Forearm, c).P; this[RigPoint.Wrist, r] = Get(BodyBone.Hand, c).P;
                this[RigPoint.Hip, r] = Get(BodyBone.Thigh, c).P; this[RigPoint.Knee, r] = Get(BodyBone.Shin, c).P; this[RigPoint.Ankle, r] = Get(BodyBone.Foot, c).P;
                // the end of the hand: as far as anything on it goes
                var on = Weighted(b => Holds(b, x => x.Side == c && (x.Is == BodyBone.Hand || x.Is >= BodyBone.Thumb1)), 0.6f).ToList();
                var wrist = this[RigPoint.Wrist, r];
                var way = Unit((Get(BodyBone.Middle1, c) ?? Get(BodyBone.Index1, c))?.P - wrist ?? wrist - this[RigPoint.Elbow, r]);
                float arm = Vector3.Distance(wrist, this[RigPoint.Shoulder, r]), reach = on.Count > 0 ? on.Max(v => Vector3.Dot(v - wrist, way)) : 0;
                if (reach < 0.1f * arm || reach > 0.8f * arm) reach = 0.355f * arm;
                this[RigPoint.Fingers, r] = Get(BodyBone.Middle3, c) is { } last && Vector3.Dot(last.P - wrist, way) < reach ? wrist + Unit(last.P - wrist) * reach : wrist + way * reach;
                var foot = Weighted(b => Holds(b, x => x.Side == c && (x.Is == BodyBone.Foot || x.Is == BodyBone.Toe)), 0.6f).ToList();
                var ankle = this[RigPoint.Ankle, r];
                float floor = foot.Count > 0 ? foot.Min(v => v.Y) : lo.Y, front = foot.Count > 0 ? foot.Max(v => v.Z) : ankle.Z + 0.1f * (hi.Y - lo.Y);
                var toe = Get(BodyBone.Toe, c)?.P ?? new Vector3(ankle.X, floor, ankle.Z + 0.64f * (front - ankle.Z));
                this[RigPoint.Toe, r] = new Vector3(toe.X, floor, toe.Z);
            }
            this[RigPoint.Hips] = (this[RigPoint.Hip] + this[RigPoint.Hip, true]) / 2;
            var head = Get(BodyBone.Head, ' ');
            var shoulders = (this[RigPoint.Shoulder] + this[RigPoint.Shoulder, true]) / 2;
            var necks = Bones.Where(b => b.Is == BodyBone.Neck).OrderBy(b => b.P.Y).ToList();
            this[RigPoint.Neck] = necks.Count > 0 ? necks[0].P : head != null ? Vector3.Lerp(shoulders, head.P, 0.4f) : shoulders + new Vector3(0, 0.04f * (hi.Y - lo.Y), 0);
            float skull = Weighted(b => Holds(b, x => x.Is == BodyBone.Head), 0.6f).Select(v => v.Y).DefaultIfEmpty(hi.Y).Max();
            this[RigPoint.Head] = head?.P ?? Vector3.Lerp(this[RigPoint.Neck], new Vector3(this[RigPoint.Neck].X, skull, this[RigPoint.Neck].Z), 0.34f);
            this[RigPoint.Top] = new Vector3(this[RigPoint.Head].X, Math.Max(skull, this[RigPoint.Head].Y + 1e-4f * (hi.Y - lo.Y)), this[RigPoint.Head].Z);
            // along its own spine
            var chain = new List<Vector3> { this[RigPoint.Hips] };
            chain.AddRange(Bones.Where(b => b.Is == BodyBone.Spine && b.P.Y > this[RigPoint.Hips].Y && b.P.Y < this[RigPoint.Neck].Y).OrderBy(b => b.P.Y).Select(b => b.P));
            chain.Add(this[RigPoint.Neck]);
            float y = this[RigPoint.Hips].Y + 0.574f * (this[RigPoint.Neck].Y - this[RigPoint.Hips].Y);
            int k = Enumerable.Range(1, chain.Count - 1).First(i => chain[i].Y >= y || i == chain.Count - 1);
            this[RigPoint.Chest] = Vector3.Lerp(chain[k - 1], chain[k], Math.Max(0, Math.Min(1, (y - chain[k - 1].Y) / Math.Max(1e-9f, chain[k].Y - chain[k - 1].Y))));
        }

        /// <summary>Is the bone, or the nearest known one above it, one of these?</summary>
        private bool Holds(int bone, Func<Bone, bool> what) { for (int i = bone, n = 0; i >= 0 && n < 512; i = Bones[i].Parent, n++) if (Bones[i].Is != BodyBone.None) return what(Bones[i]); return false; }

        private IEnumerable<Vector3> Weighted(Func<int, bool> bone, float least)
        {
            var on = Enumerable.Range(0, Bones.Count).Select(bone).ToArray();
            foreach (var p in Parts.Where(p => p.Used && p.Source.Skin != null))
                for (int v = 0; v < p.P.Length && v < p.Source.Skin.J.Count; v++)
                {
                    double w = 0;
                    for (int k = 0; k < 4; k++) if (p.Source.Skin.J[v][k] < on.Length && on[p.Source.Skin.J[v][k]]) w += p.Source.Skin.W[v][k];
                    if (w >= least) yield return p.P[v];
                }
        }

        /// <summary>From the outline alone: the ends of arms and legs are what is furthest away from the belly by the way through the body.</summary>
        private void FromForm()
        {
            var x = Voxels;
            var (lo, hi) = Box();
            float h = hi.Y - lo.Y, c = x.Cell;
            var solid = Enumerable.Range(0, x.Solid.Length).Where(i => x.Solid[i]).Select(i => (I: i, P: x.Middle(i))).ToList();
            float Mean(IEnumerable<float> v, float or) { var l = v.ToList(); return l.Count == 0 ? or : l.Average(); }
            // the line of symmetry: the middle of the torso
            var trunk = solid.Where(s => s.P.Y > lo.Y + 0.42f * h && s.P.Y < lo.Y + 0.62f * h).ToList();
            float cx = (lo.X + hi.X) / 2, tx = trunk.Count > 0 ? trunk.Select(s => s.P.X).OrderBy(v => v).ElementAt(trunk.Count / 2) : cx;
            if (Math.Abs(tx - cx) > 0.04f * h) cx = tx;
            float Depth(float y, float x0, float wide) => Mean(solid.Where(s => Math.Abs(s.P.Y - y) < 1.2f * c && Math.Abs(s.P.X - x0) < wide).Select(s => s.P.Z), (lo.Z + hi.Z) / 2);
            // the arms
            var belly = new Vector3(cx, lo.Y + 0.6f * h, Depth(lo.Y + 0.6f * h, cx, 0.1f * h));
            var far = x.From(new[] { solid.OrderBy(s => Vector3.DistanceSquared(s.P, belly)).First().I });
            var arms = new Dictionary<bool, List<Vector3>>();
            foreach (bool r in new[] { false, true })
            {
                float s = r ? -1 : 1;
                var tip = solid.Where(q => far[q.I] < float.MaxValue && (q.P.X - cx) * s > 0.1f * h && q.P.Y > lo.Y + 0.25f * h && q.P.Y < lo.Y + 0.97f * h).OrderByDescending(q => far[q.I] + 1.5f * Math.Abs(q.P.X - cx) - 1.5f * Math.Max(0, Math.Abs(q.P.Z - belly.Z) - 0.08f * h)).FirstOrDefault();
                if (tip.P == default) continue;
                // inwards from the finger tips, slice by slice, until the arm meets the body
                float full = far[tip.I], step = c;
                var line = new List<Vector3> { tip.P };
                for (float d = step; d < 0.95f * h && d < full; d += step)
                {
                    var last = line[line.Count - 1];
                    var slice = solid.Where(q => Math.Abs(far[q.I] - (full - d)) < 0.75f * step && Vector3.Distance(q.P, last) < 0.09f * h).ToList();
                    if (slice.Count == 0) break;
                    line.Add(slice.Aggregate(Vector3.Zero, (a, q) => a + q.P) / slice.Count);
                    if ((line[line.Count - 1].X - cx) * s < 0.13f * h) break;
                }
                // the joint: a little under the top of the shoulder
                float sx = cx + s * 0.094f * h, sTop = solid.Where(q => Math.Abs(q.P.X - sx) < 0.8f * c && q.P.Y < lo.Y + 0.9f * h).Select(q => q.P.Y).DefaultIfEmpty(lo.Y + 0.845f * h).Max();
                // on along the arm, but not out of the body
                Vector3 end = line[line.Count - 1], before = line[Math.Max(0, line.Count - 9)];
                float rise = (end.Y - before.Y) / Math.Max(1e-6f, Math.Abs(before.X - end.X));
                float sy0 = Math.Min(sTop - 0.028f * h, end.Y + Math.Max(-0.3f, Math.Min(1.5f, rise)) * Math.Abs(end.X - sx) + 0.005f * h);
                line.Add(new Vector3(sx, sy0, Depth(sy0, sx, 0.02f * h)));
                arms[r] = line;
            }
            float Along(List<Vector3> l) => Enumerable.Range(1, l.Count - 1).Sum(i => Vector3.Distance(l[i], l[i - 1]));
            Vector3 Walk(List<Vector3> l, float d) { for (int i = 1; i < l.Count; i++) { float s = Vector3.Distance(l[i], l[i - 1]); if (d <= s) return Vector3.Lerp(l[i - 1], l[i], s > 0 ? d / s : 0); d -= s; } return l[l.Count - 1]; }
            bool good = arms.Count == 2 && arms.Values.All(l => l.Count > 8 && Math.Abs(l[0].Z - l[l.Count - 1].Z) < 0.2f * h && Along(l) > 0.24f * h && Along(l) < 0.75f * h) && Math.Abs(Along(arms[false]) - Along(arms[true])) < 0.1f * h;
            foreach (bool r in new[] { false, true })
            {
                float s = r ? -1 : 1;
                if (good)
                {
                    // the slices smoothed, then the avatar's own share for each bone
                    var l = arms[r];
                    var soft = l.Select((p, i) => { int a = Math.Max(0, i - 2), b = Math.Min(l.Count - 1, i + 2); Vector3 m = default; for (int k = a; k <= b; k++) m += l[k]; return m / (b - a + 1); }).ToList();
                    soft[0] = l[0]; soft[soft.Count - 1] = l[l.Count - 1];
                    float all = Along(soft);
                    this[RigPoint.Fingers, r] = l[0]; this[RigPoint.Wrist, r] = Walk(soft, 0.262f * all); this[RigPoint.Elbow, r] = Walk(soft, 0.581f * all); this[RigPoint.Shoulder, r] = Walk(soft, all);
                }
                else
                {
                    var shoulder = new Vector3(cx + s * 0.1f * h, lo.Y + 0.815f * h, Depth(lo.Y + 0.8f * h, cx, 0.1f * h));
                    var way = Unit(new Vector3(s * 0.62f, -0.78f, 0));
                    this[RigPoint.Shoulder, r] = shoulder; this[RigPoint.Elbow, r] = shoulder + way * 0.17f * h; this[RigPoint.Wrist, r] = shoulder + way * 0.302f * h; this[RigPoint.Fingers, r] = shoulder + way * 0.41f * h;
                }
            }
            // where the legs part: from there up the middle is nearly as deep as the legs are, however close these are together
            int[] Deep(float y) { var o = new int[x.Nx]; for (int k = 0; k < x.Nz; k++) for (int i = 0; i < x.Nx; i++) if (x.Solid[x.At(new Vector3(x.Low.X + (i + 0.5f) * c, y, x.Low.Z + (k + 0.5f) * c))]) o[i]++; return o; }
            int Column(float at) => Math.Max(0, Math.Min(x.Nx - 1, (int)((at - x.Low.X) / c)));
            float fork = 0;
            for (float y = lo.Y + 0.6f * h; y > lo.Y + 0.1f * h; y -= c)
            {
                var deep = Deep(y);
                int mid = Math.Min(deep[Column(cx - 0.5f * c)], deep[Column(cx + 0.5f * c)]), leg = Enumerable.Range(Column(cx + 0.02f * h), Math.Max(1, (int)(0.08f * h / c))).Concat(Enumerable.Range(Column(cx - 0.1f * h), Math.Max(1, (int)(0.08f * h / c)))).Max(i => deep[Math.Min(i, x.Nx - 1)]);
                if (mid < 0.62f * leg) break;
                fork = y;
            }
            // big heads don't count: the hips are at two thirds of the way up to the shoulders
            float up = (this[RigPoint.Shoulder].Y + this[RigPoint.Shoulder, true].Y) / 2 - lo.Y, usual = lo.Y + 0.655f * up;
            bool legs = fork > lo.Y + 0.42f * up && fork < lo.Y + 0.71f * up;
            float hipY = legs ? (fork + 0.06f * up + usual) / 2 : usual;
            float ankleY = lo.Y + 0.052f * h;
            foreach (bool r in new[] { false, true })
            {
                float s = r ? -1 : 1;
                Vector3 Leg(float y, float or)
                {
                    var at = solid.Where(q => Math.Abs(q.P.Y - y) < 1.2f * c && (q.P.X - cx) * s > 0.5f * c && Math.Abs(q.P.X - cx) < 0.22f * h).ToList();
                    return at.Count == 0 ? new Vector3(cx + s * or, y, Depth(y, cx, 0.2f * h)) : new Vector3(at.Average(q => q.P.X), y, at.Average(q => q.P.Z));
                }
                var top = Leg(hipY - 0.13f * h, 0.05f * h);
                this[RigPoint.Hip, r] = new Vector3(cx + (top.X - cx) * 0.95f, hipY, Leg(hipY, 0.05f * h).Z);
                this[RigPoint.Knee, r] = Leg(ankleY + 0.435f * (hipY - ankleY), 0.05f * h);
                var shin = Leg(lo.Y + 0.1f * h, 0.05f * h);
                var ankle = new Vector3(shin.X, ankleY, shin.Z);
                this[RigPoint.Ankle, r] = ankle;
                float front = solid.Where(q => q.P.Y < lo.Y + 0.05f * h && (q.P.X - cx) * s > 0).Select(q => q.P.Z).DefaultIfEmpty(ankle.Z + 0.1f * h).Max();
                this[RigPoint.Toe, r] = new Vector3(Mean(solid.Where(q => q.P.Y < lo.Y + 0.05f * h && (q.P.X - cx) * s > 0 && q.P.Z > ankle.Z + 0.5f * (front - ankle.Z)).Select(q => q.P.X), ankle.X), lo.Y, ankle.Z + 0.64f * Math.Max(0.04f * h, front - ankle.Z));
            }
            // the neck is the thinnest place between shoulders and head
            float sy = (this[RigPoint.Shoulder].Y + this[RigPoint.Shoulder, true].Y) / 2;
            int Slice(float y) => solid.Count(s => Math.Abs(s.P.Y - y) < 0.6f * c && Math.Abs(s.P.X - cx) < 0.16f * h);
            float ny = sy + 0.04f * h; int thin = int.MaxValue;
            for (float y = sy + 0.01f * h; y < sy + 0.45f * (hi.Y - sy); y += c) { int n = Slice(y); if (n > 3 && n < thin) { thin = n; ny = y; } }
            ny -= 0.008f * h;
            this[RigPoint.Hips] = new Vector3(cx, hipY, (this[RigPoint.Hip].Z + this[RigPoint.Hip, true].Z) / 2);
            this[RigPoint.Neck] = new Vector3(cx, ny, Depth(ny + 0.008f * h, cx, 0.05f * h) - 0.004f * h);
            this[RigPoint.Top] = new Vector3(cx, solid.Where(s => Math.Abs(s.P.X - cx) < 0.06f * h).Max(s => s.P.Y), this[RigPoint.Neck].Z);
            this[RigPoint.Head] = Between(RigPoint.Neck, RigPoint.Top, 0.34f) + new Vector3(0, 0, 0.012f * h);
            var chest = Between(RigPoint.Hips, RigPoint.Neck, 0.574f);
            this[RigPoint.Chest] = new Vector3(cx, chest.Y, Vector3.Lerp(chest, new Vector3(0, 0, Depth(chest.Y, cx, 0.08f * h)), 0.5f).Z);
        }

        /// <summary>The middle of the model front to back at this place in the front view, for a point that is dragged there.</summary>
        public float? MiddleDepth(float px, float py, float near)
        {
            // the first stretch of inside the line goes through that is closest to where the point was
            var x = Voxels;
            var inside = new List<(float A, float B)>();
            float start = float.NaN;
            for (int k = 0; k < x.Nz; k++)
            {
                float z = x.Low.Z + (k + 0.5f) * x.Cell;
                bool on = x.Solid[x.At(new Vector3(px, py, z))];
                if (on && float.IsNaN(start)) start = z;
                if (!on && !float.IsNaN(start)) { inside.Add((start, z - x.Cell)); start = float.NaN; }
            }
            if (inside.Count == 0) return null;
            var (a, b) = inside.OrderBy(i => near < i.A ? i.A - near : near > i.B ? near - i.B : 0).First();
            return (a + b) / 2;
        }

        // ------------------------------------------------------------------ the face

        private static readonly Regex NotFace = new Regex("hair|hat|helm|glass|cap\\b|crown|horn|beard|must|goggle|mask|earring|hood|cloth|shirt|jacket|shoe|pant|glove|weapon|collar|scarf", RegexOptions.IgnoreCase),
            EyeName = new Regex("((?<![a-zA-Z])(?i:eye)|(?<=[a-z])Eye)(?!(?i:s?_?-?(brow|lash|lid|shadow|line)))|(?i:iris|cornea|sclera|pupil)"), MouthName = new Regex("teeth|tooth|tongue|gum\\b|gums|mouth(bag|cavity|inner)", RegexOptions.IgnoreCase);
        private string NamesOf(Part p) => p.Name + " " + (p.Source.Material >= 0 && p.Source.Material < Doc.Materials.Count ? Doc.Materials[p.Source.Material].Name : "");

        private void PickFaceParts()
        {
            float neck = this[RigPoint.Neck].Y, top = this[RigPoint.Top].Y, tall = top - neck;
            var middle = new Vector3(this[RigPoint.Head].X, neck + 0.45f * tall, this[RigPoint.Head].Z);
            foreach (var p in Parts)
            {
                int front = p.P.Count(v => v.Y > neck + 0.1f * tall && v.Y < neck + 0.75f * tall && v.Z > middle.Z + 0.12f * tall && Math.Abs(v.X - middle.X) < 0.35f * tall);
                string own = p.Name, all = NamesOf(p);
                p.Moves = (front >= 8 || MouthName.IsMatch(all) || EyeName.IsMatch(all)) && !NotFace.IsMatch(own) && !(NotFace.IsMatch(all) && !Regex.IsMatch(all, "face|head|skin", RegexOptions.IgnoreCase));
            }
            if (Parts.All(p => !p.Moves)) foreach (var p in Parts.OrderByDescending(p => p.P.Count(v => v.Y > neck + 0.1f * tall && v.Z > middle.Z)).Take(1)) p.Moves = true;
        }

        /// <summary>The front-most surface of the face at this place, or null.</summary>
        public float? FaceDepth(float px, float py)
        {
            float best = float.MinValue, low = this[RigPoint.Neck].Y - 0.2f * (this[RigPoint.Top].Y - this[RigPoint.Neck].Y);
            foreach (var p in Parts.Where(p => p.Used && p.Moves))
                for (int i = 0; i < p.Tris.Length; i += 3)
                {
                    Vector3 a = p.P[p.Tris[i]], b = p.P[p.Tris[i + 1]], c = p.P[p.Tris[i + 2]];
                    if (a.Y < low && b.Y < low && c.Y < low || a.X < px && b.X < px && c.X < px || a.X > px && b.X > px && c.X > px || a.Y < py && b.Y < py && c.Y < py || a.Y > py && b.Y > py && c.Y > py) continue;
                    float d = (b.Y - c.Y) * (a.X - c.X) + (c.X - b.X) * (a.Y - c.Y);
                    if (Math.Abs(d) < 1e-20f) continue;
                    float u = ((b.Y - c.Y) * (px - c.X) + (c.X - b.X) * (py - c.Y)) / d, v = ((c.Y - a.Y) * (px - c.X) + (a.X - c.X) * (py - c.Y)) / d, w = 1 - u - v;
                    if (u < -1e-4f || v < -1e-4f || w < -1e-4f) continue;
                    best = Math.Max(best, u * a.Z + v * b.Z + w * c.Z);
                }
            return best == float.MinValue ? (float?)null : best;
        }

        // the avatar's own, left side: measured on its head
        private static readonly (RigPoint P, Vector3 Male, Vector3 Female)[] AvatarFace =
        {
            (RigPoint.Nose, new Vector3(0, 1.7178f, 0.1452f), new Vector3(0, 1.6395f, 0.1168f)), (RigPoint.LipTop, new Vector3(0, 1.6965f, 0.1312f), new Vector3(0, 1.6154f, 0.1034f)), (RigPoint.Lips, new Vector3(0, 1.6866f, 0.1245f), new Vector3(0, 1.6052f, 0.1000f)),
            (RigPoint.LipLow, new Vector3(0, 1.6725f, 0.1234f), new Vector3(0, 1.5906f, 0.0964f)), (RigPoint.Chin, new Vector3(0, 1.6479f, 0.1234f), new Vector3(0, 1.5698f, 0.0949f)),
            (RigPoint.EyeIn, new Vector3(0.0192f, 1.7550f, 0.1051f), new Vector3(0.0189f, 1.6729f, 0.0813f)), (RigPoint.EyeOut, new Vector3(0.0461f, 1.7565f, 0.0955f), new Vector3(0.0459f, 1.6745f, 0.0733f)),
            (RigPoint.LidTop, new Vector3(0.0338f, 1.7622f, 0.1058f), new Vector3(0.0336f, 1.6806f, 0.0831f)), (RigPoint.LidLow, new Vector3(0.0338f, 1.7523f, 0.1054f), new Vector3(0.0337f, 1.6705f, 0.0827f)),
            (RigPoint.Brow, new Vector3(0.0320f, 1.7780f, 0.1120f), new Vector3(0.0320f, 1.7000f, 0.0870f)), (RigPoint.Mouth, new Vector3(0.0300f, 1.6840f, 0.1080f), new Vector3(0.0265f, 1.6040f, 0.0850f)),
        };

        private static Vector3 AvatarAt(RigPoint p, bool right, bool female) { var f = AvatarFace.First(x => x.P == p); var v = female ? f.Female : f.Male; return right ? new Vector3(-v.X, v.Y, v.Z) : v; }

        private void GuessFace()
        {
            var head = this[RigPoint.Head]; float neck = this[RigPoint.Neck].Y, top = this[RigPoint.Top].Y, tall = top - neck, cx = head.X;
            float width = 0.33f * tall;
            {
                var at = Parts.Where(p => p.Used && p.Moves).SelectMany(p => p.P).Where(v => v.Y > neck + 0.35f * tall && v.Y < neck + 0.65f * tall && v.Z > head.Z).Select(v => Math.Abs(v.X - cx)).OrderBy(v => v).ToList();
                if (at.Count > 10) width = at[(int)(at.Count * 0.97f)];
            }
            // the avatar: neck 1.585, chin 1.648, nose 1.718, eyes 1.757, top 1.865
            var eyes = Eyeballs(neck, tall, cx);        // round things in pairs, or parts called so
            float unit = eyes != null ? eyes.Value.X : 0.115f * tall;      // half way between the eyes
            float noseY = eyes != null ? eyes.Value.Y - 1.2f * unit : neck + 0.47f * tall, chinY;
            // down the middle of the face, finely: how far out the surface is
            float step = 0.025f * unit;
            int many = Math.Max(1, (int)((top - neck + unit) / step));
            float[] Line(float x) { var o = new float[many]; Parallel.For(0, many, i => o[i] = FaceDepth(x, neck - 0.5f * unit + i * step) ?? float.NaN); return o; }
            var line = Line(cx);
            int I(float y) => Math.Max(0, Math.Min(many - 1, (int)Math.Round((y - neck + 0.5f * unit) / step)));
            float Y(int i) => neck - 0.5f * unit + i * step;
            int Best(float from, float to, Func<int, float> of) { int at = -1; float most = float.MinValue; for (int i = I(Math.Min(from, to)); i <= I(Math.Max(from, to)); i++) { float v = of(i); if (!float.IsNaN(v) && v > most) { most = v; at = i; } } return at; }
            float Off(int i, float from) => 0.05f * (Y(i) - from) * (Y(i) - from) / unit;
            float Far(float[] l, int i) => l[Math.Max(0, Math.Min(many - 1, i))];
            // the tip of the nose: further out than what is just above and below it
            float Out(int i) => line[i] - (Far(line, i + (int)(0.65f * unit / step)) + Far(line, i - (int)(0.4f * unit / step))) / 2;
            int tip = Best(noseY - 1.3f * unit, noseY + 1.3f * unit, i => Out(i) - Off(i, noseY));
            if (tip >= 0 && Out(tip) > 0.12f * unit) noseY = Y(tip);
            chinY = noseY - 2.1f * unit;
            // the lips meet in a narrow groove
            int side1 = Math.Max(1, (int)(0.13f * unit / step));
            float Groove(float[] l, int i) { float a = float.MinValue, b = float.MinValue; for (int k = 1; k <= side1; k++) { if (Far(l, i + k) > a) a = Far(l, i + k); if (Far(l, i - k) > b) b = Far(l, i - k); } return Math.Min(a, b) - l[i]; }
            int lips = Best(noseY - 0.5f * unit, noseY - 1.7f * unit, i => Groove(line, i) - Off(i, noseY - 1.02f * unit));
            bool mouth = lips >= 0 && Groove(line, lips) > 0.03f * unit;
            float lipsY = 0, lipTopY = 0, lipLowY = 0, mouthX = 0;
            if (mouth)
            {
                lipsY = Y(lips);
                int a = Best(lipsY, lipsY + 0.35f * unit, i => line[i]), b = Best(lipsY, lipsY - 0.45f * unit, i => line[i]);
                lipTopY = lipsY + Math.Max(0.15f * unit, Math.Min(0.6f * unit, 2 * (Y(a) - lipsY))); lipLowY = lipsY - Math.Max(0.2f * unit, Math.Min(0.8f * unit, 2 * (lipsY - Y(b))));
                // and the groove goes to the corners
                int at = lips;
                for (float x = 0.06f * unit; x < 1.6f * unit; x += 0.06f * unit)
                {
                    var l = Line(cx + x);
                    int near = at, reach = Math.Max(2, (int)(0.1f * unit / step));
                    for (int i = Math.Max(0, at - reach); i <= Math.Min(many - 1, at + reach); i++) if (Groove(l, i) > Groove(l, near)) near = i;
                    if (!(Groove(l, near) > 0.02f * unit)) break;
                    at = near; mouthX = x;
                }
                if (mouthX < 0.35f * unit || mouthX > 1.5f * unit) mouthX = 0;
                chinY = lipsY - 1.08f * unit;
            }
            int under = Best(chinY - 0.7f * unit, Math.Min(chinY + 0.7f * unit, mouth ? lipLowY - 0.15f * unit : float.MaxValue), i => 0.75f * line[i] - 0.6f * Y(i) - Off(i, chinY));
            if (under >= 0) chinY = Y(under);
            float up = (noseY - chinY) / 0.0699f;       // of the avatar's
            float eyeY = noseY + 1.2f * unit, eyeX = 0.0325f * Math.Min(1.5f * up, width / 0.075f);
            float r = eyeX * 0.5f;                      // of the eyeball
            if (eyes != null) { eyeX = eyes.Value.X; eyeY = eyes.Value.Y; r = eyes.Value.R; }
            float side = eyes != null ? r / 0.0165f : eyeX / 0.0325f;
            void Put(RigPoint p, bool right, float x, float y) { float px = cx + (right ? -x : x); this[p, right] = new Vector3(px, y, FaceDepth(px, y) ?? FaceDepth(cx, y) ?? head.Z + 0.35f * tall); }
            foreach (bool rt in new[] { false, true })
            {
                Put(RigPoint.EyeIn, rt, eyeX - 0.0113f * side, eyeY - 0.0030f * side); Put(RigPoint.EyeOut, rt, eyeX + 0.0156f * side, eyeY - 0.0015f * side);
                Put(RigPoint.LidTop, rt, eyeX + 0.0033f * side, eyeY + 0.0042f * side); Put(RigPoint.LidLow, rt, eyeX + 0.0033f * side, eyeY - 0.0057f * side);
                Put(RigPoint.Brow, rt, eyeX + 0.0015f * side, eyeY + 0.0200f * side);
                Put(RigPoint.Mouth, rt, mouthX > 0 ? mouthX : Math.Min(0.92f * eyeX, 0.6f * width), (mouth ? lipsY : chinY + 0.554f * (noseY - chinY)) - 0.0026f * up);
            }
            Put(RigPoint.Nose, false, 0, noseY); Put(RigPoint.LipTop, false, 0, mouth ? lipTopY : chinY + 0.695f * (noseY - chinY)); Put(RigPoint.Lips, false, 0, mouth ? lipsY : chinY + 0.554f * (noseY - chinY)); Put(RigPoint.LipLow, false, 0, mouth ? lipLowY : chinY + 0.352f * (noseY - chinY)); Put(RigPoint.Chin, false, 0, chinY);
            bool holes = EyeHoles((this[RigPoint.EyeIn] + this[RigPoint.EyeOut]) / 2, (this[RigPoint.EyeIn, true] + this[RigPoint.EyeOut, true]) / 2);
            if (!holes) FaceFromShapes();
        }

        /// <summary>Where the skin has holes for the eyes, their edges are the lids.</summary>
        private bool EyeHoles(Vector3 left, Vector3 right)
        {
            _lids = null;
            Vector3[][] rims = null;
            // the skin rather than the eyelashes
            foreach (var p in Parts.Where(p => p.Used && p.Moves && !Regex.IsMatch(NamesOf(p), "lash", RegexOptions.IgnoreCase)).OrderByDescending(p => p.P.Length))
                if ((rims = Holes(p.P, p.Tris, Around(p).Same, left, right)) != null) break;
            if (rims == null) return false;
            _lids = new[] { Lid(rims[0], false), Lid(rims[1], true) };
            foreach (bool r in new[] { false, true })
            {
                var l = _lids[r ? 1 : 0];
                this[RigPoint.EyeIn, r] = l[0]; this[RigPoint.EyeOut, r] = l[1]; this[RigPoint.LidTop, r] = l[4]; this[RigPoint.LidLow, r] = l[9];
                float by = l[4].Y + 0.58f * Math.Abs(l[1].X - l[0].X);
                this[RigPoint.Brow, r] = new Vector3(l[4].X, by, FaceDepth(l[4].X, by) ?? l[4].Z);
            }
            return true;
        }
        private Vector3[][] _lids;                  // left and right, as from Lid; null: there are no holes, or the points were moved

        /// <summary>The edges of the two holes nearest to these places, or null.</summary>
        private static Vector3[][] Holes(Vector3[] p, int[] tris, int[] same, Vector3 left, Vector3 right)
        {
            float unit = Math.Abs(left.X - right.X) / 2;
            var edges = new Dictionary<(int, int), int>();
            for (int i = 0; i < tris.Length; i++)
            {
                int a = same[tris[i]], b = same[tris[i % 3 == 2 ? i - 2 : i + 1]];
                if (a == b) continue;
                var k = a < b ? (a, b) : (b, a);
                edges[k] = edges.TryGetValue(k, out int n) ? n + 1 : 1;
            }
            var next = new Dictionary<int, List<int>>();
            void Add(int a, int b) { if (!next.TryGetValue(a, out var l)) next[a] = l = new List<int>(); l.Add(b); }
            foreach (var kv in edges.Where(e => e.Value == 1)) { Add(kv.Key.Item1, kv.Key.Item2); Add(kv.Key.Item2, kv.Key.Item1); }
            var found = new (Vector3[] Rim, float Off)[2];
            var seen = new HashSet<int>();
            foreach (int start in next.Keys)
            {
                if (!seen.Add(start)) continue;
                var rim = new List<int> { start };
                for (int i = 0; i < rim.Count; i++) foreach (int q in next[rim[i]]) if (seen.Add(q)) rim.Add(q);
                if (rim.Count < 6) continue;
                var at = rim.Select(v => p[v]).ToArray();
                Vector3 lo = at.Aggregate(Vector3.Min), hi = at.Aggregate(Vector3.Max), c = (lo + hi) / 2, s = hi - lo;
                if (s.X < 0.35f * unit || s.X > 1.5f * unit || s.Y > 1.1f * s.X || s.Y < 0.08f * s.X) continue;
                for (int e = 0; e < 2; e++)
                {
                    var eye = e == 0 ? left : right;
                    float off = Math.Abs(c.X - eye.X) + Math.Abs(c.Y - eye.Y);
                    if (off < 0.6f * unit && (found[e].Rim == null || off < found[e].Off)) found[e] = (at, off);
                }
            }
            return found[0].Rim == null || found[1].Rim == null ? null : new[] { found[0].Rim, found[1].Rim };
        }

        /// <summary>The same twelve places on the edge of any eye: the inner and outer corner, five along the upper lid and five along the lower one.</summary>
        private static Vector3[] Lid(Vector3[] rim, bool right)
        {
            var byX = rim.OrderBy(v => v.X).ToList();
            Vector3 inner = right ? byX[byX.Count - 1] : byX[0], outer = right ? byX[0] : byX[byX.Count - 1];
            var o = new List<Vector3> { inner, outer };
            foreach (bool above in new[] { true, false })
            {
                var l = byX.Where(v => v == inner || v == outer || v.Y > inner.Y + (outer.Y - inner.Y) * (v.X - inner.X) / (outer.X - inner.X) == above).ToList();
                foreach (float t in new[] { 0.17f, 0.35f, 0.54f, 0.72f, 0.88f })
                {
                    float x = inner.X + t * (outer.X - inner.X);
                    int k = Math.Max(1, l.FindIndex(v => v.X >= x));
                    o.Add(Vector3.Lerp(l[k - 1], l[k], (x - l[k - 1].X) / Math.Max(1e-9f, l[k].X - l[k - 1].X)));
                }
            }
            return o.ToArray();
        }

        /// <summary>A pair of round loose pieces in the head: how far apart, how high, how big.</summary>
        private (float X, float Y, float R)? Eyeballs(float neck, float tall, float cx)
        {
            var found = new List<(Vector3 C, float R, bool Named)>();
            foreach (var p in Parts.Where(p => p.Used))
            {
                bool named = EyeName.IsMatch(NamesOf(p));
                foreach (var (at, _) in Pieces(p))
                {
                    if (at.Length < 6) continue;
                    Vector3 lo = at.Select(v => p.P[v]).Aggregate(Vector3.Min), hi = at.Select(v => p.P[v]).Aggregate(Vector3.Max), c = (lo + hi) / 2, s = (hi - lo) / 2;
                    if (c.Y < neck + 0.25f * tall || c.Y > neck + 0.85f * tall || Math.Abs(c.X - cx) < 0.03f * tall || Math.Abs(c.X - cx) > 0.36f * tall) continue;
                    if (s.X < 0.02f * tall || s.X > 0.2f * tall || s.Y > 1.45f * s.X || s.Y < 0.55f * s.X || s.Z > 1.5f * s.X) continue;
                    if (!named && s.Z < 0.35f * s.X) continue;
                    found.Add((c, (s.X + s.Y) / 2, named));
                }
            }
            (float, float, float)? best = null; float worst = float.MaxValue;
            foreach (var a in found.Where(f => f.C.X > cx))
                foreach (var b in found.Where(f => f.C.X < cx))
                {
                    float off = (Math.Abs(a.C.X - cx - (cx - b.C.X)) + Math.Abs(a.C.Y - b.C.Y) + Math.Abs(a.C.Z - b.C.Z) + Math.Abs(a.R - b.R)) / tall;
                    if (off > 0.05f) continue;
                    float bad = off - (a.Named ? 1 : 0) - a.R / tall;          // the biggest: the ball itself rather than an iris on it
                    if (bad < worst) { worst = bad; best = ((a.C.X - b.C.X) / 2, (a.C.Y + b.C.Y) / 2, (a.R + b.R) / 2); }
                }
            return best;
        }

        /// <summary>A part's loose pieces: vertices joined by triangles, or by lying in the same place.</summary>
        private static List<(int[] Vertices, int Id)> Pieces(Part p)
        {
            if (p.Loose != null) return p.Loose;
            var up = Enumerable.Range(0, p.P.Length).ToArray();
            int Root(int i) { while (up[i] != i) i = up[i] = up[up[i]]; return i; }
            var same = Around(p).Same;
            for (int i = 0; i < p.P.Length; i++) up[Root(i)] = Root(same[i]);
            for (int i = 0; i < p.Tris.Length; i += 3) { up[Root(p.Tris[i + 1])] = Root(p.Tris[i]); up[Root(p.Tris[i + 2])] = Root(p.Tris[i]); }
            return p.Loose = Enumerable.Range(0, p.P.Length).GroupBy(Root).Select(g => (g.ToArray(), g.Key)).ToList();
        }

        /// <summary>A file with its own blinking and mouth shapes shows where they are.</summary>
        private void FaceFromShapes()
        {
            if (FaceShapes == 0) return;
            var parts = Parts.Where(p => p.Used && p.Source.Shapes != null).Select(p => (Part: p, Copy: new SourcePart { P = p.P.Select(D).ToList(), Shapes = p.Source.Shapes.Select(s => s.Map(d => D(Vector3.Transform(V(d), p.Turned)))).ToList() })).ToList();
            FaceNames.Apply(parts.Select(p => p.Copy).ToList(), new List<string>());
            foreach (bool r in new[] { false, true })
            {
                var lid = parts.Where(p => p.Copy.Shapes != null).SelectMany(p => p.Copy.Shapes.Where(s => s.Name == (r ? "blink_r" : "blink_l")).SelectMany(s => s.Offsets.Select(o => (P: p.Part.P[o.Key], D: V(o.Value))))).ToList();
                if (lid.Count < 4) continue;
                var most = lid.OrderByDescending(l => l.D.Length()).First();
                float far = most.D.Length();
                if (most.D.Y > -0.5f * far) continue;                   // not a lid coming down
                var rim = lid.Where(l => l.D.Length() > 0.3f * far).ToList();
                float a = rim.Min(l => l.P.X), b = rim.Max(l => l.P.X), mid = (a + b) / 2;
                var (topY, lowY) = (most.P.Y, most.P.Y + most.D.Y);
                Vector3 On(float x, float y) => new Vector3(x, y, FaceDepth(x, y) ?? most.P.Z);
                this[RigPoint.LidTop, r] = new Vector3(most.P.X, topY, most.P.Z); this[RigPoint.LidLow, r] = On(most.P.X, lowY);
                this[RigPoint.EyeIn, r] = On(r ? b : a, lowY + 0.27f * (topY - lowY)); this[RigPoint.EyeOut, r] = On(r ? a : b, lowY + 0.42f * (topY - lowY));
                float brow = Math.Max((topY - lowY) * 1.5f, 0.55f * (b - a));
                this[RigPoint.Brow, r] = On(mid, topY + brow);
            }
        }

        // ------------------------------------------------------------------ from its pose into the avatar's

        private enum Seg { Pelvis, Chest, Neck, Head, ClavL, ClavR, ArmL, ArmR, ForeL, ForeR, HandL, HandR, ThighL, ThighR, ShinL, ShinR, FootL, FootR, Finger }      // Finger + 15 * right + 3 * finger + joint
        private const int Segs = (int)Seg.Finger + 30;

        /// <summary>A bone of both: from and to, in the model and in the avatar.</summary>
        private sealed class Limb { public Vector3 A, B, ToA, ToB; public Matrix4x4 Move, End; public float Twist; }

        private Limb[] _limb;
        private float _scale;                       // the avatar's size against the model's

        private static readonly string[] FingerNames = { "thumb", "index", "middle", "ring", "pinky" };

        private void SetLimbs(RigBody body)
        {
            var l = _limb = new Limb[Segs];
            Vector3 To(string j) => body.At(j);
            void Set(Seg s, Vector3 a, Vector3 b, Vector3 ta, Vector3 tb) => l[(int)s] = new Limb { A = a, B = b, ToA = ta, ToB = tb };
            Vector3 hips = To("hips"), chest = To("spine3"), neck = To("neck"), head = To("head"), top = new Vector3(0, body.Parts.Where(p => p.Surface == AvatarSurface.HeadSkin).Max(p => p.P.Max(v => v.Y)), head.Z);
            Set(Seg.Pelvis, this[RigPoint.Hips], this[RigPoint.Chest], hips, chest); Set(Seg.Chest, this[RigPoint.Chest], this[RigPoint.Neck], chest, neck);
            Set(Seg.Neck, this[RigPoint.Neck], this[RigPoint.Head], neck, head); Set(Seg.Head, this[RigPoint.Head], this[RigPoint.Top], head, top);
            foreach (bool r in new[] { false, true })
            {
                string s = r ? "right" : "left"; int o = r ? 1 : 0;
                Set(Seg.ClavL + o, Between(RigPoint.Chest, RigPoint.Neck, 0.75f), this[RigPoint.Shoulder, r], Vector3.Lerp(chest, neck, 0.75f), To(s + "arm"));
                Set(Seg.ArmL + o, this[RigPoint.Shoulder, r], this[RigPoint.Elbow, r], To(s + "arm"), To(s + "forearm"));
                Set(Seg.ForeL + o, this[RigPoint.Elbow, r], this[RigPoint.Wrist, r], To(s + "forearm"), To(s + "hand"));
                Vector3 tip = body.Joint[body.Index(s + "middle3") + 1];
                Set(Seg.HandL + o, this[RigPoint.Wrist, r], this[RigPoint.Fingers, r], To(s + "hand"), tip);
                Set(Seg.ThighL + o, this[RigPoint.Hip, r], this[RigPoint.Knee, r], To(s + "upleg"), To(s + "leg")); Set(Seg.ShinL + o, this[RigPoint.Knee, r], this[RigPoint.Ankle, r], To(s + "leg"), To(s + "foot"));
                Set(Seg.FootL + o, this[RigPoint.Ankle, r], this[RigPoint.Toe, r], To(s + "foot"), To(s + "toes"));
                if (!UseFingers) continue;
                for (int f = 0; f < 5; f++)
                {
                    var bone = Enumerable.Range(0, 3).Select(k => Get(BodyBone.Thumb1 + 3 * f + k, r ? 'r' : 'l')).ToArray();
                    if (bone[0] == null) continue;
                    var at = new Vector3[4]; var to = new Vector3[4];
                    int j = body.Index(s + FingerNames[f] + "1");
                    for (int k = 0; k < 4; k++) to[k] = body.Joint[j + k];
                    Vector3 wrist = this[RigPoint.Wrist, r], way = Unit(bone[0].P - wrist);
                    float by = Vector3.Distance(bone[0].P, wrist) / Vector3.Distance(to[0], To(s + "hand"));
                    at[0] = bone[0].P;
                    for (int k = 1; k < 4; k++)
                    {
                        if (k < 3 && bone[k] != null) { at[k] = bone[k].P; continue; }
                        if (k > 1) way = Unit(at[k - 1] - at[k - 2]);
                        at[k] = at[k - 1] + way * Vector3.Distance(to[k], to[k - 1]) * by;
                    }
                    for (int k = 0; k < 3; k++) Set(Seg.Finger + 15 * o + 3 * f + k, at[k], at[k + 1], to[k], to[k + 1]);
                }
                // the palm goes to the knuckle of the middle finger
                if (l[(int)Seg.Finger + 15 * o + 6] is { } mid) { l[(int)Seg.HandL + o].B = mid.A; l[(int)Seg.HandL + o].ToB = mid.ToA; }
            }

            float Len(Seg s, bool to) => l[(int)s] is { } x ? to ? Vector3.Distance(x.ToA, x.ToB) : Vector3.Distance(x.A, x.B) : 0;
            var tall = new[] { Seg.Pelvis, Seg.Chest, Seg.Neck, Seg.Head, Seg.ThighL, Seg.ShinL };
            _scale = tall.Sum(s => Len(s, true)) / Math.Max(1e-9f, tall.Sum(s => Len(s, false)));

            Quaternion Least(Vector3 a, Vector3 b)
            {
                a = Unit(a); b = Unit(b);
                float d = Vector3.Dot(a, b);
                if (d < -0.9999f) return Quaternion.CreateFromAxisAngle(Unit(Vector3.Cross(a, Math.Abs(a.X) < 0.9f ? Vector3.UnitX : Vector3.UnitY)), (float)Math.PI);
                var c = Vector3.Cross(a, b);
                return Quaternion.Normalize(new Quaternion(c, 1 + d));
            }
            Quaternion Frame(Vector3 up, Vector3 side)
            {
                var y = Unit(up); var z = Unit(Vector3.Cross(side, y)); var x = Vector3.Cross(y, z);
                return Quaternion.CreateFromRotationMatrix(new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1));
            }
            Matrix4x4 Moved(Limb x, Quaternion turn, bool even)
            {
                Vector3 u = Unit(x.B - x.A);
                float across = _scale, along = even ? _scale : Vector3.Distance(x.ToA, x.ToB) / Math.Max(1e-9f, Vector3.Distance(x.A, x.B)), k = along - across;
                var size = new Matrix4x4(across + k * u.X * u.X, k * u.X * u.Y, k * u.X * u.Z, 0, k * u.Y * u.X, across + k * u.Y * u.Y, k * u.Y * u.Z, 0, k * u.Z * u.X, k * u.Z * u.Y, across + k * u.Z * u.Z, 0, 0, 0, 0, 1);
                return Matrix4x4.CreateTranslation(-x.A) * size * Matrix4x4.CreateFromQuaternion(turn) * Matrix4x4.CreateTranslation(x.ToA);
            }
            Vector3 Dir(Seg s) => l[(int)s].B - l[(int)s].A;
            Vector3 ToDir(Seg s) => l[(int)s].ToB - l[(int)s].ToA;
            Quaternion Next(Quaternion parent, Seg s) => Quaternion.Normalize(Least(Vector3.Transform(Dir(s), parent), ToDir(s)) * parent);
            void Do(Seg s, Quaternion q, bool even = false) { var x = l[(int)s]; x.Move = x.End = Moved(x, q, even); }

            var level = Frame(ToDir(Seg.Pelvis), To("leftupleg") - To("rightupleg")) * Quaternion.Inverse(Frame(Dir(Seg.Pelvis), this[RigPoint.Hip] - this[RigPoint.Hip, true]));
            var qPelvis = Quaternion.Normalize(level);
            Do(Seg.Pelvis, qPelvis);
            var qChest = Next(qPelvis, Seg.Chest); Do(Seg.Chest, qChest);
            var qNeck = Next(qChest, Seg.Neck); Do(Seg.Neck, qNeck);
            // the head keeps its shape, and looks ahead as before
            Do(Seg.Head, qPelvis, true);
            foreach (int o in new[] { 0, 1 })
            {
                Do(Seg.ClavL + o, Next(qChest, Seg.ClavL + o));
                var arm = Next(qChest, Seg.ArmL + o); Do(Seg.ArmL + o, arm);
                var fore = Next(arm, Seg.ForeL + o); Do(Seg.ForeL + o, fore);
                var hand = Next(fore, Seg.HandL + o);
                var index = l[(int)Seg.Finger + 15 * o + 3]; var little = l[(int)Seg.Finger + 15 * o + 12] ?? l[(int)Seg.Finger + 15 * o + 9];
                if (index != null && little != null)
                {
                    // the palm the same way as the avatar's: the forearm turns along with it towards the wrist
                    var full = Quaternion.Normalize(Frame(ToDir(Seg.HandL + o), index.ToA - little.ToA) * Quaternion.Inverse(Frame(Dir(Seg.HandL + o), index.A - little.A)));
                    var axis = Unit(ToDir(Seg.ForeL + o));
                    var rest = full * Quaternion.Inverse(hand);
                    float angle = 2 * (float)Math.Atan2(Vector3.Dot(new Vector3(rest.X, rest.Y, rest.Z), axis), rest.W);
                    while (angle > Math.PI) angle -= 2 * (float)Math.PI; while (angle < -Math.PI) angle += 2 * (float)Math.PI;
                    hand = full;
                    var x = l[(int)Seg.ForeL + o];
                    x.Twist = angle; x.End = Moved(x, Quaternion.CreateFromAxisAngle(axis, angle) * fore, false);
                }
                Do(Seg.HandL + o, hand, true);
                for (int f = 0; f < 5; f++)
                {
                    var q = hand;
                    for (int k = 0; k < 3; k++) { var s = Seg.Finger + 15 * o + 3 * f + k; if (l[(int)s] == null) break; q = Next(q, s); Do(s, q); }
                }
                var thigh = Next(qPelvis, Seg.ThighL + o); Do(Seg.ThighL + o, thigh);
                var shin = Next(thigh, Seg.ShinL + o); Do(Seg.ShinL + o, shin);
                Do(Seg.FootL + o, Next(qPelvis, Seg.FootL + o));
            }
        }

        private bool UseFingers => Fingers && HasFingers;

        // ------------------------------------------------------------------ which bone holds what

        private static int SegOf(BodyBone b, char side, bool fingers)
        {
            int o = side == 'r' ? 1 : 0;
            switch (b)
            {
                case BodyBone.Hips: return (int)Seg.Pelvis;
                case BodyBone.Neck: return (int)Seg.Neck;
                case BodyBone.Head: case BodyBone.Eye: case BodyBone.Jaw: return (int)Seg.Head;
                case BodyBone.Shoulder: return (int)Seg.ClavL + o;
                case BodyBone.UpperArm: return (int)Seg.ArmL + o;
                case BodyBone.Forearm: return (int)Seg.ForeL + o;
                case BodyBone.Hand: return (int)Seg.HandL + o;
                case BodyBone.Thigh: return (int)Seg.ThighL + o;
                case BodyBone.Shin: return (int)Seg.ShinL + o;
                case BodyBone.Foot: case BodyBone.Toe: return (int)Seg.FootL + o;
                case BodyBone.None: case BodyBone.Spine: return -1;
                default: return fingers ? (int)Seg.Finger + 15 * o + (b - BodyBone.Thumb1) : (int)Seg.HandL + o;
            }
        }

        /// <summary>For each vertex, how much each bone holds it (Segs numbers a vertex).</summary>
        private float[][] Hold(Action<string> say)
        {
            var o = new float[Parts.Count][];
            float neckY = this[RigPoint.Neck].Y, chestY = this[RigPoint.Chest].Y, hipsY = this[RigPoint.Hips].Y;
            // up the spine: soft from one part to the next
            void Spine(float[] w, int at, float y, float much)
            {
                float t = Math.Max(0, Math.Min(1, (y - (chestY - 0.18f * (neckY - hipsY))) / (0.36f * (neckY - hipsY))));
                w[at + (int)Seg.Chest] += much * t; w[at + (int)Seg.Pelvis] += much * (1 - t);
            }
            int[] bone = null;
            if (OwnWeights)
            {
                bone = new int[Bones.Count];
                for (int i = 0; i < bone.Length; i++)
                {
                    bone[i] = (int)Seg.Pelvis;
                    for (int k = i, n = 0; k >= 0 && n < 512; k = Bones[k].Parent, n++)
                    {
                        if (Bones[k].Is == BodyBone.None) continue;
                        int s = SegOf(Bones[k].Is, Bones[k].Side, UseFingers);
                        while (s >= (int)Seg.Finger && _limb[s] == null) s = (s - (int)Seg.Finger) / 15 + (int)Seg.HandL;
                        bone[i] = s; break;
                    }
                }
            }
            float[][] far = null;
            if (!OwnWeights || Parts.Any(p => p.Used && p.Source.Skin == null))
            {
                say?.Invoke("finding out which bone holds what");
                far = Reach();
            }
            float h = this[RigPoint.Top].Y - Math.Min(this[RigPoint.Toe].Y, this[RigPoint.Toe, true].Y);
            for (int i = 0; i < Parts.Count; i++)
            {
                var p = Parts[i];
                if (!p.Used) continue;
                var w = o[i] = new float[p.P.Length * Segs];
                bool own = OwnWeights && p.Source.Skin != null;
                Parallel.For(0, p.P.Length, v =>
                {
                    int at = v * Segs;
                    if (own && v < p.Source.Skin.J.Count)
                    {
                        float all = 0;
                        for (int k = 0; k < 4; k++)
                        {
                            float much = (float)p.Source.Skin.W[v][k]; int j = p.Source.Skin.J[v][k];
                            if (much <= 0 || j < 0 || j >= bone.Length) continue;
                            all += much;
                            if (bone[j] < 0 || bone[j] == (int)Seg.Pelvis) Spine(w, at, bone[j] < 0 ? p.P[v].Y : hipsY, much); else w[at + bone[j]] += much;
                        }
                        if (all > 0) { for (int k = 0; k < Segs; k++) w[at + k] /= all; return; }
                    }
                    if (far != null) ByReach(far, p.P[v], h, w, at);
                    else w[at + (int)Seg.Pelvis] = 1;
                });
                if (!own) Soften(p, w, Segs, 4, 0.012f * h);
            }
            return o;
        }

        private float[][] Reach()
        {
            var x = Voxels;
            var far = new float[(int)Seg.Finger][];
            Vector3 hips = this[RigPoint.Hips], chest = this[RigPoint.Chest], neck = this[RigPoint.Neck], head = this[RigPoint.Head], top = this[RigPoint.Top];
            Parallel.For(0, far.Length, s =>
            {
                var l = _limb[s];
                switch ((Seg)s)
                {
                    case Seg.Pelvis: far[s] = x.From(new[] { (hips, chest), (Vector3.Lerp(hips, this[RigPoint.Hip], 0.6f), Vector3.Lerp(hips, this[RigPoint.Hip, true], 0.6f)) }); break;
                    case Seg.Head: far[s] = x.From(new[] { (Vector3.Lerp(head, top, 0.12f), Vector3.Lerp(head, top, 0.8f)) }); break;
                    case Seg.Neck: far[s] = x.From(new[] { (l.A, Vector3.Lerp(l.A, l.B, 0.7f)) }); break;
                    case Seg.FootL: case Seg.FootR: far[s] = x.From(new[] { (Vector3.Lerp(l.A, l.B, 0.12f), l.A + 1.3f * (l.B - l.A)) }); break;
                    default: far[s] = x.From(new[] { (Vector3.Lerp(l.A, l.B, 0.08f), Vector3.Lerp(l.A, l.B, 0.92f)) }); break;
                }
            });
            return far;
        }

        private void ByReach(float[][] far, Vector3 p, float h, float[] w, int at)
        {
            var x = Voxels;
            int cell = x.At(p);
            float most = 0;
            var d = new float[far.Length];
            for (int s = 0; s < far.Length; s++)
            {
                float way = far[s][cell];
                var l = _limb[s];
                var u = l.B - l.A;
                float t = Math.Max(0, Math.Min(1, Vector3.Dot(p - l.A, u) / Math.Max(1e-12f, u.LengthSquared()))), straight = Vector3.Distance(p, l.A + t * u);
                d[s] = way == float.MaxValue ? 1.6f * straight + 0.02f * h : Math.Max(straight, 0.5f * (way + straight));
                d[s] = 1 / (float)Math.Pow(d[s] / h + 0.006f, 5);
                most = Math.Max(most, d[s]);
            }
            float sum = 0;
            for (int s = 0; s < d.Length; s++) { if (d[s] < 0.03f * most) d[s] = 0; sum += d[s]; }
            for (int s = 0; s < d.Length; s++) w[at + s] = d[s] / sum;
        }

        /// <summary>Each vertex a little like the ones next to it, the more the closer they are.</summary>
        private static void Soften(Part p, float[] w, int many, int times, float reach)
        {
            var (same, next) = Around(p);
            for (int t = 0; t < times; t++)
            {
                var old = (float[])w.Clone();
                Parallel.For(0, p.P.Length, v =>
                {
                    var n = next[same[v]];
                    if (n == null || n.Count == 0) return;
                    float all = 1;
                    for (int k = 0; k < many; k++) w[v * many + k] = old[same[v] * many + k];
                    foreach (int q in n)
                    {
                        float by = (float)Math.Exp(-Vector3.DistanceSquared(p.P[v], p.P[q]) / (reach * reach)) / Math.Max(3, n.Count);
                        all += by;
                        for (int k = 0; k < many; k++) w[v * many + k] += by * old[q * many + k];
                    }
                    for (int k = 0; k < many; k++) w[v * many + k] /= all;
                });
            }
        }

        private static (int[] Same, List<int>[] Next) Around(Part p)
        {
            if (p.Near != null) return p.Near.Value;
            var same = Same(p.P);
            var next = new List<int>[p.P.Length];
            void Add(int a, int b) { a = same[a]; b = same[b]; if (a == b) return; var l = next[a] ??= new List<int>(6); if (!l.Contains(b)) l.Add(b); }
            for (int i = 0; i < p.Tris.Length; i += 3) for (int k = 0; k < 3; k++) { Add(p.Tris[i + k], p.Tris[i + (k + 1) % 3]); Add(p.Tris[i + (k + 1) % 3], p.Tris[i + k]); }
            p.Near = (same, next);
            return p.Near.Value;
        }

        // ------------------------------------------------------------------ the finished parts

        /// <summary>A part on the avatar's skeleton, at its rest pose.</summary>
        public sealed class Fitted
        {
            public Part From;
            public Vector3[] P, N;
            public int[] J; public float[] W;
            public int[] Tris;                      // the part's own, or fewer of them (MaxTriangles)
            public List<HmBlendShape> Shapes = new List<HmBlendShape>();
        }

        public List<string> Notes { get; private set; } = new List<string>();

        /// <summary>As everything is set now, to Fit in the background while the points are moved on.</summary>
        public RigFit Snapshot()
        {
            _ = Voxels;
            var c = (RigFit)MemberwiseClone();
            c.Parts = Parts.Select(p => p.Copy()).ToList(); c.Points = new Dictionary<(RigPoint, bool Right), Vector3>(Points); c.Notes = new List<string>();
            return c;
        }

        public List<Fitted> Fit(Action<string> say = null)
        {
            Notes.Clear();
            say?.Invoke("reading the avatar");
            var body = RigBody.Of(Female);
            SetLimbs(body);
            var hold = Hold(say);
            HeadHoldsFace(hold);
            say?.Invoke("bending it into the avatar's pose");
            var joints = new JointShares(body);
            var o = new List<Fitted>();
            for (int i = 0; i < Parts.Count; i++)
            {
                var p = Parts[i];
                if (!p.Used) continue;
                var f = new Fitted { From = p, P = new Vector3[p.P.Length], N = new Vector3[p.P.Length], J = new int[4 * p.P.Length], W = new float[4 * p.P.Length] };
                var w = hold[i];
                Parallel.For(0, p.P.Length, v =>
                {
                    var m = Blend(w, v, p.P[v]);
                    f.P[v] = Vector3.Transform(p.P[v], m);
                    Matrix4x4.Invert(m, out var back);
                    f.N[v] = Unit(Vector3.TransformNormal(p.N[v], Matrix4x4.Transpose(back)));
                });
                bool own = OwnWeights && p.Source.Skin != null;
                if (!own) joints.Check(f.P, w, Segs);
                joints.Share(f, w, Segs, UseFingers);
                o.Add(f);
            }
            if (OwnWeights) Notes.Add($"skin weights: the file's own, from {Bones.Count(b => b.Is != BodyBone.None)} of its {Bones.Count} bones{(Maker != null ? $" ({Maker})" : "")}; the others go along with the nearest known one above them");
            else Notes.Add("skin weights: worked out from the points and the avatar's own body");
            if (!UseFingers) Notes.Add(HasFingers ? "the fingers stay as they are and move with the hand" : "the fingers move with the hand, because the file has no finger bones");
            if (_flipped) Notes.Add("left and right were the other way round in the file's bone names");
            say?.Invoke("the face");
            Faces(body, hold, o);
            if (MaxTriangles > 0) say?.Invoke("making it lighter");
            Lighten(o);
            var head = _limb[(int)Seg.Head].Move;
            FaceMiddle = Vector3.Transform((this[RigPoint.EyeIn] + this[RigPoint.EyeIn, true] + 2 * this[RigPoint.Nose]) / 4, head) - body.At("head");
            FaceSize = Math.Max(0.5f, Math.Min(4, (this[RigPoint.Top].Y - this[RigPoint.Chin].Y) * _scale / 0.217f));
            return o;
        }

        /// <summary>A dressed avatar of Home's has about 12,000 triangles, its full body suits 12,000 to 18,000.</summary>
        public const int HomeSuit = 18000, HomeAvatar = 12000;
        /// <summary>No more triangles than this in the whole model; 0: all of them.</summary>
        public int MaxTriangles;
        public int TrianglesInFile => Parts.Where(p => p.Used).Sum(p => p.Tris.Length / 3);

        /// <summary>
        /// Leaves the least visible corners out until there are few enough triangles. What is left keeps its place, texture, bones and face shapes. The parts that move with the face give
        /// less than the others, and its eyes and mouth the least.
        /// </summary>
        private void Lighten(List<Fitted> done)
        {
            foreach (var f in done) f.Tris = f.From.Tris;
            int all = done.Sum(f => f.Tris.Length / 3);
            if (MaxTriangles <= 0 || all <= MaxTriangles) return;
            Lighten(done, Shares(done, MaxTriangles));
            int now = done.Sum(f => f.Tris.Length / 3);
            Notes.Insert(0, $"{all:N0} triangles made {now:N0}" + (now > 1.05 * MaxTriangles ? ", which is as few as its seams and edges allow" : ""));
        }

        /// <summary>How many of the first level's triangles the ones for further away have, as in Home's own.</summary>
        private static readonly float[] Further = { 1, 0.45f, 0.15f };

        /// <summary>The model for further away: level 2 or 3.</summary>
        public List<Fitted> Level(List<Fitted> parts, int level)
        {
            if (level <= 1) return parts;
            var o = parts.Select(f => new Fitted { From = f.From, P = f.P, N = f.N, J = f.J, W = f.W, Tris = f.Tris, Shapes = f.Shapes }).ToList();
            Lighten(o, o.ToDictionary(f => f, f => f.Tris.Length < 3 * 60 ? f.Tris.Length / 3 : Math.Max(24, (int)(f.Tris.Length / 3 * Further[level - 1]))));      // the same from every part
            return o;
        }

        /// <summary>How many triangles each part may have. The face gives less than the rest, and so does hair: it lies close on the head, and with too little of it the skin comes through.</summary>
        private Dictionary<Fitted, int> Shares(List<Fitted> done, int most)
        {
            int head = RigBody.Of(Female).Index("head");
            var saved = new HashSet<Fitted>(done.Where(f => f.From.Moves || Enumerable.Range(0, f.P.Length).Sum(v => { float w = 0; for (int k = 4 * v; k < 4 * v + 4; k++) if (f.J[k] == head) w += f.W[k]; return w; }) > 0.5f * f.P.Length));
            int Many(Fitted f) => f.From.Tris.Length / 3;
            // by one measure for all of a group, so that they come to this many together
            void Share(List<Fitted> group, int sum, Func<Fitted, double, double> of, Dictionary<Fitted, int> to)
            {
                int Of(Fitted f, double k) => Many(f) < 60 ? Many(f) : Math.Max(20, (int)(Many(f) * of(f, k)));
                double low = 0, high = 1;
                for (int i = 0; i < 30; i++) { double k = (low + high) / 2; if (group.Sum(f => (long)Of(f, k)) > sum) high = k; else low = k; }
                foreach (var f in group) to[f] = Of(f, low);
            }
            var o = new Dictionary<Fitted, int>();
            Share(done, most, (f, k) => saved.Contains(f) ? Math.Sqrt(k) : k, o);
            // but a very fine head leaves something for the body
            var rest = done.Where(f => !saved.Contains(f)).ToList(); int least = (int)Math.Min(rest.Sum(f => (long)Many(f)), 0.4 * most);
            if (saved.Count > 0 && rest.Sum(f => o[f]) < least) { Share(rest, least, (f, k) => k, o); Share(saved.ToList(), most - least, (f, k) => k, o); }
            return o;
        }

        private void Lighten(List<Fitted> done, Dictionary<Fitted, int> shares)
        {
            Parallel.ForEach(done, f =>
            {
                int wanted = shares[f];
                lock (f.From.Lighter)       // the points can be dragged about without working this out again
                {
                    if (f.From.Lighter.TryGetValue(wanted, out var had)) { f.Tris = had; return; }
                    float[] weight = null;
                    if (f.From.Moves)
                    {
                        weight = Enumerable.Repeat(1.5f, f.P.Length).ToArray();
                        foreach (var s in f.Shapes.Where(s => HmFaceShapes.IsFace(s.Name))) foreach (int v in s.Vertices) weight[v] = Math.Min(8, weight[v] + 0.4f);
                    }
                    f.Tris = f.From.Lighter[wanted] = MeshReduce.Run(f.From.P.Select(p => p * _scale).ToArray(), f.From.Tris, wanted, weight);
                }
            });
        }

        /// <summary>After Fit: where the face is from the head's joint, and how big it is against the avatar's.</summary>
        public Vector3 FaceMiddle { get; private set; }
        public float FaceSize { get; private set; } = 1;

        private Matrix4x4 Blend(float[] w, int v, Vector3 p)
        {
            Matrix4x4 m = default;
            for (int s = 0; s < Segs; s++)
            {
                float much = w[v * Segs + s];
                var l = _limb[s];
                if (much <= 0 || l == null) continue;
                if (l.Twist != 0)
                {
                    var u = l.B - l.A;
                    float t = Math.Max(0, Math.Min(1, Vector3.Dot(p - l.A, u) / Math.Max(1e-12f, u.LengthSquared())));
                    m += l.Move * (much * (1 - t)) + l.End * (much * t);
                }
                else m += l.Move * much;
            }
            return m;
        }

        /// <summary>What is above the chin and in front belongs to the head alone, so the face keeps its shape.</summary>
        private void HeadHoldsFace(float[][] hold)
        {
            float chin = this[RigPoint.Chin].Y, tall = this[RigPoint.Top].Y - chin, front = this[RigPoint.Head].Z, deep = Math.Max(1e-6f, this[RigPoint.Nose].Z - front);
            for (int i = 0; i < Parts.Count; i++)
            {
                if (hold[i] == null) continue;
                var p = Parts[i];
                for (int v = 0; v < p.P.Length; v++)
                {
                    var q = p.P[v];
                    float a = Smooth((q.Y - (chin - 0.06f * tall)) / (0.1f * tall)), b = Smooth((q.Z - front) / (0.3f * deep)), c = Math.Abs(q.X - this[RigPoint.Head].X) < 0.75f * tall ? 1 : 0;
                    float much = Math.Max(a * b * c, Smooth((q.Y - (chin + 0.25f * tall)) / (0.12f * tall)) * c);
                    if (much <= 0) continue;
                    int at = v * Segs;
                    if (hold[i][at + (int)Seg.Head] + hold[i][at + (int)Seg.Neck] < 0.2f) continue;      // a hand or a collar in front of it
                    for (int k = 0; k < Segs; k++) hold[i][at + k] *= 1 - much;
                    hold[i][at + (int)Seg.Head] += much;
                }
            }
        }

        private static float Smooth(float t) { t = Math.Max(0, Math.Min(1, t)); return t * t * (3 - 2 * t); }

        /// <summary>
        /// Which of the avatar's joints share a bone's weight at a place: the forearm, for one, has three that turn one after the other. Read off the avatar's own body, from the
        /// nearest places on it that this bone holds.
        /// </summary>
        private sealed class JointShares
        {
            private readonly RigBody _body;
            private readonly int[] _group;                          // of each joint
            private readonly Vector3[] _p; private readonly int[] _j; private readonly float[] _w;
            private readonly float[][] _of;                         // each vertex: how much each group has
            private readonly Dictionary<int, (NearPoints Near, int[] At)> _in = new Dictionary<int, (NearPoints, int[])>();
            private const int Spine = 100, Groups = 18;

            public JointShares(RigBody body)
            {
                _body = body;
                var sk = body.Skeleton;
                _group = new int[sk.Joints.Count];
                string[] side = { "left", "right" };
                for (int i = 0; i < _group.Length; i++)
                {
                    int g = -1;
                    // the ones without a name in the same place as a shoulder or hip share its weight
                    if (sk.Joints[i].Name.StartsWith("j_", StringComparison.Ordinal))
                        for (int o = 0; o < 2; o++)
                        {
                            if (Vector3.Distance(body.Joint[i], body.At(side[o] + "arm")) < 0.002f) g = (int)Seg.ArmL + o;
                            if (Vector3.Distance(body.Joint[i], body.At(side[o] + "upleg")) < 0.002f) g = (int)Seg.ThighL + o;
                        }
                    for (int k = i; k >= 0 && g < 0; k = sk.Joints[k].Parent)
                    {
                        string n = sk.Joints[k].Name;
                        if (n == "neck" || n == "neck1") g = (int)Seg.Neck;
                        else if (n == "head") g = (int)Seg.Head;
                        else if (n.StartsWith("spine", StringComparison.Ordinal) || n.StartsWith("pelvis", StringComparison.Ordinal) || n == "hips")
                            g = (int)Seg.Pelvis;
                        else
                            for (int o = 0; o < 2; o++)
                            {
                                if (!n.StartsWith(side[o], StringComparison.Ordinal)) continue;
                                string b = n.Substring(side[o].Length);
                                g = (b == "shoulder" ? (int)Seg.ClavL : b == "arm" ? (int)Seg.ArmL : b == "forearm" ? (int)Seg.ForeL : b == "upleg" ? (int)Seg.ThighL : b == "leg" ? (int)Seg.ShinL : b == "foot" || b == "toes" ? (int)Seg.FootL : (int)Seg.HandL) + o;
                            }
                    }
                    _group[i] = Math.Max(0, g);
                }
                _p = body.Parts.SelectMany(p => p.P).ToArray(); _j = body.Parts.SelectMany(p => p.J).ToArray(); _w = body.Parts.SelectMany(p => p.W).ToArray();
                _of = new float[_p.Length][];
                for (int v = 0; v < _p.Length; v++) { var g = _of[v] = new float[Groups]; for (int k = 4 * v; k < 4 * v + 4; k++) if (_w[k] > 0) g[_group[_j[k]]] += _w[k]; }
                for (int g = 0; g < Groups; g++)
                {
                    var at = Enumerable.Range(0, _p.Length).Where(v => _of[v][g] > 0.12f).ToArray();
                    _in[g] = (new NearPoints(at.Select(v => _p[v]).ToArray(), 0.03f), at);
                }
                _all = new NearPoints(_p, 0.03f);
            }
            private readonly NearPoints _all;

            /// <summary>Without weights in the file: close to the avatar's own shape its body knows best how the bones share.</summary>
            public void Check(Vector3[] p, float[] w, int segs)
            {
                Parallel.For(0, p.Length, v =>
                {
                    var near = _all.Find(p[v], 4, 0.09f);
                    if (near.Count == 0) return;
                    float much = 1 - Smooth((near[0].Far - 0.03f) / 0.05f);
                    if (much <= 0) return;
                    var g = new float[Groups]; float all = 0;
                    foreach (var (at, far) in near) { float by = 1 / (far * far + 1e-5f); for (int k = 0; k < Groups; k++) if (Has(w, v * segs, k)) { g[k] += by * _of[at][k]; all += by * _of[at][k]; } }
                    if (all <= 0) return;
                    // the torso is one group here
                    float pelvis = w[v * segs + (int)Seg.Pelvis], chest = w[v * segs + (int)Seg.Chest], trunk = pelvis + chest;
                    for (int k = 2; k < Groups; k++) w[v * segs + k] = (1 - much) * w[v * segs + k] + much * g[k] / all;
                    float now = (1 - much) * trunk + much * g[0] / all;
                    w[v * segs + (int)Seg.Pelvis] = now * (trunk > 0 ? pelvis / trunk : 0.5f); w[v * segs + (int)Seg.Chest] = now * (trunk > 0 ? chest / trunk : 0.5f);
                });
            }
            private static bool Has(float[] w, int at, int g) => g == 0 ? w[at] + w[at + 1] > 0.01f : g != 1 && w[at + g] > 0.01f;

            public void Share(Fitted f, float[] w, int segs, bool fingers)
            {
                var first = new[] { "leftthumb1", "rightthumb1" }.Select(_body.Index).ToArray();
                int[] hand = { _body.Index("lefthand"), _body.Index("righthand") };
                Parallel.For(0, f.P.Length, v =>
                {
                    var o = new Dictionary<int, float>();
                    void Add(int j, float much) => o[j] = o.TryGetValue(j, out float was) ? was + much : much;
                    for (int s = 0; s < segs; s++)
                    {
                        float much = w[v * segs + s];
                        if (s == (int)Seg.Chest) continue;
                        if (s == (int)Seg.Pelvis) much += w[v * segs + (int)Seg.Chest];
                        if (much < 0.004f) continue;
                        if (s >= (int)Seg.Finger)
                        {
                            int side = (s - (int)Seg.Finger) / 15, finger = (s - (int)Seg.Finger) % 15 / 3, joint = (s - (int)Seg.Finger) % 3;
                            Add(_body.Index((side == 0 ? "left" : "right") + FingerNames[finger] + (joint + 1)), much);
                            continue;
                        }
                        if (s == (int)Seg.HandL || s == (int)Seg.HandR) { Add(hand[s - (int)Seg.HandL], much); continue; }
                        var (near, at) = _in[s];
                        var found = near.Find(f.P[v], 4, 0.4f);
                        if (found.Count == 0) { Add(Main(s), much); continue; }
                        float all = 0;
                        var share = new Dictionary<int, float>();
                        foreach (var (n, far) in found)
                        {
                            float by = 1 / (far * far + 1e-5f); int q = at[n];
                            for (int k = 4 * q; k < 4 * q + 4; k++) if (_w[k] > 0 && _group[_j[k]] == s) { share[_j[k]] = (share.TryGetValue(_j[k], out float x) ? x : 0) + by * _w[k]; all += by * _w[k]; }
                        }
                        foreach (var kv in share) Add(kv.Key, much * kv.Value / all);
                    }
                    var top = o.OrderByDescending(x => x.Value).ThenBy(x => x.Key).Take(4).ToList();
                    float sum = top.Sum(x => x.Value);
                    for (int k = 0; k < 4; k++)
                    {
                        f.J[4 * v + k] = k < top.Count ? top[k].Key : top.Count > 0 ? top[0].Key : 0;
                        f.W[4 * v + k] = k < top.Count ? top[k].Value / sum : top.Count == 0 && k == 0 ? 1 : 0;
                    }
                });
            }

            private int Main(int s)
            {
                string side = s % 2 == 0 ? "left" : "right";
                switch ((Seg)s)
                {
                    case Seg.Neck: return _body.Index("neck");
                    case Seg.Head: return _body.Index("head");
                    case Seg.ClavL: case Seg.ClavR: return _body.Index(side + "shoulder");
                    case Seg.ArmL: case Seg.ArmR: return _body.Index(side + "arm");
                    case Seg.ForeL: case Seg.ForeR: return _body.Index(side + "forearm");
                    case Seg.ThighL: case Seg.ThighR: return _body.Index(side + "upleg");
                    case Seg.ShinL: case Seg.ShinR: return _body.Index(side + "leg");
                    case Seg.FootL: case Seg.FootR: return _body.Index(side + "foot");
                    default: return _body.Index("spine1");
                }
            }
        }

        // ------------------------------------------------------------------ the face's movements

        private void Faces(RigBody body, float[][] hold, List<Fitted> done)
        {
            if (Face == RigFace.None) { Notes.Add("the face doesn't move"); return; }
            var turned = new Dictionary<Fitted, List<SourceShape>>();
            // the file's own, under Home's names
            if (Face != RigFace.Avatar && FaceShapes > 0)
            {
                var list = done.Where(f => f.From.Source.Shapes != null).Select(f => (F: f, S: new SourcePart { P = f.From.P.Select(D).ToList(), Shapes = f.From.Source.Shapes.Select(s => s.Map(d => D(Vector3.Transform(V(d), f.From.Turned)))).ToList() })).ToList();
                FaceNames.Apply(list.Select(x => x.S).ToList(), Notes);
                foreach (var (f, s) in list) if (s.Shapes != null) turned[f] = s.Shapes.Where(x => HmFaceShapes.IsKnown(x.Name)).ToList();
            }
            if (Face != RigFace.Avatar) JawOfBone(done, turned);
            var have = new HashSet<uint>(turned.Values.SelectMany(l => l).Select(s => HmCore.ParseHash(s.Name)));
            if (Face != RigFace.File)
            {
                int made = FromAvatar(body, done, have, turned);
                Notes.Add(have.Count == 0 ? $"face: {made} movements copied from the avatar's (blinking, brows, mouth, jaw)" : made > 0 ? $"face: {made} more movements copied from the avatar's" : "face: all movements are the file's own");
            }
            else if (have.Count == 0) Notes.Add("the file has no face shapes that Home knows, so the face doesn't move");
            // along with the skin into the avatar's pose
            for (int i = 0; i < Parts.Count; i++)
            {
                var f = done.FirstOrDefault(x => x.From == Parts[i]);
                if (f == null || !turned.TryGetValue(f, out var shapes)) continue;
                foreach (var s in shapes)
                {
                    var at = s.Offsets.Keys.OrderBy(v => v).ToArray();
                    var by = at.Select(v => Vector3.TransformNormal(V(s.Offsets[v]), Blend(hold[i], v, Parts[i].P[v]))).ToArray();
                    var keep = Enumerable.Range(0, at.Length).Where(k => by[k].LengthSquared() > 4e-10f).ToArray();
                    if (keep.Length > 0) f.Shapes.Add(new HmBlendShape { Name = HmCore.ParseHash(s.Name), Text = s.Name, Vertices = keep.Select(k => at[k]).ToArray(), Offsets = keep.SelectMany(k => new[] { by[k].X, by[k].Y, by[k].Z }).ToArray() });
                }
            }
            if (done.Count(f => f.Shapes.Count > 0) > 3) Notes.Add("the game moves only one face, one pair of eyelashes and one set of lower teeth: more parts than that need the same material, so that they can be joined");
        }

        /// <summary>A mouth that opens by a jaw bone: Home has none, so the bone's turn becomes the shape jawopen, unless the file has that already.</summary>
        private void JawOfBone(List<Fitted> done, Dictionary<Fitted, List<SourceShape>> to)
        {
            int jaw = Bones.FindIndex(b => b.Is == BodyBone.Jaw);
            if (jaw < 0 || to.Values.Any(l => l.Any(s => s.Name == "jawopen"))) return;
            var pivot = Bones[jaw].P; Vector3 lips = this[RigPoint.Lips], chin = this[RigPoint.Chin], eye = this[RigPoint.EyeIn];
            float tall = eye.Y - chin.Y;
            // a hinge lies behind the lips, somewhere between the chin and the eyes
            if (pivot.Z > lips.Z || pivot.Y < chin.Y - 0.3f * tall || pivot.Y > eye.Y + 0.2f * tall) return;
            var under = new bool[Bones.Count];
            for (int i = 0; i < under.Length; i++) for (int k = i, n = 0; k >= 0 && n < 512; k = Bones[k].Parent, n++) if (k == jaw) { under[i] = true; break; }
            var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitX, 20 * (float)Math.PI / 180);
            var made = new List<(Fitted F, SourceShape S)>(); int low = 0, high = 0;
            foreach (var f in done.Where(f => f.From.Moves && f.From.Source.Skin != null))
            {
                var skin = f.From.Source.Skin; var s = new SourceShape { Name = "jawopen" };
                for (int v = 0; v < f.From.P.Length && v < skin.J.Count; v++)
                {
                    float w = 0;
                    for (int k = 0; k < skin.J[v].Length; k++) if (skin.J[v][k] >= 0 && skin.J[v][k] < under.Length && under[skin.J[v][k]]) w += (float)skin.W[v][k];
                    if (w < 0.01f) continue;
                    var p = f.From.P[v];
                    if (w > 0.4f) { if (p.Y > eye.Y) high++; else low++; }
                    s.Offsets[v] = D(w * (pivot + Vector3.Transform(p - pivot, turn) - p));
                }
                if (s.Offsets.Count > 0) made.Add((f, s));
            }
            if (low < 12 || high > 0.1f * low) return;
            foreach (var (f, s) in made) { if (!to.TryGetValue(f, out var l)) to[f] = l = new List<SourceShape>(); l.Add(s); }
            Notes.Add($"face: the mouth opens by the file's own jaw bone ({Bones[jaw].Name})");
        }

        /// <summary>What each vertex of a part of the face is: 0 skin, 1 eyeball, 2 lower teeth and tongue, 3 upper teeth, 4 eyelashes; and the middle of its eyeball.</summary>
        private (int[] Kind, Vector3[] Centre) KindsOf(Part p, List<Fitted> done)
        {
            float eyes = Vector3.Distance((this[RigPoint.EyeIn] + this[RigPoint.EyeOut]) / 2, (this[RigPoint.EyeIn, true] + this[RigPoint.EyeOut, true]) / 2), lips = this[RigPoint.Lips].Y;
            int many = p.P.Length;
            var rigid = new int[many];              // 0 skin, 1 eyeball, 2 lower teeth and tongue, 3 upper teeth, 4 eyelashes
            var centre = new Vector3[many];
            string names = NamesOf(p);
            bool eyePart = EyeName.IsMatch(names) && !Regex.IsMatch(names, "lash|brow|lid|face|head|skin", RegexOptions.IgnoreCase), mouthPart = MouthName.IsMatch(names) && !Regex.IsMatch(names, "face|head|skin", RegexOptions.IgnoreCase);
            foreach (var (v, _) in Pieces(p))
            {
                if (v.Length > 0.6f * many && !eyePart && !mouthPart) continue;
                Vector3 lo = v.Select(i => p.P[i]).Aggregate(Vector3.Min), hi = v.Select(i => p.P[i]).Aggregate(Vector3.Max), c = (lo + hi) / 2, s = (hi - lo) / 2;
                int kind = 0;
                if (mouthPart || s.X < 0.75f * eyes && c.Y > this[RigPoint.Chin].Y && hi.Y < this[RigPoint.Nose].Y && hi.Z < this[RigPoint.Lips].Z + 0.02f * eyes && s.X > 0.15f * eyes) kind = c.Y < lips + 0.02f * eyes || Regex.IsMatch(names, "lower|bottom|tongue|_l\\b", RegexOptions.IgnoreCase) ? 2 : 3;
                foreach (bool r in new[] { false, true })
                {
                    var e = (this[RigPoint.EyeIn, r] + this[RigPoint.EyeOut, r]) / 2;
                    if (Math.Abs(c.X - e.X) < 0.25f * eyes && Math.Abs(c.Y - e.Y) < 0.25f * eyes && (eyePart || s.Y < 1.4f * s.X && s.Y > 0.6f * s.X && s.Z > 0.45f * s.X && s.Z < 1.5f * s.X && s.X < 0.5f * eyes)) { kind = 1; c = Ball(v.Select(i => p.P[i]).ToArray(), c); }
                    else if (kind == 0 && Math.Abs(c.X - e.X) < 0.35f * eyes && Math.Abs(c.Y - e.Y) < 0.2f * eyes && s.Y < 0.6f * s.X && s.X > 0.1f * eyes && s.X < 0.45f * eyes && v.Length < 0.5f * done.Where(d => d.From.Moves).Max(d => d.P.Length)) kind = 4;
                }
                if (Regex.IsMatch(names, "lash", RegexOptions.IgnoreCase) && kind != 1) kind = 4;
                if (kind != 0) foreach (int i in v) { rigid[i] = kind; centre[i] = c; }
            }
            return (rigid, centre);
        }

        /// <summary>The avatar's head laid over the model's: a bend of space from one to the other. middle: of the model's face.</summary>
        private RigWarp Stretch(RigBody.Part skin, out Vector3 middle)
        {
            var from = new List<Vector3>(); var at = new List<Vector3>();
            foreach (var kv in Points.Where(p => OnFace(p.Key.Item1))) { from.Add(AvatarAt(kv.Key.Item1, kv.Key.Right, Female)); at.Add(kv.Value); }
            if (_lids != null && this[RigPoint.LidTop] == _lids[0][4] && this[RigPoint.LidLow] == _lids[0][9] && this[RigPoint.LidTop, true] == _lids[1][4] && this[RigPoint.LidLow, true] == _lids[1][9])
            {
                // edge on edge, all the way round
                Vector3 Eye(bool r) => (AvatarAt(RigPoint.EyeIn, r, Female) + AvatarAt(RigPoint.EyeOut, r, Female)) / 2;
                var own = Holes(skin.P, skin.Tris, Same(skin.P), Eye(false), Eye(true));
                if (own != null) for (int e = 0; e < 2; e++) { var l = Lid(own[e], e == 1); foreach (int k in new[] { 2, 3, 5, 6, 7, 8, 10, 11 }) { from.Add(l[k]); at.Add(_lids[e][k]); } }
            }
            // and around it, by the size and place of the face as a whole
            Vector3 mf = from.Aggregate((a, b) => a + b) / from.Count; Vector3 mt = middle = at.Aggregate((a, b) => a + b) / at.Count;
            float size = (float)Math.Sqrt(at.Sum(p => { var q = p - mt; return q.X * q.X + q.Y * q.Y; }) / from.Sum(p => { var q = p - mf; return q.X * q.X + q.Y * q.Y; }));
            foreach (float x in new[] { -0.13f, 0.13f }) foreach (float y in new[] { -0.14f, 0.16f }) foreach (float z in new[] { -0.2f, 0.07f }) { var q = new Vector3(x, y, z); from.Add(mf + q); at.Add(mt + size * q); }
            return new RigWarp(from.ToArray(), at.ToArray());
        }

        /// <summary>The avatar's face is stretched over the model's by the points; every vertex then moves like the place of the avatar's face it lies under.</summary>
        private int FromAvatar(RigBody body, List<Fitted> done, HashSet<uint> have, Dictionary<Fitted, List<SourceShape>> to)
        {
            var skin = body.Parts.Where(p => p.Surface == AvatarSurface.HeadSkin).OrderByDescending(p => p.P.Length).First();
            var warp = Stretch(skin, out var mt);
            var teeth = body.Parts.Where(p => p.Surface == AvatarSurface.Teeth && p.Shapes.Count > 0).FirstOrDefault();
            var eye = body.Parts.Where(p => p.Surface == AvatarSurface.Eye).ToList();
            var face = new Vector3[skin.P.Length];
            Parallel.For(0, face.Length, i => face[i] = warp.At(skin.P[i]));
            var n = Normals(face, skin.Tris);
            var moves = new List<(uint Name, Vector3[] By)>();
            foreach (var s in skin.Shapes.Where(s => HmFaceShapes.IsFace(s.Name) && !have.Contains(s.Name)))
            {
                var by = new Vector3[face.Length];
                Parallel.For(0, s.Vertices.Length, k => by[s.Vertices[k]] = warp.At(skin.P[s.Vertices[k]] + new Vector3(s.Offsets[3 * k], s.Offsets[3 * k + 1], s.Offsets[3 * k + 2])) - face[s.Vertices[k]]);
                moves.Add((s.Name, by));
            }
            if (!moves.Any(m => m.Name == UpperLip) && !have.Contains(UpperLip) && moves.Any(m => m.Name == UpperLipL))
                moves.Add((UpperLip, moves.First(m => m.Name == UpperLipL).By.Zip(moves.First(m => m.Name == UpperLipR).By, (a, b) => a + b).ToArray()));
            // the lower teeth, and the edges of the lids
            var biteAt = teeth?.P.Select(warp.At).ToArray();
            var bites = teeth == null ? new Dictionary<uint, Vector3[]>() : teeth.Shapes.ToDictionary(s => s.Name, s => { var d = new Vector3[teeth.P.Length]; for (int k = 0; k < s.Vertices.Length; k++) { int v = s.Vertices[k]; d[v] = warp.At(teeth.P[v] + new Vector3(s.Offsets[3 * k], s.Offsets[3 * k + 1], s.Offsets[3 * k + 2])) - biteAt[v]; } return d; });
            Vector3 AvatarEye(bool r) => (AvatarAt(RigPoint.EyeIn, r, Female) + AvatarAt(RigPoint.EyeOut, r, Female)) / 2;
            var holes = Holes(skin.P, skin.Tris, Same(skin.P), AvatarEye(false), AvatarEye(true));
            int[] rim = holes == null ? Array.Empty<int>() : holes.SelectMany(h => h).Select(q => Array.FindIndex(skin.P, v => v == q)).Where(i => i >= 0).ToArray();
            // only what is at the front of the face matters
            var tris = Enumerable.Range(0, skin.Tris.Length / 3).Where(t => Enumerable.Range(0, 3).Any(k => moves.Any(m => m.By[skin.Tris[3 * t + k]] != default)) || skin.P[skin.Tris[3 * t]].Z > 0.02f).ToArray();
            float eyes = Vector3.Distance((this[RigPoint.EyeIn] + this[RigPoint.EyeOut]) / 2, (this[RigPoint.EyeIn, true] + this[RigPoint.EyeOut, true]) / 2), near = 0.14f * eyes, far = 0.5f * eyes;
            const float Deep = 0.4f;                    // front to back counts for less: faces differ most in that
            var used = new HashSet<uint>();
            foreach (var f in done.Where(f => f.From.Moves))
            {
                var p = f.From;
                int many = p.P.Length;
                var (rigid, centre) = KindsOf(p, done);
                // the place on the avatar's face for each vertex
                var on = new (int T, float U, float V, float Much)[many];
                Parallel.For(0, many, v =>
                {
                    on[v].T = -1;
                    if (rigid[v] != 0) return;
                    var q = p.P[v];
                    if (q.Y < this[RigPoint.Chin].Y - 1.6f * eyes || q.Y > this[RigPoint.Brow].Y + 1.2f * eyes || q.Z < mt.Z - 3 * eyes) return;
                    float best = float.MaxValue; int bt = -1; float bu = 0, bv = 0;
                    var qq = new Vector3(q.X, q.Y, q.Z * Deep);
                    foreach (int t in tris)
                    {
                        int i0 = skin.Tris[3 * t], i1 = skin.Tris[3 * t + 1], i2 = skin.Tris[3 * t + 2];
                        Vector3 a = face[i0], b = face[i1], c = face[i2];
                        float reach = best < float.MaxValue ? (float)Math.Sqrt(best) : far;
                        if (Math.Min(a.X, Math.Min(b.X, c.X)) > q.X + reach || Math.Max(a.X, Math.Max(b.X, c.X)) < q.X - reach || Math.Min(a.Y, Math.Min(b.Y, c.Y)) > q.Y + reach || Math.Max(a.Y, Math.Max(b.Y, c.Y)) < q.Y - reach) continue;
                        a.Z *= Deep; b.Z *= Deep; c.Z *= Deep;
                        float d = Closest(qq, a, b, c, out float u, out float w);
                        // the other lip or lid may be just as near: it looks the other way
                        var tn = n[i0] * (1 - u - w) + n[i1] * u + n[i2] * w;
                        d += 0.01f * eyes * eyes * (1 - Vector3.Dot(Unit(tn), p.N[v]));
                        if (d < best) { best = d; bt = t; bu = u; bv = w; }
                    }
                    if (bt < 0) return;
                    float way = (float)Math.Sqrt(best);
                    on[v] = (bt, bu, bv, 1 - Smooth((way - near) / (far - near)));
                });
                var lashAt = rigid.Contains(4) && rim.Length > 0 ? p.P.Select(q => rim.OrderBy(i => Vector3.DistanceSquared(face[i], q)).First()).ToArray() : null;
                if (!to.TryGetValue(f, out var list)) to[f] = list = new List<SourceShape>();
                foreach (var (name, by) in moves)
                {
                    var s = new SourceShape { Name = HmCore.NameOf(name) };
                    float least = 1e-4f * eyes;
                    for (int v = 0; v < many; v++)
                    {
                        if (on[v].T < 0 || on[v].Much <= 0.01f) continue;
                        int t = on[v].T;
                        var d = (by[skin.Tris[3 * t]] * (1 - on[v].U - on[v].V) + by[skin.Tris[3 * t + 1]] * on[v].U + by[skin.Tris[3 * t + 2]] * on[v].V) * on[v].Much;
                        if (d.Length() > least) s.Offsets[v] = D(d);
                    }
                    // the lower teeth and the tongue go with the jaw, eyelashes with the edge of the nearest lid
                    if (rigid.Contains(2) && bites.TryGetValue(name, out var bite))
                        Parallel.For(0, many, v => { if (rigid[v] == 2) { Vector3 d = default; float all = 0; foreach (var (i, w) in Near(biteAt, p.P[v], 4)) { d += bite[i] * w; all += w; } lock (s) s.Offsets[v] = D(d / all); } });
                    if (rigid.Contains(4) && Lids.Contains(name) && rim.Length > 0)
                        for (int v = 0; v < many; v++) if (rigid[v] == 4) { var d = by[lashAt[v]]; if (d.Length() > least) s.Offsets[v] = D(d); }
                    // eyeballs turn up and down
                    if (rigid.Contains(1) && eye.Count > 0 && eye[0].Shapes.FirstOrDefault(x => x.Name == name) is { } roll)
                    {
                        Vector3 c = Ball(eye[0].P, (eye[0].P.Aggregate(Vector3.Min) + eye[0].P.Aggregate(Vector3.Max)) / 2);
                        int k = Enumerable.Range(0, roll.Vertices.Length).OrderByDescending(i => eye[0].P[roll.Vertices[i]].Z).First();
                        var a = eye[0].P[roll.Vertices[k]] - c;
                        var spin = Vector3.Cross(a, new Vector3(roll.Offsets[3 * k], roll.Offsets[3 * k + 1], roll.Offsets[3 * k + 2])) / a.LengthSquared();      // the game adds shapes up, so this is a straight line too
                        for (int v = 0; v < many; v++) if (rigid[v] == 1) s.Offsets[v] = D(Vector3.Cross(spin, p.P[v] - centre[v]));
                    }
                    if (s.Offsets.Count == 0) continue;
                    list.Add(s); used.Add(name);
                }
            }
            return used.Count;
        }
        private static readonly HashSet<uint> Lids = new HashSet<uint>(new[] { "blink_l", "blink_r", "upperlidraiser_l", "upperlidraiser_r", "lowerlidraiser_l", "lowerlidraiser_r", "cheekraise_l", "cheekraise_r", "eyes_down_mlkteq", "lids_lookup_afqhkbq" }.Select(HmCore.HashName));

        private static IEnumerable<(int At, float Weight)> Near(Vector3[] of, Vector3 p, int many) =>
            Enumerable.Range(0, of.Length).Select(i => (I: i, D: Vector3.DistanceSquared(of[i], p))).OrderBy(x => x.D).Take(many).Select(x => (x.I, 1 / (x.D + 1e-9f)));

        /// <summary>The middle of the ball these points are on, also when they are only its front.</summary>
        private static Vector3 Ball(Vector3[] p, Vector3 or)
        {
            // |p|^2 = 2 c.p + k, by least squares about the points' own middle
            var m = p.Aggregate((a, b) => a + b) / p.Length;
            var a4 = new double[4, 5];
            foreach (var q in p)
            {
                var d = q - m; double[] row = { 2 * d.X, 2 * d.Y, 2 * d.Z, 1, d.LengthSquared() };
                for (int i = 0; i < 4; i++) for (int j = 0; j < 5; j++) a4[i, j] += row[i] * row[j];
            }
            for (int c = 0; c < 4; c++)
            {
                int at = c;
                for (int r = c + 1; r < 4; r++) if (Math.Abs(a4[r, c]) > Math.Abs(a4[at, c])) at = r;
                if (Math.Abs(a4[at, c]) < 1e-18) return or;
                if (at != c) for (int k = 0; k < 5; k++) (a4[c, k], a4[at, k]) = (a4[at, k], a4[c, k]);
                for (int r = 0; r < 4; r++) if (r != c) { double f = a4[r, c] / a4[c, c]; for (int k = c; k < 5; k++) a4[r, k] -= f * a4[c, k]; }
            }
            var o = m + new Vector3((float)(a4[0, 4] / a4[0, 0]), (float)(a4[1, 4] / a4[1, 1]), (float)(a4[2, 4] / a4[2, 2]));
            float size = p.Max(q => Vector3.Distance(q, m));
            return Vector3.Distance(o, or) < 1.5f * size ? o : or;
        }

        private static readonly uint UpperLip = HmCore.HashName("upperlipraise"), UpperLipL = HmCore.HashName("upperlipraise_l"), UpperLipR = HmCore.HashName("upperlipraise_r");

        private static float Closest(Vector3 p, Vector3 a, Vector3 b, Vector3 c, out float u, out float v)
        {
            Vector3 ab = b - a, ac = c - a, ap = p - a;
            float d1 = Vector3.Dot(ab, ap), d2 = Vector3.Dot(ac, ap);
            if (d1 <= 0 && d2 <= 0) { u = v = 0; return ap.LengthSquared(); }
            var bp = p - b; float d3 = Vector3.Dot(ab, bp), d4 = Vector3.Dot(ac, bp);
            if (d3 >= 0 && d4 <= d3) { u = 1; v = 0; return bp.LengthSquared(); }
            float vc = d1 * d4 - d3 * d2;
            if (vc <= 0 && d1 >= 0 && d3 <= 0) { u = d1 / (d1 - d3); v = 0; return (ap - u * ab).LengthSquared(); }
            var cp = p - c; float d5 = Vector3.Dot(ab, cp), d6 = Vector3.Dot(ac, cp);
            if (d6 >= 0 && d5 <= d6) { u = 0; v = 1; return cp.LengthSquared(); }
            float vb = d5 * d2 - d1 * d6;
            if (vb <= 0 && d2 >= 0 && d6 <= 0) { u = 0; v = d2 / (d2 - d6); return (ap - v * ac).LengthSquared(); }
            float va = d3 * d6 - d5 * d4;
            if (va <= 0 && d4 - d3 >= 0 && d5 - d6 >= 0) { v = (d4 - d3) / (d4 - d3 + (d5 - d6)); u = 1 - v; return (p - (b + v * (c - b))).LengthSquared(); }
            float k = va + vb + vc;
            if (Math.Abs(k) < 1e-30f) { u = v = 0; return ap.LengthSquared(); }
            u = vb / k; v = vc / k;
            return (ap - u * ab - v * ac).LengthSquared();
        }

        // ------------------------------------------------------------------ for the converter and the preview

        /// <summary>The model file again, now on the avatar's skeleton: goes through the normal conversion.</summary>
        /// <summary>Only the vertices that the triangles still use.</summary>
        private static SourcePart Fewer(Fitted f, RigBody body)
        {
            var s = f.From.Source;
            var keep = f.Tris.Distinct().OrderBy(v => v).ToArray(); var to = new Dictionary<int, int>();
            foreach (int v in keep) to[v] = to.Count;
            List<T> Of<T>(List<T> l) => l == null ? null : l.Count < f.P.Length ? new List<T>() : keep.Select(v => l[v]).ToList();
            return new SourcePart
            {
                Name = s.Name, Material = s.Material, P = keep.Select(v => D(f.P[v])).ToList(), N = keep.Select(v => D(f.N[v])).ToList(), U = Of(s.U), U1 = s.U1?.Count > 0 ? Of(s.U1) : null, Colour = s.Colour?.Count > 0 ? Of(s.Colour) : null,
                Tris = Enumerable.Range(0, f.Tris.Length / 3).Select(t => new[] { to[f.Tris[3 * t]], to[f.Tris[3 * t + 1]], to[f.Tris[3 * t + 2]] }).ToList(),
                Skin = new SourceSkin { Names = body.Skeleton.Joints.Select(j => j.Name).ToList(), J = keep.Select(v => f.J.Skip(4 * v).Take(4).ToArray()).ToList(), W = keep.Select(v => f.W.Skip(4 * v).Take(4).Select(w => (double)w).ToArray()).ToList() },
                Shapes = f.Shapes.Count == 0 ? null : f.Shapes.Select(x => { var q = new SourceShape { Name = x.Text }; for (int k = 0; k < x.Vertices.Length; k++) if (to.TryGetValue(x.Vertices[k], out int v)) q.Offsets[v] = new V3(x.Offsets[3 * k], x.Offsets[3 * k + 1], x.Offsets[3 * k + 2]); return q; }).ToList(),
            };
        }

        public SourceDoc ToSource(List<Fitted> parts)
        {
            var body = RigBody.Of(Female);
            var made = new List<SourcePart>();
            foreach (var f in parts)
            {
                var s = f.From.Source; int n = f.P.Length;
                if (f.Tris != null && f.Tris != f.From.Tris) { made.Add(Fewer(f, body)); continue; }
                made.Add(new SourcePart
                {
                    Name = s.Name, Material = s.Material, P = f.P.Select(D).ToList(), N = f.N.Select(D).ToList(), U = s.U, U1 = s.U1, Colour = s.Colour, Tris = s.Tris,
                    Skin = new SourceSkin { Names = body.Skeleton.Joints.Select(j => j.Name).ToList(), J = Enumerable.Range(0, n).Select(v => f.J.Skip(4 * v).Take(4).ToArray()).ToList(), W = Enumerable.Range(0, n).Select(v => new double[] { f.W[4 * v], f.W[4 * v + 1], f.W[4 * v + 2], f.W[4 * v + 3] }).ToList() },
                    Shapes = f.Shapes.Count == 0 ? null : f.Shapes.Select(x => { var q = new SourceShape { Name = x.Text }; for (int k = 0; k < x.Vertices.Length; k++) q.Offsets[x.Vertices[k]] = new V3(x.Offsets[3 * k], x.Offsets[3 * k + 1], x.Offsets[3 * k + 2]); return q; }).ToList(),
                });
            }
            return new SourceDoc
            {
                Format = "Rig", Generator = Doc.Generator, Images = Doc.Images, Materials = Doc.Materials, DefaultFlipV = Doc.DefaultFlipV, Collect = _ => made,
                Notes = Doc.Notes.Where(n => !n.StartsWith("skin weights read", StringComparison.Ordinal) && !n.StartsWith("the skeleton is ", StringComparison.Ordinal)).ToList(), JointNames = body.Skeleton.Joints.Select(j => j.Name).ToList(), SkeletonKey = body.Skeleton.Key, SkeletonJoints = body.Skeleton.Joints.Count, Skeleton = body.Skeleton,
            };
        }
    }
}
