#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Numerics;
using System.Xml.Linq;
using Nautilus2027.Formats.Home;

namespace Nautilus2027.Formats
{
    /// <summary>One animation file that can be put on a suit, and what its object plays with it.</summary>
    internal sealed class AniChoice
    {
        /// <summary>What the menu in Home calls it, or the file's name.</summary>
        public string Name, File;
        /// <summary>"Dance", "Walk" ... as far as the object's own lists say; "" = they don't.</summary>
        public string Kind = "";
        public bool Male = true, Female = true;
        public float Length, Speed;
        public byte[] Body, Face, Intro, IntroFace;
        public string Extras => string.Join(", ", new[] { Intro != null ? "with its start" : null, Face != null ? "with its face" : null }.Where(x => x != null));

        public SuitMove ToMove(SuitUse use, bool female) => new SuitMove
        {
            Use = use, Name = Name, Length = Length, Speed = Speed, Body = SuitAnimations.ForBody(Body, female), Face = Face, Intro = use == SuitUse.Dance ? SuitAnimations.ForBody(Intro, female) : null, IntroFace = use == SuitUse.Dance ? IntroFace : null,
        };
    }

    /// <summary>Finds the animations in an object (a pack, a suit ...), works out how fast a walk is, and makes a clip fit the other body.</summary>
    internal static class SuitAnimations
    {
        /// <summary>All body animations in a folder or zip, the ones its menu shows first. Throws when it can't be read.</summary>
        public static List<AniChoice> In(string path)
        {
            var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            bool Want(string n) => n.EndsWith(".ani", StringComparison.OrdinalIgnoreCase) || n.EndsWith(".xml", StringComparison.OrdinalIgnoreCase);
            if (Directory.Exists(path))
                foreach (string f in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories).Where(Want)) files[Path.GetRelativePath(path, f).Replace('\\', '/')] = File.ReadAllBytes(f);
            else if (path.EndsWith(".ani", StringComparison.OrdinalIgnoreCase)) files[Path.GetFileName(path)] = File.ReadAllBytes(path);
            else
                using (var z = ZipFile.OpenRead(path))
                    foreach (var e in z.Entries.Where(e => Want(e.Name) && e.Length < 32 * 1024 * 1024))
                        using (var s = e.Open()) using (var m = new MemoryStream()) { s.CopyTo(m); files[e.FullName.Replace('\\', '/')] = m.ToArray(); }
            return Sort(files);
        }

        private static List<AniChoice> Sort(Dictionary<string, byte[]> files)
        {
            string Find(string wanted)
            {
                if (string.IsNullOrEmpty(wanted)) return null;
                wanted = wanted.Replace('\\', '/').Trim('/');
                string leaf = wanted.Substring(wanted.LastIndexOf('/') + 1);
                int Same(string a) { int n = 0; while (n < a.Length && n < wanted.Length && char.ToUpperInvariant(a[a.Length - 1 - n]) == char.ToUpperInvariant(wanted[wanted.Length - 1 - n])) n++; return n; }
                return files.Keys.Where(k => k.Substring(k.LastIndexOf('/') + 1).Equals(leaf, StringComparison.OrdinalIgnoreCase)).OrderByDescending(Same).FirstOrDefault();
            }
            XElement Xml(string name)
            {
                string f = Find(name);
                return f == null ? null : SafeXml.Parse(SafeXml.ReadText(files[f]), name, new List<string>())?.Root;
            }
            IEnumerable<XElement> All(XElement e, string name) => e?.Descendants().Where(x => x.Name.LocalName.Equals(name, StringComparison.OrdinalIgnoreCase)) ?? Enumerable.Empty<XElement>();
            string Child(XElement e, string name) => e?.Elements().FirstOrDefault(x => x.Name.LocalName.Equals(name, StringComparison.OrdinalIgnoreCase))?.Value.Trim();

            var clips = new Dictionary<string, HmAnimClip>(StringComparer.OrdinalIgnoreCase);
            HmAnimClip Clip(string file)
            {
                if (file == null || !files.ContainsKey(file)) return null;
                if (clips.TryGetValue(file, out var c)) return c;
                try { c = HmAnimation.Read(files[file]); } catch (Exception ex) when (ex is InvalidDataException || ex is ArgumentException || ex is IndexOutOfRangeException) { DebugLog.Write("Suit animations", $"{file}: {ex.Message}"); }
                return clips[file] = c;
            }
            bool IsBody(string file) => Clip(file)?.Items.Count(i => BodyJoints.Contains(i.Hash)) >= 5;

            var byFile = new Dictionary<string, AniChoice>(StringComparer.OrdinalIgnoreCase);
            var order = new List<AniChoice>();
            AniChoice Choice(string file)
            {
                if (byFile.TryGetValue(file, out var c)) return c;
                var clip = Clip(file);
                c = new AniChoice { File = file, Name = Path.GetFileNameWithoutExtension(file), Body = files[file], Length = clip.Duration };
                order.Add(byFile[file] = c);
                return c;
            }

            // what the object's own lists say
            var resources = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in All(Xml("RESOURCES.XML"), "local").Concat(All(Xml("RESOURCES.XML"), "resources")).SelectMany(x => x.Elements()))
                if (e.Attribute("name") != null && e.Attribute("file") != null) resources.TryAdd(e.Attribute("name").Value.Trim(), e.Attribute("file").Value.Trim());
            var words = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in All(Xml("LOCALISATION.XML"), "PHRASE"))
            {
                string In(string id) => p.Elements().FirstOrDefault(x => string.Equals(x.Attribute("ID")?.Value, id, StringComparison.OrdinalIgnoreCase))?.Value.Trim();
                string key = In("REF"), text = In("en-GB") ?? In("en-US");
                if (!string.IsNullOrEmpty(key) && !string.IsNullOrEmpty(text) && !text.Contains("*Not Localised*")) words.TryAdd(key, text);
            }
            var lists = new List<(string Repertoire, string Emotes, bool? Female)>();
            foreach (var t in All(Xml("OBJECT.XML"), "target"))
                lists.Add((Child(t, "repertoire_resource"), Child(t, "emote_resource"), string.Equals(Child(t, "rig"), AvatarFile.FemaleRig, StringComparison.OrdinalIgnoreCase) ? true : string.Equals(Child(t, "rig"), AvatarFile.MaleRig, StringComparison.OrdinalIgnoreCase) ? false : (bool?)null));
            foreach (var (repertoire, emotes, female) in lists)
            {
                if (string.IsNullOrEmpty(repertoire)) continue;
                var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var e in All(Xml(resources.TryGetValue(emotes ?? "", out string ef) ? ef : emotes), "EMOTE"))
                {
                    string plays = e.Attribute("behaviour")?.Value ?? e.Attribute("action")?.Value, name = e.Attribute("name")?.Value;
                    if (!string.IsNullOrEmpty(plays) && !string.IsNullOrEmpty(name)) names.TryAdd(plays, words.TryGetValue(name, out string w) ? w : name);
                }
                var root = Xml(resources.TryGetValue(repertoire, out string rf) ? rf : repertoire);
                string Ani(string resource) => string.IsNullOrEmpty(resource) ? null : Find(resources.TryGetValue(resource, out string f) ? f : resource);
                foreach (var b in All(root, "behaviour").Concat(All(root, "action")))
                {
                    string name = Child(b, "name") ?? "";
                    foreach (var l in All(b, "locomotion"))
                    {
                        string f = Ani(Child(l, "resource"));
                        if (f == null || !IsBody(f)) continue;
                        var c = Choice(f);
                        Mark(c, female);
                        if (c.Kind.Length == 0) c.Kind = "Walking";
                        if (float.TryParse((Child(l, "speed") ?? "").Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float speed) && c.Speed == 0) c.Speed = speed;
                    }
                    // a start that plays once, and what goes on after it
                    var states = new List<(string Body, string Face, bool First, bool Again)>();
                    foreach (var s in All(b, "state"))
                    {
                        string Of(string type) => s.Elements().Where(x => x.Name.LocalName == "animation" && string.Equals(Child(x, "type"), type, StringComparison.OrdinalIgnoreCase)).Select(x => Ani(Child(x, "resource"))).LastOrDefault(f => f != null);
                        var after = All(s, "condition").Where(x => x.Elements().Any(y => y.Name.LocalName == "compare_previous_state")).Select(x => Child(x, "compare_to") ?? "").ToList();
                        string body = Of("skeletal");
                        if (body != null && IsBody(body)) states.Add((body, Of("blendShape"), after.Contains(""), after.Any(x => x.Length > 0)));
                    }
                    if (states.Count == 0) continue;
                    var intro = states.Count > 1 ? states.FirstOrDefault(s => s.First && !s.Again) : default;
                    foreach (var s in states)
                    {
                        var c = Choice(s.Body);
                        Mark(c, female);
                        if (s.Face != null && c.Face == null) c.Face = files[s.Face];
                        if (c.Kind.Length == 0) c.Kind = name.Equals("standIdle", StringComparison.OrdinalIgnoreCase) ? "Standing" : name.StartsWith("SpotIdle", StringComparison.OrdinalIgnoreCase) ? "Turning" : "Emote";
                        if (names.TryGetValue(name, out string shown) && c.Name == Path.GetFileNameWithoutExtension(c.File)) c.Name = shown + (s.Body == intro.Body ? " (start)" : "");
                        if (intro.Body != null && s.Body != intro.Body && c.Intro == null) { c.Intro = files[intro.Body]; c.IntroFace = intro.Face != null ? files[intro.Face] : null; }
                    }
                }
            }
            // the rest of the files
            foreach (string f in files.Keys.Where(k => k.EndsWith(".ani", StringComparison.OrdinalIgnoreCase)).OrderBy(k => k, StringComparer.OrdinalIgnoreCase)) if (IsBody(f)) Choice(f);
            foreach (var c in order)
            {
                if (!Marked.TryGetValue(c, out _))
                {
                    // nobody says whose it is: go by its bones, which have the lengths of the body it was made with
                    bool? f = MadeFor(Clip(c.File));
                    if (f != null) { c.Male = f == false; c.Female = f == true; }
                }
                if (c.Speed <= 0) c.Speed = StepSpeed(Clip(c.File));
            }
            return order.OrderBy(c => c.Kind.Length == 0).ToList();
        }

        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<AniChoice, object> Marked = new System.Runtime.CompilerServices.ConditionalWeakTable<AniChoice, object>();
        private static void Mark(AniChoice c, bool? female)
        {
            if (female == null) return;
            if (!Marked.TryGetValue(c, out _)) { Marked.Add(c, c); c.Male = c.Female = false; }
            if (female == true) c.Female = true; else c.Male = true;
        }

        // ------------------------------------------------------------------ the game's own

        /// <summary>The game's own animations for a body, for the same list. Files are read when they are used.</summary>
        public static List<(AvatarMove Move, Func<AniChoice> Read)> Own(bool female)
        {
            return AvatarAnimations.For(female).Body.Where(m => m.Clips.Length == 1).Select(m => (m, (Func<AniChoice>)(() =>
            {
                byte[] body = OwnFile(female, m.Clips[0]);
                if (body == null) return null;
                var clip = HmAnimation.Read(body);
                return new AniChoice
                {
                    Name = m.Name, File = m.Clips[0] + ".ANI", Kind = m.Group, Male = !female, Female = female, Body = body, Length = clip.Duration, Speed = StepSpeed(clip),
                    Face = OwnFile(female, m.FaceClip), Intro = m.Intro.Length == 1 ? OwnFile(female, m.Intro[0]) : null, IntroFace = m.Intro.Length == 1 ? OwnFile(female, m.FaceIntro) : null,
                };
            }))).ToList();
        }

        /// <summary>An .ANI of the game's avatar, by name without extension; null when it isn't there.</summary>
        public static byte[] OwnFile(bool female, string name)
        {
            string path = Path.Combine(AvatarClothing.DataFolder, "animations", female ? "female.zip" : "male.zip");
            if (string.IsNullOrEmpty(name) || !File.Exists(path)) return null;
            using (var z = ZipFile.OpenRead(path))
            {
                var e = z.GetEntry(name + ".ANI");
                if (e == null) return null;
                using (var s = e.Open()) using (var m = new MemoryStream()) { s.CopyTo(m); return m.ToArray(); }
            }
        }

        // ------------------------------------------------------------------ the two bodies

        private static readonly Lazy<HmSkeletonFile>[] Bodies = new[] { false, true }.Select(f => new Lazy<HmSkeletonFile>(() => HmSkeleton.Read(File.ReadAllBytes(Directory.EnumerateFiles(AvatarModel.BodyFolder(f), "*.SKN").First(n => n.IndexOf("_FACE_", StringComparison.OrdinalIgnoreCase) < 0))))).ToArray();
        private static HmSkeletonFile Body(bool female) => Bodies[female ? 1 : 0].Value;
        private static readonly Lazy<HashSet<uint>> JointSet = new Lazy<HashSet<uint>>(() => new HashSet<uint>(Body(false).Joints.Select(j => j.Hash)));
        private static HashSet<uint> BodyJoints => JointSet.Value;
        private static readonly uint LeftFoot = HmCore.HashName("leftfoot"), RightFoot = HmCore.HashName("rightfoot"), Hips = HmCore.HashName("hips");

        /// <summary>Whose bones a clip has: true = female; null when it can't be told.</summary>
        internal static bool? MadeFor(HmAnimClip clip)
        {
            if (clip == null) return null;
            double male = 0, female = 0; int n = 0;
            foreach (var i in clip.Items)
            {
                var t = i.Get(HmAnimation.HTranslate);
                int a = Body(false).IndexOf(i.Hash), b = Body(true).IndexOf(i.Hash);
                if (t == null || a < 0 || b < 0 || i.Hash == Hips || Body(false).Joints[a].Parent <= 0) continue;
                double[] v = t.Evaluate(0);
                double Far(double[] r) => Math.Sqrt((v[0] - r[0]) * (v[0] - r[0]) + (v[1] - r[1]) * (v[1] - r[1]) + (v[2] - r[2]) * (v[2] - r[2]));
                male += Far(Body(false).Joints[a].T); female += Far(Body(true).Joints[b].T); n++;
            }
            return n < 5 || Math.Abs(male - female) < 0.002 * n ? (bool?)null : female < male;
        }

        /// <summary>The clip for this body: made with the other one's bones it gets this one's, and hips at this one's height.</summary>
        public static byte[] ForBody(byte[] ani, bool female)
        {
            if (ani == null) return null;
            var clip = HmAnimation.Read(ani);
            if (MadeFor(clip) is not bool made || made == female) return ani;
            HmSkeletonFile from = Body(made), to = Body(female);
            double Height(HmSkeletonFile s) => HmSkeleton.BindWorld(s)[Math.Max(0, s.IndexOf(Hips))][13];
            double size = Height(to) / Height(from);
            foreach (var i in clip.Items)
            {
                var t = i.Get(HmAnimation.HTranslate);
                int at = to.IndexOf(i.Hash);
                if (t == null || at < 0) continue;
                if (i.Hash == Hips || to.Joints[at].Parent <= 0)
                {
                    if (t.IsConstant) for (int k = 0; k < 3; k++) t.Constant[k] *= size;
                    else foreach (var key in t.Keys) for (int k = 0; k < 3; k++) { key.V[k] *= size; key.G[k] *= size; }
                }
                else { double w = t.IsConstant ? t.Constant[3] : t.Keys.Count > 0 ? t.Keys[0].V[3] : 0; t.Keys.Clear(); t.Constant = new[] { to.Joints[at].T[0], to.Joints[at].T[1], to.Joints[at].T[2], w }; }
            }
            if (clip.Locomotion != null) for (int k = 12; k < 15; k++) clip.Locomotion[k] = (float)(clip.Locomotion[k] * size);
            return HmAnimation.Write(clip, HmAnimation.AniEncoding.Packed);
        }

        /// <summary>How fast the avatar should move for these steps, in metres a second: from the foot that is on the floor. 0 when it doesn't walk.</summary>
        internal static float StepSpeed(HmAnimClip clip)
        {
            if (clip == null || clip.Duration < 0.2f) return 0;
            if (clip.Locomotion != null) { float d = new Vector3(clip.Locomotion[12], clip.Locomotion[13], clip.Locomotion[14]).Length() / clip.Duration; if (d > 0.3f) return d; }
            var body = Body(MadeFor(clip) ?? false);
            var items = clip.Items.ToDictionary(i => i.Hash, i => i);
            int left = body.IndexOf(LeftFoot), right = body.IndexOf(RightFoot);
            if (left < 0 || right < 0) return 0;
            const int N = 60;
            var foot = new Vector3[2, N + 1];
            var world = new Matrix4x4[body.Joints.Count];
            for (int n = 0; n <= N; n++)
            {
                double time = clip.Duration * n / N;
                for (int j = 0; j < world.Length; j++)
                {
                    var b = body.Joints[j];
                    var p = items.TryGetValue(b.Hash, out var i) ? AvatarMotion.PoseOf(i, time) : default;
                    var m = Matrix4x4.CreateFromQuaternion(Quaternion.Normalize(p.Q ?? new Quaternion((float)b.Q[0], (float)b.Q[1], (float)b.Q[2], (float)b.Q[3])));
                    m.Translation = p.T ?? new Vector3((float)b.T[0], (float)b.T[1], (float)b.T[2]);
                    world[j] = b.Parent >= 0 ? m * world[b.Parent] : m;
                }
                foot[0, n] = world[left].Translation; foot[1, n] = world[right].Translation;
            }
            var speeds = new List<float>();
            for (int f = 0; f < 2; f++)
            {
                float low = Enumerable.Range(0, N + 1).Min(n => foot[f, n].Y), high = Enumerable.Range(0, N + 1).Max(n => foot[f, n].Y);
                for (int n = 0; n < N; n++)
                    if (foot[f, n].Y < low + 0.25f * (high - low) && foot[f, n + 1].Y < low + 0.25f * (high - low)) speeds.Add((foot[f, n].Z - foot[f, n + 1].Z) * N / clip.Duration);
            }
            if (speeds.Count == 0) return 0;
            speeds.Sort();
            float middle = speeds[speeds.Count / 2];
            return middle > 0.3f && middle < 12 ? middle * 1.2f : 0;      // the game gives its own steps about this much more
        }
    }
}
