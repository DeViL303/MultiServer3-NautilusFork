#nullable disable
using System;
using System.IO;
using System.Linq;

namespace Nautilus2027
{
    /// <summary>
    /// Temporary folders for jobs (right-click jobs' staging, archive copies, scratch files of the converters): always in a
    /// Temp folder next to Nautilus2027.exe (or, when that folder can't be written, %TEMP%\Nautilus2027), never next to the
    /// files being worked on. Each job deletes its own folder when it ends; folders left by a job that was killed are
    /// deleted at the next start once they are a day old. Output that couldn't be saved where it belongs is kept in
    /// Temp\Kept (never deleted by Nautilus) and the job says so.
    /// </summary>
    internal static class AppTemp
    {
        private static string _root;
        private static readonly object Gate = new object();

        /// <summary>The Temp folder (created on first use).</summary>
        public static string Root
        {
            get
            {
                lock (Gate)
                {
                    if (_root != null && Directory.Exists(_root)) return _root;
                    _root = null;
                    foreach (string candidate in new[]
                    {
                        Path.Combine(AppContext.BaseDirectory, "Temp"),
                        Path.Combine(Path.GetTempPath(), "Nautilus2027"),
                    })
                    {
                        try
                        {
                            Directory.CreateDirectory(candidate);
                            string probe = Path.Combine(candidate, ".write_test_" + Guid.NewGuid().ToString("N").Substring(0, 8));
                            File.WriteAllText(probe, "");
                            File.Delete(probe);
                            _root = candidate;
                            break;
                        }
                        catch (Exception) { /* read-only (Program Files...): try the next */ }
                    }
                    return _root ?? Path.GetTempPath();
                }
            }
        }

        /// <summary>Where output that couldn't be moved to its place is kept (not cleaned automatically).</summary>
        public static string KeptRoot => Path.Combine(Root, "Kept");

        /// <summary>A new, empty folder of its own: Temp\prefix_xxxxxxxx.</summary>
        public static string NewFolder(string prefix)
        {
            string dir = Path.Combine(Root, (string.IsNullOrEmpty(prefix) ? "job" : prefix) + "_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(dir);
            return dir;
        }

        /// <summary>Deletes a temp folder and everything in it (read-only files included); errors are ignored.</summary>
        public static void Delete(string dir)
        {
            if (string.IsNullOrEmpty(dir)) return;
            try
            {
                if (!Directory.Exists(dir)) return;
                foreach (string f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
                {
                    try { File.SetAttributes(f, FileAttributes.Normal); } catch (Exception) { }
                }
                Directory.Delete(dir, true);
            }
            catch (Exception ex) { MainWindow.Instance?.LogDebugInfo($"Temp: could not delete {dir}: {ex.Message}"); }
        }

        /// <summary>At start-up: deletes job folders (not Kept) a day or more old, left by jobs that never ended.</summary>
        public static void CleanStale()
        {
            try
            {
                string root = Root;
                foreach (string d in Directory.GetDirectories(root))
                {
                    if (string.Equals(Path.GetFileName(d), "Kept", StringComparison.OrdinalIgnoreCase)) continue;
                    try
                    {
                        if (DateTime.Now - Directory.GetLastWriteTime(d) > TimeSpan.FromDays(1)) Delete(d);
                    }
                    catch (Exception) { }
                }
                foreach (string f in Directory.GetFiles(root).Where(f => DateTime.Now - File.GetLastWriteTime(f) > TimeSpan.FromDays(1)))
                {
                    try { File.Delete(f); } catch (Exception) { }
                }
            }
            catch (Exception) { }
        }
    }
}
