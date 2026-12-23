#nullable disable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using HomeTools.BARFramework;
using HomeTools.UnBAR;
using Nautilus2027.Formats.Home;

namespace Nautilus2027.Formats
{
    /// <summary>
    /// Gets objects from the PSHome Cache Depot on Hugging Face, the place psho.me's file browser uses: downloads OBJECT_Txxx.SDAT,
    /// decrypts and unpacks it with Nautilus' own archive code and gives the files their names back (from RESOURCES.XML and the
    /// models). Everything is kept in the temp folder, so an item is only downloaded once.
    /// </summary>
    internal static class HomeItems
    {
        internal static string Repo = "https://huggingface.co/datasets/pebxcvi/PSHomeCacheDepot/resolve/main/";
        internal static string Tree = "https://huggingface.co/api/datasets/pebxcvi/PSHomeCacheDepot/tree/main/";
        private static readonly string[] Places = { "OBJECTS/scee-home.playstation.net/c.home/prod2/live2/Objects/", "OBJECTS/scee-home.playstation.net/c.home/prod/live/Objects/" };
        private const long Largest = 300L * 1024 * 1024;

        /// <summary>Whether anything may be downloaded (the tab's Online switch).</summary>
        public static bool Online;

        public static string CacheRoot => Path.Combine(Path.GetTempPath(), "Nautilus", "objects");

        /// <summary>An item arrived, or couldn't be got (then Problem says why). Raised on a background thread.</summary>
        public static event Action<string> Changed;

        private static readonly ConcurrentDictionary<string, string> Problems = new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private static readonly ConcurrentDictionary<string, Lazy<Task<string>>> Jobs = new ConcurrentDictionary<string, Lazy<Task<string>>>(StringComparer.OrdinalIgnoreCase);
        private static readonly SemaphoreSlim Slots = new SemaphoreSlim(4), Unpacking = new SemaphoreSlim(2);

        internal static readonly HttpClient Http = MakeHttp();
        private static HttpClient MakeHttp()
        {
            var h = new HttpClient(new SocketsHttpHandler { AutomaticDecompression = DecompressionMethods.All, PooledConnectionLifetime = TimeSpan.FromMinutes(10), ConnectTimeout = TimeSpan.FromSeconds(15), MaxConnectionsPerServer = 8 }) { Timeout = TimeSpan.FromMinutes(5) };
            h.DefaultRequestHeaders.UserAgent.ParseAdd("Nautilus-Toolset/1.35");
            return h;
        }

        public static string Problem(string id) => id != null && Problems.TryGetValue(id, out var p) ? p : null;
        public static int Busy => Jobs.Count(j => j.Value.IsValueCreated && !j.Value.Value.IsCompleted);

        private static bool IsId(string id) => id != null && Regex.IsMatch(id, "^([0-9A-Fa-f]{8}-){3}[0-9A-Fa-f]{8}$");
        private static string VersionOf(string id) { string v = HomeCatalogue.Find(id)?.Version; return v != null && Regex.IsMatch(v, "^T\\d{3}$") ? v : "T000"; }

        /// <summary>The unpacked item, if it is here already.</summary>
        public static string Folder(string id)
        {
            if (!IsId(id)) return null;
            string f = Path.Combine(CacheRoot, id.ToUpperInvariant() + "_" + VersionOf(id));
            return Directory.Exists(f) ? f : null;
        }

        /// <summary>Asks for an item. True: it is on its way and Changed will tell. False: it can't be had now.</summary>
        public static bool Want(string id)
        {
            if (!Online || !IsId(id) || Problems.ContainsKey(id) || HomeCatalogue.Find(id) == null) return false;
            _ = Get(id);
            return true;
        }

        /// <summary>Gives items that failed another chance.</summary>
        public static void Retry() { Problems.Clear(); foreach (var j in Jobs.ToArray()) if (j.Value.IsValueCreated && j.Value.Value.IsCompleted) Jobs.TryRemove(j.Key, out _); }

        /// <summary>The unpacked item's folder, downloading it when needed. Throws when it can't be had.</summary>
        public static Task<string> Get(string id) => Jobs.GetOrAdd(id.ToUpperInvariant(), k => new Lazy<Task<string>>(() => Task.Run(() => Fetch(k)))).Value;

        private static async Task<string> Fetch(string id)
        {
            string done = Folder(id);
            if (done != null) { Jobs.TryRemove(id, out _); return done; }
            try
            {
                string sdat = await Sdat(id).ConfigureAwait(false);
                if (Unpacking.CurrentCount == 0) ItemSteps.Say(id, "waiting to be unpacked");
                await Unpacking.WaitAsync().ConfigureAwait(false);
                try
                {
                    string target = Path.Combine(CacheRoot, id + "_" + VersionOf(id)), work = target + "." + Guid.NewGuid().ToString("N").Substring(0, 8);
                    try
                    {
                        await Unpack(sdat, work, id).ConfigureAwait(false);
                        if (!Directory.Exists(target)) Directory.Move(work, target);
                    }
                    finally { Remove(work); }
                    Jobs.TryRemove(id, out _);
                    ItemSteps.Say(id, "unpacked to " + target, ItemStep.Is.Unpacked);
                    return target;
                }
                finally { Unpacking.Release(); }
            }
            catch (Exception ex)
            {
                string why = ex is HttpRequestException h && h.StatusCode == HttpStatusCode.NotFound ? "it isn't in the depot" : ex is TaskCanceledException ? "the download took too long" : ex.Message;
                Problems[id] = why;
                DebugLog.Error("Avatar items", id, ex);
                ItemSteps.Say(id, why, ItemStep.Is.Failed);
                throw new InvalidOperationException(why, ex);
            }
            finally { try { Changed?.Invoke(id); } catch (Exception ex) { DebugLog.Error("Avatar items", id, ex); } }
        }

        /// <summary>The item's SDAT in the temp folder, downloaded when it isn't there yet.</summary>
        public static async Task<string> Sdat(string id)
        {
            if (!IsId(id)) throw new ArgumentException("not an item's UUID");
            id = id.ToUpperInvariant();
            string v = VersionOf(id), file = Path.Combine(CacheRoot, "sdat", id + "_" + v + ".sdat");
            if (File.Exists(file)) { ItemSteps.Say(id, "the SDAT was downloaded before"); return file; }
            if (!Online) throw new InvalidOperationException("downloading is switched off");
            if (Slots.CurrentCount == 0) ItemSteps.Say(id, "waiting for the other downloads");
            await Slots.WaitAsync().ConfigureAwait(false);
            try
            {
                if (File.Exists(file)) return file;
                string name = v == "T000" ? "object.sdat" : "object_" + v + ".sdat";
                foreach (string place in Places)
                {
                    ItemSteps.Say(id, $"looking for {name} in the depot ({place.Split('/')[4]})");
                    if (await Download(Repo + place + id + "/" + name, file, id).ConfigureAwait(false)) return file;
                }
                ItemSteps.Say(id, name + " isn't there, looking for other versions");
                // the catalogue's version isn't there: see which ones are
                foreach (string place in Places)
                {
                    string other = await Newest(place + id).ConfigureAwait(false);
                    if (other != null && await Download(Repo + other, file, id).ConfigureAwait(false)) return file;
                }
                throw new HttpRequestException("not found", null, HttpStatusCode.NotFound);
            }
            finally { Slots.Release(); }
        }

        /// <summary>False when the server has no such file; other failures are tried once more, then thrown. item: whose steps to report.</summary>
        internal static async Task<bool> Download(string url, string file, string item = null)
        {
            for (int go = 0; ; go++)
            {
                string part = file + "." + Guid.NewGuid().ToString("N").Substring(0, 8);
                try
                {
                    using (var r = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false))
                    {
                        if (r.StatusCode == HttpStatusCode.NotFound) return false;
                        r.EnsureSuccessStatusCode();
                        if (r.Content.Headers.ContentLength > Largest) throw new InvalidDataException("the file is too big");
                        Directory.CreateDirectory(Path.GetDirectoryName(file));
                        string name = url.Substring(url.LastIndexOf('/') + 1);
                        long all = r.Content.Headers.ContentLength ?? 0, told = -1000;
                        var clock = System.Diagnostics.Stopwatch.StartNew();
                        using (var from = await r.Content.ReadAsStreamAsync().ConfigureAwait(false))
                        using (var to = File.Create(part))
                        {
                            var b = new byte[81920]; long n = 0; int k;
                            while ((k = await from.ReadAsync(b, 0, b.Length).ConfigureAwait(false)) > 0)
                            {
                                if ((n += k) > Largest) throw new InvalidDataException("the file is too big");
                                await to.WriteAsync(b, 0, k).ConfigureAwait(false);
                                if (item == null || clock.ElapsedMilliseconds - told < 100) continue;
                                told = clock.ElapsedMilliseconds;
                                string speed = told > 300 ? $", {ItemSteps.Size(n * 1000 / told)}/s" : "";
                                ItemSteps.Say(item, all > 0 ? $"downloading {name}, {ItemSteps.Size(n)} of {ItemSteps.Size(all)} ({100 * n / all}%){speed}" : $"downloading {name}, {ItemSteps.Size(n)}{speed}", part: all > 0 ? (double)n / all : 0);
                            }
                            if (n == 0) throw new InvalidDataException("the file is empty");
                            if (item != null) ItemSteps.Say(item, $"downloaded {name}, {ItemSteps.Size(n)} in {clock.Elapsed.TotalSeconds:0.0} s");
                        }
                    }
                    File.Move(part, file, true);
                    return true;
                }
                catch (Exception ex) when (go == 0 && (ex is HttpRequestException || ex is IOException)) { if (item != null) ItemSteps.Say(item, "the connection failed, trying once more"); await Task.Delay(1200).ConfigureAwait(false); }
                finally { try { if (File.Exists(part)) File.Delete(part); } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { } }
            }
        }

        private static async Task<string> Newest(string folder)
        {
            using (var r = await Http.GetAsync(Tree + folder).ConfigureAwait(false))
            {
                if (!r.IsSuccessStatusCode) return null;
                using (var j = JsonDocument.Parse(await r.Content.ReadAsStringAsync().ConfigureAwait(false)))
                    return j.RootElement.ValueKind != JsonValueKind.Array ? null : j.RootElement.EnumerateArray().Select(e => e.TryGetProperty("path", out var p) ? p.GetString() : null)
                        .Where(p => p != null && p.EndsWith(".sdat", StringComparison.OrdinalIgnoreCase)).OrderByDescending(p => p, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
            }
        }

        // ------------------------------------------------------------------ unpacking

        private static int Hash(string path) => new AfsHash(path.Replace('\\', '/').ToLowerInvariant()).Value;

        /// <summary>Decrypts and unpacks an SDAT into a folder, with the files' real names where they can be worked out.</summary>
        public static async Task Unpack(string sdat, string folder, string id)
        {
            string raw = Path.Combine(folder, "_RAW");
            Directory.CreateDirectory(raw);
            ItemSteps.Say(id, $"decrypting and unpacking the SDAT ({ItemSteps.Size(new FileInfo(sdat).Length)})");
            await RunUnBAR.Run(null, sdat, raw, true, 0).ConfigureAwait(false);
            string from = Path.Combine(raw, Path.GetFileNameWithoutExtension(sdat));
            if (!Directory.Exists(from)) throw new InvalidDataException("the SDAT couldn't be decrypted");

            // unpacked files are called by the hash of their path: 0123ABCD.DDS
            var byHash = new Dictionary<int, string>();
            foreach (string f in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
            {
                string stem = Path.GetFileNameWithoutExtension(f);
                if (Regex.IsMatch(stem, "^[0-9A-Fa-f]{8}$")) byHash[unchecked((int)System.Convert.ToUInt32(stem, 16))] = f;
                else if (!f.EndsWith(".map", StringComparison.OrdinalIgnoreCase) && Path.GetFileName(f) != "timestamp.txt") Put(f, Path.GetRelativePath(from, f));
            }

            ItemSteps.Say(id, $"unpacked {byHash.Count} files, looking for OBJECT.XML and RESOURCES.XML");

            void Put(string file, string path)
            {
                path = path.Replace('\\', '/').TrimStart('/');
                if (path.Length == 0 || path.Split('/').Any(x => x == ".." || x == "." || x.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)) path = Path.GetFileName(file);
                string to = Path.GetFullPath(Path.Combine(folder, path.Replace('/', Path.DirectorySeparatorChar)));
                if (!to.StartsWith(Path.GetFullPath(folder) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return;
                Directory.CreateDirectory(Path.GetDirectoryName(to));
                File.Move(file, to, true);
            }
            string Prefix(string p) => "objects/" + id.ToLowerInvariant() + "/" + p;
            bool Name(string path)
            {
                path = Regex.Replace(path.Trim().Replace('\\', '/'), "^(file:///)?resource_root/(build/)?", "", RegexOptions.IgnoreCase).TrimStart('/');
                foreach (string p in new[] { path, Prefix(path), "build/" + path })
                {
                    if (!byHash.TryGetValue(Hash(p), out string f)) continue;
                    byHash.Remove(Hash(p));
                    // drop the "objects/<id>/" so that every item looks the same
                    Put(f, Regex.Replace(path, "^objects/([0-9a-f]{8}-){3}[0-9a-f]{8}/", "", RegexOptions.IgnoreCase));
                    return true;
                }
                return false;
            }
            foreach (string x in new[] { "object.xml", "resources.xml", "localisation.xml", "catalogueentry.xml", "main.lua", "editor.oxml" }) Name(x);
            // names in the XML files, then in the models
            string Text(string f) { try { return SafeXml.ReadText(File.ReadAllBytes(f)); } catch (IOException) { return ""; } }
            foreach (string f in byHash.Values.ToList())
            {
                // an XML whose own name didn't fit (an unusual id): tell it by what is in it
                if (new FileInfo(f).Length > 4 * 1024 * 1024) continue;
                string head = Text(f);
                string name = head.Contains("<objectdef") ? "object.xml" : head.Contains("<resources") ? "resources.xml" : null;
                if (name == null || File.Exists(Path.Combine(folder, name))) continue;
                byHash.Remove(byHash.First(k => k.Value == f).Key);
                Put(f, name);
            }
            ItemSteps.Say(id, "naming the files from the XMLs");
            foreach (string f in Directory.EnumerateFiles(folder, "*.xml")) foreach (Match m in Regex.Matches(Text(f), "file\\s*=\\s*\"([^\"]+)\"", RegexOptions.IgnoreCase)) Name(m.Groups[1].Value);
            if (byHash.Count > 0) ItemSteps.Say(id, $"naming the last {byHash.Count} files from the models");
            foreach (string f in Directory.EnumerateFiles(folder, "*.*", SearchOption.AllDirectories).Where(f => f.EndsWith(".mdl", StringComparison.OrdinalIgnoreCase)).ToList())
            {
                try { foreach (var t in HmCore.ReadMdl(File.ReadAllBytes(f)).Materials.SelectMany(m => m.Textures)) Name(t.Filename); }
                catch (Exception ex) when (ex is InvalidDataException || ex is ArgumentException || ex is IndexOutOfRangeException || ex is NotSupportedException) { }
            }
            foreach (string f in byHash.Values.ToList()) Put(f, "_unnamed/" + Path.GetFileName(f));
            Remove(raw);
            if (!Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Any()) throw new InvalidDataException("there is nothing in the SDAT");
        }

        /// <summary>Removes one of this class' own folders inside the cache.</summary>
        private static void Remove(string folder)
        {
            try
            {
                string full = Path.GetFullPath(folder), cache = Path.GetFullPath(CacheRoot) + Path.DirectorySeparatorChar;
                if (full.StartsWith(cache, StringComparison.OrdinalIgnoreCase) && full.Length > cache.Length && Directory.Exists(full)) Directory.Delete(full, true);
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { }
        }

        /// <summary>Size of everything kept (items and pictures), and removing it.</summary>
        public static long CacheSize()
        {
            string all = Path.GetDirectoryName(CacheRoot);
            try { return Directory.Exists(all) ? new DirectoryInfo(all).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length) : 0; }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { return 0; }
        }

        public static void ClearCache()
        {
            foreach (string d in new[] { CacheRoot, ItemPictures.CacheRoot })
                if (Directory.Exists(d)) try { Directory.Delete(d, true); } catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException) { DebugLog.Error("Avatar items", d, ex); }
            Retry();
        }
    }

    /// <summary>
    /// Item pictures from psho.me: OBJECTS/&lt;UUID&gt;/ITEM.PNG (cut out, 640 x 352), else ICON.PNG, else the store pictures. Kept in the temp folder.
    /// </summary>
    internal static class ItemPictures
    {
        internal static string Site = "https://psho.me/OBJECTS/";
        private static readonly string[] Names = { "ITEM.PNG", "ICON.PNG", "LARGEO.PNG", "LARGE.PNG", "SMALLO.PNG", "SMALL.PNG", "LARGEU.PNG", "SMALLU.PNG" };
        public static string CacheRoot => Path.Combine(Path.GetTempPath(), "Nautilus", "pictures");

        private static readonly SemaphoreSlim Slots = new SemaphoreSlim(6);
        private static readonly ConcurrentDictionary<string, Lazy<Task<string>>> Jobs = new ConcurrentDictionary<string, Lazy<Task<string>>>(StringComparer.OrdinalIgnoreCase);
        private static readonly ConcurrentDictionary<string, bool> None = new ConcurrentDictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        private static DateTime _quietUntil;

        private static string FileOf(string id) => Path.Combine(CacheRoot, id.Substring(0, 2), id.ToUpperInvariant() + ".png");
        private static bool IsId(string id) => id != null && Regex.IsMatch(id, "^([0-9A-Fa-f]{8}-){3}[0-9A-Fa-f]{8}$");

        /// <summary>The picture's file, or null when there is none. stillWanted is asked just before downloading, so tiles scrolled past cost nothing.</summary>
        public static Task<string> Get(string id, Func<bool> stillWanted = null)
        {
            if (!IsId(id) || None.ContainsKey(id)) return Task.FromResult<string>(null);
            if (File.Exists(FileOf(id))) return Task.FromResult(FileOf(id));
            if (!HomeItems.Online || DateTime.UtcNow < _quietUntil) return Task.FromResult<string>(null);
            var job = Jobs.GetOrAdd(id, k => new Lazy<Task<string>>(() => Task.Run(() => Fetch(k, stillWanted))));
            return job.Value;
        }

        private static async Task<string> Fetch(string id, Func<bool> stillWanted)
        {
            await Slots.WaitAsync().ConfigureAwait(false);
            try
            {
                if (stillWanted != null && !stillWanted()) return null;
                foreach (string n in Names)
                    if (await HomeItems.Download(Site + id.ToUpperInvariant() + "/" + n, FileOf(id)).ConfigureAwait(false)) return FileOf(id);
                None[id] = true;
                return null;
            }
            catch (Exception ex)
            {
                if (DateTime.UtcNow >= _quietUntil) DebugLog.Error("Avatar items", "picture of " + id, ex);
                _quietUntil = DateTime.UtcNow.AddSeconds(20);      // no connection: don't try for every tile
                return null;
            }
            finally { Slots.Release(); Jobs.TryRemove(id, out _); }
        }
    }
}
