#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;
using Nautilus2027.Formats.Home;

namespace Nautilus2027.Formats
{
    /// <summary>What a mesh of the avatar was in its own file, with all of its material's textures as they are there.</summary>
    internal sealed class AvatarSource
    {
        public HmMesh Mesh;
        public HmMaterial Material;                 // may be null
        public int Level;                           // of detail: 1 to 3
        public bool Same;                           // made for this very skeleton, in this file format
        public string Painted = "";                 // the name of the skin the game paints on it
        public Dictionary<uint, (string Path, byte[] Dds)> Files = new Dictionary<uint, (string, byte[])>();
    }

    /// <summary>The finished parts of a suit: up to three levels of detail with one or two models each, and their textures.</summary>
    internal sealed class SuitModels
    {
        public bool Female;
        /// <summary>The models of each level, in the order of Names; null where there is none.</summary>
        public readonly List<HmModel[]> Levels = new List<HmModel[]>();
        /// <summary>
        /// What a suit can be made of: the main model and the head on the head's skeleton. A beard and the shine over the eyes need models of their own for
        /// their expressions, because the game only looks at a model's first mesh (and the head, eyelashes and lower teeth by name); so do the eyes when they aren't
        /// on the head's skeleton, more than one kind of hair (only the first in a model gets the wearer's colour), and what lies over painted skin (SuitLive.cs).
        /// </summary>
        public static readonly (string Ending, string Skeleton)[] Kinds = { ("", ""), ("_head", "head"), ("_beard", ""), ("_shine", ""), ("_beard", "head"), ("_shine", "head"),
            ("_eyes", ""), ("_hair", "head"), ("_hair2", "head"), ("_hair_body", ""), ("_hair_body2", ""), ("_detail", "head"), ("_detail_body", "") };
        internal const int Main = 0, Head = 1, BeardOnBody = 2, ShineOnBody = 3, Beard = 4, Shine = 5, EyesOnBody = 6, Hair = 7, HairOnBody = 9, Detail = 11, DetailOnBody = 12;
        /// <summary>File name (without folder) and contents.</summary>
        public readonly List<(string Name, byte[] Dds)> Textures = new List<(string, byte[])>();
        /// <summary>For OBJECT.XML: which model the material is in, its type and shading group, and for each map its texture, or the name of the one the game paints (Live).</summary>
        public readonly List<(int Kind, string Type, string Group, List<(string Map, string Texture, string Live)> Maps)> Materials = new List<(int, string, string, List<(string, string, string)>)>();
        public readonly List<string> Notes = new List<string>();
    }

    /// <summary>
    /// The avatar as one full body suit. Either as it looks now: its own face and build are fixed in the models, everything hangs on the body's skeleton, and the
    /// face's expressions go along as blend shapes under the names the game moves (HmFaceShapes). Or as it is put together in the game: the head stays on the
    /// head's skeleton with all it can do, and takes on the face settings of whoever wears it, from the usual face or from this one. Skin, hair and eyes can
    /// take on the wearer's colours in all of them (SuitLive).
    /// </summary>
    internal sealed partial class AvatarModel
    {
        private readonly int _lod = 1;
        private readonly bool _keep;

        /// <summary>What Home's own suits stay under, in bytes for each level.</summary>
        private static int Limit(bool female, int level) => (female ? new[] { 874, 378, 178 } : new[] { 918, 384, 171 })[level - 1] * 1024;
        private const int TextureLimit = 5 * 1024 * 1024;
        private const uint MaleHeadMesh = 0x4d599567, FemaleHeadMesh = 0x92ad1ff9, MaleLashes = 0xc35608bb, FemaleLashes = 0xf81342a4, MaleTeeth = 0x6d318920, FemaleTeeth = 0xddd5a33a;

        private static int LevelOrder(string name, int level)
        {
            // the wanted level, then the next better ones, then the rest
            int at = name.Length > 0 && char.IsDigit(name[name.Length - 1]) && name.IndexOf("lod", StringComparison.OrdinalIgnoreCase) >= 0 ? name[name.Length - 1] - '0' : 1;
            return at <= level ? level - at : 10 + at;
        }

        private AvatarSource Keep(ISource from, HmMesh me, HmMaterial mat, int level, bool same, Func<uint, string> file)
        {
            var s = new AvatarSource { Mesh = me, Material = mat, Level = level, Same = same };
            if (mat == null) return s;
            foreach (var t in mat.Textures)
            {
                string path = file(t.Slot);
                if (string.IsNullOrEmpty(path)) continue;
                string name = Path.ChangeExtension(path.Replace('\\', '/'), ".dds");
                byte[] b = from.Read(name) ?? from.Read(Path.ChangeExtension(name, null) + "_lod1.dds") ?? _here.Read(name);
                s.Files[t.Slot] = (path, b != null && Dds.LooksLikeDds(b) ? b : null);
            }
            return s;
        }

        // ------------------------------------------------------------------ one mesh on its way into the suit

        private sealed class Piece
        {
            public string Part;
            public int Kind;                         // which model it goes into (SuitModels.Kinds)
            public bool Face;                        // belongs to the face
            public uint Name;                        // 0 = give it one
            public Vector3[] P, N;
            public Vector2[] UV;
            public int[] J, Tris;
            public float[] W;
            public List<HmBlendShape> Shapes = new List<HmBlendShape>();
            public HmMesh Same;                      // as in its file, while nothing has been changed
            public Paint Look;
            public int Level = 1;
            public Paint Over;                       // a second skin just above this one, in a model of its own (OverKind): what isn't bare skin
            public Vector2[] OverUV;
            public int OverKind;

            /// <summary>Takes away vertices nothing uses.</summary>
            public Piece With(int[] tris, bool shapes)
            {
                var map = new Dictionary<int, int>();
                var used = tris.Distinct().OrderBy(v => v).ToArray();
                for (int i = 0; i < used.Length; i++) map[used[i]] = i;
                var o = new Piece { Part = Part, Kind = Kind, Face = Face, Name = Name, Look = Look, Level = Level, Over = Over, OverKind = OverKind, OverUV = OverUV == null ? null : used.Select(v => OverUV[v]).ToArray(), P = used.Select(v => P[v]).ToArray(), N = used.Select(v => N[v]).ToArray(), UV = used.Select(v => UV[v]).ToArray(), J = used.SelectMany(v => J.Skip(4 * v).Take(4)).ToArray(), W = used.SelectMany(v => W.Skip(4 * v).Take(4)).ToArray(), Tris = tris.Select(v => map[v]).ToArray() };
                if (shapes)
                    foreach (var s in Shapes)
                    {
                        var at = Enumerable.Range(0, s.Vertices.Length).Where(k => map.ContainsKey(s.Vertices[k])).ToArray();
                        if (at.Length > 0) o.Shapes.Add(new HmBlendShape { Name = s.Name, Text = s.Text, Vertices = at.Select(k => map[s.Vertices[k]]).ToArray(), Offsets = at.SelectMany(k => s.Offsets.Skip(3 * k).Take(3)).ToArray() });
                    }
                return o;
            }

            public void Append(Piece b)
            {
                int n = P.Length;
                P = P.Concat(b.P).ToArray(); N = N.Concat(b.N).ToArray(); UV = UV.Concat(b.UV).ToArray(); if (OverUV != null) OverUV = OverUV.Concat(b.OverUV).ToArray(); J = J.Concat(b.J).ToArray(); W = W.Concat(b.W).ToArray(); Tris = Tris.Concat(b.Tris.Select(t => t + n)).ToArray();
                Same = null; Face |= b.Face;
                foreach (var s in b.Shapes)
                {
                    var own = Shapes.FirstOrDefault(x => x.Name == s.Name);
                    if (own == null) Shapes.Add(new HmBlendShape { Name = s.Name, Text = s.Text, Vertices = s.Vertices.Select(v => v + n).ToArray(), Offsets = s.Offsets });
                    else { own.Vertices = own.Vertices.Concat(s.Vertices.Select(v => v + n)).ToArray(); own.Offsets = own.Offsets.Concat(s.Offsets).ToArray(); own.Scale = 0; }
                }
            }
        }

        /// <summary>A material: how it is drawn, and a picture for each of its maps. Two with the same Key are the same.</summary>
        private sealed class Paint
        {
            /// <summary>The shading group by which the game finds it to put the wearer's colours on, or null. A model has each only once.</summary>
            public string Live;
            /// <summary>Maps the game paints itself, by its names for them.</summary>
            public Dictionary<uint, string> Painted = new Dictionary<uint, string>();
            public string Id => Live ?? Key;
            public HmMaterial Like;
            public Dictionary<uint, (string Leaf, byte[] Dds)> Maps = new Dictionary<uint, (string, byte[])>();
            private string _key;
            public string Key => _key ??= $"{Like.Type:x8} {Like.Flags:x} {Like.BlendSrc:x} {Like.BlendDst:x} {Like.AlphaFunc:x} {Like.AlphaRef} " +
                string.Join(",", Like.Constants.Select(c => $"{c.Hash:x8}:{string.Join("/", c.Value)}")) + " " + (Like.Extra == null ? "" : string.Join(",", Like.Extra.Select(e => $"{e.Hash:x8}:{e.Value:x8}"))) + " " +
                string.Join(",", Like.Textures.Select(t => $"{t.Slot:x8}:{t.WrapBits:x}:" + (Maps.TryGetValue(t.Slot, out var m) && m.Dds != null ? Sha(m.Dds) : t.Filename.ToLowerInvariant())));
        }

        private static string Sha(byte[] b) { using (var h = SHA1.Create()) return Convert.ToHexString(h.ComputeHash(b)); }

        private static HmMaterial Copy(HmMaterial m) => new HmMaterial
        {
            SourceFile = m.SourceFile, Type = m.Type, Instance = m.Instance, Constants = m.Constants.ToList(), Flags = m.Flags, BlendSrc = m.BlendSrc, BlendDst = m.BlendDst, AlphaFunc = m.AlphaFunc, AlphaRef = m.AlphaRef, Extra = m.Extra?.ToList(), Reserved = (byte[])m.Reserved?.Clone() ?? new byte[16],
            Textures = m.Textures.Select(t => new HmTexture { Slot = t.Slot, Filename = t.Filename, WrapBits = t.WrapBits, BorderColour = t.BorderColour, LodMin = t.LodMin, LodMax = t.LodMax, LodBias = t.LodBias }).ToList(),
        };

        private static readonly Dictionary<string, byte[]> Plain = new Dictionary<string, byte[]>();
        /// <summary>A one-colour texture for a map there is no picture for.</summary>
        private static byte[] PlainDds(uint slot)
        {
            string kind = slot == AvatarMaterial.Normal ? "n" : slot == AvatarMaterial.Specular ? "s" : "c";
            lock (Plain) return Plain.TryGetValue(kind, out var b) ? b : Plain[kind] = Dds.Encode(RgbaImage.Solid(16, 16, kind == "n" ? new byte[] { 128, 128, 255, 255 } : kind == "s" ? new byte[] { 0, 0, 0, 255 } : new byte[] { 176, 176, 176, 255 }), "DXT1").Bytes;
        }

        private readonly Dictionary<string, (string, byte[])> _painted = new Dictionary<string, (string, byte[])>();

        /// <summary>The mesh's own material, with the file's own textures. colour: a painted picture in place of the colour map.</summary>
        private Paint LookOf(AvatarMesh m, (string Leaf, byte[] Dds)? colour)
        {
            var p = new Paint { Like = Copy(m.From.Material ?? HmCore.NewMaterial()) };
            if (colour != null && p.Like.Type == AvatarMaterial.SkinType) p.Like.Type = HmCore.HashName("default");      // as on Home's own suits: the skin is painted already
            foreach (var t in p.Like.Textures)
            {
                if (colour != null && t.Slot == AvatarMaterial.Colour) { p.Maps[t.Slot] = colour.Value; continue; }
                m.From.Files.TryGetValue(t.Slot, out var f);
                if (f.Dds != null) p.Maps[t.Slot] = (Path.GetFileNameWithoutExtension(Leaf(f.Path)), f.Dds);
                else if (t.Slot == AvatarMaterial.Normal || t.Slot == AvatarMaterial.Specular || t.Slot == AvatarMaterial.Colour) p.Maps[t.Slot] = ("plain_" + (t.Slot == AvatarMaterial.Normal ? "n" : t.Slot == AvatarMaterial.Specular ? "s" : "c"), PlainDds(t.Slot));
            }
            return p;
        }

        /// <summary>A plain material (type default) with these three maps. flags: 0xC solid, 6 cut out and seen from both sides, 5 see-through.</summary>
        private static Paint Simple(uint flags, float alphaRef, (string, byte[]) colour, (string, byte[])? normal, (string, byte[])? specular)
        {
            var p = new Paint { Like = HmCore.NewMaterial() };
            p.Like.Flags = flags; p.Like.AlphaRef = alphaRef;
            foreach (uint slot in new[] { AvatarMaterial.Colour, AvatarMaterial.Normal, AvatarMaterial.Specular }) p.Like.Textures.Add(new HmTexture { Slot = slot, WrapBits = Wrap, BorderColour = 0xFF000000, LodMax = 15 });
            p.Maps[AvatarMaterial.Colour] = colour;
            p.Maps[AvatarMaterial.Normal] = normal ?? ("plain_n", PlainDds(AvatarMaterial.Normal));
            p.Maps[AvatarMaterial.Specular] = specular ?? ("plain_s", PlainDds(AvatarMaterial.Specular));
            return p;
        }

        private static readonly uint Wrap = HmCore.MakeMaterial("default", new Dictionary<string, string> { ["colourMap"] = "x.dds" }).Textures[0].WrapBits;

        private static (string, byte[])? FileOf(AvatarMesh m, uint slot) => m.From.Files.TryGetValue(slot, out var f) && f.Dds != null ? (Path.GetFileNameWithoutExtension(Leaf(f.Path)), f.Dds) : ((string, byte[])?)null;

        private (string, byte[]) Painted(string name, Func<RgbaImage> make)
        {
            if (!_painted.TryGetValue(name, out var p)) _painted[name] = p = (name, Dds.Encode(make()).Bytes);
            return p;
        }

        // ------------------------------------------------------------------ the avatar's own look, on the body's skeleton

        private List<Piece> Fixed(AvatarFile a, SuitLive live)
        {
            var rig = AvatarRig.For(Female);
            var effect = AvatarExtras.Shown ? AvatarExtras.EffectOf(a) : null;
            var weights = rig.Shapes(a, null, effect);
            void Stand(Dictionary<uint, AvatarRig.JointPose> joints)
            {
                _body.Pose(h => null, null, Matrix4x4.Identity, effect);
                _face.Pose(h => joints.TryGetValue(h, out var p) ? p : (AvatarRig.JointPose?)null, h => joints.ContainsKey(h) || h == HeadNull ? null : _body.WorldOf(h), Matrix4x4.Identity);
            }
            Vector3[] push = SkinPush(weights);
            void Shape(AvatarMesh m) => Deform(m, false, weights, (m.OnFaceSkeleton ? _face : _body).Palette, m.Surface == AvatarSurface.FacialHair && m.OnFaceSkeleton && m.Shapes.Count == 0 ? Under(m, push) : null);

            Stand(rig.Joints(a, null, effect));
            foreach (var m in Meshes) Shape(m);
            var still = Meshes.ToDictionary(m => m, m => (P: (Vector3[])m.P.Clone(), N: (Vector3[])m.N.Clone()));

            // the face's joints that the body doesn't have: go by the nearest one above
            int[] onBody = _face.File.Joints.Select((j, i) => { int at = -1; for (int k = i; k >= 0 && at < 0; k = _face.File.Joints[k].Parent) at = _body.File.IndexOf(_face.File.Joints[k].Hash); return Math.Max(0, at); }).ToArray();
            var animated = rig.AnimatedShapes();
            var expressions = new Dictionary<AvatarMesh, Dictionary<uint, Vector3[]>>();
            foreach (var m in Meshes.Where(m => m.OnFaceSkeleton))
            {
                var palette = _face.Palette;
                Vector3 Turned(int v, Vector3 by) { Vector3 o = default; for (int k = 4 * v; k < 4 * v + 4; k++) if (m.W[k] > 0) o += Vector3.TransformNormal(by, palette[m.J[k]]) * m.W[k]; return o; }
                var mine = expressions[m] = new Dictionary<uint, Vector3[]>();
                foreach (var s in m.Shapes.Where(s => animated.Contains(s.Name)))
                {
                    var d = mine[s.Name] = new Vector3[m.RestP.Length];
                    for (int k = 0; k < s.Vertices.Length; k++) d[s.Vertices[k]] += Turned(s.Vertices[k], new Vector3(s.Offsets[3 * k], s.Offsets[3 * k + 1], s.Offsets[3 * k + 2]));
                }
            }
            // eyelashes have no shapes of their own: they go along with the lid they are on
            var skin = FaceSkin;
            foreach (var m in Meshes.Where(m => m.Surface == AvatarSurface.Lashes && m.Shapes.Count == 0))
            {
                // the rims of the lids are what moves most; each eyelash goes with the nearest bit of rim
                var lids = expressions[skin].Where(s => LidShapes.Contains(s.Key)).ToList();
                var rim = new SortedSet<int>();
                foreach (var s in lids) { float most = s.Value.Max(d => d.LengthSquared()); for (int v = 0; v < s.Value.Length; v++) if (most > 1e-8f && s.Value[v].LengthSquared() > 0.25f * most) rim.Add(v); }
                if (rim.Count == 0) continue;
                int[] at = rim.ToArray();
                var near = Nearest(still[m].P, at.Select(v => still[skin].P[v]).ToArray(), 1);
                foreach (var s in lids)
                {
                    var d = near.Select(n => s.Value[at[n.At[0]]]).ToArray();
                    if (d.Any(x => x != default)) expressions[m][s.Key] = d;
                }
            }
            // the joints the body doesn't have (eyes, lower teeth): what they do goes into the shapes that move at the same time
            foreach (var (at, shapes) in rig.JointMoves())
            {
                Stand(rig.Joints(a, at, effect));
                foreach (var m in Meshes.Where(m => m.OnFaceSkeleton && (m.Surface != AvatarSurface.Lashes || m.Shapes.Count > 0)))
                {
                    Shape(m);
                    var from = still[m].P;
                    if (!m.P.Where((p, i) => Vector3.DistanceSquared(p, from[i]) > 1e-10f).Any()) continue;
                    var mine = expressions[m];
                    var (shape, here, opposite) = shapes.OrderByDescending(s => mine.ContainsKey(s.Shape)).ThenByDescending(s => HmFaceShapes.IsKnown(s.Shape)).First();
                    if (!mine.TryGetValue(shape, out var d)) mine[shape] = d = new Vector3[from.Length];
                    float share = 1 / (here - Math.Min(0, opposite));
                    for (int v = 0; v < d.Length; v++) d[v] += (m.P[v] - from[v]) * share;
                }
            }

            Vector3 Rgb(int id) { var (r, g, b) = a.GetColour(id); return new Vector3(r, g, b) / 255f; }
            var bodySkin = AvatarExport.SkinTint(this);
            var eye = Meshes.FirstOrDefault(m => m.Surface == AvatarSurface.Eye);
            var lash = Meshes.FirstOrDefault(m => m.Surface == AvatarSurface.Lashes);
            (string, byte[]) EyesAndLashes() => Painted("eyes_lashes_c", () => Atlas(lash?.Colour, Skin.Eye));
            Dictionary<uint, Vector3[]> MovesOf(AvatarMesh m) => expressions.TryGetValue(m, out var e) ? e : null;
            var list = new List<Piece>();
            foreach (var m in Meshes)
            {
                Paint look;
                Vector2 uvFrom = Vector2.Zero, uvBy = Vector2.One;
                uint name = 0;
                switch (m.Surface)
                {
                    case AvatarSurface.HeadSkin when live.Skin: look = LiveSkin(m, true); name = Female ? FemaleHeadMesh : MaleHeadMesh; break;
                    case AvatarSurface.BodySkin when live.Skin && IsPainted(m): look = LiveSkin(m, false); break;
                    case AvatarSurface.Hair when live.Hair: case AvatarSurface.FacialHair when live.Hair: look = LiveHair(m, a); break;
                    case AvatarSurface.Eye when live.Eyes: look = LiveEyes(m); break;
                    case AvatarSurface.HeadSkin:
                        look = Simple(0xC, 0.75f, Painted("head_c", () => AvatarExport.Paint(Skin.Head, null, Vector3.One, false)), FileOf(m, AvatarMaterial.Normal), FileOf(m, AvatarMaterial.Specular)); name = Female ? FemaleHeadMesh : MaleHeadMesh; break;
                    case AvatarSurface.BodySkin:
                        look = Simple(0xC, 0.75f, Painted("skin_" + Array.IndexOf(Meshes.Select(x => x.Colour).Distinct().ToArray(), m.Colour) + "_c", () => Solid(AvatarExport.Paint(m.Colour, null, bodySkin, false))), FileOf(m, AvatarMaterial.Normal), FileOf(m, AvatarMaterial.Specular)); break;
                    case AvatarSurface.Hair: case AvatarSurface.FacialHair:
                        if (m.Colour == null) { look = LookOf(m, null); break; }
                        // drawn as before (blended or not), but with its own colour instead of the wearer's
                        look = Simple(m.From.Material?.Flags ?? 5, m.From.Material?.AlphaRef ?? 0.5f, Painted("hair_" + Array.IndexOf(Meshes.ToArray(), m) + "_c", () => AvatarExport.Paint(m.Colour, m.Alpha, Rgb(m.Surface == AvatarSurface.Hair ? 82 : 91), true)), null, null); break;
                    case AvatarSurface.Eye:
                        look = Simple(6, 0.6f, EyesAndLashes(), null, null); uvFrom = new Vector2(0, 0.5f); uvBy = new Vector2(1, 0.5f); name = Female ? FemaleLashes : MaleLashes; break;
                    case AvatarSurface.Lashes:
                        look = Simple(6, 0.6f, EyesAndLashes(), null, null); uvBy = new Vector2(1, 0.5f); name = Female ? FemaleLashes : MaleLashes; break;
                    default: look = LookOf(m, null); if (m.Surface == AvatarSurface.Teeth) name = Female ? FemaleTeeth : MaleTeeth; break;
                }
                var (p, n) = still[m];
                var piece = new Piece { Part = m.Surface.ToString(), Face = _head.Contains(m), Name = name, P = p, N = n, UV = m.UV.Select(v => v * uvBy + uvFrom).ToArray(), Tris = m.Tris, J = (int[])m.J.Clone(), W = (float[])m.W.Clone(), Look = look, Level = m.From.Level };
                if (m.OnFaceSkeleton) for (int k = 0; k < piece.J.Length; k++) piece.J[k] = onBody[Math.Max(0, Math.Min(onBody.Length - 1, piece.J[k]))];
                bool own = (m.Surface == AvatarSurface.FacialHair || m.Surface == AvatarSurface.EyeCover || look.Live == "eyeSG") && MovesOf(m)?.Count > 0;
                if (own || m.Surface == AvatarSurface.FacialHair || look.Live == "eyeSG") piece.Kind = m.Surface == AvatarSurface.FacialHair ? SuitModels.BeardOnBody : m.Surface == AvatarSurface.Eye ? SuitModels.EyesOnBody : SuitModels.ShineOnBody;
                if (MovesOf(m) is { } moves)
                    foreach (var s in moves)
                    {
                        if (!own && m.Surface != AvatarSurface.HeadSkin && m.Surface != AvatarSurface.Teeth && m.Surface != AvatarSurface.Eye && m.Surface != AvatarSurface.Lashes) continue;      // the game doesn't look there
                        var at = Enumerable.Range(0, s.Value.Length).Where(v => s.Value[v].LengthSquared() > 4e-12f).ToArray();
                        if (at.Length > 0) piece.Shapes.Add(new HmBlendShape { Name = s.Key, Vertices = at, Offsets = at.SelectMany(v => new[] { s.Value[v].X, s.Value[v].Y, s.Value[v].Z }).ToArray() });
                    }
                list.Add(piece);
            }
            if (_separate) return list;
            Spread(list);
            Together(list);
            return list;
        }

        private static readonly HashSet<uint> LidShapes = new HashSet<uint>(new[] { "blink_l", "blink_r", "upperlidraiser_l", "upperlidraiser_r", "lowerlidraiser_l", "lowerlidraiser_r", "cheekraise_l", "cheekraise_r", "eyes_down_mlkteq", "lids_lookup_afqhkbq" }.Select(HmCore.HashName));

        private static RgbaImage Solid(RgbaImage i) { for (int k = 3; k < i.Data.Length; k += 4) i.Data[k] = 255; return i; }

        /// <summary>One picture for the eyelashes (upper half) and the eyes (lower half): the game only moves the eyelids' shapes in one more mesh than the head's.</summary>
        private static RgbaImage Atlas(AvatarTexture lashes, AvatarTexture eye)
        {
            const int S = 256;
            var o = new RgbaImage(S, S);
            void Put(AvatarTexture t, int y0, bool dark)
            {
                if (t == null) return;
                var small = Dds.Resize(new RgbaImage(t.Width, t.Height, (byte[])t.Pixels.Clone()), S, S / 2);
                for (int i = 0; i < S * (S / 2); i++)
                    for (int c = 0; c < 4; c++) o.Data[4 * (y0 * S + i) + c] = c == 3 ? (dark ? small.Data[4 * i + 3] : (byte)255) : dark ? (byte)(small.Data[4 * i + c] / 20) : small.Data[4 * i + c];
            }
            Put(lashes, 0, true); Put(eye, S / 2, false);
            return o;
        }

        private static (int[] At, float[] Weight)[] Nearest(Vector3[] p, Vector3[] of, int many)
        {
            var o = new (int[], float[])[p.Length];
            System.Threading.Tasks.Parallel.For(0, p.Length, i =>
            {
                var at = new int[many]; var d = new float[many]; Array.Fill(d, float.MaxValue);
                for (int v = 0; v < of.Length; v++)
                {
                    float x = Vector3.DistanceSquared(p[i], of[v]);
                    if (x >= d[many - 1]) continue;
                    int k = many - 1;
                    for (; k > 0 && d[k - 1] > x; k--) { d[k] = d[k - 1]; at[k] = at[k - 1]; }
                    d[k] = x; at[k] = v;
                }
                var w = d.Select(x => 1 / (x + 2e-7f)).ToArray();
                float sum = w.Sum();
                o[i] = (at, w.Select(x => x / sum).ToArray());
            });
            return o;
        }

        // ------------------------------------------------------------------ as in the game, with the head on its own skeleton

        /// <summary>own: starts from this avatar's face instead of the usual one, and the wearer's settings go on top.</summary>
        private List<Piece> AsWorn(AvatarFile a, SuitLive live, bool own)
        {
            var bodySkin = AvatarExport.SkinTint(this);
            var baked = own ? OwnFace(a) : null;
            var list = new List<Piece>();
            foreach (var m in Meshes)
            {
                (string, byte[])? colour = m.Surface == AvatarSurface.HeadSkin ? Painted("head_c", () => AvatarExport.Paint(Skin.Head, null, Vector3.One, false))
                    : m.Surface == AvatarSurface.Eye ? Painted("eye_c", () => Solid(AvatarExport.Paint(Skin.Eye, null, Vector3.One, false)))
                    : m.Surface == AvatarSurface.BodySkin ? Painted("skin_" + Array.IndexOf(Meshes.Select(x => x.Colour).Distinct().ToArray(), m.Colour) + "_c", () => Solid(AvatarExport.Paint(m.Colour, null, bodySkin, false))) : ((string, byte[])?)null;
                var me = m.From.Mesh;
                bool hair = m.Surface == AvatarSurface.Hair || m.Surface == AvatarSurface.FacialHair;
                var look = live.Skin && m.Surface == AvatarSurface.HeadSkin ? LiveSkin(m, true) : live.Skin && m.Surface == AvatarSurface.BodySkin && IsPainted(m) ? LiveSkin(m, false)
                    : live.Eyes && m.Surface == AvatarSurface.Eye ? LiveEyes(m) : hair ? LiveHair(m, a) : LookOf(m, colour);
                if (hair && !live.Hair) look.Live = null;       // in this avatar's colour
                var piece = new Piece { Part = m.Surface.ToString(), Kind = m.OnFaceSkeleton ? 1 : 0, Face = _head.Contains(m), Name = me.Name, P = m.RestP, N = m.RestN, UV = m.UV, Tris = m.Tris, J = m.J, W = m.W, Look = look, Level = m.From.Level };
                var its = new HashSet<uint>(me.Shapes.Select(s => s.Name));
                piece.Shapes = m.Shapes.Where(s => its.Contains(s.Name)).ToList();      // without the ones for the bust that only the preview has
                if (baked != null && baked.TryGetValue(m, out var face)) { piece.P = face.P; piece.N = face.N; piece.Shapes = piece.Shapes.Select(face.Turn).ToList(); }
                else if (m.From.Same && !me.HasDeformers) piece.Same = me;
                if (m.Surface == AvatarSurface.FacialHair) piece.Kind = m.OnFaceSkeleton ? SuitModels.Beard : SuitModels.BeardOnBody;
                if (m.OnFaceSkeleton && me.Shapes.Any(s => HmFaceShapes.IsFace(s.Name)))
                {
                    if (m.Surface == AvatarSurface.Lashes) piece.Name = Female ? FemaleLashes : MaleLashes;      // where the game looks for them in a model with a head
                    else if (m.Surface == AvatarSurface.EyeCover) piece.Kind = SuitModels.Shine;
                }
                list.Add(piece);
            }
            Spread(list);
            return list;
        }

        /// <summary>Meshes that look the same become one, so there is less to draw.</summary>
        private static void Together(List<Piece> list)
        {
            for (int i = 0; i < list.Count; i++)
                for (int j = i + 1; j < list.Count;)
                {
                    var (x, y) = (list[i], list[j]);
                    if (x.Look.Id != y.Look.Id || x.Over?.Key != y.Over?.Key || x.OverKind != y.OverKind || x.Kind != y.Kind || x.Name != y.Name || x.P.Length + y.P.Length > 60000) { j++; continue; }
                    x.Level = Math.Max(x.Level, y.Level);
                    x.Append(y);
                    list.RemoveAt(j);
                }
        }

        // ------------------------------------------------------------------ all levels

        /// <summary>Makes the suit's models and textures.</summary>
        public static SuitModels Suit(AvatarFile a, SuitFace face, SuitLive live, string folder, Action<string> say = null)
        {
            bool fixedLook = face == SuitFace.Fixed;
            var o = new SuitModels { Female = a.IsFemale };
            Levels(o, folder, fixedLook, say, level =>
            {
                // a fixed face comes from the best head at every level, because the lesser ones can't take on every setting
                var model = new AvatarModel(a.IsFemale, level, fixedLook ? 1 : level, true);
                model.Dress(a);
                if (level == 1)
                {
                    foreach (string n in model.StandIns) o.Notes.Add($"{n}: its files weren't found, so the suit has a default item or nothing there");
                    foreach (string n in model.Coming) o.Notes.Add($"{n}: still downloading, so it isn't in the suit");
                    if (model.Meshes.Any(m => m.From.Mesh.HasDeformers && m.From.Material != null)) o.Notes.Add("cloth that swings by itself (skirts, capes, chains) is stiff in the suit: it only moves with the body");
                }
                model.Skin.Paint(a, model.Meshes.Any(m => m.Surface == AvatarSurface.FacialHair));
                var list = fixedLook ? model.Fixed(a, live) : model.AsWorn(a, live, face == SuitFace.Start);
                if (level == 3) list.RemoveAll(p => p.Part == "EyeCover");
                if (level == 3 && fixedLook) foreach (var p in list) p.Shapes.Clear();
                return (list, model);
            });
            return o;
        }

        /// <summary>
        /// Only the model, not an object: a zip with CHARACTERS_V2\MALE or FEMALE\NAME\NAME.MDL and its pictures in a TEXTURES folder next to it. The avatar as it looks
        /// now, in full detail, in one model on the body's skeleton, with its colours painted in and the face's expressions as blend shapes.
        /// </summary>
        public static List<string> PlainMdl(AvatarFile a, string zip)
        {
            var notes = new List<string>();
            var model = new AvatarModel(a.IsFemale, 1, 1, true);
            model.Dress(a);
            foreach (string n in model.StandIns) notes.Add($"{n}: its files weren't found, so a default item or nothing is there");
            foreach (string n in model.Coming) notes.Add($"{n}: still downloading, so it isn't in the model");
            model.Skin.Paint(a, model.Meshes.Any(m => m.Surface == AvatarSurface.FacialHair));
            var list = model.Fixed(a, SuitLive.None);
            list.RemoveAll(p => p.Part == "EyeCover");       // the wet shine: other programs draw it solid, and it hides the eyes
            foreach (var p in list) p.Kind = SuitModels.Main;
            Together(list);
            var made = Fit(list, model, 1, true, notes, int.MaxValue);
            var hm = made.Models[SuitModels.Main];
            string name = SuitObject.Stem(Path.GetFileNameWithoutExtension(zip)).ToUpperInvariant();
            string folder = $"CHARACTERS_V2/{(a.IsFemale ? "FEMALE" : "MALE")}/{name}/";
            var pictures = new Dictionary<string, (string Leaf, byte[] Dds)>();
            var taken = new HashSet<string>();
            for (int i = 0; i < hm.Materials.Count; i++)
            {
                var look = made.Looks[hm][i];
                hm.Materials[i].Instance = HmCore.HashName($"mat{i + 1:00}SG");
                foreach (var t in hm.Materials[i].Textures)
                {
                    if (!look.Maps.TryGetValue(t.Slot, out var f) || f.Dds == null) continue;
                    string sha = Sha(f.Dds);
                    if (!pictures.TryGetValue(sha, out var p))
                    {
                        string stem = SuitObject.Stem(f.Leaf).ToUpperInvariant(), leaf = stem + ".DDS";
                        for (int n = 2; !taken.Add(leaf); n++) leaf = $"{stem}_{n}.DDS";
                        pictures[sha] = p = (leaf, f.Dds);
                    }
                    t.Filename = "\\" + (folder + "TEXTURES/" + p.Leaf).Replace('/', '\\');
                }
            }
            SuitObject.WriteZip(zip, new[] { (folder + name + ".MDL", HmCore.WriteMdl(hm)) }.Concat(pictures.Values.Select(p => (folder + "TEXTURES/" + p.Leaf, p.Dds))));
            return notes;
        }

        /// <summary>The three levels, each made light enough, with their materials' names and all textures. make gives a level's parts.</summary>
        private static void Levels(SuitModels o, string folder, bool fixedLook, Action<string> say, Func<int, (List<Piece>, AvatarModel)> make)
        {
            var groups = new Dictionary<string, string>();           // material -> shading group
            var files = new Dictionary<string, string>();            // contents -> file name
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var listed = new HashSet<string>();
            string place = $"\\characters_v2\\{(o.Female ? "female\\female01" : "male\\male01")}\\fullbodysuit\\{folder}\\";
            for (int level = 1; level <= 3; level++)
            {
                say?.Invoke($"making level {level} of 3");
                var (list, model) = make(level);
                // items without a lighter version of their own, and the face
                for (int i = 0; i < list.Count; i++)
                {
                    var p = list[i];
                    if (p.Level < level) list[i] = Lighter(p, (int)(p.Tris.Length / 3 * (level == 2 ? 0.45f : p.Face ? 0.16f : 0.14f)), fixedLook);
                }
                var made = Fit(list, model, level, fixedLook, o.Notes, Limit(model.Female, level));
                foreach (var hm in made.Models.Where(x => x != null))
                    for (int i = 0; i < hm.Materials.Count; i++)
                    {
                        // names that OBJECT.XML can find: type and shading group
                        var (mat, look) = (hm.Materials[i], made.Looks[hm][i]);
                        int kind = Array.IndexOf(made.Models, hm);
                        string key = kind + " " + look.Id;
                        if (!groups.TryGetValue(key, out string group)) groups[key] = group = look.Live ?? $"suitMat{groups.Count + 1:00}SG";
                        mat.Instance = HmCore.HashName(group);
                        var maps = new List<(string, string, string)>();
                        foreach (var t in mat.Textures)
                        {
                            if (look.Painted.TryGetValue(t.Slot, out string painted)) { maps.Add((HmCore.NameOf(t.Slot), null, painted)); continue; }
                            if (!look.Maps.TryGetValue(t.Slot, out var f) || f.Dds == null) continue;
                            string sha = Sha(f.Dds);
                            if (!files.TryGetValue(sha, out string leaf))
                            {
                                string stem = new string(f.Leaf.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) && c < 128 || c == '_' || c == '-' ? c : '_').ToArray());
                                leaf = stem + ".dds";
                                for (int n = 2; !names.Add(leaf); n++) leaf = $"{stem}_{n}.dds";
                                files[sha] = leaf;
                                o.Textures.Add((leaf, f.Dds));
                            }
                            t.Filename = place + leaf;
                            maps.Add((HmCore.NameOf(t.Slot), leaf, null));
                        }
                        string type = HmCore.NameOf(mat.Type);
                        if (listed.Add(key) && !type.StartsWith("0x", StringComparison.Ordinal)) o.Materials.Add((kind, type, group, maps.Where(m => !m.Item1.StartsWith("0x", StringComparison.Ordinal)).ToList()));
                    }
                o.Levels.Add(made.Models);
            }
            Shrink(o);
        }

        private static Piece Lighter(Piece p, int triangles, bool fixedLook)
        {
            triangles = Math.Max(triangles, 8);
            if (p.Tris.Length / 3 <= triangles) return p;
            float[] weight = null;
            if (p.Shapes.Count > 0 || p.Face)
            {
                // the eyes and the mouth matter most
                weight = Enumerable.Repeat(1.5f, p.P.Length).ToArray();
                foreach (var s in p.Shapes.Where(s => HmFaceShapes.IsFace(s.Name))) foreach (int v in s.Vertices) weight[v] = Math.Min(8, weight[v] + 0.4f);
            }
            return p.With(MeshReduce.Run(p.P, p.Tris, triangles, weight), p.Shapes.Count > 0);
        }

        /// <summary>The models of one level, made lighter until they are as small as Home's own.</summary>
        private static (HmModel[] Models, Dictionary<HmModel, List<Paint>> Looks) Fit(List<Piece> list, AvatarModel model, int level, bool fixedLook, List<string> notes, int limit)
        {
            int before = 0;
            for (int go = 0; ; go++)
            {
                var looks = new Dictionary<HmModel, List<Paint>>();
                HmModel Make(int kind)
                {
                    var mine = list.Where(p => p.Kind == kind).Concat(list.Where(p => p.Over != null && p.OverKind == kind).Select(p => OverOf(p, level))).OrderBy(p => p.Name == MaleLashes || p.Name == FemaleLashes || p.Name == MaleTeeth || p.Name == FemaleTeeth).ThenByDescending(p => p.Shapes.Count(s => HmFaceShapes.IsFace(s.Name))).ToList();      // the game finds those by name, and the rest in the first mesh
                    if (mine.Count == 0) return null;
                    var file = (SuitModels.Kinds[kind].Skeleton.Length > 0 ? model._face : model._body).File;
                    var hm = new HmModel { Version = 0x0103, Skeleton = file.Key, Word8 = (uint)file.Joints.Count };
                    var paints = looks[hm] = new List<Paint>();
                    int n = 0;
                    foreach (var p in mine)
                    {
                        int mat = paints.FindIndex(x => x.Id == p.Look.Id);
                        if (mat < 0) { mat = paints.Count; paints.Add(p.Look); hm.Materials.Add(Copy(p.Look.Like)); }
                        hm.Meshes.Add(Build(p, mat, $"suit_{p.Part.ToLowerInvariant()}_{++n}"));
                    }
                    hm.ModelBound = HmCore.BoundingSphere(mine.SelectMany(p => p.P).Select(v => new V3(v.X, v.Y, v.Z)).ToList());
                    return hm;
                }
                var all = SuitModels.Kinds.Select((k, i) => Make(i)).ToArray();
                int size = all.Where(m => m != null).Sum(m => HmCore.WriteMdl(m).Length);
                if (go == 0) before = size;
                if (size <= limit || go == 7)
                {
                    if (go > 0) notes.Add($"level {level}: made lighter, from {before / 1024} to {size / 1024} KB (Home's own suits stay under {limit / 1024} KB)");
                    if (size > limit) notes.Add($"WARNING: level {level} is still {size / 1024} KB, more than any of Home's own suits");
                    return (all, looks);
                }
                if (level == 3 && go == 3) foreach (var p in list) if (p.Same == null) p.Shapes.Clear();       // so far away the build hardly shows
                // the biggest parts give the most, the face the least
                float keep = Math.Max(0.35f, 0.96f * limit / size - 0.02f * go);
                for (int i = 0; i < list.Count; i++)
                {
                    var p = list[i];
                    int t = p.Tris.Length / 3;
                    if (t < 60) continue;
                    list[i] = Lighter(p, (int)(t * (p.Face ? (float)Math.Sqrt(keep) : keep)), fixedLook);
                }
            }
        }

        private static HmMesh Build(Piece p, int material, string name)
        {
            if (p.Same != null)
            {
                var s = p.Same;
                return new HmMesh { Name = p.Name != 0 ? p.Name : s.Name, Prim = s.Prim, Indices = s.Indices, VertexCount = s.VertexCount, Stride = s.Stride, Vertices = s.Vertices, Fields = s.Fields, Material = material, Flags = s.Flags, Bound = s.Bound, W60 = s.W60, W62 = s.W62, Shapes = s.Shapes };
            }
            V3 D(Vector3 v) => new V3(v.X, v.Y, v.Z);
            var skin = new HmSkin();
            for (int v = 0; v < p.P.Length; v++)
            {
                // each joint once, the strongest first
                var by = new Dictionary<int, double>();
                for (int k = 4 * v; k < 4 * v + 4; k++) if (p.W[k] > 0) by[p.J[k]] = by.TryGetValue(p.J[k], out double w) ? w + p.W[k] : p.W[k];
                var top = by.OrderByDescending(x => x.Value).ThenBy(x => x.Key).Take(4).ToList();
                double sum = top.Sum(x => x.Value);
                if (sum <= 0) { top = new List<KeyValuePair<int, double>> { new KeyValuePair<int, double>(0, 1) }; sum = 1; }
                skin.J.Add(Enumerable.Range(0, 4).Select(k => k < top.Count ? top[k].Key : top[0].Key).ToArray());
                skin.W.Add(Enumerable.Range(0, 4).Select(k => k < top.Count ? top[k].Value / sum : 0).ToArray());
            }
            var tris = Enumerable.Range(0, p.Tris.Length / 3).Select(i => new[] { p.Tris[3 * i], p.Tris[3 * i + 1], p.Tris[3 * i + 2] }).Where(t => t[0] != t[1] && t[1] != t[2] && t[0] != t[2]).ToList();
            var me = HmCore.BuildMesh(p.P.Select(D).ToList(), p.UV.Select(u => new V2(u.X, u.Y)).ToList(), p.N.Select(D).ToList(), tris, new HmBuildOptions { Version = 0x0103, Prim = HmCore.PrimStrip, Name = name, NameHash = p.Name != 0 ? p.Name : (uint?)null, Material = material, Skin = skin });
            me.Shapes = p.Shapes;
            return me;
        }

        /// <summary>Textures over Home's usual total lose their biggest size, the largest one first; nothing is compressed again.</summary>
        private static void Shrink(SuitModels o)
        {
            long total = o.Textures.Sum(t => (long)t.Dds.Length), before = total;
            while (total > TextureLimit)
            {
                int i = Enumerable.Range(0, o.Textures.Count).OrderByDescending(k => o.Textures[k].Dds.Length).First();
                byte[] small = HalfSize(o.Textures[i].Dds);
                if (small == null) break;
                total += small.Length - o.Textures[i].Dds.Length;
                o.Textures[i] = (o.Textures[i].Name, small);
            }
            if (total < before) o.Notes.Add($"textures: {before / 1048576.0:0.0} MB made {total / 1048576.0:0.0} MB by halving the biggest ones");
            else if (total > TextureLimit) o.Notes.Add($"WARNING: {total / 1048576.0:0.0} MB of textures, more than Home's own suits have");
        }

        /// <summary>The DDS without its biggest level, or null when it has no others.</summary>
        internal static byte[] HalfSize(byte[] d)
        {
            var i = Dds.ReadInfo(d);
            if (i == null || i.Mips < 2 || i.Cube || Math.Max(i.Width, i.Height) <= 64) return null;
            int first = i.Format == "DXT1" ? Math.Max(1, (i.Width + 3) / 4) * Math.Max(1, (i.Height + 3) / 4) * 8 : i.Format == "DXT3" || i.Format == "DXT5" ? Math.Max(1, (i.Width + 3) / 4) * Math.Max(1, (i.Height + 3) / 4) * 16 : i.Format == "ARGB" ? i.Width * i.Height * 4 : 0;
            if (first == 0 || d.Length < 128 + first + 8) return null;
            var o = new byte[d.Length - first];
            Buffer.BlockCopy(d, 0, o, 0, 128);
            Buffer.BlockCopy(d, 128 + first, o, 128, o.Length - 128);
            void W(int at, int v) => System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(o.AsSpan(at, 4), v);
            int w = Math.Max(1, i.Width / 2), h = Math.Max(1, i.Height / 2);
            W(12, h); W(16, w); W(28, i.Mips - 1);
            W(20, i.Format == "ARGB" ? w * 4 : first / 4);
            return o;
        }
    }
}
