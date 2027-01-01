#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Nautilus2027.Formats.Home;

namespace Nautilus2027.Formats
{
    /// <summary>Whose face a suit has: the wearer's own, this avatar's as the start for the wearer's settings, or this avatar's whatever they are.</summary>
    public enum SuitFace { Wearer, Start, Fixed }

    /// <summary>What a suit leaves to its wearer. The game finds these by name: materials by their type and shading group, joints by skeleton, shapes by name.</summary>
    public sealed class SuitLive
    {
        /// <summary>The skin: type skin, group bodySG or headSG, with the pictures the game paints for the wearer (skin colour; on Sony's own head also eyebrows, make-up and so on).</summary>
        public bool Skin = true;
        /// <summary>Hair and beard: type hair, group hairSG or facehairSG, a grey picture and hairColour0.</summary>
        public bool Hair = true;
        /// <summary>The eyes: group eyeSG, laid out like Sony's eye picture.</summary>
        public bool Eyes = true;
        /// <summary>For imported models: the head on the head's skeleton, so the face settings shape it and the eyes look round.</summary>
        public bool Face = true;
        public static SuitLive None => new SuitLive { Skin = false, Hair = false, Eyes = false, Face = false };
    }

    // ------------------------------------------------------------------ the avatar's own parts, as the game wants to find them

    internal sealed partial class AvatarModel
    {
        private static readonly uint HairColour0 = HmCore.HashName("hairColour0");

        private bool IsPainted(AvatarMesh m) => m.From.Painted.Length > 0 || m.From.Material != null && m.From.Material.Textures.Any(t => t.Slot == AvatarMaterial.Colour && Regex.IsMatch(t.Filename, "male01_skin_(body|head)_white_c", RegexOptions.IgnoreCase));

        private Paint LiveSkin(AvatarMesh m, bool head)
        {
            var p = LookOf(m, null);
            p.Like.Type = AvatarMaterial.SkinType;
            p.Live = head ? "headSG" : "bodySG";
            string who = Female ? "Female" : "Male";
            p.Painted[AvatarMaterial.Colour] = who + (head ? "HeadColour" : "SkinBodyColour");
            p.Painted[AvatarMaterial.Specular] = who + (head ? "HeadSpecular" : "SkinBodySpecular");
            if (head) p.Painted[AvatarMaterial.Normal] = who + "HeadNormals";
            foreach (uint slot in p.Painted.Keys)
            {
                p.Maps.Remove(slot);
                if (p.Like.Textures.All(t => t.Slot != slot)) p.Like.Textures.Add(new HmTexture { Slot = slot, WrapBits = Wrap, BorderColour = 0xFF000000, LodMax = 15, Filename = "" });
            }
            return p;
        }

        /// <summary>Hair in this avatar's colour until the game puts the wearer's on.</summary>
        private Paint LiveHair(AvatarMesh m, AvatarFile a)
        {
            var p = LookOf(m, null);
            bool beard = m.Surface == AvatarSurface.FacialHair;
            var (r, g, b) = a.GetColour(beard ? 91 : 82);
            if (!Tint(p, new Vector3(r, g, b) / 255f)) return p;      // not the kind of material the game colours
            p.Live = beard ? "facehairSG" : "hairSG";
            return p;
        }

        private static bool Tint(Paint p, Vector3 rgb)
        {
            int i = p.Like.Constants.FindIndex(c => c.Hash == HairColour0);
            if (p.Like.Type != AvatarMaterial.HairType || i < 0) return false;
            float L(float v) => (float)Math.Pow(Math.Max(0, v), 2.2);
            p.Like.Constants[i] = (HairColour0, new[] { L(rgb.X), L(rgb.Y), L(rgb.Z), 0f });
            return true;
        }

        private Paint LiveEyes(AvatarMesh m) { var p = LookOf(m, null); p.Live = "eyeSG"; return p; }

        /// <summary>A model gets the wearer's colour on its first hair only: another kind of hair goes into a model of its own.</summary>
        private static void Spread(List<Piece> list)
        {
            foreach (var g in list.Where(p => p.Look.Like.Type == AvatarMaterial.HairType && p.Look.Live != null).GroupBy(p => (p.Kind, p.Look.Live)).ToList())
            {
                bool onHead = SuitModels.Kinds[g.Key.Kind].Skeleton.Length > 0;
                var free = new Queue<int>((onHead ? new[] { SuitModels.Hair, SuitModels.Hair + 1 } : new[] { SuitModels.HairOnBody, SuitModels.HairOnBody + 1 }).Where(k => k != g.Key.Kind && list.All(p => p.Kind != k)));
                foreach (var other in g.GroupBy(p => p.Look.Key).Skip(1).ToList())
                {
                    if (free.Count == 0) foreach (var p in other) p.Look.Live = null;
                    else { int to = free.Dequeue(); foreach (var p in other) p.Kind = to; }
                }
            }
        }

        /// <summary>The parts of the head at the usual face's rest pose, but in the shape of this avatar's face: the wearer's settings then start from there.</summary>
        private Dictionary<AvatarMesh, (Vector3[] P, Vector3[] N, Func<HmBlendShape, HmBlendShape> Turn)> OwnFace(AvatarFile avatar)
        {
            var a = avatar.Clone();
            a.Set(9, 0);        // the build stays the wearer's
            var rig = AvatarRig.For(Female);
            var effect = AvatarExtras.Shown ? AvatarExtras.EffectOf(a) : null;
            var weights = rig.Shapes(a, null, effect);
            void Stand(AvatarFile of, AvatarExtras.Effect with)
            {
                var joints = rig.Joints(of, null, with);
                _body.Pose(h => null, null, Matrix4x4.Identity, with);
                _face.Pose(h => joints.TryGetValue(h, out var p) ? p : (AvatarRig.JointPose?)null, h => joints.ContainsKey(h) || h == HeadNull ? null : _body.WorldOf(h), Matrix4x4.Identity);
            }
            Stand(new AvatarFile { Rig = a.Rig }, null);
            Matrix4x4.Invert(_face.Palette[_face.File.IndexOf(HeadJoint)], out var back);
            Stand(a, effect);
            var palette = _face.Palette.Select(m => m * back).ToArray();
            var push = SkinPush(weights);
            var o = new Dictionary<AvatarMesh, (Vector3[], Vector3[], Func<HmBlendShape, HmBlendShape>)>();
            foreach (var m in Meshes.Where(m => m.OnFaceSkeleton))
            {
                Deform(m, false, weights, _face.Palette, m.Surface == AvatarSurface.FacialHair && m.Shapes.Count == 0 ? Under(m, push) : null);
                Vector3 Turned(int v, Vector3 by) { Vector3 d = default; for (int k = 4 * v; k < 4 * v + 4; k++) if (m.W[k] > 0) d += Vector3.TransformNormal(by, palette[m.J[k]]) * m.W[k]; return d; }
                o[m] = (m.P.Select(p => Vector3.Transform(p, back)).ToArray(), m.N.Select(n => Unit(Vector3.TransformNormal(n, back))).ToArray(), s =>
                {
                    var by = new float[s.Offsets.Length];
                    for (int k = 0; k < s.Vertices.Length; k++) { var d = Turned(s.Vertices[k], new Vector3(s.Offsets[3 * k], s.Offsets[3 * k + 1], s.Offsets[3 * k + 2])); by[3 * k] = d.X; by[3 * k + 1] = d.Y; by[3 * k + 2] = d.Z; }
                    return new HmBlendShape { Name = s.Name, Text = s.Text, Vertices = s.Vertices, Offsets = by };
                });
            }
            return o;
        }

        // ------------------------------------------------------------------ a model from another program

        /// <summary>How far from the skin its second layer is.</summary>
        private static Piece OverOf(Piece p, int level)
        {
            float up = level == 1 ? 0.00015f : level == 2 ? 0.0003f : 0.0006f;
            return new Piece { Part = "Detail", Kind = p.OverKind, Face = p.Face, Look = p.Over, Level = p.Level, P = p.P.Select((v, i) => v + p.N[i] * up).ToArray(), N = p.N, UV = p.OverUV, J = p.J, W = p.W, Tris = p.Tris, Shapes = p.Shapes };
        }

        /// <summary>The game's own materials for skin, hair and eyes, to make others like them.</summary>
        private static (Paint Skin, Paint Hair, Paint Eyes) LiveLooks(bool female)
        {
            lock (Looked)
            {
                if (Looked.TryGetValue(female, out var l)) return l;
                var m = new AvatarModel(female, 1, 1, true);
                var a = new AvatarFile { Rig = female ? AvatarFile.FemaleRig : AvatarFile.MaleRig };
                AvatarMesh Of(AvatarSurface s) => m._head.Concat(m._defaults.Values.SelectMany(x => x)).First(x => x.Surface == s);
                var skin = m.LiveSkin(Of(AvatarSurface.BodySkin), false);
                skin.Maps[AvatarMaterial.Normal] = ("plain_n", PlainDds(AvatarMaterial.Normal));
                skin.Like.Flags = 0xC; skin.Like.AlphaFunc = 0x204; skin.Like.AlphaRef = 0.75f;
                return Looked[female] = (skin, m.LiveHair(Of(AvatarSurface.Hair), a), m.LiveEyes(Of(AvatarSurface.Eye)));
            }
        }
        private static readonly Dictionary<bool, (Paint Skin, Paint Hair, Paint Eyes)> Looked = new Dictionary<bool, (Paint, Paint, Paint)>();

        /// <summary>A place on the body's skin picture without any marks, and its colour in the lightest skin colour.</summary>
        private static (Vector2 At, Vector2 Size, Vector3 Colour) BareSkin(bool female) => female ? (new Vector2(0.785f, 0.235f), new Vector2(0.040f, 0.150f), new Vector3(246, 205, 165)) : (new Vector2(0.030f, 0.555f), new Vector2(0.048f, 0.125f), new Vector3(235, 186, 155));

        /// <summary>A model from another program, already on the body's skeleton (RigFit), as a suit with three levels of detail. worn: what each of its vertices is.</summary>
        public static SuitModels SuitOf(HmModel model, List<BuiltTexture> textures, RigFit.ForSuit worn, SuitLive live, bool female, string folder, Action<string> say = null)
        {
            var o = new SuitModels { Female = female };
            var by = new Dictionary<string, BuiltTexture>(StringComparer.OrdinalIgnoreCase);
            foreach (var t in textures) by[t.Path] = t;
            var looks = model.Materials.Select(m =>
            {
                var p = new Paint { Like = Copy(m) };
                foreach (var t in m.Textures) if (by.TryGetValue(t.Filename, out var b) && b.Bytes != null) p.Maps[t.Slot] = (Path.GetFileNameWithoutExtension(b.FileName), b.Bytes);
                return p;
            }).ToList();
            uint lashes = female ? FemaleLashes : MaleLashes, teeth = female ? FemaleTeeth : MaleTeeth;
            Vector3[] Of(HmMesh me, uint what) => HmCore.MeshAttribute(me, what)?.Select(v => new Vector3((float)v[0], (float)v[1], (float)v[2])).ToArray();
            var fatName = HmCore.HashName("fatshape"); var thinName = HmCore.HashName("thinshape");

            // every mesh whole, with what the rig editor knows about its vertices
            var all = new List<(Piece Whole, Piece OnHead, (RigFit.Worn W, int V)[] Of, bool[] Head, int Look)>();
            foreach (var me in model.Meshes)
            {
                var p = Of(me, HmCore.HPosition);
                var n = Of(me, HmCore.HNormal) ?? p.Select(_ => Vector3.UnitY).ToArray();
                var skin = HmSkinning.Decode(me) ?? (new int[4 * p.Length], Enumerable.Range(0, 4 * p.Length).Select(k => k % 4 == 0 ? 1f : 0).ToArray());
                var of = p.Select((v, i) => worn.Find(v, n[i])).ToArray();
                var whole = new Piece
                {
                    Part = "Part", Face = me.Shapes.Any(s => HmFaceShapes.IsFace(s.Name)), Name = me.Name == lashes || me.Name == teeth ? me.Name : 0, P = p.Select((v, i) => live.Face && of[i].W != null ? v + of[i].W.Shift[of[i].V] : v).ToArray(), N = n,
                    UV = HmCore.MeshAttribute(me, HmCore.HTexCoord)?.Select(v => new Vector2((float)v[0], (float)v[1])).ToArray() ?? new Vector2[p.Length], Tris = HmCore.DecodeTriangles(me.Indices, me.Prim).SelectMany(t => t).ToArray(), J = skin.J, W = skin.W, Shapes = me.Shapes.ToList(), Look = looks[me.Material],
                };
                foreach (var (name, move) in new[] { (fatName, (Func<RigFit.Worn, Vector3[]>)(w => w.Fat)), (thinName, w => w.Thin) })
                {
                    if (whole.Shapes.Any(s => s.Name == name)) continue;
                    var at = Enumerable.Range(0, p.Length).Where(i => of[i].W != null && move(of[i].W)[of[i].V].LengthSquared() > 1e-7f).ToArray();
                    if (at.Length > 0) whole.Shapes.Add(new HmBlendShape { Name = name, Text = HmCore.NameOf(name), Vertices = at, Offsets = at.SelectMany(i => { var d = move(of[i].W)[of[i].V]; return new[] { d.X, d.Y, d.Z }; }).ToArray() });
                }
                Piece onHead = null; bool[] head = null;
                if (live.Face)
                {
                    onHead = whole.With(Enumerable.Range(0, p.Length).ToArray(), true);      // a copy
                    onHead.P = whole.P.Select(v => v - worn.HeadAt).ToArray(); onHead.Tris = whole.Tris;
                    for (int i = 0; i < p.Length; i++) if (of[i].W != null) for (int k = 0; k < 4; k++) { onHead.J[4 * i + k] = of[i].W.J[4 * of[i].V + k]; onHead.W[4 * i + k] = of[i].W.W[4 * of[i].V + k]; }
                    head = Enumerable.Range(0, whole.Tris.Length / 3).Select(t => { var c = new[] { whole.Tris[3 * t], whole.Tris[3 * t + 1], whole.Tris[3 * t + 2] }.Select(v => of[v]).ToArray(); return c.All(x => x.W != null && x.W.Fits[x.V]) && c.Any(x => x.W.Held[x.V] > 0.02f); }).ToArray();
                }
                all.Add((whole, onHead, of, head, me.Material));
            }

            // skin, layer by layer
            var bare = BareSkin(female);
            var layers = new Dictionary<int, (Paint Over, float[] Is, int W, int H)>();
            if (live.Skin && worn.Tone != null)
            {
                say?.Invoke("taking the skin's colour out");
                foreach (var g in all.GroupBy(x => x.Look))
                {
                    var look = looks[g.Key];
                    if ((look.Like.Flags & 1) != 0 || look.Like.Type != HmCore.HashName("default") || !look.Maps.TryGetValue(AvatarMaterial.Colour, out var c)) continue;
                    if (!g.Any(x => x.Of.Any(v => v.W != null && v.W.May[v.V]))) continue;
                    var pic = Dds.Decode(c.Dds);
                    var face = new bool[pic.Width * pic.Height];
                    foreach (var x in g) Cover(pic.Width, pic.Height, x.Whole, t => x.Of[t].W != null && x.Of[t].W.Bare[x.Of[t].V], face);
                    if ((look.Like.Flags & 2) == 0) for (int i = 3; i < pic.Data.Length; i += 4) pic.Data[i] = 255;
                    var (detail, isSkin) = Detail(pic, face, worn.Tone.Value, bare.Colour);
                    var over = new Paint { Like = Copy(look.Like) };
                    over.Like.Flags = 0xD; over.Like.BlendSrc = 0x302; over.Like.BlendDst = 0x303; over.Like.AlphaFunc = 0x204; over.Like.AlphaRef = 0.5f;
                    foreach (var kv in look.Maps) over.Maps[kv.Key] = kv.Value;
                    over.Maps[AvatarMaterial.Colour] = (c.Leaf + "_detail", Dds.Encode(detail, "DXT5").Bytes);
                    layers[g.Key] = (over, isSkin, pic.Width, pic.Height);
                }
            }

            // cut up by what the game should find
            var liveLooks = LiveLooks(female);
            var tinted = new Dictionary<(int, bool), Paint>();
            var made = new List<Piece>();
            foreach (var x in all)
            {
                int many = x.Whole.Tris.Length / 3;
                RigFit.Is At(int t) => x.Of[x.Whole.Tris[3 * t]].W == null ? RigFit.Is.Other : x.Of[x.Whole.Tris[3 * t]].W.What[x.Of[x.Whole.Tris[3 * t]].V];
                if (x.Head != null)
                {
                    // hair that is on the head but for a few ends stays in one piece
                    var strands = Enumerable.Range(0, many).Where(t => At(t) == RigFit.Is.Hair || At(t) == RigFit.Is.Beard).ToList();
                    if (strands.Count(t => !x.Head[t]) < 0.1f * strands.Count) foreach (int t in strands) x.Head[t] = true;
                }
                bool[] skin = layers.TryGetValue(x.Look, out var layer) ? SkinTriangles(x.Whole, x.Of, layer.Is, layer.W, layer.H) : new bool[many];
                foreach (var g in Enumerable.Range(0, many).GroupBy(t => (Head: x.Head != null && x.Head[t], What: At(t), Skin: skin[t])))
                {
                    var what = g.Key.What;
                    if (what == RigFit.Is.Hidden && (live.Eyes || live.Face)) continue;
                    var tris = g.SelectMany(t => new[] { x.Whole.Tris[3 * t], x.Whole.Tris[3 * t + 1], x.Whole.Tris[3 * t + 2] }).ToArray();
                    bool eyes = what == RigFit.Is.Eye, hair = what == RigFit.Is.Hair || what == RigFit.Is.Beard;
                    var piece = (g.Key.Head ? x.OnHead : x.Whole).With(tris, true);
                    piece.Kind = g.Key.Head ? SuitModels.Head : SuitModels.Main;
                    if (eyes && g.Key.Head && worn.EyesTurn) piece.Shapes.RemoveAll(s => HmFaceShapes.IsFace(s.Name));      // here they turn by their joints
                    if (eyes && live.Eyes)
                    {
                        piece.Look = liveLooks.Eyes; piece.Name = 0; piece.Part = "Eye";
                        piece.UV = piece.P.Select(p => worn.EyeUv(g.Key.Head ? p + worn.HeadAt : p, live.Face)).ToArray();
                        if (!g.Key.Head) piece.Kind = SuitModels.EyesOnBody;
                    }
                    else if (hair && live.Hair)
                    {
                        bool beard = what == RigFit.Is.Beard;
                        if (!tinted.TryGetValue((x.Look, beard), out var paint))
                        {
                            paint = Grey(looks[x.Look], liveLooks.Hair, beard, (w, h) =>
                            {
                                var used = new bool[w * h];
                                foreach (var y in all.Where(y => y.Look == x.Look)) Cover(w, h, y.Whole, v => y.Of[v].W != null && y.Of[v].W.What[y.Of[v].V] == what, used);
                                return used;
                            });
                            tinted[(x.Look, beard)] = paint;
                        }
                        if (paint != null) { piece.Look = paint; piece.Part = "Hair"; piece.Kind = g.Key.Head ? (beard ? SuitModels.Beard : SuitModels.Hair) : beard ? SuitModels.BeardOnBody : SuitModels.HairOnBody; }
                    }
                    else if (g.Key.Skin)
                    {
                        piece.Look = liveLooks.Skin; piece.Part = "Skin";
                        piece.Over = layer.Over; piece.OverUV = piece.UV; piece.OverKind = g.Key.Head ? SuitModels.Detail : SuitModels.DetailOnBody;
                        Vector3 lo = piece.P.Aggregate(Vector3.Min), size = Vector3.Max(piece.P.Aggregate(Vector3.Max) - lo, new Vector3(1e-6f));
                        piece.UV = piece.P.Select(p => bare.At + bare.Size * new Vector2((p.X - lo.X) / size.X, (p.Y - lo.Y) / size.Y)).ToArray();
                    }
                    piece.Face = piece.Shapes.Any(s => HmFaceShapes.IsFace(s.Name)) || eyes;
                    made.Add(piece);
                }
            }
            Spread(made);
            Together(made);
            var avatar = new AvatarModel(female, 1, 1, false);
            Levels(o, folder, true, say, level =>
            {
                var list = made.Select(p => p.With(p.Tris, true)).ToList();
                if (level == 3) foreach (var p in list) p.Shapes.RemoveAll(s => HmFaceShapes.IsFace(s.Name));
                return (list, avatar);
            });
            var can = new List<string>();
            if (made.Any(p => p.Over != null)) can.Add("skin colour");
            if (made.Any(p => p.Look.Live == "hairSG")) can.Add("hair colour");
            if (made.Any(p => p.Look.Live == "facehairSG")) can.Add("beard colour");
            if (made.Any(p => p.Look.Live == "eyeSG")) can.Add("eye colour");
            if (live.Face) can.Add("face shape");
            can.Add("body weight and height");
            o.Notes.Add("in Home the wearer's own " + string.Join(", ", can) + (can.Count > 1 ? " work" : " works"));
            return o;
        }

        /// <summary>Marks the texels of the triangles whose corners all count, with a little around them.</summary>
        private static void Cover(int w, int h, Piece p, Func<int, bool> counts, bool[] on)
        {
            for (int t = 0; t < p.Tris.Length; t += 3)
            {
                if (!counts(p.Tris[t]) || !counts(p.Tris[t + 1]) || !counts(p.Tris[t + 2])) continue;
                Vector2 a = p.UV[p.Tris[t]] * new Vector2(w, h), b = p.UV[p.Tris[t + 1]] * new Vector2(w, h), c = p.UV[p.Tris[t + 2]] * new Vector2(w, h);
                Vector2 lo = Vector2.Min(a, Vector2.Min(b, c)) - new Vector2(1.5f), hi = Vector2.Max(a, Vector2.Max(b, c)) + new Vector2(1.5f);
                if (!(hi.X - lo.X < w) || !(hi.Y - lo.Y < h)) continue;
                float area = (b.X - a.X) * (c.Y - a.Y) - (c.X - a.X) * (b.Y - a.Y);
                if (Math.Abs(area) < 1e-6f) continue;
                float ea = 1.5f * Vector2.Distance(b, c) / Math.Abs(area), eb = 1.5f * Vector2.Distance(a, c) / Math.Abs(area), ec = 1.5f * Vector2.Distance(a, b) / Math.Abs(area);
                for (int y = (int)Math.Floor(lo.Y); y <= hi.Y; y++)
                    for (int x = (int)Math.Floor(lo.X); x <= hi.X; x++)
                    {
                        var q = new Vector2(x + 0.5f, y + 0.5f);
                        float u = ((q.X - a.X) * (c.Y - a.Y) - (c.X - a.X) * (q.Y - a.Y)) / area, v = ((b.X - a.X) * (q.Y - a.Y) - (q.X - a.X) * (b.Y - a.Y)) / area;
                        if (u < -eb || v < -ec || 1 - u - v < -ea) continue;
                        on[((y % h + h) % h) * w + (x % w + w) % w] = true;
                    }
            }
        }

        /// <summary>
        /// What is left of a painted skin when its own colour is taken away: a see-through picture that, over bare skin in the lightest colour, looks as the original does. It
        /// only darkens, because light spots stand out on dark skin. What isn't skin stays as it is and solid. Also how much each texel is skin.
        /// </summary>
        private static (RgbaImage Picture, float[] Is) Detail(RgbaImage pic, bool[] face, Vector3 tone, Vector3 bare)
        {
            int n = pic.Width * pic.Height;
            var o = new RgbaImage(pic.Width, pic.Height); var isSkin = new float[n];
            var lift = new Vector3(24);                     // in dark pictures the last bits are mostly noise: they count for less
            var to = bare / (tone + lift);
            Parallel.For(0, n, i =>
            {
                var c = new Vector3(pic.Data[4 * i], pic.Data[4 * i + 1], pic.Data[4 * i + 2]);
                var p = (c + lift) * to;
                float over = Math.Max(p.X / bare.X, Math.Max(p.Y / bare.Y, p.Z / bare.Z)) - 1;
                float much = Math.Max(face[i] ? 1 - SkinTone.Step((over - 0.35f) / 0.35f) : 0, SkinTone.Step((SkinTone.Like(c, tone) - 0.1f) / 0.4f));
                if (pic.Data[4 * i + 3] < 200) { isSkin[i] = -4; return; }       // a hole: not for the solid layer below
                p = Vector3.Min(p, bare);
                var less = (bare - p) / bare;
                float a = Math.Max(0, Math.Max(less.X, Math.Max(less.Y, less.Z)) * 1.03f - 0.03f);
                var d = a > 0.004f ? Vector3.Clamp(bare + (p - bare) / a, Vector3.Zero, 0.92f * bare) : 0.5f * bare;
                float grey = (d.X + d.Y + d.Z) / 3;
                d = Vector3.Lerp(new Vector3(grey), d, Math.Min(1, a / 0.3f));
                float all = much * a + (1 - much);
                var mix = all > 0.004f ? (d * (much * a) + c * (1 - much)) / all : d;
                o.Data[4 * i] = (byte)mix.X; o.Data[4 * i + 1] = (byte)mix.Y; o.Data[4 * i + 2] = (byte)mix.Z; o.Data[4 * i + 3] = (byte)Math.Min(255, all * 255 + 0.5f);
                isSkin[i] = much;
            });
            return (o, isSkin);
        }

        private static bool[] SkinTriangles(Piece p, (RigFit.Worn W, int V)[] of, float[] isSkin, int w, int h)
        {
            int many = p.Tris.Length / 3;
            var much = new float[many];
            var weld = Weld(p.P);
            for (int t = 0; t < many; t++)
            {
                int a = p.Tris[3 * t], b = p.Tris[3 * t + 1], c = p.Tris[3 * t + 2];
                bool May(int v) => of[v].W != null && of[v].W.May[of[v].V] && of[v].W.What[of[v].V] == RigFit.Is.Other;
                if (!May(a) || !May(b) || !May(c)) { much[t] = -1; continue; }
                float sum = 0; int k = 0;
                foreach (var (u, v) in Inside)
                {
                    var q = p.UV[a] * (1 - u - v) + p.UV[b] * u + p.UV[c] * v;
                    int x = (int)((q.X - (float)Math.Floor(q.X)) * w), y = (int)((q.Y - (float)Math.Floor(q.Y)) * h);
                    sum += isSkin[Math.Min(h - 1, Math.Max(0, y)) * w + Math.Min(w - 1, Math.Max(0, x))]; k++;
                }
                much[t] = sum / k;
            }
            // no single triangles in between
            for (int go = 0; go < 2; go++)
            {
                var at = new Dictionary<int, (float Sum, int N)>();
                for (int t = 0; t < many; t++) if (much[t] >= 0) for (int k = 0; k < 3; k++) { int v = weld[p.Tris[3 * t + k]]; at.TryGetValue(v, out var x); at[v] = (x.Sum + much[t], x.N + 1); }
                for (int t = 0; t < many; t++) if (much[t] >= 0) much[t] = 0.5f * much[t] + Enumerable.Range(0, 3).Sum(k => { var x = at[weld[p.Tris[3 * t + k]]]; return x.Sum / x.N; }) / 6;
            }
            return much.Select(m => m > 0.3f).ToArray();
        }
        private static readonly (float, float)[] Inside = { (1 / 3f, 1 / 3f), (0.1f, 0.1f), (0.8f, 0.1f), (0.1f, 0.8f), (0.45f, 0.1f), (0.1f, 0.45f), (0.45f, 0.45f) };

        /// <summary>A hair picture made grey for the game to colour, with its holes in a picture of their own. Starts in the colour it had. usedIn: which texels the hair has.</summary>
        private static Paint Grey(Paint from, Paint like, bool beard, Func<int, int, bool[]> usedIn)
        {
            if (!from.Maps.TryGetValue(AvatarMaterial.Colour, out var c)) return null;
            var pic = Dds.Decode(c.Dds);
            int n = pic.Width * pic.Height;
            var used = usedIn(pic.Width, pic.Height);
            int mine = used.Count(u => u), clear = 0;
            if (mine < 16) { Array.Fill(used, true); mine = n; }
            // some files don't say that hair has holes
            for (int i = 0; i < n; i++) if (used[i] && pic.Data[4 * i + 3] < 100) clear++;
            bool holes = (from.Like.Flags & 3) != 0 || clear > 0.004 * mine;
            var light = new float[n]; double sum = 0, square = 0, all = 0; Vector3 mean = default;
            for (int i = 0; i < n; i++)
            {
                light[i] = 0.35f * pic.Data[4 * i] + 0.5f * pic.Data[4 * i + 1] + 0.15f * pic.Data[4 * i + 2] + 1;
                double w = !used[i] ? 0 : holes ? pic.Data[4 * i + 3] / 255.0 : 1;
                sum += w * light[i]; square += w * light[i] * light[i]; all += w; mean += (float)w * new Vector3(pic.Data[4 * i], pic.Data[4 * i + 1], pic.Data[4 * i + 2]);
            }
            if (all < 1) return null;
            double m = sum / all, spread = Math.Sqrt(Math.Max(0, square / all - m * m)) / m;
            float power = spread > 0.32 ? (float)(0.32 / spread) : 1;
            double after = 0;
            for (int i = 0; i < n; i++) { light[i] = (float)Math.Pow(light[i] / m, power); after += (!used[i] ? 0 : holes ? pic.Data[4 * i + 3] / 255.0 : 1) * light[i]; }
            float to = (float)(110 * all / after);
            RgbaImage colour = new RgbaImage(pic.Width, pic.Height), alpha = new RgbaImage(pic.Width, pic.Height), shine = new RgbaImage(pic.Width, pic.Height);
            for (int i = 0; i < n; i++)
            {
                float a = holes ? pic.Data[4 * i + 3] / 255f : 1, g = Math.Min(255, light[i] * to * Math.Min(1, 4 * a) + 110 * (1 - Math.Min(1, 4 * a)));       // nothing of what was behind it at the edges
                float s = Math.Min(255, (float)Math.Pow(g / 110, 2.5) * 24);
                for (int k = 0; k < 3; k++) { colour.Data[4 * i + k] = (byte)g; alpha.Data[4 * i + k] = (byte)(255 * a); shine.Data[4 * i + k] = (byte)s; }
                colour.Data[4 * i + 3] = alpha.Data[4 * i + 3] = shine.Data[4 * i + 3] = 255;
            }
            var p = new Paint { Like = Copy(like.Like), Live = beard ? "facehairSG" : "hairSG" };
            p.Like.Flags = 7; p.Like.AlphaRef = 0.25f;
            p.Maps[AvatarMaterial.Colour] = (c.Leaf + "_grey", Dds.Encode(colour, "DXT1").Bytes);
            p.Maps[AvatarMaterial.Alpha] = (c.Leaf + "_a", Dds.Encode(holes ? alpha : RgbaImage.Solid(16, 16, new byte[] { 255, 255, 255, 255 }), "DXT1").Bytes);
            p.Maps[AvatarMaterial.Specular] = (c.Leaf + "_shine", Dds.Encode(Dds.Resize(shine, Math.Max(16, pic.Width / 2), Math.Max(16, pic.Height / 2)), "DXT1").Bytes);
            Tint(p, mean / (float)all / 255f);
            return p;
        }
    }

    /// <summary>What counts as skin in a picture.</summary>
    internal static class SkinTone
    {
        public static float Step(float t) { t = Math.Max(0, Math.Min(1, t)); return t * t * (3 - 2 * t); }
        private static Vector2 Hue(Vector3 c) { c += new Vector3(16); return new Vector2((float)Math.Log(c.X / c.Y), (float)Math.Log(c.Y / c.Z)); }

        /// <summary>1: could be a lighter or darker place of the same skin, 0: something else.</summary>
        public static float Like(Vector3 c, Vector3 tone)
        {
            float sum = tone.X + tone.Y + tone.Z, light = (c.X + c.Y + c.Z) / Math.Max(1, sum), white = Math.Max(0, (c.X + c.Y + c.Z - sum) / Math.Max(1, 765 - sum));
            float warm = (float)(Math.Log((c.X + 16) / (c.Z + 16)) / Math.Max(0.05, Math.Log((tone.X + 16) / (tone.Z + 16))));      // but a grey shirt has no red left at all
            // a shiny place is on its way to white
            float far = Math.Min(Vector2.Distance(Hue(c), Hue(tone)), Vector2.Distance(Hue(c), Hue(Vector3.Lerp(tone, new Vector3(255), white))));
            return (1 - Step((far - 0.13f) / 0.14f)) * Step((light - 0.3f) / 0.2f) * (1 - Step((white - 0.55f) / 0.25f)) * Step((warm - 0.18f) / 0.2f);
        }

        /// <summary>The middle one of these colours; null when there are none.</summary>
        public static Vector3? Middle(List<Vector3> c)
        {
            if (c.Count == 0) return null;
            float Mid(Func<Vector3, float> of) { var l = c.Select(of).OrderBy(v => v).ToList(); return l[l.Count / 2]; }
            return new Vector3(Mid(v => v.X), Mid(v => v.Y), Mid(v => v.Z));
        }

        /// <summary>A colour people have.</summary>
        public static bool Human(Vector3 c)
        {
            float most = Math.Max(c.X, Math.Max(c.Y, c.Z)), least = Math.Min(c.X, Math.Min(c.Y, c.Z));
            if (most < 38 || c.X < c.Y || c.Y < 0.92f * c.Z) return false;
            float strong = (most - least) / most, hue = most == least ? 0 : 60 * (c.Y - c.Z) / (most - least);
            return strong > 0.1f && strong < 0.78f && hue > -4 && hue < 46;
        }
    }

    // ------------------------------------------------------------------ what the parts of an imported model are

    internal sealed partial class RigFit
    {
        internal enum Is : byte { Other, Eye, LowTeeth, HighTeeth, Lash, Hair, Beard, Hidden }

        /// <summary>A finished part, vertex by vertex.</summary>
        internal sealed class Worn
        {
            public Fitted Of;
            public Is[] What;
            public bool[] Bare, May;                // certainly the face's skin; could be skin
            public Vector3[] Colour;                // of the picture there
            public int[] J; public float[] W;       // on the head's skeleton
            public bool[] Fits;                     // every joint it needs is there
            public float[] Held;                    // how much the head holds it
            public Vector3[] Shift, Fat, Thin;
        }

        /// <summary>Everything a suit needs to know to leave things to its wearer.</summary>
        internal sealed class ForSuit
        {
            public readonly List<Worn> Parts = new List<Worn>();
            public Vector3? Tone;                   // the skin's own colour, or null when it hasn't a human's
            public Vector3 HeadAt;                  // the head's skeleton in the body's
            public Vector3[] Eye;                   // the middle of the left and right eyeball, or null
            public Vector3[] EyeShift = new Vector3[2];
            public float Iris = SonyIris;           // how far round the eyeball it goes, in degrees
            public bool HasHair, HasBeard;
            internal bool[] OnHead;                 // of the body's joints: the head and what is on it
            /// <summary>Whether the avatar's face settings suit this head; if not, why.</summary>
            public bool FaceFits = true; public string FaceWhy;
            /// <summary>The eyeballs lie on the avatar's eye joints, so those can turn them.</summary>
            public bool EyesTurn;
            private Dictionary<(float, float, float), List<(Worn, int)>> _at;
            public (Worn W, int V) Find(Vector3 p, Vector3 n)
            {
                if (_at == null)
                {
                    _at = new Dictionary<(float, float, float), List<(Worn, int)>>();
                    foreach (var w in Parts) for (int v = 0; v < w.Of.P.Length; v++) { var k = (w.Of.P[v].X, w.Of.P[v].Y, w.Of.P[v].Z); if (!_at.TryGetValue(k, out var l)) _at[k] = l = new List<(Worn, int)>(1); l.Add((w, v)); }
                }
                return _at.TryGetValue((p.X, p.Y, p.Z), out var x) ? x.Count == 1 ? x[0] : x.OrderByDescending(q => Vector3.Dot(q.Item1.Of.N[q.Item2], n)).First() : default;
            }

            internal const float SonyIris = 22;
            private static readonly (float Angle, float Out)[] SonyEye = { (0, 0), (11, 0.113f), (22, 0.217f), (32, 0.287f), (45, 0.364f), (60, 0.420f), (70, 0.450f), (80, 0.472f), (90, 0.490f), (180, 0.498f) };
            /// <summary>Where a place on an eyeball is in Sony's eye pictures: seen from the front, with the iris where the model had its own.</summary>
            public Vector2 EyeUv(Vector3 p, bool shifted)
            {
                int e = p.X > (Eye[0].X + Eye[1].X) / 2 ? 0 : 1;
                var d = p - Eye[e] - (shifted ? EyeShift[e] : default);
                float angle = (float)(Math.Acos(Math.Max(-1, Math.Min(1, d.Z / Math.Max(1e-9f, d.Length())))) * 180 / Math.PI);
                angle = angle <= Iris ? angle * SonyIris / Iris : SonyIris + (angle - Iris) * (180 - SonyIris) / (180 - Iris);
                int i = 1; while (i < SonyEye.Length - 1 && SonyEye[i].Angle < angle) i++;
                var (a, b) = (SonyEye[i - 1], SonyEye[i]);
                float r = a.Out + (b.Out - a.Out) * Math.Min(1, (angle - a.Angle) / (b.Angle - a.Angle)), flat = Math.Max(1e-9f, new Vector2(d.X, d.Y).Length());
                return new Vector2(0.5f - r * d.X / flat, 0.5f - r * d.Y / flat);
            }
        }

        private static readonly Regex HairName = new Regex("hair|fringe|bangs|ponytail|pigtail|braid|\\bwig\\b|\\bafro\\b|dreads", RegexOptions.IgnoreCase), NotHair = new Regex("hair_?-?(band|clip|tie|pin|net|bow|cap)|brow|lash|chair|hairless", RegexOptions.IgnoreCase),
            BeardName = new Regex("beard|must|goatee|stubble|sideburn|facial_?-?hair|face_?-?hair", RegexOptions.IgnoreCase), SkinName = new Regex("skin|body|head|face|arm|leg|hand|foot|feet|torso|neck|flesh", RegexOptions.IgnoreCase),
            ClothName = new Regex("dress|skirt|(?<![a-z])bra(?![a-z])|bikini|sock|boot|belt|(?<![a-z])bag|suit(?!e)|armou?r|metal|sleeve|coat|trouser|jean|short|pant|shirt|jacket|cloth|glove|shoe|hat(?![a-z])|helm|glass|goggle|mask|scarf|collar|hood|weapon|horn|crown|earring|wing|tail", RegexOptions.IgnoreCase),
            CorneaName = new Regex("cornea|(?<![a-z])(wet|tear|gloss|reflect|spec|shine|glass|caustic|occlusion|shadow)", RegexOptions.IgnoreCase);

        /// <summary>After Fit: what the finished parts are, and their weights on the head's skeleton.</summary>
        internal ForSuit Suited(List<Fitted> done)
        {
            var body = RigBody.Of(Female);
            var head = _limb[(int)Seg.Head].Move;
            float eyes = Vector3.Distance((this[RigPoint.EyeIn] + this[RigPoint.EyeOut]) / 2, (this[RigPoint.EyeIn, true] + this[RigPoint.EyeOut, true]) / 2);
            float lips = this[RigPoint.Lips].Y, brow = this[RigPoint.Brow].Y, top = this[RigPoint.Top].Y;
            var onHead = body.Skeleton.Joints.Select((j, i) => { for (int k = i; k >= 0; k = body.Skeleton.Joints[k].Parent) if (k == body.Index("head")) return true; return false; }).ToArray();
            var o = new ForSuit { HeadAt = body.HeadAt, OnHead = onHead };
            var hands = body.Skeleton.Joints.Select((j, i) => { for (int k = i; k >= 0; k = body.Skeleton.Joints[k].Parent) if (k == body.Index("lefthand") || k == body.Index("righthand")) return true; return false; }).ToArray();
            var balls = new List<(Worn W, int[] At, Vector3 C, float R, bool Clear)>[] { new List<(Worn, int[], Vector3, float, bool)>(), new List<(Worn, int[], Vector3, float, bool)>() };
            var maybe = new List<(Worn W, int[] At)>();

            // the piece with the tip of the nose is the face; hair may move with it a little too
            bool nosed = false;
            bool Nosed(Part p, int[] at) => at.Length > 30 && at.Any(v => Vector3.DistanceSquared(p.P[v], this[RigPoint.Nose]) < 0.03f * eyes * eyes || Vector3.DistanceSquared(p.P[v], this[RigPoint.LipTop]) < 0.03f * eyes * eyes);
            foreach (var f in done) if (f.From.Moves) nosed |= Pieces(f.From).Any(x => Nosed(f.From, x.Vertices));

            // what is what
            foreach (var f in done)
            {
                int n = f.P.Length; var p = f.From;
                var w = new Worn { Of = f, What = new Is[n], Bare = new bool[n], May = new bool[n], Colour = Colours(p), Held = new float[n], Shift = new Vector3[n], Fat = new Vector3[n], Thin = new Vector3[n], J = new int[4 * n], W = new float[4 * n], Fits = new bool[n] };
                o.Parts.Add(w);
                for (int k = 0; k < 4 * n; k++) if (onHead[f.J[k]]) w.Held[k / 4] += f.W[k];
                string own = p.Name, names = NamesOf(p);
                var mat = p.Source.Material >= 0 && p.Source.Material < Doc.Materials.Count ? Doc.Materials[p.Source.Material] : null;
                int[] kind = new int[n]; Vector3[] centre = null;
                if (p.Moves) (kind, centre) = KindsOf(p, done);
                bool beard = BeardName.IsMatch(names) && !SkinName.IsMatch(own), hair = !beard && HairName.IsMatch(names) && !NotHair.IsMatch(names) && !(SkinName.IsMatch(own) && !HairName.IsMatch(own));
                bool clothes = ClothName.IsMatch(own) || ClothName.IsMatch(mat?.Name ?? "") && !SkinName.IsMatch(own), cloth = clothes || NotFace.IsMatch(own);
                var moved = new bool[n];
                foreach (var s in f.Shapes.Where(s => HmFaceShapes.IsFace(s.Name))) foreach (int v in s.Vertices) moved[v] = true;
                foreach (var (at, _) in Pieces(p))
                {
                    int k = kind[at[0]];
                    if (k == 1)
                    {
                        var c = Ball(at.Select(v => f.P[v]).ToArray(), at.Select(v => f.P[v]).Aggregate((a, b) => a + b) / at.Length);
                        balls[centre[at[0]].X > this[RigPoint.Head].X ? 0 : 1].Add((w, at, c, at.Max(v => Vector3.Distance(f.P[v], c)), mat != null && (mat.AlphaMode == "BLEND" || CorneaName.IsMatch(names))));
                    }
                    var what = k == 1 ? Is.Eye : k == 2 ? Is.LowTeeth : k == 3 ? Is.HighTeeth : k == 4 ? Is.Lash : beard ? Is.Beard : hair ? Is.Hair : Is.Other;
                    foreach (int v in at) w.What[v] = what;
                    if (what != Is.Other) continue;
                    float held = at.Average(v => w.Held[v]);
                    bool face = !cloth && at.Count(v => moved[v]) > 0.02f * at.Length && at.Length > 30 && (!nosed || Nosed(p, at));
                    if (face) foreach (int v in at) w.Bare[v] = moved[v] && p.P[v].Z > this[RigPoint.Head].Z;
                    bool hand = at.Any(v => Enumerable.Range(4 * v, 4).Any(q => f.W[q] > 0.5f && hands[f.J[q]]));
                    if (!cloth) foreach (int v in at) w.May[v] = face || hand;
                    // on top of the head, not the face, and no hat: perhaps hair
                    if (!cloth && !face && !hand && held > 0.85f && at.Average(v => p.P[v].Y) > lips && at.Max(v => p.P[v].Y) > brow + 0.35f * (top - brow) && at.Length >= 12) maybe.Add((w, at));
                }
            }

            // the skin's own colour: from the cheeks, nose and forehead
            var cheek = new HashSet<uint>(new[] { "cheekraise_l", "cheekraise_r", "nosewrinkler_l", "nosewrinkler_r", "innerbrowraise_l", "innerbrowraise_r", "lipcornerpuller_l", "lipcornerpuller_r" }.Select(HmCore.HashName));
            var tones = o.Parts.SelectMany(w => w.Of.Shapes.Where(s => cheek.Contains(s.Name)).SelectMany(s => s.Vertices).Distinct().Where(v => w.Bare[v] && w.What[v] == Is.Other).Select(v => w.Colour[v])).ToList();
            if (tones.Count < 8) tones = o.Parts.SelectMany(w => Enumerable.Range(0, w.What.Length).Where(v => w.What[v] == Is.Other && w.Held[v] > 0.9f && (w.Bare[v] || SkinName.IsMatch(NamesOf(w.Of.From)))).Select(v => w.Colour[v])).ToList();
            var tone = SkinTone.Middle(tones);
            // a face without a picture is a robot's or a doll's, unless it is called skin
            bool flat = !o.Parts.Any(w => w.Bare.Contains(true) && w.Of.From.Source.Material is int at && at >= 0 && at < Doc.Materials.Count && Doc.Materials[at].Textures.ContainsKey("colourMap")) && !done.Any(f => f.From.Moves && Regex.IsMatch(NamesOf(f.From), "skin|flesh|(?<!sur)face", RegexOptions.IgnoreCase));
            if (tone != null && !flat && SkinTone.Human(tone.Value)) o.Tone = tone;
            if (o.Tone != null) foreach (var (w, at) in maybe)       // only a person's: a helmet or an antenna is no hair
            {
                var c = SkinTone.Middle(at.Select(v => w.Colour[v]).ToList()).Value;
                if (tone != null && SkinTone.Like(c, tone.Value) < 0.3f && !SkinName.IsMatch(w.Of.From.Name) || tone != null && SkinTone.Like(c, tone.Value) < 0.05f) foreach (int v in at) { w.What[v] = Is.Hair; w.May[v] = false; }
            }
            if (o.Tone != null)
                foreach (var w in o.Parts)
                {
                    // bare arms and legs: nearly all of it when nothing in its name says so
                    string names = NamesOf(w.Of.From);
                    if (NotFace.IsMatch(w.Of.From.Name) || ClothName.IsMatch(names)) continue;
                    foreach (var (at, _) in Pieces(w.Of.From)) if (w.What[at[0]] == Is.Other && !w.May[at[0]] && at.Count(v => SkinTone.Like(w.Colour[v], o.Tone.Value) > 0.6f) > (SkinName.IsMatch(names) ? 0.35f : 0.85f) * at.Length) foreach (int v in at) w.May[v] = true;
                }
            o.HasHair = o.Parts.Any(w => w.What.Contains(Is.Hair)); o.HasBeard = o.Parts.Any(w => w.What.Contains(Is.Beard));

            // the eyes
            Vector3 Mid(bool r) => Vector3.Transform((this[RigPoint.EyeIn, r] + this[RigPoint.EyeOut, r]) / 2, head);
            var to = new Vector3[2];
            if (balls.All(b => b.Count > 0))
            {
                foreach (var b in balls) if (b.Any(x => !x.Clear)) foreach (var x in b.Where(x => x.Clear)) foreach (int v in x.At) x.W.What[v] = Is.Hidden;      // the clear shell in front
                var main = balls.Select(b => b.OrderBy(x => x.Clear).ThenByDescending(x => x.R * Math.Min(1, x.At.Length / 40f)).First()).ToArray();
                o.Eye = main.Select(x => x.C).ToArray();
                o.Iris = IrisOf(balls, o.Eye) ?? ForSuit.SonyIris;
                for (int e = 0; e < 2; e++) to[e] = body.EyeAt[e] - o.Eye[e];
            }
            else
                for (int e = 0; e < 2; e++) to[e] = (AvatarAt(RigPoint.EyeIn, e == 1, Female) + AvatarAt(RigPoint.EyeOut, e == 1, Female)) / 2 - Mid(e == 1);

            // the head moves so that the eyes come to lie on their joints
            var both = (to[0] + to[1]) / 2; both.X = 0;
            float off = Math.Max((to[0] - both).Length(), (to[1] - both).Length());
            if (both.Length() > 0.045f || off > 0.014f) { o.FaceFits = false; o.FaceWhy = "its eyes are too far from where an avatar has them"; }
            if (FaceSize > 1.35f || FaceSize < 0.75f) { o.FaceFits = false; o.FaceWhy = "its head is much bigger or smaller than an avatar's"; }
            if (Face == RigFace.None) { o.FaceFits = false; o.FaceWhy = "its face doesn't move"; }
            o.EyesTurn = both.Length() <= 0.045f && off <= 0.014f;
            if (!o.EyesTurn) { both = default; to[0] = to[1] = default; }
            var rest = to.Select(t => { var d = t - both; return d * Math.Min(1, 0.012f / Math.Max(1e-6f, d.Length())); }).ToArray();
            for (int e = 0; e < 2; e++) o.EyeShift[e] = both + rest[e];
            float reach = 0.45f * eyes * _scale;
            var at0 = o.Eye ?? new[] { Mid(false), Mid(true) };
            int neck = body.Index("neck"), neck1 = body.Index("neck1");
            foreach (var w in o.Parts)
                for (int v = 0; v < w.What.Length; v++)
                {
                    if (w.What[v] == Is.Eye || w.What[v] == Is.Hidden) { w.Shift[v] = o.EyeShift[Vector3.DistanceSquared(w.Of.P[v], at0[0]) < Vector3.DistanceSquared(w.Of.P[v], at0[1]) ? 0 : 1]; continue; }
                    float h = w.Held[v];
                    if (h > 0) for (int e = 0; e < 2; e++) w.Shift[v] += rest[e] * (h * (float)Math.Exp(-Vector3.DistanceSquared(w.Of.P[v], at0[e]) / (reach * reach)));
                    for (int k = 4 * v; k < 4 * v + 4; k++) h += w.Of.W[k] * (w.Of.J[k] == neck1 ? 0.66f : w.Of.J[k] == neck ? 0.33f : 0);
                    w.Shift[v] += both * Math.Min(1, h);
                }

            HeadWeights(body, o, eyes);
            Build(body, o);
            return o;
        }

        /// <summary>The colour of each vertex in the file's pictures.</summary>
        private Vector3[] Colours(Part p)
        {
            var mat = p.Source.Material >= 0 && p.Source.Material < Doc.Materials.Count ? Doc.Materials[p.Source.Material] : null;
            var tint = mat == null ? new Vector3(1) : new Vector3((float)mat.BaseColor[0], (float)mat.BaseColor[1], (float)mat.BaseColor[2]);
            var pic = mat != null && mat.Textures.TryGetValue("colourMap", out int c) && c >= 0 && c < Doc.Images.Count ? Doc.Images[c].Rgba : null;
            if (pic == null) return Enumerable.Repeat(tint * 255, p.P.Length).ToArray();
            return p.Source.U.Take(p.P.Length).Select(u => Pick(pic, new Vector2((float)u.U, (float)(Doc.DefaultFlipV ? 1 - u.V : u.V)))).ToArray();
        }
        private static Vector3 Pick(RgbaImage pic, Vector2 u)
        {
            int x = Math.Min(pic.Width - 1, Math.Max(0, (int)((u.X - Math.Floor(u.X)) * pic.Width))), y = Math.Min(pic.Height - 1, Math.Max(0, (int)((u.Y - Math.Floor(u.Y)) * pic.Height))), i = 4 * (y * pic.Width + x);
            return new Vector3(pic.Data[i], pic.Data[i + 1], pic.Data[i + 2]);
        }

        /// <summary>How many degrees round the eyeball the iris goes: where the picture turns from the white's colour into another. Null when that can't be seen.</summary>
        private float? IrisOf(List<(Worn W, int[] At, Vector3 C, float R, bool Clear)>[] balls, Vector3[] middle)
        {
            var found = new List<float>();
            for (int e = 0; e < 2; e++)
            {
                const float Bin = 2.5f;
                var sum = new Vector3[26]; var many = new int[26];
                foreach (var b in balls[e].Where(x => !x.Clear || balls[e].All(y => y.Clear)))
                {
                    var p = b.W.Of.From; var here = new HashSet<int>(b.At);
                    var mat = p.Source.Material >= 0 && p.Source.Material < Doc.Materials.Count ? Doc.Materials[p.Source.Material] : null;
                    var pic = mat != null && mat.Textures.TryGetValue("colourMap", out int c) && c >= 0 && c < Doc.Images.Count ? Doc.Images[c].Rgba : null;
                    if (pic == null) continue;
                    Vector2 U(int v) { var u = p.Source.U[v]; return new Vector2((float)u.U, (float)(Doc.DefaultFlipV ? 1 - u.V : u.V)); }
                    for (int t = 0; t < p.Tris.Length; t += 3)
                    {
                        int i0 = p.Tris[t], i1 = p.Tris[t + 1], i2 = p.Tris[t + 2];
                        if (!here.Contains(i0)) continue;
                        for (int a = 0; a <= 8; a++) for (int k = 0; k + a <= 8; k++)
                        {
                            float u = a / 8f, w = k / 8f;
                            var d = b.W.Of.P[i0] * (1 - u - w) + b.W.Of.P[i1] * u + b.W.Of.P[i2] * w - middle[e];
                            int bin = (int)(Math.Acos(Math.Max(-1, Math.Min(1, d.Z / Math.Max(1e-9f, d.Length())))) * 180 / Math.PI / Bin);
                            if (bin >= sum.Length) continue;
                            sum[bin] += Pick(pic, U(i0) * (1 - u - w) + U(i1) * u + U(i2) * w); many[bin]++;
                        }
                    }
                }
                var ring = sum.Select((s, i) => many[i] > 0 ? s / many[i] : (Vector3?)null).ToArray();
                var white = Enumerable.Range(7, ring.Length - 7).Where(i => ring[i] != null).Select(i => ring[i]).OrderByDescending(r => r.Value.X + r.Value.Y + r.Value.Z).FirstOrDefault();      // it gets redder further back
                if (white == null) continue;
                float most = Enumerable.Range(0, 16).Where(i => ring[i] != null).Select(i => Vector3.Distance(ring[i].Value, white.Value)).DefaultIfEmpty(0).Max();
                if (most < 40) continue;
                for (int i = Array.IndexOf(ring, white); i >= 3; i--) if (ring[i] != null && Vector3.Distance(ring[i].Value, white.Value) > 0.4f * most) { found.Add((i + 0.5f) * Bin); break; }
            }
            if (found.Count == 0) return null;
            return Math.Max(12, Math.Min(45, found.Average()));
        }

        /// <summary>The joints that hold the game's own hair (some names aren't known, only their hashes): the skull's, not the ears' or cheeks'.</summary>
        private static readonly HashSet<uint> HairJoints = new HashSet<uint> { 0x1dbe6489, 0xbe4dcb52, 0xe317a0ed, 0xac69e95a, 0x40b02619, 0x6bae1fd8, 0xb17ff34e, HmCore.HashName("null"), HmCore.HashName("head") };

        /// <summary>Weights on the head's skeleton: each place moves with the joints of the place of the avatar's head it lies on.</summary>
        private void HeadWeights(RigBody body, ForSuit o, float eyes)
        {
            var skins = body.Parts.Where(p => p.Surface == AvatarSurface.HeadSkin).OrderByDescending(p => p.P.Length).ToList();
            var warp = Stretch(skins[0], out _);
            int joints = body.HeadSkeleton.Joints.Count;
            var sp = new List<Vector3>(); var sn = new List<Vector3>(); var sj = new List<int>(); var sw = new List<float>();
            foreach (var s in skins)
            {
                var at = s.P.Select(warp.At).ToArray();
                sp.AddRange(at); sn.AddRange(Normals(at, s.Tris)); sj.AddRange(s.HeadJ); sw.AddRange(s.HeadW);
            }
            var near = new NearPoints(sp.ToArray(), 0.12f * eyes);
            // the upper teeth stand still in the jaw: all teeth and the tongue take theirs, the jaw's movement comes from the shapes
            var bite = body.Parts.Where(p => p.Surface == AvatarSurface.Teeth).OrderBy(p => p.Shapes.Count).First();
            var biteAt = bite.P.Select(warp.At).ToArray();
            int ball(int e) => body.EyeJoint[e];
            var common = body.Skeleton.Joints.Select(j => body.HeadSkeleton.IndexOf(j.Hash)).ToArray();
            var forHair = body.HeadSkeleton.Joints.Select(j => HairJoints.Contains(j.Hash)).ToArray();
            foreach (var w in o.Parts)
            {
                var p = w.Of.From; int n = w.What.Length;
                var dense = new float[n * joints];
                bool any = w.Held.Any(h => h > 0);
                Parallel.For(0, n, v =>
                {
                    w.Fits[v] = true;
                    for (int k = 4 * v; k < 4 * v + 4; k++) if (w.Of.W[k] > 0.02f && w.Held[v] < 0.98f) { int c = common[w.Of.J[k]]; if (c < 0) w.Fits[v] = false; }
                    if (!any || w.Held[v] <= 0) return;
                    void Take(int j, float much) => dense[v * joints + j] += much;
                    var q = p.P[v];
                    switch (w.What[v])
                    {
                        case Is.Eye: case Is.Hidden: if (!o.EyesTurn) Take(common[body.Index("head")], 1); else Take(ball(Vector3.DistanceSquared(w.Of.P[v], (o.Eye ?? body.EyeAt)[0]) < Vector3.DistanceSquared(w.Of.P[v], (o.Eye ?? body.EyeAt)[1]) ? 0 : 1), 1); return;
                        case Is.LowTeeth: case Is.HighTeeth:
                            foreach (var (i, much) in Near(biteAt, q, 6)) for (int k = 4 * i; k < 4 * i + 4; k++) if (bite.HeadW[k] > 0) Take(bite.HeadJ[k], bite.HeadW[k] * much);
                            return;
                    }
                    bool loose = w.What[v] == Is.Hair || w.What[v] == Is.Beard || w.What[v] == Is.Lash;
                    var found = near.Find(q, 10, 6 * eyes);
                    if (found.Count == 0) { Take(common[body.Index("head")], 1); return; }
                    foreach (var (i, far) in found)
                    {
                        // the other lip may be just as near, but looks the other way
                        float side = loose ? 1 : Math.Max(0.02f, Vector3.Dot(sn[i], p.N[v]));
                        float much = side * side / (far * far + 0.0004f * eyes * eyes);
                        for (int k = 4 * i; k < 4 * i + 4; k++) if (sw[k] > 0 && (w.What[v] != Is.Hair || forHair[sj[k]])) Take(sj[k], sw[k] * much);
                    }
                    if (w.What[v] == Is.Hair) Take(common[body.Index("head")], 1e-3f);
                });
                // shares to one, then the edges softer
                void One() => Parallel.For(0, n, v => { float all = 0; for (int j = 0; j < joints; j++) all += dense[v * joints + j]; if (all > 0) for (int j = 0; j < joints; j++) dense[v * joints + j] /= all; });
                One();
                bool stiff = w.What.All(x => x == Is.Eye || x == Is.Hidden);
                if (any && !stiff)
                {
                    var before = (float[])dense.Clone();
                    Soften(p, dense, joints, 3, 0.12f * eyes);
                    for (int v = 0; v < n; v++) if (w.What[v] == Is.Eye || w.What[v] == Is.Hidden) Array.Copy(before, v * joints, dense, v * joints, joints);
                    One();
                }
                Parallel.For(0, n, v =>
                {
                    float held = Math.Min(1, w.Held[v]);
                    var d = new float[joints];
                    for (int j = 0; j < joints; j++) d[j] = dense[v * joints + j] * held;
                    for (int k = 4 * v; k < 4 * v + 4; k++) if (w.Of.W[k] > 0) { int c = common[w.Of.J[k]]; if (c >= 0 && !(held > 0 && o.OnHead[w.Of.J[k]])) d[c] += w.Of.W[k]; }
                    var best = Enumerable.Range(0, joints).Where(j => d[j] > 0).OrderByDescending(j => d[j]).Take(4).ToArray();
                    float sum = best.Sum(j => d[j]);
                    if (sum <= 0) { w.J[4 * v] = 0; w.W[4 * v] = 1; w.Fits[v] = false; return; }
                    for (int k = 0; k < 4; k++) { w.J[4 * v + k] = k < best.Length ? best[k] : best[0]; w.W[4 * v + k] = k < best.Length ? d[best[k]] / sum : 0; }
                });
            }
        }

        /// <summary>How the body gets heavier and thinner: like the nearest places of the avatar's own body and clothes that the same joints hold.</summary>
        private static void Build(RigBody body, ForSuit o)
        {
            var parts = body.Parts.Where(p => p.Surface == AvatarSurface.Cloth || p.Surface == AvatarSurface.BodySkin || p.Surface == AvatarSurface.HeadSkin).ToList();
            var at = parts.SelectMany(p => p.P).ToArray(); var fat = parts.SelectMany(p => p.Fat).ToArray(); var thin = parts.SelectMany(p => p.Thin).ToArray();
            var j = parts.SelectMany(p => p.J).ToArray(); var w = parts.SelectMany(p => p.W).ToArray();
            var near = new NearPoints(at, 0.03f);
            foreach (var x in o.Parts)
            {
                Parallel.For(0, x.What.Length, v =>
                {
                    if (x.What[v] == Is.Eye || x.What[v] == Is.Hidden || x.What[v] == Is.LowTeeth || x.What[v] == Is.HighTeeth) return;
                    float all = 0; Vector3 a = default, b = default;
                    foreach (var (i, far) in near.Find(x.Of.P[v], 16, 0.5f))
                    {
                        float alike = 0.03f;
                        for (int k = 0; k < 4; k++) for (int l = 0; l < 4; l++) if (x.Of.J[4 * v + k] == j[4 * i + l]) alike += x.Of.W[4 * v + k] * w[4 * i + l];
                        float much = alike / (far * far + 4e-5f);
                        a += fat[i] * much; b += thin[i] * much; all += much;
                    }
                    if (all > 0) { x.Fat[v] = a / all; x.Thin[v] = b / all; }
                });
                // smooth, and the same for vertices in the same place
                var move = new float[6 * x.What.Length];
                for (int v = 0; v < x.What.Length; v++) { x.Fat[v].CopyTo(move, 6 * v); x.Thin[v].CopyTo(move, 6 * v + 3); }
                float size = x.Of.From.P.Length == 0 ? 1 : Vector3.Distance(x.Of.From.P.Aggregate(Vector3.Min), x.Of.From.P.Aggregate(Vector3.Max)) / Math.Max(1e-9f, Vector3.Distance(x.Of.P.Aggregate(Vector3.Min), x.Of.P.Aggregate(Vector3.Max)));
                Soften(x.Of.From, move, 6, 3, 0.02f * size);
                for (int v = 0; v < x.What.Length; v++) { x.Fat[v] = new Vector3(move[6 * v], move[6 * v + 1], move[6 * v + 2]); x.Thin[v] = new Vector3(move[6 * v + 3], move[6 * v + 4], move[6 * v + 5]); }
            }
        }
    }
}
