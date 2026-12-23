#nullable disable
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace Nautilus2027
{
    /// <summary>
    /// Runs the jobs started from Explorer's "Nautilus Tools" menu (Nautilus2027.exe --shell &lt;entry&gt; "&lt;path&gt;", started
    /// by the launcher, ShellLauncher.cs) in the background: no Nautilus window and no questions, just the small "Please wait"
    /// box (ShellPopup.cs).
    ///
    /// Explorer starts one copy per selected item. The first becomes the worker (it owns a named mutex and listens on a named
    /// pipe); the others hand their item to it and exit at once, so 50 selected files are one batch. The worker builds the
    /// main window without showing it (its tabs do the work), runs the batch, and exits a moment after the last job (and any
    /// preview window it opened) is done. It has nothing to do with a Nautilus window the user has open.
    /// </summary>
    internal static class ShellHost
    {
        public enum Mode { Gui, Worker, HandedOver }

        private const string MutexName = @"Local\Nautilus2027.ShellWorker";
        private static string PipeName => "Nautilus2027.ShellWorker." + Environment.UserName;

        /// <summary>True in the background worker (no window is shown; prompts are answered with their default; settings aren't saved).</summary>
        public static bool IsWorker { get; private set; }

        /// <summary>The avatar to open in the Avatar tab once the window is up, or null.</summary>
        public static string AvatarToEdit { get; private set; }

        private static Mutex _mutex;
        private static volatile bool _stopping;
        private static readonly ManualResetEventSlim ServerDone = new ManualResetEventSlim(true);
        private static readonly ConcurrentQueue<(string Action, string Path)> Pending = new ConcurrentQueue<(string, string)>();
        private static DispatcherTimer _debounce, _idle;
        private static bool _running, _windowReady;

        // what the current batch did, for the popup
        private static readonly List<string> BatchMade = new List<string>();
        private static readonly List<(string File, string Sha1)> BatchHashes = new List<(string, string)>();
        private static readonly string[] CdsEncryptIds = { "cds.enc", "x.enc", "f.cdsenc", "x.slenc", "x.sldec" };   // their SHA1s go in the popup
        private static int _batchProblems, _batchJobs;

        private static string LogPath => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs", "RightClickMenu.log");

        /// <summary>
        /// Called first thing at startup with the command line. Gui: a normal start. Worker: run the job(s) in the background
        /// (the caller builds the hidden main window and then calls <see cref="WindowReady"/>). HandedOver: another copy is the
        /// worker and has the job; exit.
        /// </summary>
        public static Mode Start(string[] args)
        {
            var request = Parse(args);
            if (request == null) return Mode.Gui;
            if (string.Equals(request.Value.Action, ShellMenu.EditAvatar, StringComparison.OrdinalIgnoreCase))
            {
                AvatarToEdit = request.Value.Path;   // "Edit in Nautilus": a normal start, opened on this avatar
                return Mode.Gui;
            }

            bool owner = false;
            DateTime until = DateTime.UtcNow.AddSeconds(30);
            while (true)
            {
                if (TryOwn()) { owner = true; break; }
                if (Send(request.Value)) return Mode.HandedOver;
                if (DateTime.UtcNow > until) break;   // the worker didn't answer: do it here
                Thread.Sleep(100);
            }

            IsWorker = true;
            try
            {
                var c = (Color)ColorConverter.ConvertFromString(SettingsManager.LoadSettings().ThemeColor);
                ShellPopup.Theme = c;
            }
            catch (Exception) { }
            if (owner) StartServer();

            var action = ShellMenu.FindAction(request.Value.Action);
            ShellPopup.Working("Please wait..." + (action != null ? "  " + action.Label : ""), Path.GetFileName(request.Value.Path.TrimEnd('\\', '/')));
            Enqueue(request.Value);
            return Mode.Worker;
        }

        /// <summary>The (hidden) main window has been built: start the jobs.</summary>
        public static void WindowReady()
        {
            _windowReady = true;
            Kick();
        }

        private static (string Action, string Path)? Parse(string[] args)
        {
            if (args == null) return null;
            int i = Array.FindIndex(args, a => string.Equals(a, ShellMenu.ArgumentSwitch, StringComparison.OrdinalIgnoreCase));
            if (i < 0 || i + 2 >= args.Length) return null;
            string action = args[i + 1], path = args[i + 2];
            if (ShellMenu.FindAction(action) == null || string.IsNullOrWhiteSpace(path)) return null;
            try { path = Path.GetFullPath(path.Trim().Trim('"')); } catch (Exception) { return null; }
            return (action, path);
        }

        // ------------------------------------------------------------------ one worker at a time

        private static bool TryOwn()
        {
            var m = new Mutex(false, MutexName);
            bool got;
            try { got = m.WaitOne(0); }
            catch (AbandonedMutexException) { got = true; }   // a worker that crashed
            if (got) { _mutex = m; return true; }
            m.Dispose();
            return false;
        }

        private static void StartServer()
        {
            _stopping = false;
            ServerDone.Reset();
            new Thread(ServerLoop) { IsBackground = true, Name = "Nautilus right-click worker" }.Start();
        }

        private static void ServerLoop()
        {
            try
            {
                while (!_stopping)
                {
                    try
                    {
                        using (var server = new NamedPipeServerStream(PipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.None))
                        {
                            server.WaitForConnection();
                            using (var reader = new StreamReader(server, Encoding.UTF8))
                            {
                                string line;
                                while ((line = reader.ReadLine()) != null)
                                {
                                    int tab = line.IndexOf('\t');
                                    if (tab <= 0) continue;
                                    string action = line.Substring(0, tab), path = line.Substring(tab + 1);
                                    if (ShellMenu.FindAction(action) == null) continue;   // only our own menu entries
                                    Enqueue((action, path));
                                }
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        System.Diagnostics.Debug.WriteLine("ShellHost: pipe: " + ex.Message);
                        if (!_stopping) Thread.Sleep(200);
                    }
                }
            }
            finally { ServerDone.Set(); }
        }

        /// <summary>Stops listening: lets an item already being sent finish, then ends the pipe thread.</summary>
        private static void StopServer()
        {
            if (ServerDone.IsSet) return;
            _stopping = true;
            try
            {
                // wake WaitForConnection up with an empty connection
                using (var poke = new NamedPipeClientStream(".", PipeName, PipeDirection.Out)) poke.Connect(500);
            }
            catch (Exception) { }
            ServerDone.Wait(3000);
        }

        private static bool Send((string Action, string Path) request)
        {
            try
            {
                using (var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out))
                {
                    client.Connect(700);
                    using (var writer = new StreamWriter(client, new UTF8Encoding(false)))
                    {
                        writer.WriteLine(request.Action + "\t" + request.Path);
                        writer.Flush();
                    }
                    return true;
                }
            }
            catch (Exception) { return false; }   // not listening (yet / any more): the caller tries to become the worker
        }

        // ------------------------------------------------------------------ queue

        private static void Enqueue((string Action, string Path) request)
        {
            // the empty placeholder appears right away, before the job runs
            ShellRun.CreatePlaceholders(ShellMenu.FindAction(request.Action), request.Path);
            Pending.Enqueue(request);
            Application.Current?.Dispatcher.BeginInvoke(new Action(Kick));
        }

        /// <summary>(Re)starts the short wait that collects all items of one multi-selection before running them.</summary>
        private static void Kick()
        {
            if (_debounce == null)
            {
                _debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
                _debounce.Tick += async (s, e) =>
                {
                    _debounce.Stop();
                    await RunPending();
                };
            }
            _debounce.Stop();
            _debounce.Start();
        }

        private static async Task RunPending()
        {
            if (_running || !_windowReady) return;   // the running batch (or WindowReady) picks the rest up
            _running = true;
            _idle?.Stop();
            try
            {
                while (!Pending.IsEmpty)
                {
                    var batch = new List<(string Action, string Path)>();
                    while (Pending.TryDequeue(out var item)) batch.Add(item);

                    foreach (var group in batch.GroupBy(b => b.Action, StringComparer.OrdinalIgnoreCase))
                    {
                        var action = ShellMenu.FindAction(group.Key);
                        if (action == null) continue;
                        string[] paths = group.Select(g => g.Path)
                            .Where(p => File.Exists(p) || Directory.Exists(p))
                            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                        if (paths.Length == 0) { ShellRun.RemovePlaceholders(action.Id); continue; }
                        await RunAction(action, paths);
                    }
                }
                ShowResult();
            }
            finally
            {
                _running = false;
                if (!Pending.IsEmpty) Kick();
                StartIdleCheck();
            }
        }

        private static async Task RunAction(ShellAction action, string[] paths)
        {
            bool preview = action.Id.EndsWith(".preview", StringComparison.OrdinalIgnoreCase);
            if (preview) ShellPopup.CloseNow();   // the preview window is what the user sees
            else ShellPopup.Working("Please wait...  " + action.Label, paths.Length == 1 ? Path.GetFileName(paths[0]) : $"{paths.Length} items");
            MainWindow.Instance.LogDebugInfo($"Right-click menu: {action.Label} ({action.Id}) for {paths.Length} item(s): {string.Join(" | ", paths)}");

            ShellRun.BeginAction();
            string error = null;
            try { await action.Run(paths); }
            catch (Exception ex)
            {
                error = ex.Message;
                MainWindow.Instance.LogDebugInfo($"Right-click menu: {action.Label} failed: {ex}");
            }
            string log = ShellRun.EndAction();
            ShellRun.RemovePlaceholders(action.Id);

            // the tools write problems as "-- ERROR: ...", "--- ERROR: ...", "-- Not supported: ...", "-- CANCELLED: ..."
            int problems = log.Split('\n').Count(l =>
                l.Contains("ERROR", StringComparison.Ordinal) ||
                l.TrimStart().StartsWith("-- Not supported", StringComparison.Ordinal) ||
                l.TrimStart().StartsWith("-- CANCELLED", StringComparison.Ordinal)) + (error != null ? 1 : 0);
            if (!preview)
            {
                _batchJobs++;
                _batchProblems += problems;
                BatchMade.AddRange(ShellRun.Made);
            }
            if (CdsEncryptIds.Contains(action.Id, StringComparer.OrdinalIgnoreCase))
            {
                // the CDS encrypter logs "File: name SHA1: <sha1 of the original file>" for each file: the popup offers them to copy
                foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(log, @"File: (.+?) SHA1: ([0-9A-Fa-f]{40})"))
                {
                    var h = (m.Groups[1].Value.Trim(), m.Groups[2].Value);
                    if (!BatchHashes.Contains(h)) BatchHashes.Add(h);
                }
            }
            WriteLog(action, paths, log, error);
        }

        private static void ShowResult()
        {
            if (_batchJobs == 0)
            {
                ShellPopup.CloseNow();   // only previews: their windows are up
                return;
            }
            int made = BatchMade.Count, problems = _batchProblems;
            string first = BatchMade.FirstOrDefault();
            if (BatchHashes.Count > 0)
            {
                // CDS encryption: stay open with the original files' SHA1s
                string what = made == 1 ? "Done: saved " + Path.GetFileName(first) : $"Done: saved {made} items";
                if (problems > 0) what += $", with {problems} problem(s)";
                ShellPopup.FinishedWithHashes(what, problems > 0 ? "Click here to see the log" : "Click here to show it in Explorer",
                    problems > 0 ? LogPath : first, BatchHashes.ToList());
            }
            else if (made > 0 && problems == 0)
                ShellPopup.Finished(made == 1 ? "Done: saved " + Path.GetFileName(first) : $"Done: saved {made} items",
                    "Click to show it in Explorer", first, TimeSpan.FromSeconds(4));
            else if (made > 0)
                ShellPopup.Finished($"Saved {made} item(s), with {problems} problem(s)", "Click to see the log", LogPath, TimeSpan.FromSeconds(10));
            else
                ShellPopup.Finished("Nothing was made", problems > 0 ? "Click to see what went wrong" : "Click to see the log", LogPath, TimeSpan.FromSeconds(10));
            BatchMade.Clear();
            BatchHashes.Clear();
            _batchProblems = 0;
            _batchJobs = 0;
        }

        private static void WriteLog(ShellAction action, string[] paths, string log, string error)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(LogPath));
                var fi = new FileInfo(LogPath);
                if (fi.Exists && fi.Length > 2 * 1024 * 1024) File.Copy(LogPath, LogPath + ".old", true);
                var sb = new StringBuilder();
                sb.AppendLine($"===== {DateTime.Now:yyyy-MM-dd HH:mm:ss}  {action.Label} ({action.Id})");
                foreach (string p in paths) sb.AppendLine("  " + p);
                if (error != null) sb.AppendLine("-- ERROR: " + error);
                foreach (string m in ShellRun.Made) sb.AppendLine("-- Saved: " + m);
                sb.AppendLine(log.Trim());
                sb.AppendLine();
                if (fi.Exists && fi.Length > 2 * 1024 * 1024) File.WriteAllText(LogPath, sb.ToString());
                else File.AppendAllText(LogPath, sb.ToString());
            }
            catch (Exception) { }
        }

        // ------------------------------------------------------------------ exit when done

        private static void StartIdleCheck()
        {
            if (_idle == null)
            {
                _idle = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
                _idle.Tick += (s, e) => CheckIdle();
            }
            _idle.Start();
        }

        private static void CheckIdle()
        {
            if (_running || !Pending.IsEmpty || ShellPopup.IsOpen) return;
            // a preview window opened by a job keeps the worker alive until it is closed
            if (Application.Current.Windows.OfType<Window>().Any(w => w.IsVisible && !(w is ShellPopup))) return;
            Exit();
        }

        private static void Exit()
        {
            _idle.Stop();
            StopServer();
            if (!Pending.IsEmpty)
            {
                // something arrived while stopping: carry on
                StartServer();
                Kick();
                return;
            }
            ShellRun.RemovePlaceholders();
            // Nautilus was moved and the launcher found it here: point the menu (icon etc.) at this copy
            try { ShellMenu.RefreshIfMoved(MainWindow.Instance._settings); } catch (Exception) { }
            try { MainWindow.Instance.FlushLogBuffer(); } catch (Exception) { }   // debug log lines still waiting for their timer
            try { _mutex?.ReleaseMutex(); } catch (Exception) { }
            _mutex?.Dispose();
            Application.Current.Shutdown(0);
        }
    }
}
