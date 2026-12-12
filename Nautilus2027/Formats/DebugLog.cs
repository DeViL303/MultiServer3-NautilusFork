#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

// Detailed debug log for the format tools (MDL / HKX, ANI / SKN, ATMOS / CDATA, EFX / PROBE, AGF / RIG, BNK). Written only
// when "Enable Debug Logs" is on in Settings: the main window plugs its LogDebugInfo in here at start-up (logs\debug.log).
// Everything is cheap to skip when logging is off: callers check On before building long text.
namespace Nautilus2027.Formats
{
    public static class DebugLog
    {
        /// <summary>Where lines go (the main window's LogDebugInfo); null = nowhere (the test harness, or before start-up).</summary>
        public static Action<string> Sink;
        /// <summary>Whether debug logging is switched on in Settings (read on every call, so the switch applies at once).</summary>
        public static Func<bool> IsEnabled = () => true;

        public static bool On
        {
            get
            {
                if (Sink == null) return false;
                try { return IsEnabled(); } catch { return false; }
            }
        }

        public static void Write(string tool, string message)
        {
            if (!On) return;
            try { Sink($"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{tool}] {message}"); }
            catch { /* logging must never break a conversion */ }
        }

        /// <summary>A multi-line text (an Inspect report, a result's details), one log line per text line, indented under a title.</summary>
        public static void Block(string tool, string title, string text)
        {
            if (!On || text == null) return;
            Write(tool, title);
            foreach (var line in text.Replace("\r\n", "\n").Split('\n'))
                if (line.Trim().Length > 0) Write(tool, "    " + line.TrimEnd());
        }

        public static void Lines(string tool, string title, IEnumerable<string> lines)
        {
            if (!On || lines == null) return;
            Block(tool, title, string.Join("\n", lines));
        }

        /// <summary>An exception in full: type, message, inner exceptions and the stack.</summary>
        public static void Error(string tool, string what, Exception ex)
        {
            if (!On) return;
            Block(tool, $"{what}: {ex?.GetType().Name}: {ex?.Message}", ex?.ToString());
        }

        /// <summary>Size, dates, SHA-1 and the first bytes of a file (or a folder's file count), for telling inputs and outputs apart.</summary>
        public static string FileFacts(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path)) return "(no path)";
                if (Directory.Exists(path))
                {
                    var files = Directory.GetFiles(path, "*", SearchOption.AllDirectories);
                    return $"{path}: folder, {files.Length} file(s), {files.Sum(f => new FileInfo(f).Length):N0} bytes";
                }
                if (!File.Exists(path)) return $"{path}: (does not exist)";
                var fi = new FileInfo(path);
                string sha;
                byte[] head = new byte[16];
                int n;
                using (var fs = File.OpenRead(path))
                {
                    n = fs.Read(head, 0, head.Length);
                    fs.Position = 0;
                    using (var h = SHA1.Create()) sha = Convert.ToHexString(h.ComputeHash(fs)).ToLowerInvariant();
                }
                string ascii = new string(head.Take(n).Select(b => b >= 32 && b < 127 ? (char)b : '.').ToArray());
                return $"{path}: {fi.Length:N0} bytes, modified {fi.LastWriteTime:yyyy-MM-dd HH:mm:ss}, SHA-1 {sha}, starts {Convert.ToHexString(head, 0, n).ToLowerInvariant()} \"{ascii}\"";
            }
            catch (Exception ex) { return $"{path}: (could not read: {ex.Message})"; }
        }

        /// <summary>Environment facts once per run of a tool: app version, OS, .NET, culture (number formats matter for text files).</summary>
        public static string Environment()
        {
            try
            {
                var asm = typeof(DebugLog).Assembly.GetName();
                return $"{asm.Name} {asm.Version}, {System.Runtime.InteropServices.RuntimeInformation.OSDescription}, " +
                       $".NET {System.Environment.Version}, {(System.Environment.Is64BitProcess ? "64" : "32")}-bit, culture {System.Globalization.CultureInfo.CurrentCulture.Name}, " +
                       $"{System.Environment.ProcessorCount} CPU(s), working set {System.Environment.WorkingSet / 1048576:N0} MB";
            }
            catch (Exception ex) { return "(environment unavailable: " + ex.Message + ")"; }
        }
    }
}
