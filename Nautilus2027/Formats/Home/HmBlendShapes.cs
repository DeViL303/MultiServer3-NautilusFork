#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

// MDL blend shapes ("blend targets"), from Hub::HomSubMeshDef in the 1.82.09 developer build and the avatar head models:
//   mesh record +40  number of shapes
//   mesh record +44  -> { name hash, shape number } sorted by hash
//   mesh record +48  -> count, stride, field hash (IN.position), 5 x 0, then per shape { vertices, scale (float), -> data }
//   shape data       { u16 vertex, s16 dx, dy, dz } : offset = d / 32767 * scale
// Names used by avatars: the head's heritage and lip shapes, and "fatshape" / "thinshape" on the body and its clothing.
namespace Nautilus2027.Formats.Home
{
    public sealed class HmBlendShape
    {
        public uint Name;
        /// <summary>The name as text, when it is known.</summary>
        public string Text;
        public int[] Vertices;
        public float[] Offsets;     // xyz per listed vertex
        /// <summary>The scale the offsets were stored with (0 = work it out), so a model that is only read and written stays the same.</summary>
        public float Scale;
        /// <summary>Only the name is there, as for some of the game's own eyelashes and beards: it moves nothing.</summary>
        public bool NameOnly;
    }

    public static class HmBlendShapes
    {
        /// <summary>The blend shapes of one mesh of an HM model (empty if it has none).</summary>
        public static List<HmBlendShape> Read(byte[] d, int mesh)
        {
            int S(int o) => HmCoreBE.S32(d, o);
            int Rel(int o)
            {
                int v = S(o);
                if (v == 0) return 0;
                long t = (long)o + v;
                if (t < 0 || t >= d.Length) throw new InvalidDataException("a blend shape offset points outside the model");
                return (int)t;
            }
            var list = new List<HmBlendShape>();
            try
            {
                int b = Rel(16) + 76 * mesh, count = S(b + 40);
                int names = Rel(b + 44), data = Rel(b + 48);
                if (count <= 0 || count > 4096 || names == 0 || data == 0) return list;
                int filled = Enumerable.Range(0, count).Count(k => S(names + 8 * k + 4) != -1);
                if (S(data) != filled || HmCoreBE.U32(d, data + 8) != HmCore.HPosition) return list;
                int verts = S(b + 16);
                for (int i = 0; i < count; i++)
                {
                    int n = S(names + 8 * i + 4);
                    if (n == -1) { list.Add(new HmBlendShape { Name = HmCoreBE.U32(d, names + 8 * i), Vertices = Array.Empty<int>(), Offsets = Array.Empty<float>(), NameOnly = true }); continue; }
                    if (n < 0 || n >= count) continue;
                    int e = data + 32 + 12 * n, size = S(e), at = Rel(e + 8);
                    double scale = HmCoreBE.F32(d, e + 4);
                    if (size < 0 || size > verts) throw new InvalidDataException("a blend shape lists more vertices than the mesh has");
                    var s = new HmBlendShape { Name = HmCoreBE.U32(d, names + 8 * i), Vertices = new int[size], Offsets = new float[size * 3], Scale = (float)scale };
                    for (int k = 0; k < size; k++)
                    {
                        int o = at + 8 * k, v = HmCoreBE.U16(d, o);
                        s.Vertices[k] = v < verts ? v : 0;
                        for (int c = 0; c < 3; c++) s.Offsets[3 * k + c] = v < verts ? (float)(HmCoreBE.S16(d, o + 2 + 2 * c) * scale / 32767) : 0;
                    }
                    list.Add(s);
                }
                return list;
            }
            catch (ArgumentOutOfRangeException) { throw new InvalidDataException("the model's blend shapes are cut short"); }
        }

        /// <summary>The names table (+44) and the data block (+48) of a mesh's blend shapes, laid out as in Home's own models.</summary>
        public static (byte[] Names, byte[] Data) Write(IList<HmBlendShape> shapes)
        {
            // a shape that is only a name has no place in the data
            var place = new uint[shapes.Count];
            uint filled = 0;
            for (int i = 0; i < place.Length; i++) place[i] = shapes[i].NameOnly ? uint.MaxValue : filled++;
            var names = new byte[8 * shapes.Count];
            var order = Enumerable.Range(0, shapes.Count).OrderBy(i => shapes[i].Name).ToList();
            for (int k = 0; k < order.Count; k++)
            {
                HmCore.PutU32(names, 8 * k, shapes[order[k]].Name);
                HmCore.PutU32(names, 8 * k + 4, place[order[k]]);
            }
            shapes = shapes.Where(s => !s.NameOnly).ToList();
            int count = shapes.Count;
            static int Up(int n) => (n + 15) & ~15;
            int size = Up(32 + 12 * count);
            var starts = new int[count];
            for (int i = 0; i < count; i++) { starts[i] = size; size = Up(size + 8 * shapes[i].Vertices.Length); }
            var data = new byte[size];
            HmCore.PutU32(data, 0, (uint)count);
            HmCore.PutU32(data, 4, 28);
            HmCore.PutU32(data, 8, HmCore.HPosition);
            for (int i = 0; i < count; i++)
            {
                var s = shapes[i];
                int n = s.Vertices.Length, e = 32 + 12 * i;
                float scale = 0;
                foreach (float v in s.Offsets) scale = Math.Max(scale, Math.Abs(v));
                if (s.Scale >= scale && s.Scale < scale * 1.001f) scale = s.Scale;
                HmCore.PutU32(data, e, (uint)n);
                HmCore.PutF32(data, e + 4, scale);
                HmCore.PutU32(data, e + 8, (uint)(starts[i] - (e + 8)));
                // each vertex once, in order, as the game's own files have it
                var sorted = Enumerable.Range(0, n).OrderBy(k => s.Vertices[k]).ToList();
                for (int k = 0; k < n; k++)
                {
                    int o = starts[i] + 8 * k, from = sorted[k];
                    HmCore.PutU16(data, o, (ushort)s.Vertices[from]);
                    for (int c = 0; c < 3; c++)
                        HmCore.PutS16(data, o + 2 + 2 * c, (short)(scale > 0 ? Math.Max(-32767, Math.Min(32767, HmCore.JsRound(s.Offsets[3 * from + c] / (double)scale * 32767))) : 0));
                }
            }
            return (names, data);
        }

        /// <summary>
        /// The shapes of one element: source vertex numbers are translated by <paramref name="remap"/> (null = unchanged),
        /// vertices that aren't in the element are left out.
        /// </summary>
        public static List<HmBlendShape> ForElement(List<SourceShape> shapes, IDictionary<int, int> remap, int vertexCount)
        {
            var outL = new List<HmBlendShape>();
            if (shapes == null) return outL;
            foreach (var s in shapes)
            {
                var at = new SortedDictionary<int, V3>();
                foreach (var kv in s.Offsets)
                {
                    int v = kv.Key;
                    if (remap != null && !remap.TryGetValue(v, out v)) continue;
                    if (v >= 0 && v < vertexCount) at[v] = kv.Value;
                }
                if (at.Count == 0) continue;
                outL.Add(new HmBlendShape
                {
                    Name = HmCore.ParseHash(s.Name),
                    Text = s.Name,
                    Vertices = at.Keys.ToArray(),
                    Offsets = at.Values.SelectMany(d => new[] { (float)d.X, (float)d.Y, (float)d.Z }).ToArray(),
                });
            }
            return outL;
        }
    }

    /// <summary>
    /// The blend shape names the game drives by itself on an avatar: its face controls (blinking, emotes, talking) and the
    /// body weight slider. It connects them by name for every model an avatar wears, but only looks in certain meshes:
    ///   - the first mesh of the model gets all of them (unless a mesh carries the avatar head's own mesh name);
    ///   - a mesh named like the avatar's eyelash mesh gets the eyelid shapes, one named like its lower teeth the jaw shapes.
    /// From Hub::ControlRigMapping::Initialise and the face rig tables of the 1.82.09 developer and 1.86 builds.
    /// </summary>
    public static class HmFaceShapes
    {
        private static readonly string[] Eyes =
        {
            "blink_l", "blink_r", "upperlidraiser_l", "upperlidraiser_r", "lowerlidraiser_l", "lowerlidraiser_r", "cheekraise_l", "cheekraise_r",
            // stand-ins: the original names of these two aren't known, but they have the same hash (0x4dfdca09, 0xaa727231)
            "eyes_down_mlkteq", "lids_lookup_afqhkbq",
        };
        private static readonly string[] Jaw = { "jawopen", "jawleft", "jawright", "jawin", "jawout" };
        private static readonly string[] Rest =
        {
            "innerbrowraise_l", "innerbrowraise_r", "outerbrowraise_l", "outerbrowraise_r", "browlowerer_l", "browlowerer_r", "browsnarl_l", "browsnarl_r",
            "nosewrinkler_l", "nosewrinkler_r", "upperlipraise_l", "upperlipraise_r", "lipcornerpuller_l", "lipcornerpuller_r",
            "lipcornerdepress_l", "lipcornerdepress_r", "lipstretch_l", "lipstretch_r", "oo", "ee", "pout", "liptightener",
            "lipswingleft", "lipswingright", "upperlipsuck", "lowerlipsuck", "upperlipraise", "lowerlipdepress",
        };
        private static readonly string[] Body = { "fatshape", "thinshape", "fat_head", "thin_head" };

        /// <summary>Every known name, in a sensible order.</summary>
        public static readonly string[] Names = Eyes.Concat(Rest).Concat(Jaw).Concat(Body).ToArray();

        private static readonly HashSet<uint> EyeSet = Set(Eyes), JawSet = Set(Jaw), FaceSet = Set(Eyes.Concat(Rest).Concat(Jaw)), KnownSet = Set(Names);
        private static HashSet<uint> Set(IEnumerable<string> n) => new HashSet<uint>(n.Select(HmCore.HashName));

        // avatar skeletons: body and face, male and female
        private const uint MaleBody = 0x51ec8e29, FemaleBody = 0x2da3bc3f, MaleFace = 0xde082e6b, FemaleFace = 0x8b2a7276;
        // mesh names in the face rig tables: head, eyelashes, lower teeth
        private const uint MaleHead = 0x4d599567, MaleLashes = 0xc35608bb, MaleTeeth = 0x6d318920;
        private const uint FemaleHead = 0x92ad1ff9, FemaleLashes = 0xf81342a4, FemaleTeeth = 0xddd5a33a;

        public static bool IsAvatarSkeleton(uint key) => key == MaleBody || key == FemaleBody || key == MaleFace || key == FemaleFace;
        public static bool IsKnown(uint name) => KnownSet.Contains(name);
        public static bool IsKnown(string name) => IsKnown(HmCore.ParseHash(name));
        public static bool IsFace(uint name) => FaceSet.Contains(name);

        /// <summary>
        /// The name to store for a shape from an editor: names are case sensitive in the game, so a known name in other case
        /// is corrected; Blender's ".001" and Maya's "blendShape1." are removed. "0x1234abcd" stays a hash.
        /// </summary>
        public static string Clean(string raw)
        {
            string s = (raw ?? "").Trim();
            if (s.Length == 0 || IsKnown(s)) return s;
            string noNumber = Regex.Replace(s, "\\.\\d{3,}$", "");
            string last = noNumber.Substring(noNumber.LastIndexOfAny(new[] { '.', ':', '|' }) + 1);
            foreach (string c in new[] { s, noNumber, last })
                if (IsKnown(c.ToLowerInvariant())) return c.ToLowerInvariant();
            return noNumber.Length > 0 ? noNumber : s;
        }

        /// <summary>
        /// Put the element with the face shapes where the game looks for them, and give the elements with eyelid or jaw shapes
        /// (lashes, lower teeth) the mesh names the game's face rig moves. Only for avatar models; others are left as they are.
        /// </summary>
        public static void Arrange(HmModel m, IList<string> meshNames, List<string> log)
        {
            if (!IsAvatarSkeleton(m.Skeleton)) return;
            int Face(HmMesh me) => me.Shapes.Count(s => FaceSet.Contains(s.Name));
            if (m.Meshes.All(me => Face(me) == 0)) return;
            if (m.Meshes.Any(me => me.Name == MaleHead || me.Name == FemaleHead)) return;   // the avatar's own head: it has the right names
            string NameOf(int i) => meshNames != null && i < meshNames.Count && !string.IsNullOrEmpty(meshNames[i]) ? meshNames[i] : "element " + (i + 1);
            int main = 0;
            for (int i = 1; i < m.Meshes.Count; i++)
                if (Face(m.Meshes[i]) > Face(m.Meshes[main])) main = i;
            if (main != 0)
            {
                var me = m.Meshes[main];
                m.Meshes.RemoveAt(main);
                m.Meshes.Insert(0, me);
                if (meshNames != null && main < meshNames.Count)
                {
                    string n = meshNames[main];
                    meshNames.RemoveAt(main);
                    meshNames.Insert(0, n);
                }
                log.Add($"{NameOf(0)} was moved to the front: the game looks for face shapes in the first element");
            }
            bool female = m.Skeleton == FemaleBody || m.Skeleton == FemaleFace;
            uint lashes = female ? FemaleLashes : MaleLashes, teeth = female ? FemaleTeeth : MaleTeeth;
            bool lashesUsed = m.Meshes.Any(me => me.Name == lashes), teethUsed = m.Meshes.Any(me => me.Name == teeth);
            for (int i = 1; i < m.Meshes.Count; i++)
            {
                var me = m.Meshes[i];
                if (Face(me) == 0) continue;
                HashSet<uint> moved = me.Name == lashes ? EyeSet : me.Name == teeth ? JawSet : null;
                if (moved == null)
                {
                    int eye = me.Shapes.Count(s => EyeSet.Contains(s.Name)), jaw = me.Shapes.Count(s => JawSet.Contains(s.Name));
                    if (jaw > 0 && !teethUsed && (jaw >= eye || lashesUsed)) { me.Name = teeth; teethUsed = true; moved = JawSet; }
                    else if (eye > 0 && !lashesUsed) { me.Name = lashes; lashesUsed = true; moved = EyeSet; }
                    if (moved != null) log.Add($"{NameOf(i)} got the mesh name of the avatar's {(moved == JawSet ? "lower teeth" : "eyelashes")}, so the game moves its {(moved == JawSet ? "jaw" : "eyelid")} shapes too");
                }
                var lost = me.Shapes.Where(s => FaceSet.Contains(s.Name) && (moved == null || !moved.Contains(s.Name))).Select(s => HmCore.NameOf(s.Name)).ToList();
                if (lost.Count > 0)
                    log.Add($"WARNING: the game won't move {string.Join(", ", lost.Take(8))}{(lost.Count > 8 ? $" and {lost.Count - 8} more" : "")} on {NameOf(i)}. Give it the same material as {NameOf(0)} and join the two, so they become one element");
            }
        }

        /// <summary>One line per result: what was written, and which names the game doesn't know.</summary>
        public static void Report(HmModel m, List<string> log)
        {
            var all = m.Meshes.SelectMany(me => me.Shapes.Select(s => s.Name)).Distinct().ToList();
            if (all.Count == 0) return;
            var text = new Dictionary<uint, string>();
            foreach (var s in m.Meshes.SelectMany(me => me.Shapes)) if (!string.IsNullOrEmpty(s.Text)) text[s.Name] = s.Text;
            string List(List<uint> l) => string.Join(", ", l.Take(60).Select(n => text.TryGetValue(n, out var t) ? t : HmCore.NameOf(n))) + (l.Count > 60 ? ", ..." : "");
            log.Add($"{all.Count} blend shape(s) written: {List(all)}");
            if (!IsAvatarSkeleton(m.Skeleton)) return;
            var unknown = all.Where(n => !IsKnown(n)).ToList();
            if (unknown.Count > 0) log.Add($"the game doesn't move {(unknown.Count == 1 ? "this shape" : "these shapes")} by itself, the name isn't one of its face controls: {List(unknown)}");
            if (m.Version != 0x0101 && m.Version != 0x0103 && m.Version != 0x0104) log.Add("Home's own models only have blend shapes in versions 1.01, 1.03 and 1.04; use one of those if this one doesn't work");
        }
    }
}
