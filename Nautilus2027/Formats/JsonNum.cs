#nullable disable
using System.Text.Json.Nodes;

namespace Nautilus2027.Formats
{
    public static class JsonNum
    {
        /// <summary>
        /// The value as a number, whatever kind of number it holds. JSON read from a file holds its numbers as text that
        /// reads as a double; JSON built in memory (EFX / ATMOS / PROBE straight to a preview) holds the int, uint, float...
        /// it was made from, which TryGetValue&lt;double&gt; alone doesn't read.
        /// </summary>
        public static bool TryNum(this JsonValue v, out double d)
        {
            d = 0;
            if (v == null) return false;
            if (v.TryGetValue(out d)) return true;
            if (v.TryGetValue(out float f)) { d = f; return true; }
            if (v.TryGetValue(out int i)) { d = i; return true; }
            if (v.TryGetValue(out uint u)) { d = u; return true; }
            if (v.TryGetValue(out long l)) { d = l; return true; }
            if (v.TryGetValue(out ulong ul)) { d = ul; return true; }
            if (v.TryGetValue(out short s)) { d = s; return true; }
            if (v.TryGetValue(out ushort us)) { d = us; return true; }
            if (v.TryGetValue(out byte b)) { d = b; return true; }
            if (v.TryGetValue(out sbyte sb)) { d = sb; return true; }
            if (v.TryGetValue(out decimal m)) { d = (double)m; return true; }
            return false;
        }
    }
}
