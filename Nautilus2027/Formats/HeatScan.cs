#nullable disable
using System;
using System.Collections.Generic;
using System.Data.SQLite;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Xml.Linq;
using HomeTools.CDS;

namespace Nautilus2027.Formats
{
    /// <summary>
    /// The memory an item needs in Home, worked out from its files once it has been extracted and mapped (no game needed).
    /// The rules were checked against the PS3's own figures (EBOOT v80 [MEM] lines) for three full body suits:
    ///   host = the item's lod1 models (.mdl, each file whole, 128-byte aligned): Obsidian Pilot 434 KB, Urban Camo 196 KB,
    ///          Trumpet 899 KB (game 900 KB); a model with no lod in its name or in OBJECT.XML counts as loaded;
    ///   VRAM = every texture in the item (.dds, each file once): 3.46 MB, 3.58 MB, 4.76 MB; an item whose materials use the
    ///          game's generated skin maps ("format generated") gets 384 KB more (Trumpet: 5.13 MB in game);
    ///   main = everything else in the item (animations, XML, scripts...) plus 16 KB.
    /// A file the mapper could not name is sorted by its first bytes ("DDS " texture, "HM" model, the rest main).
    /// Portables use the same rules; they have not been checked against the game yet.
    /// </summary>
    internal static class HeatRules
    {
        public const int SkinAllowanceKB = 384;
        public const int MainAllowanceKB = 16;

        public sealed class Result
        {
            public long HostLod1, HostLod2, HostLod3, Vram, Anim, Xml, Other;
            public bool Generated;
            public int Models, Textures, Unmapped, Files;
            public int MainKB => Kb(Anim + Xml + Other) + MainAllowanceKB;
            public int HostKB => Kb(HostLod1);
            public int VramKB => Kb(Vram) + (Generated ? SkinAllowanceKB : 0);
        }

        public static int Kb(long bytes) => (int)((bytes + 1023) / 1024);
        private static long Aligned(long n) => (n + 127) & ~127L;

        // files an extracted item has that the game does not load into the avatar's or portable's memory (the archive's own
        // lists, the catalogue's thumbnails and entry, the editor's files)
        private static readonly HashSet<string> NotLoaded = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { "timestamp.txt", "files.txt", "__$manifest$__", "__$manifest$__.xml", "jobreport.txt", "large.png", "small.png", "maker.png", "catalogueentry.xml", "object.odc", "editor.oxml" };

        /// <summary>The model names OBJECT.XML gives a lod (lod1/lod2/lod3), and whether it uses generated skin maps.</summary>
        private static Dictionary<string, int> Lods(string objectXml, out bool generated)
        {
            generated = false;
            var lodOf = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(objectXml)) return lodOf;
            try
            {
                XDocument obj = XDocument.Parse(objectXml);
                foreach (XElement lods in obj.Descendants().Where(e => e.Name.LocalName == "lods"))
                    foreach (XElement l in lods.Elements())
                    {
                        Match m = Regex.Match(l.Name.LocalName, @"^lod(\d)$");
                        string name = l.Value.Trim();
                        if (m.Success && name.Length > 0) lodOf[name] = int.Parse(m.Groups[1].Value);
                    }
                generated = obj.Descendants().Any(e => e.Name.LocalName == "format" && e.Value.Trim().Equals("generated", StringComparison.OrdinalIgnoreCase));
            }
            catch (Exception) { }   // a broken OBJECT.XML: go by the names
            return lodOf;
        }

        /// <summary>RESOURCES.XML's model name -> file (lower case, '/'), to give files the lods OBJECT.XML names.</summary>
        private static Dictionary<string, string> ModelFiles(string resourcesXml)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(resourcesXml)) return map;
            try
            {
                foreach (XElement e in XDocument.Parse(resourcesXml).Descendants().Where(e => e.Name.LocalName == "model"))
                {
                    string name = (string)e.Attribute("name"), file = (string)e.Attribute("file");
                    if (!string.IsNullOrWhiteSpace(name) && !string.IsNullOrWhiteSpace(file)) map[name.Trim()] = file.Trim().Replace('\\', '/').TrimStart('/').ToLowerInvariant();
                }
            }
            catch (Exception) { }
            return map;
        }

        private static string Text(string path)
        {
            string s = File.ReadAllText(path, Encoding.UTF8);
            return s.Length > 0 && s[0] == '\uFEFF' ? s.Substring(1) : s;
        }

        /// <summary>
        /// Adds up an extracted, mapped item: every file in its OBJECTS\&lt;UUID&gt; folder (what the game loads), or every file
        /// under root when there is no such folder. The archive's own files beside it (its map, manifest, time stamp, the
        /// job report) are not the item's.
        /// </summary>
        public static Result ComputeFolder(string root)
        {
            var r = new Result();
            string own = Directory.EnumerateDirectories(root, "*", SearchOption.AllDirectories)
                .Where(d => Regex.IsMatch(Path.GetFileName(d), "^[0-9A-Fa-f]{8}-[0-9A-Fa-f]{8}-[0-9A-Fa-f]{8}-[0-9A-Fa-f]{8}$")
                         && string.Equals(Path.GetFileName(Path.GetDirectoryName(d)), "objects", StringComparison.OrdinalIgnoreCase))
                .OrderBy(d => d.Length).FirstOrDefault();
            if (own != null) root = own;
            var all = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Where(f => !NotLoaded.Contains(Path.GetFileName(f)) && !f.EndsWith(".map", StringComparison.OrdinalIgnoreCase)).ToList();
            string objectXml = all.FirstOrDefault(f => Path.GetFileName(f).Equals("object.xml", StringComparison.OrdinalIgnoreCase));
            string resourcesXml = all.FirstOrDefault(f => Path.GetFileName(f).Equals("resources.xml", StringComparison.OrdinalIgnoreCase));
            Dictionary<string, int> lodOfName = Lods(objectXml == null ? null : Text(objectXml), out r.Generated);
            var lodOfFile = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in ModelFiles(resourcesXml == null ? null : Text(resourcesXml)))
                if (lodOfName.TryGetValue(kv.Key, out int l)) lodOfFile[kv.Value] = l;
            string itemRoot = Path.GetDirectoryName(objectXml ?? resourcesXml ?? Path.Combine(root, "x"));

            foreach (string f in all)
            {
                r.Files++;
                long size = new FileInfo(f).Length;
                string name = Path.GetFileName(f), ext = Path.GetExtension(f).ToLowerInvariant();
                bool unmapped = Regex.IsMatch(Path.GetFileNameWithoutExtension(f), "^[0-9A-Fa-f]{8}$") && !name.Contains("_");
                string kind = ext == ".dds" ? "dds" : ext == ".mdl" ? "mdl" : ext == ".ani" ? "ani" : ext == ".xml" ? "xml" : null;
                if (unmapped)
                {
                    r.Unmapped++;
                    byte[] head = new byte[4];
                    using (var fs = File.OpenRead(f)) fs.Read(head, 0, 4);
                    if (head[0] == 'D' && head[1] == 'D' && head[2] == 'S' && head[3] == ' ') kind = "dds";
                    else if (head[0] == 'H' && head[1] == 'M') kind = "mdl";
                    else if (head[0] == 'A' && head[1] == 'C' && head[2] == '1' && head[3] == '1') kind = "ani";
                }
                switch (kind)
                {
                    case "dds": r.Textures++; r.Vram += Aligned(size); break;
                    case "mdl":
                        {
                            r.Models++;
                            string rel = Path.GetRelativePath(itemRoot, f).Replace('\\', '/').ToLowerInvariant();
                            int lod = lodOfFile.TryGetValue(rel, out int l) ? l : LodFromName(name);
                            if (lod == 2) r.HostLod2 += Aligned(size);
                            else if (lod == 3) r.HostLod3 += Aligned(size);
                            else r.HostLod1 += Aligned(size);   // lod1, or a model without lods (it is always loaded)
                            break;
                        }
                    case "ani": r.Anim += size; break;
                    case "xml": r.Xml += size; break;
                    default: r.Other += size; break;   // scripts, sounds and the rest: main memory
                }
            }
            return r;
        }

        private static int LodFromName(string s)
        {
            Match m = Regex.Match(s, @"_lod(\d)", RegexOptions.IgnoreCase);
            return m.Success ? int.Parse(m.Groups[1].Value) : 1;
        }
    }

    internal sealed class HeatScanOptions
    {
        public string CataloguePath;
        public string UrlPattern = "http://cdn.psho.me/Objects/{uuid}/object.bar";
        public bool Clothing = true, Portables = true, Furniture = true, Again;
        public int Parallel = 8;
        /// <summary>The CSV to carry on in (null: <see cref="HeatScanner.FindCsv"/> for the catalogue).</summary>
        public string CsvPath;
    }

    internal sealed class HeatScanProgress
    {
        public int Total, Done, Ok, NotFound, NoFiles, Failed, Skipped;
        public long Fetched;
        public string Current;
    }

    /// <summary>
    /// The heat scan of the Checker tab: every clothing item, portable and piece of furniture of a catalogue, its whole BAR
    /// downloaded from the CDN, extracted and mapped by the Archive tab, its memory worked out from the files (HeatRules),
    /// the download and files deleted, a line in the CSV (NAME.heat.csv next to the catalogue, or the one picked, so a run
    /// that stops carries on where it was), and at the end a new catalogue next to the old one with each item's MAIN_KB,
    /// HOST_KB and VRAM_KB in Metadata. Furniture's own heat (MAIN_HEAT...) is never changed: a report compares it with what
    /// was measured (NAME furniture heat.csv). The catalogue that was picked is never changed.
    /// </summary>
    internal sealed class HeatScanner
    {
        public static readonly string[] Keys = { "MAIN_KB", "HOST_KB", "VRAM_KB" };
        private static readonly string[] Columns =
            { "ObjectId", "Kind", "Status", "MainKB", "HostKB", "VramKB", "Lod2HostKB", "Lod3HostKB", "AnimKB", "XmlKB", "OtherKB", "SkinAllowanceKB", "Files", "Models", "Textures", "UnmappedFiles", "DownloadKB", "Error", "When" };
        private static readonly HashSet<string> Final = new HashSet<string> { "ok", "notfound", "nofiles" };

        public Action<string> Log = s => { };
        public Action<HeatScanProgress> Progress = p => { };

        private readonly object _csvLock = new object();
        private HttpClient _http;
        private string _work;
        private long _fetched;

        internal sealed class Target
        {
            public long Index; public string Id; public string Kind;
            /// <summary>Furniture: the catalogue's MAIN_HEAT, HOST_HEAT, VRAM_HEAT (null where it has none).</summary>
            public int?[] Heat;
            /// <summary>Furniture that already has MAIN_KB / HOST_KB / VRAM_KB (not scanned again): those values, for the report.</summary>
            public string[] HaveKB;
        }

        // the catalogue's SQL (replaceable for tests)
        internal Func<string, HeatScanOptions, List<Target>> TargetsReader = ReadTargets;
        internal Func<string, List<Target>, Dictionary<string, Dictionary<string, string>>, int> HeatWriter = WriteHeat;
        internal static Action<HeatScanner> Configure;      // tests only

        public HeatScanner() { Configure?.Invoke(this); }

        public static string CsvPathFor(string catalogue) =>
            Path.Combine(Path.GetDirectoryName(catalogue) ?? "", Path.GetFileNameWithoutExtension(catalogue) + ".heat.csv");

        // a catalogue's name without what a scan changes in it: " (1)", " (2)"... and the HCDB's SHA1
        private static string Stem(string fileName)
        {
            string n = Path.GetFileNameWithoutExtension(fileName);
            if (n.EndsWith(".heat", StringComparison.OrdinalIgnoreCase)) n = n.Substring(0, n.Length - 5);
            n = Regex.Replace(n, "[a-fA-F0-9]{40}", "");
            n = Regex.Replace(n, @"(\s\(\d+\))+$", "");
            return n.Trim().ToLowerInvariant();
        }

        /// <summary>
        /// The CSV to carry on in for a catalogue: its own NAME.heat.csv when there is one, otherwise the newest heat CSV
        /// beside it from the same catalogue before a scan renamed it ("NAME (1).hcdb" carries on in NAME.heat.csv, an HCDB
        /// whose SHA1 changed in the old one), otherwise a new NAME.heat.csv.
        /// </summary>
        public static string FindCsv(string catalogue)
        {
            string own = CsvPathFor(catalogue);
            if (File.Exists(own)) return own;
            try
            {
                string stem = Stem(catalogue);
                string found = new DirectoryInfo(Path.GetDirectoryName(Path.GetFullPath(catalogue)) ?? ".").EnumerateFiles("*.heat.csv")
                    .Where(f => Stem(f.Name) == stem).OrderByDescending(f => f.LastWriteTimeUtc).Select(f => f.FullName).FirstOrDefault();
                if (found != null) return found;
            }
            catch (Exception) { }
            return own;
        }

        /// <summary>Runs the scan; returns the new catalogue's path (null when nothing was written).</summary>
        public async Task<string> RunAsync(HeatScanOptions o, CancellationToken ct)
        {
            _work = AppTemp.NewFolder("heat");
            try
            {
                string db = Path.Combine(_work, "catalogue.sqlite");
                bool hcdb = await Task.Run(() => OpenCatalogue(o.CataloguePath, db), CancellationToken.None);
                List<Target> found = TargetsReader(db, o);
                List<Target> haveAlready = found.Where(t => t.HaveKB != null).ToList();   // furniture with values: only for the report
                List<Target> all = found.Where(t => t.HaveKB == null).ToList();
                string csv = string.IsNullOrWhiteSpace(o.CsvPath) ? FindCsv(o.CataloguePath) : o.CsvPath;
                SetAsideOldCsv(csv);
                Dictionary<string, Dictionary<string, string>> rows = ReadCsv(csv);
                var todo = all.Where(t => !(rows.TryGetValue(t.Id, out var r) && Final.Contains(r.GetValueOrDefault("Status", "")))).ToList();
                var p = new HeatScanProgress { Total = all.Count, Skipped = all.Count - todo.Count };
                Log($"{all.Count} items to check ({Describe(all)}); {p.Skipped} already in {Path.GetFileName(csv)}, {todo.Count} to go.");
                Progress(p);

                if (todo.Count > 0)
                {
                    using var writer = OpenCsv(csv, out string[] columns);
                    _http = MakeClient(o.Parallel);
                    var po = new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(o.Parallel, 1, 32), CancellationToken = ct };
                    try
                    {
                        await Parallel.ForEachAsync(todo, po, async (t, token) =>
                        {
                            Dictionary<string, string> row = await ScanOneAsync(t, o, token).ConfigureAwait(false);
                            lock (_csvLock)
                            {
                                Csv.WriteRow(writer, columns.Select(c => (object)row.GetValueOrDefault(c, "")));
                                writer.Flush();
                                rows[t.Id] = row;
                                p.Done++;
                                switch (row["Status"]) { case "ok": p.Ok++; break; case "notfound": p.NotFound++; break; case "nofiles": p.NoFiles++; break; default: p.Failed++; break; }
                                p.Fetched = Interlocked.Read(ref _fetched);
                                p.Current = t.Id;
                            }
                            if (row["Status"] == "failed") Log($"{t.Id}: {row["Error"]}");
                            Progress(p);
                        }).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) { Log("Stopped: the items done so far are kept in the CSV."); }
                    finally { _http.Dispose(); }
                }

                if (o.Furniture) await Task.Run(() => FurnitureReport(o.CataloguePath, all.Concat(haveAlready).ToList(), rows), CancellationToken.None);
                int written = await Task.Run(() => HeatWriter(db, all, rows), CancellationToken.None);
                if (written == 0) { Log("No item has values yet: no new catalogue written."); return null; }
                string output = await Task.Run(() => SaveCatalogue(db, o.CataloguePath, hcdb), CancellationToken.None);
                Log($"{written} items have their memory in the new catalogue: {output}");
                return output;
            }
            finally { AppTemp.Delete(_work); }
        }

        private static string Describe(List<Target> all)
        {
            int portables = all.Count(t => t.Kind == "portable"), furniture = all.Count(t => t.Kind.StartsWith("furniture", StringComparison.Ordinal));
            return $"{all.Count - portables - furniture} clothing, {portables} portables, {furniture} furniture";
        }

        // ---------------- furniture: the catalogue's heat against what was measured ----------------

        /// <summary>
        /// The game turns each heat unit into this much memory (FurnitureArrangement::GetMemoryBudgetFromObjectHeat, 0x14F4E0:
        /// main x 0xC000, host x 0x1C000, video x 0x4C000).
        /// </summary>
        public static readonly int[] HeatUnitKB = { 48, 112, 304 };

        private static readonly string[] ReportColumns =
            { "ObjectId", "Type", "Verdict", "MainKB", "HostKB", "VramKB", "MainHeat", "HostHeat", "VramHeat", "MainHeatKB", "HostHeatKB", "VramHeatKB",
              "MainHeatNeeded", "HostHeatNeeded", "VramHeatNeeded", "HostUnitsSpare", "VramUnitsSpare" };

        /// <summary>
        /// NAME furniture heat.csv next to the catalogue (never over an existing file): for each piece of furniture with
        /// measured values, the catalogue's heat, what that heat gives it in the game, the heat it needs (whole units, at
        /// least 1) and a verdict: "too low" (it needs more than it is given: the room can run out of memory), "too high"
        /// (it is given more than it needs: room wasted), "right", or "no heat" (the catalogue has none; the game picks one).
        /// The catalogue's heat is not changed.
        /// </summary>
        private void FurnitureReport(string catalogue, List<Target> targets, Dictionary<string, Dictionary<string, string>> rows)
        {
            var lines = new List<object[]>();
            int low = 0, high = 0, right = 0, none = 0;
            long spareHost = 0, spareVram = 0, shortHost = 0, shortVram = 0, shortMain = 0;
            foreach (Target t in targets.Where(t => t.Kind.StartsWith("furniture", StringComparison.Ordinal)))
            {
                string[] kb = t.HaveKB;
                if (kb == null)
                {
                    if (!rows.TryGetValue(t.Id, out var row) || row.GetValueOrDefault("Status") != "ok") continue;
                    kb = new[] { row.GetValueOrDefault("MainKB"), row.GetValueOrDefault("HostKB"), row.GetValueOrDefault("VramKB") };
                }
                int[] v = new int[3];
                bool okKb = true;
                for (int i = 0; i < 3; i++) okKb &= int.TryParse(kb[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out v[i]);
                if (!okKb) continue;
                int[] need = v.Select((x, i) => Math.Max(1, (x + HeatUnitKB[i] - 1) / HeatUnitKB[i])).ToArray();
                int?[] heat = t.Heat ?? new int?[3];
                string verdict;
                if (heat.Any(h => h == null)) { verdict = "no heat"; none++; }
                else if (Enumerable.Range(0, 3).Any(i => need[i] > heat[i].Value)) { verdict = "too low"; low++; }
                else if (Enumerable.Range(0, 3).Any(i => need[i] < heat[i].Value)) { verdict = "too high"; high++; }
                else { verdict = "right"; right++; }
                int? spareH = heat[1] - need[1], spareV = heat[2] - need[2];
                if (spareH > 0) spareHost += spareH.Value; else if (spareH < 0) shortHost -= spareH.Value;
                if (spareV > 0) spareVram += spareV.Value; else if (spareV < 0) shortVram -= spareV.Value;
                if (heat[0] < need[0]) shortMain += need[0] - heat[0].Value;
                string type = t.Kind.Contains(':') ? t.Kind.Substring(t.Kind.IndexOf(':') + 1) : "";
                lines.Add(new object[]
                {
                    t.Id, type, verdict, v[0], v[1], v[2], heat[0], heat[1], heat[2],
                    heat[0] * HeatUnitKB[0], heat[1] * HeatUnitKB[1], heat[2] * HeatUnitKB[2], need[0], need[1], need[2], spareH, spareV,
                });
            }
            if (lines.Count == 0) return;
            string path = Path.Combine(Path.GetDirectoryName(catalogue) ?? "", Path.GetFileNameWithoutExtension(catalogue) + " furniture heat.csv");
            if (File.Exists(path) || Directory.Exists(path)) path = ShellRun.UniqueFile(path);
            using (var w = new StreamWriter(path, false, new UTF8Encoding(false)))
            {
                Csv.WriteRow(w, ReportColumns);
                foreach (var l in lines.OrderBy(l => (string)l[2] == "too low" ? 0 : (string)l[2] == "no heat" ? 1 : (string)l[2] == "too high" ? 2 : 3))
                    Csv.WriteRow(w, l.Select(x => x ?? (object)""));
            }
            Log($"Furniture: {lines.Count} checked against their heat: {low} too low (the room can run out of memory), {high} too high, {right} right, {none} without heat. " +
                $"Units given and not needed: {spareHost} host, {spareVram} video; units missing: {shortMain} main, {shortHost} host, {shortVram} video. Report: {path}");
        }

        // ---------------- catalogue ----------------

        /// <summary>The catalogue as SQLite at db; true when it came from an HCDB.</summary>
        private bool OpenCatalogue(string path, string db)
        {
            byte[] data = File.ReadAllBytes(path);
            if (IsSqlite(data)) { File.WriteAllBytes(db, data); return false; }
            Log("Decrypting the HCDB...");
            byte[] plain = null;
            string sha1 = Regex.Match(Path.GetFileName(path), "[a-fA-F0-9]{40}").Value;
            if (sha1.Length == 40)
            {
                byte[] d = CDSProcess.CDSEncrypt_Decrypt(data, sha1.Substring(0, 16), (int)CdnMode.RETAIL);
                plain = d == null ? null : MainWindow.HCDBUnpack(d, s => { });
            }
            if (plain == null || !IsSqlite(plain))
            {
                byte[] d = new BruteforceProcess(data).StartBruteForce((int)CdnMode.RETAIL, 1);
                plain = d == null ? null : MainWindow.HCDBUnpack(d, s => Log(s));
            }
            if (plain == null || !IsSqlite(plain)) throw new InvalidDataException("This file could not be read as a catalogue (an HCDB, or its SQL/SQLite).");
            File.WriteAllBytes(db, plain);
            return true;
        }

        private static bool IsSqlite(byte[] d) => d != null && d.Length > 16 && Encoding.ASCII.GetString(d, 0, 15) == "SQLite format 3";

        private static SQLiteConnection Open(string db)
        {
            var c = new SQLiteConnection($"Data Source={db};Version=3;");
            c.Open();
            return c;
        }

        private static List<Target> ReadTargets(string db, HeatScanOptions o)
        {
            var list = new List<Target>();
            using var c = Open(db);
            using var cmd = new SQLiteCommand(@"SELECT o.ObjectIndex, o.ObjectId,
                MAX(CASE WHEN m.KeyName='CLOTHING' THEN m.Value END),
                MAX(CASE WHEN m.KeyName='PORTABLE' THEN 1 ELSE 0 END),
                MAX(CASE WHEN m.KeyName='FURNITURE' THEN 1 ELSE 0 END),
                MAX(CASE WHEN m.KeyName IN ('MAIN_KB','HOST_KB','VRAM_KB') THEN 1 ELSE 0 END),
                MAX(CASE WHEN m.KeyName='FURNITURE' THEN m.Value END),
                MAX(CASE WHEN m.KeyName='MAIN_HEAT' THEN m.Value END), MAX(CASE WHEN m.KeyName='HOST_HEAT' THEN m.Value END), MAX(CASE WHEN m.KeyName='VRAM_HEAT' THEN m.Value END),
                MAX(CASE WHEN m.KeyName='MAIN_KB' THEN m.Value END), MAX(CASE WHEN m.KeyName='HOST_KB' THEN m.Value END), MAX(CASE WHEN m.KeyName='VRAM_KB' THEN m.Value END)
                FROM Objects o JOIN Metadata m ON m.ObjectIndex = o.ObjectIndex GROUP BY o.ObjectIndex", c);
            using var r = cmd.ExecuteReader();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            while (r.Read())
            {
                string id = r.IsDBNull(1) ? null : r.GetString(1).Trim();
                if (string.IsNullOrEmpty(id) || !Regex.IsMatch(id, "^[0-9A-Fa-f]{8}-[0-9A-Fa-f]{8}-[0-9A-Fa-f]{8}-[0-9A-Fa-f]{8}$")) continue;
                string clothing = r.IsDBNull(2) ? null : Convert.ToString(r.GetValue(2), CultureInfo.InvariantCulture);
                bool portable = Convert.ToInt64(r.GetValue(3)) != 0, furniture = Convert.ToInt64(r.GetValue(4)) != 0, has = Convert.ToInt64(r.GetValue(5)) != 0;
                string Text(int i) => r.IsDBNull(i) ? null : Convert.ToString(r.GetValue(i), CultureInfo.InvariantCulture)?.Trim();
                int? Int(int i) => int.TryParse(Text(i), NumberStyles.Integer, CultureInfo.InvariantCulture, out int x) ? x : (int?)null;
                string kind = clothing != null ? (o.Clothing ? "clothing:" + clothing : null)
                            : portable ? (o.Portables ? "portable" : null)
                            : furniture ? (o.Furniture ? "furniture:" + (Text(6) ?? "") : null) : null;
                if (kind == null || !seen.Add(id)) continue;
                var t = new Target { Index = Convert.ToInt64(r.GetValue(0)), Id = id.ToUpperInvariant(), Kind = kind };
                if (furniture) t.Heat = new[] { Int(7), Int(8), Int(9) };   // its heat is only read, never changed
                if (has && !o.Again)
                {
                    if (!furniture) continue;
                    t.HaveKB = new[] { Text(10), Text(11), Text(12) };    // not scanned again; still in the furniture report
                }
                list.Add(t);
            }
            return list;
        }

        /// <summary>Puts each finished item's values in Metadata (the three keys replaced); returns how many.</summary>
        private static int WriteHeat(string db, List<Target> all, Dictionary<string, Dictionary<string, string>> rows)
        {
            int n = 0;
            using var c = Open(db);
            using var tx = c.BeginTransaction();
            using var del = new SQLiteCommand("DELETE FROM Metadata WHERE ObjectIndex=@i AND KeyName IN ('MAIN_KB','HOST_KB','VRAM_KB')", c, tx);
            using var ins = new SQLiteCommand("INSERT OR REPLACE INTO Metadata (ObjectIndex, KeyName, Value) VALUES (@i, @k, @v)", c, tx);
            del.Parameters.Add("@i", System.Data.DbType.Int64);
            ins.Parameters.Add("@i", System.Data.DbType.Int64);
            ins.Parameters.Add("@k", System.Data.DbType.String);
            ins.Parameters.Add("@v", System.Data.DbType.String);
            foreach (Target t in all)
            {
                if (!rows.TryGetValue(t.Id, out var row) || row.GetValueOrDefault("Status") != "ok") continue;
                del.Parameters["@i"].Value = t.Index; del.ExecuteNonQuery();
                string[] values = { row["MainKB"], row["HostKB"], row["VramKB"] };
                for (int k = 0; k < Keys.Length; k++)
                {
                    ins.Parameters["@i"].Value = t.Index; ins.Parameters["@k"].Value = Keys[k]; ins.Parameters["@v"].Value = values[k];
                    ins.ExecuteNonQuery();
                }
                n++;
            }
            tx.Commit();
            return n;
        }

        /// <summary>The new catalogue next to the old one: NAME (1).hcdb (an SHA1 in the name is replaced by the new one) or NAME (1).sql.</summary>
        private string SaveCatalogue(string db, string original, bool hcdb)
        {
            SQLiteConnection.ClearAllPools();
            byte[] plain = File.ReadAllBytes(db);
            string dir = Path.GetDirectoryName(original) ?? "", name = Path.GetFileName(original);
            if (!hcdb) return WriteNew(Path.Combine(dir, name), plain);

            if (!CompressionLibrary.Edge.LzmaSegs.TryCompress(plain, out byte[] segs, out string error)) throw new IOException("Packing the catalogue failed: " + error);
            string sha1;
            using (var s = SHA1.Create()) sha1 = BitConverter.ToString(s.ComputeHash(segs)).Replace("-", "");
            byte[] enc = CDSProcess.CDSEncrypt_Decrypt(segs, sha1.Substring(0, 16), (int)CdnMode.RETAIL);
            if (enc == null) throw new IOException("Encrypting the catalogue failed.");
            // read it back the way it is read, before it is written
            byte[] back = CDSProcess.CDSEncrypt_Decrypt(enc, sha1.Substring(0, 16), (int)CdnMode.RETAIL);
            byte[] check = back == null ? null : MainWindow.HCDBUnpack(back, s => { });
            if (check == null || !check.AsSpan().SequenceEqual(plain)) throw new IOException("The new HCDB did not read back the same: not written.");
            string newName = Regex.IsMatch(name, "[a-fA-F0-9]{40}") ? Regex.Replace(name, "[a-fA-F0-9]{40}", sha1) : name;
            return WriteNew(Path.Combine(dir, newName), enc);
        }

        private static string WriteNew(string path, byte[] data)
        {
            string target = File.Exists(path) || Directory.Exists(path) ? ShellRun.UniqueFile(path) : path;
            File.WriteAllBytes(target, data);
            return target;
        }

        // ---------------- CSV ----------------

        private static Dictionary<string, Dictionary<string, string>> ReadCsv(string csv)
        {
            var map = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
            if (!File.Exists(csv)) return map;
            foreach (var row in Csv.Read(csv))
                if (row.TryGetValue("ObjectId", out string id) && !string.IsNullOrWhiteSpace(id)) map[id.Trim().ToUpperInvariant()] = row;   // later lines win
            return map;
        }

        /// <summary>
        /// A CSV from the first heat-scan test build (read only the archive's table and XML files, no DownloadKB column) is moved aside
        /// as NAME.heat (old).csv, so every item is checked again from its full download. Nothing is deleted.
        /// </summary>
        private void SetAsideOldCsv(string csv)
        {
            if (!File.Exists(csv) || new FileInfo(csv).Length == 0) return;
            string first = File.ReadLines(csv).FirstOrDefault() ?? "";
            if (!first.StartsWith("ObjectId,", StringComparison.Ordinal) || first.Split(',').Contains("DownloadKB")) return;
            string old = Path.Combine(Path.GetDirectoryName(csv) ?? "", Path.GetFileNameWithoutExtension(csv) + " (old).csv");
            if (File.Exists(old) || Directory.Exists(old)) old = ShellRun.UniqueFile(old);
            File.Move(csv, old);
            Log($"{Path.GetFileName(csv)} came from the earlier scan (archive table only): moved aside as {Path.GetFileName(old)}; every item is checked again.");
        }

        /// <summary>Appends to the CSV (header first when it is new); the columns are the file's own when it has a header already.</summary>
        private static StreamWriter OpenCsv(string csv, out string[] columns)
        {
            columns = Columns;
            bool fresh = !File.Exists(csv) || new FileInfo(csv).Length == 0;
            if (!fresh)
            {
                string first = File.ReadLines(csv).FirstOrDefault() ?? "";
                if (first.StartsWith("ObjectId,", StringComparison.Ordinal)) columns = first.Split(',');   // an older file: its own order
            }
            var w = new StreamWriter(new FileStream(csv, FileMode.Append, FileAccess.Write, FileShare.Read), new UTF8Encoding(false));
            if (fresh) Csv.WriteRow(w, Columns);
            w.Flush();
            return w;
        }

        // ---------------- one item ----------------

        private static HttpClient MakeClient(int parallel)
        {
            var h = new SocketsHttpHandler { MaxConnectionsPerServer = Math.Clamp(parallel, 1, 32), AutomaticDecompression = DecompressionMethods.None, PooledConnectionLifetime = TimeSpan.FromMinutes(5) };
            var c = new HttpClient(h) { Timeout = TimeSpan.FromMinutes(5) };
            c.DefaultRequestHeaders.UserAgent.ParseAdd("Nautilus-Toolset/1.41 (heat scan)");
            return c;
        }

        private static string N(long v) => v.ToString(CultureInfo.InvariantCulture);

        /// <summary>
        /// One item: its whole object.bar downloaded (several at once), extracted and mapped by the Archive tab exactly as if it
        /// had been dragged in (one at a time), every file added up (HeatRules.ComputeFolder), then the download and the
        /// extracted files deleted.
        /// </summary>
        private async Task<Dictionary<string, string>> ScanOneAsync(Target t, HeatScanOptions o, CancellationToken ct)
        {
            var row = new Dictionary<string, string> { ["ObjectId"] = t.Id, ["Kind"] = t.Kind, ["When"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) };
            // upper case: the unpacker upper-cases the paths it writes (a case-sensitive drive would split them)
            string dir = Path.Combine(AppTemp.Root, ("HEAT_" + Guid.NewGuid().ToString("N").Substring(0, 8)).ToUpperInvariant());
            try
            {
                Directory.CreateDirectory(dir);
                string url = o.UrlPattern.Replace("{uuid}", t.Id).Replace("UUID_HERE", t.Id);
                string bar = Path.Combine(dir, t.Id.ToUpperInvariant() + ".BAR");   // the UUID in the name lets the mapper find the item's paths
                long got = await DownloadAsync(url, bar, ct).ConfigureAwait(false);
                if (got < 0) { row["Status"] = "notfound"; return row; }
                row["DownloadKB"] = N(HeatRules.Kb(got));

                string outDir = Path.Combine(dir, "OUT");
                Directory.CreateDirectory(outDir);
                await ExtractAndMap(bar, outDir).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();

                HeatRules.Result r = HeatRules.ComputeFolder(outDir);
                if (r.Files == 0) { row["Status"] = "failed"; row["Error"] = "nothing could be extracted from the archive"; return row; }
                row["Status"] = "ok";
                row["MainKB"] = N(r.MainKB);
                row["HostKB"] = N(r.HostKB);
                row["VramKB"] = N(r.VramKB);
                row["Lod2HostKB"] = N(HeatRules.Kb(r.HostLod2));
                row["Lod3HostKB"] = N(HeatRules.Kb(r.HostLod3));
                row["AnimKB"] = N(HeatRules.Kb(r.Anim));
                row["XmlKB"] = N(HeatRules.Kb(r.Xml));
                row["OtherKB"] = N(HeatRules.Kb(r.Other));
                row["SkinAllowanceKB"] = N(r.Generated ? HeatRules.SkinAllowanceKB : 0);
                row["Files"] = N(r.Files);
                row["Models"] = N(r.Models);
                row["Textures"] = N(r.Textures);
                row["UnmappedFiles"] = N(r.Unmapped);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                row["Status"] = "failed";
                row["Error"] = ex.GetType().Name + ": " + ex.Message.Replace('\r', ' ').Replace('\n', ' ');
            }
            finally { AppTemp.Delete(dir); }
            return row;
        }


        /// <summary>The whole file at url into path; its size, or -1 when the server has no such file. Three tries.</summary>
        private async Task<long> DownloadAsync(string url, string path, CancellationToken ct)
        {
            for (int attempt = 0; ; attempt++)
            {
                long counted = 0;
                try
                {
                    using var resp = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                    if (resp.StatusCode == HttpStatusCode.NotFound || resp.StatusCode == HttpStatusCode.Gone) return -1;
                    if ((int)resp.StatusCode == 429 || (int)resp.StatusCode >= 500) throw new HttpRequestException("HTTP " + (int)resp.StatusCode);
                    resp.EnsureSuccessStatusCode();
                    long? expected = resp.Content.Headers.ContentLength;
                    using (var src = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
                    using (var dst = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true))
                    {
                        byte[] buf = new byte[81920];
                        int n;
                        while ((n = await src.ReadAsync(buf, 0, buf.Length, ct).ConfigureAwait(false)) > 0)
                        {
                            await dst.WriteAsync(buf, 0, n, ct).ConfigureAwait(false);
                            counted += n;
                            Interlocked.Add(ref _fetched, n);
                        }
                    }
                    if (expected.HasValue && expected.Value != counted) throw new IOException($"the download stopped early ({counted} of {expected.Value} bytes)");
                    if (counted == 0) throw new InvalidDataException("the server sent an empty file");
                    return counted;
                }
                catch (Exception ex) when (attempt < 2 && !ct.IsCancellationRequested && !(ex is InvalidDataException))
                {
                    Interlocked.Add(ref _fetched, -counted);
                    await Task.Delay(attempt == 0 ? 1000 : 4000, ct).ConfigureAwait(false);
                }
            }
        }

        // the Archive tab's work (one archive at a time, shared with the tools' drops), replaceable for tests
        internal Func<string, string, Task> ExtractAndMap = ArchiveToolTab.ExtractAndMapAsync;
    }
}
