using System;
using System.IO;
using System.Text;

namespace CustomLogger
{
    /// <summary>
    /// Nautilus' own log for the archive, CDS and SDAT code: logs\Nautilus2027.log beside the exe, new each time it starts. Debug lines only go to the debugger.
    /// Nothing here may ever stop the work it logs.
    /// </summary>
    public static class LoggerAccessor
    {
        private const long Biggest = 20L * 1024 * 1024;     // starts over after that
        private static readonly object Gate = new object();
        private static StreamWriter _file;

        public static void SetupLogger(string project, string folder)
        {
            try
            {
                string logs = Path.Combine(folder, "logs");
                Directory.CreateDirectory(logs);
                // when another Nautilus is writing it, this one goes without
                var stream = new FileStream(Path.Combine(logs, project + ".log"), FileMode.Create, FileAccess.Write, FileShare.Read | FileShare.Delete);
                lock (Gate) _file = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true };
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is NotSupportedException) { System.Diagnostics.Debug.WriteLine("LoggerAccessor: no log file: " + ex.Message); }
        }

        public static void LogInfo(string message, params object[] args) => Write("INFO", message, args);
        public static void LogWarn(string message, params object[] args) => Write("WARN", message, args);
        public static void LogError(string message, params object[] args) => Write("FAIL", message, args);
        public static void LogError(Exception exception) => Write("CRIT", exception?.ToString(), null);
        public static void LogDebug(string message, params object[] args) => System.Diagnostics.Debug.WriteLine(Fill(message, args));

        private static void Write(string level, string message, object[] args)
        {
            string line = $"{DateTime.UtcNow:o}\t{level}\t{Fill(message, args)}";
            System.Diagnostics.Debug.WriteLine(line);
            lock (Gate)
            {
                if (_file == null) return;
                try
                {
                    if (_file.BaseStream.Length > Biggest) _file.BaseStream.SetLength(0);
                    _file.WriteLine(line);
                }
                catch (Exception ex) when (ex is IOException || ex is ObjectDisposedException) { }
            }
        }

        /// <summary>Puts the values in the places in braces, one after the other. Without values the text stays as it is, braces and all.</summary>
        private static string Fill(string message, object[] args)
        {
            if (string.IsNullOrEmpty(message) || args == null || args.Length == 0) return message ?? "";
            var o = new StringBuilder();
            int at = 0, next = 0;
            while (next < args.Length)
            {
                int open = message.IndexOf('{', at), close = open < 0 ? -1 : message.IndexOf('}', open);
                if (close < 0) break;
                o.Append(message, at, open - at).Append(args[next++] ?? "(null)");
                at = close + 1;
            }
            return o.Append(message, at, message.Length - at).ToString();
        }
    }
}
