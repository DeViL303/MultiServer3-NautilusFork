// Java behaviours the unluac port relies on, reproduced exactly (number formatting, casts, list operations,
// stable sorting and java.nio.ByteBuffer). Part of the C# port of unluac; see LICENSE-unluac.txt.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Nautilus2027.Unluac
{
  public static class JavaUtil
  {
    // ---- lists -------------------------------------------------------------------------------------------------

    /// <summary>Java List.get: throws on a bad index.</summary>
    public static T Get<T>(List<T> list, int i)
    {
      if (i < 0 || i >= list.Count) throw new IndexOutOfRangeException("Index " + i + " out of bounds for length " + list.Count);
      return list[i];
    }

    /// <summary>Java List.remove(int): removes and returns the element.</summary>
    public static T RemoveAt<T>(List<T> list, int i)
    {
      T x = Get(list, i);
      list.RemoveAt(i);
      return x;
    }

    /// <summary>Java Collections.sort / List.sort: a stable merge sort (C#'s List.Sort is not stable).</summary>
    public static void StableSort<T>(List<T> list, Comparison<T> cmp)
    {
      if (list.Count < 2) return;
      T[] a = list.ToArray();
      T[] tmp = new T[a.Length];
      MergeSort(a, tmp, 0, a.Length, cmp);
      for (int i = 0; i < a.Length; i++) list[i] = a[i];
    }

    public static void StableSort<T>(List<T> list) where T : IComparable<T>
    {
      StableSort(list, (x, y) => x.CompareTo(y));
    }

    private static void MergeSort<T>(T[] a, T[] tmp, int lo, int hi, Comparison<T> cmp)
    {
      if (hi - lo < 2) return;
      int mid = (lo + hi) >> 1;
      MergeSort(a, tmp, lo, mid, cmp);
      MergeSort(a, tmp, mid, hi, cmp);
      int i = lo, j = mid, k = lo;
      while (i < mid && j < hi) tmp[k++] = cmp(a[j], a[i]) < 0 ? a[j++] : a[i++];
      while (i < mid) tmp[k++] = a[i++];
      while (j < hi) tmp[k++] = a[j++];
      Array.Copy(tmp, lo, a, lo, hi - lo);
    }

    /// <summary>Arrays.asList (used read-only by unluac).</summary>
    public static List<T> asList<T>(params T[] items) => new List<T>(items);

    /// <summary>Java new T[a][b]: a jagged array with every row allocated.</summary>
    public static T[][] NewArray2<T>(int a, int b) { var r = new T[a][]; for (int i = 0; i < a; i++) r[i] = new T[b]; return r; }

    /// <summary>Arrays.fill.</summary>
    public static void Fill<T>(T[] a, T v) { for (int i = 0; i < a.Length; i++) a[i] = v; }

    // ---- numeric casts -----------------------------------------------------------------------------------------

    /// <summary>Java (int) cast of a float/double: saturating, NaN gives 0.</summary>
    public static int D2I(double d)
    {
      if (double.IsNaN(d)) return 0;
      if (d >= 2147483647.0) return int.MaxValue;
      if (d <= -2147483648.0) return int.MinValue;
      return (int)d;
    }

    /// <summary>Java (long) cast of a float/double: saturating, NaN gives 0.</summary>
    public static long D2L(double d)
    {
      if (double.IsNaN(d)) return 0;
      if (d >= 9223372036854775807.0) return long.MaxValue;
      if (d <= -9223372036854775808.0) return long.MinValue;
      return (long)d;
    }

    /// <summary>Java Math.round(float): floor(x + 1/2) computed exactly, saturating to int, NaN gives 0.</summary>
    public static int Round(float a)
    {
      if (float.IsNaN(a)) return 0;
      // Java 7+ definition: the closest int, ties rounding towards positive infinity
      double r = Math.Floor((double)a + 0.5);
      // (double)a + 0.5 is exact for every float, so this matches Java's bit-level implementation
      return D2I(r);
    }

    /// <summary>Java Math.round(double): closest long, ties towards positive infinity, saturating, NaN gives 0.</summary>
    public static long Round(double a)
    {
      if (double.IsNaN(a)) return 0;
      double f = Math.Floor(a);
      double diff = a - f;              // exact for doubles: a and floor(a) share the exponent range
      double r = diff >= 0.5 ? f + 1 : f;
      return D2L(r);
    }

    // ---- Float.toString / Double.toString (JDK 19+ semantics, as used by the reference build) -------------------

    public static string FloatToString(float v)
    {
      if (float.IsNaN(v)) return "NaN";
      if (float.IsPositiveInfinity(v)) return "Infinity";
      if (float.IsNegativeInfinity(v)) return "-Infinity";
      if (v == 0) return BitConverter.SingleToInt32Bits(v) < 0 ? "-0.0" : "0.0";
      string r = v.ToString("R", CultureInfo.InvariantCulture);
      string two = v.ToString("E1", CultureInfo.InvariantCulture);
      return Format(r, two, v < 0, Math.Abs((double)v));
    }

    public static string DoubleToString(double v)
    {
      if (double.IsNaN(v)) return "NaN";
      if (double.IsPositiveInfinity(v)) return "Infinity";
      if (double.IsNegativeInfinity(v)) return "-Infinity";
      if (v == 0) return BitConverter.DoubleToInt64Bits(v) < 0 ? "-0.0" : "0.0";
      string r = v.ToString("R", CultureInfo.InvariantCulture);
      string two = v.ToString("E1", CultureInfo.InvariantCulture);
      return Format(r, two, v < 0, Math.Abs(v));
    }

    /// <summary>Splits a .NET number string ("1.5E-05", "123.25", "-7") into significant digits and the decimal
    /// exponent of the first digit.</summary>
    private static (string digits, int exp) Decompose(string s)
    {
      s = s.TrimStart('-');
      int e = 0;
      int ei = s.IndexOfAny(new[] { 'E', 'e' });
      if (ei >= 0) { e = int.Parse(s.Substring(ei + 1), CultureInfo.InvariantCulture); s = s.Substring(0, ei); }
      int dot = s.IndexOf('.');
      string intPart = dot >= 0 ? s.Substring(0, dot) : s;
      string frac = dot >= 0 ? s.Substring(dot + 1) : "";
      string all = intPart + frac;
      int lead = 0;
      while (lead < all.Length - 1 && all[lead] == '0') lead++;
      string digits = all.Substring(lead).TrimEnd('0');
      if (digits.Length == 0) digits = "0";
      // position of the first significant digit relative to the decimal point
      int exp = e + intPart.Length - 1 - lead;
      return (digits, exp);
    }

    private static string Format(string shortest, string twoDigits, bool neg, double abs)
    {
      var (d, e) = Decompose(shortest);
      if (d.Length == 1)
      {
        // JDK 19+: when the shortest decimal has one digit, the closest two-digit decimal is chosen instead
        var (d2, e2) = Decompose(twoDigits);
        d = d2; e = e2;
      }
      var sb = new StringBuilder();
      if (neg) sb.Append('-');
      if (abs >= 1e-3 && abs < 1e7)
      {
        // plain notation: at least one digit on each side of the point
        if (e >= 0)
        {
          string ip = d.Length > e + 1 ? d.Substring(0, e + 1) : d.PadRight(e + 1, '0');
          string fp = d.Length > e + 1 ? d.Substring(e + 1) : "";
          sb.Append(ip).Append('.').Append(fp.Length > 0 ? fp : "0");
        }
        else
        {
          sb.Append("0.").Append(new string('0', -e - 1)).Append(d);
        }
      }
      else
      {
        // computerized scientific notation: d.ddd...E[-]n
        sb.Append(d[0]).Append('.').Append(d.Length > 1 ? d.Substring(1) : "0").Append('E').Append(e.ToString(CultureInfo.InvariantCulture));
      }
      return sb.ToString();
    }

    /// <summary>Integer.toString / Long.toString, never affected by the user's culture.</summary>
    public static string Str(int v) => v.ToString(CultureInfo.InvariantCulture);
    public static string Str(long v) => v.ToString(CultureInfo.InvariantCulture);

    /// <summary>Float.floatToRawIntBits(Float.NaN) and Double.doubleToRawLongBits(Double.NaN) in Java.</summary>
    public const int JavaFloatNaNBits = 0x7fc00000;
    public const long JavaDoubleNaNBits = 0x7ff8000000000000L;

    /// <summary>Integer.parseInt(s): optional sign then ASCII digits only.</summary>
    public static bool TryParseInt(string s, out int v)
    {
      v = 0;
      if (string.IsNullOrEmpty(s)) return false;
      int i = 0; bool neg = false;
      if (s[0] == '-' || s[0] == '+') { neg = s[0] == '-'; i = 1; if (s.Length == 1) return false; }
      long acc = 0;
      for (; i < s.Length; i++)
      { UnluacAbort.Check();
        char c = s[i];
        if (c < '0' || c > '9') return false;
        acc = acc * 10 + (c - '0');
        if (acc > 2147483648L) return false;
      }
      if (neg) acc = -acc;
      if (acc > int.MaxValue || acc < int.MinValue) return false;
      v = (int)acc;
      return true;
    }

    public static string ToHex(long v) => v.ToString("x", CultureInfo.InvariantCulture);
    public static string ToHex(int v) => v.ToString("x", CultureInfo.InvariantCulture);
  }

  /// <summary>Java collection methods used by the ported code.</summary>
  public static class JavaCollectionExtensions
  {
    public static bool isEmpty<T>(this ICollection<T> c) => c.Count == 0;
    public static bool isEmpty(this string s) => s.Length == 0;

    /// <summary>Java List.add(int, E): insert.</summary>
    public static void Add<T>(this List<T> list, int index, T item)
    {
      if (index < 0 || index > list.Count) throw new IndexOutOfRangeException("Index: " + index + ", Size: " + list.Count);
      list.Insert(index, item);
    }

    /// <summary>Java List.remove(int): remove by index, return the element.</summary>
    public static T remove<T>(this List<T> list, int index) => JavaUtil.RemoveAt(list, index);

    /// <summary>Java List.remove(Object): remove the first equal element.</summary>
    public static bool removeObject<T>(this List<T> list, T item) => list.Remove(item);

    public static bool addAll<T>(this List<T> list, IEnumerable<T> items) { int n = list.Count; list.AddRange(items); return list.Count != n; }
    public static bool addAll<T>(this List<T> list, int index, IEnumerable<T> items) { int n = list.Count; list.InsertRange(index, items); return list.Count != n; }
    public static void addFirst<T>(this List<T> list, T item) => list.Insert(0, item);
    public static void addLast<T>(this List<T> list, T item) => list.Add(item);
    public static T getFirst<T>(this List<T> list) { if (list.Count == 0) throw new InvalidOperationException("NoSuchElementException"); return list[0]; }
    public static T getLast<T>(this List<T> list) { if (list.Count == 0) throw new InvalidOperationException("NoSuchElementException"); return list[list.Count - 1]; }
    public static T removeFirst<T>(this List<T> list) { if (list.Count == 0) throw new InvalidOperationException("NoSuchElementException"); return JavaUtil.RemoveAt(list, 0); }
    public static T removeLast<T>(this List<T> list) { if (list.Count == 0) throw new InvalidOperationException("NoSuchElementException"); return JavaUtil.RemoveAt(list, list.Count - 1); }
    public static T[] toArray<T>(this List<T> list, T[] ignored) => list.ToArray();
    public static int indexOf<T>(this List<T> list, T item) => list.IndexOf(item);
  }

  /// <summary>java.nio.ByteBuffer, the parts unluac uses: positioned reads in a settable byte order.</summary>
  public sealed class ByteBuffer
  {
    private readonly byte[] data;
    private int pos;
    private int markPos = -1;
    private bool little = false;   // Java's default order is big-endian

    public ByteBuffer(byte[] data) { this.data = data; }

    public bool IsLittleEndian => little;
    public void order(ByteOrder o) { little = o == ByteOrder.LITTLE_ENDIAN; }
    public ByteOrder order() => little ? ByteOrder.LITTLE_ENDIAN : ByteOrder.BIG_ENDIAN;
    public int position() => pos;
    public void position(int p) { pos = p; }
    public int remaining() => data.Length - pos;
    public void mark() { markPos = pos; }
    public void reset() { if (markPos < 0) throw new InvalidOperationException("InvalidMarkException"); pos = markPos; }

    private void Need(int n) { if (pos + n > data.Length) throw new BufferUnderflowException(); }

    public sbyte get() { Need(1); return unchecked((sbyte)data[pos++]); }

    public short getShort() { Need(2); short v = (short)Read(2); return v; }
    public int getInt() { Need(4); return (int)Read(4); }
    public long getLong() { Need(8); return Read(8); }
    public float getFloat() { Need(4); return BitConverter.Int32BitsToSingle((int)Read(4)); }
    public double getDouble() { Need(8); return BitConverter.Int64BitsToDouble(Read(8)); }

    private long Read(int n)
    {
      ulong v = 0;
      if (little) for (int i = n - 1; i >= 0; i--) v = (v << 8) | data[pos + i];
      else for (int i = 0; i < n; i++) v = (v << 8) | data[pos + i];
      pos += n;
      return unchecked((long)v);
    }
  }

  public enum ByteOrder { BIG_ENDIAN, LITTLE_ENDIAN }

  public sealed class BufferUnderflowException : Exception
  {
    public BufferUnderflowException() : base(null) { }
  }
}
