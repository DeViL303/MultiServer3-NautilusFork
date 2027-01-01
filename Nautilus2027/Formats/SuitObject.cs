#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml.Linq;

namespace Nautilus2027.Formats
{
    /// <summary>What an animation of a suit is for.</summary>
    public enum SuitUse { Walk, FastWalk, Run, Idle, IdleLeft, IdleRight, TurnLeft, TurnRight, Dance }

    /// <summary>The boxes a suit has for animations: one for each use, then the dances.</summary>
    internal static class SuitBoxes
    {
        public const int Dances = 5;
        public static readonly SuitUse[] Single = { SuitUse.Walk, SuitUse.FastWalk, SuitUse.Run, SuitUse.Idle, SuitUse.IdleLeft, SuitUse.IdleRight, SuitUse.TurnLeft, SuitUse.TurnRight };
    }

    /// <summary>One animation of a suit: the .ANI files that play together, and what comes first.</summary>
    internal sealed class SuitMove
    {
        public SuitUse Use;
        /// <summary>For dances: the name in the menu. For the others only for messages.</summary>
        public string Name = "";
        public byte[] Body, Face, Intro, IntroFace;
        /// <summary>Walking and running: metres a second the steps are made for.</summary>
        public float Speed;
        /// <summary>Seconds one round takes.</summary>
        public float Length;
    }

    internal sealed class SuitInfo
    {
        public string Uuid, Name, Description, Maker = "Nautilus", Author = "Nautilus", Hdk = "1.86.0.17.PUB";
        /// <summary>Pictures for the menus (128 x 128 and 320 x 176), or null.</summary>
        public byte[] SmallPng, LargePng;
        public List<SuitMove> Moves = new List<SuitMove>();
    }

    /// <summary>
    /// Writes a full body suit as a Home object: a zip with OBJECTS\UUID\ in it, laid out like the game's own (OBJECT.XML, RESOURCES.XML, LOCALISATION.XML, the
    /// ODC, models, textures and, with animations, the repertoire and emote lists). The Archive tab makes an SDAT from it as it is.
    /// </summary>
    internal static class SuitObject
    {
        private static readonly string[] Languages = { "en-GB", "fr-FR", "de-DE", "it-IT", "es-ES", "ja-JP", "ko-KR", "en-SG", "zh-HK", "zh-TW", "en-US" };
        private static readonly XNamespace Ns = "http://home.scedev.net/schema/object", Xsi = "http://www.w3.org/2001/XMLSchema-instance", Xs = "http://www.w3.org/2001/XMLSchema";

        public static string NewUuid() { var b = Guid.NewGuid().ToByteArray(); return string.Join("-", Enumerable.Range(0, 4).Select(i => Convert.ToHexString(b, 4 * i, 4))); }

        /// <summary>A name that is safe for files and resources.</summary>
        public static string Stem(string name)
        {
            string s = new string((name ?? "").Normalize(NormalizationForm.FormD).Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).Select(c => c < 128 && char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : '_').ToArray());
            while (s.Contains("__")) s = s.Replace("__", "_");
            s = s.Trim('_');
            return s.Length == 0 ? "suit" : s.Length > 40 ? s.Substring(0, 40).Trim('_') : s;
        }

        private static string N(float v) => v.ToString("0.###", CultureInfo.InvariantCulture);
        private static byte[] Bytes(XDocument d)
        {
            using (var m = new MemoryStream())
            {
                using (var w = System.Xml.XmlWriter.Create(m, new System.Xml.XmlWriterSettings { Encoding = new UTF8Encoding(true), Indent = true, IndentChars = "\t", NewLineChars = "\r\n" })) d.Save(w);
                return m.ToArray();
            }
        }

        /// <summary>Writes the zip. ownAni: a clip of the game itself, for what the suit's own list has to have but wasn't chosen.</summary>
        public static void Write(string zip, SuitInfo info, SuitModels suit, Func<string, byte[]> ownAni, List<string> notes)
        {
            WriteZip(zip, Files(info, suit, ownAni, notes));
        }

        /// <summary>Writes all of it or nothing.</summary>
        internal static void WriteZip(string zip, IEnumerable<(string Path, byte[] Data)> files)
        {
            string part = zip + ".part";
            try
            {
                using (var f = File.Create(part))
                using (var z = new ZipArchive(f, ZipArchiveMode.Create))
                    foreach (var (path, data) in files)
                        using (var s = z.CreateEntry(path, CompressionLevel.Optimal).Open()) s.Write(data, 0, data.Length);
                File.Move(part, zip, true);
            }
            finally { if (File.Exists(part)) File.Delete(part); }
        }

        private static List<(string Path, byte[] Data)> Files(SuitInfo info, SuitModels suit, Func<string, byte[]> ownAni, List<string> notes)
        {
            string id = info.Uuid.ToUpperInvariant(), root = "OBJECTS/" + id + "/", stem = Stem(info.Name);
            string sex = suit.Female ? "female" : "male", model = char.ToUpperInvariant(sex[0]) + sex.Substring(1) + "01_FullBodySuit_" + stem;
            string folder = $"characters_v2/{sex}/{sex}01/fullbodysuit/{stem}/";
            var o = new List<(string, byte[])>();
            void Add(string path, byte[] data) => o.Add((root + path.ToUpperInvariant(), data));
            var local = new List<XElement>();

            // the models and what they are painted with
            XElement Text(string name, string type, object value) => new XElement(Ns + name, new XAttribute("type", type), value);
            var models = new List<XElement>();
            for (int kind = 0; kind < SuitModels.Kinds.Length; kind++)
            {
                if (suit.Levels.All(l => l[kind] == null)) continue;
                string name = model + SuitModels.Kinds[kind].Ending;
                var lods = new XElement(Ns + "lods", new XAttribute("type", "bag"));
                for (int i = 0; i < suit.Levels.Count; i++)
                {
                    // a level without this part shows the next better one
                    var hm = Enumerable.Range(0, i + 1).Reverse().Select(k => suit.Levels[k][kind]).FirstOrDefault(x => x != null);
                    string file = $"{name}_lod{i + 1}.mdl";
                    lods.Add(Text($"lod{i + 1}", "string", file));
                    local.Add(new XElement(Ns + "model", new XAttribute("name", file), new XAttribute("deferred_loading", "true"), new XAttribute("protected", "false"), new XAttribute("file", folder + file), new XAttribute("memory", "host")));
                    Add(folder + file, Home.HmCore.WriteMdl(hm));
                }
                var materials = new XElement(Ns + "materials", new XAttribute("type", "list"));
                foreach (var (_, type, group, maps) in suit.Materials.Where(m => m.Kind == kind))
                {
                    var list = new XElement(Ns + "maps", new XAttribute("type", "list"));
                    foreach (var (map, texture, live) in maps)
                    {
                        string source = live ?? $"{name}.{group}.{map}";
                        list.Add(new XElement(Ns + "map", new XAttribute("type", "bag"), Text("name", "string", map), Text("source", "string", source), Text("format", "string", live != null ? "generated" : "resource")));
                        if (live == null) local.Add(new XElement(Ns + "texture", new XAttribute("name", source), new XAttribute("deferred_loading", "true"), new XAttribute("protected", "false"), new XAttribute("file", folder + texture), new XAttribute("memory", "host")));
                    }
                    materials.Add(new XElement(Ns + "material", new XAttribute("type", "bag"), Text("type", "string", type), Text("shadingGroup", "string", group), Text("path", "string", ""), list));
                }
                // the game insists on a material for every model
                if (!materials.HasElements) materials.Add(new XElement(Ns + "material", new XAttribute("type", "bag"), Text("type", "string", "default"), Text("shadingGroup", "string", "none"), Text("path", "string", ""), new XElement(Ns + "maps", new XAttribute("type", "list"))));
                models.Add(new XElement(Ns + "model", new XAttribute("type", "bag"), Text("name", "string", name), lods, Text("skeleton", "string", SuitModels.Kinds[kind].Skeleton), materials));
            }
            foreach (var (name, dds) in suit.Textures) Add(folder + name, dds);

            // animations
            var phrases = new List<(string Key, string Text)> { ("kName", info.Name), ("kDesc", info.Description) };
            XElement repertoire = null;
            if (info.Moves.Count > 0)
            {
                var clips = new Dictionary<string, string>();       // contents -> resource
                var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                string Clip(byte[] ani, string name, bool wait)
                {
                    if (ani == null) return null;
                    string sha; using (var h = System.Security.Cryptography.SHA1.Create()) sha = Convert.ToHexString(h.ComputeHash(ani));
                    if (clips.TryGetValue(sha, out string r)) return r;
                    r = name;
                    for (int n = 2; !taken.Add(r); n++) r = name + n;
                    clips[sha] = r;
                    string file = $"animation/{sex}/{stem}/{r}.ani";
                    local.Add(new XElement(Ns + "anim", new XAttribute("name", r), new XAttribute("deferred_loading", wait ? "true" : "false"), new XAttribute("protected", "false"), new XAttribute("file", file)));
                    Add(file, ani);
                    return r;
                }
                Repertoire(info.Moves, suit.Female, Clip, ownAni, phrases, out var list, out var emotes, notes);
                foreach (var (name, doc) in new[] { ("Repertoire", list), ("Emotes", emotes) })
                {
                    string file = $"objects/{id}/{name}.xml";
                    local.Add(new XElement(Ns + name.ToLowerInvariant(), new XAttribute("name", name), new XAttribute("deferred_loading", name == "Emotes" ? "true" : "false"), new XAttribute("protected", "false"), new XAttribute("file", file)));
                    Add(file, Bytes(new XDocument(new XDeclaration("1.0", "utf-8", null), doc)));
                }
                repertoire = new XElement(Ns + "repertoire", Text("is_exclusive", "bool", "false"),
                    new XElement(Ns + "target_rigs", new XAttribute("type", "list"),
                        new XElement(Ns + "target", new XAttribute("type", "bag"), Text("rig", "string", suit.Female ? AvatarFile.FemaleRig : AvatarFile.MaleRig), Text("repertoire_resource", "string", "Repertoire"), Text("emote_resource", "string", "Emotes"), Text("label", "string", ""))));
            }

            XElement Rating(string country) => new XElement(Ns + "age_rating", new XAttribute("type", "bag"), Text("country", "string", country), Text("rating_system", "string", ""), Text("rating", "string", ""), Text("minimum_age", "int", 0), Text("parental_control_level", "int", 1), Text("content_type", "string", ""), Text("additional_data", "string", ""));
            var ob = new XElement(Ns + "objectdef", new XAttribute(XNamespace.Xmlns + "xsi", Xsi), new XAttribute(XNamespace.Xmlns + "xs", Xs), new XAttribute("hdk_version", info.Hdk), new XAttribute("file_version", "1"),
                new XElement(Ns + "header", Text("name", "string", "kName"), Text("description", "string", "kDesc"), Text("author", "string", info.Author), Text("object_version", "string", "1.0"), Text("company", "string", info.Maker), Text("template", "string", ""), Text("template_version", "string", ""),
                    new XElement(Ns + "legal", new XAttribute("type", "list"), new[] { "", "US", "JP", "KR", "SG", "CA" }.Select(Rating))),
                new XElement(Ns + "clothing", Text("name", "string", model), Text("type", "string", "FullBodySuit"), new XElement(Ns + "models", new XAttribute("type", "list"), models)),
                repertoire);
            var rs = new XElement(Ns + "resources", new XAttribute(XNamespace.Xmlns + "xsi", Xsi), new XAttribute(XNamespace.Xmlns + "xs", Xs), new XElement(Ns + "local", local), new XElement(Ns + "external"));
            var lo = new XElement(Ns + "LOCALISATION", new XAttribute(XNamespace.Xmlns + "xsi", Xsi), new XAttribute(XNamespace.Xmlns + "xs", Xs), new XAttribute("default_language", "en-GB"),
                phrases.Select(p => new XElement(Ns + "PHRASE", new XElement(Ns + "LANG", new XAttribute("ID", "REF"), p.Key), Languages.Select(l => new XElement(Ns + "LANG", new XAttribute("ID", l), p.Text)))));
            Add("OBJECT.XML", Bytes(new XDocument(new XDeclaration("1.0", "utf-8", null), ob)));
            Add("RESOURCES.XML", Bytes(new XDocument(new XDeclaration("1.0", "utf-8", null), rs)));
            Add("LOCALISATION.XML", Bytes(new XDocument(new XDeclaration("1.0", "utf-8", null), lo)));
            Add("OBJECT.ODC", Odc(info));
            if (info.SmallPng != null) Add("SMALL.PNG", info.SmallPng);
            if (info.LargePng != null) Add("LARGE.PNG", info.LargePng);
            return o;
        }

        /// <summary>The object's description file, as the game's own and as the SDC / ODC tab makes them.</summary>
        private static byte[] Odc(SuitInfo info)
        {
            XElement In(string name, string lang, string value) => new XElement(name, new XAttribute("lang", lang), new XAttribute("default", lang == "en-GB" ? "true" : "false"), value);
            XNamespace xsd = "http://www.w3.org/2001/XMLSchema";
            var d = new XElement("odc", new XAttribute(XNamespace.Xmlns + "xsi", Xsi), new XAttribute(XNamespace.Xmlns + "xsd", xsd), new XAttribute("hdk_version", info.Hdk), new XAttribute("version", "1.0"),
                new XElement("version", "1.0"), new XElement("uuid", info.Uuid.ToUpperInvariant()),
                Languages.Select(l => In("name", l, info.Name)), Languages.Select(l => In("description", l, info.Description)), In("maker", "en-GB", info.Maker),
                info.SmallPng != null ? In("small_image", "en-GB", "[THUMBNAIL_ROOT]small.png") : null, info.LargePng != null ? In("large_image", "en-GB", "[THUMBNAIL_ROOT]large.png") : null,
                new XElement("entitlements"),
                new XElement("legal", new[] { null, "US", "JP", "KR", "SG", "CA" }.Select(c => new XElement("age_rating", c == null ? null : new XAttribute("country", c), new XAttribute("minimum_age", 0), new XAttribute("parental_control_level", 1)))),
                new XElement("timestamp", "FFFFFFFF"));
            return Bytes(new XDocument(new XDeclaration("1.0", "utf-8", null), d));
        }

        // ------------------------------------------------------------------ the repertoire

        /// <summary>
        /// The lists that tell the game what to play. A suit's own "move", "standIdle" ... are used instead of the avatar's, whole: so where only some of them
        /// were chosen, the others are filled in with the game's own clips.
        /// </summary>
        private static void Repertoire(List<SuitMove> moves, bool female, Func<byte[], string, bool, string> clip, Func<string, byte[]> ownAni, List<(string, string)> phrases, out XElement list, out XElement emotes, List<string> notes)
        {
            string sx = female ? "F" : "M";
            SuitMove Of(SuitUse u) => moves.FirstOrDefault(m => m.Use == u && m.Body != null);
            string face = clip(ownAni($"F_NS_STA_{sx}_01"), "faceIdle", false);      // blinking and breathing go on under everything
            XElement Play(string resource, bool isFace) => resource == null ? null : new XElement("animation", new XElement("type", isFace ? "blendShape" : "skeletal"), new XElement("resource", resource));
            XElement Ease(string name, float seconds) => new XElement(name, new XElement("curve", "linear"), new XElement("duration", N(seconds)));
            XElement After(string state, bool also) => new XElement("condition", also ? new XAttribute("link", "false") : null, new XElement("compare_previous_state"), new XElement("compare_to", new XAttribute("type", "string"), state));
            var behaviours = new XElement("behaviours"); var actions = new XElement("actions");

            // walking and running
            SuitMove walk = Of(SuitUse.Walk), fast = Of(SuitUse.FastWalk), run = Of(SuitUse.Run);
            if (walk != null || fast != null || run != null)
            {
                XElement Pace(float from, SuitMove m, string own, string name, float usual)
                {
                    byte[] ani = m?.Body ?? ownAni(own);
                    if (ani == null) return null;
                    float speed = m == null ? usual : m.Speed > 0.2f ? m.Speed : usual;
                    return new XElement("locomotion", new XElement("threshold", N(from)), new XElement("speed", N(speed)), new XElement("resource", clip(ani, name, false)));
                }
                // without a fast walk of its own, a custom walk is used for that too
                behaviours.Add(new XElement("behaviour", new XElement("name", "move"),
                    new XElement("state", new XAttribute("type", "locomotion"), new XElement("name", "Locomotion"), Ease("ease_out", 0.5f), Play(face, true),
                        Pace(0, walk, $"M_{sx}_02_P2", "Walk", 1.21f), Pace(1.85f, fast ?? walk, $"M_{sx}_03_P2", "FastWalk", 1.9f), Pace(2.25f, run, $"M_{sx}_04_P2", "Run", 2.95f))));
            }

            // standing, and the turns that come now and then in between
            SuitMove idle = Of(SuitUse.Idle), left = Of(SuitUse.IdleLeft), right = Of(SuitUse.IdleRight), turnLeft = Of(SuitUse.TurnLeft), turnRight = Of(SuitUse.TurnRight);
            bool turns = turnLeft != null || turnRight != null;
            if (idle != null || left != null || right != null || turns)
            {
                var states = new List<XElement>();
                void Stand(SuitMove m, byte[] ani, string name)
                {
                    if (ani == null) return;
                    // a long clip plays to its end, a short one goes round for a while
                    float length = m?.Length ?? 0;
                    states.Add(new XElement("state", new XElement("name", name),
                        turns ? new XElement("output", new XElement("on_exit", new XElement("spawn_action", new XElement("data", new XAttribute("type", "string"), "SpotIdleUpperBody")))) : null,
                        Ease("ease_in", 0.5f), Ease("ease_out", 0.5f),
                        length >= 8 ? null : new XElement("duration", new XAttribute("type", "number:range"), new XElement("element", turns ? "6" : "8"), new XElement("element", "20")),
                        Play(clip(ani, name, false), false), Play(clip(m?.Face, name + "Face", false) ?? face, true)));
                }
                if (idle != null) Stand(idle, idle.Body, "Idle");
                else Stand(null, ownAni($"NS_STA_{sx}_01"), "Idle");
                if (left != null) Stand(left, left.Body, "IdleLeft");
                if (right != null) Stand(right, right.Body, "IdleRight");
                behaviours.Add(new XElement("behaviour", new XElement("name", "standIdle"), new XElement("output"), states));
                if (turns)
                {
                    XElement Register(string name, string value) => new XElement("set_register", new XElement("name", name), new XElement("data", new XAttribute("type", "boolean"), value));
                    XElement Flag(string name) => new XElement("attribute", new XElement("name", name), new XElement("value", new XAttribute("type", "boolean"), "True"));
                    XElement When(string register, string value) => new XElement("condition", new XElement("compare_register", register), new XElement("compare_to", new XAttribute("type", "boolean"), value));
                    XElement Turn(SuitMove m, string name) => m == null ? null : new XElement("state", new XElement("name", name), Ease("ease_in", 0.3f), Ease("ease_out", 0.5f), Play(clip(m.Body, name, false), false), Play(clip(m.Face, name + "Face", false) ?? face, true));
                    actions.Add(new XElement("action", new XElement("name", "SpotIdleUpperBody"), new XElement("is_blocking", "false"), Flag("IsSpotIdle"), Flag("sys_is_spot_idle"), new XElement("layer", "UpperBody"), new XElement("priority", "1"),
                        new XElement("conditions", When("SpotIdlesEnabled", "true"), When("IsInUserAction", "false")),
                        new XElement("output", new XElement("on_entry", Register("EnableBlinking", "false")), new XElement("on_exit", Register("EnableBlinking", "true"))),
                        Turn(turnLeft, "standTurnLeft"), Turn(turnRight, "standTurnRight")));
                }
            }

            // dances, in the emote menu
            var dances = moves.Where(m => m.Use == SuitUse.Dance && m.Body != null).ToList();
            var menu = new XElement("CONTEXT", new XAttribute("name", "standIdle"));
            if (dances.Count > 0)
            {
                var group = new XElement("GROUP", new XAttribute("name", "SuitDances"));
                phrases.Add(("SuitDances", "Suit Dances"));
                for (int i = 0; i < dances.Count; i++)
                {
                    var d = dances[i];
                    string name = "SuitDance" + (i + 1);
                    phrases.Add((name, string.IsNullOrWhiteSpace(d.Name) ? "Dance " + (i + 1) : d.Name.Trim()));
                    group.Add(new XElement("EMOTE", new XAttribute("name", name), new XAttribute("behaviour", name)));
                    var b = new XElement("behaviour", new XElement("name", name),
                        new XElement("attribute", new XElement("name", "sys_category"), new XElement("value", new XAttribute("type", "string"), "dancing")),
                        new XElement("output", new XElement("on_entry",
                            new XElement("trigger_event", new XElement("name", "set_control_mode"), new XElement("data", new XAttribute("type", "string"), "transient")),
                            new XElement("set_register", new XElement("name", "OverrideBehaviour"), new XElement("data", new XAttribute("type", "string"), name)))));
                    if (d.Intro != null)
                        b.Add(new XElement("state", new XElement("name", "intro"), new XElement("conditions", After("", false)), Ease("ease_in", 0.5f), Play(clip(d.Intro, name + "Intro", true), false), Play(clip(d.IntroFace, name + "IntroFace", true) ?? face, true)));
                    b.Add(new XElement("state", new XElement("name", "loop"), d.Intro == null ? null : new XElement("conditions", After("intro", false), After("loop", true)), d.Intro == null ? Ease("ease_in", 0.5f) : null, Play(clip(d.Body, name, true), false), Play(clip(d.Face, name + "Face", true) ?? face, true)));
                    behaviours.Add(b);
                }
                menu.Add(group);
            }
            emotes = new XElement("EMOTES", menu, new XElement("CONTEXT", new XAttribute("name", "sitIdle")), new XElement("CONTEXT", new XAttribute("name", "sitOnFloor")));
            list = new XElement("repertoire", new XAttribute("version", "1.00.00"), behaviours, actions, new XElement("transitions"));
        }
    }
}
