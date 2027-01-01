#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Numerics;
using System.Text.RegularExpressions;
using Nautilus2027.Formats.Home;

namespace Nautilus2027.Formats
{
    internal enum AvatarSurface { Cloth, HeadSkin, BodySkin, Eye, Teeth, Lashes, EyeCover, Hair, FacialHair }

    /// <summary>One mesh of the avatar: as in its MDL, plus where its vertices are for the settings last given to AvatarModel.Pose.</summary>
    internal sealed class AvatarMesh
    {
        public AvatarSurface Surface;
        public bool OnFaceSkeleton;
        public Vector3[] RestP, RestN, P, N;
        public Vector3[] StillP, StillN, MovingP, MovingN;      // P and N are one of these pairs: a moving picture doesn't disturb a still one
        public Vector2[] UV;
        public int[] Tris, J;
        public float[] W;
        public List<HmBlendShape> Shapes;
        public int[] Weld;                       // first vertex at the same place, for smooth normals
        public Vector3[] RestSmooth;
        public AvatarTexture Colour, Normal, Alpha;
        public bool CutOut;                      // hair and lashes: the colour texture's alpha has holes
        public AvatarTexture Glow;               // lit by itself
        public AvatarTexture Specular;           // how much it shines, and in which colour
        public bool Reflects;
        public bool OnlyGlows, Glass, OneSided;
        public AvatarBlend Blend;                // clothing: how it is laid over what is behind it
        public float AlphaRef = 0.5f;
        public int EdgeU = 1, EdgeV = 1;         // what is outside the texture: 1 repeats, 2 mirrors, 3 - 5 the edge goes on
        public UvAnimation Animation;            // null = the texture stands still
        public int[] Near;                       // facial hair: the skin vertices under each vertex, with weights
        public float[] NearW;
        public AvatarSource From;                // only while a suit is made (AvatarSuit.cs)
    }

    /// <summary>
    /// The avatar in 3D from the game's own files: head, hair, hands and clothing models, their blend shapes and skinning, the body
    /// and face skeletons, and the standing pose. Files come from dependencies\avatar\body\male and \female; worn items come from the
    /// user's own unpacked objects when a folder is set, with the default item standing in for any that aren't there.
    /// </summary>
    internal sealed partial class AvatarModel
    {
        public static string BodyFolder(bool female) => Path.Combine(AvatarClothing.DataFolder, "body", female ? "female" : "male");
        public static bool Available(bool female) => Directory.Exists(BodyFolder(female)) && Directory.EnumerateFiles(BodyFolder(female), "*_HEAD_LOD1.MDL").Any();

        public readonly bool Female;
        public readonly AvatarSkin Skin;
        public List<AvatarMesh> Meshes = new List<AvatarMesh>();
        /// <summary>Worn items drawn with a stand-in because their own model wasn't found.</summary>
        public List<string> StandIns = new List<string>();
        /// <summary>Worn items still on their way (Formats\HomeItems.cs).</summary>
        public List<string> Coming = new List<string>();
        /// <summary>Middle of the face, and top and bottom of the avatar, after Pose.</summary>
        public Vector3 FaceCentre;
        /// <summary>How big the body is made, 1 = as in Home.</summary>
        public float Size = 1;
        public float Top, Bottom;

        private readonly string _folder;
        private readonly ISource _here;
        private readonly Skel _body, _face;
        private readonly HmAnimClip _stand;
        private readonly List<AvatarMesh> _head;
        private readonly Dictionary<string, List<AvatarMesh>> _defaults = new Dictionary<string, List<AvatarMesh>>();
        private readonly Dictionary<string, List<AvatarMesh>> _items = new Dictionary<string, List<AvatarMesh>>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, AvatarTexture> _textures = new Dictionary<string, AvatarTexture>(StringComparer.OrdinalIgnoreCase);
        private string _dressed, _loading = "";     // _loading: the item whose textures are being read; "" = the body folder

        private static readonly uint HeadJoint = HmCore.HashName("head");

        // ------------------------------------------------------------------ skeletons

        private sealed class Skel
        {
            public readonly HmSkeletonFile File;
            public readonly Matrix4x4[] InverseBind, World, Palette;
            private readonly Vector3[] _scale;

            public Skel(string path)
            {
                File = HmSkeleton.Read(System.IO.File.ReadAllBytes(path));
                int n = File.Joints.Count;
                InverseBind = HmSkeleton.BindWorld(File).Select(m => { Matrix4x4.Invert(M(m), out var i); return i; }).ToArray();
                World = new Matrix4x4[n]; Palette = new Matrix4x4[n]; _scale = new Vector3[n];
            }

            internal static Matrix4x4 M(double[] m) => new Matrix4x4((float)m[0], (float)m[1], (float)m[2], 0, (float)m[4], (float)m[5], (float)m[6], 0, (float)m[8], (float)m[9], (float)m[10], 0, (float)m[12], (float)m[13], (float)m[14], 1);

            /// <summary>Joint by joint, parents first: its pose (or rest pose) on top of its parent; <paramref name="shared"/> gives joints another skeleton already placed.</summary>
            public void Pose(Func<uint, AvatarRig.JointPose?> pose, Func<uint, Matrix4x4?> shared, Matrix4x4 root, AvatarExtras.Effect effect = null)
            {
                var size = effect == null ? null : Sizes(effect);
                for (int i = 0; i < File.Joints.Count; i++)
                {
                    var j = File.Joints[i];
                    var p = pose(j.Hash) ?? default;
                    var q = p.Q ?? new Quaternion((float)j.Q[0], (float)j.Q[1], (float)j.Q[2], (float)j.Q[3]);
                    var t = p.T ?? new Vector3((float)j.T[0], (float)j.T[1], (float)j.T[2]);
                    var s = p.S ?? new Vector3((float)j.S[0], (float)j.S[1], (float)j.S[2]);
                    if (size != null && size[i] != 0)
                    {
                        s = new Vector3(size[i]);
                        if (File.IndexOf(Feet[0]) == i || File.IndexOf(Feet[1]) == i) t *= 1 - 0.22f * (size[i] - 1);     // up the leg as it grows, so the sole stays on the floor
                    }
                    _scale[i] = s;
                    var given = shared?.Invoke(j.Hash);
                    if (given != null) World[i] = given.Value;
                    else
                    {
                        var m = Matrix4x4.CreateScale(s) * Matrix4x4.CreateFromQuaternion(Quaternion.Normalize(q));
                        if (j.Parent >= 0 && (j.Flags & 1) != 0)     // this joint doesn't take on its parent's scale
                        {
                            var u = _scale[j.Parent];
                            m *= Matrix4x4.CreateScale(u.X == 0 ? 1 : 1 / u.X, u.Y == 0 ? 1 : 1 / u.Y, u.Z == 0 ? 1 : 1 / u.Z);
                        }
                        m.Translation = t;
                        World[i] = m * (j.Parent >= 0 ? World[j.Parent] : root);
                    }
                    Palette[i] = InverseBind[i] * World[i];
                }
            }

            private static readonly uint[] Feet = { HmCore.HashName("leftfoot"), HmCore.HashName("rightfoot") }, Hands = { HmCore.HashName("lefthand"), HmCore.HashName("righthand") };

            /// <summary>The size of each joint of the feet and hands as the EBOOT sets it: the joint itself and the ones after it (3 and 21 in all). 0 = leave it.</summary>
            private float[] Sizes(AvatarExtras.Effect e)
            {
                if (e.FootLeft == 1 && e.FootRight == 1 && e.HandLeft == 1 && e.HandRight == 1) return null;
                var o = new float[File.Joints.Count];
                void Put(uint joint, int many, float size) { int i = File.IndexOf(joint); if (i < 0) return; for (int k = i; k < i + many && k < o.Length; k++) o[k] = size; }
                Put(Feet[0], 3, e.FootLeft); Put(Feet[1], 3, e.FootRight); Put(Hands[0], 21, e.HandLeft); Put(Hands[1], 21, e.HandRight);
                return o;
            }

            public Matrix4x4? WorldOf(uint hash) { int i = File.IndexOf(hash); return i < 0 ? (Matrix4x4?)null : World[i]; }
        }

        /// <summary>
        /// Moves a model made for another skeleton (an older face skeleton, the other body ...) onto this avatar's: every vertex goes from its
        /// joint there to the same joint here, or to the nearest one above it that is here too.
        /// </summary>
        private sealed class Refit
        {
            public Skel To;
            public bool Face;
            private int[] _joint;                    // null: same joints in the same order
            public bool Same => _joint == null;
            private Matrix4x4[] _move;

            private static readonly Dictionary<uint, HmSkeletonFile> Known = new Dictionary<uint, HmSkeletonFile>();
            private static bool _read;

            private static HmSkeletonFile Find(uint key)
            {
                lock (Known)
                {
                    if (!_read)
                    {
                        _read = true;
                        foreach (string dir in new[] { Path.Combine(AppContext.BaseDirectory, "dependencies", "skeleton_profiles"), BodyFolder(false), BodyFolder(true) })
                            if (Directory.Exists(dir))
                                foreach (string f in Directory.EnumerateFiles(dir, "*.skn", new EnumerationOptions { MatchCasing = MatchCasing.CaseInsensitive }))
                                    try { var s = HmSkeleton.Read(File.ReadAllBytes(f)); if (!Known.ContainsKey(s.Key)) Known[s.Key] = s; } catch (Exception ex) when (ex is IOException || ex is InvalidDataException) { }
                    }
                    return Known.TryGetValue(key, out var k) ? k : null;
                }
            }

            public static Refit For(uint key, Skel body, Skel face, bool head, int joints, out string note)
            {
                note = null;
                if (key == body.File.Key) return new Refit { To = body };
                if (key == face.File.Key) return new Refit { To = face, Face = true };
                var from = Find(key);
                if (from == null)
                {
                    if (key != 0) note = "it is made for a skeleton that isn't known";
                    bool onFace = head && joints <= face.File.Joints.Count;
                    return new Refit { To = onFace ? face : body, Face = onFace };
                }
                foreach (var s in new[] { body, face })
                    if (AvatarFit.Make(key, s.File.Key, out var other, out var fitted)) return new Refit { To = s, Face = s == face, _joint = other, _move = fitted };
                int Shared(Skel s) => from.Joints.Count(j => s.File.IndexOf(j.Hash) >= 0);
                bool isFace = Shared(face) > Shared(body);
                var to = isFace ? face : body;
                var r = new Refit { To = to, Face = isFace, _joint = new int[from.Joints.Count], _move = new Matrix4x4[from.Joints.Count] };
                var there = HmSkeleton.BindWorld(from).Select(Skel.M).ToArray();
                var here = to.InverseBind.Select(m => { Matrix4x4.Invert(m, out var i); return i; }).ToArray();
                bool byName = Shared(to) * 2 >= from.Joints.Count;      // the oldest skeletons have other names: go by where the joints are
                for (int i = 0; i < r._joint.Length; i++)
                {
                    int at = -1;
                    if (byName) for (int j = i; j >= 0 && at < 0; j = from.Joints[j].Parent) at = to.File.IndexOf(from.Joints[j].Hash);
                    if (at < 0) at = Enumerable.Range(0, here.Length).OrderBy(k => Vector3.DistanceSquared(here[k].Translation, there[i].Translation)).First();
                    r._joint[i] = at;
                    Matrix4x4.Invert(there[i], out var inverse);
                    // same place and only another way of naming the axes: leave the vertices where they are
                    r._move[i] = byName && to.File.Joints[at].Hash == from.Joints[i].Hash ? inverse * here[at] : Matrix4x4.CreateTranslation(here[at].Translation - there[i].Translation);
                }
                return r;
            }

            /// <summary>A part without skinning goes along with one joint: the head for what is worn there, otherwise the one nearest to its middle.</summary>
            public void Pin(AvatarMesh m, bool head)
            {
                int at = head ? To.File.IndexOf(HeadJoint) : -1;
                if (at < 0)
                {
                    var middle = m.RestP.Aggregate(Vector3.Zero, (a, b) => a + b) / Math.Max(1, m.RestP.Length);
                    at = Enumerable.Range(0, To.InverseBind.Length).OrderBy(k => Vector3.Transform(middle, To.InverseBind[k]).LengthSquared()).First();
                }
                for (int k = 0; k < m.J.Length; k++) { m.J[k] = at; m.W[k] = k % 4 == 0 ? 1 : 0; }
            }

            public void Apply(AvatarMesh m)
            {
                if (_joint == null) { for (int i = 0; i < m.J.Length; i++) if (m.J[i] < 0 || m.J[i] >= To.Palette.Length) m.J[i] = 0; return; }
                foreach (var s in m.Shapes)
                    for (int i = 0; i < s.Vertices.Length; i++)
                    {
                        Vector3 by = new Vector3(s.Offsets[3 * i], s.Offsets[3 * i + 1], s.Offsets[3 * i + 2]), moved = default;
                        for (int k = 4 * s.Vertices[i]; k < 4 * s.Vertices[i] + 4; k++)
                            if (m.W[k] > 0) moved += Vector3.TransformNormal(by, _move[m.J[k] >= 0 && m.J[k] < _joint.Length ? m.J[k] : 0]) * m.W[k];
                        s.Offsets[3 * i] = moved.X; s.Offsets[3 * i + 1] = moved.Y; s.Offsets[3 * i + 2] = moved.Z;
                    }
                for (int v = 0; v < m.RestP.Length; v++)
                {
                    Vector3 p = default, n = default;
                    for (int k = 4 * v; k < 4 * v + 4; k++)
                    {
                        int j = m.J[k] >= 0 && m.J[k] < _joint.Length ? m.J[k] : 0;
                        if (m.W[k] > 0) { p += Vector3.Transform(m.RestP[v], _move[j]) * m.W[k]; if (m.RestN != null) n += Vector3.TransformNormal(m.RestN[v], _move[j]) * m.W[k]; }
                        m.J[k] = _joint[j];
                    }
                    m.RestP[v] = p;
                    if (m.RestN != null) m.RestN[v] = Unit(n);
                }
            }
        }

        // ------------------------------------------------------------------ loading

        public AvatarModel(bool female) : this(female, 1, 1, false) { }

        /// <summary>For a suit (AvatarSuit.cs): the models of a lower level of detail, with everything that is in their files.</summary>
        private AvatarModel(bool female, int lod, int headLod, bool keep)
        {
            Female = female; _lod = lod; _keep = keep;
            _folder = BodyFolder(female);
            string One(string pattern) => Directory.EnumerateFiles(_folder, pattern).OrderBy(x => x, StringComparer.OrdinalIgnoreCase).FirstOrDefault() ?? throw new FileNotFoundException($"{pattern} is missing from {_folder}");
            _face = new Skel(One("*_FACE_SKELETON.SKN"));
            _body = new Skel(Directory.EnumerateFiles(_folder, "*.SKN").First(f => f.IndexOf("_FACE_", StringComparison.OrdinalIgnoreCase) < 0));
            try { _stand = HmAnimation.Read(File.ReadAllBytes(One("*.ANI"))); } catch (Exception ex) when (ex is IOException || ex is InvalidDataException) { }

            _here = new FolderSource(_folder);
            string Level(string f, int level) { string g = Path.Combine(_folder, Path.GetFileName(f).Replace("_LOD1", "_LOD" + level)); return level > 1 && File.Exists(g) ? g : f; }
            _head = Load(_here, Path.GetFileName(Level(One("*_HEAD_LOD1.MDL"), headLod))).Concat(Load(_here, Path.GetFileName(One("*_EYECOVER_LOD1.MDL")))).Concat(Load(_here, Path.GetFileName(One("*_LASHES_LOD1.MDL")))).ToList();
            foreach (var (slot, name) in new[] { ("Hair", "*_HAIR_*_LOD1.MDL"), ("Hands", "*_HANDS_LOD1.MDL"), ("Torso", "*_TORSO_*_LOD1.MDL"), ("Legs", "*_LEGS_*_LOD1.MDL"), ("Feet", "*_FEET_*_LOD1.MDL") })
                _defaults[slot] = Load(_here, Path.GetFileName(Level(One(name), lod)));

            Skin = new AvatarSkin(_folder, female, _head.First(m => m.Surface == AvatarSurface.HeadSkin));
        }

        private interface ISource { IEnumerable<string> Names { get; } byte[] Read(string name); }

        /// <summary>Files by name. Two files in different folders can have the same name: the one whose folders fit best is meant.</summary>
        private sealed class ByName<T>
        {
            private readonly Dictionary<string, List<(string Path, T Item)>> _files = new Dictionary<string, List<(string, T)>>(StringComparer.OrdinalIgnoreCase);
            public IEnumerable<string> Paths => _files.Values.SelectMany(l => l.Select(f => f.Path));
            public void Add(string path, T item)
            {
                path = path.Replace('\\', '/');
                string leaf = Leaf(path);
                if (!_files.TryGetValue(leaf, out var l)) _files[leaf] = l = new List<(string, T)>(1);
                l.Add((path, item));
            }
            public bool Find(string path, out T item)
            {
                item = default;
                path = path.Replace('\\', '/');
                if (!_files.TryGetValue(Leaf(path), out var l)) return false;
                int Same(string a) { int n = 0; while (n < a.Length && n < path.Length && char.ToUpperInvariant(a[a.Length - 1 - n]) == char.ToUpperInvariant(path[path.Length - 1 - n])) n++; return n; }
                item = l.Count == 1 ? l[0].Item : l.OrderByDescending(f => Same(f.Path)).First().Item;
                return true;
            }
        }

        private static string Leaf(string path) => path.Substring(Math.Max(path.LastIndexOf('/'), path.LastIndexOf('\\')) + 1);

        private sealed class FolderSource : ISource
        {
            private readonly ByName<string> _files = new ByName<string>();
            public FolderSource(string folder) { foreach (string f in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)) _files.Add(Path.GetRelativePath(folder, f), f); }
            public IEnumerable<string> Names => _files.Paths;
            public byte[] Read(string name) => _files.Find(name, out string p) ? File.ReadAllBytes(p) : null;
        }

        private sealed class ZipSource : ISource, IDisposable
        {
            private readonly ZipArchive _zip;
            private readonly ByName<ZipArchiveEntry> _files = new ByName<ZipArchiveEntry>();
            public ZipSource(string path) { _zip = ZipFile.OpenRead(path); foreach (var e in _zip.Entries) if (e.Name.Length > 0) _files.Add(e.FullName, e); }
            public IEnumerable<string> Names => _files.Paths;
            public byte[] Read(string name)
            {
                if (!_files.Find(name, out var e) || e.Length > 64 * 1024 * 1024) return null;
                using (var s = e.Open()) using (var m = new MemoryStream()) { s.CopyTo(m); return m.ToArray(); }
            }
            public void Dispose() => _zip.Dispose();
        }

        private AvatarTexture Texture(ISource from, string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            string name = Path.ChangeExtension(path.Replace('\\', '/'), ".dds"), leaf = Leaf(name);      // the game always looks for a .dds
            string key = _loading + "|" + name;
            if (_textures.TryGetValue(key, out var t)) return t;
            try
            {
                byte[] b = from.Read(name) ?? from.Read(Path.ChangeExtension(name, null) + "_lod1.dds") ?? _here.Read(name);
                if (_loading.Length > 0) ItemSteps.Say(_loading, b == null ? $"texture {leaf} isn't in the item" : "loading texture " + leaf);
                if (b != null && Dds.LooksLikeDds(b)) t = new AvatarTexture(Dds.Decode(b));
            }
            catch (Exception ex) when (ex is InvalidDataException || ex is NotSupportedException || ex is IOException || ex is ArgumentException || ex is IndexOutOfRangeException) { }
            return _textures[key] = t;
        }

        /// <summary>All meshes of a model file, ready to pose; textures by name from the same place or the body folder.</summary>
        private List<AvatarMesh> Load(ISource from, string file, List<AvatarOverride> given = null, bool head = false)
        {
            byte[] d = from.Read(file);
            bool old = LegacyMdl04Reader.LooksLike(d);
            var model = old ? LegacyMdl04Reader.Read(d, out _) : HmCore.ReadMdl(d);
            var list = new List<AvatarMesh>();
            if (model == null) return list;
            var skins = model.Meshes.Select(HmSkinning.Decode).ToList();
            var fit = Refit.For(model.Skeleton, _body, _face, head, skins.Where(s => s != null).SelectMany(s => s.Value.J).DefaultIfEmpty(0).Max() + 1, out string note);
            if (note != null && skins.Any(s => s != null)) { DebugLog.Write("Avatar preview", $"{Leaf(file)}: {note} (0x{model.Skeleton:x8})"); if (_loading.Length > 0) ItemSteps.Say(_loading, $"{Leaf(file)}: {note}, so it may sit wrong"); }
            bool face = fit.Face;
            string upper = Leaf(file).ToUpperInvariant();
            var put = Match(model, given ?? Overrides(from, file), file);
            int level = Regex.Match(upper, "_LOD(\\d)\\.MDL$") is { Success: true } lm ? lm.Groups[1].Value[0] - '0' : 1;

            for (int i = 0; i < model.Meshes.Count; i++)
            {
                var me = model.Meshes[i];
                var p = HmCore.MeshAttribute(me, HmCore.HPosition);
                var n = HmCore.MeshAttribute(me, HmCore.HNormal);
                var uv = HmCore.MeshAttribute(me, HmCore.HTexCoord);
                var skin = skins[i];
                if (p == null) continue;
                int count = p.Count;
                var m = new AvatarMesh
                {
                    OnFaceSkeleton = face,
                    RestP = p.Select(v => new Vector3((float)v[0], (float)v[1], (float)v[2])).ToArray(),
                    UV = uv != null ? uv.Select(v => new Vector2((float)v[0], (float)v[1])).ToArray() : new Vector2[count],
                    Tris = HmCore.DecodeTriangles(me.Indices, me.Prim).SelectMany(t => t).ToArray(),
                    J = skin?.J ?? new int[4 * count],
                    W = skin?.W ?? new float[4 * count],
                    Shapes = old ? new List<HmBlendShape>() : HmBlendShapes.Read(d, i),
                    P = new Vector3[count],
                    N = new Vector3[count],
                };
                if (m.Tris.Any(t => t >= count)) continue;
                if (!face) m.Shapes.AddRange(AvatarBust.Make(m.RestP, m.Shapes, model.Skeleton == AvatarFit.WomanBody || Female && model.Skeleton != AvatarFit.ManBody, me.Material >= 0 && me.Material < model.Materials.Count && model.Materials[me.Material].Type == AvatarMaterial.SkinType).ToList());
                m.StillP = m.P; m.StillN = m.N;
                m.RestN = n?.Select(v => Unit(new Vector3((float)v[0], (float)v[1], (float)v[2]))).ToArray();
                if (skin == null) fit.Pin(m, head); else fit.Apply(m);
                m.Weld = Weld(m.RestP);
                m.RestSmooth = Smooth(m.RestP, m.Tris, m.Weld);
                m.RestN = m.RestN ?? m.RestSmooth;

                var mat = me.Material >= 0 && me.Material < model.Materials.Count ? model.Materials[me.Material] : null;
                int index = me.Material;
                string FileFor(uint slot, string ending)
                {
                    if (put.TryGetValue((index, slot), out var g) && g.File != null) return g.File;
                    var own = mat?.Textures.FirstOrDefault(t => t.Slot == slot);
                    // a slot this program doesn't know: go by the file's name
                    return (own ?? mat?.Textures.FirstOrDefault(t => HmCore.NameOf(t.Slot).StartsWith("0x", StringComparison.Ordinal) && t.Filename.EndsWith(ending, StringComparison.OrdinalIgnoreCase)))?.Filename;
                }
                string colour = FileFor(AvatarMaterial.Colour, "_C.DDS"), normal = FileFor(AvatarMaterial.Normal, "_N.DDS"), alpha = FileFor(AvatarMaterial.Alpha, "_A.DDS"), glow = FileFor(AvatarMaterial.Emissive, "_E.DDS");
                string painted = put.TryGetValue((index, AvatarMaterial.Colour), out var made) ? made.Generated ?? "" : "";      // by the game: the skin
                string c = (colour ?? "").ToUpperInvariant();
                bool hair = mat != null && mat.Type == AvatarMaterial.HairType, isSkin = mat != null && mat.Type == AvatarMaterial.SkinType;
                m.Surface = upper.Contains("LASHES") ? AvatarSurface.Lashes : upper.Contains("EYECOVER") || c.Contains("GENERIC01_EYE_COVER") ? AvatarSurface.EyeCover
                    : c.Contains("SKIN_HEAD") || painted.IndexOf("HeadColour", StringComparison.OrdinalIgnoreCase) >= 0 ? AvatarSurface.HeadSkin
                    : c.Contains("SKIN_BODY") || painted.IndexOf("BodyColour", StringComparison.OrdinalIgnoreCase) >= 0 || (isSkin && !face) ? AvatarSurface.BodySkin
                    : c.Contains("TEETH") ? AvatarSurface.Teeth : face && Regex.IsMatch(c, "GENERIC01_EYE_") || mat != null && mat.Instance == EyeGroup ? AvatarSurface.Eye
                    : hair ? Regex.IsMatch(upper + c, "FACIALHAIR|FACEHAIR|FACIAL_HAIR|BEARD|MOUSTACHE|GOATEE|STUBBLE") ? AvatarSurface.FacialHair : AvatarSurface.Hair : AvatarSurface.Cloth;
                AvatarTexture Bare() => Texture(_here, (Female ? "FEMALE" : "MALE") + "01_SKIN_BODY_WHITE_C.DDS");
                m.Colour = m.Surface == AvatarSurface.BodySkin && painted.Length > 0 ? Bare() : Texture(from, colour) ?? (m.Surface == AvatarSurface.BodySkin ? Bare() : null);
                m.Normal = m.Surface == AvatarSurface.Eye || m.Surface == AvatarSurface.EyeCover || m.Surface == AvatarSurface.Lashes ? null : Texture(from, normal);
                m.Alpha = Texture(from, alpha);
                m.Animation = UvAnimation.From(mat?.Extra);
                var main = mat?.Textures.FirstOrDefault(t => t.Slot == (mat.Type == AvatarMaterial.EmissiveType ? AvatarMaterial.Emissive : AvatarMaterial.Colour));
                if (main != null) { m.EdgeU = (int)(main.WrapBits & 7); m.EdgeV = (int)(main.WrapBits >> 3 & 7); }
                if (m.Surface == AvatarSurface.Cloth && mat != null)
                {
                    // the material says how the texture's alpha is used; an opaque one has none, whatever is in the picture
                    m.Blend = AvatarMaterial.BlendOf(mat);
                    m.AlphaRef = mat.AlphaRef > 1 ? mat.AlphaRef / 255 : mat.AlphaRef;
                    m.OneSided = (mat.Flags & 8) != 0;
                    m.Glass = AvatarMaterial.IsGlass(mat.Type);
                    m.Glow = Texture(from, glow);
                    m.OnlyGlows = mat.Type == AvatarMaterial.EmissiveType;
                    if (m.OnlyGlows && m.Glow == null) m.Glow = m.Colour;
                    m.Specular = Texture(from, FileFor(AvatarMaterial.Specular, "_S.DDS"));
                    m.Reflects = AvatarMaterial.Reflects(mat);
                }
                if (_keep) { m.From = Keep(from, me, mat, level, !old && skin != null && fit.Same, slot => FileFor(slot, "?")); m.From.Painted = painted; }
                if (m.Surface != AvatarSurface.Cloth || mat == null) m.CutOut = m.Colour != null && m.Colour.HasHoles && m.Surface != AvatarSurface.HeadSkin && m.Surface != AvatarSurface.BodySkin && m.Surface != AvatarSurface.Eye;
                list.Add(m);
            }
            return list;
        }

        /// <summary>For items without a usable OBJECT.XML: RESOURCES.XML names textures "model.type.shadingGroup.map".</summary>
        private static List<AvatarOverride> Overrides(ISource from, string mdl)
        {
            var d = new List<AvatarOverride>();
            byte[] xml = from.Read("RESOURCES.XML");
            if (xml == null) return d;
            mdl = Leaf(mdl);
            string stem = Regex.Replace(Path.GetFileNameWithoutExtension(mdl), "_LOD\\d$", "", RegexOptions.IgnoreCase);
            var root = SafeXml.Parse(SafeXml.ReadText(xml), "RESOURCES.XML", new List<string>())?.Root;
            if (root == null) return d;
            string model = null;
            foreach (var e in root.Descendants().Where(x => x.Name.LocalName == "model" && x.Attribute("name") != null && x.Attribute("file") != null))
                if (Leaf(e.Attribute("file").Value).Equals(mdl, StringComparison.OrdinalIgnoreCase)) model = Regex.Replace(e.Attribute("name").Value, "\\.lod\\d$", "", RegexOptions.IgnoreCase);
            foreach (var e in root.Descendants().Where(x => x.Name.LocalName == "texture" && x.Attribute("name") != null && x.Attribute("file") != null))
            {
                string name = e.Attribute("name").Value;
                var p = name.Split('.');
                if (p.Length < 3 || !new[] { model, stem }.Any(x => x != null && name.StartsWith(x + ".", StringComparison.OrdinalIgnoreCase))) continue;
                d.Add(new AvatarOverride { Type = p.Length > 3 ? HmCore.HashName(p[p.Length - 3]) : 0, Group = HmCore.HashName(p[p.Length - 2]), Slot = HmCore.HashName(p[p.Length - 1]), File = e.Attribute("file").Value });
            }
            return d;
        }

        /// <summary>
        /// What OBJECT.XML says the item is made of: each model's most detailed file and the textures its materials get, by way of the
        /// names in RESOURCES.XML. Null when the two files don't say.
        /// </summary>
        private static List<(string File, List<AvatarOverride> Maps, bool Head)> Parts(ISource from, out string type, int level = 1)
        {
            type = null;
            byte[] ob = from.Read("OBJECT.XML"), rb = from.Read("RESOURCES.XML");
            if (ob == null || rb == null) return null;
            var od = SafeXml.Parse(SafeXml.ReadText(ob), "OBJECT.XML", new List<string>())?.Root; var rd = SafeXml.Parse(SafeXml.ReadText(rb), "RESOURCES.XML", new List<string>())?.Root;
            if (od == null || rd == null) return null;
            // a model and a texture may have the same name
            var models = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); var textures = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in rd.Descendants())
            {
                string name = e.Attribute("name")?.Value.Trim(), file = e.Attribute("file")?.Value.Trim();
                if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(file)) continue;
                var into = e.Name.LocalName.Equals("texture", StringComparison.OrdinalIgnoreCase) || (!e.Name.LocalName.Equals("model", StringComparison.OrdinalIgnoreCase) && file.EndsWith(".dds", StringComparison.OrdinalIgnoreCase)) ? textures : models;
                into.TryAdd(name, file);
            }
            string Text(System.Xml.Linq.XElement e, string child) => e.Elements().FirstOrDefault(x => x.Name.LocalName == child)?.Value.Trim();
            var parts = new List<(string, List<AvatarOverride>, bool)>();
            type = od.Descendants().Where(x => x.Name.LocalName == "clothing").Select(x => Text(x, "type")).FirstOrDefault(t => !string.IsNullOrEmpty(t));
            foreach (var clothing in od.Descendants().Where(x => x.Name.LocalName == "clothing"))
                foreach (var model in clothing.Descendants().Where(x => x.Name.LocalName == "model"))
                {
                    var lods = model.Elements().FirstOrDefault(x => x.Name.LocalName == "lods");
                    string file = lods?.Elements().OrderBy(x => LevelOrder(x.Name.LocalName, level)).ThenBy(x => x.Name.LocalName, StringComparer.Ordinal).Select(x => models.TryGetValue(x.Value.Trim(), out var f) ? f : null).FirstOrDefault(f => f != null && from.Read(f) != null);
                    if (file == null) continue;
                    var maps = new List<AvatarOverride>();
                    foreach (var mat in model.Descendants().Where(x => x.Name.LocalName == "material"))
                        foreach (var map in mat.Descendants().Where(x => x.Name.LocalName == "map"))
                        {
                            string name = Text(map, "name"), source = Text(map, "source"), format = Text(map, "format");
                            if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(source)) continue;
                            var o = new AvatarOverride { Type = HmCore.HashName(Text(mat, "type")), Group = HmCore.HashName(Text(mat, "shadingGroup")), Slot = HmCore.HashName(name) };
                            if (string.Equals(format, "generated", StringComparison.OrdinalIgnoreCase)) o.Generated = source;
                            else if (textures.TryGetValue(source, out var f)) o.File = f;
                            else continue;      // the model keeps its own texture
                            maps.Add(o);
                        }
                    string on = Text(model, "skeleton") ?? "";
                    parts.Add((file, maps, on.IndexOf("head", StringComparison.OrdinalIgnoreCase) >= 0 || (on.Length == 0 && AvatarClothing.PlacesOf(null, Text(clothing, "type"), null).All(AvatarClothing.OnHead))));
                }
            return parts.Count > 0 ? parts : null;
        }

        /// <summary>
        /// Which material each texture goes to. As in the game (Model::FindTexture), it is the first material of that type and shading
        /// group that has such a map; when there is none, the texture isn't used and the model keeps the one it came with.
        /// </summary>
        private static Dictionary<(int Material, uint Slot), AvatarOverride> Match(HmModel model, List<AvatarOverride> maps, string file)
        {
            var d = new Dictionary<(int, uint), AvatarOverride>();
            foreach (var o in maps)
            {
                int at = model.Materials.FindIndex(m => (o.Type == 0 || m.Type == o.Type) && (o.Group == 0 || m.Instance == o.Group) && m.Textures.Any(t => t.Slot == o.Slot));
                if (at >= 0) d[(at, o.Slot)] = o;
                else DebugLog.Write("Avatar preview", $"{Leaf(file)}: no material {HmCore.NameOf(o.Type)} / {HmCore.NameOf(o.Group)} with a {HmCore.NameOf(o.Slot)} for {o.Generated ?? Leaf(o.File)}");
            }
            return d;
        }

        // ------------------------------------------------------------------ clothing

        /// <summary>Folder with the user's unpacked objects (sub-folders or zips named with the item's UUID), or null.</summary>
        public static string ObjectsFolder { get => _objects; set { lock (IndexGate) { _objects = value; _index = null; _look++; } } }
        /// <summary>Items that weren't there may be there now.</summary>
        public static void LookAgain() { lock (IndexGate) _look++; }
        private static string _objects;
        private static int _look;       // counts up each time a folder is chosen, so models look again
        private int _looked;
        private static readonly object IndexGate = new object();
        private static Dictionary<string, string> _index;

        /// <summary>Items found in the objects folder: UUID -> folder or zip. Looks two folders deep.</summary>
        public static Dictionary<string, string> ObjectIndex()
        {
            lock (IndexGate)
            {
                if (_index != null) return _index;
                var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                void Scan(string dir, int depth)
                {
                    try
                    {
                        foreach (string e in Directory.EnumerateFileSystemEntries(dir))
                        {
                            bool folder = Directory.Exists(e);
                            var m = Regex.Match(Path.GetFileName(e), "([0-9A-F]{8}-){3}[0-9A-F]{8}", RegexOptions.IgnoreCase);
                            // the game's own items are 00000000-00000000-00000000-XXXXXXXX, often shortened to the last part
                            var brief = m.Success ? null : Regex.Match(Path.GetFileName(e), "^[0-9A-F]{8}(?=_T\\d+|\\.zip$|$)", RegexOptions.IgnoreCase);
                            if ((m.Success || brief.Success) && (folder || e.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))) d[m.Success ? m.Value : "00000000-00000000-00000000-" + brief.Value] = e;
                            else if (folder && depth > 0) Scan(e, depth - 1);
                        }
                    }
                    catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
                }
                if (!string.IsNullOrEmpty(_objects) && Directory.Exists(_objects)) Scan(_objects, 2);
                return _index = d;
            }
        }

        private void Forget()
        {
            _items.Clear();
            foreach (string k in _textures.Keys.Where(k => k[0] != '|').ToList()) _textures.Remove(k);
        }

        private List<AvatarMesh> Item(string id, out bool coming)
        {
            coming = false;
            if (_items.TryGetValue(id, out var list)) return list;
            if (_items.Count > 60) Forget();
            list = null;
            if (!ObjectIndex().TryGetValue(id, out string path)) path = HomeItems.Folder(id);
            if (path == null && HomeItems.Want(id)) { coming = true; return null; }
            if (path != null)
            {
                ISource src = null;
                _loading = id;
                try
                {
                    src = Directory.Exists(path) ? new FolderSource(path) : (ISource)new ZipSource(path);
                    ItemSteps.Say(id, src is ZipSource || path != HomeItems.Folder(id) ? $"mounting {path}" : "mounting the unpacked files from the temp folder");
                    ItemSteps.Say(id, "reading OBJECT.XML and RESOURCES.XML");
                    var parts = Parts(src, out string type, _lod);
                    if (type != null) _types[id] = type;
                    if (parts == null)
                    {
                        // no usable OBJECT.XML: every model in there, in its most detailed version
                        parts = src.Names.Where(n => n.EndsWith(".MDL", StringComparison.OrdinalIgnoreCase)).GroupBy(n => Regex.Replace(n, "_LOD\\d(?=\\.MDL$)", "", RegexOptions.IgnoreCase), StringComparer.OrdinalIgnoreCase)
                            .Select(g => (g.OrderBy(n => LevelOrder(Path.GetFileNameWithoutExtension(n), _lod)).ThenBy(n => n, StringComparer.OrdinalIgnoreCase).First(), (List<AvatarOverride>)null, AvatarClothing.PlacesOf(AvatarClothing.Find(id)).All(AvatarClothing.OnHead))).ToList();
                    }
                    int at = 0;
                    foreach (var (file, maps, onHead) in parts)
                    {
                        ItemSteps.Say(id, $"loading model {Leaf(file)} ({++at} of {parts.Count})");
                        try { (list = list ?? new List<AvatarMesh>()).AddRange(Load(src, file, maps, onHead)); }
                        catch (Exception ex) when (ex is InvalidDataException || ex is NotSupportedException || ex is ArgumentException || ex is NullReferenceException || ex is IndexOutOfRangeException) { DebugLog.Error("Avatar preview", file + " in " + path, ex); ItemSteps.Say(id, $"{Leaf(file)} can't be used: {ex.Message}"); }
                    }
                    if (list != null && list.Count == 0) list = null;
                    if (list == null) ItemSteps.Say(id, "there is no model in it that fits the avatar", ItemStep.Is.Failed);
                    else
                    {
                        int maps = list.SelectMany(m => new[] { m.Colour, m.Normal, m.Alpha, m.Glow, m.Specular }).Where(t => t != null).Distinct().Count();
                        ItemSteps.Say(id, $"on the avatar ({parts.Count} model{(parts.Count == 1 ? "" : "s")}, {maps} texture{(maps == 1 ? "" : "s")}, {list.Sum(m => m.Tris.Length / 3):N0} triangles{(list.Any(m => m.Animation != null) ? ", animated: " + string.Join("; ", list.Where(m => m.Animation != null).Select(m => m.Animation.ToString()).Distinct()) : "")})", ItemStep.Is.Worn);
                    }
                }
                catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException) { DebugLog.Error("Avatar preview", path, ex); ItemSteps.Say(id, ex.Message, ItemStep.Is.Failed); }
                finally { _loading = ""; (src as IDisposable)?.Dispose(); }
            }
            return _items[id] = list;
        }

        private sealed class WornItem { public string Id, Slot; public string[] Places; public List<AvatarMesh> Meshes; }      // Id null: a default item
        private readonly Dictionary<string, string> _types = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);      // the component type in each item's OBJECT.XML
        private bool _hideHead;
        private List<WornItem> _worn = new List<WornItem>();        // what the picture shows
        /// <summary>The places an item takes (Hat counts as Hair). Known for certain once its OBJECT.XML has been read.</summary>
        private string[] Covers(string id, ClothingItem item) => AvatarClothing.PlacesOf(item?.Slot, _types.TryGetValue(id ?? "", out string t) ? t : item?.Type, item?.Name);

        private void Dress(AvatarFile a)
        {
            if (_looked != _look) { _looked = _look; Forget(); }
            string now = _look + "|" + string.Join("|", a.Clothing);
            if (now == _dressed) return;
            _dressed = now;
            StandIns = new List<string>();
            Coming = new List<string>();
            var ready = new List<WornItem>();
            var coming = new List<string[]>();      // places of items on their way
            var empty = new List<string>();         // places whose item isn't there
            foreach (string id in a.Clothing)
            {
                var item = AvatarClothing.Find(id);
                string slot = item?.Slot;
                if (slot == "Race") continue;
                if (item?.Name == "Bare Hands") { ready.Add(new WornItem { Id = id, Slot = "Hands", Places = new[] { "Hands" }, Meshes = _defaults["Hands"] }); continue; }     // these are the built-in ones
                var own = Item(id, out bool onItsWay);
                if (own != null)
                {
                    foreach (var m in own) if (slot == "FacialHair" && m.Surface == AvatarSurface.Hair) m.Surface = AvatarSurface.FacialHair;
                    ready.Add(new WornItem { Id = id, Slot = slot, Places = Covers(id, item), Meshes = own });
                    continue;
                }
                (onItsWay ? Coming : StandIns).Add(item?.Name ?? id);
                if (onItsWay) coming.Add(Covers(id, item));
                else if (slot != "Hat" && !(slot == "Hair" && (item.Name.StartsWith("Shaved", StringComparison.OrdinalIgnoreCase) || item.Name.StartsWith("Bald", StringComparison.OrdinalIgnoreCase)))) empty.AddRange(Covers(id, item));
            }
            // a costume or a mask for the whole head is worn instead of what it covers, as in the game
            ready.RemoveAll(w => ready.Any(big => big != w && big.Places.Length > w.Places.Length && w.Places.Length > 0 && w.Places.All(big.Places.Contains)));

            // what was taken off for something that is still on its way stays on until that is here
            bool Covered(IEnumerable<WornItem> by, string place) => by.Any(w => w.Places.Contains(place));
            var waiting = coming.Where(places => places.Any(p => !Covered(ready, p))).SelectMany(x => x).ToList();
            var stay = _worn.Where(w => (w.Id == null || !a.Clothing.Contains(w.Id, StringComparer.OrdinalIgnoreCase)) && w.Places.Any(waiting.Contains) && w.Places.Any(p => !Covered(ready, p))).ToList();
            // trousers that came with a new top wait for it when a one-piece is still on
            var on = ready.Where(w => _worn.Any(x => x.Id == w.Id) || !w.Places.Any(p => Covered(stay, p))).Concat(stay).ToList();
            // never a body with gaps
            foreach (string p in empty.Concat(new[] { "Torso", "Legs", "Feet", "Hands" }))
                if (!Covered(on, p) && _defaults.TryGetValue(p, out var stand)) on.Add(new WornItem { Slot = p, Places = new[] { p }, Meshes = stand });
            _worn = on;
            _hideHead = Covered(on, "Race");
            Meshes = (_hideHead ? new List<AvatarMesh>() : _head).Concat(_worn.SelectMany(w => w.Meshes)).Distinct().ToList();
            if (Coming.Count > 0) _dressed = null;      // look again at the next picture
        }

        // ------------------------------------------------------------------ posing

        /// <summary>
        /// Works out every vertex for these settings and paints the skin. With a motion: as it is at that time, in the clothes and paint of the
        /// last pose without one; Top and Bottom stay those of the standing avatar, so the picture doesn't bob along.
        /// </summary>
        public void Pose(AvatarFile a, bool names, AvatarMotion motion = null, double time = 0)
        {
            bool moving = motion != null && motion.Moves;
            if (moving) { }
            else if (names) Dress(a);
            else if (Meshes.Count == 0) Meshes = _head.Concat(_defaults.Values.SelectMany(x => x)).ToList();
            var rig = AvatarRig.For(Female);
            var controls = moving ? motion.Controls(time) : null;
            var effect = AvatarExtras.Shown ? AvatarExtras.EffectOf(a) : null;       // what the Revamped EBOOT does with this avatar
            var joints = rig.Joints(a, controls, effect);
            var shapes = rig.Shapes(a, controls, effect);
            float tall = AvatarRig.HeightScale(a);
            var root = effect == null ? Matrix4x4.CreateScale(tall) : Matrix4x4.CreateScale(tall * effect.Width, tall * effect.Tall, tall * effect.Width);
            _body.Pose((moving ? motion.Joints(time) : null) ?? Standing, null, root, effect);
            _face.Pose(h => joints.TryGetValue(h, out var p) ? p : (AvatarRig.JointPose?)null, h => joints.ContainsKey(h) || h == HeadNull ? null : _body.WorldOf(h), Matrix4x4.Identity);

            Vector3[] push = null;
            foreach (var m in Meshes)
                Deform(m, moving, shapes, (m.OnFaceSkeleton ? _face : _body).Palette, m.Surface == AvatarSurface.FacialHair && m.OnFaceSkeleton && m.Shapes.Count == 0 ? Under(m, push = push ?? SkinPush(shapes)) : null);

            var head = _face.WorldOf(HeadJoint) ?? Matrix4x4.Identity;
            var skin = _head.First(m => m.Surface == AvatarSurface.HeadSkin);
            Size = effect == null ? 1 : Math.Max(effect.Width, effect.Tall);
            FaceCentre = head.Translation + new Vector3(0, 0.055f, 0.06f) * Size;
            if (moving) return;
            Top = _hideHead ? Meshes.Max(m => m.P.Max(p => p.Y)) : Math.Max(skin.P.Max(p => p.Y), Meshes.Where(m => m.Surface == AvatarSurface.Hair).Select(m => m.P.Max(p => p.Y)).DefaultIfEmpty(0).Max());
            Bottom = Meshes.Min(m => m.P.Min(p => p.Y));
            Skin.Paint(a, Meshes.Any(m => m.Surface == AvatarSurface.FacialHair));
        }

        private static readonly uint EyeGroup = HmCore.HashName("eyeSG");      // the game puts the wearer's eyes on any material of this name
        private static readonly uint HeadNull = HmCore.HashName("headnull");

        private AvatarRig.JointPose? Standing(uint joint)
        {
            var item = _stand?.Item(joint);
            return item == null ? (AvatarRig.JointPose?)null : AvatarMotion.PoseOf(item, 0);
        }

        private static Vector3 Unit(Vector3 v) { float l = v.Length(); return l > 1e-12f ? v / l : Vector3.UnitY; }

        private static int[] Weld(Vector3[] p)
        {
            var first = new Dictionary<(int, int, int), int>();
            var w = new int[p.Length];
            for (int i = 0; i < p.Length; i++)
            {
                var k = ((int)Math.Round(p[i].X * 20000), (int)Math.Round(p[i].Y * 20000), (int)Math.Round(p[i].Z * 20000));
                if (!first.TryGetValue(k, out w[i])) first[k] = w[i] = i;
            }
            return w;
        }

        private static Vector3[] Smooth(Vector3[] p, int[] tris, int[] weld)
        {
            var n = new Vector3[p.Length];
            for (int i = 0; i < tris.Length; i += 3)
            {
                var c = Vector3.Cross(p[tris[i + 1]] - p[tris[i]], p[tris[i + 2]] - p[tris[i]]);
                n[weld[tris[i]]] += c; n[weld[tris[i + 1]]] += c; n[weld[tris[i + 2]]] += c;
            }
            for (int i = 0; i < n.Length; i++) if (weld[i] == i) n[i] = Unit(n[i]);
            for (int i = 0; i < n.Length; i++) n[i] = n[weld[i]];
            return n;
        }

        /// <summary>How far the face shapes move each vertex of the head's skin.</summary>
        private Vector3[] SkinPush(Dictionary<uint, float> weights)
        {
            var skin = FaceSkin;
            var o = new Vector3[skin.RestP.Length];
            foreach (var s in skin.Shapes)
                if (weights.TryGetValue(s.Name, out float w)) for (int k = 0; k < s.Vertices.Length; k++) o[s.Vertices[k]] += new Vector3(s.Offsets[3 * k], s.Offsets[3 * k + 1], s.Offsets[3 * k + 2]) * w;
            return o;
        }

        private AvatarMesh FaceSkin => _head.Where(x => x.Surface == AvatarSurface.HeadSkin).OrderByDescending(x => x.RestP.Length).First();

        /// <summary>Beards have no face shapes of their own: they move with the skin underneath, so a fuller lip doesn't swallow a moustache.</summary>
        private Vector3[] Under(AvatarMesh m, Vector3[] push)
        {
            const int K = 5;
            if (m.Near == null)
            {
                var skin = FaceSkin.RestP;
                var near = new int[m.RestP.Length * K]; var w = new float[near.Length];
                System.Threading.Tasks.Parallel.For(0, m.RestP.Length, i =>
                {
                    var best = new float[K]; for (int k = 0; k < K; k++) best[k] = float.MaxValue;
                    for (int v = 0; v < skin.Length; v++)
                    {
                        float d = Vector3.DistanceSquared(m.RestP[i], skin[v]);
                        if (d >= best[K - 1]) continue;
                        int k = K - 1;
                        for (; k > 0 && best[k - 1] > d; k--) { best[k] = best[k - 1]; near[i * K + k] = near[i * K + k - 1]; }
                        best[k] = d; near[i * K + k] = v;
                    }
                    float sum = 0;
                    for (int k = 0; k < K; k++) sum += w[i * K + k] = 1 / (best[k] + 2e-6f);
                    for (int k = 0; k < K; k++) w[i * K + k] /= sum;
                });
                m.NearW = w; m.Near = near;
            }
            var o = new Vector3[m.RestP.Length];
            for (int i = 0; i < o.Length; i++)
            {
                for (int k = 0; k < K; k++) o[i] += push[m.Near[i * K + k]] * m.NearW[i * K + k];
                o[i] += m.RestN[i] * Math.Min(0.0018f, o[i].Length() * 0.3f);      // a hair further out where the skin bulges most
            }
            return o;
        }

        private static void Deform(AvatarMesh m, bool moving, Dictionary<uint, float> weights, Matrix4x4[] palette, Vector3[] move)
        {
            if (moving && m.MovingP == null) { m.MovingP = new Vector3[m.RestP.Length]; m.MovingN = new Vector3[m.RestP.Length]; }
            m.P = moving ? m.MovingP : m.StillP; m.N = moving ? m.MovingN : m.StillN;
            Vector3[] p = m.RestP, n = m.RestN;
            if (move != null || m.Shapes.Any(s => weights.ContainsKey(s.Name)))
            {
                p = (Vector3[])m.RestP.Clone();
                foreach (var s in m.Shapes)
                {
                    if (!weights.TryGetValue(s.Name, out float w)) continue;
                    for (int k = 0; k < s.Vertices.Length; k++) p[s.Vertices[k]] += new Vector3(s.Offsets[3 * k], s.Offsets[3 * k + 1], s.Offsets[3 * k + 2]) * w;
                }
                if (move != null) for (int i = 0; i < p.Length; i++) p[i] += move[i];
                if (m.OnFaceSkeleton || move != null)     // on the body the game moves the surface but keeps its shading
                {
                    // the model's own normals, turned by as much as the shape turned the surface
                    var now = Smooth(p, m.Tris, m.Weld);
                    n = new Vector3[p.Length];
                    for (int i = 0; i < n.Length; i++) n[i] = Unit(m.RestN[i] + now[i] - m.RestSmooth[i]);
                }
            }
            for (int i = 0; i < p.Length; i++)
            {
                Vector3 op = default, on = default;
                for (int k = 0; k < 4; k++)
                {
                    float w = m.W[4 * i + k];
                    if (w <= 0) continue;
                    op += Vector3.Transform(p[i], palette[m.J[4 * i + k]]) * w;
                    on += Vector3.TransformNormal(n[i], palette[m.J[4 * i + k]]) * w;
                }
                m.P[i] = op;
                m.N[i] = Unit(on);
            }
        }
    }
}
