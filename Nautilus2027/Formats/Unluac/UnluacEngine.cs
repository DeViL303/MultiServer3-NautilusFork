// Entry point of the C# unluac port: what "java -jar unluac_2023_12_24.jar file.luac" did, in process.
// Part of the C# port of unluac; see LICENSE-unluac.txt.
using System;
using System.Globalization;
using System.IO;
using System.Threading;

namespace Nautilus2027.Unluac
{
  /// <summary>
  /// Lets a decompile that is given up on (timed out or cancelled) actually stop (1.40). Every loop of the port calls
  /// <see cref="Check"/>, which throws once the run's flag is set; before, a given-up run kept a CPU core busy (and kept
  /// changing the port's shared counters) until Nautilus closed.
  /// </summary>
  internal sealed class UnluacAbortedException : Exception
  {
    public UnluacAbortedException() : base("stopped") { }
  }

  internal sealed class UnluacAbortFlag
  {
    public volatile bool Set;
  }

  internal static class UnluacAbort
  {
    [ThreadStatic] private static UnluacAbortFlag t_flag;

    internal static void Use(UnluacAbortFlag flag) { t_flag = flag; }

    internal static void Check()
    {
      var f = t_flag;
      if (f != null && f.Set) throw new UnluacAbortedException();
    }
  }

  public static class UnluacEngine
  {
    /// <summary>The unluac version this port reproduces (Main.version of the reference build).</summary>
    public const string Version = "1.2.3.530 (C# port of commit b10935c, 2023-12-24)";

    private sealed class MemoryProvider : OutputProvider
    {
      public readonly MemoryStream Bytes = new MemoryStream();
      public void print(string s) { foreach (char c in s) Bytes.WriteByte((byte)c); }
      public void print(sbyte b) { Bytes.WriteByte((byte)b); }
      public void println() { Bytes.WriteByte((byte)'\n'); }
      public void finish() { }
    }

    /// <summary>
    /// Decompiles a Lua 5.0-5.4 chunk exactly as the unluac jar does (same text; "\n" line endings).
    /// Returns null and sets <paramref name="error"/> when unluac fails, where the jar exited with status 1.
    /// Runs on its own thread with a large stack (deeply nested scripts recurse deeply) and gives up after
    /// <paramref name="timeoutMs"/>.
    /// </summary>
    public static byte[] Decompile(byte[] luac, out string error, int timeoutMs = 120000, CancellationToken cancel = default)
    {
      return Run(luac, false, out error, timeoutMs, cancel);
    }

    /// <summary>unluac --disassemble.</summary>
    public static byte[] Disassemble(byte[] luac, out string error, int timeoutMs = 120000, CancellationToken cancel = default)
    {
      return Run(luac, true, out error, timeoutMs, cancel);
    }

    private static byte[] Run(byte[] luac, bool disassemble, out string error, int timeoutMs, CancellationToken cancel)
    {
      byte[] result = null;
      string err = null;
      var abort = new UnluacAbortFlag();
      var worker = new Thread(() =>
      {
        UnluacAbort.Use(abort);
        // Java prints numbers and booleans without regard to the user's culture
        Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture;
        Thread.CurrentThread.CurrentUICulture = CultureInfo.InvariantCulture;
        VariableFinder.lc = 0;   // a JVM run starts with this counter at zero
        try
        {
          var provider = new MemoryProvider();
          var config = new Configuration();
          var buffer = new ByteBuffer(luac);
          buffer.order(ByteOrder.LITTLE_ENDIAN);   // as unluac's Main sets it before reading the header
          LFunction main = new BHeader(buffer, config).main;
          var output = new Output(provider);
          if (disassemble)
          {
            new Disassembler(main).disassemble(output);
          }
          else
          {
            var d = new Decompiler(main);
            Decompiler.State state = d.decompile();
            d.print(state, output);
          }
          output.finish();
          result = provider.Bytes.ToArray();
        }
        catch (UnluacAbortedException)
        {
          err = "stopped";
        }
        catch (Exception e)
        {
          err = e.GetType().Name + (string.IsNullOrEmpty(e.Message) ? "" : ": " + e.Message);
        }
      }, 256 * 1024 * 1024);
      worker.IsBackground = true;
      worker.Name = "unluac";
      worker.Start();
      int waited = 0;
      while (!worker.Join(100))
      {
        waited += 100;
        if (cancel.IsCancellationRequested) { abort.Set = true; worker.Join(5000); error = "cancelled"; return null; }
        if (waited >= timeoutMs) { abort.Set = true; worker.Join(5000); error = "unluac timed out after " + timeoutMs / 1000 + " s"; return null; }
      }
      error = err;
      return err == null ? result : null;
    }
  }
}
