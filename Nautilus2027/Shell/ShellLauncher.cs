#nullable disable
using System;
using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace Nautilus2027
{
    /// <summary>
    /// The small program the right-click menu actually runs: %LOCALAPPDATA%\Nautilus2027\NautilusShell.exe.
    ///
    /// It stays put when Nautilus is moved. It reads where Nautilus2027.exe is (HKCU\Software\Nautilus2027\ShellMenu,
    /// ExePath) and starts it with the job. When Nautilus isn't there any more it asks whether it has been moved and lets the
    /// user show where it is now (or remove the menu). With several items selected only the first one asks.
    ///
    /// It is built when the menu is set up, from the source below, with the C# compiler that comes with Windows' .NET
    /// Framework 4 (C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe), so there is nothing extra to ship. If that
    /// can't be done the menu runs Nautilus2027.exe directly instead (and opening Nautilus after moving it fixes the menu).
    /// </summary>
    internal static class ShellLauncher
    {
        public const string ConfigKey = @"Software\Nautilus2027\ShellMenu";
        private const string Version = "1";

        public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Nautilus2027");
        public static string ExePath => Path.Combine(Folder, "NautilusShell.exe");
        private static string VersionPath => Path.Combine(Folder, "NautilusShell.version");

        /// <summary>Records where Nautilus2027.exe is, for the launcher.</summary>
        public static void SaveNautilusPath(string exe)
        {
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(ConfigKey))
            {
                k.SetValue("ExePath", exe);
                k.DeleteValue("DeclinedUtc", false);
            }
        }

        public static string SavedNautilusPath()
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(ConfigKey))
                return k?.GetValue("ExePath") as string;
        }

        /// <summary>True when the launcher of this version is in place.</summary>
        public static bool IsCurrent()
        {
            try { return File.Exists(ExePath) && File.Exists(VersionPath) && File.ReadAllText(VersionPath).Trim() == Version; }
            catch (Exception) { return false; }
        }

        /// <summary>
        /// Builds the launcher if it isn't there (or is an older version). Returns its path, or null with
        /// <paramref name="problem"/> saying why it couldn't be built.
        /// </summary>
        public static string Ensure(out string problem)
        {
            problem = null;
            if (IsCurrent()) return ExePath;
            try
            {
                string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
                string csc = Path.Combine(windows, @"Microsoft.NET\Framework64\v4.0.30319\csc.exe");
                if (!File.Exists(csc)) csc = Path.Combine(windows, @"Microsoft.NET\Framework\v4.0.30319\csc.exe");
                if (!File.Exists(csc))
                {
                    problem = "the .NET Framework 4 C# compiler (csc.exe) wasn't found";
                    return null;
                }

                Directory.CreateDirectory(Folder);
                string src = Path.Combine(Folder, "NautilusShell.cs");
                string tmp = Path.Combine(Folder, "NautilusShell.new.exe");
                File.WriteAllText(src, Source);
                if (File.Exists(tmp)) File.Delete(tmp);

                var psi = new ProcessStartInfo(csc,
                    $"/nologo /target:winexe /optimize+ /platform:anycpu /reference:System.Windows.Forms.dll /out:\"{tmp}\" \"{src}\"")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    WorkingDirectory = Folder,
                };
                string output;
                using (var p = Process.Start(psi))
                {
                    output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
                    if (!p.WaitForExit(60000))
                    {
                        try { p.Kill(); } catch (Exception) { }
                        problem = "the C# compiler took too long";
                        return null;
                    }
                    if (p.ExitCode != 0 || !File.Exists(tmp))
                    {
                        problem = "the C# compiler failed: " + output.Trim();
                        return null;
                    }
                }

                try
                {
                    File.Copy(tmp, ExePath, true);
                    File.Delete(tmp);
                }
                catch (IOException) when (File.Exists(ExePath))
                {
                    // the old launcher is running right now: keep using it, try again next time
                    problem = null;
                    return ExePath;
                }
                File.WriteAllText(VersionPath, Version);
                try { File.Delete(src); } catch (Exception) { }
                return ExePath;
            }
            catch (Exception ex)
            {
                problem = ex.Message;
                return null;
            }
        }

        /// <summary>Removes the launcher and its settings (best effort: it may be running).</summary>
        public static void Remove()
        {
            try { Registry.CurrentUser.DeleteSubKeyTree(ConfigKey, false); } catch (Exception) { }
            foreach (string f in new[] { ExePath, VersionPath, Path.Combine(Folder, "NautilusShell.cs"), Path.Combine(Folder, "NautilusShell.new.exe") })
                try { if (File.Exists(f)) File.Delete(f); } catch (Exception) { }
            try { if (Directory.Exists(Folder) && Directory.GetFileSystemEntries(Folder).Length == 0) Directory.Delete(Folder); } catch (Exception) { }
        }

        // C# 5 / .NET Framework 4 only (that's what Windows' own compiler understands): no $"", ?. or => members.
        private const string Source = @"// NautilusShell.exe - made by Nautilus2027 for its Explorer right-click menu. Safe to delete: Nautilus rebuilds it.
using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

static class NautilusShell
{
    const string ConfigKey = @""Software\Nautilus2027\ShellMenu"";
    const string Title = ""Nautilus Tools"";

    [DllImport(""user32.dll"")] static extern bool AllowSetForegroundWindow(int processId);
    [DllImport(""user32.dll"")] static extern bool SetProcessDPIAware();
    [DllImport(""shell32.dll"")] static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);

    [STAThread]
    static int Main(string[] args)
    {
        try { SetProcessDPIAware(); } catch { }
        Application.EnableVisualStyles();

        string exe = SavedPath();
        if (string.IsNullOrEmpty(exe) || !File.Exists(exe))
        {
            exe = Locate(exe);
            if (exe == null) return 1;
        }

        var sb = new StringBuilder();
        foreach (string a in args) { if (sb.Length > 0) sb.Append(' '); sb.Append(Quote(a)); }
        try
        {
            try { AllowSetForegroundWindow(-1); } catch { }
            var psi = new ProcessStartInfo(exe, sb.ToString());
            psi.UseShellExecute = false;
            psi.WorkingDirectory = Path.GetDirectoryName(exe);
            Process.Start(psi);
            return 0;
        }
        catch (Exception ex)
        {
            MessageBox.Show(""Could not start Nautilus:\n\n"" + exe + ""\n\n"" + ex.Message, Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return 2;
        }
    }

    static string SavedPath()
    {
        using (RegistryKey k = Registry.CurrentUser.OpenSubKey(ConfigKey))
            return k == null ? null : k.GetValue(""ExePath"") as string;
    }

    // Nautilus isn't where it was: ask once (other selected items wait here and use the answer)
    static string Locate(string old)
    {
        using (var gate = new Mutex(false, @""Local\Nautilus2027.ShellLocate""))
        {
            bool held = false;
            try { held = gate.WaitOne(TimeSpan.FromMinutes(15)); }
            catch (AbandonedMutexException) { held = true; }
            try
            {
                string now = SavedPath();
                if (!string.IsNullOrEmpty(now) && File.Exists(now)) return now;   // found while we waited
                if (RecentlyDeclined()) return null;

                var answer = MessageBox.Show(
                    ""Nautilus2027.exe isn't where it was when the right-click menu was set up:\n\n"" + (old ?? ""(not recorded)"") +
                    ""\n\nHas it been moved?\n\n"" +
                    ""Yes:  show where Nautilus2027.exe is now\n"" +
                    ""No:  remove the Nautilus Tools right-click menu\n"" +
                    ""Cancel:  do nothing for now"",
                    Title, MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button1);
                if (answer == DialogResult.No) { RemoveMenu(); MarkDeclined(); return null; }
                if (answer != DialogResult.Yes) { MarkDeclined(); return null; }

                using (var dialog = new OpenFileDialog())
                {
                    dialog.Title = ""Where is Nautilus2027.exe now?"";
                    dialog.Filter = ""Nautilus (Nautilus2027.exe)|Nautilus2027.exe|Programs (*.exe)|*.exe"";
                    dialog.FileName = ""Nautilus2027.exe"";
                    dialog.CheckFileExists = true;
                    string start = ExistingParent(old);
                    if (start != null) dialog.InitialDirectory = start;
                    if (dialog.ShowDialog() != DialogResult.OK) { MarkDeclined(); return null; }
                    using (RegistryKey k = Registry.CurrentUser.CreateSubKey(ConfigKey))
                    {
                        k.SetValue(""ExePath"", dialog.FileName);
                        k.DeleteValue(""DeclinedUtc"", false);
                    }
                    return dialog.FileName;
                }
            }
            finally { if (held) gate.ReleaseMutex(); }
        }
    }

    static string ExistingParent(string path)
    {
        try
        {
            string dir = string.IsNullOrEmpty(path) ? null : Path.GetDirectoryName(path);
            while (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) dir = Path.GetDirectoryName(dir);
            return dir;
        }
        catch { return null; }
    }

    static bool RecentlyDeclined()
    {
        using (RegistryKey k = Registry.CurrentUser.OpenSubKey(ConfigKey))
        {
            long ticks;
            string v = k == null ? null : k.GetValue(""DeclinedUtc"") as string;
            return v != null && long.TryParse(v, out ticks) && DateTime.UtcNow.Ticks - ticks < TimeSpan.FromMinutes(2).Ticks;
        }
    }

    static void MarkDeclined()
    {
        try
        {
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(ConfigKey))
                k.SetValue(""DeclinedUtc"", DateTime.UtcNow.Ticks.ToString());
        }
        catch { }
    }

    // the same keys Nautilus writes: ...\shell\Nautilus2027.Tools under each file type and under Directory
    static void RemoveMenu()
    {
        try
        {
            using (RegistryKey sfa = Registry.CurrentUser.OpenSubKey(@""Software\Classes\SystemFileAssociations""))
            {
                if (sfa != null)
                    foreach (string ext in sfa.GetSubKeyNames())
                        try { Registry.CurrentUser.DeleteSubKeyTree(@""Software\Classes\SystemFileAssociations\"" + ext + @""\shell\Nautilus2027.Tools"", false); } catch { }
            }
            try { Registry.CurrentUser.DeleteSubKeyTree(@""Software\Classes\Directory\shell\Nautilus2027.Tools"", false); } catch { }
            try { SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero); } catch { }
            MessageBox.Show(""The Nautilus Tools right-click menu has been removed. Open Nautilus and use Settings to add it again."", Title,
                MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (Exception ex)
        {
            MessageBox.Show(""Could not remove the menu: "" + ex.Message, Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    // one command-line argument, quoted the way Windows programs read it back
    static string Quote(string a)
    {
        if (a.Length > 0 && a.IndexOfAny(new[] { ' ', '\t', '""' }) < 0) return a;
        var sb = new StringBuilder(""\"""");
        int slashes = 0;
        foreach (char c in a)
        {
            if (c == '\\') { slashes++; continue; }
            if (c == '""') { sb.Append('\\', slashes * 2 + 1); sb.Append('""'); slashes = 0; continue; }
            sb.Append('\\', slashes); slashes = 0;
            sb.Append(c);
        }
        sb.Append('\\', slashes * 2);
        sb.Append('""');
        return sb.ToString();
    }
}
";
    }
}
