#nullable disable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Controls;
using Nautilus2027.Formats;
using Ookii.Dialogs.Wpf;

namespace Nautilus2027
{
    /// <summary>
    /// Shared helpers for tools that keep a list of files in a TextBox (one path per line, result lines
    /// start with "--"): adding dropped or browsed files, reading the list back, and appending reports.
    /// </summary>
    internal static class FileListTools
    {
        private static MainWindow Main => MainWindow.Instance;

        public static bool HasExtension(string path, string[] extensions) =>
            extensions.Any(ext => string.Equals(Path.GetExtension(path), ext, StringComparison.OrdinalIgnoreCase));

        /// <summary>Add dropped/selected files (folders are searched) to a tool's list, skipping duplicates.</summary>
        /// <param name="accept">Optional extra test for files found inside dropped folders / objects (files dropped one by one are always taken).</param>
        public static void AddFiles(IEnumerable<string> items, string[] extensions, TextBox list, TextBlock dragText, string toolName, Func<string, bool> accept = null)
        {
            var valid = new List<string>();
            foreach (var item in items)
            {
                if (Directory.Exists(item))
                    valid.AddRange(Directory.EnumerateFiles(item, "*", SearchOption.AllDirectories).Where(f => HasExtension(f, extensions) && Accepts(accept, f)));
                else if (File.Exists(item) && HasExtension(item, extensions))
                    valid.Add(item);
            }

            string kinds = string.Join(" / ", extensions.Select(x => x.TrimStart('.').ToUpperInvariant()));
            if (valid.Count == 0)
            {
                Main.LogDebugInfo($"{toolName}: No {kinds} files found in the dropped items.");
                TemporaryMessageHelper.ShowTemporaryMessage(dragText, $"No {kinds} files found", 2000);
                return;
            }

            var existingLines = list.Text.Split(new[] { Environment.NewLine }, StringSplitOptions.RemoveEmptyEntries).ToList();
            var existing = new HashSet<string>(existingLines, StringComparer.OrdinalIgnoreCase);
            int added = 0;
            foreach (var file in valid)
            {
                if (existing.Add(file))
                {
                    existingLines.Add(file);
                    added++;
                }
            }
            list.Text = string.Join(Environment.NewLine, existingLines);
            list.ScrollToEnd();

            int duplicates = valid.Count - added;
            string message = $"{added} file(s) added" + (duplicates > 0 ? $", {duplicates} duplicates filtered" : "");
            Main.LogDebugInfo($"{toolName}: {message}");
            TemporaryMessageHelper.ShowTemporaryMessage(dragText, message, 2000);
        }

        /// <summary>Asks for a folder, starting inside <paramref name="start"/>; null when cancelled.</summary>
        public static string PickFolder(string start, string title = "Select a folder")
        {
            var dialog = new VistaFolderBrowserDialog { Description = title, UseDescriptionForTitle = true };
            if (Directory.Exists(start ?? "")) dialog.SelectedPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(start)) + Path.DirectorySeparatorChar;     // the end mark opens the folder itself
            return dialog.ShowDialog(Main) == true && !string.IsNullOrEmpty(dialog.SelectedPath) ? dialog.SelectedPath : null;
        }

        /// <summary>Open a multi-select file dialog and add the chosen files (with <paramref name="objects"/>, Home object / scene archives too: zip, BAR, SDAT, SHARC).</summary>
        public static async void BrowseForFiles(string filter, string[] extensions, TextBox list, TextBlock dragText, string toolName, bool objects = false, Func<string, bool> accept = null)
        {
            Main.IsEnabled = false;
            if (objects) filter += ";*.zip;*.bar;*.sdat;*.sharc|Home objects and scenes (zip, BAR, SDAT, SHARC)|*.zip;*.bar;*.sdat;*.sharc|All files|*.*";
            var dialog = new VistaOpenFileDialog { Filter = filter, Multiselect = true };
            bool? result = dialog.ShowDialog();
            await Task.Delay(10); // absorb clicks that land after the dialog closes
            Main.IsEnabled = true;

            if (result == true && dialog.FileNames.Length > 0)
            {
                if (objects) AddFilesOrObjects(dialog.FileNames, extensions, list, dragText, toolName, accept);
                else AddFiles(dialog.FileNames, extensions, list, dragText, toolName);
            }
        }

        /// <summary>Archives a tool's drop or browse opens like a folder: object / scene zips, and Home's BAR, SDAT and SHARC archives.</summary>
        public static readonly string[] ArchiveExtensions = { ".zip", ".bar", ".sdat", ".sharc" };

        private static bool IsArchive(string path) => File.Exists(path) && HasExtension(path, ArchiveExtensions);

        /// <summary>True when any of the dropped / chosen items is an archive <see cref="AddFilesOrObjects"/> opens.</summary>
        public static bool HasArchive(IEnumerable<string> items) => items?.Any(IsArchive) == true;

        /// <summary>The dialog filter line for those archives.</summary>
        public const string ArchiveFilter = "Home objects and scenes (zip, BAR, SDAT, SHARC)|*.zip;*.bar;*.sdat;*.sharc";

        /// <summary>An archive opened for a drop: where it was unpacked (Temp) and the folder its content starts in.</summary>
        private sealed class Unpacked
        {
            public string Archive, Temp, Base;
        }

        /// <summary>
        /// As <see cref="AddFiles"/>, but Home objects and scenes are understood. A dropped .zip, .bar, .sdat or .sharc is
        /// unpacked into Nautilus's Temp folder (BAR / SDAT / SHARC are extracted and mapped by the Archive tab, as if dragged
        /// there: normal mapping, then the COREDATA list, then the UUID guess); a zip or folder with OBJECT.XML in it is read as
        /// object(s), one without as a scene. When there is more than one file this tool can use, a window asks which to add
        /// (Select all / None). From an archive only the chosen files are kept, under Output\Objects\NAME (never over an
        /// existing folder), with the files of the object they need to convert properly (its XML files and skeletons; the
        /// textures for a model; a collision's scene; a sky's cloud data; a scene's sky, effects and probes); the Temp folder
        /// is deleted. A line per object (what it is, which skeleton it uses) goes into the list.
        /// </summary>
        public static async void AddFilesOrObjects(IEnumerable<string> items, string[] extensions, TextBox list, TextBlock dragText, string toolName, Func<string, bool> accept = null)
        {
            var input = items.ToList();
            if (!input.Any(i => Directory.Exists(i) || IsArchive(i)))
            {
                AddFiles(input, extensions, list, dragText, toolName, accept);
                return;
            }

            var plain = new List<string>();
            var found = new List<HomeObjectInfo>();
            var notes = new List<string>();
            var unpacked = new List<Unpacked>();
            var report = new System.Text.StringBuilder();
            try
            {
                foreach (var item in input)
                {
                    try
                    {
                        string folder = null;
                        bool archive = IsArchive(item);
                        if (archive)
                        {
                            // upper case: the unpacker upper-cases the paths it writes (a case-sensitive drive would split them)
                            var u = new Unpacked { Archive = item, Temp = Path.Combine(AppTemp.Root, ("PICK_" + Guid.NewGuid().ToString("N").Substring(0, 8)).ToUpperInvariant()) };
                            Directory.CreateDirectory(u.Temp);
                            unpacked.Add(u);
                            if (string.Equals(Path.GetExtension(item), ".zip", StringComparison.OrdinalIgnoreCase))
                            {
                                TemporaryMessageHelper.ShowTemporaryMessage(dragText, $"Unpacking {Path.GetFileName(item)}...", 2000);
                                await Task.Run(() => HomeObjects.ExtractZip(item, notes, u.Temp));
                            }
                            else
                            {
                                TemporaryMessageHelper.ShowTemporaryMessage(dragText, $"Extracting and mapping {Path.GetFileName(item)}...", 4000);
                                Main.LogDebugInfo($"{toolName}: extracting and mapping {item} with the Archive tab");
                                await ArchiveToolTab.ExtractAndMapAsync(item, u.Temp);
                            }
                            u.Base = ContentBase(u.Temp);
                            if (!Directory.EnumerateFiles(u.Temp, "*", SearchOption.AllDirectories).Any())
                            {
                                notes.Add($"{Path.GetFileName(item)}: nothing could be extracted (damaged, or not a Home archive)");
                                continue;
                            }
                            folder = u.Base;
                        }
                        else if (Directory.Exists(item)) folder = item;
                        if (folder == null) { plain.Add(item); continue; }

                        await Task.Run(() =>
                        {
                            var roots = HomeObjects.FindObjectRoots(folder);
                            if (roots.Count == 0)
                            {
                                // a scene archive (no OBJECT.XML): its Home files, picked like an object's; a plain folder: every matching file
                                if (archive) found.Add(HomeObjects.Scan(folder));
                                else lock (plain) plain.Add(folder);
                                return;
                            }
                            foreach (var r in roots) found.Add(HomeObjects.Scan(r));
                        });
                    }
                    catch (Exception ex)
                    {
                        notes.Add($"{Path.GetFileName(item)}: {ex.Message}");
                    }
                }

                // the files this tool can use: what the object scan lists, and any other file of this tool's kinds in it (LUA, CDATA...)
                List<(HomeObjectInfo Info, List<ObjectAsset> Assets)> usable = null;
                await Task.Run(() => usable = found.Select(o => (Info: o, Assets: ToolAssets(o, extensions, accept))).ToList());
                foreach (var n in notes) report.AppendLine("-- " + n);
                foreach (var o in found) report.Append(HomeObjects.Summary(o));
                var chosen = new List<string>();
                var withFiles = usable.Where(u => u.Assets.Count > 0).ToList();
                if (withFiles.Sum(u => u.Assets.Count) > 1)
                {
                    var picker = new ObjectPickerWindow(toolName, withFiles) { Owner = Main };
                    if (picker.ShowDialog() == true) chosen.AddRange(picker.SelectedPaths);
                    else report.AppendLine("-- Object files not added (cancelled)");
                }
                else chosen.AddRange(withFiles.SelectMany(u => u.Assets).Select(a => a.Path));
                if (found.Count > 0 && withFiles.Count == 0)
                    report.AppendLine("-- The object(s) have no files this tool can use");

                // files from an archive: keep only the chosen ones (and what they need) before Temp is cleaned
                foreach (var u in unpacked.Where(u => u.Base != null))
                {
                    string prefix = u.Temp.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                    var mine = chosen.Where(c => c.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList();
                    if (mine.Count == 0) continue;
                    var moved = await Task.Run(() => KeepChosen(u, mine, report));
                    for (int k = 0; k < chosen.Count; k++)
                        if (moved.TryGetValue(chosen[k], out string to)) chosen[k] = to;
                    chosen.RemoveAll(c => c.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));   // any that could not be kept
                }
                if (report.Length > 0) AppendReport(list, report.ToString());

                var toAdd = plain.Concat(chosen).ToList();
                if (toAdd.Count > 0) AddFiles(toAdd, extensions, list, dragText, toolName, accept);
                else TemporaryMessageHelper.ShowTemporaryMessage(dragText, found.Count > 0 ? "Nothing added" : "No files found", 2000);
            }
            catch (Exception ex)
            {
                Main.LogDebugInfo($"{toolName}: {ex.Message}");
                AppendReport(list, (report.Length > 0 ? report + "\n" : "") + "-- " + ex.Message);
            }
            finally
            {
                foreach (var u in unpacked) AppTemp.Delete(u.Temp);
            }
        }

        /// <summary>The folder an archive's content starts in: past single folders with nothing else beside them (the Archive tab's NAME folder).</summary>
        private static string ContentBase(string temp)
        {
            string d = temp;
            for (int i = 0; i < 2; i++)
            {
                var dirs = Directory.GetDirectories(d);
                if (dirs.Length != 1 || Directory.EnumerateFiles(d).Any(f => !IsArchiveBookkeeping(f))) break;
                if (Regex.IsMatch(Path.GetFileName(dirs[0]), "^objects$", RegexOptions.IgnoreCase)) break;   // keep OBJECTS\UUID as it is
                d = dirs[0];
            }
            return d;
        }

        // files the Archive tab writes beside what it extracts
        private static bool IsArchiveBookkeeping(string f)
        {
            string n = Path.GetFileName(f);
            return n.Equals("JobReport.txt", StringComparison.OrdinalIgnoreCase) || n.EndsWith(".map", StringComparison.OrdinalIgnoreCase)
                || n.Equals("timestamp.txt", StringComparison.OrdinalIgnoreCase) || n.StartsWith("__$manifest$__", StringComparison.OrdinalIgnoreCase)
                || n.Equals("files.txt", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>An object's files of this tool's kinds: the scan's (models, clips...) and any other matching file in it.</summary>
        private static List<ObjectAsset> ToolAssets(HomeObjectInfo o, string[] extensions, Func<string, bool> accept)
        {
            var assets = o.Assets.Where(a => HasExtension(a.Path, extensions) && Accepts(accept, a.Path)).ToList();
            var have = new HashSet<string>(o.Assets.Select(a => a.Path), StringComparer.OrdinalIgnoreCase);
            List<string> more;
            try { more = Directory.EnumerateFiles(o.Root, "*", HomeObjects.CIDeep).Where(f => !have.Contains(f) && HasExtension(f, extensions) && !IsArchiveBookkeeping(f)).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).Take(5000).ToList(); }
            catch (Exception) { more = new List<string>(); }
            foreach (var f in more)
            {
                if (!Accepts(accept, f)) continue;
                string name = Path.GetFileName(f);
                string rel = f.Length > o.Root.Length ? f.Substring(o.Root.Length).TrimStart(Path.DirectorySeparatorChar) : name;
                long size = 0;
                try { size = new FileInfo(f).Length; } catch (Exception) { }
                assets.Add(new ObjectAsset
                {
                    Path = f, Kind = Path.GetExtension(f).TrimStart('.').ToUpperInvariant(), Label = name,
                    Details = $"{size:N0} bytes  -  {rel}",
                    // the catalogue's thumbnails are not the object's own images
                    Selected = !Regex.IsMatch(name, "^(large|small|maker)\\.png$", RegexOptions.IgnoreCase),
                });
            }
            return assets;
        }

        /// <summary>
        /// Copies the chosen files of an unpacked archive, and the files of their object that a converter looks up next to
        /// them, to a new Output\Objects\NAME folder (the folder layout kept, so the object is still found). Returns the
        /// chosen files' new paths.
        /// </summary>
        private static Dictionary<string, string> KeepChosen(Unpacked u, List<string> chosen, System.Text.StringBuilder report)
        {
            var moved = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string root = u.Base;
            string rootPrefix = root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            var keep = new HashSet<string>(chosen, StringComparer.OrdinalIgnoreCase);
            IEnumerable<string> Files(string dir, string pattern, bool deep)
            {
                try { return Directory.EnumerateFiles(dir, pattern, deep ? HomeObjects.CIDeep : HomeObjects.CI).ToList(); }
                catch (Exception) { return Enumerable.Empty<string>(); }
            }
            foreach (string c in chosen)
            {
                string obj = HomeObjects.ObjectRoot(c);
                if (obj == null || !(obj + Path.DirectorySeparatorChar).StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase)) obj = root;
                string ext = Path.GetExtension(c).ToLowerInvariant();
                keep.UnionWith(Files(obj, "*.xml", true));       // OBJECT.XML, RESOURCES.XML, LOCALISATION.XML, repertoires
                keep.UnionWith(Files(obj, "*.skn", true));       // skeletons for models and clips
                if (ext == ".mdl") keep.UnionWith(Files(obj, "*.dds", true));
                if (ext == ".hkx") keep.UnionWith(Files(Path.GetDirectoryName(c), "*.scene", false));
                if (ext == ".atmos" && Formats.Home.HmAtmos.CdataPath(c) is string cd && File.Exists(cd)) keep.Add(cd);
                if (ext == ".scene")
                    foreach (var pat in new[] { "*.atmos", "*.cdata", "*.efx", "*.probe" }) keep.UnionWith(Files(obj, pat, true));
            }

            string name = Regex.Replace(Path.GetFileNameWithoutExtension(u.Archive), "[^A-Za-z0-9_.\\-]+", "_").Trim('.', ' ');
            if (name.Length == 0) name = "object";
            if (name.Length > 80) name = name.Substring(0, 80);
            string dest = Path.Combine(HomeObjects.ExtractRoot, name);
            if (Directory.Exists(dest) || File.Exists(dest)) dest = ShellRun.UniqueDirectory(dest);
            int copied = 0, failed = 0;
            foreach (string f in keep.Where(f => f.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase) && !IsArchiveBookkeeping(f)))
            {
                string to = Path.Combine(dest, f.Substring(rootPrefix.Length));
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(to));
                    File.Copy(f, to, false);
                    copied++;
                    moved[f] = to;
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    failed++;
                    if (failed <= 3) report.AppendLine($"-- {Path.GetFileName(f)} could not be kept: {ex.Message}");
                }
            }
            int support = copied - chosen.Count(c => moved.ContainsKey(c));
            report.AppendLine($"-- {Path.GetFileName(u.Archive)}: kept {chosen.Count(c => moved.ContainsKey(c))} chosen file(s)" +
                              (support > 0 ? $" and {support} file(s) of the object they need" : "") + $" in {dest}; the rest was not kept");
            return moved;
        }

        private static bool Accepts(Func<string, bool> accept, string file)
        {
            if (accept == null) return true;
            try { return accept(file); }
            catch (Exception) { return false; }
        }

        /// <summary>Dialog filter text such as "*.ani;*.glb".</summary>
        public static string ExtensionFilter(string[] extensions) => string.Join(";", extensions.Select(e => "*" + e));

        /// <summary>The file paths in a tool's list (result lines start with "--" and are ignored).</summary>
        public static List<string> ListedFiles(TextBox list, string[] extensions) =>
            list.Text.Split(new[] { Environment.NewLine, "\n" }, StringSplitOptions.RemoveEmptyEntries)
                .Select(l => l.Trim())
                .Where(l => !l.StartsWith("--", StringComparison.Ordinal) && HasExtension(l, extensions) && File.Exists(l))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

        /// <summary>
        /// Adds a job's report under the list: every line goes to the debug log, and the box keeps only the last
        /// LogBox.MaxLines report lines (listed files are never trimmed).
        /// </summary>
        public static void AppendReport(TextBox list, string report)
        {
            report = (report ?? "").Replace("\r\n", "\n");
            var main = MainWindow.Instance;
            if (main != null)
            {
                string who = "[" + (list.Name ?? "").Replace("TextBox", "") + "] ";
                foreach (var l in report.Split('\n'))
                    if (l.Trim().Length > 0) main.LogDebugInfo(who + l.TrimEnd());
            }
            report = LogBox.TrimText(report.TrimEnd('\n') + "\n", LogBox.MaxLines);
            var text = list.Text;
            if (text.Length > 0 && !text.EndsWith("\n", StringComparison.Ordinal))
                text += Environment.NewLine;
            list.IsUndoEnabled = false;
            list.Text = text + Environment.NewLine + report.Replace("\n", Environment.NewLine);
            TrimReportLines(list);
            list.ScrollToEnd();
        }

        /// <summary>Report lines start with "--" or a space; files are the other lines. Drops the oldest report lines past the limit.</summary>
        private static bool IsReportLine(string l) => l.Length > 0 && (l[0] == '-' || l[0] == ' ' || l[0] == '\t');

        public static void TrimReportLines(TextBox list)
        {
            var lines = list.Text.Split(new[] { Environment.NewLine, "\n" }, StringSplitOptions.None);
            int report = lines.Count(IsReportLine);
            if (report <= LogBox.MaxLines + 100) return;
            int drop = report - LogBox.MaxLines;
            var kept = new List<string>(lines.Length);
            bool noted = false;
            foreach (var l in lines)
            {
                if (drop > 0 && IsReportLine(l)) { drop--; if (!noted) { kept.Add(LogBox.TrimmedNote); noted = true; } continue; }
                if (l == LogBox.TrimmedNote && noted) continue;
                kept.Add(l);
            }
            list.Text = string.Join(Environment.NewLine, kept);
        }

        /// <summary>
        /// The listed files for a job, with the box cleared ready for the job's report (a list of 100k files is then
        /// worked on from memory instead of being dragged along in the box).
        /// </summary>
        public static List<string> TakeFiles(TextBox list, string[] extensions)
        {
            var files = ListedFiles(list, extensions);
            if (files.Count > 0) list.Clear();
            return files;
        }

        /// <summary>
        /// For a double-click in a list: the file on the clicked line (a listed file, or the output of a
        /// "-- Success: a -> b (...)" line), or null.
        /// </summary>
        public static string FileOnClickedLine(TextBox box)
        {
            int lineIndex = box.GetLineIndexFromCharacterIndex(box.CaretIndex);
            string line = lineIndex >= 0 ? box.GetLineText(lineIndex).Trim() : "";
            int arrow = line.IndexOf(" -> ", StringComparison.Ordinal);
            if (arrow >= 0)
            {
                string rest = line.Substring(arrow + 4);
                int paren = rest.LastIndexOf(" (", StringComparison.Ordinal);
                line = (paren > 0 ? rest.Substring(0, paren) : rest).Replace(" (Renamed)", "").Trim();
            }
            return File.Exists(line) ? line : null;
        }

        /// <summary>Show a file selected in Explorer, or open a folder (created if missing).</summary>
        public static void ShowInExplorer(string file, string fallbackFolder, string toolName)
        {
            try
            {
                if (file != null)
                {
                    Process.Start("explorer.exe", $"/select,\"{file}\"");
                }
                else if (fallbackFolder != null)
                {
                    Directory.CreateDirectory(fallbackFolder);
                    Process.Start("explorer.exe", $"\"{fallbackFolder}\"");
                }
            }
            catch (Exception ex)
            {
                Main.LogDebugInfo($"{toolName}: Could not open Explorer: {ex.Message}");
            }
        }
    }
}
