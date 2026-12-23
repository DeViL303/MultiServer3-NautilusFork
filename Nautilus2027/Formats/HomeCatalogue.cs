#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace Nautilus2027.Formats
{
    /// <summary>One object of the PlayStation Home catalogue.</summary>
    public sealed class CatalogueEntry
    {
        public string Id, Category, Name, Version, Thumb, Maker, Author, Hdk, FirstSeen, Description;
        public long Size;
        public int Files;
        /// <summary>P = sold in the store, L = given by a scene or game as a reward; the others are left as in the database.</summary>
        public string Kind;
        /// <summary>What a bundle contains.</summary>
        public string[] Contains;

        public string Group => Category.Split('-')[0];
        public bool IsBundle => Category.IndexOf("Bundle", StringComparison.Ordinal) >= 0;
        public string Source => Kind == "P" ? "Sold in the store" : Kind == "L" ? "Reward" : "";
    }

    /// <summary>
    /// The Home object catalogue, 68,500 entries (dependencies\avatar\catalogue.tsv.gz, made from psho.me's PsHomeDatabase.csv).
    /// The first use reads the file, so make that from a background task.
    /// </summary>
    public static class HomeCatalogue
    {
        private static readonly Lazy<Dictionary<string, CatalogueEntry>> All = new Lazy<Dictionary<string, CatalogueEntry>>(Read);
        public static Dictionary<string, CatalogueEntry> Entries => All.Value;
        public static bool IsLoaded => All.IsValueCreated;
        public static CatalogueEntry Find(string id) => id != null && Entries.TryGetValue(id, out var e) ? e : null;

        private static Dictionary<string, CatalogueEntry> Read()
        {
            var d = new Dictionary<string, CatalogueEntry>(80000, StringComparer.OrdinalIgnoreCase);
            try
            {
                using (var f = File.OpenRead(Path.Combine(AvatarClothing.DataFolder, "catalogue.tsv.gz")))
                using (var z = new GZipStream(f, CompressionMode.Decompress))
                using (var r = new StreamReader(z, Encoding.UTF8))
                {
                    string line;
                    while ((line = r.ReadLine()) != null)
                    {
                        var p = line.Split('\t');
                        if (p.Length < 14) continue;
                        long.TryParse(p[5], out long size); int.TryParse(p[6], out int files);
                        d[p[0]] = new CatalogueEntry
                        {
                            Id = p[0], Category = string.Intern(p[1]), Name = p[2], Version = string.Intern(p[3]), Thumb = string.Intern(p[4]), Size = size, Files = files, Kind = string.Intern(p[7]), FirstSeen = string.Intern(p[8]),
                            Maker = string.Intern(p[9]), Author = string.Intern(p[10]), Hdk = string.Intern(p[11]), Contains = p[12].Length > 0 ? p[12].Split(',').Where(x => x.Length > 0).ToArray() : Array.Empty<string>(), Description = p[13],
                        };
                    }
                }
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is UnauthorizedAccessException) { DebugLog.Error("Catalogue", null, ex); }
            return d;
        }

        /// <summary>"Male-Torso" and the like: which body and place a wearable goes to; null for anything that can't be worn.</summary>
        public static (bool Female, string Slot)? Wearable(CatalogueEntry e)
        {
            if (e == null || e.IsBundle) return null;
            var p = e.Category.Split('-');
            if (p.Length < 2 || (p[0] != "Male" && p[0] != "Female")) return null;
            return (p[0] == "Female", p[1]);
        }

        /// <summary>
        /// Which bodies something is for. A bundle goes by the clothes in it (its category is sometimes wrong), or by its category when none of
        /// them is known. Things that aren't clothing are for both.
        /// </summary>
        public static (bool Male, bool Female) Bodies(CatalogueEntry e)
        {
            var w = Wearable(e);
            if (w != null) return (!w.Value.Female, w.Value.Female);
            bool male = false, female = false;
            if (e.IsBundle)
                foreach (string id in e.Contains)
                {
                    var item = AvatarClothing.Find(id);
                    if (item == null) continue;
                    if (item.Female) female = true; else male = true;
                    if (male && female) break;
                }
            if (male || female) return (male, female);
            if (e.Category == "Male-Bundle" || e.Category == "Bundle-Male") return (true, false);
            if (e.Category == "Female-Bundle" || e.Category == "Bundle-Female") return (false, true);
            return (true, true);
        }

        /// <summary>
        /// Everything whose name, maker or description has every word (names that match come first), or whose id contains the text.
        /// group: "Bundles" (of clothes), "Furniture", "Portable" ... or null for the whole catalogue.
        /// female: leaves out what is only for the other body; null = everything.
        /// </summary>
        public static List<CatalogueEntry> Search(string group, bool? female, string query)
        {
            string q = (query ?? "").Trim(), id = q.Replace("-", "");
            var words = q.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            bool maybeId = id.Length >= 4 && id.All(Uri.IsHexDigit);
            bool Has(string s, string w) => s.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0;
            bool In(CatalogueEntry e)
            {
                if (group == null) return true;
                if (group != "Bundles") return e.Group == group && !e.IsBundle;
                return e.IsBundle && e.Contains.Length > 0 && (e.Category == "Female-Bundle" || e.Category == "Male-Bundle" || e.Category == "Bundle-Female" || e.Category == "Bundle-Male" || e.Category == "Bundle-Clothing");
            }
            bool Fits(CatalogueEntry e)
            {
                if (female == null) return true;
                var b = Bodies(e);
                return female.Value ? b.Female : b.Male;
            }
            int Rank(CatalogueEntry e)
            {
                if (words.All(w => Has(e.Name, w))) return 0;
                if (maybeId && Has(e.Id.Replace("-", ""), id)) return 0;
                return words.All(w => Has(e.Name, w) || Has(e.Maker, w) || Has(e.Author, w) || Has(e.Category, w)) ? 1 : words.All(w => Has(e.Name, w) || Has(e.Description, w)) ? 2 : 9;
            }
            return Entries.Values.Where(In).Select(e => (E: e, R: Rank(e))).Where(x => x.R < 9 && Fits(x.E))
                .OrderBy(x => x.R).ThenBy(x => x.E.Name.Length == 0).ThenBy(x => x.E.Name, StringComparer.OrdinalIgnoreCase).ThenBy(x => x.E.Id, StringComparer.Ordinal).Select(x => x.E).ToList();
        }
    }
}
