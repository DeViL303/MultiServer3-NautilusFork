// PlayStation Home's Lua compiler (luac), in C#.
//
// A line-by-line port of Lua 5.1's lexer (llex.c), parser (lparser.c), code generator (lcode.c, in the 5.1.1 version
// Home uses) and dumper (ldump.c), with Home's build settings: lua_Number is a 32-bit float, numbers are read with
// strtod and rounded to float, and the bytecode is big-endian with 4-byte ints, sizes, instructions and numbers.
// Its output is byte for byte what Home's compiler (HomeLuaC.exe / homeluac) writes, with and without debug info.
// Lua 5.1 is Copyright (C) 1994-2012 Lua.org, PUC-Rio (MIT licence).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Numerics;
using System.Text;

namespace Nautilus2027.Formats
{
    public static class HomeLuaCompiler
    {
        /// <summary>A compile error, with the message luac prints (without its "luac: " prefix).</summary>
        public sealed class CompileError : Exception
        {
            public CompileError(string message) : base(message) { Detail = message; }
            public CompileError(string message, int line, string detail) : base(message) { Line = line; Detail = detail; }
            /// <summary>The source line the error is on, or -1.</summary>
            public int Line { get; } = -1;
            /// <summary>The message without the file name and line ("')' expected near 'x'").</summary>
            public string Detail { get; }
            /// <summary>"Line 26: ')' expected near 'x'", or the message when it has no line.</summary>
            public string Short => Line >= 0 ? $"Line {Line}: {Detail}" : Detail;
        }

        /// <summary>Compiles a source file the way <c>luac [-s] -o out file</c> does: chunk name "@" + path, a first line
        /// starting with '#' is skipped (its line still counts), and an already compiled file is loaded and written again.</summary>
        public static byte[] CompileFile(string path, bool strip) => Compile(File.ReadAllBytes(path), "@" + path, strip);

        /// <summary>Compiles source text (or reloads a compiled chunk). Throws <see cref="CompileError"/>.</summary>
        public static byte[] Compile(byte[] source, string chunkName, bool strip)
        {
            Proto f = Load(source, chunkName);
            return Dump(f, strip);
        }

        /// <summary>Parses only, like <c>luac -p</c>: null when the source compiles, else luac's error message.</summary>
        public static string Check(byte[] source, string chunkName)
        {
            try { Load(source, chunkName); return null; }
            catch (CompileError e) { return e.Message; }
        }

        public static string CheckFile(string path) => Check(File.ReadAllBytes(path), "@" + path);

        /// <summary>Compiles without throwing: false and the error (with its line) when the source does not compile.</summary>
        public static bool TryCompile(byte[] source, string chunkName, bool strip, out byte[] output, out CompileError error)
        {
            try
            {
                output = Compile(source, chunkName, strip);
                error = null;
                return true;
            }
            catch (CompileError e)
            {
                output = null;
                error = e;
                return false;
            }
        }

        /// <summary>CompileFile without throwing for a source that does not compile (file errors still throw).</summary>
        public static bool TryCompileFile(string path, bool strip, out byte[] output, out CompileError error) =>
            TryCompile(File.ReadAllBytes(path), "@" + path, strip, out output, out error);

        // ------------------------------------------------------------------ loading (luaL_loadfile + f_parser)

        /// <summary>The bytes as Home's compiler (a Windows program reading its input in text mode) sees them: "\r\n"
        /// becomes "\n" (a lone "\r" stays) and a Ctrl-Z byte ends the file. Sources with a stray CR before a line break
        /// ("\r\r\n") count one line there instead of two, as HomeLuaC.exe does.</summary>
        static byte[] TextMode(byte[] data)
        {
            int end = Array.IndexOf(data, (byte)0x1A);
            if (end < 0) end = data.Length;
            var o = new byte[end];
            int n = 0;
            for (int i = 0; i < end; i++)
            {
                if (data[i] == '\r' && i + 1 < end && data[i + 1] == '\n') continue;
                o[n++] = data[i];
            }
            if (n == o.Length) return o;
            Array.Resize(ref o, n);
            return o;
        }

        static Proto Load(byte[] raw, string chunkName)
        {
            byte[] data = TextMode(raw);
            int start = 0;
            bool extraline = false;
            if (data.Length > 0 && data[0] == '#')
            {
                // Unix exec. file: skip the first line, but keep its line break so line numbers stay the same
                extraline = true;
                int i = 1;
                while (i < data.Length && data[i] != '\n') i++;
                start = i < data.Length ? i + 1 : data.Length;
            }
            if (start < data.Length && data[start] == 0x1B)
            {
                // binary chunk: luaL_loadfile reopens it in binary mode and skips anything before the signature
                int s = 0;
                while (s < raw.Length && raw[s] != 0x1B) s++;
                return Undump(raw, s, chunkName);
            }
            byte[] text;
            if (extraline)
            {
                text = new byte[data.Length - start + 1];
                text[0] = (byte)'\n';
                Array.Copy(data, start, text, 1, data.Length - start);
            }
            else text = data;
            if (text.Length > 0 && text[0] == 0x1B) return Undump(text, 0, chunkName);
            return new Parser(text, chunkName).Run();
        }

        // ------------------------------------------------------------------ prototypes

        internal sealed class KVal
        {
            public byte Type;     // 0 nil, 1 boolean, 3 number, 4 string
            public bool B;
            public float N;
            public string S;      // Latin-1: one char per byte
        }

        internal sealed class LocVar
        {
            public string Name;
            public int StartPc, EndPc;
        }

        internal sealed class Proto
        {
            public string Source;
            public int LineDefined, LastLineDefined;
            public int Nups, NumParams, IsVararg, MaxStackSize = 2;
            public readonly List<uint> Code = new List<uint>();
            public readonly List<int> LineInfo = new List<int>();
            public readonly List<KVal> K = new List<KVal>();
            public readonly List<Proto> P = new List<Proto>();
            public readonly List<LocVar> LocVars = new List<LocVar>();
            public readonly List<string> Upvalues = new List<string>();
        }

        // ------------------------------------------------------------------ opcodes (lopcodes.h)

        const int OP_MOVE = 0, OP_LOADK = 1, OP_LOADBOOL = 2, OP_LOADNIL = 3, OP_GETUPVAL = 4, OP_GETGLOBAL = 5,
            OP_GETTABLE = 6, OP_SETGLOBAL = 7, OP_SETUPVAL = 8, OP_SETTABLE = 9, OP_NEWTABLE = 10, OP_SELF = 11,
            OP_ADD = 12, OP_SUB = 13, OP_MUL = 14, OP_DIV = 15, OP_MOD = 16, OP_POW = 17, OP_UNM = 18, OP_NOT = 19,
            OP_LEN = 20, OP_CONCAT = 21, OP_JMP = 22, OP_EQ = 23, OP_LT = 24, OP_LE = 25, OP_TEST = 26, OP_TESTSET = 27,
            OP_CALL = 28, OP_TAILCALL = 29, OP_RETURN = 30, OP_FORLOOP = 31, OP_FORPREP = 32, OP_TFORLOOP = 33,
            OP_SETLIST = 34, OP_CLOSE = 35, OP_CLOSURE = 36, OP_VARARG = 37;

        const int MAXARG_Bx = (1 << 18) - 1, MAXARG_sBx = MAXARG_Bx >> 1, MAXARG_A = 255, MAXARG_C = 511;
        const int NO_REG = MAXARG_A, NO_JUMP = -1, BITRK = 1 << 8, MAXINDEXRK = BITRK - 1;
        const int LFIELDS_PER_FLUSH = 50, LUA_MULTRET = -1, MAXSTACK = 250;
        const int LUAI_MAXCCALLS = 200, LUAI_MAXVARS = 200, LUAI_MAXUPVALUES = 60;
        const int VARARG_HASARG = 1, VARARG_ISVARARG = 2, VARARG_NEEDSARG = 4;

        static int GET_OPCODE(uint i) => (int)(i & 0x3F);
        static int GETARG_A(uint i) => (int)((i >> 6) & 0xFF);
        static int GETARG_B(uint i) => (int)((i >> 23) & 0x1FF);
        static int GETARG_C(uint i) => (int)((i >> 14) & 0x1FF);
        static int GETARG_Bx(uint i) => (int)((i >> 14) & 0x3FFFF);
        static int GETARG_sBx(uint i) => GETARG_Bx(i) - MAXARG_sBx;
        static uint SET_OPCODE(uint i, int o) => (i & ~0x3Fu) | ((uint)o & 0x3Fu);
        static uint SETARG_A(uint i, int v) => (i & ~(0xFFu << 6)) | (((uint)v << 6) & (0xFFu << 6));
        static uint SETARG_B(uint i, int v) => (i & ~(0x1FFu << 23)) | (((uint)v << 23) & (0x1FFu << 23));
        static uint SETARG_C(uint i, int v) => (i & ~(0x1FFu << 14)) | (((uint)v << 14) & (0x1FFu << 14));
        static uint SETARG_Bx(uint i, int v) => (i & ~(0x3FFFFu << 14)) | (((uint)v << 14) & (0x3FFFFu << 14));
        static uint SETARG_sBx(uint i, int v) => SETARG_Bx(i, v + MAXARG_sBx);
        static uint CREATE_ABC(int o, int a, int b, int c) => (uint)o | ((uint)a << 6) | ((uint)b << 23) | ((uint)c << 14);
        static uint CREATE_ABx(int o, int a, int bc) => (uint)o | ((uint)a << 6) | ((uint)bc << 14);
        static bool testTMode(int op) => op == OP_EQ || op == OP_LT || op == OP_LE || op == OP_TEST || op == OP_TESTSET || op == OP_TFORLOOP;
        static bool ISK(int x) => (x & BITRK) != 0;
        static int RKASK(int x) => x | BITRK;

        static int luaO_int2fb(uint x)
        {
            int e = 0;
            while (x >= 16) { x = (x + 1) >> 1; e++; }
            if (x < 8) return (int)x;
            return ((e + 1) << 3) | ((int)x - 8);
        }

        // ------------------------------------------------------------------ numbers (luaO_str2d with strtod, rounded to float)

        /// <summary>An int in an error message: luaO_pushfstring turns %d into a number (a float here) and prints it
        /// with Home's LUA_NUMBER_FMT, "%.5g" (so line 140002 is "1.4e+05").</summary>
        static string G5(int n)
        {
            double v = (float)n;
            if (v == 0) return "0";
            bool neg = v < 0;
            var digits = new BigInteger(Math.Abs(v)).ToString();   // an integer value: exact
            int exp = digits.Length - 1;
            string m = digits;
            if (digits.Length > 5)
            {
                // round to 5 significant digits, ties to even (the value is exact, as glibc's printf sees it)
                BigInteger head = BigInteger.Parse(digits.Substring(0, 5));
                string rest = digits.Substring(5);
                int cmp = rest[0] > '5' ? 1 : rest[0] < '5' ? -1 : (rest.Substring(1).TrimEnd('0').Length > 0 ? 1 : 0);
                if (cmp > 0 || (cmp == 0 && !head.IsEven)) head += 1;
                m = head.ToString();
                if (m.Length > 5) { m = m.Substring(0, 5); exp++; }
            }
            string sign = neg ? "-" : "";
            if (exp < 5) return sign + digits;   // fits in 5 digits: printed as an integer
            string frac = m.Substring(1).TrimEnd('0');
            return sign + m[0] + (frac.Length > 0 ? "." + frac : "") + "e+" + exp.ToString("00");
        }

        static bool IsDigit(int c) => c >= '0' && c <= '9';
        static bool IsHex(int c) => IsDigit(c) || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
        static bool IsAlpha(int c) => (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z');
        static bool IsAlnum(int c) => IsAlpha(c) || IsDigit(c);
        static bool IsSpace(int c) => c == ' ' || (c >= '\t' && c <= '\r');
        static bool IsCntrl(int c) => (c >= 0 && c < 32) || c == 127;
        static int HexVal(int c) => IsDigit(c) ? c - '0' : (c | 0x20) - 'a' + 10;

        /// <summary>glibc strtod on s: the value and where the number ends (end == 0: no number).</summary>
        static double StrToD(string s, out int end)
        {
            int p = 0, n = s.Length;
            while (p < n && IsSpace(s[p])) p++;
            int signPos = p;
            bool neg = false;
            if (p < n && (s[p] == '+' || s[p] == '-')) { neg = s[p] == '-'; p++; }
            // inf / nan (not reachable from the lexer, which only reads numbers starting with a digit or '.')
            if (p < n && (s[p] == 'i' || s[p] == 'I' || s[p] == 'n' || s[p] == 'N'))
            {
                string rest = s.Substring(p).ToLowerInvariant();
                if (rest.StartsWith("infinity")) { end = p + 8; return neg ? double.NegativeInfinity : double.PositiveInfinity; }
                if (rest.StartsWith("inf")) { end = p + 3; return neg ? double.NegativeInfinity : double.PositiveInfinity; }
                if (rest.StartsWith("nan")) { end = p + 3; return double.NaN; }
                end = 0; return 0;
            }
            if (p + 1 < n && s[p] == '0' && (s[p + 1] == 'x' || s[p + 1] == 'X')
                && ((p + 2 < n && IsHex(s[p + 2])) || (p + 3 < n && s[p + 2] == '.' && IsHex(s[p + 3]))))
            {
                // hexadecimal float: mantissa in hex digits, optional binary exponent p[+-]d
                int q = p + 2;
                BigInteger mant = 0;
                int exp = 0;
                while (q < n && IsHex(s[q])) { mant = mant * 16 + HexVal(s[q]); q++; }
                if (q < n && s[q] == '.')
                {
                    q++;
                    while (q < n && IsHex(s[q])) { mant = mant * 16 + HexVal(s[q]); exp -= 4; q++; }
                }
                if (q < n && (s[q] == 'p' || s[q] == 'P'))
                {
                    int r = q + 1;
                    bool eneg = false;
                    if (r < n && (s[r] == '+' || s[r] == '-')) { eneg = s[r] == '-'; r++; }
                    if (r < n && IsDigit(s[r]))
                    {
                        long e = 0;
                        while (r < n && IsDigit(s[r])) { if (e < 100000) e = e * 10 + (s[r] - '0'); r++; }
                        exp += (int)(eneg ? -e : e);
                        q = r;
                    }
                }
                end = q;
                double v = ScaleRounded(mant, exp);
                return neg ? -v : v;
            }
            int d = p;
            int digits = 0;
            while (d < n && IsDigit(s[d])) { d++; digits++; }
            if (d < n && s[d] == '.')
            {
                d++;
                while (d < n && IsDigit(s[d])) { d++; digits++; }
            }
            if (digits == 0) { end = 0; return 0; }
            if (d < n && (s[d] == 'e' || s[d] == 'E'))
            {
                int r = d + 1;
                if (r < n && (s[r] == '+' || s[r] == '-')) r++;
                if (r < n && IsDigit(s[r]))
                {
                    while (r < n && IsDigit(s[r])) r++;
                    d = r;
                }
            }
            end = d;
            string num = s.Substring(p, d - p);
            if (num.EndsWith(".")) num += "0";
            if (num.StartsWith(".")) num = "0" + num;
            num = num.Replace(".e", ".0e").Replace(".E", ".0E");
            double val = double.Parse(num, NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent, CultureInfo.InvariantCulture);
            return neg ? -val : val;
        }

        /// <summary>mant * 2^exp rounded to the nearest double (ties to even).</summary>
        static double ScaleRounded(BigInteger mant, int exp)
        {
            if (mant.IsZero) return 0.0;
            long bits = (long)mant.GetBitLength();
            if (bits > 53)
            {
                int shift = (int)(bits - 53);
                BigInteger q = mant >> shift;
                BigInteger rem = mant - (q << shift);
                BigInteger half = BigInteger.One << (shift - 1);
                if (rem > half || (rem == half && !q.IsEven)) q += 1;
                mant = q;
                exp += shift;
            }
            return Math.ScaleB((double)mant, exp);
        }

        /// <summary>glibc strtoul(s, &amp;end, 16).</summary>
        static ulong StrToUlHex(string s, out int end)
        {
            int p = 0, n = s.Length;
            while (p < n && IsSpace(s[p])) p++;
            bool neg = false;
            if (p < n && (s[p] == '+' || s[p] == '-')) { neg = s[p] == '-'; p++; }
            int digitsAt = p;
            if (p + 1 < n && s[p] == '0' && (s[p + 1] == 'x' || s[p + 1] == 'X') && p + 2 < n && IsHex(s[p + 2])) digitsAt = p + 2;
            int q = digitsAt;
            ulong v = 0;
            bool overflow = false;
            while (q < n && IsHex(s[q]))
            {
                ulong d = (ulong)HexVal(s[q]);
                if (v > (ulong.MaxValue - d) / 16) overflow = true;
                else v = v * 16 + d;
                q++;
            }
            if (q == digitsAt)
            {
                // no digits: "0x" alone parses the 0
                if (digitsAt == p) { end = 0; return 0; }
                end = p + 1; return 0;
            }
            end = q;
            if (overflow) return ulong.MaxValue;
            return neg ? unchecked(0 - v) : v;
        }

        /// <summary>unsigned long to float, rounded once (ties to even).</summary>
        static float ULongToFloat(ulong v)
        {
            if (v < (1UL << 24)) return v;
            int bits = 64 - BitOperations.LeadingZeroCount(v);
            int shift = bits - 24;
            ulong q = v >> shift, rem = v & ((1UL << shift) - 1), half = 1UL << (shift - 1);
            if (rem > half || (rem == half && (q & 1) != 0)) q++;
            return (float)Math.ScaleB(q, shift);
        }

        /// <summary>luaO_str2d with lua_str2number = (float)strtod.</summary>
        static bool Str2d(string s, out float result)
        {
            double d = StrToD(s, out int end);
            result = (float)d;
            if (end == 0) return false;
            if (end < s.Length && (s[end] == 'x' || s[end] == 'X'))
                result = ULongToFloat(StrToUlHex(s, out end));
            if (end == s.Length) return true;
            while (end < s.Length && IsSpace(s[end])) end++;
            return end == s.Length;
        }

        // ------------------------------------------------------------------ lexer (llex.c)

        const int FIRST_RESERVED = 257;
        const int TK_AND = 257, TK_BREAK = 258, TK_DO = 259, TK_ELSE = 260, TK_ELSEIF = 261, TK_END = 262, TK_FALSE = 263,
            TK_FOR = 264, TK_FUNCTION = 265, TK_IF = 266, TK_IN = 267, TK_LOCAL = 268, TK_NIL = 269, TK_NOT = 270, TK_OR = 271,
            TK_REPEAT = 272, TK_RETURN = 273, TK_THEN = 274, TK_TRUE = 275, TK_UNTIL = 276, TK_WHILE = 277,
            TK_CONCAT = 278, TK_DOTS = 279, TK_EQ = 280, TK_GE = 281, TK_LE = 282, TK_NE = 283,
            TK_NUMBER = 284, TK_NAME = 285, TK_STRING = 286, TK_EOS = 287;
        const int NUM_RESERVED = TK_WHILE - FIRST_RESERVED + 1;
        const int EOZ = -1;

        static readonly string[] luaX_tokens = {
            "and", "break", "do", "else", "elseif", "end", "false", "for", "function", "if",
            "in", "local", "nil", "not", "or", "repeat", "return", "then", "true", "until", "while",
            "..", "...", "==", ">=", "<=", "~=", "<number>", "<name>", "<string>", "<eof>"
        };

        static readonly Dictionary<string, int> Reserved = BuildReserved();
        static Dictionary<string, int> BuildReserved()
        {
            var d = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < NUM_RESERVED; i++) d[luaX_tokens[i]] = FIRST_RESERVED + i;
            return d;
        }

        struct Token
        {
            public int token;
            public float r;
            public string ts;
        }

        // expression kinds (lparser.h)
        const int VVOID = 0, VNIL = 1, VTRUE = 2, VFALSE = 3, VK = 4, VKNUM = 5, VLOCAL = 6, VUPVAL = 7, VGLOBAL = 8,
            VINDEXED = 9, VJMP = 10, VRELOCABLE = 11, VNONRELOC = 12, VCALL = 13, VVARARG = 14;

        sealed class ExpDesc
        {
            public int k, info, aux, t, f;
            public float nval;
            public void CopyFrom(ExpDesc o) { k = o.k; info = o.info; aux = o.aux; nval = o.nval; t = o.t; f = o.f; }
        }

        sealed class BlockCnt
        {
            public BlockCnt previous;
            public int breaklist, nactvar;
            public bool upval, isbreakable;
        }

        sealed class FuncState
        {
            public Proto f;
            public FuncState prev;
            public BlockCnt bl;
            public int pc, lasttarget, jpc, freereg, nk, np, nlocvars, nactvar;
            public readonly int[] upvalK = new int[LUAI_MAXUPVALUES], upvalInfo = new int[LUAI_MAXUPVALUES];
            public readonly int[] actvar = new int[LUAI_MAXVARS];
            // the constant table `h' (luaH_set keys): strings, numbers (0 and -0 are one key), booleans and nil
            public readonly Dictionary<string, int> kStr = new Dictionary<string, int>(StringComparer.Ordinal);
            public readonly Dictionary<float, int> kNum = new Dictionary<float, int>();
            public int kNil = -1, kTrue = -1, kFalse = -1;
        }

        sealed class Parser
        {
            readonly byte[] z;
            int zp;
            int current;
            int linenumber = 1, lastline = 1;
            Token t, lookahead;
            FuncState fs;
            byte[] buff = new byte[32];
            int bn;
            readonly string source;
            int nCcalls = 1;   // luac runs the parser from inside one C call (lua_cpcall)

            public Parser(byte[] text, string chunkName)
            {
                z = text;
                source = chunkName;
                lookahead.token = TK_EOS;
                Next();
            }

            void Next() => current = zp < z.Length ? z[zp++] : EOZ;
            bool CurrIsNewline => current == '\n' || current == '\r';

            void Save(int c)
            {
                if (bn + 1 > buff.Length) Array.Resize(ref buff, buff.Length * 2);
                buff[bn++] = (byte)c;
            }

            void SaveAndNext() { Save(current); Next(); }

            static string Latin1(byte[] b, int start, int len)
            {
                var c = new char[len];
                for (int i = 0; i < len; i++) c[i] = (char)b[start + i];
                return new string(c);
            }

            // ---- errors

            static string ChunkId(string src)
            {
                const int bufflen = 80;
                if (src.Length > 0 && src[0] == '=')
                {
                    string s = src.Substring(1);
                    return s.Length > bufflen - 1 ? s.Substring(0, bufflen - 1) : s;
                }
                if (src.Length > 0 && src[0] == '@')
                {
                    string s = src.Substring(1);
                    int max = bufflen - 8;
                    return s.Length > max ? "..." + s.Substring(s.Length - max) : s;
                }
                int len = src.IndexOfAny(new[] { '\n', '\r' });
                if (len < 0) len = src.Length;
                int lim = bufflen - 17;
                if (len > lim) len = lim;
                return len < src.Length ? "[string \"" + src.Substring(0, len) + "...\"]" : "[string \"" + src + "\"]";
            }

            string Token2Str(int token)
            {
                if (token < FIRST_RESERVED)
                    return IsCntrl(token) ? $"char({G5(token)})" : ((char)token).ToString();
                return luaX_tokens[token - FIRST_RESERVED];
            }

            string TxtToken(int token)
            {
                switch (token)
                {
                    case TK_NAME:
                    case TK_STRING:
                    case TK_NUMBER:
                        Save(0);
                        int len = Array.IndexOf(buff, (byte)0, 0, bn);
                        return Latin1(buff, 0, len < 0 ? bn : len);
                    default:
                        return Token2Str(token);
                }
            }

            Exception LexError(string msg, int token)
            {
                string d = token != 0 ? $"{msg} near '{TxtToken(token)}'" : msg;
                return new CompileError($"{ChunkId(source)}:{G5(linenumber)}: {d}", linenumber, d);
            }

            Exception SyntaxError(string msg) => LexError(msg, t.token);

            // ---- lexer

            void IncLineNumber()
            {
                int old = current;
                Next();
                if (CurrIsNewline && current != old) Next();
                if (++linenumber >= int.MaxValue) throw SyntaxError("chunk has too many lines");
            }

            bool CheckNext(string set)
            {
                // strchr also finds the terminating zero, so a zero byte always matches
                if (current == EOZ || (current != 0 && set.IndexOf((char)current) < 0)) return false;
                SaveAndNext();
                return true;
            }

            void ReadNumeral(ref Token tok)
            {
                do SaveAndNext(); while (IsDigit(current) || current == '.');
                if (CheckNext("Ee")) CheckNext("+-");
                while (IsAlnum(current) || current == '_') SaveAndNext();
                Save(0);
                // the buffer is a C string: it ends at the first zero
                int len = Array.IndexOf(buff, (byte)0, 0, bn);
                if (!Str2d(Latin1(buff, 0, len), out tok.r))
                    throw LexError("malformed number", TK_NUMBER);
            }

            int SkipSep()
            {
                int count = 0;
                int s = current;
                SaveAndNext();
                while (current == '=') { SaveAndNext(); count++; }
                return current == s ? count : (-count) - 1;
            }

            void ReadLongString(bool isString, ref Token tok, int sep)
            {
                SaveAndNext();   // skip 2nd `['
                if (CurrIsNewline) IncLineNumber();   // string starts with a newline? skip it
                for (;;)
                {
                    switch (current)
                    {
                        case EOZ:
                            throw LexError(isString ? "unfinished long string" : "unfinished long comment", TK_EOS);
                        case '[':
                            if (SkipSep() == sep)
                            {
                                SaveAndNext();   // skip 2nd `['
                                if (sep == 0) throw LexError("nesting of [[...]] is deprecated", '[');
                            }
                            break;
                        case ']':
                            if (SkipSep() == sep)
                            {
                                SaveAndNext();   // skip 2nd `]'
                                goto endloop;
                            }
                            break;
                        case '\n':
                        case '\r':
                            Save('\n');
                            IncLineNumber();
                            if (!isString) bn = 0;   // avoid wasting space
                            break;
                        default:
                            if (isString) SaveAndNext();
                            else Next();
                            break;
                    }
                }
            endloop:
                if (isString) tok.ts = Latin1(buff, 2 + sep, bn - 2 * (2 + sep));
            }

            void ReadString(int del, ref Token tok)
            {
                SaveAndNext();
                while (current != del)
                {
                    switch (current)
                    {
                        case EOZ:
                            throw LexError("unfinished string", TK_EOS);
                        case '\n':
                        case '\r':
                            throw LexError("unfinished string", TK_STRING);
                        case '\\':
                        {
                            int c;
                            Next();   // do not save the `\'
                            switch (current)
                            {
                                case 'a': c = '\a'; break;
                                case 'b': c = '\b'; break;
                                case 'f': c = '\f'; break;
                                case 'n': c = '\n'; break;
                                case 'r': c = '\r'; break;
                                case 't': c = '\t'; break;
                                case 'v': c = '\v'; break;
                                case '\n':
                                case '\r': Save('\n'); IncLineNumber(); continue;
                                case EOZ: continue;   // will raise an error next loop
                                default:
                                    if (!IsDigit(current)) SaveAndNext();   // handles \\, \", \', and \?
                                    else
                                    {
                                        int i = 0;
                                        c = 0;
                                        do { c = 10 * c + (current - '0'); Next(); } while (++i < 3 && IsDigit(current));
                                        if (c > 255) throw LexError("escape sequence too large", TK_STRING);
                                        Save(c);
                                    }
                                    continue;
                            }
                            Save(c);
                            Next();
                            continue;
                        }
                        default:
                            SaveAndNext();
                            break;
                    }
                }
                SaveAndNext();   // skip delimiter
                tok.ts = Latin1(buff, 1, bn - 2);
            }

            int Llex(ref Token tok)
            {
                bn = 0;
                for (;;)
                {
                    switch (current)
                    {
                        case '\n':
                        case '\r':
                            IncLineNumber();
                            continue;
                        case '-':
                            Next();
                            if (current != '-') return '-';
                            Next();   // a comment
                            if (current == '[')
                            {
                                int sep = SkipSep();
                                bn = 0;   // `skip_sep' may dirty the buffer
                                if (sep >= 0)
                                {
                                    ReadLongString(false, ref tok, sep);   // long comment
                                    bn = 0;
                                    continue;
                                }
                            }
                            while (!CurrIsNewline && current != EOZ) Next();   // short comment
                            continue;
                        case '[':
                        {
                            int sep = SkipSep();
                            if (sep >= 0)
                            {
                                ReadLongString(true, ref tok, sep);
                                return TK_STRING;
                            }
                            if (sep == -1) return '[';
                            throw LexError("invalid long string delimiter", TK_STRING);
                        }
                        case '=':
                            Next();
                            if (current != '=') return '=';
                            Next(); return TK_EQ;
                        case '<':
                            Next();
                            if (current != '=') return '<';
                            Next(); return TK_LE;
                        case '>':
                            Next();
                            if (current != '=') return '>';
                            Next(); return TK_GE;
                        case '~':
                            Next();
                            if (current != '=') return '~';
                            Next(); return TK_NE;
                        case '"':
                        case '\'':
                            ReadString(current, ref tok);
                            return TK_STRING;
                        case '.':
                            SaveAndNext();
                            if (CheckNext("."))
                                return CheckNext(".") ? TK_DOTS : TK_CONCAT;
                            if (!IsDigit(current)) return '.';
                            ReadNumeral(ref tok);
                            return TK_NUMBER;
                        case EOZ:
                            return TK_EOS;
                        default:
                            if (IsSpace(current)) { Next(); continue; }
                            if (IsDigit(current)) { ReadNumeral(ref tok); return TK_NUMBER; }
                            if (IsAlpha(current) || current == '_')
                            {
                                do SaveAndNext(); while (IsAlnum(current) || current == '_');
                                string ts = Latin1(buff, 0, bn);
                                if (Reserved.TryGetValue(ts, out int rw)) return rw;
                                tok.ts = ts;
                                return TK_NAME;
                            }
                            int ch = current;
                            Next();
                            return ch;   // single-char tokens (+ - / ...)
                    }
                }
            }

            void LuaXNext()
            {
                lastline = linenumber;
                if (lookahead.token != TK_EOS)
                {
                    t = lookahead;
                    lookahead.token = TK_EOS;
                }
                else
                {
                    var tok = new Token();
                    tok.token = Llex(ref tok);
                    t = tok;
                }
            }

            void LuaXLookahead()
            {
                var tok = new Token();
                tok.token = Llex(ref tok);
                lookahead = tok;
            }

            // ================================================================== code generator (lcode.c, 5.1.1)

            static bool hasjumps(ExpDesc e) => e.t != e.f;
            static bool isnumeral(ExpDesc e) => e.k == VKNUM && e.t == NO_JUMP && e.f == NO_JUMP;
            uint getcode(ExpDesc e) => fs.f.Code[e.info];
            void setcode(ExpDesc e, uint i) => fs.f.Code[e.info] = i;

            void luaK_nil(int from, int n)
            {
                if (fs.pc > fs.lasttarget)
                {   // no jumps to current position?
                    if (fs.pc == 0) return;   // function start: positions are already clean
                    uint previous = fs.f.Code[fs.pc - 1];
                    if (GET_OPCODE(previous) == OP_LOADNIL)
                    {
                        int pfrom = GETARG_A(previous);
                        int pto = GETARG_B(previous);
                        if (pfrom <= from && from <= pto + 1)
                        {   // can connect both?
                            if (from + n - 1 > pto)
                                fs.f.Code[fs.pc - 1] = SETARG_B(previous, from + n - 1);
                            return;
                        }
                    }
                }
                luaK_codeABC(OP_LOADNIL, from, from + n - 1, 0);   // else no optimization
            }

            int luaK_jump()
            {
                int jpc = fs.jpc;   // save list of jumps to here
                fs.jpc = NO_JUMP;
                int j = luaK_codeAsBx(OP_JMP, 0, NO_JUMP);
                luaK_concat(ref j, jpc);   // keep them on hold
                return j;
            }

            void luaK_ret(int first, int nret) => luaK_codeABC(OP_RETURN, first, nret + 1, 0);

            int condjump(int op, int A, int B, int C)
            {
                luaK_codeABC(op, A, B, C);
                return luaK_jump();
            }

            void fixjump(int pc, int dest)
            {
                int offset = dest - (pc + 1);
                if (Math.Abs(offset) > MAXARG_sBx) throw SyntaxError("control structure too long");
                fs.f.Code[pc] = SETARG_sBx(fs.f.Code[pc], offset);
            }

            int luaK_getlabel()
            {
                fs.lasttarget = fs.pc;
                return fs.pc;
            }

            int getjump(int pc)
            {
                int offset = GETARG_sBx(fs.f.Code[pc]);
                return offset == NO_JUMP ? NO_JUMP : (pc + 1) + offset;   // point to itself represents end of list
            }

            int getjumpcontrol(int pc) => pc >= 1 && testTMode(GET_OPCODE(fs.f.Code[pc - 1])) ? pc - 1 : pc;

            bool need_value(int list)
            {
                for (; list != NO_JUMP; list = getjump(list))
                    if (GET_OPCODE(fs.f.Code[getjumpcontrol(list)]) != OP_TESTSET) return true;
                return false;
            }

            bool patchtestreg(int node, int reg)
            {
                int ip = getjumpcontrol(node);
                uint i = fs.f.Code[ip];
                if (GET_OPCODE(i) != OP_TESTSET) return false;   // cannot patch other instructions
                if (reg != NO_REG && reg != GETARG_B(i))
                    fs.f.Code[ip] = SETARG_A(i, reg);
                else   // no register to put value or register already has the value
                    fs.f.Code[ip] = CREATE_ABC(OP_TEST, GETARG_B(i), 0, GETARG_C(i));
                return true;
            }

            void removevalues(int list)
            {
                for (; list != NO_JUMP; list = getjump(list)) patchtestreg(list, NO_REG);
            }

            void patchlistaux(int list, int vtarget, int reg, int dtarget)
            {
                while (list != NO_JUMP)
                {
                    int next = getjump(list);
                    if (patchtestreg(list, reg)) fixjump(list, vtarget);
                    else fixjump(list, dtarget);   // jump to default target
                    list = next;
                }
            }

            void dischargejpc()
            {
                patchlistaux(fs.jpc, fs.pc, NO_REG, fs.pc);
                fs.jpc = NO_JUMP;
            }

            void luaK_patchlist(int list, int target)
            {
                if (target == fs.pc) luaK_patchtohere(list);
                else patchlistaux(list, target, NO_REG, target);
            }

            void luaK_patchtohere(int list)
            {
                luaK_getlabel();
                luaK_concat(ref fs.jpc, list);
            }

            void luaK_concat(ref int l1, int l2)
            {
                if (l2 == NO_JUMP) return;
                if (l1 == NO_JUMP) { l1 = l2; return; }
                int list = l1;
                int next;
                while ((next = getjump(list)) != NO_JUMP) list = next;   // find last element
                fixjump(list, l2);
            }

            void luaK_checkstack(int n)
            {
                int newstack = fs.freereg + n;
                if (newstack > fs.f.MaxStackSize)
                {
                    if (newstack >= MAXSTACK) throw SyntaxError("function or expression too complex");
                    fs.f.MaxStackSize = (byte)newstack;
                }
            }

            void luaK_reserveregs(int n)
            {
                luaK_checkstack(n);
                fs.freereg += n;
            }

            void freereg(int reg)
            {
                if (!ISK(reg) && reg >= fs.nactvar) fs.freereg--;
            }

            void freeexp(ExpDesc e)
            {
                if (e.k == VNONRELOC) freereg(e.info);
            }

            int addk(KVal v)
            {
                if (fs.nk >= MAXARG_Bx) throw new CompileError("constant table overflow");
                fs.f.K.Add(v);
                return fs.nk++;
            }

            int luaK_stringK(string s)
            {
                if (fs.kStr.TryGetValue(s, out int i)) return i;
                i = addk(new KVal { Type = 4, S = s });
                fs.kStr[s] = i;
                return i;
            }

            int luaK_numberK(float r)
            {
                float key = r == 0 ? 0f : r;   // 0 and -0 are the same table key
                if (fs.kNum.TryGetValue(key, out int i)) return i;
                i = addk(new KVal { Type = 3, N = r });
                fs.kNum[key] = i;
                return i;
            }

            int boolK(bool b)
            {
                if (b) { if (fs.kTrue < 0) fs.kTrue = addk(new KVal { Type = 1, B = true }); return fs.kTrue; }
                if (fs.kFalse < 0) fs.kFalse = addk(new KVal { Type = 1, B = false });
                return fs.kFalse;
            }

            int nilK()
            {
                if (fs.kNil < 0) fs.kNil = addk(new KVal { Type = 0 });
                return fs.kNil;
            }

            void luaK_setreturns(ExpDesc e, int nresults)
            {
                if (e.k == VCALL) setcode(e, SETARG_C(getcode(e), nresults + 1));
                else if (e.k == VVARARG)
                {
                    setcode(e, SETARG_B(getcode(e), nresults + 1));
                    setcode(e, SETARG_A(getcode(e), fs.freereg));
                    luaK_reserveregs(1);
                }
            }

            void luaK_setmultret(ExpDesc e) => luaK_setreturns(e, LUA_MULTRET);

            void luaK_setoneret(ExpDesc e)
            {
                if (e.k == VCALL)
                {
                    e.k = VNONRELOC;
                    e.info = GETARG_A(getcode(e));
                }
                else if (e.k == VVARARG)
                {
                    setcode(e, SETARG_B(getcode(e), 2));
                    e.k = VRELOCABLE;   // can relocate its simple result
                }
            }

            void luaK_dischargevars(ExpDesc e)
            {
                switch (e.k)
                {
                    case VLOCAL:
                        e.k = VNONRELOC;
                        break;
                    case VUPVAL:
                        e.info = luaK_codeABC(OP_GETUPVAL, 0, e.info, 0);
                        e.k = VRELOCABLE;
                        break;
                    case VGLOBAL:
                        e.info = luaK_codeABx(OP_GETGLOBAL, 0, e.info);
                        e.k = VRELOCABLE;
                        break;
                    case VINDEXED:
                        freereg(e.aux);
                        freereg(e.info);
                        e.info = luaK_codeABC(OP_GETTABLE, 0, e.info, e.aux);
                        e.k = VRELOCABLE;
                        break;
                    case VVARARG:
                    case VCALL:
                        luaK_setoneret(e);
                        break;
                }
            }

            int code_label(int A, int b, int jump)
            {
                luaK_getlabel();   // those instructions may be jump targets
                return luaK_codeABC(OP_LOADBOOL, A, b, jump);
            }

            void discharge2reg(ExpDesc e, int reg)
            {
                luaK_dischargevars(e);
                switch (e.k)
                {
                    case VNIL:
                        luaK_nil(reg, 1);
                        break;
                    case VFALSE:
                    case VTRUE:
                        luaK_codeABC(OP_LOADBOOL, reg, e.k == VTRUE ? 1 : 0, 0);
                        break;
                    case VK:
                        luaK_codeABx(OP_LOADK, reg, e.info);
                        break;
                    case VKNUM:
                        luaK_codeABx(OP_LOADK, reg, luaK_numberK(e.nval));
                        break;
                    case VRELOCABLE:
                        setcode(e, SETARG_A(getcode(e), reg));
                        break;
                    case VNONRELOC:
                        if (reg != e.info) luaK_codeABC(OP_MOVE, reg, e.info, 0);
                        break;
                    default:
                        return;   // VVOID or VJMP: nothing to do
                }
                e.info = reg;
                e.k = VNONRELOC;
            }

            void discharge2anyreg(ExpDesc e)
            {
                if (e.k != VNONRELOC)
                {
                    luaK_reserveregs(1);
                    discharge2reg(e, fs.freereg - 1);
                }
            }

            void exp2reg(ExpDesc e, int reg)
            {
                discharge2reg(e, reg);
                if (e.k == VJMP) luaK_concat(ref e.t, e.info);   // put this jump in `t' list
                if (hasjumps(e))
                {
                    int p_f = NO_JUMP;   // position of an eventual LOAD false
                    int p_t = NO_JUMP;   // position of an eventual LOAD true
                    if (need_value(e.t) || need_value(e.f))
                    {
                        int fj = e.k == VJMP ? NO_JUMP : luaK_jump();
                        p_f = code_label(reg, 0, 1);
                        p_t = code_label(reg, 1, 0);
                        luaK_patchtohere(fj);
                    }
                    int final = luaK_getlabel();   // position after whole expression
                    patchlistaux(e.f, final, reg, p_f);
                    patchlistaux(e.t, final, reg, p_t);
                }
                e.f = e.t = NO_JUMP;
                e.info = reg;
                e.k = VNONRELOC;
            }

            void luaK_exp2nextreg(ExpDesc e)
            {
                luaK_dischargevars(e);
                freeexp(e);
                luaK_reserveregs(1);
                exp2reg(e, fs.freereg - 1);
            }

            int luaK_exp2anyreg(ExpDesc e)
            {
                luaK_dischargevars(e);
                if (e.k == VNONRELOC)
                {
                    if (!hasjumps(e)) return e.info;   // exp is already in a register
                    if (e.info >= fs.nactvar)
                    {   // reg. is not a local?
                        exp2reg(e, e.info);
                        return e.info;
                    }
                }
                luaK_exp2nextreg(e);   // default
                return e.info;
            }

            void luaK_exp2val(ExpDesc e)
            {
                if (hasjumps(e)) luaK_exp2anyreg(e);
                else luaK_dischargevars(e);
            }

            int luaK_exp2RK(ExpDesc e)
            {
                luaK_exp2val(e);
                switch (e.k)
                {
                    case VKNUM:
                    case VTRUE:
                    case VFALSE:
                    case VNIL:
                        if (fs.nk <= MAXINDEXRK)
                        {   // constant fit in RK operand?
                            e.info = e.k == VNIL ? nilK() : e.k == VKNUM ? luaK_numberK(e.nval) : boolK(e.k == VTRUE);
                            e.k = VK;
                            return RKASK(e.info);
                        }
                        break;
                    case VK:
                        if (e.info <= MAXINDEXRK) return RKASK(e.info);   // constant fit in argC?
                        break;
                }
                return luaK_exp2anyreg(e);   // not a constant in the right range: put it in a register
            }

            void luaK_storevar(ExpDesc var, ExpDesc ex)
            {
                switch (var.k)
                {
                    case VLOCAL:
                        freeexp(ex);
                        exp2reg(ex, var.info);
                        return;
                    case VUPVAL:
                    {
                        int e = luaK_exp2anyreg(ex);
                        luaK_codeABC(OP_SETUPVAL, e, var.info, 0);
                        break;
                    }
                    case VGLOBAL:
                    {
                        int e = luaK_exp2anyreg(ex);
                        luaK_codeABx(OP_SETGLOBAL, e, var.info);
                        break;
                    }
                    case VINDEXED:
                    {
                        int e = luaK_exp2RK(ex);
                        luaK_codeABC(OP_SETTABLE, var.info, var.aux, e);
                        break;
                    }
                }
                freeexp(ex);
            }

            void luaK_self(ExpDesc e, ExpDesc key)
            {
                luaK_exp2anyreg(e);
                freeexp(e);
                int func = fs.freereg;
                luaK_reserveregs(2);
                luaK_codeABC(OP_SELF, func, e.info, luaK_exp2RK(key));
                freeexp(key);
                e.info = func;
                e.k = VNONRELOC;
            }

            void invertjump(ExpDesc e)
            {
                int pc = getjumpcontrol(e.info);
                uint i = fs.f.Code[pc];
                fs.f.Code[pc] = SETARG_A(i, GETARG_A(i) == 0 ? 1 : 0);
            }

            int jumponcond(ExpDesc e, int cond)
            {
                if (e.k == VRELOCABLE)
                {
                    uint ie = getcode(e);
                    if (GET_OPCODE(ie) == OP_NOT)
                    {
                        fs.pc--;   // remove previous OP_NOT
                        return condjump(OP_TEST, GETARG_B(ie), 0, cond == 0 ? 1 : 0);
                    }
                }
                discharge2anyreg(e);
                freeexp(e);
                return condjump(OP_TESTSET, NO_REG, e.info, cond);
            }

            void luaK_goiftrue(ExpDesc e)
            {
                int pc;   // pc of last jump
                luaK_dischargevars(e);
                switch (e.k)
                {
                    case VK: case VKNUM: case VTRUE:
                        pc = NO_JUMP;   // always true; do nothing
                        break;
                    case VFALSE:
                        pc = luaK_jump();   // always jump
                        break;
                    case VJMP:
                        invertjump(e);
                        pc = e.info;
                        break;
                    default:
                        pc = jumponcond(e, 0);
                        break;
                }
                luaK_concat(ref e.f, pc);   // insert last jump in `f' list
                luaK_patchtohere(e.t);
                e.t = NO_JUMP;
            }

            void luaK_goiffalse(ExpDesc e)
            {
                int pc;
                luaK_dischargevars(e);
                switch (e.k)
                {
                    case VNIL: case VFALSE:
                        pc = NO_JUMP;   // always false; do nothing
                        break;
                    case VTRUE:
                        pc = luaK_jump();   // always jump
                        break;
                    case VJMP:
                        pc = e.info;
                        break;
                    default:
                        pc = jumponcond(e, 1);
                        break;
                }
                luaK_concat(ref e.t, pc);   // insert last jump in `t' list
                luaK_patchtohere(e.f);
                e.f = NO_JUMP;
            }

            void codenot(ExpDesc e)
            {
                luaK_dischargevars(e);
                switch (e.k)
                {
                    case VNIL: case VFALSE:
                        e.k = VTRUE;
                        break;
                    case VK: case VKNUM: case VTRUE:
                        e.k = VFALSE;
                        break;
                    case VJMP:
                        invertjump(e);
                        break;
                    case VRELOCABLE:
                    case VNONRELOC:
                        discharge2anyreg(e);
                        freeexp(e);
                        e.info = luaK_codeABC(OP_NOT, 0, e.info, 0);
                        e.k = VRELOCABLE;
                        break;
                }
                int temp = e.f; e.f = e.t; e.t = temp;   // interchange true and false lists
                removevalues(e.f);
                removevalues(e.t);
            }

            void luaK_indexed(ExpDesc t, ExpDesc k)
            {
                t.aux = luaK_exp2RK(k);
                t.k = VINDEXED;
            }

            static bool constfolding(int op, ExpDesc e1, ExpDesc e2)
            {
                if (!isnumeral(e1) || !isnumeral(e2)) return false;
                float v1 = e1.nval, v2 = e2.nval, r;
                switch (op)
                {
                    case OP_ADD: r = v1 + v2; break;
                    case OP_SUB: r = v1 - v2; break;
                    case OP_MUL: r = v1 * v2; break;
                    case OP_DIV:
                        if (v2 == 0) return false;   // do not attempt to divide by 0
                        r = v1 / v2; break;
                    case OP_MOD:
                        if (v2 == 0) return false;
                        // (a) - floor((a)/(b))*(b): the quotient is a float, floor and the rest are double, then rounded
                        r = (float)((double)v1 - Math.Floor((double)(float)(v1 / v2)) * (double)v2); break;
                    case OP_POW: r = (float)Math.Pow(v1, v2); break;
                    case OP_UNM: r = -v1; break;
                    default: return false;   // OP_LEN: no constant folding
                }
                if (float.IsNaN(r)) return false;   // do not attempt to produce NaN
                e1.nval = r;
                return true;
            }

            void codearith(int op, ExpDesc e1, ExpDesc e2)
            {
                if (constfolding(op, e1, e2)) return;
                int o1 = luaK_exp2RK(e1);
                int o2 = (op != OP_UNM && op != OP_LEN) ? luaK_exp2RK(e2) : 0;
                freeexp(e2);
                freeexp(e1);
                e1.info = luaK_codeABC(op, 0, o1, o2);
                e1.k = VRELOCABLE;
            }

            void codecomp(int op, int cond, ExpDesc e1, ExpDesc e2)
            {
                int o1 = luaK_exp2RK(e1);
                int o2 = luaK_exp2RK(e2);
                freeexp(e2);
                freeexp(e1);
                if (cond == 0 && op != OP_EQ)
                {   // exchange args to replace by `<' or `<='
                    int temp = o1; o1 = o2; o2 = temp;
                    cond = 1;
                }
                e1.info = condjump(op, cond, o1, o2);
                e1.k = VJMP;
            }

            const int OPR_MINUS = 0, OPR_NOT = 1, OPR_LEN = 2, OPR_NOUNOPR = 3;
            const int OPR_ADD = 0, OPR_SUB = 1, OPR_MUL = 2, OPR_DIV = 3, OPR_MOD = 4, OPR_POW = 5, OPR_CONCAT = 6,
                OPR_NE = 7, OPR_EQ = 8, OPR_LT = 9, OPR_LE = 10, OPR_GT = 11, OPR_GE = 12, OPR_AND = 13, OPR_OR = 14,
                OPR_NOBINOPR = 15;

            void luaK_prefix(int op, ExpDesc e)
            {
                var e2 = new ExpDesc { t = NO_JUMP, f = NO_JUMP, k = VKNUM, nval = 0 };
                switch (op)
                {
                    case OPR_MINUS:
                        if (e.k == VK) luaK_exp2anyreg(e);   // cannot operate on non-numeric constants
                        codearith(OP_UNM, e, e2);
                        break;
                    case OPR_NOT:
                        codenot(e);
                        break;
                    case OPR_LEN:
                        luaK_exp2anyreg(e);   // cannot operate on constants
                        codearith(OP_LEN, e, e2);
                        break;
                }
            }

            void luaK_infix(int op, ExpDesc v)
            {
                switch (op)
                {
                    case OPR_AND: luaK_goiftrue(v); break;
                    case OPR_OR: luaK_goiffalse(v); break;
                    case OPR_CONCAT: luaK_exp2nextreg(v); break;   // operand must be on the `stack'
                    default:
                        if (!isnumeral(v)) luaK_exp2RK(v);
                        break;
                }
            }

            void luaK_posfix(int op, ExpDesc e1, ExpDesc e2)
            {
                switch (op)
                {
                    case OPR_AND:
                        luaK_dischargevars(e2);
                        luaK_concat(ref e2.f, e1.f);
                        e1.CopyFrom(e2);
                        break;
                    case OPR_OR:
                        luaK_dischargevars(e2);
                        luaK_concat(ref e2.t, e1.t);
                        e1.CopyFrom(e2);
                        break;
                    case OPR_CONCAT:
                        luaK_exp2val(e2);
                        if (e2.k == VRELOCABLE && GET_OPCODE(getcode(e2)) == OP_CONCAT)
                        {
                            freeexp(e1);
                            setcode(e2, SETARG_B(getcode(e2), e1.info));
                            e1.k = VRELOCABLE; e1.info = e2.info;
                        }
                        else
                        {
                            luaK_exp2nextreg(e2);   // operand must be on the 'stack'
                            codearith(OP_CONCAT, e1, e2);
                        }
                        break;
                    case OPR_ADD: codearith(OP_ADD, e1, e2); break;
                    case OPR_SUB: codearith(OP_SUB, e1, e2); break;
                    case OPR_MUL: codearith(OP_MUL, e1, e2); break;
                    case OPR_DIV: codearith(OP_DIV, e1, e2); break;
                    case OPR_MOD: codearith(OP_MOD, e1, e2); break;
                    case OPR_POW: codearith(OP_POW, e1, e2); break;
                    case OPR_EQ: codecomp(OP_EQ, 1, e1, e2); break;
                    case OPR_NE: codecomp(OP_EQ, 0, e1, e2); break;
                    case OPR_LT: codecomp(OP_LT, 1, e1, e2); break;
                    case OPR_LE: codecomp(OP_LE, 1, e1, e2); break;
                    case OPR_GT: codecomp(OP_LT, 0, e1, e2); break;
                    case OPR_GE: codecomp(OP_LE, 0, e1, e2); break;
                }
            }

            void luaK_fixline(int line) => fs.f.LineInfo[fs.pc - 1] = line;

            int luaK_code(uint i, int line)
            {
                Proto f = fs.f;
                dischargejpc();   // `pc' will change
                if (fs.pc < f.Code.Count) f.Code[fs.pc] = i; else f.Code.Add(i);
                if (fs.pc < f.LineInfo.Count) f.LineInfo[fs.pc] = line; else f.LineInfo.Add(line);
                return fs.pc++;
            }

            int luaK_codeABC(int o, int a, int b, int c) => luaK_code(CREATE_ABC(o, a, b, c), lastline);
            int luaK_codeABx(int o, int a, int bc) => luaK_code(CREATE_ABx(o, a, bc), lastline);
            int luaK_codeAsBx(int o, int a, int sbx) => luaK_codeABx(o, a, sbx + MAXARG_sBx);

            void luaK_setlist(int bas, int nelems, int tostore)
            {
                int c = (nelems - 1) / LFIELDS_PER_FLUSH + 1;
                int b = tostore == LUA_MULTRET ? 0 : tostore;
                if (c <= MAXARG_C) luaK_codeABC(OP_SETLIST, bas, b, c);
                else
                {
                    luaK_codeABC(OP_SETLIST, bas, b, 0);
                    luaK_code((uint)c, lastline);
                }
                fs.freereg = bas + 1;   // free registers with list values
            }

            // ================================================================== parser (lparser.c)

            static bool hasmultret(int k) => k == VCALL || k == VVARARG;
            LocVar getlocvar(int i) => fs.f.LocVars[fs.actvar[i]];

            void checklimit(int v, int l, string m)
            {
                if (v > l) errorlimit(l, m);
            }

            void error_expected(int token) => throw SyntaxError($"'{Token2Str(token)}' expected");

            void errorlimit(int limit, string what)
            {
                string msg = fs.f.LineDefined == 0
                    ? $"main function has more than {G5(limit)} {what}"
                    : $"function at line {G5(fs.f.LineDefined)} has more than {G5(limit)} {what}";
                throw LexError(msg, 0);
            }

            bool testnext(int c)
            {
                if (t.token == c) { LuaXNext(); return true; }
                return false;
            }

            void check(int c)
            {
                if (t.token != c) error_expected(c);
            }

            void checknext(int c)
            {
                check(c);
                LuaXNext();
            }

            void check_condition(bool c, string msg)
            {
                if (!c) throw SyntaxError(msg);
            }

            void check_match(int what, int who, int where)
            {
                if (!testnext(what))
                {
                    if (where == linenumber) error_expected(what);
                    else throw SyntaxError($"'{Token2Str(what)}' expected (to close '{Token2Str(who)}' at line {G5(where)})");
                }
            }

            string str_checkname()
            {
                check(TK_NAME);
                string ts = t.ts;
                LuaXNext();
                return ts;
            }

            static void init_exp(ExpDesc e, int k, int i)
            {
                e.f = e.t = NO_JUMP;
                e.k = k;
                e.info = i;
            }

            void codestring(ExpDesc e, string s) => init_exp(e, VK, luaK_stringK(s));
            void checkname(ExpDesc e) => codestring(e, str_checkname());

            int registerlocalvar(string varname)
            {
                if (fs.nlocvars >= short.MaxValue) throw new CompileError("too many local variables");
                if (fs.nlocvars < fs.f.LocVars.Count) fs.f.LocVars[fs.nlocvars] = new LocVar { Name = varname };
                else fs.f.LocVars.Add(new LocVar { Name = varname });
                return fs.nlocvars++;
            }

            void new_localvar(string name, int n)
            {
                checklimit(fs.nactvar + n + 1, LUAI_MAXVARS, "local variables");
                fs.actvar[fs.nactvar + n] = registerlocalvar(name);
            }

            void adjustlocalvars(int nvars)
            {
                fs.nactvar += nvars;
                for (; nvars > 0; nvars--) getlocvar(fs.nactvar - nvars).StartPc = fs.pc;
            }

            void removevars(int tolevel)
            {
                while (fs.nactvar > tolevel) getlocvar(--fs.nactvar).EndPc = fs.pc;
            }

            int indexupvalue(FuncState f, string name, ExpDesc v)
            {
                Proto p = f.f;
                for (int i = 0; i < p.Nups; i++)
                    if (f.upvalK[i] == v.k && f.upvalInfo[i] == v.info) return i;
                // new one
                if (p.Nups + 1 > LUAI_MAXUPVALUES)
                {
                    FuncState save = fs; fs = f;
                    try { errorlimit(LUAI_MAXUPVALUES, "upvalues"); } finally { fs = save; }
                }
                p.Upvalues.Add(name);
                f.upvalK[p.Nups] = v.k;
                f.upvalInfo[p.Nups] = v.info;
                return p.Nups++;
            }

            static int searchvar(FuncState f, string n)
            {
                for (int i = f.nactvar - 1; i >= 0; i--)
                    if (n == f.f.LocVars[f.actvar[i]].Name) return i;
                return -1;
            }

            static void markupval(FuncState f, int level)
            {
                BlockCnt bl = f.bl;
                while (bl != null && bl.nactvar > level) bl = bl.previous;
                if (bl != null) bl.upval = true;
            }

            int singlevaraux(FuncState f, string n, ExpDesc var, bool bas)
            {
                if (f == null)
                {   // no more levels: default is global variable
                    init_exp(var, VGLOBAL, NO_REG);
                    return VGLOBAL;
                }
                int v = searchvar(f, n);
                if (v >= 0)
                {
                    init_exp(var, VLOCAL, v);
                    if (!bas) markupval(f, v);   // local will be used as an upval
                    return VLOCAL;
                }
                if (singlevaraux(f.prev, n, var, false) == VGLOBAL) return VGLOBAL;
                var.info = indexupvalue(f, n, var);   // else was LOCAL or UPVAL
                var.k = VUPVAL;
                return VUPVAL;
            }

            void singlevar(ExpDesc var)
            {
                string varname = str_checkname();
                if (singlevaraux(fs, varname, var, true) == VGLOBAL)
                    var.info = luaK_stringK(varname);   // info points to global name
            }

            void adjust_assign(int nvars, int nexps, ExpDesc e)
            {
                int extra = nvars - nexps;
                if (hasmultret(e.k))
                {
                    extra++;   // includes call itself
                    if (extra < 0) extra = 0;
                    luaK_setreturns(e, extra);   // last exp. provides the difference
                    if (extra > 1) luaK_reserveregs(extra - 1);
                }
                else
                {
                    if (e.k != VVOID) luaK_exp2nextreg(e);   // close last expression
                    if (extra > 0)
                    {
                        int reg = fs.freereg;
                        luaK_reserveregs(extra);
                        luaK_nil(reg, extra);
                    }
                }
            }

            void enterlevel()
            {
                if (++nCcalls > LUAI_MAXCCALLS) throw LexError("chunk has too many syntax levels", 0);
            }

            void leavelevel() => nCcalls--;

            void enterblock(BlockCnt bl, bool isbreakable)
            {
                bl.breaklist = NO_JUMP;
                bl.isbreakable = isbreakable;
                bl.nactvar = fs.nactvar;
                bl.upval = false;
                bl.previous = fs.bl;
                fs.bl = bl;
            }

            void leaveblock()
            {
                BlockCnt bl = fs.bl;
                fs.bl = bl.previous;
                removevars(bl.nactvar);
                if (bl.upval) luaK_codeABC(OP_CLOSE, bl.nactvar, 0, 0);
                fs.freereg = fs.nactvar;   // free registers
                luaK_patchtohere(bl.breaklist);
            }

            void pushclosure(FuncState func, ExpDesc v)
            {
                Proto f = fs.f;
                if (fs.np >= MAXARG_Bx) throw new CompileError("constant table overflow");
                f.P.Add(func.f);
                fs.np++;
                init_exp(v, VRELOCABLE, luaK_codeABx(OP_CLOSURE, 0, fs.np - 1));
                for (int i = 0; i < func.f.Nups; i++)
                {
                    int o = func.upvalK[i] == VLOCAL ? OP_MOVE : OP_GETUPVAL;
                    luaK_codeABC(o, 0, func.upvalInfo[i], 0);
                }
            }

            void open_func(FuncState nfs)
            {
                var f = new Proto();
                nfs.f = f;
                nfs.prev = fs;
                fs = nfs;
                nfs.pc = 0;
                nfs.lasttarget = -1;
                nfs.jpc = NO_JUMP;
                nfs.freereg = 0;
                nfs.nk = 0;
                nfs.np = 0;
                nfs.nlocvars = 0;
                nfs.nactvar = 0;
                nfs.bl = null;
                f.Source = source;
                f.MaxStackSize = 2;   // registers 0/1 are always valid
            }

            void close_func()
            {
                FuncState cfs = fs;
                Proto f = cfs.f;
                removevars(0);
                luaK_ret(0, 0);   // final return
                if (f.Code.Count > cfs.pc) f.Code.RemoveRange(cfs.pc, f.Code.Count - cfs.pc);
                if (f.LineInfo.Count > cfs.pc) f.LineInfo.RemoveRange(cfs.pc, f.LineInfo.Count - cfs.pc);
                if (f.LocVars.Count > cfs.nlocvars) f.LocVars.RemoveRange(cfs.nlocvars, f.LocVars.Count - cfs.nlocvars);
                fs = cfs.prev;
            }

            public Proto Run()
            {
                var funcstate = new FuncState();
                open_func(funcstate);
                funcstate.f.IsVararg = VARARG_ISVARARG;   // main func. is always vararg
                LuaXNext();   // read first token
                chunk();
                check(TK_EOS);
                close_func();
                return funcstate.f;
            }

            // ---- grammar rules

            void field(ExpDesc v)
            {
                var key = new ExpDesc();
                luaK_exp2anyreg(v);
                LuaXNext();   // skip the dot or colon
                checkname(key);
                luaK_indexed(v, key);
            }

            void yindex(ExpDesc v)
            {
                LuaXNext();   // skip the '['
                expr(v);
                luaK_exp2val(v);
                checknext(']');
            }

            sealed class ConsControl
            {
                public readonly ExpDesc v = new ExpDesc();
                public ExpDesc t;
                public int nh, na, tostore;
            }

            void recfield(ConsControl cc)
            {
                int reg = fs.freereg;
                var key = new ExpDesc();
                var val = new ExpDesc();
                if (t.token == TK_NAME)
                {
                    checklimit(cc.nh, int.MaxValue, "items in a constructor");
                    checkname(key);
                }
                else yindex(key);
                cc.nh++;
                checknext('=');
                int rkkey = luaK_exp2RK(key);
                expr(val);
                luaK_codeABC(OP_SETTABLE, cc.t.info, rkkey, luaK_exp2RK(val));
                fs.freereg = reg;   // free registers
            }

            void closelistfield(ConsControl cc)
            {
                if (cc.v.k == VVOID) return;   // there is no list item
                luaK_exp2nextreg(cc.v);
                cc.v.k = VVOID;
                if (cc.tostore == LFIELDS_PER_FLUSH)
                {
                    luaK_setlist(cc.t.info, cc.na, cc.tostore);   // flush
                    cc.tostore = 0;   // no more items pending
                }
            }

            void lastlistfield(ConsControl cc)
            {
                if (cc.tostore == 0) return;
                if (hasmultret(cc.v.k))
                {
                    luaK_setmultret(cc.v);
                    luaK_setlist(cc.t.info, cc.na, LUA_MULTRET);
                    cc.na--;   // do not count last expression (unknown number of elements)
                }
                else
                {
                    if (cc.v.k != VVOID) luaK_exp2nextreg(cc.v);
                    luaK_setlist(cc.t.info, cc.na, cc.tostore);
                }
            }

            void listfield(ConsControl cc)
            {
                expr(cc.v);
                checklimit(cc.na, int.MaxValue, "items in a constructor");
                cc.na++;
                cc.tostore++;
            }

            void constructor(ExpDesc tt)
            {
                int line = linenumber;
                int pc = luaK_codeABC(OP_NEWTABLE, 0, 0, 0);
                var cc = new ConsControl { t = tt };
                init_exp(tt, VRELOCABLE, pc);
                init_exp(cc.v, VVOID, 0);   // no value (yet)
                luaK_exp2nextreg(tt);   // fix it at stack top (for gc)
                checknext('{');
                do
                {
                    if (t.token == '}') break;
                    closelistfield(cc);
                    switch (t.token)
                    {
                        case TK_NAME:
                            LuaXLookahead();
                            if (lookahead.token != '=') listfield(cc);   // expression?
                            else recfield(cc);
                            break;
                        case '[':
                            recfield(cc);
                            break;
                        default:
                            listfield(cc);
                            break;
                    }
                } while (testnext(',') || testnext(';'));
                check_match('}', '{', line);
                lastlistfield(cc);
                fs.f.Code[pc] = SETARG_B(fs.f.Code[pc], luaO_int2fb((uint)cc.na));   // set initial array size
                fs.f.Code[pc] = SETARG_C(fs.f.Code[pc], luaO_int2fb((uint)cc.nh));   // set initial table size
            }

            void parlist()
            {
                Proto f = fs.f;
                int nparams = 0;
                f.IsVararg = 0;
                if (t.token != ')')
                {
                    do
                    {
                        switch (t.token)
                        {
                            case TK_NAME:
                                new_localvar(str_checkname(), nparams++);
                                break;
                            case TK_DOTS:
                                LuaXNext();
                                new_localvar("arg", nparams++);   // LUA_COMPAT_VARARG: `arg' as default name
                                f.IsVararg = VARARG_HASARG | VARARG_NEEDSARG;
                                f.IsVararg |= VARARG_ISVARARG;
                                break;
                            default:
                                throw SyntaxError("<name> or '...' expected");
                        }
                    } while (f.IsVararg == 0 && testnext(','));
                }
                adjustlocalvars(nparams);
                f.NumParams = fs.nactvar - (f.IsVararg & VARARG_HASARG);
                luaK_reserveregs(fs.nactvar);   // reserve register for parameters
            }

            void body(ExpDesc e, bool needself, int line)
            {
                var new_fs = new FuncState();
                open_func(new_fs);
                new_fs.f.LineDefined = line;
                checknext('(');
                if (needself)
                {
                    new_localvar("self", 0);
                    adjustlocalvars(1);
                }
                parlist();
                checknext(')');
                chunk();
                new_fs.f.LastLineDefined = linenumber;
                check_match(TK_END, TK_FUNCTION, line);
                close_func();
                pushclosure(new_fs, e);
            }

            int explist1(ExpDesc v)
            {
                int n = 1;   // at least one expression
                expr(v);
                while (testnext(','))
                {
                    luaK_exp2nextreg(v);
                    expr(v);
                    n++;
                }
                return n;
            }

            void funcargs(ExpDesc f)
            {
                var args = new ExpDesc();
                int line = linenumber;
                switch (t.token)
                {
                    case '(':
                        if (line != lastline) throw SyntaxError("ambiguous syntax (function call x new statement)");
                        LuaXNext();
                        if (t.token == ')') args.k = VVOID;   // arg list is empty
                        else
                        {
                            explist1(args);
                            luaK_setmultret(args);
                        }
                        check_match(')', '(', line);
                        break;
                    case '{':
                        constructor(args);
                        break;
                    case TK_STRING:
                        codestring(args, t.ts);
                        LuaXNext();   // must use `seminfo' before `next'
                        break;
                    default:
                        throw SyntaxError("function arguments expected");
                }
                int bas = f.info;   // base register for call
                int nparams;
                if (hasmultret(args.k)) nparams = LUA_MULTRET;   // open call
                else
                {
                    if (args.k != VVOID) luaK_exp2nextreg(args);   // close last argument
                    nparams = fs.freereg - (bas + 1);
                }
                init_exp(f, VCALL, luaK_codeABC(OP_CALL, bas, nparams + 1, 2));
                luaK_fixline(line);
                fs.freereg = bas + 1;   // call removes function and arguments and leaves one result
            }

            void prefixexp(ExpDesc v)
            {
                switch (t.token)
                {
                    case '(':
                    {
                        int line = linenumber;
                        LuaXNext();
                        expr(v);
                        check_match(')', '(', line);
                        luaK_dischargevars(v);
                        return;
                    }
                    case TK_NAME:
                        singlevar(v);
                        return;
                    default:
                        throw SyntaxError("unexpected symbol");
                }
            }

            void primaryexp(ExpDesc v)
            {
                prefixexp(v);
                for (;;)
                {
                    switch (t.token)
                    {
                        case '.':
                            field(v);
                            break;
                        case '[':
                        {
                            var key = new ExpDesc();
                            luaK_exp2anyreg(v);
                            yindex(key);
                            luaK_indexed(v, key);
                            break;
                        }
                        case ':':
                        {
                            var key = new ExpDesc();
                            LuaXNext();
                            checkname(key);
                            luaK_self(v, key);
                            funcargs(v);
                            break;
                        }
                        case '(':
                        case TK_STRING:
                        case '{':
                            luaK_exp2nextreg(v);
                            funcargs(v);
                            break;
                        default:
                            return;
                    }
                }
            }

            void simpleexp(ExpDesc v)
            {
                switch (t.token)
                {
                    case TK_NUMBER:
                        init_exp(v, VKNUM, 0);
                        v.nval = t.r;
                        break;
                    case TK_STRING:
                        codestring(v, t.ts);
                        break;
                    case TK_NIL:
                        init_exp(v, VNIL, 0);
                        break;
                    case TK_TRUE:
                        init_exp(v, VTRUE, 0);
                        break;
                    case TK_FALSE:
                        init_exp(v, VFALSE, 0);
                        break;
                    case TK_DOTS:
                        check_condition(fs.f.IsVararg != 0, "cannot use '...' outside a vararg function");
                        fs.f.IsVararg &= ~VARARG_NEEDSARG;   // don't need 'arg'
                        init_exp(v, VVARARG, luaK_codeABC(OP_VARARG, 0, 1, 0));
                        break;
                    case '{':
                        constructor(v);
                        return;
                    case TK_FUNCTION:
                        LuaXNext();
                        body(v, false, linenumber);
                        return;
                    default:
                        primaryexp(v);
                        return;
                }
                LuaXNext();
            }

            static int getunopr(int op)
            {
                switch (op)
                {
                    case TK_NOT: return OPR_NOT;
                    case '-': return OPR_MINUS;
                    case '#': return OPR_LEN;
                    default: return OPR_NOUNOPR;
                }
            }

            static int getbinopr(int op)
            {
                switch (op)
                {
                    case '+': return OPR_ADD;
                    case '-': return OPR_SUB;
                    case '*': return OPR_MUL;
                    case '/': return OPR_DIV;
                    case '%': return OPR_MOD;
                    case '^': return OPR_POW;
                    case TK_CONCAT: return OPR_CONCAT;
                    case TK_NE: return OPR_NE;
                    case TK_EQ: return OPR_EQ;
                    case '<': return OPR_LT;
                    case TK_LE: return OPR_LE;
                    case '>': return OPR_GT;
                    case TK_GE: return OPR_GE;
                    case TK_AND: return OPR_AND;
                    case TK_OR: return OPR_OR;
                    default: return OPR_NOBINOPR;
                }
            }

            static readonly int[] priLeft = { 6, 6, 7, 7, 7, 10, 5, 3, 3, 3, 3, 3, 3, 2, 1 };
            static readonly int[] priRight = { 6, 6, 7, 7, 7, 9, 4, 3, 3, 3, 3, 3, 3, 2, 1 };
            const int UNARY_PRIORITY = 8;

            int subexpr(ExpDesc v, int limit)
            {
                enterlevel();
                int uop = getunopr(t.token);
                if (uop != OPR_NOUNOPR)
                {
                    LuaXNext();
                    subexpr(v, UNARY_PRIORITY);
                    luaK_prefix(uop, v);
                }
                else simpleexp(v);
                // expand while operators have priorities higher than `limit'
                int op = getbinopr(t.token);
                while (op != OPR_NOBINOPR && priLeft[op] > limit)
                {
                    var v2 = new ExpDesc();
                    LuaXNext();
                    luaK_infix(op, v);
                    int nextop = subexpr(v2, priRight[op]);   // read sub-expression with higher priority
                    luaK_posfix(op, v, v2);
                    op = nextop;
                }
                leavelevel();
                return op;   // return first untreated operator
            }

            void expr(ExpDesc v) => subexpr(v, 0);

            static bool block_follow(int token)
            {
                switch (token)
                {
                    case TK_ELSE: case TK_ELSEIF: case TK_END: case TK_UNTIL: case TK_EOS:
                        return true;
                    default:
                        return false;
                }
            }

            void block()
            {
                var bl = new BlockCnt();
                enterblock(bl, false);
                chunk();
                leaveblock();
            }

            sealed class LHS_assign
            {
                public LHS_assign prev;
                public readonly ExpDesc v = new ExpDesc();
            }

            void check_conflict(LHS_assign lh, ExpDesc v)
            {
                int extra = fs.freereg;   // eventual position to save local variable
                bool conflict = false;
                for (; lh != null; lh = lh.prev)
                {
                    if (lh.v.k == VINDEXED)
                    {
                        if (lh.v.info == v.info) { conflict = true; lh.v.info = extra; }
                        if (lh.v.aux == v.info) { conflict = true; lh.v.aux = extra; }
                    }
                }
                if (conflict)
                {
                    luaK_codeABC(OP_MOVE, fs.freereg, v.info, 0);   // make copy
                    luaK_reserveregs(1);
                }
            }

            void assignment(LHS_assign lh, int nvars)
            {
                var e = new ExpDesc();
                check_condition(VLOCAL <= lh.v.k && lh.v.k <= VINDEXED, "syntax error");
                if (testnext(','))
                {   // assignment -> `,' primaryexp assignment
                    var nv = new LHS_assign { prev = lh };
                    primaryexp(nv.v);
                    if (nv.v.k == VLOCAL) check_conflict(lh, nv.v);
                    checklimit(nvars, LUAI_MAXCCALLS - nCcalls, "variables in assignment");
                    assignment(nv, nvars + 1);
                }
                else
                {   // assignment -> `=' explist1
                    checknext('=');
                    int nexps = explist1(e);
                    if (nexps != nvars)
                    {
                        adjust_assign(nvars, nexps, e);
                        if (nexps > nvars) fs.freereg -= nexps - nvars;   // remove extra values
                    }
                    else
                    {
                        luaK_setoneret(e);   // close last expression
                        luaK_storevar(lh.v, e);
                        return;   // avoid default
                    }
                }
                init_exp(e, VNONRELOC, fs.freereg - 1);   // default assignment
                luaK_storevar(lh.v, e);
            }

            int cond()
            {
                var v = new ExpDesc();
                expr(v);   // read condition
                if (v.k == VNIL) v.k = VFALSE;   // `falses' are all equal here
                luaK_goiftrue(v);
                return v.f;
            }

            void breakstat()
            {
                BlockCnt bl = fs.bl;
                bool upval = false;
                while (bl != null && !bl.isbreakable)
                {
                    upval |= bl.upval;
                    bl = bl.previous;
                }
                if (bl == null) throw SyntaxError("no loop to break");
                if (upval) luaK_codeABC(OP_CLOSE, bl.nactvar, 0, 0);
                luaK_concat(ref bl.breaklist, luaK_jump());
            }

            void whilestat(int line)
            {
                var bl = new BlockCnt();
                LuaXNext();   // skip WHILE
                int whileinit = luaK_getlabel();
                int condexit = cond();
                enterblock(bl, true);
                checknext(TK_DO);
                block();
                luaK_patchlist(luaK_jump(), whileinit);
                check_match(TK_END, TK_WHILE, line);
                leaveblock();
                luaK_patchtohere(condexit);   // false conditions finish the loop
            }

            void repeatstat(int line)
            {
                int repeat_init = luaK_getlabel();
                var bl1 = new BlockCnt();
                var bl2 = new BlockCnt();
                enterblock(bl1, true);   // loop block
                enterblock(bl2, false);   // scope block
                LuaXNext();   // skip REPEAT
                chunk();
                check_match(TK_UNTIL, TK_REPEAT, line);
                int condexit = cond();   // read condition (inside scope block)
                if (!bl2.upval)
                {   // no upvalues?
                    leaveblock();   // finish scope
                    luaK_patchlist(condexit, repeat_init);   // close the loop
                }
                else
                {   // complete semantics when there are upvalues
                    breakstat();   // if condition then break
                    luaK_patchtohere(condexit);   // else...
                    leaveblock();   // finish scope...
                    luaK_patchlist(luaK_jump(), repeat_init);   // and repeat
                }
                leaveblock();   // finish loop
            }

            int exp1()
            {
                var e = new ExpDesc();
                expr(e);
                int k = e.k;
                luaK_exp2nextreg(e);
                return k;
            }

            void forbody(int bas, int line, int nvars, bool isnum)
            {
                var bl = new BlockCnt();
                adjustlocalvars(3);   // control variables
                checknext(TK_DO);
                int prep = isnum ? luaK_codeAsBx(OP_FORPREP, bas, NO_JUMP) : luaK_jump();
                enterblock(bl, false);   // scope for declared variables
                adjustlocalvars(nvars);
                luaK_reserveregs(nvars);
                block();
                leaveblock();   // end of scope for declared variables
                luaK_patchtohere(prep);
                int endfor = isnum ? luaK_codeAsBx(OP_FORLOOP, bas, NO_JUMP) : luaK_codeABC(OP_TFORLOOP, bas, 0, nvars);
                luaK_fixline(line);   // pretend that `OP_FOR' starts the loop
                luaK_patchlist(isnum ? endfor : luaK_jump(), prep + 1);
            }

            void fornum(string varname, int line)
            {
                int bas = fs.freereg;
                new_localvar("(for index)", 0);
                new_localvar("(for limit)", 1);
                new_localvar("(for step)", 2);
                new_localvar(varname, 3);
                checknext('=');
                exp1();   // initial value
                checknext(',');
                exp1();   // limit
                if (testnext(',')) exp1();   // optional step
                else
                {   // default step = 1
                    luaK_codeABx(OP_LOADK, fs.freereg, luaK_numberK(1));
                    luaK_reserveregs(1);
                }
                forbody(bas, line, 1, true);
            }

            void forlist(string indexname)
            {
                var e = new ExpDesc();
                int nvars = 0;
                int bas = fs.freereg;
                // create control variables
                new_localvar("(for generator)", nvars++);
                new_localvar("(for state)", nvars++);
                new_localvar("(for control)", nvars++);
                // create declared variables
                new_localvar(indexname, nvars++);
                while (testnext(',')) new_localvar(str_checkname(), nvars++);
                checknext(TK_IN);
                int line = linenumber;
                adjust_assign(3, explist1(e), e);
                luaK_checkstack(3);   // extra space to call generator
                forbody(bas, line, nvars - 3, false);
            }

            void forstat(int line)
            {
                var bl = new BlockCnt();
                enterblock(bl, true);   // scope for loop and control variables
                LuaXNext();   // skip `for'
                string varname = str_checkname();   // first variable name
                switch (t.token)
                {
                    case '=': fornum(varname, line); break;
                    case ',': case TK_IN: forlist(varname); break;
                    default: throw SyntaxError("'=' or 'in' expected");
                }
                check_match(TK_END, TK_FOR, line);
                leaveblock();   // loop scope (`break' jumps to this point)
            }

            int test_then_block()
            {
                LuaXNext();   // skip IF or ELSEIF
                int condexit = cond();
                checknext(TK_THEN);
                block();   // `then' part
                return condexit;
            }

            void ifstat(int line)
            {
                int escapelist = NO_JUMP;
                int flist = test_then_block();   // IF cond THEN block
                while (t.token == TK_ELSEIF)
                {
                    luaK_concat(ref escapelist, luaK_jump());
                    luaK_patchtohere(flist);
                    flist = test_then_block();   // ELSEIF cond THEN block
                }
                if (t.token == TK_ELSE)
                {
                    luaK_concat(ref escapelist, luaK_jump());
                    luaK_patchtohere(flist);
                    LuaXNext();   // skip ELSE (after patch, for correct line info)
                    block();   // `else' part
                }
                else luaK_concat(ref escapelist, flist);
                luaK_patchtohere(escapelist);
                check_match(TK_END, TK_IF, line);
            }

            void localfunc()
            {
                var v = new ExpDesc();
                var b = new ExpDesc();
                new_localvar(str_checkname(), 0);
                init_exp(v, VLOCAL, fs.freereg);
                luaK_reserveregs(1);
                adjustlocalvars(1);
                body(b, false, linenumber);
                luaK_storevar(v, b);
                // debug information will only see the variable after this point!
                getlocvar(fs.nactvar - 1).StartPc = fs.pc;
            }

            void localstat()
            {
                int nvars = 0;
                int nexps;
                var e = new ExpDesc();
                do new_localvar(str_checkname(), nvars++); while (testnext(','));
                if (testnext('=')) nexps = explist1(e);
                else
                {
                    e.k = VVOID;
                    nexps = 0;
                }
                adjust_assign(nvars, nexps, e);
                adjustlocalvars(nvars);
            }

            bool funcname(ExpDesc v)
            {
                bool needself = false;
                singlevar(v);
                while (t.token == '.') field(v);
                if (t.token == ':')
                {
                    needself = true;
                    field(v);
                }
                return needself;
            }

            void funcstat(int line)
            {
                var v = new ExpDesc();
                var b = new ExpDesc();
                LuaXNext();   // skip FUNCTION
                bool needself = funcname(v);
                body(b, needself, line);
                luaK_storevar(v, b);
                luaK_fixline(line);   // definition `happens' in the first line
            }

            void exprstat()
            {
                var v = new LHS_assign();
                primaryexp(v.v);
                if (v.v.k == VCALL) setcode(v.v, SETARG_C(getcode(v.v), 1));   // call statement uses no results
                else
                {
                    v.prev = null;
                    assignment(v, 1);
                }
            }

            void retstat()
            {
                var e = new ExpDesc();
                int first, nret;   // registers with returned values
                LuaXNext();   // skip RETURN
                if (block_follow(t.token) || t.token == ';') first = nret = 0;   // return no values
                else
                {
                    nret = explist1(e);   // optional return values
                    if (hasmultret(e.k))
                    {
                        luaK_setmultret(e);
                        if (e.k == VCALL && nret == 1) setcode(e, SET_OPCODE(getcode(e), OP_TAILCALL));   // tail call?
                        first = fs.nactvar;
                        nret = LUA_MULTRET;   // return all values
                    }
                    else if (nret == 1) first = luaK_exp2anyreg(e);   // only one single value?
                    else
                    {
                        luaK_exp2nextreg(e);   // values must go to the `stack'
                        first = fs.nactvar;   // return all `active' values
                    }
                }
                luaK_ret(first, nret);
            }

            bool statement()
            {
                int line = linenumber;   // may be needed for error messages
                switch (t.token)
                {
                    case TK_IF: ifstat(line); return false;
                    case TK_WHILE: whilestat(line); return false;
                    case TK_DO:
                        LuaXNext();   // skip DO
                        block();
                        check_match(TK_END, TK_DO, line);
                        return false;
                    case TK_FOR: forstat(line); return false;
                    case TK_REPEAT: repeatstat(line); return false;
                    case TK_FUNCTION: funcstat(line); return false;
                    case TK_LOCAL:
                        LuaXNext();   // skip LOCAL
                        if (testnext(TK_FUNCTION)) localfunc();
                        else localstat();
                        return false;
                    case TK_RETURN:
                        retstat();
                        return true;   // must be last statement
                    case TK_BREAK:
                        LuaXNext();   // skip BREAK
                        breakstat();
                        return true;   // must be last statement
                    default:
                        exprstat();
                        return false;
                }
            }

            void chunk()
            {
                bool islast = false;
                enterlevel();
                while (!islast && !block_follow(t.token))
                {
                    islast = statement();
                    testnext(';');
                    fs.freereg = fs.nactvar;   // free registers
                }
                leavelevel();
            }
        }

        // ------------------------------------------------------------------ dump (ldump.c, Home's format)

        static readonly byte[] Header = { 0x1B, (byte)'L', (byte)'u', (byte)'a', 0x51, 0x00, 0x00, 4, 4, 4, 4, 0 };

        static byte[] Dump(Proto f, bool strip)
        {
            var ms = new MemoryStream();
            ms.Write(Header, 0, Header.Length);
            DumpFunction(ms, f, null, strip);
            return ms.ToArray();
        }

        static void U32(Stream s, uint v)
        {
            s.WriteByte((byte)(v >> 24)); s.WriteByte((byte)(v >> 16)); s.WriteByte((byte)(v >> 8)); s.WriteByte((byte)v);
        }

        static void Str(Stream s, string v)
        {
            if (v == null) { U32(s, 0); return; }
            U32(s, (uint)(v.Length + 1));
            foreach (char c in v) s.WriteByte((byte)c);
            s.WriteByte(0);
        }

        static void DumpFunction(Stream s, Proto f, string p, bool strip)
        {
            Str(s, (f.Source == p || strip) ? null : f.Source);
            U32(s, (uint)f.LineDefined);
            U32(s, (uint)f.LastLineDefined);
            s.WriteByte((byte)f.Nups);
            s.WriteByte((byte)f.NumParams);
            s.WriteByte((byte)f.IsVararg);
            s.WriteByte((byte)f.MaxStackSize);
            U32(s, (uint)f.Code.Count);
            foreach (var i in f.Code) U32(s, i);
            U32(s, (uint)f.K.Count);
            foreach (var k in f.K)
            {
                s.WriteByte(k.Type);
                switch (k.Type)
                {
                    case 1: s.WriteByte(k.B ? (byte)1 : (byte)0); break;
                    case 3: U32(s, (uint)BitConverter.SingleToInt32Bits(k.N)); break;
                    case 4: Str(s, k.S); break;
                }
            }
            U32(s, (uint)f.P.Count);
            foreach (var c in f.P) DumpFunction(s, c, f.Source, strip);
            if (strip) { U32(s, 0); U32(s, 0); U32(s, 0); return; }
            U32(s, (uint)f.LineInfo.Count);
            foreach (var l in f.LineInfo) U32(s, (uint)l);
            U32(s, (uint)f.LocVars.Count);
            foreach (var lv in f.LocVars)
            {
                Str(s, lv.Name);
                U32(s, (uint)lv.StartPc);
                U32(s, (uint)lv.EndPc);
            }
            U32(s, (uint)f.Upvalues.Count);
            foreach (var u in f.Upvalues) Str(s, u);
        }

        // ------------------------------------------------------------------ undump (an already compiled input)

        static Proto Undump(byte[] d, int o, string chunkName)
        {
            string name = chunkName.Length > 0 && (chunkName[0] == '@' || chunkName[0] == '=') ? chunkName.Substring(1)
                : chunkName.Length > 0 && chunkName[0] == 0x1B ? "binary string" : chunkName;
            Exception Bad(string why) => new CompileError($"{name}: {why} in precompiled chunk");
            if (d.Length - o < Header.Length) throw Bad("unexpected end");
            for (int i = 0; i < Header.Length; i++)
                if (d[o + i] != Header[i]) throw Bad("bad header");
            o += Header.Length;
            int depth = 1;
            uint U()
            {
                if (o + 4 > d.Length) throw Bad("unexpected end");
                uint v = ((uint)d[o] << 24) | ((uint)d[o + 1] << 16) | ((uint)d[o + 2] << 8) | d[o + 3];
                o += 4;
                return v;
            }
            int I()
            {
                int v = (int)U();
                if (v < 0) throw Bad("bad integer");
                return v;
            }
            byte B()
            {
                if (o >= d.Length) throw Bad("unexpected end");
                return d[o++];
            }
            string S()
            {
                int size = (int)U();
                if (size == 0) return null;
                if (o + size > d.Length) throw Bad("unexpected end");
                var c = new char[size - 1];
                for (int i = 0; i < size - 1; i++) c[i] = (char)d[o + i];
                o += size;
                return new string(c);
            }
            Proto F(string p)
            {
                if (++depth > LUAI_MAXCCALLS) throw Bad("code too deep");
                var f = new Proto { Source = S() ?? p };
                f.LineDefined = I();
                f.LastLineDefined = I();
                f.Nups = B(); f.NumParams = B(); f.IsVararg = B(); f.MaxStackSize = B();
                int n = I();
                for (int i = 0; i < n; i++) f.Code.Add(U());
                n = I();
                for (int i = 0; i < n; i++)
                {
                    byte t = B();
                    switch (t)
                    {
                        case 0: f.K.Add(new KVal { Type = 0 }); break;
                        case 1: f.K.Add(new KVal { Type = 1, B = B() != 0 }); break;
                        case 3: f.K.Add(new KVal { Type = 3, N = BitConverter.Int32BitsToSingle((int)U()) }); break;
                        case 4: f.K.Add(new KVal { Type = 4, S = S() }); break;
                        default: throw Bad("bad constant");
                    }
                }
                n = I();
                for (int i = 0; i < n; i++) f.P.Add(F(f.Source));
                n = I();
                for (int i = 0; i < n; i++) f.LineInfo.Add(I());
                n = I();
                for (int i = 0; i < n; i++) f.LocVars.Add(new LocVar { Name = S(), StartPc = I(), EndPc = I() });
                n = I();
                for (int i = 0; i < n; i++) f.Upvalues.Add(S());
                depth--;
                return f;
            }
            return F("=?");
        }
    }
}
