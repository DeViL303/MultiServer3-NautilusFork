#nullable disable
using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace Nautilus2027
{
    /// <summary>
    /// Makes sure a Nautilus process never outlives its job (1.40).
    ///  - <see cref="Log"/>: one line per start and exit in logs\Processes.log (process id, version, what it is), so a
    ///    process seen in Task Manager can be matched to what started it.
    ///  - <see cref="ExitSoon"/>: once Nautilus is shutting down, the process is ended after a few seconds even if something
    ///    (a stuck job, a thread that never finishes) would keep it alive.
    ///  - <see cref="Track"/>: outside programs Nautilus runs (ffmpeg, unluac-cli) are put in a Windows job object that
    ///    ends them when Nautilus ends, however it ends (closed, crashed, killed).
    /// </summary>
    internal static class ProcessGuard
    {
        public static string Version
        {
            get
            {
                var v = Assembly.GetExecutingAssembly().GetName().Version;
                return v == null ? "?" : $"{v.Major}.{v.Minor}{(v.Build > 0 ? "." + v.Build : "")}";
            }
        }

        private static string LogPath => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs", "Processes.log");
        private static readonly object LogLock = new object();
        private static int _exitArmed;

        /// <summary>Adds a line to logs\Processes.log: time, process id, version, then <paramref name="what"/>. Never throws.</summary>
        public static void Log(string what)
        {
            try
            {
                lock (LogLock)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(LogPath));
                    var fi = new FileInfo(LogPath);
                    if (fi.Exists && fi.Length > 512 * 1024)
                    {
                        File.Copy(LogPath, LogPath + ".old", true);
                        File.WriteAllText(LogPath, "");
                    }
                    File.AppendAllText(LogPath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss}  pid {Environment.ProcessId}  v{Version}  {what}{Environment.NewLine}", new UTF8Encoding(false));
                }
            }
            catch (Exception) { }
        }

        /// <summary>
        /// Called when Nautilus starts shutting down: if the process is still there after <paramref name="seconds"/>, it is
        /// ended. Safe to call more than once (only the first call counts) and from any thread.
        /// </summary>
        public static void ExitSoon(string why, int seconds = 6, int code = 0)
        {
            if (Interlocked.Exchange(ref _exitArmed, 1) != 0) return;
            var t = new Thread(() =>
            {
                Thread.Sleep(seconds * 1000);
                Log($"still running {seconds} s after it was closed ({why}): ended");
                HardExit(code);
            }) { IsBackground = true, Name = "Nautilus exit guard" };
            t.Start();
        }

        /// <summary>
        /// Ends the process now, from any thread. Environment.Exit first (it flushes and runs exit handlers); if even that
        /// hasn't ended the process within 4 s (a handler waiting on a stuck thread), the process is killed.
        /// </summary>
        public static void HardExit(int code)
        {
            KillAfter(4);
            Environment.Exit(code);
        }

        /// <summary>Kills the process after <paramref name="seconds"/> unless it has ended by then. Any thread.</summary>
        public static void KillAfter(int seconds)
        {
            try
            {
                new Thread(() =>
                {
                    Thread.Sleep(seconds * 1000);
                    try { Process.GetCurrentProcess().Kill(); } catch (Exception) { }
                }) { IsBackground = true, Name = "Nautilus kill guard" }.Start();
            }
            catch (Exception) { }
        }

        // ------------------------------------------------------------------ outside programs end with Nautilus

        private static IntPtr _job;
        private static readonly object JobLock = new object();

        /// <summary>Puts a program Nautilus started in the job that ends it when Nautilus ends. Never throws.</summary>
        public static void Track(Process p)
        {
            if (p == null || !OperatingSystem.IsWindows()) return;
            try
            {
                lock (JobLock)
                {
                    if (_job == IntPtr.Zero)
                    {
                        IntPtr job = CreateJobObject(IntPtr.Zero, null);
                        if (job == IntPtr.Zero) return;
                        var info = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION();
                        info.BasicLimitInformation.LimitFlags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE;
                        int size = Marshal.SizeOf<JOBOBJECT_EXTENDED_LIMIT_INFORMATION>();
                        IntPtr mem = Marshal.AllocHGlobal(size);
                        try
                        {
                            Marshal.StructureToPtr(info, mem, false);
                            if (!SetInformationJobObject(job, JobObjectExtendedLimitInformation, mem, (uint)size)) { CloseHandle(job); return; }
                        }
                        finally { Marshal.FreeHGlobal(mem); }
                        _job = job;   // never closed: Windows closes it when Nautilus ends, which ends the programs in it
                    }
                    AssignProcessToJobObject(_job, p.Handle);
                }
            }
            catch (Exception) { }
        }

        /// <summary>Starts a program with <see cref="Process.Start(ProcessStartInfo)"/> and tracks it.</summary>
        public static Process Start(ProcessStartInfo psi)
        {
            var p = Process.Start(psi);
            Track(p);
            return p;
        }

        private const int JobObjectExtendedLimitInformation = 9;
        private const uint JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE = 0x2000;

        [StructLayout(LayoutKind.Sequential)]
        private struct JOBOBJECT_BASIC_LIMIT_INFORMATION
        {
            public long PerProcessUserTimeLimit;
            public long PerJobUserTimeLimit;
            public uint LimitFlags;
            public UIntPtr MinimumWorkingSetSize;
            public UIntPtr MaximumWorkingSetSize;
            public uint ActiveProcessLimit;
            public UIntPtr Affinity;
            public uint PriorityClass;
            public uint SchedulingClass;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct IO_COUNTERS
        {
            public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount, ReadTransferCount, WriteTransferCount, OtherTransferCount;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
        {
            public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation;
            public IO_COUNTERS IoInfo;
            public UIntPtr ProcessMemoryLimit;
            public UIntPtr JobMemoryLimit;
            public UIntPtr PeakProcessMemoryUsed;
            public UIntPtr PeakJobMemoryUsed;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateJobObject(IntPtr attributes, string name);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetInformationJobObject(IntPtr job, int infoClass, IntPtr info, uint length);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr handle);
    }
}
