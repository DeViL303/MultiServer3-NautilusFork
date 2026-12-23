#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace Nautilus2027.Formats
{
    /// <summary>A wearable item: id, whose body it fits, where it goes and its name.</summary>
    public sealed class ClothingItem
    {
        public string Id { get; set; }
        public bool Female { get; set; }
        public string Slot { get; set; }
        public string Name { get; set; }
        /// <summary>A more exact component type than the slot, when known.</summary>
        public string Type { get; set; }
        /// <summary>The slot in words.</summary>
        public string Place => PlaceName(Slot);
        public string Tip => Name + "\n" + Id;

        public static string PlaceName(string slot)
        {
            switch (slot)
            {
                case "HeadPhones": return "Headphones";
                case "FacialHair": return "Facial hair";
                case "Outfit": return "One-piece";
                case "Race": return "Base body";
                default: return slot ?? "";
            }
        }
    }

    /// <summary>
    /// The names of about 41,000 PlayStation Home clothing items (dependencies\avatar\clothing.tsv.gz: id, M / F, slot, name, exact
    /// type; tab-separated). Avatars work without it, the items then just have no names.
    /// </summary>
    public static class AvatarClothing
    {
        public static readonly string[] Slots = { "Hair", "Hat", "Glasses", "HeadPhones", "FacialHair", "Jewellery", "Torso", "Legs", "Outfit", "Hands", "Feet", "Race" };

        private static readonly object Gate = new object();
        private static Dictionary<string, ClothingItem> _items;
        /// <summary>True once the names have been read (so Find won't have to wait for them).</summary>
        public static bool IsLoaded => System.Threading.Volatile.Read(ref _items) != null;
        /// <summary>Why the names couldn't be loaded, or null.</summary>
        public static string Problem { get; private set; }

        public static string DataFolder => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "dependencies", "avatar");

        /// <summary>All items by id. The first call reads the file (a fraction of a second), so call it from a background task.</summary>
        public static Dictionary<string, ClothingItem> Items
        {
            get
            {
                lock (Gate)
                {
                    if (_items != null) return _items;
                    var d = new Dictionary<string, ClothingItem>(StringComparer.OrdinalIgnoreCase);
                    string path = Path.Combine(DataFolder, "clothing.tsv.gz");
                    try
                    {
                        using (var f = File.OpenRead(path))
                        using (var z = new GZipStream(f, CompressionMode.Decompress))
                        using (var r = new StreamReader(z, Encoding.UTF8))
                        {
                            string line;
                            while ((line = r.ReadLine()) != null)
                            {
                                string[] p = line.Split('\t');
                                if (p.Length < 4) continue;
                                d[p[0]] = new ClothingItem { Id = p[0], Female = p[1] == "F", Slot = string.Intern(p[2]), Name = p[3], Type = p.Length > 4 && p[4].Length > 0 ? string.Intern(p[4]) : null };
                            }
                        }
                    }
                    catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException)
                    {
                        Problem = "Clothing names could not be loaded: " + ex.Message;
                    }
                    return _items = d;
                }
            }
        }

        public static ClothingItem Find(string id) => id != null && Items.TryGetValue(id, out var i) ? i : null;

        private static readonly string[] AllOnHead = { "Hair", "FacialHair", "HeadPhones", "Glasses", "LeftEar", "RightEar" };

        /// <summary>Whether a place is on the head (its models hang on the face skeleton).</summary>
        public static bool OnHead(string place) => Array.IndexOf(AllOnHead, place) >= 0;

        public static string[] PlacesOf(ClothingItem i) => i == null ? Array.Empty<string>() : PlacesOf(i.Slot, i.Type, i.Name);

        /// <summary>
        /// The places an item takes, from the game's rig objects: a costume takes all of them, a mask for the whole head the head and all that is on
        /// it, a hat takes the hair's. "Race" is the bare head itself. Without a component type it goes by the slot, and for earrings by the name.
        /// </summary>
        public static string[] PlacesOf(string slot, string type, string name)
        {
            switch ((type ?? "").ToLowerInvariant())
            {
                case "fullbodysuit": return new[] { "Race" }.Concat(AllOnHead).Concat(new[] { "Torso", "Hands", "Legs", "Feet" }).ToArray();
                case "fullheaddress": return new[] { "Race" }.Concat(AllOnHead).ToArray();
                case "headdress": return AllOnHead.Where(p => p != "Glasses").ToArray();
                case "torsolegsandfeet": return new[] { "Torso", "Legs", "Feet" };
                case "torsoandlegs": return new[] { "Torso", "Legs" };
                case "legsandfeet": return new[] { "Legs", "Feet" };
                case "jewelbothears": return new[] { "LeftEar", "RightEar" };
                case "jewelleftear": return new[] { "LeftEar" };
                case "jewelrightear": return new[] { "RightEar" };
                case "hair": case "hat": return new[] { "Hair" };
                case "tors": return new[] { "Torso" };
                case "legs": return new[] { "Legs" };
                case "feet": return new[] { "Feet" };
                case "hands": return new[] { "Hands" };
                case "glasses": return new[] { "Glasses" };
                case "headphones": return new[] { "HeadPhones" };
                case "facialhair": return new[] { "FacialHair" };
            }
            switch (slot)
            {
                case null: case "Unknown": return Array.Empty<string>();
                case "Outfit": return new[] { "Torso", "Legs" };
                case "Hat": return new[] { "Hair" };
                case "Jewellery":
                    bool Has(string w) => System.Text.RegularExpressions.Regex.IsMatch(name ?? "", "\\b" + w + "\\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                    bool left = Has("left"), right = Has("right");
                    return left == right ? new[] { "LeftEar", "RightEar" } : new[] { left ? "LeftEar" : "RightEar" };
                default: return new[] { slot };
            }
        }

        /// <summary>For AvatarFile.WriteJson.</summary>
        public static string TypeOf(string id) { var i = Find(id); return i == null ? null : i.Type ?? i.Slot; }

        /// <summary>Items for a body (null = both) and slot (null = all slots) whose name has every word of the query, or whose id contains it.</summary>
        public static List<ClothingItem> Search(bool? female, string slot, string query)
        {
            string q = (query ?? "").Trim();
            string[] words = q.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            string id = q.Replace("-", "");
            bool maybeId = id.Length >= 4 && id.All(Uri.IsHexDigit);
            return Items.Values.Where(i => (female == null || i.Female == female) && (slot == null || i.Slot == slot) &&
                    (words.All(w => i.Name.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0) ||
                     (maybeId && i.Id.Replace("-", "").IndexOf(id, StringComparison.OrdinalIgnoreCase) >= 0)))
                .OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase).ThenBy(i => i.Female).ThenBy(i => i.Id, StringComparer.Ordinal).ToList();
        }

        /// <summary>
        /// Puts an item on: it takes the place of whatever is worn in one of its places (PlacesOf), so a one-piece takes off top and trousers and the other
        /// way round, a hat takes off the hair, and a mask for the whole head all that is on it. Returns the ids taken off.
        /// </summary>
        public static List<string> Wear(AvatarFile a, ClothingItem item)
        {
            var off = new List<string>();
            var places = PlacesOf(item);
            int at = -1;
            for (int i = 0; i < a.Clothing.Count; i++)
            {
                var worn = Find(a.Clothing[i]);
                if (worn == null || (worn.Slot == "Race" ? item.Slot != "Race" : !(worn.Slot == item.Slot && places.Length == 0) && !PlacesOf(worn).Any(places.Contains))) continue;
                if (at < 0) at = i;
                off.Add(a.Clothing[i]);
            }
            a.Clothing.RemoveAll(off.Contains);
            a.Clothing.Insert(at < 0 ? a.Clothing.Count : Math.Min(at, a.Clothing.Count), item.Id);
            off.RemoveAll(x => string.Equals(x, item.Id, StringComparison.OrdinalIgnoreCase));
            return off;
        }

        /// <summary>The same item for the other body, matched by name and slot (null if there is none).</summary>
        public static ClothingItem Counterpart(string id)
        {
            var i = Find(id);
            if (i == null) return null;
            string Key(string n) => new string(n.ToLowerInvariant().Replace("female", "").Replace("woman", "").Replace("women", "").Replace("male", "").Replace("men's", "").Where(char.IsLetterOrDigit).ToArray());
            string key = Key(i.Name);
            if (key.Length < 3) return null;
            return Items.Values.FirstOrDefault(o => o.Female != i.Female && o.Slot == i.Slot && Key(o.Name) == key);
        }
    }
}
