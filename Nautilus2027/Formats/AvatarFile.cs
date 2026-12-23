#nullable disable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace Nautilus2027.Formats
{
    /// <summary>Which parts of an avatar a file holds or gets. The game saves all three kinds.</summary>
    public enum AvatarPart { Everything, FaceOnly, OutfitOnly }

    /// <summary>
    /// A PlayStation Home avatar (.AVTR): which body it uses (rig), the clothing it wears, its 107 appearance settings and any
    /// active collections. Read and written the way the game does (SaveAvatarSetupFile / LoadAvatarSetupFile in the 1.82.09
    /// developer build). Every value is a big-endian 32-bit word:
    ///   "clot" version, rig (16 bytes), count, count x item id (16 bytes)
    ///   "cust" version, 107 settings (89 in files older than version 140). Some of their lowest bits can hold more: AvatarExtras
    ///   "cltn" version, count, count x collection id (16 bytes)
    ///   "arep" version, count, count x 20 bytes (old files only; the game ignores it)
    ///   "endb"
    /// The blocks can come in any order and any of them can be missing: the game also saves face-only and outfit-only files.
    /// Even older files have no tags: they start with -1 (outfit and face), -2 (face) or -3 (outfit).
    /// </summary>
    public sealed class AvatarFile
    {
        public const string MaleRig = "00000000-00000000-00000010-00000000";
        public const string FemaleRig = "00000000-00000000-00000010-00000001";
        public const int ControlCount = 107;
        public const int MaxItems = 16;
        private const int CurrentVersion = 140, LegacyControlCount = 89;

        public string Rig = MaleRig;
        public List<string> Clothing = new List<string>();
        public List<string> Collections = new List<string>();
        /// <summary>The settings as the game holds them: one signed byte each (colour channels use all 8 bits).</summary>
        public byte[] Controls = new byte[ControlCount];
        /// <summary>Component types read from the game's JSON (item id to "Torso" and so on), kept for writing it back.</summary>
        public Dictionary<string, string> JsonTypes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        // about the file that was read
        public bool HasOutfit = true, HasFace = true;
        public string Layout = "";
        public List<string> Notes = new List<string>();

        public bool IsFemale => string.Equals(Rig, FemaleRig, StringComparison.OrdinalIgnoreCase);
        public bool IsMale => string.Equals(Rig, MaleRig, StringComparison.OrdinalIgnoreCase);

        public AvatarFile Clone() => new AvatarFile
        {
            Rig = Rig,
            Clothing = new List<string>(Clothing),
            Collections = new List<string>(Collections),
            Controls = (byte[])Controls.Clone(),
            JsonTypes = new Dictionary<string, string>(JsonTypes, StringComparer.OrdinalIgnoreCase),
            HasOutfit = HasOutfit,
            HasFace = HasFace,
            Layout = Layout,
            Notes = new List<string>(Notes),
        };

        public bool SameContent(AvatarFile o) =>
            o != null && string.Equals(Rig, o.Rig, StringComparison.OrdinalIgnoreCase) && Controls.SequenceEqual(o.Controls)
            && Clothing.SequenceEqual(o.Clothing, StringComparer.OrdinalIgnoreCase)
            && Collections.SequenceEqual(o.Collections, StringComparer.OrdinalIgnoreCase);

        /// <summary>A setting's value (not for colours).</summary>
        public int Get(int id) => AvatarExtras.IsExtra(id) ? AvatarExtras.Get(Controls, id) : unchecked((sbyte)Controls[id]);
        /// <summary>Changes a setting and leaves what else is kept in its bits (AvatarExtras) as it is, so the number can end up one higher or lower.</summary>
        public void Set(int id, int value)
        {
            if (AvatarExtras.IsExtra(id)) { AvatarExtras.Set(Controls, id, value); return; }
            value = Math.Max(-128, Math.Min(127, value));
            // a ready-made skin tone or eye colour takes the place of the avatar's own, as in Home
            if ((id == 0 || id == 66) && value != Get(id)) AvatarExtras.SetOwnColour(Controls, id == 0 ? AvatarExtras.SkinColour : AvatarExtras.EyeColour, null);
            Controls[id] = unchecked((byte)(sbyte)AvatarExtras.SliderValue(Controls, id, value));
        }
        public (byte R, byte G, byte B) GetColour(int id)
        {
            if (!AvatarExtras.IsOwnColour(id)) return (Controls[id], Controls[id + 1], Controls[id + 2]);
            var ready = id == AvatarExtras.SkinColour ? AvatarExtras.Tones : AvatarExtras.Eyes;
            int c = AvatarExtras.OwnColour(Controls, id) ?? ready[Math.Max(0, Math.Min(ready.Length - 1, Get(id == AvatarExtras.SkinColour ? 0 : 66)))];
            return ((byte)(c >> 16), (byte)(c >> 8), (byte)c);
        }
        public void SetColour(int id, byte r, byte g, byte b)
        {
            if (AvatarExtras.IsOwnColour(id)) { AvatarExtras.SetOwnColour(Controls, id, r << 16 | g << 8 | b); return; }
            SetChannel(id, r); SetChannel(id + 1, g); SetChannel(id + 2, b);
        }
        /// <summary>One of the red, green and blue values.</summary>
        public void SetChannel(int id, int value) => Controls[id] = AvatarExtras.ColourValue(Controls, id, Math.Max(0, Math.Min(255, value)));

        // ------------------------------------------------------------------ ids

        /// <summary>"0074a3165ffd461f..." or with dashes anywhere -> "0074A316-5FFD461F-8B19AB05-538F53E3", or null if it isn't an id.</summary>
        public static string NormalizeId(string text)
        {
            if (text == null) return null;
            var hex = new StringBuilder(32);
            foreach (char c in text.Trim().Trim('{', '}', '"'))
            {
                if (c == '-' || c == ' ') continue;
                if (!Uri.IsHexDigit(c) || hex.Length == 32) return null;
                hex.Append(char.ToUpperInvariant(c));
            }
            if (hex.Length != 32) return null;
            string h = hex.ToString();
            return $"{h.Substring(0, 8)}-{h.Substring(8, 8)}-{h.Substring(16, 8)}-{h.Substring(24, 8)}";
        }

        private static string IdAt(byte[] b, int at)
        {
            var s = new StringBuilder(35);
            for (int i = 0; i < 16; i++)
            {
                if (i > 0 && i % 4 == 0) s.Append('-');
                s.Append(b[at + i].ToString("X2"));
            }
            return s.ToString();
        }

        private static byte[] IdBytes(string id)
        {
            string n = NormalizeId(id) ?? throw new InvalidDataException($"\"{id}\" is not a valid item id.");
            n = n.Replace("-", "");
            var b = new byte[16];
            for (int i = 0; i < 16; i++) b[i] = Convert.ToByte(n.Substring(i * 2, 2), 16);
            return b;
        }

        // ------------------------------------------------------------------ reading

        public static AvatarFile Load(string path)
        {
            var info = new FileInfo(path);
            if (info.Length > 4 * 1024 * 1024) throw new InvalidDataException("This file is far too large to be an avatar.");
            byte[] data = File.ReadAllBytes(path);
            try { return LooksLikeJson(data) ? ReadJson(data) : Read(data); }
            catch (Exception ex) when (ex is ArgumentOutOfRangeException || ex is IndexOutOfRangeException)
            {
                throw new InvalidDataException("The avatar file is cut short or damaged.", ex);
            }
        }

        private static bool LooksLikeJson(byte[] b)
        {
            int i = b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF ? 3 : 0;
            while (i < b.Length && (b[i] == ' ' || b[i] == '\t' || b[i] == '\r' || b[i] == '\n')) i++;
            return i < b.Length && b[i] == '{';
        }

        private sealed class Cursor
        {
            public readonly byte[] B;
            public int At;
            public Cursor(byte[] b) { B = b; }
            public int Left => B.Length - At;
            public int Word()
            {
                if (Left < 4) throw new InvalidDataException("The avatar file is cut short.");
                int v = BinaryPrimitives.ReadInt32BigEndian(new ReadOnlySpan<byte>(B, At, 4));
                At += 4;
                return v;
            }
            public string Id()
            {
                if (Left < 16) throw new InvalidDataException("The avatar file is cut short.");
                string s = IdAt(B, At);
                At += 16;
                return s;
            }
            public string Tag()
            {
                if (Left < 4) return null;
                string s = Encoding.ASCII.GetString(B, At, 4);
                At += 4;
                return s;
            }
        }

        public static AvatarFile Read(byte[] data)
        {
            if (data == null || data.Length < 8) throw new InvalidDataException("This is not an avatar file (too short).");
            var a = new AvatarFile { HasOutfit = false, HasFace = false };
            var c = new Cursor(data);
            int first = BinaryPrimitives.ReadInt32BigEndian(new ReadOnlySpan<byte>(data, 0, 4));
            if (first < 0)
            {
                if (first < -3) throw new InvalidDataException("This is not an avatar file.");
                c.At = 4;
                if (first != -2) a.ReadOutfit(c);
                if (first != -3) a.ReadControls(c, LegacyControlCount);
                a.Layout = "old layout without tags";
            }
            else a.ReadBlocks(c);

            if (!a.HasOutfit && !a.HasFace) throw new InvalidDataException("This avatar file has neither an outfit nor a face in it.");
            if (a.HasFace) a.CheckNewAsian();
            return a;
        }

        private void ReadBlocks(Cursor c)
        {
            int version = -1;
            bool ended = false;
            while (!ended)
            {
                int at = c.At;
                string tag = c.Tag();
                if (tag == null) { Notes.Add("The end marker (endb) is missing."); break; }
                switch (tag)
                {
                    case "clot":
                        version = c.Word();
                        ReadOutfit(c);
                        break;
                    case "cust":
                        version = c.Word();
                        ReadControls(c, version == CurrentVersion ? ControlCount : LegacyControlCount);
                        break;
                    case "cltn":
                        version = c.Word();
                        int n = Count(c.Word(), "collections");
                        for (int i = 0; i < n; i++) Collections.Add(c.Id());
                        break;
                    case "arep":
                        version = c.Word();
                        int reps = c.Word();
                        if (reps < 0 || reps > c.Left / 20) throw new InvalidDataException("The animation list in this avatar file is damaged.");
                        c.At += reps * 20;
                        if (reps > 0) Notes.Add($"The file lists {reps} additional animation set(s). The game ignores them, so they aren't saved.");
                        break;
                    case "endb":
                        ended = true;
                        break;
                    default:
                        if (at == 0) throw new InvalidDataException("This is not an avatar file.");
                        Notes.Add($"Unknown data at byte {at} was skipped (the game stops there too).");
                        ended = true;
                        break;
                }
            }
            Layout = version == CurrentVersion ? "version 140 (1.40 and later)" : version >= 0 ? $"version {version} (before 1.40)" : "";
        }

        private static int Count(int n, string what)
        {
            if (n < 0 || n > MaxItems) throw new InvalidDataException($"The avatar file lists {n} {what}; the game allows {MaxItems} at most.");
            return n;
        }

        private void ReadOutfit(Cursor c)
        {
            Rig = c.Id();
            int n = Count(c.Word(), "clothing items");
            Clothing.Clear();
            for (int i = 0; i < n; i++) Clothing.Add(c.Id());
            HasOutfit = true;
        }

        private void ReadControls(Cursor c, int count)
        {
            var raw = new byte[count];
            for (int i = 0; i < count; i++)
            {
                // some 1.40 files stop one setting short: the next word is then the next block's tag
                if (count == ControlCount && i == ControlCount - 1 && AtTagOrEnd(c))
                {
                    Notes.Add("The file has 106 settings instead of 107 (the last one is 0).");
                    break;
                }
                raw[i] = unchecked((byte)c.Word());
            }
            Controls = count == LegacyControlCount ? FromLegacy(raw, Notes) : raw;
            HasFace = true;
        }

        private static bool AtTagOrEnd(Cursor c)
        {
            if (c.Left < 4) return true;
            string t = Encoding.ASCII.GetString(c.B, c.At, 4);
            return t == "clot" || t == "cust" || t == "cltn" || t == "arep" || t == "endb";
        }

        /// <summary>As the game does after loading: the ninth heritage value only counts when it makes sense with the other eight.</summary>
        private void CheckNewAsian()
        {
            int sum = 0;
            for (int i = 1; i <= 8; i++) sum += Get(i);
            int extra = Get(106);
            if (extra != 0 && (sum > 99 || extra < 0 || extra > 100)) Set(106, 0);
        }

        /// <summary>The colour lists used before 1.40, where files held a number instead of a colour (first entry of the make-up lists = none).</summary>
        public static readonly int[] HairPalette = { 0xB29966, 0xE5CC7F, 0x4C2619, 0x874930, 0x0C0C0C, 0xAC4E0A, 0xB2994C, 0x7F1900, 0x646464, 0xB1B1B1, 0xCCCCCC, 0xCC0C0C, 0xB20C99, 0xE547DC, 0x0C1999 };
        public static readonly int[] EyeShadowPalette = { 0xFF00FF, 0xBE9679, 0x71513C, 0xBD818B, 0x828558, 0xAA90A7, 0x70364D, 0xF9D495, 0x374361, 0x797577, 0x2E2E2E };
        public static readonly int[] EyeLinerPalette = { 0xFF00FF, 0x050505, 0x202462, 0x523128, 0x004644 };
        public static readonly int[] BlusherPalette = { 0xFF00FF, 0xD91B4E, 0xED626F, 0xD04579, 0xB04843 };
        public static readonly int[] LipstickPalette = { 0xFF00FF, 0xFF86B8, 0xDE5D45, 0xE60034, 0xF54B7A, 0xC5013E, 0x851434, 0x792E6E, 0x763124, 0x180909 };

        /// <summary>The 89 settings of older files moved to their places in the 107 (CharacterSettings::SetControlValueLegacy135).</summary>
        private static byte[] FromLegacy(byte[] old, List<string> notes)
        {
            var r = new byte[ControlCount];
            Array.Copy(old, r, 65);
            r[65] = old[67]; r[66] = old[69]; r[67] = old[71]; r[68] = old[73]; r[69] = old[75];
            Array.Copy(old, 77, r, 70, 12);
            void Colour(int source, int target, int[] palette)
            {
                int i = unchecked((sbyte)old[source]);
                if (i < 0 || i >= palette.Length)
                {
                    notes.Add($"Colour number {i} is not in the game's list; the first one is used.");
                    i = 0;
                }
                r[target] = (byte)(palette[i] >> 16); r[target + 1] = (byte)(palette[i] >> 8); r[target + 2] = (byte)palette[i];
            }
            Colour(65, 82, HairPalette);
            Colour(66, 91, HairPalette);
            Colour(68, 94, HairPalette);
            Colour(70, 100, EyeShadowPalette);
            Colour(72, 97, EyeLinerPalette);
            Colour(74, 103, BlusherPalette);
            Colour(76, 88, LipstickPalette);
            return r;
        }

        // ------------------------------------------------------------------ writing

        public byte[] Write(AvatarPart part = AvatarPart.Everything)
        {
            if (Clothing.Count > MaxItems) throw new InvalidDataException($"An avatar can wear {MaxItems} items at most (this one has {Clothing.Count}).");
            if (Collections.Count > MaxItems) throw new InvalidDataException($"An avatar can have {MaxItems} collections at most (this one has {Collections.Count}).");
            using (var m = new MemoryStream())
            {
                void Tag(string t) => m.Write(Encoding.ASCII.GetBytes(t), 0, 4);
                void Word(int v) { var b = new byte[4]; BinaryPrimitives.WriteInt32BigEndian(b, v); m.Write(b, 0, 4); }
                void Id(string id) => m.Write(IdBytes(id), 0, 16);
                if (part != AvatarPart.FaceOnly)
                {
                    Tag("clot"); Word(CurrentVersion); Id(Rig); Word(Clothing.Count);
                    foreach (string id in Clothing) Id(id);
                }
                if (part != AvatarPart.OutfitOnly)
                {
                    Tag("cust"); Word(CurrentVersion);
                    for (int i = 0; i < ControlCount; i++) Word(unchecked((sbyte)Controls[i]));
                }
                if (part == AvatarPart.Everything)
                {
                    Tag("cltn"); Word(CurrentVersion); Word(Collections.Count);
                    foreach (string id in Collections) Id(id);
                }
                Tag("endb");
                return m.ToArray();
            }
        }

        /// <summary>Saves an .AVTR, or the game's JSON when the name ends in .json. The old file is only replaced once the new one is complete.</summary>
        public void Save(string path, AvatarPart part = AvatarPart.Everything, Func<string, string> typeOf = null)
        {
            byte[] data = path.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ? Encoding.UTF8.GetBytes(WriteJson(typeOf)) : Write(part);
            string temp = path + ".tmp" + Guid.NewGuid().ToString("N").Substring(0, 8);
            try
            {
                File.WriteAllBytes(temp, data);
                File.Move(temp, path, true);
            }
            finally
            {
                try { if (File.Exists(temp)) File.Delete(temp); } catch (IOException) { }
            }
        }

        // ------------------------------------------------------------------ the game's JSON (AvatarSetupData::WriteJson: how 1.40+ sends avatars to the server)

        private static readonly string[] JsonTypeNames =
        {
            "Hat", "Hair", "Glasses", "Headphones", "JewelleryLeft", "JewelleryRight", "FaceHair", "Torso", "Hands", "Legs", "Feet", "HeadDress",
            "FullHeadDress", "TorsoLegs", "TorsoLegsFeet", "LegsFeet", "FullBodySuit", "BodySuit",
        };

        /// <summary>The database's slot name -> the game's component type.</summary>
        public static string JsonType(string slot)
        {
            switch (slot)
            {
                case "HeadPhones": return "Headphones";
                case "FacialHair": case "FaceHair": return "FaceHair";
                case "Jewellery": return "JewelleryLeft";
                case "Outfit": case "TorsoAndLegs": return "TorsoLegs";
                case "TorsoLegsAndFeet": return "TorsoLegsFeet";
                case "LegsAndFeet": return "LegsFeet";
            }
            return JsonTypeNames.FirstOrDefault(t => string.Equals(t, slot, StringComparison.OrdinalIgnoreCase)) ?? "";   // the base body's type is set by its rig, not by the game: left blank
        }

        public string WriteJson(Func<string, string> typeOf = null)
        {
            using (var m = new MemoryStream())
            {
                using (var w = new Utf8JsonWriter(m, new JsonWriterOptions { Indented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
                {
                    w.WriteStartObject();
                    w.WriteNumber("versionId", CurrentVersion);
                    w.WriteString("rigId", Rig);
                    w.WriteNumber("numActiveCollections", Collections.Count);
                    w.WriteNumber("numPreCollections", 0);
                    w.WriteNumber("numComponents", Clothing.Count);
                    w.WriteString("customCharacterId", Convert.ToBase64String(Controls));
                    w.WriteNumber("ethnicityTypeForUI", MainHeritage());
                    w.WriteStartArray("activeCollections");
                    foreach (string id in Collections) { w.WriteStartObject(); w.WriteString("id", id); w.WriteEndObject(); }
                    w.WriteEndArray();
                    w.WriteStartArray("preCollectionItems");
                    w.WriteEndArray();
                    w.WriteStartArray("components");
                    foreach (string id in Clothing)
                    {
                        string type = JsonTypes.TryGetValue(id, out string known) ? known : JsonType(typeOf?.Invoke(id));
                        w.WriteStartObject();
                        w.WriteString("id", id);
                        w.WriteString("type", type);
                        w.WriteNumber("isActive", 1);
                        w.WriteEndObject();
                    }
                    w.WriteEndArray();
                    w.WriteEndObject();
                }
                return Encoding.UTF8.GetString(m.ToArray());
            }
        }

        private int MainHeritage()
        {
            int best = 0, value = int.MinValue;
            for (int i = 0; i < AvatarControls.Heritage.Length; i++)
                if (Get(AvatarControls.Heritage[i].Id) > value) { value = Get(AvatarControls.Heritage[i].Id); best = i; }
            return best;
        }

        public static AvatarFile ReadJson(byte[] utf8)
        {
            JsonDocument doc;
            int bom = utf8.Length >= 3 && utf8[0] == 0xEF && utf8[1] == 0xBB && utf8[2] == 0xBF ? 3 : 0;
            try { doc = JsonDocument.Parse(new ReadOnlyMemory<byte>(utf8, bom, utf8.Length - bom), new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip }); }
            catch (JsonException ex) { throw new InvalidDataException("The JSON can't be read: " + ex.Message, ex); }
            using (doc)
            {
                var root = doc.RootElement;
                var a = new AvatarFile { Layout = "game JSON" };
                string Text(JsonElement e, string name) =>
                    e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
                IEnumerable<JsonElement> Items(string name) =>
                    root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array ? v.EnumerateArray().ToArray() : Enumerable.Empty<JsonElement>();

                string face = Text(root, "customCharacterId"), rig = Text(root, "rigId");
                if (face == null && rig == null) throw new InvalidDataException("This JSON is not an avatar (it has no rigId or customCharacterId).");
                a.HasOutfit = rig != null;
                if (rig != null) a.Rig = NormalizeId(rig) ?? throw new InvalidDataException("The JSON's rigId is not a valid id.");
                a.HasFace = face != null;
                if (face != null)
                {
                    byte[] bytes;
                    try { bytes = Convert.FromBase64String(face.Trim()); }
                    catch (FormatException ex) { throw new InvalidDataException("The JSON's customCharacterId is not valid base64.", ex); }
                    if (bytes.Length < ControlCount - 1 || bytes.Length > ControlCount + 1)
                        throw new InvalidDataException($"The JSON's customCharacterId holds {bytes.Length} settings; {ControlCount} were expected.");
                    Array.Copy(bytes, a.Controls, Math.Min(bytes.Length, ControlCount));
                }
                foreach (var e in Items("activeCollections"))
                {
                    string id = NormalizeId(Text(e, "id"));
                    if (id != null) a.Collections.Add(id);
                }
                foreach (var e in Items("components"))
                {
                    string id = NormalizeId(Text(e, "id"));
                    if (id == null) { a.Notes.Add("An item without a valid id was skipped."); continue; }
                    a.Clothing.Add(id);
                    string type = Text(e, "type");
                    if (!string.IsNullOrEmpty(type)) a.JsonTypes[id] = type;
                }
                Count(a.Clothing.Count, "clothing items");
                Count(a.Collections.Count, "collections");
                int before = Items("preCollectionItems").Count();
                if (before > 0) a.Notes.Add($"The JSON also lists {before} item(s) worn before a collection was put on. They aren't part of the avatar and are left out.");
                if (a.HasFace) a.CheckNewAsian();
                return a;
            }
        }
    }

    // ------------------------------------------------------------------ the settings

    /// <summary>One slider: its number in the file, its name and the range the game's own avatar editor uses.</summary>
    public sealed class AvatarControl
    {
        public int Id;
        public string Name;
        public string Group;
        public string GameName;
        public int Min, Max;
        public string Low, High;    // what the two ends mean, when that is known
    }

    public sealed class AvatarColour
    {
        public int Id;              // red; green and blue follow
        public string Name;
        public int[] Palette;
        public int Opacity = -1;    // the setting for how strong it is, if any
    }

    /// <summary>What each of the 107 settings is (names from the 1.82.09 developer build's symbols).</summary>
    public static class AvatarControls
    {
        public const string GBody = "Body & skin", GSkin = "Skin details", GHead = "Head", GBrow = "Brow", GEyes = "Eyes", GEars = "Ears", GCheeks = "Cheeks & jowls",
            GNose = "Nose", GMouth = "Mouth", GChin = "Chin & neck", GMakeUp = "Make-up strength", GAsym = "Asymmetry", GHeritage = "Heritage",
            GBust = "Bust / chest", GRear = "Rear", GSize = "Body size", GSizes = "Head, neck & nose size", GFeet = "Feet & hands";
        /// <summary>The groups that only the Revamped EBOOT has (AvatarExtras).</summary>
        public static readonly string[] RevampedGroups = { GBust, GRear, GSize, GSizes, GFeet };

        public static readonly (int Id, string Name)[] Heritage =
        {
            (1, "White"), (2, "East Asian"), (3, "Asian"), (4, "Black"), (5, "Middle Eastern"), (6, "Latino / Hispanic"),
            (7, "Native American"), (8, "Native Australian"), (106, "New Asian"),
        };

        public static readonly AvatarControl[] All = Build().ToArray();
        private static readonly Dictionary<int, AvatarControl> ById = All.ToDictionary(c => c.Id);
        public static AvatarControl Find(int id) => ById.TryGetValue(id, out var c) ? c : null;
        public static IEnumerable<AvatarControl> InGroup(string group) => All.Where(c => c.Group == group);

        public static readonly AvatarColour[] Colours =
        {
            new AvatarColour { Id = 82, Name = "Hair", Palette = AvatarFile.HairPalette },
            new AvatarColour { Id = 94, Name = "Eyebrows", Palette = AvatarFile.HairPalette },
            new AvatarColour { Id = 91, Name = "Facial hair", Palette = AvatarFile.HairPalette },
            new AvatarColour { Id = 100, Name = "Eye shadow", Palette = AvatarFile.EyeShadowPalette, Opacity = 67 },
            new AvatarColour { Id = 97, Name = "Eye liner", Palette = AvatarFile.EyeLinerPalette, Opacity = 68 },
            new AvatarColour { Id = 103, Name = "Blusher", Palette = AvatarFile.BlusherPalette, Opacity = 69 },
            new AvatarColour { Id = 88, Name = "Lipstick", Palette = AvatarFile.LipstickPalette, Opacity = 70 },
            new AvatarColour { Id = AvatarExtras.SkinColour, Name = "Own skin", Palette = AvatarExtras.Tones },
            new AvatarColour { Id = AvatarExtras.EyeColour, Name = "Own eye", Palette = AvatarExtras.Eyes },
        };

        /// <summary>Everything that shapes or paints the head: all settings except body, height, skin tone and heritage.</summary>
        public static bool IsFaceShape(int id) => (id >= 11 && id <= 58) || (id >= 72 && id <= 81);

        /// <summary>
        /// Why a setting or colour needs the Revamped EBOOT for this body, or null when Home itself shows it. The tab only offers these when
        /// AvatarExtras.Shown is on.
        /// </summary>
        public static string Revamped(int id, bool female)
        {
            if (AvatarExtras.IsExtra(id) || AvatarExtras.IsOwnColour(id) || id >= AvatarBust.SizeId && id <= AvatarBust.RearId) return "Home without the Revamped EBOOT keeps it in the avatar and shows nothing of it.";
            if (!female && ((id >= 67 && id <= 71) || (id >= 88 && id <= 90) || (id >= 97 && id <= 105))) return "Home's make-up is switched off for male avatars; the Revamped EBOOT switches it on.";
            if (female && id >= 91 && id <= 93) return "Home's facial hair is switched off for female avatars; the Revamped EBOOT switches it on.";
            return null;
        }

        private static IEnumerable<AvatarControl> Build()
        {
            AvatarControl C(int id, string group, string name, string game, int min = -100, int max = 100) =>
                new AvatarControl { Id = id, Group = group, Name = name, GameName = game, Min = min, Max = max };
            AvatarControl E(int id, string group, string name, string game, string low, string high)
            {
                var c = C(id, group, name, game);
                c.Low = low; c.High = high;
                return c;
            }

            yield return C(0, GBody, "Skin tone", "SkinTone", 0, 11);
            yield return C(9, GBody, "Build", "BodyFatness");
            yield return C(10, GBody, "Height", "BodyHeight");
            foreach (var (id, name) in Heritage) yield return C(id, GHeritage, name, id == 106 ? "NewAsian" : name.Replace(" ", "").Replace("/", ""), 0, 100);

            yield return C(59, GSkin, "Freckles", "Freckles", 0);
            yield return C(60, GSkin, "Crow's feet", "CrowsFeet", 0);
            yield return C(61, GSkin, "Mouth wrinkles", "MouthWrinkles", 0);
            yield return C(62, GSkin, "Neck wrinkles", "NeckWrinkles", 0);
            yield return C(63, GSkin, "Brow wrinkles", "BrowWrinkles", 0);
            yield return C(64, GSkin, "Under-eye darkness", "EyeDarkness", 0);

            yield return C(11, GHead, "Head width", "HeadWidth");
            yield return C(12, GHead, "Head height", "HeadHeight");
            yield return C(73, GHead, "Head depth", "HeadDepth");
            yield return C(13, GHead, "Cranium width", "CraniumWidth");
            yield return C(14, GHead, "Cranium size", "CraniumScale");
            yield return C(72, GHead, "Forehead slope", "ForeheadSlope");
            yield return C(75, GHead, "Forehead width", "ForeheadWidth");
            yield return C(74, GHead, "Face width", "FaceWidth");
            yield return C(19, GHead, "Face depth", "FaceDepth");
            yield return C(20, GHead, "Face size", "FaceScale");

            yield return C(65, GBrow, "Eyebrow style", "Eyebrows", 0, 3);
            yield return C(15, GBrow, "Brow width", "BrowWidth");
            yield return C(16, GBrow, "Brow height", "BrowHeight");
            yield return C(17, GBrow, "Brow angle", "BrowAngle");
            yield return C(18, GBrow, "Brow depth", "BrowSet");

            yield return C(66, GEyes, "Eye colour", "EyeColour", 0, 5);
            yield return C(21, GEyes, "Eye spacing", "EyesDistanceApart");
            yield return C(22, GEyes, "Eye height", "EyesHeight");
            yield return C(23, GEyes, "Eye angle", "EyesAngle");
            yield return C(24, GEyes, "Eye size", "EyesScale");
            yield return C(76, GEyes, "Eye droop", "EyeDroop");
            yield return C(77, GEyes, "Eye overhang", "EyeOverhang");

            yield return C(28, GEars, "Ear size", "EarsScale");
            yield return C(27, GEars, "Ear angle", "EarsAngle");
            yield return C(78, GEars, "Ear height", "EarHeight");
            yield return C(79, GEars, "Ear depth", "EarDepth");

            yield return C(25, GCheeks, "Cheek width", "CheeksWidth");
            yield return C(26, GCheeks, "Cheek height", "CheeksHeight");
            yield return C(80, GCheeks, "Cheek fullness", "CheekFullness");
            yield return C(81, GCheeks, "Cheek shape", "CheekShape");
            yield return C(33, GCheeks, "Jowl width", "JowlWidth");
            yield return C(34, GCheeks, "Jowl height", "JowlHeight");

            yield return C(29, GNose, "Nose width", "NoseWidth");
            yield return C(30, GNose, "Nose height", "NoseHeight");
            yield return C(31, GNose, "Nose angle", "NoseAngle");
            yield return C(32, GNose, "Nose length", "NoseLength");

            yield return C(35, GMouth, "Lip width", "LipsWidth");
            yield return C(36, GMouth, "Lip height", "LipsHeight");
            yield return C(37, GMouth, "Lip depth", "LipsDepth");
            yield return C(38, GMouth, "Lip fullness", "LipsFullness");

            yield return C(39, GChin, "Chin width", "ChinWidth");
            yield return C(40, GChin, "Chin height", "ChinHeight");
            yield return C(41, GChin, "Chin angle", "ChinAngle");
            yield return C(42, GChin, "Double chin", "ChinDoubleChin");
            yield return C(43, GChin, "Neck thickness", "NeckThickness");
            yield return C(44, GChin, "Neck length", "NeckLength");

            yield return C(67, GMakeUp, "Eye shadow", "EyeShadowOpacity", 0);
            yield return C(68, GMakeUp, "Eye liner", "EyeLinerOpacity", 0);
            yield return C(69, GMakeUp, "Blusher", "BlusherOpacity", 0);
            yield return C(70, GMakeUp, "Lipstick", "LipstickOpacity", 0);
            yield return C(71, GMakeUp, "Lipstick gloss", "LipstickGloss", 0);

            // what the Revamped EBOOT has under New
            yield return C(AvatarBust.SizeId, GBust, "Size", "BodyBust");
            yield return C(AvatarBust.LiftId, GBust, "Lift", "BodyBustLift");
            yield return E(AvatarExtras.BustApart, GBust, "Apart", "BustApart", "closer together", "further apart");
            yield return E(AvatarExtras.BustUneven, GBust, "Uneven lift", "BustUneven", "the avatar's right side higher", "the avatar's left side higher");
            yield return E(AvatarExtras.BustSide, GBust, "Uneven size", "", "the avatar's right side smaller", "the avatar's right side bigger");
            yield return C(AvatarBust.RearId, GRear, "Size", "BodyRear");
            yield return C(AvatarExtras.RearLift, GRear, "Lift", "RearLift");
            yield return C(AvatarExtras.RearWidth, GRear, "Width", "RearWide");
            yield return E(AvatarExtras.RearUneven, GRear, "Uneven lift", "RearUneven", "the avatar's right side higher", "the avatar's left side higher");
            yield return E(AvatarExtras.BodyWidth, GSize, "Width", "BodyWide", "half as wide", "one and a half times as wide");
            yield return E(AvatarExtras.BodyTall, GSize, "Height", "BodyTall", "half as tall", "one and a half times as tall");
            yield return C(AvatarExtras.HeadSize, GSizes, "Head size", "HeadSize");
            yield return C(AvatarExtras.NeckLength, GSizes, "Neck length", "NeckSize");
            yield return C(AvatarExtras.NeckThickness, GSizes, "Neck thickness", "NeckThick");
            yield return C(AvatarExtras.NeckBulk, GSizes, "Neck bulk", "NeckBulk");
            yield return C(AvatarExtras.NoseLength, GSizes, "Nose length", "NoseSize");
            yield return E(AvatarExtras.NoseTilt, GSizes, "Nose tilt", "NoseTilt", "down", "up");
            yield return C(AvatarExtras.FeetSize, GFeet, "Feet size", "FeetSize");
            yield return E(AvatarExtras.FeetSide, GFeet, "Feet uneven", "FeetSide", "the avatar's right foot bigger", "the avatar's left foot bigger");
            yield return C(AvatarExtras.HandSize, GFeet, "Hands size", "HandSize");
            yield return E(AvatarExtras.HandSide, GFeet, "Hands uneven", "HandSide", "the avatar's right hand bigger", "the avatar's left hand bigger");

            string[] parts = { "Cranium", "Face", "Eyes", "Ears", "Lips", "Chin", "Nose" };
            string[] game = { "CraniumAsymmetry", "FaceAsymmetry", "EyesAsymmetry", "EarsAsymmetry", "LipsAsymmetry", "ChinAsymmetry", "NoseBroken" };
            for (int i = 0; i < parts.Length; i++)
            {
                yield return C(45 + i * 2, GAsym, parts[i] + " sideways", game[i] + "X");
                yield return C(46 + i * 2, GAsym, parts[i] + " up / down", game[i] + "Y");
            }
        }

        /// <summary>
        /// Keeps the nine heritage values adding up to 100 after one was changed, as the game does
        /// (AdjustEthnicitiesToAddTo100Percent): the others give or take one point at a time in turn.
        /// </summary>
        public static void BalanceHeritage(AvatarFile a, int changedId)
        {
            int n = Heritage.Length;
            var v = new int[n];
            int changed = 0;
            for (int i = 0; i < n; i++)
            {
                v[i] = Math.Max(0, Math.Min(100, a.Get(Heritage[i].Id)));
                if (Heritage[i].Id == changedId) changed = i;
            }
            int total = v.Sum();
            for (int i = 0, idle = 0; total > 100 && idle <= n; i = (i + 1) % n)
            {
                if (i == changed || v[i] <= 0) { idle++; continue; }
                v[i]--; total--; idle = 0;
            }
            for (int i = 0, idle = 0; total < 100 && idle <= n; i = (i + 1) % n)
            {
                if (i == changed || v[i] <= 0 || v[i] >= 100) { idle++; continue; }
                v[i]++; total++; idle = 0;
            }
            if (total < 100)   // nothing else in the mix: the rest goes to White, or to East Asian if White is the one being changed
                v[changed == 0 ? 1 : 0] += 100 - total;
            for (int i = 0; i < n; i++) a.Set(Heritage[i].Id, v[i]);
        }

        // ------------------------------------------------------------------ random faces

        private static readonly int[] NaturalHair = { 0x14100E, 0x2B1D14, 0x37231A, 0x5F3E26, 0x8C643C, 0x784019, 0xAF5523, 0xCDAA69, 0xE6D7B4, 0x969696, 0x3C2A1E, 0x6B4A2E };
        private static readonly int[] BoldHair = { 0xE0488C, 0x3A6FE0, 0x7A3AC0, 0x2EA060, 0xE04030, 0x30C0D0 };
        private static readonly int[] RandomLips = { 0xB0283C, 0xC85A6E, 0x9E4A4A, 0xD07888, 0x8A2840, 0xC08070 };
        private static readonly int[] RandomShadow = { 0x6E5A78, 0x50463C, 0x8C6E50, 0x3C4664, 0x785064, 0x5A6E5A };
        private static readonly int[] RandomBlusher = { 0xD48A8A, 0xC87878, 0xE0A090, 0xB46E6E };

        /// <summary>A new random look around the current one. Strength 0-100; settings in <paramref name="locked"/> are left alone.</summary>
        public static void Randomise(AvatarFile a, Random rng, int strength, bool body, bool face, bool colours, Func<int, bool> locked)
        {
            double k = Math.Max(0, Math.Min(100, strength)) / 50.0;
            void Nudge(int id, double spread)
            {
                if (locked(id)) return;
                var c = Find(id);
                double off = (rng.NextDouble() - rng.NextDouble()) * spread * k;
                a.Set(id, Math.Max(c.Min, Math.Min(c.Max, (int)Math.Round(a.Get(id) + off))));
            }
            void Put(int id, int value) { if (!locked(id)) a.Set(id, value); }
            void Paint(int id, int rgb) { if (!locked(id)) a.SetColour(id, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb); }
            int Scale(int rgb, double f) => ((int)(((rgb >> 16) & 255) * f) << 16) | ((int)(((rgb >> 8) & 255) * f) << 8) | (int)((rgb & 255) * f);

            if (body) { Nudge(9, 50); Nudge(10, 45); }
            if (face)
            {
                for (int id = 11; id <= 44; id++) Nudge(id, 55);
                for (int id = 72; id <= 81; id++) Nudge(id, 55);
                for (int id = 45; id <= 58; id++) Nudge(id, 10);
                for (int id = 59; id <= 64; id++) Put(id, (int)(rng.NextDouble() * (id == 59 ? 40 : 15)));
                Put(65, rng.Next(4));
                Put(66, rng.Next(6));
            }
            if (colours)
            {
                int hair = rng.Next(100) < 9 ? BoldHair[rng.Next(BoldHair.Length)] : NaturalHair[rng.Next(NaturalHair.Length)];
                Paint(82, hair); Paint(94, Scale(hair, .75)); Paint(91, Scale(hair, .9));
                bool female = a.IsFemale, made = rng.Next(100) < (female ? 70 : 8);
                Put(67, made ? rng.Next(10, 70) : 0);
                Put(68, made ? rng.Next(10, 80) : 0);
                Put(69, female && rng.Next(100) < 50 ? rng.Next(10, 50) : 0);
                Put(70, female && rng.Next(100) < 60 ? rng.Next(20, 80) : 0);
                Put(71, rng.Next(0, 60));
                Paint(88, RandomLips[rng.Next(RandomLips.Length)]);
                Paint(97, rng.Next(2) == 0 ? 0x141414 : 0x3C2814);
                Paint(100, RandomShadow[rng.Next(RandomShadow.Length)]);
                Paint(103, RandomBlusher[rng.Next(RandomBlusher.Length)]);
            }
        }

        /// <summary>A mix of two avatars' appearance: 0 = a, 100 = b. Skin tone, eyebrow style and eye colour switch half way.</summary>
        public static byte[] Blend(byte[] a, byte[] b, int percent)
        {
            double t = Math.Max(0, Math.Min(100, percent)) / 100.0;
            a = AvatarExtras.Modern(a); b = AvatarExtras.Modern(b);
            var r = (byte[])a.Clone();
            for (int i = 0; i < r.Length; i++)
            {
                if (i == 0 || i == 65 || i == 66) { r[i] = t < 0.5 ? a[i] : b[i]; continue; }
                if (i >= 82 && i <= 105 && !(i >= AvatarBust.SizeId && i <= AvatarBust.RearId)) { r[i] = (byte)Math.Round(a[i] + (b[i] - a[i]) * t); continue; }
                int x = unchecked((sbyte)a[i]), y = unchecked((sbyte)b[i]);
                r[i] = unchecked((byte)(sbyte)Math.Round(x + (y - x) * t));
            }
            AvatarExtras.Blend(a, b, t, r);
            return r;
        }
    }
}
