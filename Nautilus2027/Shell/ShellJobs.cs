#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Nautilus2027.Formats;

namespace Nautilus2027
{
    /// <summary>
    /// What each "Nautilus Tools" right-click entry does. Each one drives the tab that already does the work (so the tab's
    /// options and checks are used exactly as from the window; in a background job the window is never shown) with the
    /// output going next to the input (ShellRun.cs).
    /// </summary>
    internal static class ShellJobs
    {
        private static MainWindow W => MainWindow.Instance;

        public static readonly string[] ArchiveExtensions = { ".bar", ".sdat", ".sharc" };

        // ------------------------------------------------------------------ BAR / SDAT / SHARC

        /// <summary>
        /// Extract Here: each archive (or each archive found in the selected folders) into a folder named like it, next to it.
        /// The mapper tries normal mapping, then the COREDATA file names, then a guessed UUID, on whatever is still unmapped
        /// (v1.38: one mode; no Coredata Mode entry).
        /// </summary>
        public static Task Extract(string[] items) => ExtractArchives(items, null);

        /// <summary>Extract to...: asks for a folder once, then extracts each archive into a folder named like it there.</summary>
        public static async Task ExtractTo(string[] items)
        {
            var tab = W.ArchiveToolTabView;
            var archives = ShellRun.Expand(items, ArchiveExtensions);
            if (archives.Count == 0)
            {
                ShellRun.Note(tab.ArchiveUnpackerTextBox, "-- Right-click: no BAR / SDAT / SHARC files found.");
                return;
            }
            string dest = AskFolder("ExtractTo", archives, archives.Count == 1 ? $"Extract {Path.GetFileName(archives[0])} to" : $"Extract {archives.Count} archives to");
            if (dest == null)
            {
                ShellRun.Note(tab.ArchiveUnpackerTextBox, "-- Extract to: no folder chosen, nothing extracted.");
                return;
            }
            await ExtractArchives(archives.ToArray(), dest);
        }

        private static async Task ExtractArchives(string[] items, string destDir)
        {
            var tab = W.ArchiveToolTabView;
            var archives = ShellRun.Expand(items, ArchiveExtensions);
            if (archives.Count == 0)
            {
                ShellRun.Note(tab.ArchiveUnpackerTextBox, "-- Right-click: no BAR / SDAT / SHARC files found.");
                return;
            }
            // Repack All / Offline Mode would change what is made: off for these jobs
            var toggles = new List<(CheckBox Box, bool Value)>
            {
                (tab.CheckBoxArchiveMapperRepackAll, false),
                (tab.CheckBoxArchiveMapperOfflineMode, false),
            };
            await ShellRun.WithChecks(toggles, async () =>
            {
                foreach (string archive in archives)
                {
                    string dest = destDir ?? ShellRun.BesideInput(archive);
                    ShellRun.Progress("Extracting " + Path.GetFileName(archive) + "...");
                    await ShellRun.Staged("BAR_SDAT_SHARC", dest, async () =>
                    {
                        ShellRun.SetList(tab.ArchiveUnpackerTextBox, new[] { archive });
                        await tab.ArchiveUnpackerExecuteButtonClickAsync();
                    }, staging => ShellRun.MoveOutExtracted(staging, dest, archive), tab.ArchiveUnpackerTextBox);
                }
            });
        }

        // the last folder chosen for Extract to...: a selection Explorer hands over in parts is asked about once
        private static (string Kind, string Folder, DateTime When) _lastPick;

        /// <summary>
        /// Asks where to extract to (Windows' folder picker, opening in the first item's folder); null when cancelled. The
        /// "Please wait" box steps aside while it is open.
        /// </summary>
        private static string AskFolder(string kind, IList<string> items, string title)
        {
            if (_lastPick.Kind == kind && DateTime.Now - _lastPick.When < TimeSpan.FromSeconds(5) && Directory.Exists(_lastPick.Folder))
                return _lastPick.Folder;
            bool popup = ShellPopup.IsOpen;
            if (popup) ShellPopup.CloseNow();
            var dialog = new Ookii.Dialogs.Wpf.VistaFolderBrowserDialog { Description = title, UseDescriptionForTitle = true };
            string start = ShellRun.BesideInput(items[0]);
            if (Directory.Exists(start)) dialog.SelectedPath = Path.TrimEndingDirectorySeparator(start) + Path.DirectorySeparatorChar;
            bool ok = (W != null && W.IsVisible ? dialog.ShowDialog(W) : dialog.ShowDialog()) == true && !string.IsNullOrEmpty(dialog.SelectedPath);
            if (popup) ShellPopup.Working("Please wait...  " + title, items.Count == 1 ? Path.GetFileName(items[0]) : $"{items.Count} items");
            if (!ok) return null;
            _lastPick = (kind, dialog.SelectedPath, DateTime.Now);
            return dialog.SelectedPath;
        }

        /// <summary>Create an archive of the given type from each folder, next to the folder (folder name + extension).</summary>
        public static async Task Create(string[] items, ArchiveTypeSetting type)
        {
            var tab = W.ArchiveToolTabView;
            var folders = items.Where(Directory.Exists).ToList();
            if (folders.Count == 0)
            {
                ShellRun.Note(tab.ArchiveCreatorTextBox, "-- Right-click: no folders to pack.");
                return;
            }
            RadioButton wanted = type switch
            {
                ArchiveTypeSetting.BAR => tab.RadioButtonArchiveCreatorBAR,
                ArchiveTypeSetting.BAR_S => tab.RadioButtonArchiveCreatorBAR_S,
                ArchiveTypeSetting.SDAT => tab.RadioButtonArchiveCreatorSDAT,
                ArchiveTypeSetting.SDAT_SHARC => tab.RadioButtonArchiveCreatorSDAT_SHARC,
                ArchiveTypeSetting.CORE_SHARC => tab.RadioButtonArchiveCreatorCORE_SHARC,
                _ => tab.RadioButtonArchiveCreatorCONFIG_SHARC,
            };
            var previous = new[]
            {
                tab.RadioButtonArchiveCreatorBAR, tab.RadioButtonArchiveCreatorBAR_S, tab.RadioButtonArchiveCreatorSDAT,
                tab.RadioButtonArchiveCreatorSDAT_SHARC, tab.RadioButtonArchiveCreatorCORE_SHARC, tab.RadioButtonArchiveCreatorCONFIG_SHARC,
            }.FirstOrDefault(r => r.IsChecked == true);

            // the archive is named after its folder and goes next to it: no CDN / USRDIR renaming into sub-folders
            var toggles = new List<(CheckBox Box, bool Value)>
            {
                (tab.CheckBoxArchiveCreatorRenameCDN, false),
                (tab.CheckBoxArchiveCreatorRenameLocal, false),
            };
            // right-click archives always get timestamp FFFFFFFF (the Timestamp field and timestamp.txt files are left alone)
            tab.ForcedTimestamp = -1;
            try
            {
                await ShellRun.WithRadio(wanted, previous, () => ShellRun.WithChecks(toggles, async () =>
                {
                    foreach (string folder in folders)
                    {
                        string full = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                        string parent = Path.GetDirectoryName(full);
                        if (string.IsNullOrEmpty(parent))
                        {
                            ShellRun.Note(tab.ArchiveCreatorTextBox, $"-- ERROR: can't make an archive of a whole drive ({full}).");
                            continue;
                        }
                        ShellRun.SetList(tab.ArchiveCreatorTextBox, new[] { $"-- Right-click: creating {type} from {full} (timestamp FFFFFFFF)" });
                        await ShellRun.Staged("BAR_SDAT_SHARC", parent,
                            async () => await tab.CreateArchiveAsync(new[] { full + Path.DirectorySeparatorChar }, type),
                            staging => ShellRun.MoveOut(staging, parent, new[] { full }, null), tab.ArchiveCreatorTextBox);
                    }
                }));
            }
            finally { tab.ForcedTimestamp = null; }
        }

        // ------------------------------------------------------------------ converters (MDL, HKX, ANI, SKN, ATMOS, CDATA, EFX, PROBE, AGF, RIG)

        /// <summary>
        /// Runs a converter tab on the files, once per folder they are in, with its output going to that folder's staging
        /// folder (the tab's convert method asks ShellRun.OutputFor) and then next to the inputs.
        /// </summary>
        private static async Task ConvertWith(string[] items, TextBox list, string[] extensions, DependencyObject tab, string group, string target, Func<Task> run)
        {
            var files = ShellRun.Expand(items, extensions);
            if (files.Count == 0)
            {
                ShellRun.Note(list, "-- ERROR: none of the selected files can be converted here.");
                return;
            }
            await ShellRun.WithRadio(tab, group, target, async () =>
            {
                foreach (var folder in ShellRun.ByFolder(files))
                {
                    var groupFiles = folder.ToList();
                    await ShellRun.Staged(null, folder.Key, async () =>
                    {
                        ShellRun.SetList(list, groupFiles);
                        await run();
                    }, staging => ShellRun.MoveOut(staging, folder.Key, groupFiles, null), list);
                }
            });
        }

        public static Task ModelTo(string[] f, string target)
        {
            var t = W.ModelToolTabView;
            return ConvertWith(f, t.MDLToolTextBox, ModelConverter.ModelExtensions, t, "ModelTarget", target, () => t.ModelConvertButton_ClickAsync(true));
        }

        /// <summary>Models with their own skeleton (SKN) and animations (ANI), as "Convert it completely" in the window.</summary>
        public static Task ModelWithBones(string[] f)
        {
            var t = W.ModelToolTabView;
            return ConvertWith(f, t.MDLToolTextBox, new[] { ".glb", ".gltf", ".fbx" }, t, "ModelTarget", "MDL", () => t.ModelConvertButton_ClickAsync(true, true));
        }

        /// <summary>The rig editor for each model, one after the other: for a full body suit, or for an MDL on the avatar's skeleton next to the model.</summary>
        public static async Task RigModel(string[] items, bool suit)
        {
            var t = W.ModelToolTabView; var list = t.MDLToolTextBox;
            foreach (string file in ShellRun.Expand(items, ".glb", ".gltf", ".fbx", ".obj"))
            {
                string folder = ShellRun.BesideInput(file);
                ShellRun.SetList(list, new[] { file });
                var job = await t.RigAsync(file, suit);
                if (job == null) continue;          // closed
                if (job.Suit != null) { ShellRun.Made.Add(job.Suit); ShellRun.Note(list, "-- Saved: " + job.Suit); continue; }
                await ShellRun.Staged(null, folder, () => t.RigConvertAsync(file, job, ShellRun.OutputFor(file)), staging => ShellRun.MoveOut(staging, folder, new[] { file }, null), list);
            }
        }

        public static Task CollisionTo(string[] f, string target)
        {
            var t = W.ModelToolTabView;
            return ConvertWith(f, t.HKXToolTextBox, ModelConverter.CollisionExtensions, t, "CollisionTarget", target, () => t.CollisionConvertButton_ClickAsync(true));
        }

        public static Task AnimationTo(string[] f, string target)
        {
            var t = W.AnimationToolTabView;
            return ConvertWith(f, t.ANIToolTextBox, AnimationConverter.AnimationExtensions, t, "AnimationTarget", target, () => t.AnimationConvertButton_ClickAsync(true));
        }

        public static Task SkeletonTo(string[] f, string target)
        {
            var t = W.AnimationToolTabView;
            return ConvertWith(f, t.SKNToolTextBox, AnimationConverter.SkeletonExtensions, t, "SkeletonTarget", target, () => t.SkeletonConvertButton_ClickAsync(true));
        }

        public static Task AtmosTo(string[] f, string target)
        {
            var t = W.AtmosEffectsTabView;
            return ConvertWith(f, t.ATMOSToolTextBox, AtmosEfxConverter.AtmosExtensions, t, "AtmosTarget", target, () => t.AtmosConvertButton_ClickAsync(true));
        }

        public static Task CdataTo(string[] f, string target)
        {
            var t = W.AtmosEffectsTabView;
            return ConvertWith(f, t.CDATAToolTextBox, AtmosEfxConverter.CdataExtensions, t, "CdataTarget", target, () => t.CdataConvertButton_ClickAsync(true));
        }

        public static Task EfxTo(string[] f, string target)
        {
            var t = W.EfxProbeTabView;
            return ConvertWith(f, t.EFXToolTextBox, AtmosEfxConverter.EfxExtensions, t, "EfxTarget", target, () => t.EfxConvertButton_ClickAsync(true));
        }

        public static Task ProbeTo(string[] f, string target)
        {
            var t = W.EfxProbeTabView;
            return ConvertWith(f, t.PROBEToolTextBox, AtmosEfxConverter.ProbeExtensions, t, "ProbeTarget", target, () => t.ProbeConvertButton_ClickAsync(true));
        }

        public static Task AgfTo(string[] f, string target)
        {
            var t = W.AgfRigTabView;
            return ConvertWith(f, t.AGFToolTextBox, AgfRigConverter.AgfExtensions, t, "AgfTarget", target, () => t.AgfConvertButton_ClickAsync(true));
        }

        public static Task RigTo(string[] f, string target)
        {
            var t = W.AgfRigTabView;
            return ConvertWith(f, t.RIGToolTextBox, AgfRigConverter.RigExtensions, t, "RigTarget", target, () => t.RigConvertButton_ClickAsync(true));
        }

        /// <summary>Avatars to JSON / AVTR / the 1.40 layout / face only / outfit only, next to the input.</summary>
        public static async Task AvatarTo(string[] items, string target)
        {
            var log = W.AvatarTabView.AvatarToolTextBox;
            var files = ShellRun.Expand(items, target == "AVTR" ? ".json" : ".avtr");
            if (files.Count == 0)
            {
                ShellRun.Note(log, "-- ERROR: none of the selected files is an avatar.");
                return;
            }
            foreach (var folder in ShellRun.ByFolder(files))
            {
                var groupFiles = folder.ToList();
                await ShellRun.Staged(null, folder.Key, async () =>
                {
                    ShellRun.SetList(log, groupFiles);
                    foreach (string file in groupFiles)
                    {
                        string output = ShellRun.OutputFor(file);
                        try
                        {
                            await Task.Run(() => AvatarTab.Convert(file, target, output));
                            ShellRun.Note(log, $"-- {Path.GetFileName(file)}: done");
                        }
                        catch (Exception ex) { ShellRun.Note(log, $"-- ERROR: {Path.GetFileName(file)}: {ex.Message}"); }
                    }
                }, staging => ShellRun.MoveOut(staging, folder.Key, groupFiles, null), log);
            }
        }

        // ------------------------------------------------------------------ previews (open the tab's preview window for the files)

        private static Task Preview(string[] items, TextBox list, string[] extensions, Action<object, RoutedEventArgs> open)
        {
            var files = ShellRun.Expand(items, extensions);
            if (files.Count == 0) return Task.CompletedTask;
            ShellRun.SetList(list, files);
            open(null, new RoutedEventArgs());
            return Task.CompletedTask;
        }

        public static Task PreviewModel(string[] f) { var t = W.ModelToolTabView; return Preview(f, t.MDLToolTextBox, ModelConverter.ModelExtensions, t.ModelPreviewButton_Click); }
        public static Task PreviewCollision(string[] f) { var t = W.ModelToolTabView; return Preview(f, t.HKXToolTextBox, ModelConverter.CollisionExtensions, t.CollisionPreviewButton_Click); }
        public static Task PreviewAnimation(string[] f) { var t = W.AnimationToolTabView; return Preview(f, t.ANIToolTextBox, AnimationConverter.AnimationExtensions, t.AnimationPreviewButton_Click); }
        public static Task PreviewSkeleton(string[] f) { var t = W.AnimationToolTabView; return Preview(f, t.SKNToolTextBox, AnimationConverter.SkeletonExtensions, t.SkeletonPreviewButton_Click); }
        public static Task PreviewAtmos(string[] f) { var t = W.AtmosEffectsTabView; return Preview(f, t.ATMOSToolTextBox, AtmosEfxConverter.AtmosExtensions, t.AtmosPreviewButton_Click); }
        public static Task PreviewCdata(string[] f) { var t = W.AtmosEffectsTabView; return Preview(f, t.CDATAToolTextBox, AtmosEfxConverter.CdataExtensions, t.CdataPreviewButton_Click); }
        public static Task PreviewEfx(string[] f) { var t = W.EfxProbeTabView; return Preview(f, t.EFXToolTextBox, AtmosEfxConverter.EfxExtensions, t.EfxPreviewButton_Click); }
        public static Task PreviewProbe(string[] f) { var t = W.EfxProbeTabView; return Preview(f, t.PROBEToolTextBox, AtmosEfxConverter.ProbeExtensions, t.ProbePreviewButton_Click); }
        public static Task PreviewAgf(string[] f) { var t = W.AgfRigTabView; return Preview(f, t.AGFToolTextBox, AgfRigConverter.AgfExtensions, t.AgfPreviewButton_Click); }
        public static Task PreviewBank(string[] f) { var t = W.SoundbankTabView; return Preview(f, t.SoundbankUnpackerTextBox, new[] { ".bnk", ".smt" }, t.SoundbankPreviewButtonClick); }

        // ------------------------------------------------------------------ soundbanks

        /// <summary>Extract Here: each BNK / SMT into a folder named like it (" (1)"... when taken), next to it.</summary>
        public static Task ExtractBank(string[] items) => ExtractBanks(items, null);

        /// <summary>Extract to...: asks for a folder once, then extracts each BNK / SMT into a folder named like it there.</summary>
        public static async Task ExtractBankTo(string[] items)
        {
            var t = W.SoundbankTabView;
            var files = ShellRun.Expand(items, ".bnk", ".smt");
            if (files.Count == 0) return;
            string dest = AskFolder("ExtractBankTo", files, files.Count == 1 ? $"Extract {Path.GetFileName(files[0])} to" : $"Extract {files.Count} soundbanks to");
            if (dest == null)
            {
                ShellRun.Note(t.SoundbankUnpackerTextBox, "-- Extract to: no folder chosen, nothing extracted.");
                return;
            }
            await ExtractBanks(files.ToArray(), dest);
        }

        private static async Task ExtractBanks(string[] items, string destDir)
        {
            var t = W.SoundbankTabView;
            var files = ShellRun.Expand(items, ".bnk", ".smt");
            if (files.Count == 0) return;
            foreach (string file in files)
            {
                string dest = destDir ?? ShellRun.BesideInput(file);
                ShellRun.Progress("Extracting " + Path.GetFileName(file) + "...");
                await ShellRun.Staged(null, dest, async () =>
                {
                    ShellRun.SetList(t.SoundbankUnpackerTextBox, new[] { file });
                    await t.SoundbankUnpackButtonClickAsync(true);
                }, staging => ShellRun.MoveOutAsFolder(dest, ShellRun.ExtractedName(file), Directory.GetDirectories(staging), Directory.GetFiles(staging)),
                t.SoundbankUnpackerTextBox);
            }
        }

        /// <summary>
        /// Pack soundbanks: a selected .bnk.json packs next to itself; a selected folder packs the unpacked bank(s) in it next to
        /// the folder, or, when it holds no .bnk.json, makes a new bank from the sound files in it, next to the folder.
        /// </summary>
        public static async Task PackBank(string[] items)
        {
            var t = W.SoundbankTabView;
            var byOutput = new List<(string Dir, List<string> Lists, string Input)>();
            foreach (string item in items)
            {
                if (File.Exists(item) && item.EndsWith(".bnk.json", StringComparison.OrdinalIgnoreCase))
                {
                    string full = Path.GetFullPath(item);
                    byOutput.Add((ShellRun.BesideInput(full), new List<string> { full }, full));
                }
                else if (Directory.Exists(item))
                {
                    string parent = ShellRun.BesideInput(item);
                    var found = ShellRun.Expand(new[] { item }, ".bnk.json");
                    if (found.Count > 0)
                    {
                        byOutput.Add((parent, found, item));
                        continue;
                    }
                    var audio = ShellRun.Expand(new[] { item }, ".wav", ".flac", ".mp3").Where(BnkConverter.IsAudioFile).ToList();
                    if (audio.Count == 0)
                    {
                        ShellRun.Note(t.SoundbankPackerTextBox, $"-- ERROR: no .bnk.json or sound files in {item}");
                        continue;
                    }
                    ShellRun.SetList(t.SoundbankPackerTextBox, new[] { $"-- Right-click: new soundbank from {item}" });
                    await ShellRun.Staged(null, parent,
                        () => t.CreateBanksFromAudio(audio, ShellRun.OutputForDir(parent)),
                        staging => ShellRun.MoveOut(staging, parent, new[] { item }, null), t.SoundbankPackerTextBox);
                }
            }
            foreach (var job in byOutput)
            {
                await ShellRun.Staged(null, job.Dir, async () =>
                {
                    ShellRun.SetList(t.SoundbankPackerTextBox, job.Lists);
                    await t.SoundbankPackButtonClickAsync(f => ShellRun.OutputForDir(job.Dir));
                }, staging => ShellRun.MoveOut(staging, job.Dir, new[] { job.Input }, null), t.SoundbankPackerTextBox);
            }
        }

        /// <summary>A new soundbank from WAV / FLAC / MP3 files, next to the first file.</summary>
        public static async Task NewBank(string[] items)
        {
            var t = W.SoundbankTabView;
            var audio = ShellRun.Expand(items, ".wav", ".flac", ".mp3").Where(BnkConverter.IsAudioFile).ToList();
            if (audio.Count == 0) return;
            string dir = ShellRun.BesideInput(audio[0]);
            ShellRun.SetList(t.SoundbankPackerTextBox, new[] { $"-- Right-click: new soundbank from {audio.Count} sound file(s)" });
            await ShellRun.Staged(null, dir,
                () => t.CreateBanksFromAudio(audio, ShellRun.OutputForDir(dir)),
                staging => ShellRun.MoveOut(staging, dir, audio, null), t.SoundbankPackerTextBox);
        }

        // ------------------------------------------------------------------ LUA / LUAC, HCDB / SQL, CDS (tools that write to their Output folder)

        /// <summary>Runs a tool once per folder of inputs, staged beside them (ShellRun.Staged), outputs moved next to the inputs.</summary>
        private static async Task StagedPerFolder(string tabKey, List<string> files, TextBox list, Func<Task> run, string clashSuffix, string kinds)
        {
            if (files.Count == 0)
            {
                ShellRun.Note(list, $"-- ERROR: no {kinds} files found.");
                return;
            }
            foreach (var folder in ShellRun.ByFolder(files))
            {
                var group = folder.ToList();
                await ShellRun.Staged(tabKey, folder.Key, async () =>
                {
                    ShellRun.SetList(list, group);
                    await run();
                }, staging => ShellRun.MoveOut(staging, folder.Key, group, clashSuffix), list);
            }
        }

        public static Task CompileLua(string[] items)
        {
            var t = W.LuaToolTabView;
            var files = ShellRun.Expand(items, ".lua");
            // "Parse only" makes no files: off for these jobs
            return ShellRun.WithChecks(new List<(CheckBox Box, bool Value)> { (t.CheckBoxParseOnly, false) },
                () => StagedPerFolder("LUA_LUAC", files, t.LUACompilerTextBox, t.LUACompilerExecuteButtonClickAsync, null, "LUA"));
        }

        public static Task DecompileLuac(string[] items)
        {
            var t = W.LuaToolTabView;
            return StagedPerFolder("LUA_LUAC", ShellRun.Expand(items, ".luac"), t.LUACDecompilerTextBox, t.LUACDecompilerExecuteButtonClickAsync, null, "LUAC");
        }

        public static Task HcdbToSql(string[] items)
        {
            var t = W.HcdbToolTabView;
            return StagedPerFolder("HCDB_SQL", ShellRun.Expand(items, ".hcdb"), t.HCDBDecrypterTextBox, t.HCDBDecrypterExecuteButtonClickAsync, null, "HCDB");
        }

        public static Task SqlToHcdb(string[] items)
        {
            var t = W.HcdbToolTabView;
            return StagedPerFolder("HCDB_SQL", ShellRun.Expand(items, ".sql"), t.HCDBEncrypterTextBox, t.HCDBEncrypterExecuteButtonClickAsync, null, "SQL");
        }

        // ------------------------------------------------------------------ scene lists (SceneList.xml)

        /// <summary>
        /// True when the file starts like text XML ('&lt;' after an optional byte-order mark and spaces): not encrypted.
        /// Same test as the Windows 11 menu's (ShellExt\NautilusShellExt.cpp, LooksPlain).
        /// </summary>
        public static bool IsPlainXml(string path, out string head)
        {
            head = "";
            byte[] buf = new byte[4096];
            int n;
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                n = fs.Read(buf, 0, buf.Length);
            int i = 0;
            if (n >= 2 && ((buf[0] == 0xFF && buf[1] == 0xFE) || (buf[0] == 0xFE && buf[1] == 0xFF)))
            {
                head = System.Text.Encoding.Unicode.GetString(buf, 0, n);
                return true;   // UTF-16 text
            }
            if (n >= 3 && buf[0] == 0xEF && buf[1] == 0xBB && buf[2] == 0xBF) i = 3;
            while (i < n && (buf[i] == ' ' || buf[i] == '\t' || buf[i] == '\r' || buf[i] == '\n')) i++;
            head = System.Text.Encoding.UTF8.GetString(buf, 0, n);
            return i < n && buf[i] == '<';
        }

        /// <summary>
        /// Encrypts a scene list as Home expects it (CDS, keyed by the plain file's SHA1, like the Scene List tab's "Encrypt"),
        /// next to it as NAME_encrypted.xml. The SHA1 (for the TSS) is shown in the popup to copy.
        /// </summary>
        public static async Task SceneListEncrypt(string[] items)
        {
            var log = W.CdsToolTabView.CDSEncrypterTextBox;
            var files = ShellRun.Expand(items, ".xml");
            ShellRun.SetList(log, new[] { "-- Right-click: encrypt scene list" });
            foreach (var folder in ShellRun.ByFolder(files))
            {
                var group = folder.ToList();
                await ShellRun.Staged(null, folder.Key, async () =>
                {
                    foreach (string file in group)
                    {
                        string name = Path.GetFileName(file);
                        if (!IsPlainXml(file, out string head))
                        {
                            ShellRun.Note(log, $"-- ERROR: {name} is already encrypted (use Decrypt SceneList).");
                            continue;
                        }
                        if (head.IndexOf("<SCENELIST", StringComparison.OrdinalIgnoreCase) < 0)
                            ShellRun.Note(log, $"-- Note: {name} doesn't look like a scene list (no <SCENELIST>), encrypting it anyway.");
                        byte[] plain = await File.ReadAllBytesAsync(file);
                        string sha1 = Sha1Hex(plain);
                        byte[] encrypted = await Task.Run(() => HomeTools.CDS.CDSProcess.CDSEncrypt_Decrypt(plain, sha1.Substring(0, 16), (ushort)CdnMode.RETAIL));
                        if (encrypted == null)
                        {
                            ShellRun.Note(log, $"-- ERROR: encrypting {name} failed.");
                            continue;
                        }
                        // same name as the input in the staging folder: it comes out as NAME_encrypted.xml
                        await File.WriteAllBytesAsync(Path.Combine(ShellRun.OutputForDir(folder.Key), name), encrypted);
                        ShellRun.Note(log, $"CDS: Success scene list encrypted for {name}");
                        ShellRun.Note(log, $"File: {name} SHA1: {sha1}");
                    }
                }, staging => ShellRun.MoveOut(staging, folder.Key, group, "_encrypted"), log);
            }
        }

        /// <summary>
        /// Decrypts an encrypted scene list next to it as NAME_decrypted.xml. Scene lists carry no SHA1, so this searches
        /// for the key itself. The decrypted file's SHA1 (for the TSS) is shown in the popup to copy.
        /// </summary>
        public static async Task SceneListDecrypt(string[] items)
        {
            var log = W.CdsToolTabView.CDSDecrypterTextBox;
            var files = ShellRun.Expand(items, ".xml");
            ShellRun.SetList(log, new[] { "-- Right-click: decrypt scene list" });
            foreach (var folder in ShellRun.ByFolder(files))
            {
                var group = folder.ToList();
                await ShellRun.Staged(null, folder.Key, async () =>
                {
                    foreach (string file in group)
                    {
                        string name = Path.GetFileName(file);
                        if (IsPlainXml(file, out _))
                        {
                            ShellRun.Note(log, $"-- ERROR: {name} isn't encrypted (use Create Encrypted SceneList).");
                            continue;
                        }
                        byte[] encrypted = await File.ReadAllBytesAsync(file);
                        byte[] plain = await Task.Run(() => new HomeTools.CDS.BruteforceProcess(encrypted).StartBruteForce((ushort)CdnMode.RETAIL));
                        string tmp = Path.Combine(ShellRun.OutputForDir(folder.Key), name);
                        if (plain != null) await File.WriteAllBytesAsync(tmp, plain);
                        if (plain == null || !IsPlainXml(tmp, out _))
                        {
                            if (File.Exists(tmp)) File.Delete(tmp);
                            ShellRun.Note(log, $"-- ERROR: decrypting {name} failed: it doesn't seem to be an encrypted scene list.");
                            continue;
                        }
                        ShellRun.Note(log, $"CDS: Success scene list decrypted for {name}");
                        ShellRun.Note(log, $"File: {Path.GetFileNameWithoutExtension(name)}_decrypted.xml SHA1: {Sha1Hex(plain)}");
                    }
                }, staging => ShellRun.MoveOut(staging, folder.Key, group, "_decrypted"), log);
            }
        }

        private static string Sha1Hex(byte[] data)
        {
            using (var sha1 = System.Security.Cryptography.SHA1.Create())
                return BitConverter.ToString(sha1.ComputeHash(data)).Replace("-", "").ToLowerInvariant();
        }

        public static Task CdsEncrypt(string[] items) => Cds(items, true);
        public static Task CdsDecrypt(string[] items) => Cds(items, false);

        private static Task Cds(string[] items, bool encrypt)
        {
            var t = W.CdsToolTabView;
            var files = ShellRun.Expand(items, ".sdc", ".odc", ".xml");
            // output keeps the input's name, so it gets _encrypted / _decrypted added rather than replacing the input;
            // "Rename for CDN" (sub-folders) is off for these jobs
            return ShellRun.WithChecks(new List<(CheckBox Box, bool Value)> { (t.CDSRenameForCDNCheckBox, false) }, () => encrypt
                ? StagedPerFolder("CDS", files, t.CDSEncrypterTextBox, t.CDSEncrypterExecuteButtonClickAsync, "_encrypted", "SDC / ODC / XML")
                : StagedPerFolder("CDS", files, t.CDSDecrypterTextBox, t.CDSDecrypterExecuteButtonClickAsync, "_decrypted", "SDC / ODC / XML"));
        }
    }
}
