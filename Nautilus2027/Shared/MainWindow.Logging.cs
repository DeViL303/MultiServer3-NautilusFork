using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace Nautilus2027
{
    // Debug log buffering and LogDebugInfo.
    public partial class MainWindow
    {
        private List<string> logBuffer = new List<string>();
        internal string logFilePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs\\debug.log");
        private System.Threading.Timer logFlushTimer;
        private readonly object logLock = new object();

        internal void FlushLogBuffer()
        {
            lock (logLock)
            {
                if (logBuffer.Count > 0)
                {
                    // the logs folder isn't shipped: without it every line was silently lost
                    string logDir = Path.GetDirectoryName(logFilePath);
                    // a right-click background job and an open Nautilus window can write at the same time: share the file, and
                    // try again for a moment when the other one has it
                    for (int attempt = 0; attempt < 10; attempt++)
                    {
                        try
                        {
                            if (!string.IsNullOrEmpty(logDir)) Directory.CreateDirectory(logDir);
                            using (var fs = new FileStream(logFilePath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
                            using (var sw = new StreamWriter(fs))
                            {
                                foreach (var message in logBuffer)
                                {
                                    sw.WriteLine(message);
                                }
                            }
                            break;
                        }
                        catch (IOException) when (attempt < 9)
                        {
                            Thread.Sleep(50);
                        }
                        catch (Exception ex)
                        {
                            System.Diagnostics.Debug.WriteLine("Error writing to log file: " + ex.Message);
                            break;
                        }
                    }
                    logBuffer.Clear();
                }
                logFlushTimer.Change(Timeout.Infinite, Timeout.Infinite); // Stop the timer
            }
        }

        public void LogDebugInfo(string message)
        {
            if (_settings.SaveDebugLogToggle == SaveDebugLog.True)
            {
                lock (logLock)
                {
                    // lines from a right-click background job are marked, so they can be told from the window's
                    logBuffer.Add(ShellHost.IsWorker ? "[Right-click] " + message : message);

                    if (logBuffer.Count >= 100) // Flush every 10 messages, adjust as needed
                    {
                        FlushLogBuffer();
                    }
                    else
                    {
                        logFlushTimer.Change(1000, Timeout.Infinite); // Reset the timer to 1 second
                    }
                }
            }
            // If SaveDebugLogToggle is False, do nothing
        }
    }
}
