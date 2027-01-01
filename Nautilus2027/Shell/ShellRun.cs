#nullable disable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace Nautilus2027
{
    /// <summary>
    /// Helpers for the jobs started from Explorer's "Nautilus Tools" right-click menu (see ShellMenu.cs / ShellJobs.cs).
    ///
    /// Everything a right-click job makes goes next to the file (or folder) it was started on, never to the Output folders:
    ///  - as soon as the job is asked for, an empty placeholder (0-byte file, or empty folder) with the expected output name is
    ///    put next to the input, so something appears straight away (<see cref="CreatePlaceholders"/>);
    ///  - every tool writes into a staging folder in Nautilus's own Temp folder (<see cref="AppTemp"/>, never beside the
    ///    input: v1.38) (<see cref="Staged"/>): the converters are given it as their output folder (<see cref="OutputFor"/>),
    ///    the older tools have their tab's Output folders pointed at it;
    ///  - what was made is then moved next to the input, replacing its placeholder; placeholders nothing was made for are
    ///    deleted (<see cref="RemovePlaceholders"/>); the staging folder is deleted.
    /// Right-click jobs never overwrite anything: an output (file or folder) whose name is taken gets " (1)", " (2)"... added
    /// (v1.38: always, whatever Settings says for the tabs).
    /// </summary>
    internal static class ShellRun
    {
        private static MainWindow Main => MainWindow.Instance;

        /// <summary>Prefix of the staging folders older versions made beside the inputs (still skipped when searching folders).</summary>
        public const string StagingPrefix = ".nautilus_";

        /// <summary>The folder a file (or folder) is in: where a right-click job's output goes.</summary>
        public static string BesideInput(string path)
        {
            string full = Full(path);
            string dir = Path.GetDirectoryName(full);
            return string.IsNullOrEmpty(dir) ? full : dir;
        }

        private static string Full(string path) => Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        // ------------------------------------------------------------------ inputs

        /// <summary>
        /// The files to work on: the selected files with one of <paramref name="extensions"/>, and those found (recursively) in
        /// selected folders. Staging folders left by an interrupted job are skipped. Order kept, duplicates removed.
        /// </summary>
        public static List<string> Expand(IEnumerable<string> items, params string[] extensions)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var result = new List<string>();
            bool Wanted(string f) => extensions.Any(x => f.EndsWith(x, StringComparison.OrdinalIgnoreCase));
            foreach (string item in items)
            {
                if (File.Exists(item))
                {
                    if (Wanted(item) && seen.Add(Full(item))) result.Add(Full(item));
                }
                else if (Directory.Exists(item))
                {
                    List<string> found;
                    try { found = Directory.EnumerateFiles(item, "*", SearchOption.AllDirectories).ToList(); }
                    catch (Exception ex)
                    {
                        Main?.LogDebugInfo($"Right-click menu: could not search {item}: {ex.Message}");
                        continue;
                    }
                    foreach (string f in found.OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                    {
                        if (f.IndexOf(Path.DirectorySeparatorChar + StagingPrefix, StringComparison.OrdinalIgnoreCase) >= 0) continue;
                        if (IsPlaceholder(f)) continue;
                        if (Wanted(f) && seen.Add(Full(f))) result.Add(Full(f));
                    }
                }
            }
            return result;
        }

        /// <summary>The files grouped by the folder they are in.</summary>
        public static IEnumerable<IGrouping<string, string>> ByFolder(IEnumerable<string> files) =>
            files.GroupBy(BesideInput, StringComparer.OrdinalIgnoreCase);

        // ------------------------------------------------------------------ what one menu entry did (for the popup and the log)

        private static readonly StringBuilder RunLog = new StringBuilder();
        private static TextBox _currentLog;

        /// <summary>Everything saved next to the inputs by the current menu entry.</summary>
        public static List<string> Made { get; } = new List<string>();

        // 1.40: goes up whenever a running job shows a sign of life (a log line, a step, a new list); the right-click worker's
        // watchdog (ShellHost) stops a job that shows none for a long time
        private static long _activity;
        public static long Activity => Interlocked.Read(ref _activity);
        private static void Alive() => Interlocked.Increment(ref _activity);

        /// <summary>Length of the running tool's log box (UI thread): a job that writes to it is alive.</summary>
        public static int CurrentLogLength() { try { return _currentLog?.Text.Length ?? 0; } catch (Exception) { return 0; } }

        public static void BeginAction()
        {
            RunLog.Clear();
            Made.Clear();
            _currentLog = null;
        }

        /// <summary>The tool log of the menu entry just run (all of its runs).</summary>
        public static string EndAction()
        {
            if (_currentLog != null) RunLog.AppendLine(_currentLog.Text);
            _currentLog = null;
            return RunLog.ToString();
        }

        // ------------------------------------------------------------------ the tools' controls

        /// <summary>Puts exactly these files in a tool's list (replacing what was listed), as if they had been dropped on it.</summary>
        public static void SetList(TextBox list, IEnumerable<string> files)
        {
            Alive();
            if (_currentLog != null) RunLog.AppendLine(_currentLog.Text);   // keep the log of the previous run
            _currentLog = list;
            list.Text = string.Join(Environment.NewLine, files);
            list.ScrollToEnd();
        }

        /// <summary>Adds a line to a tool's list / log box.</summary>
        public static void Note(TextBox list, string line)
        {
            Alive();
            if (list != null) LogBox.Line(list, line, log: true);
            else Main?.LogDebugInfo(line);
            if (list != null && !ReferenceEquals(list, _currentLog)) RunLog.AppendLine(line);
        }

        /// <summary>
        /// A step of a running job: shown in the "Please wait" box while a right-click job runs (the tool's log box has the
        /// line already). Safe from any thread.
        /// </summary>
        public static void Progress(string line)
        {
            Alive();
            try
            {
                var app = Application.Current;
                if (app == null || string.IsNullOrEmpty(line)) return;
                if (app.Dispatcher.CheckAccess()) ShellPopup.Step(line);
                else app.Dispatcher.BeginInvoke(new Action(() => ShellPopup.Step(line)));
            }
            catch (Exception) { }
        }

        /// <summary>All elements of a type under <paramref name="root"/> (logical tree, so tabs never shown work too).</summary>
        public static IEnumerable<T> FindAll<T>(DependencyObject root) where T : DependencyObject
        {
            if (root == null) yield break;
            foreach (object child in LogicalTreeHelper.GetChildren(root))
            {
                if (!(child is DependencyObject d)) continue;
                if (d is T t) yield return t;
                foreach (T x in FindAll<T>(d)) yield return x;
            }
        }

        /// <summary>
        /// Runs <paramref name="job"/> with the radio button of <paramref name="group"/> whose Tag is <paramref name="tag"/> chosen
        /// (an output format, say), then puts the previous choice back.
        /// </summary>
        public static async Task WithRadio(DependencyObject root, string group, string tag, Func<Task> job)
        {
            var radios = FindAll<RadioButton>(root).Where(r => r.GroupName == group).ToList();
            var wanted = radios.FirstOrDefault(r => string.Equals(r.Tag as string, tag, StringComparison.OrdinalIgnoreCase));
            if (wanted == null) throw new InvalidOperationException($"the tool has no '{tag}' option ({group})");
            await WithRadio(wanted, radios.FirstOrDefault(r => r.IsChecked == true), job);
        }

        /// <summary>Runs <paramref name="job"/> with <paramref name="wanted"/> chosen, then chooses <paramref name="previous"/> again.</summary>
        public static async Task WithRadio(RadioButton wanted, RadioButton previous, Func<Task> job)
        {
            wanted.IsChecked = true;
            try { await job(); }
            finally
            {
                if (previous != null && !ReferenceEquals(previous, wanted)) previous.IsChecked = true;
            }
        }

        /// <summary>Runs <paramref name="job"/> with these toggles set, then sets them back as they were (in reverse order).</summary>
        public static async Task WithChecks(IList<(CheckBox Box, bool Value)> toggles, Func<Task> job)
        {
            var before = toggles.Select(t => t.Box.IsChecked).ToList();
            foreach (var t in toggles) t.Box.IsChecked = t.Value;
            try { await job(); }
            finally
            {
                for (int i = toggles.Count - 1; i >= 0; i--)
                    toggles[i].Box.IsChecked = before[i];
            }
        }

        // ------------------------------------------------------------------ placeholders

        // placeholder path -> menu entry id it was made for
        private static readonly ConcurrentDictionary<string, string> Placeholders = new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        private static bool IsPlaceholder(string path) => Placeholders.ContainsKey(Full(path));

        /// <summary>
        /// Puts an empty file / folder with each expected output name next to the input, straight away, so the user sees where
        /// the result will be. Never touches anything that already exists. Safe to call from any thread.
        /// </summary>
        public static void CreatePlaceholders(ShellAction action, string input)
        {
            if (action?.Outputs == null) return;
            IEnumerable<(string Path, bool Folder)> outputs;
            try { outputs = action.Outputs(input).ToList(); }
            catch (Exception) { return; }
            foreach (var o in outputs)
            {
                try
                {
                    string p = Full(o.Path);
                    if (IsPlaceholder(p)) continue;
                    if (File.Exists(p) || Directory.Exists(p)) p = o.Folder ? UniqueDirectory(p) : UniqueFile(p);   // the name the output will get
                    if (o.Folder) Directory.CreateDirectory(p);
                    else using (File.Create(p)) { }
                    Placeholders[p] = action.Id;
                }
                catch (Exception) { /* read-only folder and so on: just no placeholder */ }
            }
        }

        /// <summary>Deletes the placeholders (of one menu entry, or all) that nothing was put in.</summary>
        public static void RemovePlaceholders(string actionId = null)
        {
            foreach (var kv in Placeholders.ToList())
            {
                if (actionId != null && !string.Equals(kv.Value, actionId, StringComparison.OrdinalIgnoreCase)) continue;
                Placeholders.TryRemove(kv.Key, out _);
                try
                {
                    if (File.Exists(kv.Key) && new FileInfo(kv.Key).Length == 0) File.Delete(kv.Key);
                    else if (Directory.Exists(kv.Key) && !Directory.EnumerateFileSystemEntries(kv.Key).Any()) Directory.Delete(kv.Key);
                }
                catch (Exception) { }
            }
        }

        /// <summary>When <paramref name="target"/> is one of our (still empty) placeholders, removes it so the output can take its place.</summary>
        private static void ClearPlaceholder(string target)
        {
            string p = Full(target);
            if (!Placeholders.TryRemove(p, out _)) return;
            try
            {
                if (File.Exists(p) && new FileInfo(p).Length == 0) File.Delete(p);
                else if (Directory.Exists(p) && !Directory.EnumerateFileSystemEntries(p).Any()) Directory.Delete(p);
            }
            catch (Exception) { }
        }

        // ------------------------------------------------------------------ staging

        // input folder -> staging folder of the job running there (for the converters' output folder)
        private static readonly ConcurrentDictionary<string, string> ActiveStaging = new ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Output folder for a right-click converter job on <paramref name="file"/>: the staging folder of the job running in
        /// its folder (or the folder itself when there is none).
        /// </summary>
        public static string OutputFor(string file) => OutputForDir(BesideInput(file));

        /// <summary>Staging folder of the job whose output goes to <paramref name="dir"/> (or <paramref name="dir"/>).</summary>
        public static string OutputForDir(string dir) =>
            ActiveStaging.TryGetValue(Full(dir), out string staging) ? staging : dir;

        /// <summary>
        /// Runs a tool with its output going to a new hidden staging folder in <paramref name="destDir"/>, then calls
        /// <paramref name="moveOut"/> to move what was made next to the input. <paramref name="tabKey"/> (the tab's name in
        /// AppSettings: BAR_SDAT_SHARC, CDS, HCDB_SQL, LUA_LUAC) also points that tab's Output folders at it; null for the
        /// converters, which ask <see cref="OutputFor"/>. Anything that couldn't be moved is left in a visible folder and
        /// reported, never deleted.
        /// </summary>
        public static async Task Staged(string tabKey, string destDir, Func<Task> job, Func<string, List<string>> moveOut, TextBox log)
        {
            destDir = Full(destDir);
            string staging;
            try { staging = AppTemp.NewFolder("job"); }
            catch (Exception ex)
            {
                Note(log, $"-- ERROR: can't make a temp folder in {AppTemp.Root}: {ex.Message}");
                return;
            }

            if (tabKey != null) Main._settings.StagingOverrides[tabKey] = staging;
            ActiveStaging[destDir] = staging;
            try { await job(); }
            catch (Exception ex)
            {
                // whatever was made before the error is still moved out below
                Note(log, $"-- ERROR: {ex.Message}");
                Main.LogDebugInfo($"Right-click menu: job failed: {ex}");
            }
            finally
            {
                if (tabKey != null) Main._settings.StagingOverrides.TryRemove(tabKey, out _);
                ActiveStaging.TryRemove(destDir, out _);
            }

            List<string> made;
            try { made = moveOut(staging); }
            catch (Exception ex)
            {
                made = new List<string>();
                Note(log, $"-- ERROR: moving the output next to the input: {ex.Message}");
                Main.LogDebugInfo($"Right-click menu: moving out of {staging} failed: {ex}");
            }
            foreach (string m in made) Note(log, $"-- Saved next to the input: {m}");
            Made.AddRange(made);

            try
            {
                if (Directory.Exists(staging) && Directory.EnumerateFiles(staging, "*", SearchOption.AllDirectories).Any())
                {
                    // output that couldn't be moved next to the input: kept in Nautilus's Temp\Kept, never next to the input
                    Directory.CreateDirectory(AppTemp.KeptRoot);
                    string kept = UniqueDirectory(Path.Combine(AppTemp.KeptRoot, Path.GetFileName(destDir) + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss")));
                    MoveDirectoryAnywhere(staging, kept);
                    Note(log, $"-- ERROR: some output couldn't be moved next to the input; it was kept in {kept}");
                }
            }
            catch (Exception ex)
            {
                // never delete output: it stays in the job's temp folder (cleaned only once it is a day old)
                Note(log, $"-- ERROR: some output couldn't be moved next to the input; it is in {staging} ({ex.Message})");
                return;
            }
            AppTemp.Delete(staging);
        }

        /// <summary>
        /// Moves everything in <paramref name="staging"/> into <paramref name="destDir"/>. An input file is never replaced: an
        /// output with the same name gets <paramref name="clashSuffix"/> (e.g. "_encrypted"). With one input, folders whose
        /// name doesn't already say which input they came from get the input's name in front.
        /// </summary>
        public static List<string> MoveOut(string staging, string destDir, IList<string> inputs, string clashSuffix)
        {
            var made = new List<string>();
            var inputSet = new HashSet<string>(inputs.Select(Full), StringComparer.OrdinalIgnoreCase);
            string stem = inputs.Count == 1 ? Path.GetFileNameWithoutExtension(Full(inputs[0])) : null;

            foreach (string f in Directory.GetFiles(staging))
            {
                string moved = MoveFile(f, Path.Combine(destDir, Path.GetFileName(f)), inputSet, clashSuffix);
                if (moved != null) made.Add(moved);
            }
            foreach (string d in Directory.GetDirectories(staging))
            {
                if (!Directory.EnumerateFileSystemEntries(d).Any()) { TryDeleteDir(d); continue; }
                string name = Path.GetFileName(d);
                if (!string.IsNullOrEmpty(stem) && name.IndexOf(stem, StringComparison.OrdinalIgnoreCase) < 0) name = stem + "_" + name;
                made.Add(MoveDirectory(d, Path.Combine(destDir, name)));
            }
            return made;
        }

        /// <summary>
        /// Extract Here / Extract to... (v1.38): after extracting <paramref name="archive"/> into <paramref name="staging"/>, all of
        /// it goes into ONE folder in <paramref name="destDir"/> named like the archive (foo.sdat -> foo; a taken name gets
        /// " (1)", " (2)"...). The mapped folder(s) the mapper left in staging\Complete (and anything else it made) are used:
        /// one folder becomes the archive's folder itself; several (inner archives) go inside it. Reports go inside too.
        /// </summary>
        public static List<string> MoveOutExtracted(string staging, string destDir, string archive)
        {
            string complete = Path.Combine(staging, "Complete");
            var folders = new List<string>();
            var loose = new List<string>();
            if (Directory.Exists(complete))
            {
                folders.AddRange(Directory.GetDirectories(complete));
                loose.AddRange(Directory.GetFiles(complete));
            }
            folders.AddRange(Directory.GetDirectories(staging).Where(d => !string.Equals(Path.GetFileName(d), "Complete", StringComparison.OrdinalIgnoreCase)));
            foreach (string f in Directory.GetFiles(staging))
            {
                // not output: a copy of the BAR / SHARC (older unpackers), the decrypted .dat an SDAT is extracted from
                string fn = Path.GetFileName(f);
                if (string.Equals(fn, Path.GetFileName(archive), StringComparison.OrdinalIgnoreCase) ||
                    (archive.EndsWith(".sdat", StringComparison.OrdinalIgnoreCase) &&
                     string.Equals(fn, Path.GetFileNameWithoutExtension(archive) + ".dat", StringComparison.OrdinalIgnoreCase)))
                {
                    try { File.Delete(f); } catch (Exception) { }
                }
                else loose.Add(f);
            }
            var made = MoveOutAsFolder(destDir, ExtractedName(archive), folders, loose);
            TryDeleteDir(complete);
            return made;
        }

        /// <summary>
        /// Puts what a job made into one folder named <paramref name="name"/> in <paramref name="destDir"/> (a taken name gets
        /// " (1)"...): a single folder (with nothing else) is moved there as it is; otherwise a new folder holds the folders and
        /// files. Empty folders are dropped. Returns the folder made (or nothing when the job made nothing).
        /// </summary>
        public static List<string> MoveOutAsFolder(string destDir, string name, IList<string> folders, IList<string> files)
        {
            var dirs = folders.Where(d => Directory.Exists(d) && Directory.EnumerateFileSystemEntries(d, "*", SearchOption.AllDirectories).Any(File.Exists)).ToList();
            foreach (string d in folders.Except(dirs)) TryDeleteDir(d);
            var loose = files.Where(File.Exists).ToList();
            if (dirs.Count == 0 && loose.Count == 0) return new List<string>();

            string target = Path.Combine(Full(destDir), name);
            string made;
            if (dirs.Count == 1) made = MoveDirectory(dirs[0], target);
            else
            {
                made = UniqueDirectory(target);
                Directory.CreateDirectory(made);
                foreach (string d in dirs) MoveDirectoryAnywhere(d, UniqueDirectory(Path.Combine(made, Path.GetFileName(d))));
            }
            var none = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string f in loose) MoveFile(f, Path.Combine(made, Path.GetFileName(f)), none, null);
            return new List<string> { made };
        }

        /// <summary>The folder an archive or bank is extracted into: its name without the extension (foo.sdat -> foo).</summary>
        public static string ExtractedName(string file) => Path.GetFileNameWithoutExtension(Full(file));

        private static string MoveFile(string src, string target, HashSet<string> inputs, string clashSuffix)
        {
            if (inputs.Contains(Full(target)))
                target = WithSuffix(target, string.IsNullOrEmpty(clashSuffix) ? "_out" : clashSuffix);   // never replace an input
            ClearPlaceholder(target);
            if (File.Exists(target) || Directory.Exists(target)) target = UniqueFile(target);   // never overwrite: NAME (1).ext ...
            File.Move(src, target);   // works across drives (copy, then delete)
            return target;
        }

        private static string MoveDirectory(string src, string target)
        {
            ClearPlaceholder(target);
            if (Directory.Exists(target) || File.Exists(target)) target = UniqueDirectory(target);   // never merge or overwrite: NAME (1) ...
            MoveDirectoryAnywhere(src, target);
            return target;
        }

        /// <summary>
        /// Directory.Move, or (another drive than Nautilus's Temp folder) a copy of everything followed by deleting the
        /// source. <paramref name="target"/> must not exist.
        /// </summary>
        public static void MoveDirectoryAnywhere(string src, string target)
        {
            string a = Path.GetPathRoot(Path.GetFullPath(src)), b = Path.GetPathRoot(Path.GetFullPath(target));
            if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase))
            {
                Directory.Move(src, target);
                return;
            }
            CopyDirectory(src, target);
            AppTemp.Delete(src);
        }

        private static void CopyDirectory(string src, string target)
        {
            Directory.CreateDirectory(target);
            foreach (string f in Directory.GetFiles(src)) File.Copy(f, Path.Combine(target, Path.GetFileName(f)), false);
            foreach (string d in Directory.GetDirectories(src)) CopyDirectory(d, Path.Combine(target, Path.GetFileName(d)));
        }

        private static string WithSuffix(string path, string suffix) =>
            Path.Combine(Path.GetDirectoryName(path) ?? "", Path.GetFileNameWithoutExtension(path) + suffix + Path.GetExtension(path));

        /// <summary>
        /// A name nothing has yet: NAME (1).ext, NAME (2).ext... One of our own empty placeholders counts as free (it is
        /// where this output was announced) and is removed so the output can take its place.
        /// </summary>
        internal static string UniqueFile(string path)
        {
            string dir = Path.GetDirectoryName(path) ?? "", file = Path.GetFileName(path);
            // two-part extensions stay together: foo.bar.map -> foo (1).bar.map, next to foo (1).BAR
            string ext = DoubleExtensions.FirstOrDefault(x => file.Length > x.Length && file.EndsWith(x, StringComparison.OrdinalIgnoreCase)) ?? Path.GetExtension(file);
            ext = file.Substring(file.Length - ext.Length);
            string name = file.Substring(0, file.Length - ext.Length);
            for (int i = 1; ; i++)
            {
                string candidate = Path.Combine(dir, $"{name} ({i}){ext}");
                if (Free(candidate)) return candidate;
            }
        }

        private static readonly string[] DoubleExtensions =
        {
            ".bar.map", ".sdat.map", ".sharc.map", ".dat.map", ".bnk.json", ".atmos.json", ".cdata.json", ".efx.json", ".probe.json", ".rig.json", ".avtr.json",
        };

        /// <summary>A folder name nothing has yet: NAME (1), NAME (2)... (our own empty placeholders count as free).</summary>
        internal static string UniqueDirectory(string path)
        {
            if (Free(path)) return path;
            for (int i = 1; ; i++)
            {
                string candidate = $"{path} ({i})";
                if (Free(candidate)) return candidate;
            }
        }

        private static bool Free(string candidate)
        {
            if (IsPlaceholder(candidate))
            {
                ClearPlaceholder(candidate);
                if (!File.Exists(candidate) && !Directory.Exists(candidate)) return true;
            }
            return !File.Exists(candidate) && !Directory.Exists(candidate);
        }

        private static void TryDeleteDir(string d)
        {
            try { Directory.Delete(d, false); } catch (Exception) { }
        }
    }
}
