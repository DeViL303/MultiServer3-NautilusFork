#nullable disable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

// Better unluac output for stripped Lua 5.1 bytecode (PlayStation Home ships its scripts stripped), with proof.
//
// Stripped .luac files have no local-variable table, so unluac treats every register as a local: the output is
// register-by-register code full of L0_1-style temporaries, and often Lua 5.2 'goto' that Lua 5.1 cannot compile.
// Lua 5.1's compiler is strict about registers (active locals at the bottom, every expression evaluated in
// temporaries above them and consumed once, in stack order), so the local table can be worked out again from the
// code. This file:
//   1. infers each stripped function's locals (register, first and last pc) from the bytecode;
//   2. writes them, with matching upvalue names and placeholder line numbers, into a copy of the .luac;
//   3. decompiles that copy with unluac, which then produces ordinary structured Lua;
//   4. if the whole file fails, decompiles every function on its own to find the ones that fail, tries alternative
//      tables for them, and comments out any 'goto' unluac still needs (those functions are reported unverified);
//   5. recompiles the result with Home's compiler (Lua 5.1.1, float numbers, big-endian) and compares every function
//      with the original: identical code and constants prove the decompiled source is the original program.
namespace Nautilus2027.Formats
{
    public static class HomeLuaRestore
    {
        // ------------------------------------------------------------------ bytecode model

        public sealed class Proto
        {
            public byte[] Source;
            public int LineDefined, LastLineDefined;
            public int Nups, NumParams, IsVararg, MaxStack;
            public uint[] Code = Array.Empty<uint>();
            public List<(byte type, object value)> K = new List<(byte, object)>();
            public List<Proto> P = new List<Proto>();
            public int[] LineInfo = Array.Empty<int>();
            public List<(byte[] name, int start, int end)> LocVars = new List<(byte[], int, int)>();
            public List<byte[]> Upvalues = new List<byte[]>();
            public bool Stripped => LineInfo.Length == 0 && LocVars.Count == 0;
        }

        public sealed class Chunk
        {
            public byte[] Header;
            public bool BigEndian;
            public int IntSize, SizeTSize, InstrSize, NumSize;
            public bool Integral;
            public Proto Main;

            public static Chunk Read(byte[] data)
            {
                if (data.Length < 12 || data[0] != 0x1B || data[1] != (byte)'L' || data[2] != (byte)'u' || data[3] != (byte)'a')
                    throw new InvalidDataException("not a Lua bytecode file");
                if (data[4] != 0x51) throw new InvalidDataException($"Lua version {data[4] >> 4}.{data[4] & 15}, not 5.1");
                var c = new Chunk
                {
                    Header = data.Take(12).ToArray(),
                    BigEndian = data[6] == 0,
                    IntSize = data[7], SizeTSize = data[8], InstrSize = data[9], NumSize = data[10], Integral = data[11] != 0
                };
                int o = 12;
                c.Main = c.ReadProto(data, ref o, null);
                return c;
            }

            ulong U(byte[] d, ref int o, int size)
            {
                if (o + size > d.Length) throw new InvalidDataException("unexpected end of file");
                ulong v = 0;
                for (int i = 0; i < size; i++)
                {
                    int idx = BigEndian ? o + i : o + size - 1 - i;
                    v = (v << 8) | d[idx];
                }
                o += size;
                return v;
            }

            int I(byte[] d, ref int o)
            {
                ulong v = U(d, ref o, IntSize);
                if (IntSize < 8 && (v & (1UL << (8 * IntSize - 1))) != 0) v |= ~0UL << (8 * IntSize);
                return (int)(long)v;
            }

            byte[] S(byte[] d, ref int o)
            {
                int n = (int)U(d, ref o, SizeTSize);
                if (n == 0) return null;
                if (o + n > d.Length) throw new InvalidDataException("unexpected end of file");
                var s = new byte[n - 1];
                Array.Copy(d, o, s, 0, n - 1);
                o += n;
                return s;
            }

            object Num(byte[] d, ref int o)
            {
                ulong raw = U(d, ref o, NumSize);
                if (Integral) return (double)(long)raw;
                if (NumSize == 4) return (double)BitConverter.Int32BitsToSingle((int)(uint)raw);
                return BitConverter.Int64BitsToDouble((long)raw);
            }

            Proto ReadProto(byte[] d, ref int o, byte[] parentSource)
            {
                var f = new Proto();
                f.Source = S(d, ref o) ?? parentSource;
                f.LineDefined = I(d, ref o);
                f.LastLineDefined = I(d, ref o);
                if (o + 4 > d.Length) throw new InvalidDataException("unexpected end of file");
                f.Nups = d[o++]; f.NumParams = d[o++]; f.IsVararg = d[o++]; f.MaxStack = d[o++];
                int n = I(d, ref o);
                f.Code = new uint[n];
                for (int i = 0; i < n; i++) f.Code[i] = (uint)U(d, ref o, InstrSize);
                n = I(d, ref o);
                for (int i = 0; i < n; i++)
                {
                    byte t = d[o++];
                    switch (t)
                    {
                        case 0: f.K.Add((0, null)); break;
                        case 1: f.K.Add((1, d[o++] != 0)); break;
                        case 3: f.K.Add((3, Num(d, ref o))); break;
                        case 4: f.K.Add((4, S(d, ref o))); break;
                        default: throw new InvalidDataException($"bad constant type {t}");
                    }
                }
                n = I(d, ref o);
                for (int i = 0; i < n; i++) f.P.Add(ReadProto(d, ref o, f.Source));
                n = I(d, ref o);
                f.LineInfo = new int[n];
                for (int i = 0; i < n; i++) f.LineInfo[i] = I(d, ref o);
                n = I(d, ref o);
                for (int i = 0; i < n; i++) { var nm = S(d, ref o); int s = I(d, ref o), e = I(d, ref o); f.LocVars.Add((nm, s, e)); }
                n = I(d, ref o);
                for (int i = 0; i < n; i++) f.Upvalues.Add(S(d, ref o));
                return f;
            }

            public byte[] Write()
            {
                var ms = new MemoryStream();
                ms.Write(Header, 0, Header.Length);
                WriteProto(ms, Main, null);
                return ms.ToArray();
            }

            void WU(Stream s, ulong v, int size)
            {
                var b = new byte[size];
                for (int i = 0; i < size; i++) b[BigEndian ? size - 1 - i : i] = (byte)(v >> (8 * i));
                s.Write(b, 0, size);
            }

            void WI(Stream s, int v) => WU(s, (ulong)(long)v & (IntSize >= 8 ? ulong.MaxValue : ((1UL << (8 * IntSize)) - 1)), IntSize);

            void WS(Stream s, byte[] str)
            {
                if (str == null) { WU(s, 0, SizeTSize); return; }
                WU(s, (ulong)str.Length + 1, SizeTSize);
                s.Write(str, 0, str.Length);
                s.WriteByte(0);
            }

            void WN(Stream s, double v)
            {
                if (Integral) WU(s, (ulong)(long)v, NumSize);
                else if (NumSize == 4) WU(s, (uint)BitConverter.SingleToInt32Bits((float)v), 4);
                else WU(s, (ulong)BitConverter.DoubleToInt64Bits(v), NumSize);
            }

            void WriteProto(Stream s, Proto f, byte[] parentSource)
            {
                WS(s, f.Source != null && parentSource != null && f.Source.SequenceEqual(parentSource) ? null : f.Source);
                WI(s, f.LineDefined); WI(s, f.LastLineDefined);
                s.WriteByte((byte)f.Nups); s.WriteByte((byte)f.NumParams); s.WriteByte((byte)f.IsVararg); s.WriteByte((byte)f.MaxStack);
                WI(s, f.Code.Length);
                foreach (var i in f.Code) WU(s, i, InstrSize);
                WI(s, f.K.Count);
                foreach (var (t, v) in f.K)
                {
                    s.WriteByte(t);
                    if (t == 1) s.WriteByte((byte)((bool)v ? 1 : 0));
                    else if (t == 3) WN(s, (double)v);
                    else if (t == 4) WS(s, (byte[])v);
                }
                WI(s, f.P.Count);
                foreach (var c in f.P) WriteProto(s, c, f.Source);
                WI(s, f.LineInfo.Length);
                foreach (var x in f.LineInfo) WI(s, x);
                WI(s, f.LocVars.Count);
                foreach (var (nm, st, en) in f.LocVars) { WS(s, nm); WI(s, st); WI(s, en); }
                WI(s, f.Upvalues.Count);
                foreach (var u in f.Upvalues) WS(s, u);
            }
        }

        public static List<(string path, Proto f)> Flat(Proto f, string path = "main", List<(string, Proto)> acc = null)
        {
            acc ??= new List<(string, Proto)>();
            acc.Add((path, f));
            for (int i = 0; i < f.P.Count; i++) Flat(f.P[i], path + "." + i, acc);
            return acc;
        }

        // ------------------------------------------------------------------ instructions

        const int MOVE = 0, LOADK = 1, LOADBOOL = 2, LOADNIL = 3, GETUPVAL = 4, GETGLOBAL = 5, GETTABLE = 6, SETGLOBAL = 7,
            SETUPVAL = 8, SETTABLE = 9, NEWTABLE = 10, SELF = 11, ADD = 12, SUB = 13, MUL = 14, DIV = 15, MOD = 16, POW = 17,
            UNM = 18, NOT = 19, LEN = 20, CONCAT = 21, JMP = 22, EQ = 23, LT = 24, LE = 25, TEST = 26, TESTSET = 27, CALL = 28,
            TAILCALL = 29, RETURN = 30, FORLOOP = 31, FORPREP = 32, TFORLOOP = 33, SETLIST = 34, CLOSE = 35, CLOSURE = 36, VARARG = 37;

        static readonly string OffSwitches = Environment.GetEnvironmentVariable("NAUTILUS_LUARESTORE_OFF") ?? "";
        static bool Off(string what) => OffSwitches.Contains(what);   // test switches for measuring rules one at a time

        static bool IsArith(int op) => op >= ADD && op <= POW;
        static bool IsTest(int op) => op == EQ || op == LT || op == LE || op == TEST || op == TESTSET;

        sealed class Ins
        {
            public int Pc, Op, A, B, C, Bx, Sbx;
            public List<int> Reads = new List<int>(), Writes = new List<int>(), Succ = new List<int>();
            public bool Pseudo;
        }

        static List<Ins> Analyse(Proto f)
        {
            int n = f.Code.Length;
            var ins = new List<Ins>(n);
            for (int pc = 0; pc < n; pc++)
            {
                uint raw = f.Code[pc];
                var i = new Ins { Pc = pc, Op = (int)(raw & 0x3F), A = (int)((raw >> 6) & 0xFF), C = (int)((raw >> 14) & 0x1FF), B = (int)((raw >> 23) & 0x1FF), Bx = (int)((raw >> 14) & 0x3FFFF) };
                i.Sbx = i.Bx - 131071;
                ins.Add(i);
            }
            for (int pc = 0; pc < n; pc++)
            {
                if (ins[pc].Op == CLOSURE && ins[pc].Bx < f.P.Count)
                {
                    int nups = f.P[ins[pc].Bx].Nups;
                    for (int j = 1; j <= nups; j++) if (pc + j < n) ins[pc + j].Pseudo = true;
                    pc += nups;
                }
            }
            int? top = null;
            foreach (var i in ins)
            {
                int op = i.Op, a = i.A, b = i.B, c = i.C, pc = i.Pc;
                var R = i.Reads; var W = i.Writes;
                if (i.Pseudo) continue;
                switch (op)
                {
                    case MOVE: R.Add(b); W.Add(a); break;
                    case LOADK: case GETUPVAL: case GETGLOBAL: case NEWTABLE: case CLOSURE: case LOADBOOL: W.Add(a); break;
                    case LOADNIL: for (int r = a; r <= b; r++) W.Add(r); break;
                    case GETTABLE: R.Add(b); if (c < 256) R.Add(c); W.Add(a); break;
                    case SETGLOBAL: case SETUPVAL: R.Add(a); break;
                    case SETTABLE: R.Add(a); if (b < 256) R.Add(b); if (c < 256) R.Add(c); break;
                    case SELF: R.Add(b); if (c < 256) R.Add(c); W.Add(a); W.Add(a + 1); break;
                    case UNM: case NOT: case LEN: R.Add(b); W.Add(a); break;
                    case CONCAT: for (int r = b; r <= c; r++) R.Add(r); W.Add(a); break;
                    case EQ: case LT: case LE: if (b < 256) R.Add(b); if (c < 256) R.Add(c); break;
                    case TEST: R.Add(a); break;
                    case TESTSET: R.Add(b); W.Add(a); break;
                    case CALL: case TAILCALL:
                        {
                            int last = b != 0 ? a + b - 1 : Math.Max(top ?? a, a);
                            for (int r = a; r <= last; r++) R.Add(r);
                            if (op == CALL && c != 1) { if (c != 0) for (int r = a; r < a + c - 1; r++) W.Add(r); else W.Add(a); }
                            break;
                        }
                    case RETURN: { int last = b != 0 ? a + b - 2 : Math.Max(top ?? a, a); for (int r = a; r <= last; r++) R.Add(r); break; }
                    case VARARG: if (b != 0) for (int r = a; r < a + b - 1; r++) W.Add(r); else W.Add(a); break;
                    case FORPREP: R.Add(a); R.Add(a + 1); R.Add(a + 2); W.Add(a); W.Add(a + 1); W.Add(a + 2); break;
                    case FORLOOP: R.Add(a); R.Add(a + 1); R.Add(a + 2); W.Add(a); W.Add(a + 3); break;
                    case TFORLOOP: R.Add(a); R.Add(a + 1); R.Add(a + 2); for (int r = a + 3; r < a + 3 + c; r++) W.Add(r); break;
                    case SETLIST: { int last = b != 0 ? a + b : Math.Max(top ?? a, a); for (int r = a; r <= last; r++) R.Add(r); break; }
                    default: if (IsArith(op)) { if (b < 256) R.Add(b); if (c < 256) R.Add(c); W.Add(a); } break;
                }
                if (op == JMP) i.Succ.Add(pc + 1 + i.Sbx);
                else if (IsTest(op)) { i.Succ.Add(pc + 1); i.Succ.Add(pc + 2); }
                else if (op == LOADBOOL && c != 0) i.Succ.Add(pc + 2);
                else if (op == FORLOOP) { i.Succ.Add(pc + 1 + i.Sbx); i.Succ.Add(pc + 1); }
                else if (op == FORPREP) i.Succ.Add(pc + 1 + i.Sbx);
                else if (op == TFORLOOP) { i.Succ.Add(pc + 1); i.Succ.Add(pc + 2); }
                else if (op == RETURN || op == TAILCALL) { }
                else if (op == CLOSURE) i.Succ.Add(pc + 1 + (i.Bx < f.P.Count ? f.P[i.Bx].Nups : 0));
                else i.Succ.Add(pc + 1);
                i.Succ.RemoveAll(s => s < 0 || s >= n);
                if ((op == CALL && c == 0) || (op == VARARG && b == 0)) top = a;
                else if ((op == CALL || op == TAILCALL || op == RETURN || op == SETLIST) && b == 0) top = null;
            }
            return ins;
        }

        sealed class Def
        {
            public int Pc, Reg;
            public HashSet<int> Uses;
            public bool? Temp;
            public string Why = "";
        }

        static HashSet<int> DefUses(List<Ins> ins, int pc, int r)
        {
            var uses = new HashSet<int>();
            var seen = new HashSet<int>();
            var first = ins[pc];
            var stack = new Stack<int>(first.Op == TESTSET && first.Succ.Count > 0 ? new[] { first.Succ[0] } : first.Succ.ToArray());
            while (stack.Count > 0)
            {
                int p = stack.Pop();
                if (!seen.Add(p)) continue;
                var i = ins[p];
                if (i.Reads.Contains(r)) uses.Add(p);
                if (i.Writes.Contains(r))
                {
                    if (i.Op == TESTSET && i.Succ.Count > 1) stack.Push(i.Succ[1]);
                    continue;
                }
                foreach (var s in i.Succ) stack.Push(s);
            }
            return uses;
        }

        static Dictionary<(int, int), Def> Classify(List<Ins> ins)
        {
            int n = ins.Count;
            var defs = new Dictionary<(int, int), Def>();
            foreach (var i in ins)
            {
                if (i.Pseudo) continue;
                foreach (var r in i.Writes)
                    defs[(i.Pc, r)] = new Def { Pc = i.Pc, Reg = r, Uses = DefUses(ins, i.Pc, r) };
            }
            var reach = new Dictionary<(int, int), int>();
            foreach (var d in defs.Values)
                foreach (var u in d.Uses)
                    reach[(u, d.Reg)] = reach.TryGetValue((u, d.Reg), out int m) ? Math.Max(m, d.Pc) : d.Pc;
            // every definition reaching each use (for the store-join rule)
            var reachAll = new Dictionary<(int, int), List<int>>();
            foreach (var d in defs.Values)
                foreach (var u in d.Uses)
                {
                    if (!reachAll.TryGetValue((u, d.Reg), out var lst)) reachAll[(u, d.Reg)] = lst = new List<int>();
                    lst.Add(d.Pc);
                }
            List<int> WritesAt(int p) => ins[p].Pseudo ? new List<int>() : ins[p].Writes;
            var kfirst = FirstConstRefs(ins);

            foreach (var d in defs.Values)
            {
                var i = ins[d.Pc];
                int r = d.Reg;
                if (i.Op == FORLOOP || i.Op == TFORLOOP || i.Op == FORPREP) { d.Temp = false; d.Why = "loop"; continue; }
                if (i.Op == MOVE && i.B > i.A) { d.Temp = false; d.Why = "store-down"; continue; }
                if (d.Uses.Count == 0) { d.Temp = false; d.Why = "unused"; continue; }
                if (d.Uses.Min() <= d.Pc || d.Uses.Any(u => reach[(u, r)] >= u && reach[(u, r)] != d.Pc)) { d.Temp = false; d.Why = "loop-carried"; continue; }   // x = x + 1 in a loop reaches itself
                // only the stores inside the constructor { ... } fill it; later t.x = ... are real uses
                int ctorEnd = i.Op == NEWTABLE && (i.B != 0 || i.C != 0) ? CtorEnd(ins, d.Pc, r) : d.Pc + 1;
                var consumers = d.Uses.Where(u => !(ins[u].Op == TEST && ins[u].A == r)
                    && !(ins[u].Op == TESTSET && ins[u].B == r && ins[u].A == r)
                    && !(i.Op == NEWTABLE && ins[u].Op == SETLIST && ins[u].A == r)
                    && !(u < ctorEnd && ins[u].Op == SETTABLE && ins[u].A == r)).ToList();
                var peeks = d.Uses.Where(u => !consumers.Contains(u)).ToList();
                // local t = { ... } that nothing reads afterwards: a temporary table is always consumed
                if (consumers.Count == 0 && !Off("unusedctor") && i.Op == NEWTABLE
                    && peeks.All(u => (ins[u].Op == SETTABLE || ins[u].Op == SETLIST) && ins[u].A == r))
                { d.Temp = false; d.Why = "unused-table"; continue; }
                // local x = f(); if not x then x = g() end; return x: an `or` would compute g() in r itself, so a value moved
                // down into r meeting this one at the same reader means r is a local
                if (!Off("storejoin") && peeks.Count > 0 && consumers.Any(u => reachAll.TryGetValue((u, r), out var qs)
                        && qs.Any(q => q != d.Pc && !ins[q].Pseudo && ins[q].Op == MOVE && ins[q].A == r && ins[q].B > r)))
                { d.Temp = false; d.Why = "store-join"; continue; }
                if (consumers.Count == 0) consumers = new List<int> { peeks.Max() };
                if (consumers.Count != 1) { d.Temp = false; d.Why = "multi-use"; continue; }
                int uu = consumers[0];
                var U = ins[uu];
                // local ui = self; ui.x = v: indexing a local uses its own register, so a copy made only to be indexed is a local
                if (!Off("alias") && i.Op == MOVE && ((U.Op == SETTABLE && U.A == r) || ((U.Op == GETTABLE || U.Op == SELF) && U.B == r)))
                { d.Temp = false; d.Why = "alias"; continue; }
                // local dt = dt; dt = dt / 2: an operator reads any register directly, so a copy made only to be operated on is a local
                if (!Off("movearith") && i.Op == MOVE && i.B < r && (IsArith(U.Op) || U.Op == UNM || U.Op == NOT || U.Op == LEN || U.Op == EQ || U.Op == LT || U.Op == LE)
                    && U.Reads.Contains(r) && !JumpBetween(ins, d.Pc, uu))
                { d.Temp = false; d.Why = "copy-operand"; continue; }
                // t[x] = x: one instruction reads the value in two operands; a temporary is used once (t[f()] = f() calls twice)
                if (!Off("doubleread") && ReadsTwice(ins[uu], r)) { d.Temp = false; d.Why = "read-twice"; continue; }
                // a temporary is consumed on every path; this value can reach the end of the function unread
                if (!Off("escape") && Escapes(ins, d.Pc, uu, r)) { d.Temp = false; d.Why = "escapes"; continue; }
                // t.k = <expr> adds the constant "k" before the expression's constants; if the expression's new constants come
                // first, the value was computed by an earlier statement (local x = <expr>; t.k = x)
                if (!Off("korder") && KeyParsedLater(ins, kfirst, d.Pc, uu, r)) { d.Temp = false; d.Why = "constant-order"; continue; }
                // x = 0; ... x + y: a constant used directly is encoded in the instruction (RK operand), so a constant loaded
                // into a register and read through an RK slot was held in a local
                if (!Off("rkconst") && ConstLoad(ins, d.Pc, r) && RkSlotUse(U, r) && Straight(ins, d.Pc, uu) && MaxKBefore(ins, uu) < 250)
                { d.Temp = false; d.Why = "constant-held"; continue; }
                // local ok = a == b; if ok then: a condition used directly compiles to compare-and-jump, so a materialised
                // true/false pair that is then tested was stored in a local
                if (!Off("booltest") && i.Op == LOADBOOL && U.Op == TEST && U.A == r && d.Pc >= 1 && ins[d.Pc - 1].Op == LOADBOOL
                    && ins[d.Pc - 1].A == r && ins[d.Pc - 1].C != 0)
                { d.Temp = false; d.Why = "bool-tested"; continue; }
                if (GuardedUse(ins, peeks, uu, r)) { d.Temp = false; d.Why = "tested-then-used"; continue; }
                if (CondReassigned(ins, d.Pc, uu, r)) { d.Temp = false; d.Why = "if-assigned"; continue; }
                if (OperandOrderBroken(ins, d.Pc, uu, r))
                {
                    // t[k] = v evaluates table, key, value in that order (t[k]: table then key): an operand below one computed
                    // later was computed earlier, so it is held in a local (local p = {...}; self.Func[k] = p)
                    d.Temp = false; d.Why = "operand-order"; continue;
                }
                if ((U.Op == FORPREP || U.Op == TFORLOOP) && U.A <= r && r <= U.A + 2) { d.Temp = true; d.Why = "loop-init"; continue; }
                if (U.Pseudo) { d.Temp = false; d.Why = "captured"; continue; }
                if (U.Op == MOVE && U.A > r) { d.Temp = false; d.Why = "copied-up"; continue; }
                if ((U.Op == GETTABLE || U.Op == UNM || U.Op == NOT || U.Op == LEN || U.Op == CONCAT || IsArith(U.Op)) && U.A > r
                    && !(!Off("rklate") && RkLateBetween(ins, defs, d.Pc, uu, r))) { d.Temp = false; d.Why = "lifted"; continue; }
                if (U.Op == SELF && U.A > r) { d.Temp = false; d.Why = "lifted"; continue; }
                bool ok = true;
                int tail = uu;   // a, b = f(): results stored downwards one after another; those stores are one statement
                bool StoreDown(int q) => ins[q].Op == MOVE && ins[q].B > ins[q].A;
                while (tail - 1 > d.Pc && StoreDown(tail - 1) && StoreDown(uu)) tail--;
                bool Store(int q) => !ins[q].Pseudo && (ins[q].Op == SETGLOBAL || ins[q].Op == SETUPVAL || ins[q].Op == SETTABLE || StoreDown(q));
                bool StoreFromAbove(int q)
                {
                    var j = ins[q];
                    if (j.Pseudo) return false;
                    if (j.Op == MOVE) return j.B > j.A && j.B > r;
                    if (j.Op == SETGLOBAL || j.Op == SETUPVAL) return j.A > r;
                    if (j.Op == SETTABLE) return j.C < 256 && j.C > r;
                    return false;
                }
                // x.k, y = f(): the earlier stores of the run take registers above r
                if (!Off("storetail") && tail == uu && Store(uu))
                    while (tail - 1 > d.Pc && StoreFromAbove(tail - 1)) tail--;
                int runEnd = uu;   // a.x, a.y = f(): the stores run in reverse order, so values may be consumed after u in that run
                while (Store(uu) && runEnd + 1 < n && Store(runEnd + 1) && MultiStorePair(ins, runEnd, runEnd + 1)) runEnd++;
                // (1.2 * t.k past 255 constants: Home's compiler loads 1.2 into a register above the index before indexing;
                // a constant loaded only for an operand slot stays a temporary)
                bool rkLate = i.Op == LOADK && d.Uses.All(x => RkSlotUse(ins[x], r)) && !RkJoin(ins, d.Pc, d.Uses);
                // x, y = x or 800, y or 100: the last value is stored straight into its target (y's register) before the other
                // stores, so a lower register is written in between; allowed when it is an existing local the value read first
                var lastDirect = new HashSet<int>();
                if (!Off("lastdirect") && ((U.Op == SETGLOBAL || U.Op == SETUPVAL) && U.A == r || U.Op == MOVE && U.B == r && U.A < r))
                {
                    var seenRead = new HashSet<int>();
                    for (int q = d.Pc + 1; q < uu; q++)
                    {
                        if (ins[q].Pseudo) continue;
                        foreach (var x in ins[q].Reads) if (x < r) seenRead.Add(x);
                        foreach (var w in ins[q].Writes) if (w < r && seenRead.Contains(w)) lastDirect.Add(w);
                    }
                }
                for (int p = d.Pc + 1; p < tail && ok; p++)
                {
                    if (ins[p].Pseudo) continue;
                    foreach (var w in WritesAt(p))
                    {
                        if (w < r && !(!Off("rklate") && rkLate) && !lastDirect.Contains(w)) { ok = false; break; }
                        if (w > r && defs.TryGetValue((p, w), out var dd) && (dd.Uses.Count == 0 || dd.Uses.Max() > runEnd)
                            && !(!Off("rklate") && ins[p].Op == LOADK && dd.Uses.Count > 0 && dd.Uses.All(x => RkSlotUse(ins[x], w)) && !RkJoin(ins, p, dd.Uses))) { ok = false; break; }
                    }
                }
                if (!ok) { d.Temp = false; d.Why = "stack"; continue; }
                // t.k = v, f(): an extra value is computed (and dropped) after v but before the store, so v stays a temporary
                if (!Off("extraval") && ExtraValue(ins, kfirst, d.Pc, uu, r)) { d.Temp = true; d.Why = "extra-value"; continue; }
                if (!Off("spans") && SpansStatement(ins, d.Pc, uu, r)) { d.Temp = false; d.Why = "spans-statement"; continue; }
                // local x = a + b; if c then x = -x end: a temporary is consumed before a test or after the join, never inside
                // the part a test skips
                if (!Off("inbranch") && ReadInBranch(ins, d.Pc, uu, r)) { d.Temp = false; d.Why = "in-branch"; continue; }
                // local done = false; if a then if b then end end; return done: a temporary only lives across the jumps of an
                // expression whose value lands above it and is read together with it (f(t, a and b))
                if (!Off("spansbranch") && SpansBranch(ins, d.Pc, uu, r)) { d.Temp = false; d.Why = "spans-branch"; continue; }
                // a constant loaded into a register only because the constant table is past 255 entries (an RK operand)
                bool rkOverflow = i.Op == LOADK && RkSlotUse(U, r);
                if (!U.Writes.Contains(r) && !(U.Op == CALL && U.A <= r) && ((!Off("lowok") && !rkOverflow) || !U.Writes.Any(w => w < r)))
                {
                    bool occupied = false;
                    int fwd = -1;   // furthest forward jump seen: an early `return` inside an if continues after the if
                    for (int p = uu + 1; p < n; p++)
                    {
                        if (ins[p].Pseudo) continue;
                        // the test's own jump: carry on into the part it guards, which runs with r as it is
                        if (!Off("testocc") && p == uu + 1 && IsTest(U.Op) && ins[p].Op == JMP)
                        {
                            if (ins[p].Sbx > 0) fwd = Math.Max(fwd, p + 1 + ins[p].Sbx);
                            continue;
                        }
                        var ws = WritesAt(p).Where(w => w >= r).ToList();
                        // e:GetHour() past 255 constants: the method name goes above the call's two registers
                        if (!Off("rklate") && ins[p].Op == LOADK && ws.Count > 0 && ins[p].A > r
                            && defs.TryGetValue((p, ins[p].A), out var dk) && dk.Uses.Count > 0 && dk.Uses.All(x => RkSlotUse(ins[x], ins[p].A)) && !RkJoin(ins, p, dk.Uses))
                            continue;
                        if (ins[p].Reads.Contains(r) && !ins[p].Writes.Contains(r)) break;
                        if (ws.Count > 0)
                        {
                            if (!ws.Contains(r) && ws.Min() > r && ins[p].Op != FORLOOP && ins[p].Op != TFORLOOP) occupied = true;
                            break;
                        }
                        if (ins[p].Op == JMP && ins[p].Sbx > 0) fwd = Math.Max(fwd, p + 1 + ins[p].Sbx);
                        if (ins[p].Op == RETURN || ins[p].Op == TAILCALL || (ins[p].Op == JMP && ins[p].Sbx < 0))
                        {
                            var rt = ins[p];
                            if (!Off("retskip") && rt.Op == RETURN && fwd > p && !(rt.A <= r && (rt.B == 0 || r < rt.A + rt.B - 1)))
                            { p = fwd - 1; continue; }
                            break;
                        }
                    }
                    if (occupied) { d.Temp = false; d.Why = "occupied"; continue; }
                }
                d.Temp = true; d.Why = "temp";
            }
            foreach (var d in defs.Values)
            {
                if (d.Why != "occupied") continue;
                int r = d.Reg, u = d.Uses.Max();
                for (int p = u + 1; p < n; p++)
                {
                    var i = ins[p];
                    if (i.Pseudo) continue;
                    if (i.Op == FORPREP && i.A <= r && r <= i.A + 3) { d.Temp = true; d.Why = "temp(freed)"; break; }
                    if (i.Writes.Any(w => w < r && defs.TryGetValue((p, w), out var dw) && dw.Temp == true)) { d.Temp = true; d.Why = "temp(freed)"; break; }
                    if (i.Writes.Any(w => w >= r)) break;
                    if (i.Op == RETURN || i.Op == TAILCALL || (i.Op == JMP && i.Sbx < 0)) break;
                }
            }
            return defs;
        }

        /// <summary>A temporary lives inside one statement; a whole statement between its write and its use means the
        /// value is held in a local (local x = false / if ... then x = true end / return x).</summary>
        static bool SpansStatement(List<Ins> ins, int d, int u, int r = -1)
        {
            bool Store(int q) { var j = ins[q]; return j.Op == SETGLOBAL || j.Op == SETUPVAL || j.Op == SETTABLE || (j.Op == MOVE && j.B > j.A); }
            int tail = u;   // a, b = x, y: every value is computed first, then stored one after another; that run is one statement
            while (tail - 1 > d && Store(tail - 1) && Store(u) && MultiStorePair(ins, tail - 1, tail)) tail--;
            // n, G = n + 1, m: G's value is the local m itself (no code), stored before n's temporary in reverse order
            if (!Off("mixstore") && r >= 0 && ins[u].Op == MOVE && ins[u].B == r && ins[u].A < r)
                while (tail - 1 > d && !ins[tail - 1].Pseudo && (ins[tail - 1].Op == SETGLOBAL || ins[tail - 1].Op == SETUPVAL) && ins[tail - 1].A < r)
                    tail--;
            for (int p = d + 1; p < tail; p++)
            {
                var i = ins[p];
                if (i.Pseudo) continue;
                if (i.Op == SETGLOBAL || i.Op == SETUPVAL || i.Op == RETURN || i.Op == TAILCALL || i.Op == FORPREP || i.Op == FORLOOP
                    || i.Op == TFORLOOP || i.Op == CLOSE || (i.Op == CALL && i.C == 1) || (i.Op == JMP && i.Sbx < 0)) return true;
                if (i.Op == SETTABLE && !IsCtorFill(ins, p)) return true;
            }
            return false;
        }

        /// <summary>if x and ... then x.damage = ... end: x is tested, then used inside the block that test guards. A temporary
        /// cannot be both; in an and/or value chain the guarded part rewrites the value instead.</summary>
        static bool GuardedUse(List<Ins> ins, List<int> peeks, int u, int r)
        {
            foreach (var p in peeks)
            {
                var i = ins[p];
                if (i.Op != TEST || i.A != r || p + 1 >= ins.Count || ins[p + 1].Op != JMP || ins[p + 1].Sbx <= 0) continue;
                int t = p + 2 + ins[p + 1].Sbx;
                if (p < u && u < t)
                {
                    bool written = false;
                    for (int q = p + 2; q < t && q < ins.Count; q++) if (!ins[q].Pseudo && ins[q].Writes.Contains(r)) { written = true; break; }
                    if (!written) return true;
                }
            }
            return false;
        }

        static int? StoreVal(Ins j)
        {
            if (j.Op == SETTABLE) return j.C < 256 ? j.C : (int?)null;
            if (j.Op == SETGLOBAL || j.Op == SETUPVAL) return j.A;
            if (j.Op == MOVE) return j.B;
            return null;
        }

        /// <summary>Two stores belong to one a, b = x, y statement only if the earlier one stores the higher register (a multiple
        /// assignment stores its values last-first); a constant, stored straight from K, fits either way.</summary>
        static bool MultiStorePair(List<Ins> ins, int earlier, int later)
        {
            int? a = StoreVal(ins[earlier]), b = StoreVal(ins[later]);
            if (a == null || b == null || a > b) return true;
            // the last value may be stored straight from a local's register; the field names then tell: the targets' keys are
            // numbered in source order and a multiple assignment stores them in reverse
            var x = ins[earlier]; var y = ins[later];
            if (!Off("uporder") && x.Op == SETUPVAL && y.Op == SETUPVAL) return x.B > y.B;     // upvalue indexes follow first mention
            if (!Off("uporder") && x.Op == SETGLOBAL && y.Op == SETGLOBAL) return x.Bx > y.Bx; // so do the constants of global names
            return x.Op == SETTABLE && y.Op == SETTABLE && x.B >= 256 && y.B >= 256 && x.B > y.B;
        }

        /// <summary>local found = false; if f() then found = true end: the first test after the value checks another register
        /// and its jump skips a write to r. An and/or chain always tests its own value first, so this is an if statement.</summary>
        static bool CondReassigned(List<Ins> ins, int d, int u, int r)
        {
            if (!Off("tschain") && ins[d].Op == TESTSET) return false;   // the value is itself a link of an and/or chain
            for (int p = d + 1; p < u; p++)
            {
                var i = ins[p];
                if (i.Pseudo || !IsTest(i.Op)) continue;
                if (i.Reads.Contains(r) || (i.Op == TESTSET && i.A == r)) return false;
                if (p + 1 < ins.Count && ins[p + 1].Op == JMP && ins[p + 1].Sbx > 0)
                {
                    int t = p + 2 + ins[p + 1].Sbx;
                    for (int q = p + 2; q < Math.Min(t, u); q++) if (!ins[q].Pseudo && ins[q].Writes.Contains(r)) return true;
                    return false;
                }
                return false;
            }
            return false;
        }

        static bool OperandOrderBroken(List<Ins> ins, int d, int u, int r)
        {
            var U = ins[u];
            var order = new List<int>();
            if (U.Op == SETTABLE) { order.Add(U.A); if (U.B < 256) order.Add(U.B); if (U.C < 256) order.Add(U.C); }
            else if (U.Op == GETTABLE) { order.Add(U.B); if (U.C < 256) order.Add(U.C); }
            else if (IsArith(U.Op)) { if (U.B < 256) order.Add(U.B); if (U.C < 256) order.Add(U.C); }   // a + b: left operand first (comparisons can be swapped: a > b is b < a)
            int idx = order.IndexOf(r);
            if (idx < 0) return false;
            foreach (var w in order.Take(idx))
                if (w > r)
                    for (int q = d + 1; q < u; q++) if (!ins[q].Pseudo && ins[q].Writes.Contains(w)) return true;
            return false;
        }

        static bool StmtLike(List<Ins> ins, Ins i, int d)
        {
            if (i.Op == SETGLOBAL || i.Op == SETUPVAL || i.Op == RETURN || i.Op == TAILCALL || i.Op == FORPREP || i.Op == FORLOOP
                || i.Op == TFORLOOP || i.Op == CLOSE || (i.Op == CALL && i.C == 1) || (i.Op == JMP && i.Sbx < 0)) return true;
            if (i.Op == SETTABLE && !IsCtorFill(ins, i.Pc)) return true;
            return false;
        }

        /// <summary>SETTABLE at p fills a table constructor when the last write to its table register was the NEWTABLE.</summary>
        static bool IsCtorFill(List<Ins> ins, int p)
        {
            int a = ins[p].A;
            for (int q = p - 1; q >= 0; q--)
            {
                var j = ins[q];
                if (j.Pseudo || !j.Writes.Contains(a)) continue;
                // inside the constructor's extent (its size hint bounds it), not a later t.x = ... on a table made earlier
                return j.Op == NEWTABLE && p < CtorEnd(ins, q, a);
            }
            return false;
        }

        static List<(int s, int t, string kind)> Blocks(List<Ins> ins)
        {
            var outb = new List<(int, int, string)>();
            var lastBack = new Dictionary<int, int>();
            foreach (var i in ins)
                if (!i.Pseudo && i.Op == JMP && i.Sbx < 0)
                {
                    int t = i.Pc + 1 + i.Sbx;
                    lastBack[t] = lastBack.TryGetValue(t, out int m) ? Math.Max(m, i.Pc) : i.Pc;
                }
            var reached = new HashSet<int>();
            foreach (var i in ins) if (!i.Pseudo) reached.UnionWith(i.Succ);
            foreach (var i in ins)
            {
                if (i.Pseudo) continue;
                int pc = i.Pc;
                if (i.Op == FORPREP) outb.Add((pc + 1, pc + 1 + i.Sbx, "for"));
                else if (i.Op == JMP)
                {
                    int t = pc + 1 + i.Sbx;
                    var prev = pc > 0 ? ins[pc - 1] : null;
                    if (t <= pc)
                    {
                        if (prev != null && prev.Op == TFORLOOP) continue;
                        if (!lastBack.TryGetValue(t, out int lb) || lb != pc) continue;
                        if (prev != null && IsTest(prev.Op) && !prev.Pseudo) outb.Add((t, pc + 1, "repeat"));
                        else outb.Add((t, pc, "while"));
                    }
                    else
                    {
                        if (IsTforEntry(ins, pc)) { outb.Add((pc + 1, t, "tfor")); continue; }
                        // `if false then` compiles to a bare jump over the then part, which nothing else reaches
                        // (the jump itself must be reachable: Lua emits the skip over an else even after a return or break)
                        bool dead = !Off("iffalse") && t - 1 > pc && !reached.Contains(pc + 1) && (pc == 0 || reached.Contains(pc))
                            && !(prev != null && IsTest(prev.Op));
                        if (dead && t - 1 < ins.Count && !ins[t - 1].Pseudo
                            && (ins[t - 1].Op == FORLOOP || (ins[t - 1].Op == JMP && ins[t - 1].Sbx < 0)))
                            dead = false;   // the jump skips a loop's tail: a break, not `if false then`
                        if (dead && ins.Any(q => !q.Pseudo && ((q.Pc != pc && !(pc < q.Pc && q.Pc < t) && q.Succ.Any(x => pc < x && x < t))
                                                              || (pc < q.Pc && q.Pc < t && q.Succ.Any(x => x <= pc)))))
                            dead = false;   // a dead then part is self-contained: no jumps in from outside, none back before it
                        if (dead && ins.Skip(pc + 1).Take(t - pc + 1).Any(q => !q.Pseudo && q.Op == LOADBOOL && q.C != 0))
                            dead = false;   // x = c and true or y: a boolean being made, not `if false then`
                        if (dead && t == pc + 2 && ins[pc + 1].Op == JMP)
                            dead = false;   // if c then A else break end: the test jumps past the break, left alone after the skip
                        if ((prev != null && IsTest(prev.Op) && !prev.Pseudo) || dead)
                        {
                            int e = t;
                            if (t - 1 > pc && t - 1 < ins.Count && ins[t - 1].Op == JMP && !ins[t - 1].Pseudo && ins[t - 1].Sbx >= 0
                                && !ExitsLoop(ins, pc, t, t + ins[t - 1].Sbx)
                                // (a jump right after a test is that test's own, as in an empty if c then end; not an else skip)
                                && !(!Off("testjmp") && t - 2 > pc && IsTest(ins[t - 2].Op) && !ins[t - 2].Pseudo))
                            {
                                e = t - 1;
                                outb.Add((t, t + ins[t - 1].Sbx, "else"));
                            }
                            outb.Add((pc + 1, e, "then"));
                        }
                    }
                }
            }
            if (!Off("thenclip"))
            {
                // if c then A end break: the break's jump absorbs the if's pending false exit (luaK_jump merges the
                // jumps to here), so the test jumps straight to the loop exit. A then block cannot run past the end
                // of a loop that holds its test: it really ends at the loop tail, before the break that follows it
                var loops = outb.Where(b => b.Item3 == "for" || b.Item3 == "tfor" || b.Item3 == "while").ToList();
                bool InWhileCond(int ls, int pc)
                {
                    // the tests of `while a and b do` sit before the body's first statement and also jump to the exit
                    for (int q = ls; q < pc; q++)
                    {
                        var j = ins[q];
                        if (j.Pseudo) continue;
                        if (ThenClipStmtOps.Contains(j.Op) || (j.Op == CALL && j.C == 1) || (j.Op == JMP && j.Sbx < 0)) return false;
                        if (!Off("thennest") && j.Op == MOVE && j.A < j.B) return false;   // x = y: an assignment, not a condition
                    }
                    return true;
                }
                for (int j = 0; j < outb.Count; j++)
                {
                    var (s, t, k) = outb[j];
                    if (k != "then") continue;
                    int e = int.MaxValue;
                    foreach (var (ls, le, lk) in loops)
                        if (ls < s && s <= le && le < t && !(lk == "while" && InWhileCond(ls, s - 1))) e = Math.Min(e, le);
                    if (e == int.MaxValue) continue;
                    int q0 = e - 1;
                    if (q0 >= s && !ins[q0].Pseudo && ins[q0].Op == JMP && q0 + 1 + ins[q0].Sbx == t)
                    {
                        int tail = e;
                        e = q0;
                        // if c then A else break end: before the break sits the then part's skip over it, to the loop tail
                        int q2 = e - 1;
                        if (!Off("testjmp") && q2 >= s && !ins[q2].Pseudo && ins[q2].Op == JMP && q2 + 1 + ins[q2].Sbx == tail
                            && !(q2 - 1 >= s && IsTest(ins[q2 - 1].Op)))
                            e = q2;
                    }
                    outb[j] = (s, e, k);
                }
            }
            if (!Off("thennest"))
            {
                // if a then ... if b then X end else ... end: the inner if's false exit merges into the outer skip over
                // the else, so the inner test jumps to the outer exit. A then block that starts inside an enclosing then
                // part (one with an else, so ending at its skip jump) cannot run past it
                var thens0 = outb.Where(b => b.Item3 == "then" && b.Item2 < ins.Count && ins[b.Item2].Op == JMP
                    && !ins[b.Item2].Pseudo && ins[b.Item2].Sbx >= 0).Select(b => (b.Item1, b.Item2)).ToList();
                for (int j = 0; j < outb.Count; j++)
                {
                    var (s, t, k) = outb[j];
                    if (k != "then") continue;
                    int e = int.MaxValue;
                    foreach (var (s2, e2) in thens0) if (s2 < s - 1 && s <= e2 && e2 < t) e = Math.Min(e, e2);
                    if (e != int.MaxValue) outb[j] = (s, e, k);
                }
            }
            return outb;
        }

        static readonly HashSet<int> ThenClipStmtOps = new HashSet<int> { SETGLOBAL, SETUPVAL, SETTABLE, SETLIST, RETURN, TAILCALL, FORPREP, FORLOOP, TFORLOOP, CLOSE };

        /// <summary>The jump ending a then-block is a break (not the skip over an else) when the would-be else part [t, t2)
        /// contains the end of a loop that started before the if.</summary>
        static bool ExitsLoop(List<Ins> ins, int testPc, int t, int t2)
        {
            for (int q = t; q < Math.Min(t2, ins.Count); q++)
            {
                var j = ins[q];
                if (j.Pseudo) continue;
                if (j.Op == FORLOOP && q + 1 + j.Sbx <= testPc) return true;
                if (j.Op == JMP && j.Sbx < 0 && q + 1 + j.Sbx <= testPc) return true;
                if (j.Op == TFORLOOP && q + 1 < ins.Count && ins[q + 1].Op == JMP && q + 2 + ins[q + 1].Sbx <= testPc) return true;
            }
            return false;
        }

        /// <summary>The constants an instruction references (RK operands and Bx of LOADK / GETGLOBAL / SETGLOBAL).</summary>
        static IEnumerable<int> ConstRefs(Ins i)
        {
            if (i.Pseudo) yield break;
            if (i.Op == LOADK || i.Op == GETGLOBAL || i.Op == SETGLOBAL) { yield return i.Bx; yield break; }
            switch (i.Op)
            {
                case JMP: case FORPREP: case FORLOOP: case TFORLOOP: case CLOSURE: case CALL: case TAILCALL: case RETURN: case VARARG:
                case NEWTABLE: case SETLIST: case MOVE: case LOADBOOL: case LOADNIL: case GETUPVAL: case SETUPVAL: case CLOSE:
                case TEST: case TESTSET:
                    yield break;
            }
            if (i.B >= 256) yield return i.B - 256;
            if (i.C >= 256) yield return i.C - 256;
        }

        static Dictionary<int, int> FirstConstRefs(List<Ins> ins)
        {
            var first = new Dictionary<int, int>();
            foreach (var i in ins) foreach (var k in ConstRefs(i)) if (!first.ContainsKey(k)) first[k] = i.Pc;
            return first;
        }

        /// <summary>t.k = expr / g = expr: the parser adds the key or name constant before the expression's constants. When a
        /// constant first used by the value's own code has a lower index than a key first used at the store, the value was
        /// parsed first, by an earlier statement.</summary>
        /// <summary>g = expr / t.k = expr registers the name's constant before the expression's own new constants. When the
        /// name has the lower index although its instruction comes after, the value was computed in the same statement: it is a
        /// temporary, not a local the statement reads (do local e = 0 ... end; G = "x" stores "x" through e's register).</summary>
        static bool KeyParsedFirst(List<Ins> ins, Dictionary<int, int> kfirst, int d, int u, int r) => KeyParsedLater(ins, kfirst, d, u, r, false);

        /// <summary>t.k = v, f(): v in r, then a call whose results are all dropped based right above it, then the store; the
        /// key's constant comes before every new constant of the two values (the target is parsed first).</summary>
        static bool ExtraValue(List<Ins> ins, Dictionary<int, int> kfirst, int d, int u, int r)
        {
            var U = ins[u];
            if (U.Pseudo || u < d + 2) return false;
            var C = ins[u - 1];
            if (C.Pseudo || C.Op != CALL || C.C != 1 || C.A != r + 1) return false;
            for (int q = d + 1; q < u - 1; q++)
            {
                var j = ins[q];
                if (j.Pseudo) continue;
                if ((j.Op == SETTABLE || j.Op == SETLIST) && j.A > r) continue;   // filling a constructor among the call's arguments
                if (j.Writes.Count == 0 || j.Writes.Min() <= r || IsTest(j.Op) || j.Op == JMP) return false;
            }
            int key;
            if (U.Op == SETTABLE && U.C == r && U.B >= 256 && U.A != r) key = U.B - 256;
            else if (U.Op == SETGLOBAL && U.A == r) key = U.Bx;
            else return false;
            if (!kfirst.TryGetValue(key, out int kf) || kf != u) return false;
            for (int q = d; q < u; q++)
            {
                if (ins[q].Pseudo) continue;
                foreach (int k in ConstRefs(ins[q]))
                    if (kfirst.TryGetValue(k, out int kq) && kq == q && k > key) return true;
            }
            return false;
        }

        static bool KeyParsedLater(List<Ins> ins, Dictionary<int, int> kfirst, int d, int u, int r, bool later = true)
        {
            var U = ins[u];
            if (U.Pseudo) return false;
            int key;
            if (U.Op == SETTABLE && U.C == r && U.B >= 256 && U.A != r) key = U.B - 256;
            else if (U.Op == SETGLOBAL && U.A == r) key = U.Bx;
            else return false;
            if (!kfirst.TryGetValue(key, out int kf) || kf != u) return false;   // the key was already known: no order information
            for (int q = 0; q < u; q++)
            {
                var j = ins[q];
                if (!j.Pseudo && j.Op == NEWTABLE && CtorEnd(ins, q, j.A) > u) return false;   // constructors store keys after values
            }
            int s = d;
            while (s - 1 >= 0)
            {
                var j = ins[s - 1];
                if (j.Pseudo || j.Op == JMP || j.Op == RETURN || j.Op == TAILCALL || j.Op == FORLOOP || j.Op == TFORLOOP || j.Op == FORPREP
                    || j.Op == SETGLOBAL || j.Op == SETUPVAL || j.Op == SETTABLE || j.Op == SETLIST || j.Op == CLOSE || IsTest(j.Op)) break;
                if (j.Writes.Count == 0 || j.Writes.Min() < r) break;
                if ((j.Op == CALL && j.C == 1) || (j.Op == MOVE && j.B > j.A)) break;
                s--;
            }
            int last = d;
            if (!Off("ctork") && later && !ins[d].Pseudo && ins[d].Op == NEWTABLE)
                last = Math.Min(CtorEnd(ins, d, r), u - 1);   // a constructor's own constants are registered as its fields are parsed
            for (int p = s; p <= last; p++)
                foreach (var k in ConstRefs(ins[p]))
                    if (kfirst.TryGetValue(k, out int f0) && f0 == p && (later ? k < key : k > key)) return true;
            return false;
        }

        /// <summary>A temporary is consumed on every path; true when the value written at d can reach a return unread.</summary>
        static bool Escapes(List<Ins> ins, int d, int u, int r)
        {
            var first = ins[d];
            var stack = new Stack<int>(first.Op == TESTSET && first.Succ.Count > 0 ? new[] { first.Succ[0] } : first.Succ.ToArray());
            var seen = new HashSet<int>();
            while (stack.Count > 0)
            {
                int p = stack.Pop();
                if (p == u || !seen.Add(p)) continue;
                var i = ins[p];
                if (i.Reads.Contains(r) || i.Writes.Contains(r)) continue;
                if (i.Op == RETURN || i.Op == TAILCALL) return true;
                foreach (var x in i.Succ) stack.Push(x);
            }
            return false;
        }

        static bool ConstLoad(List<Ins> ins, int p, int r)
        {
            var i = ins[p];
            if (i.Pseudo) return false;
            if (i.Op == LOADK) return i.Bx < 256;
            if (i.Op == LOADNIL) return i.A == r && i.B == r;
            if (i.Op == LOADBOOL)
                return i.C == 0 && !(p >= 1 && ins[p - 1].Op == LOADBOOL && ins[p - 1].A == r && ins[p - 1].C != 0)
                    && !ins.Any(j => !j.Pseudo && j.Op == JMP && j.Pc + 1 + j.Sbx == p);
            return false;
        }

        /// <summary>No jump enters or leaves the stretch d..u, and d is not itself a branch alternative.</summary>
        static bool Straight(List<Ins> ins, int d, int u)
        {
            foreach (var j in ins)
            {
                if (j.Pseudo) continue;
                int q = j.Pc;
                if (j.Op == JMP || j.Op == FORPREP || j.Op == FORLOOP)
                {
                    int t = q + 1 + j.Sbx;
                    // a jump landing on d itself only ends the statement before (if ... end; local total = 0)
                    if ((q < d && (Off("joinstart") ? d <= t : d < t) && t <= u) || (d <= q && q < u && !(d < t && t <= u))) return false;
                }
                if (d <= q && q < u && (IsTest(j.Op) || (j.Op == LOADBOOL && j.C != 0))) return false;
            }
            return true;
        }

        /// <summary>5.1 only encodes a constant in an instruction while the constant table holds at most 255 entries.</summary>
        static int MaxKBefore(List<Ins> ins, int p)
        {
            int m = -1;
            for (int q = 0; q <= p && q < ins.Count; q++) foreach (var k in ConstRefs(ins[q])) m = Math.Max(m, k);
            return m;
        }

        /// <summary>A constant past index 255 loaded for an operand slot (1.2 * t.k), sitting above r before r's consumer: Home's
        /// compiler loads it before the index, so the index result lands one register higher.</summary>
        static bool RkLateBetween(List<Ins> ins, Dictionary<(int, int), Def> defs, int a, int b, int r)
        {
            for (int q = a + 1; q < b; q++)
            {
                var j = ins[q];
                if (j.Pseudo || j.Op != LOADK || j.A <= r) continue;
                if (defs.TryGetValue((q, j.A), out var dd) && dd.Uses.Count > 0 && dd.Uses.All(x => RkSlotUse(ins[x], j.A)) && !RkJoin(ins, q, dd.Uses)) return true;
            }
            return false;
        }

        /// <summary>An operand-slot constant is consumed in the same straight stretch of code. One that reaches its use through a
        /// jump or a test is something else: the `or K` of a value chain (t[k] or 0), or a local (local n = 1 ... n == nil).</summary>
        /// <summary>A jump lands in (q, u] or leaves from [q, u): q's value is one alternative of an and/or chain.</summary>
        static bool JumpBetween(List<Ins> ins, int q, int u)
        {
            foreach (var j in ins)
            {
                if (j.Pseudo) continue;
                int p = j.Pc;
                if (j.Op == JMP || j.Op == FORPREP || j.Op == FORLOOP)
                {
                    int t = p + 1 + j.Sbx;
                    if (q < t && t <= u && !(q <= p && p < u)) return true;
                }
                if (q <= p && p < u && (j.Op == JMP || IsTest(j.Op) || (j.Op == LOADBOOL && j.C != 0))) return true;
            }
            return false;
        }

        static bool RkJoin(List<Ins> ins, int q, IEnumerable<int> uses)
        {
            // while the constant table is small, a constant is never loaded just for an operand slot
            if (!Off("rkidx") && !ins[q].Pseudo && ins[q].Op == LOADK && ins[q].Bx <= 255 && MaxKBefore(ins, q) < 250) return true;
            if (Off("rkjoin")) return false;
            foreach (int u in uses)
            {
                if (u <= q) continue;
                foreach (var j in ins)
                {
                    if (j.Pseudo) continue;
                    int p = j.Pc;
                    if (j.Op == JMP || j.Op == FORPREP || j.Op == FORLOOP)
                    {
                        int t = p + 1 + j.Sbx;
                        if (q < t && t <= u && !(q <= p && p < u)) return true;   // a jump lands between the load and its use
                    }
                    if (q <= p && p < u && (j.Op == JMP || IsTest(j.Op) || (j.Op == LOADBOOL && j.C != 0))) return true;
                }
            }
            return false;
        }

        static bool RkSlotUse(Ins U, int r)
        {
            if (U.Pseudo) return false;
            if (IsArith(U.Op) || U.Op == EQ || U.Op == LT || U.Op == LE) return U.B == r || U.C == r;
            if (U.Op == GETTABLE || U.Op == SELF) return U.C == r;
            return false;
        }

        /// <summary>The last write to r before pc, if it reaches pc on every path (nothing enters the stretch from outside).</summary>
        static int? LastDef(List<Ins> ins, Dictionary<(int, int), Def> defs, int r, int pc)
        {
            int? d0 = null;
            for (int q = pc - 1; q >= 0; q--) if (!ins[q].Pseudo && ins[q].Writes.Contains(r)) { d0 = q; break; }
            if (d0 == null || !defs.ContainsKey((d0.Value, r))) return null;
            foreach (var i in ins)
            {
                if (i.Pseudo || !(i.Op == JMP || i.Op == FORPREP || i.Op == FORLOOP)) continue;
                int q = i.Pc, t = q + 1 + i.Sbx;
                if (d0 < t && t <= pc && !(d0 < q && q <= pc)) return null;
            }
            return d0;
        }

        static bool SplitOk(List<Ins> ins, int r, int s0, int pc)
        {
            if (s0 > pc) return false;
            for (int q = s0; q <= pc; q++) if (q != pc && !ins[q].Pseudo && ins[q].Writes.Contains(r)) return false;
            return true;
        }

        static bool IsTforEntry(List<Ins> ins, int pc)
        {
            var i = ins[pc];
            if (i.Pseudo || i.Op != JMP || i.Sbx < 0) return false;   // an empty `for k, v in ... do end` jumps 0
            int t = pc + 1 + i.Sbx;
            if (t + 1 >= ins.Count || ins[t].Op != TFORLOOP || ins[t + 1].Op != JMP) return false;
            return t + 2 + ins[t + 1].Sbx == pc + 1;
        }

        static int CloseAdj(List<Ins> ins, int e, int? reg)
        {
            if (e - 1 >= 0 && e - 1 < ins.Count && ins[e - 1].Op == CLOSE && !ins[e - 1].Pseudo && (reg == null || ins[e - 1].A <= reg)) return e - 1;
            // (a then part that closes upvalues and then skips an empty else: CLOSE, JMP)
            if (!Off("closeskip") && e - 2 >= 0 && e - 1 < ins.Count && ins[e - 1].Op == JMP && !ins[e - 1].Pseudo && ins[e - 1].Sbx > 0
                && ins[e - 2].Op == CLOSE && !ins[e - 2].Pseudo && (reg == null || ins[e - 2].A <= reg)) return e - 2;
            return e;
        }

        static int Int2Fb(int x)
        {
            int e = 0;
            while (x >= 16) { x = (x + 1) >> 1; e++; }
            return x < 8 ? x : ((e + 1) << 3) | (x - 8);
        }

        static int Fb2Int(int x)
        {
            int e = (x >> 3) & 31;
            return e == 0 ? x : ((x & 7) + 8) << (e - 1);
        }

        static int CtorEnd(List<Ins> ins, int d, int r)
        {
            int n = ins.Count, wantHash = ins[d].C, wantArr = ins[d].B, nh = 0, na = 0, end = d + 1;
            for (int p = d + 1; p < n; p++)
            {
                var i = ins[p];
                if (i.Pseudo)
                {
                    // a closure capturing the table as an upvalue: it is a declared local, the constructor is over
                    if (!Off("ctorcap") && i.Op == MOVE && i.B == r) break;
                    continue;
                }
                // if x then t.k = v end: a statement whose skipped part stores into the table (a field value only computes)
                if (!Off("ctorcap") && i.Op == TEST && i.A < r && p + 1 < n && ins[p + 1].Op == JMP && ins[p + 1].Sbx > 0)
                {
                    bool stores = false;
                    for (int q = p + 2; q < Math.Min(n, p + 2 + ins[p + 1].Sbx); q++)
                        if (!ins[q].Pseudo && ins[q].Op == SETTABLE && ins[q].A == r) { stores = true; break; }
                    if (stores) break;
                }
                if (!Off("ctorstmt") && i.Op == CALL && i.C == 1) break;   // a call keeping no result is a statement, never a field value
                if (i.Op == SETTABLE && i.A == r)
                {
                    if (Int2Fb(nh + 1) > wantHash) break;   // one more field would not fit the size hint: a later statement
                    nh++;
                    end = p + 1;
                }
                else if (i.Op == SETLIST && i.A == r)
                {
                    na = i.B != 0 ? (i.C - 1) * 50 + i.B : na + 1;
                    if (i.B == 0) na = Math.Max(na, Fb2Int(wantArr));
                    end = p + 1;
                }
                else if (i.Writes.Any(w => w <= r) || (i.Reads.Contains(r) && i.Op != SETTABLE && i.Op != SETLIST)) break;
            }
            return end;
        }

        static bool ReadsTwice(Ins U, int r)
        {
            if (U.Pseudo) return false;
            int[] ops;
            if (U.Op == SETTABLE) ops = new[] { U.A, U.B, U.C };
            else if (IsArith(U.Op) || U.Op == EQ || U.Op == LT || U.Op == LE || U.Op == GETTABLE) ops = new[] { U.B, U.C };
            else return false;
            return ops.Count(x => x == r) >= 2;
        }

        /// <summary>Is the value r gets at p captured by a closure (an upvalue list entry) before r is written again?</summary>
        static bool CapturedAfter(List<Ins> ins, int p, int r)
        {
            for (int q = p + 1; q < ins.Count; q++)
            {
                var j = ins[q];
                if (j.Pseudo) { if (j.Op == MOVE && j.B == r) return true; continue; }
                if (j.Writes.Contains(r)) return false;
            }
            return false;
        }

        static bool ReadInBranch(List<Ins> ins, int d, int u, int r)
        {
            // if not x then x = 1 else x = x + 1 end: a test of x jumps to the else part, which reads x again
            if (!Off("selfread") && !ins[u].Pseudo && !IsTest(ins[u].Op) && u - 1 > d && ins[u - 1].Op == JMP && !ins[u - 1].Pseudo && ins[u - 1].Sbx > 0)
                for (int q = d + 1; q < u - 1; q++)
                {
                    var j = ins[q];
                    if (!j.Pseudo && IsTest(j.Op) && q + 1 < u - 1 && ins[q + 1].Op == JMP && q + 2 + ins[q + 1].Sbx == u) return true;
                }
            for (int q = d + 1; q < u; q++)
            {
                var j = ins[q];
                if (j.Pseudo || !IsTest(j.Op) || j.Reads.Contains(r) || q + 1 >= u || ins[q + 1].Op != JMP || ins[q + 1].Sbx <= 0) continue;
                int t = q + 2 + ins[q + 1].Sbx;
                if (q + 2 <= u && u < t) return true;
            }
            return false;
        }

        static bool SpansBranch(List<Ins> ins, int d, int u, int r)
        {
            var U = ins[u];
            if (U.Pseudo) return false;
            var tests = new List<int>();
            for (int q = d + 1; q < u; q++) if (!ins[q].Pseudo && IsTest(ins[q].Op)) tests.Add(q);
            if (tests.Count == 0 || IsTest(U.Op)) return false;   // (f() == (c and false or true): folded conditions feed a comparison)
            for (int q = d + 1; q < u; q++)
                if (!ins[q].Pseudo && (ins[q].Op == TESTSET || ins[q].Op == LOADBOOL)) return false;   // and/or values and booleans
            foreach (int q in tests)
            {
                if (ins[q].Reads.Contains(r) || q + 1 >= u || ins[q + 1].Op != JMP) return false;
                int t = q + 2 + ins[q + 1].Sbx;
                if (!(d < t && t <= u)) return false;
                var written = new HashSet<int>();   // what the conditional part writes
                for (int p = q + 2; p < t; p++) if (!ins[p].Pseudo) foreach (var w in ins[p].Writes) if (w > r) written.Add(w);
                // x, y = a, y or K: the last value is written straight into y, tested and rewritten in place
                if (!Off("lastdirect") && ((U.Op == SETGLOBAL || U.Op == SETUPVAL) && U.A == r || U.Op == MOVE && U.B == r && U.A < r))
                {
                    int q0 = q;
                    for (int p = q + 2; p < t; p++)
                        if (!ins[p].Pseudo && ins[p].Writes.Any(x => ins[q0].Reads.Contains(x))) return false;
                }
                for (int p = t; p <= u; p++)
                    if (!ins[p].Pseudo && ins[p].Reads.Any(written.Contains)) return false;   // an expression's value read afterwards
            }
            return true;
        }

        static bool StackProof(List<Ins> ins, Dictionary<(int, int), Def> defs, Def d, int depth = 0)
        {
            int w = d.Reg;
            var di = ins[d.Pc];
            // a constructor is always built in the next free register, and a call's results start at its base
            if (!Off("selftop") && depth == 0 && !di.Pseudo && (di.Op == NEWTABLE || di.Op == CALL) && di.A == w) return true;
            var cons = d.Uses.Where(u => u > d.Pc).ToList();
            if (cons.Count == 0 || depth > 8) return false;
            var U = ins[cons.Min()];
            if ((U.Op == CALL || U.Op == TAILCALL) && U.A == w) return true;
            if (U.Op == SELF && U.B == w) return true;
            if ((U.Op == SETTABLE || U.Op == SETLIST) && U.A == w) return true;
            if (U.Op == CONCAT && U.B == w) return true;
            if (U.Op == FORPREP && U.A <= w && w <= U.A + 2) return true;
            if (U.Op == RETURN && U.A == w && U.B != 2) return true;
            // g.k: the global is loaded into the next free register to be indexed (x = g.k into a live local x would load g above it)
            if (!Off("idxbase") && depth == 0 && U.Op == GETTABLE && U.B == w && !di.Pseudo && (di.Op == GETGLOBAL || di.Op == GETUPVAL) && di.A == w)
                return true;
            // a.b.c: the middle value goes in the next free register and is indexed in place (above a live local x for x = a.b.c)
            if (!Off("idxchain") && depth == 0 && U.Op == GETTABLE && U.B == w && U.A == w && !di.Pseudo && di.Op == GETTABLE && di.A == w && di.B < w)
                return true;
            if ((U.Op == GETTABLE && U.B == w && U.A == w) || ((IsArith(U.Op) || U.Op == UNM || U.Op == NOT || U.Op == LEN) && U.A == w))
                return defs.TryGetValue((U.Pc, w), out var nd) && nd.Temp == true && StackProof(ins, defs, nd, depth + 1);
            return false;
        }

        static int ValueEnd(List<Ins> ins, int d, int r)
        {
            int n = ins.Count, start = d + 1;
            while (start < n && ins[start].Pseudo) start++;
            if (ins[d].Op == NEWTABLE) start = CtorEnd(ins, d, r);
            int regionEnd = start;
            if (start < n && ins[start].Op == JMP && ins[start].Sbx > 0)
            {
                // x = a == b and c: the jump after the value skips the true/false LOADBOOL pair
                int t = start + 1 + ins[start].Sbx;
                var skipped = Enumerable.Range(start + 1, Math.Max(0, Math.Min(t, n) - start - 1)).Select(q => ins[q]).Where(j => !j.Pseudo).ToList();
                if (skipped.Count > 0 && skipped.All(j => j.Op == LOADBOOL && j.A == r)) regionEnd = Math.Max(regionEnd, t);
            }
            if (ins[d].Op == LOADBOOL && ins[d].C != 0) regionEnd = Math.Max(regionEnd, d + 2);   // local x = a <= b: LOADBOOL pair
            if (ins[d].Op == TESTSET && d + 1 < n && ins[d + 1].Op == JMP)
            {
                regionEnd = Math.Max(regionEnd, d + 2);   // local o = args or {}: the TESTSET's own jump opens the chain
                start = d + 1;
            }
            int p = start;
            bool rewritten = false;
            while (p < regionEnd || (!rewritten && p < n && p == regionEnd && IsTest(ins[p].Op) && p + 1 < n && ins[p + 1].Op == JMP && ins[p].Reads.Contains(r)))
            {
                if (p >= n) break;
                var i = ins[p];
                if (i.Pseudo) { p++; continue; }
                if (IsTest(i.Op) && p + 1 < n && ins[p + 1].Op == JMP) regionEnd = Math.Max(regionEnd, p + 2);
                if (i.Op == JMP && i.Sbx > 0) regionEnd = Math.Max(regionEnd, p + 1 + i.Sbx);
                else if (i.Op == LOADBOOL && i.C != 0) regionEnd = Math.Max(regionEnd, p + 2);
                if (i.Writes.Any(w => w < r)) return d + 1;
                if (!Off("selfread") && IsTest(i.Op) && i.Reads.Contains(r) && p + 1 < n && ins[p + 1].Op == JMP && ins[p + 1].Sbx > 0)
                {
                    // if not x then x = 1 else x = x + 1 end: the tested value is read again in a branch; an and/or value being
                    // built cannot read its own register (the new local is not declared yet)
                    int L = p + 2 + ins[p + 1].Sbx;
                    if (L < n && !ins[L].Pseudo && !IsTest(ins[L].Op) && ins[L].Reads.Contains(r) && ins[L].Writes.Contains(r)
                        && ins[L - 1].Op == JMP && !ins[L - 1].Pseudo && ins[L - 1].Sbx > 0) return d + 1;
                }
                if (StmtLike(ins, i, d)) return d + 1;   // an if-block, not an and/or chain: chains never contain whole statements
                if (i.Reads.Contains(r) && !((i.Op == TEST || i.Op == TESTSET) && (i.A == r || i.B == r)) && !i.Writes.Contains(r) && !(rewritten && !Off("rewritten"))) return d + 1;
                // an and/or alternative is computed in r itself; a value computed higher up and moved down is an assignment to
                // a local declared before (local t = a[k]; if not t then t = f() end)
                if (!Off("chainmove") && i.Writes.Contains(r) && i.Op == MOVE && i.B > r && i.A == r && p >= regionEnd - 1 && p > d + 1) return d + 1;
                if (i.Writes.Contains(r) && i.Op != FORLOOP && i.Op != TFORLOOP)
                {
                    rewritten = true;
                    start = p + 1;
                    if (i.Op == NEWTABLE) { start = CtorEnd(ins, p, r); p = start; continue; }
                }
                p++;
            }
            return start;
        }

        /// <summary>One inferred local: name, first pc in scope, first pc out of scope, register.</summary>
        public sealed class Local { public byte[] Name; public int Start; public int? End; public int Reg; public string Kind = "local"; public int DeclPc = -1; public int Index; }

        /// <summary>Infer a stripped function's local table. variant may contain "nocut" (scopes run to their block's end)
        /// and/or "nochain" (declarations end at their first write).</summary>
        public static List<Local> Infer(Proto f, int fid, string variant = "")
        {
            var ins = Analyse(f);
            int n = ins.Count;
            var defs = Classify(ins);
            var blks = Blocks(ins);
            var kfirstI = FirstConstRefs(ins);
            int np = f.NumParams + ((f.IsVararg & 1) != 0 ? 1 : 0);
            var result = new List<Local>();
            int fend = n - 1;

            bool EmptyThenOk(int s, int t, int p, int reg)
            {
                if (ins[p].Op == CALL && t < n && ins[t].Op == JMP && !ins[t].Pseudo && ins[t].Sbx >= 0)
                    return true;   // local r = f() closing a then part, before its else
                if (s < 2 || ins[s - 2].Pseudo) return false;
                var tst = ins[s - 2];
                if (tst.Op == TEST) return tst.A != reg;   // x = y or K tests and then overwrites the same register
                return (tst.Op == EQ || tst.Op == LT || tst.Op == LE) && ins[p].Op != LOADBOOL;
            }
            int InnermostEnd(int p, int? start, int? reg, bool top = false)
            {
                int e = fend;
                // local x = f() as the last statement of a then part (before an else): its scope is empty, ending where
                // the block does. Only for a call's value nothing reads (an and/or value chain looks like a then block too)
                bool unused = !Off("emptythen") && reg != null && defs.TryGetValue((p, reg.Value), out var dd) && dd.Temp == false
                    && dd.Uses.Count == 0 && !CapturedAfter(ins, p, reg.Value);
                foreach (var (s, t, k) in blks)
                    if (top && s == 0 && k != "repeat" && !Off("topdecl")) continue;   // `local x` before a loop at pc 0
                    else if (s <= p && p < t && t < e && (start == null || t > start
                        || (unused && t == start && k == "then" && EmptyThenOk(s, t, p, reg.Value))))
                        e = t;
                return CloseAdj(ins, e, reg);
            }
            bool IsStmtEnd(int p)
            {
                var i = ins[p];
                if (i.Pseudo) return false;
                if (i.Op == SETGLOBAL || i.Op == SETUPVAL || i.Op == RETURN || i.Op == TAILCALL || i.Op == JMP || i.Op == FORLOOP
                    || i.Op == TFORLOOP || i.Op == FORPREP || i.Op == CLOSE || i.Op == SETTABLE) return true;
                if (i.Op == CALL && i.C == 1) return true;
                return i.Writes.Any(r => defs.TryGetValue((p, r), out var dd) && dd.Temp == false);
            }
            int StmtStart(int q, int floor)
            {
                int p = q;
                while (p > floor && !IsStmtEnd(p - 1)) p--;
                return p;
            }
            int EndFor(int reg, int start, int declPc, bool top = false)
            {
                int e = InnermostEnd(declPc, start, reg, top);
                for (int p = start; p < e; p++)
                {
                    var i = ins[p];
                    if (i.Pseudo) continue;
                    if (i.Op == CLOSE && i.A <= reg)
                    {
                        var nxt = p + 1 < n ? ins[p + 1] : null;
                        if (!(nxt != null && nxt.Op == JMP && nxt.Sbx >= 0)) { e = p; break; }
                    }
                    bool hit = false;
                    foreach (var r in i.Writes)
                    {
                        if (r > reg) continue;
                        defs.TryGetValue((p, r), out var dd);
                        if (dd != null && dd.Temp == true && StackProof(ins, defs, dd)) hit = true;
                        else if (!Off("nildecl") && i.Op == LOADNIL && i.B > i.A && i.A <= reg && reg < i.B
                                 && !Enumerable.Range(Math.Min(start, declPc), Math.Max(0, p - Math.Min(start, declPc)))
                                     .Any(q => defs.TryGetValue((q, i.B), out var dq) && dq.Temp == false))
                            // x = nil; local y merges into one nil over both registers, which unluac cannot print as one
                            // statement; when the top register held no local yet, read it as local x, y (same bytecode)
                            hit = true;
                        else if (!Off("newtdecl") && i.Op == NEWTABLE && i.A == r)
                            // a constructor is built in the next free register and then moved into an existing local, so
                            // one built straight into this register is a new local declared after this one ended
                            hit = true;
                        else if (!Off("kfirst") && dd != null && dd.Temp == true && dd.Uses.Count > 0)
                        {
                            int u0 = dd.Uses.Min();
                            if (u0 > p && KeyParsedFirst(ins, kfirstI, p, u0, r)) hit = true;
                        }
                    }
                    if (hit && !variant.Contains("nocut"))
                    {
                        e = StmtStart(p, start);
                        // earlier statements that overwrite the register without reading the local's value come after the
                        // block's end too (do local e = 0 ... end; g = X; t = {})
                        while (!Off("cutback") && e > start)
                        {
                            int s2 = StmtStart(e - 1, start);
                            if (s2 >= e || !OverwritesFirst(s2, e, reg)) break;
                            e = s2;
                        }
                        break;
                    }
                }
                if (!Off("nosplitif"))
                {
                    // a scope that starts before an if statement cannot end inside its then part: it ends before the if
                    bool moved = true;
                    while (moved)
                    {
                        moved = false;
                        foreach (var (s, t, k) in blks)
                            if (k == "then" && start < s && s <= e && e < t && s >= 2)
                            {
                                int e2 = StmtStart(s - 1, start);   // where the if statement (its condition) begins
                                if (start < e2 && e2 < e) { e = e2; moved = true; }
                            }
                    }
                }
                return Math.Max(e, start);
            }
            bool OverwritesFirst(int a, int b, int reg)
            {
                bool wrote = false;
                for (int q = a; q < b; q++)
                {
                    var j = ins[q];
                    if (j.Pseudo) continue;
                    if (j.Op == JMP || j.Op == FORPREP || j.Op == FORLOOP || j.Op == TFORLOOP || j.Op == CLOSE || IsTest(j.Op)) return false;
                    if (!wrote && j.Reads.Any(x => x <= reg)) return false;   // reads the local (or one below it) before overwriting it
                    if (j.Writes.Contains(reg))
                    {
                        if (!defs.TryGetValue((q, reg), out var dd) || dd.Temp != true) return false;
                        wrote = true;
                    }
                }
                return wrote;
            }

            var active = new List<int>();
            for (int r = 0; r < np; r++)
            {
                result.Add(new Local { Name = r < f.NumParams ? Encoding.ASCII.GetBytes($"p{fid}_{r}") : Encoding.ASCII.GetBytes("arg"), Start = 0, End = fend, Reg = r, Kind = r < f.NumParams ? "param" : "hidden", Index = r });
                active.Add(result.Count - 1);
            }
            int? firstW = null;
            foreach (var i in ins)
            {
                if (i.Pseudo) continue;
                var ws = i.Writes.Where(w => w >= np).ToList();
                if (ws.Count > 0) { firstW = ws.Min(); break; }
            }
            if (firstW != null && firstW > np)
                for (int r = np; r < firstW; r++) { result.Add(new Local { Start = 0, Reg = r }); active.Add(result.Count - 1); }
            // `local x` with no value at the very top emits nothing in 5.1.1; if the first write to the next register sits
            // inside an if/else branch and is a real local value, the local was declared before the if
            var condBlocks = blks.Where(b => b.s > 0 && b.kind != null && (b.kind == "then" || b.kind == "else")).ToList();
            for (int r = active.Count; r < f.MaxStack; r++)
            {
                var fwIns = ins.FirstOrDefault(i => !i.Pseudo && i.Writes.Contains(r));
                if (fwIns == null) break;
                int fw = fwIns.Pc;
                if (!defs.TryGetValue((fw, r), out var d0) || d0.Temp != false || d0.Why == "loop" || !condBlocks.Any(b => b.s <= fw && fw < b.t)) break;
                int blkEnd = condBlocks.Where(b => b.s <= fw && fw < b.t).Min(b => b.t);
                if (!d0.Uses.Any(u => u >= blkEnd)) break;   // used only inside the block: declared there, not before the if
                if (ins[fw].Op == TESTSET) break;   // x = a ~= nil and a or b: an and/or value chain, not a branch assigning a local
                // local s = x < 0 and -1 or 1: the chain tests each value it loads into the register
                if (!Off("vchain") && fw + 1 < n && !ins[fw + 1].Pseudo && ins[fw + 1].Op == TEST && ins[fw + 1].A == r) break;
                int lo2 = active.Count;
                if (ins.Take(fw).Any(i => !i.Pseudo && i.Writes.Any(w => w >= lo2 && w < r))) break;
                result.Add(new Local { Start = 0, Reg = r });
                active.Add(result.Count - 1);
            }
            foreach (var idx in active) if (result[idx].End == null) result[idx].End = EndFor(result[idx].Reg, 0, 0, true);

            // a for loop's control registers start at the first free register: every register below it holds a local. Ones never
            // written before the loop are `local x, y` declared with no value at the very top (5.1.1 emits no nil at pc 0), and
            // then so is everything below them. A temporary proven at the stack top says the same.
            void LoopBase(int pc, int a)
            {
                if (active.Count >= a) return;
                int lo = active.Count;
                for (int q = 0; q < pc; q++)
                    if (!ins[q].Pseudo && ins[q].Writes.Any(w => w >= lo && w < a)) return;
                foreach (var idx in active) if (result[idx].Reg >= np && result[idx].Start > 0) result[idx].Start = 0;
                for (int r = lo; r < a; r++)
                {
                    result.Add(new Local { Start = 0, Reg = r, DeclPc = 0 });
                    active.Add(result.Count - 1);
                    result[^1].End = EndFor(r, 0, 0, true);
                }
            }

            for (int pc = 0; pc < n; pc++)
            {
                while (active.Count > 0 && result[active[^1]].End <= pc) active.RemoveAt(active.Count - 1);
                var i = ins[pc];
                if (i.Pseudo) continue;
                if (!Off("loopbase") && (i.Op == FORPREP || IsTforEntry(ins, pc)))
                    LoopBase(pc, i.Op == FORPREP ? i.A : ins[pc + 1 + i.Sbx].A);
                else if (!Off("topbase"))
                {
                    foreach (var w in i.Writes)
                    {
                        if (!defs.TryGetValue((pc, w), out var dw) || dw.Temp != true || w <= active.Count) continue;
                        bool lowstore = false;
                        if (dw.Uses.Count == 1)
                        {
                            var Uw = ins[dw.Uses.Min()];
                            lowstore = !Uw.Pseudo && (IsArith(Uw.Op) || Uw.Op == GETTABLE || Uw.Op == UNM || Uw.Op == NOT || Uw.Op == LEN || Uw.Op == CONCAT)
                                && Uw.A < w && Uw.Reads.Contains(w);
                        }
                        if (StackProof(ins, defs, dw) || lowstore) { LoopBase(pc, w); break; }
                    }
                }
                if (i.Op == FORPREP)
                {
                    int l = pc + 1 + i.Sbx;
                    string[] hid = { "(for index)", "(for limit)", "(for step)" };
                    for (int k = 0; k < 3; k++) { result.Add(new Local { Name = Encoding.ASCII.GetBytes(hid[k]), Start = pc, End = l + 1, Reg = i.A + k, Kind = "hidden" }); active.Add(result.Count - 1); }
                    result.Add(new Local { Start = pc + 1, End = CloseAdj(ins, l, i.A + 3), Reg = i.A + 3, Kind = "for", DeclPc = pc });
                    active.Add(result.Count - 1);
                    continue;
                }
                if (IsTforEntry(ins, pc))
                {
                    int t = pc + 1 + i.Sbx;
                    var T = ins[t];
                    string[] hid = { "(for generator)", "(for state)", "(for control)" };
                    for (int k = 0; k < 3; k++) { result.Add(new Local { Name = Encoding.ASCII.GetBytes(hid[k]), Start = pc, End = t + 2, Reg = T.A + k, Kind = "hidden" }); active.Add(result.Count - 1); }
                    for (int k = 0; k < T.C; k++) { result.Add(new Local { Start = pc + 1, End = CloseAdj(ins, t, T.A + 3), Reg = T.A + 3 + k, Kind = "tfor", DeclPc = pc, Index = k }); active.Add(result.Count - 1); }
                    continue;
                }
                var newregs = new List<int>();
                foreach (var r in i.Writes)
                {
                    if (!defs.TryGetValue((pc, r), out var d) || d.Temp != false || d.Why == "loop") continue;
                    if (r >= active.Count) newregs.Add(r);
                }
                if (newregs.Count == 0) continue;
                int hi = newregs.Max(), lo = active.Count, startPc = pc + 1;
                if (!Off("multires") && (i.Op == CALL || i.Op == VARARG) && i.Writes.Count > 1)
                    hi = Math.Max(hi, i.Writes.Max());   // local _, v = next(t): one call's results are declared together
                if (!variant.Contains("nochain"))
                    for (int r = lo; r <= hi; r++) startPc = Math.Max(startPc, ValueEnd(ins, pc, r));
                // a lower register filled by an earlier, finished statement is its own `local` line
                // (local a = #t / local b = f(a)), not part of a multi-assignment with the new one
                while (!Off("split") && lo < newregs.Min())
                {
                    int? d0 = i.Writes.Contains(lo) ? null : LastDef(ins, defs, lo, pc);
                    if (d0 == null || variant.Contains("nochain")) break;
                    int s0 = ValueEnd(ins, d0.Value, lo);
                    if (!SplitOk(ins, lo, s0, pc)) break;
                    result.Add(new Local { Start = s0, Reg = lo, DeclPc = d0.Value });
                    active.Add(result.Count - 1);
                    result[^1].End = Math.Max(EndFor(lo, s0, d0.Value), s0);
                    lo++;
                }
                for (int r = lo; r <= hi; r++) { result.Add(new Local { Start = startPc, Reg = r, DeclPc = pc }); active.Add(result.Count - 1); }
                for (int r = lo; r <= hi; r++)
                {
                    int idx = active[r];
                    int e = EndFor(r, startPc, pc);
                    if (r > 0 && result[active[r - 1]].End != null) e = Math.Min(e, result[active[r - 1]].End.Value);
                    result[idx].End = Math.Max(e, startPc);
                }
            }
            int kk = 0;
            foreach (var row in result) if (row.Name == null) row.Name = Encoding.ASCII.GetBytes($"l{fid}_{kk++}");
            return result;
        }

        /// <summary>Problems with a table: every local must sit, in table order, in the register it was inferred for.</summary>
        public static List<string> Validate(Proto f, List<Local> raw)
        {
            var probs = new List<string>();
            for (int k = 0; k < raw.Count; k++)
            {
                var x = raw[k];
                int actual = 0;
                // a local whose scope is empty (declared as the last statement of its block) still sits above the locals that
                // end at that same pc
                for (int j = 0; j < k; j++)
                    if ((raw[j].Start <= x.Start && x.Start < raw[j].End) || raw[j].Start == x.Start
                        || (x.Start == x.End && raw[j].Start <= x.Start && x.Start <= raw[j].End)) actual++;
                if (actual != x.Reg) probs.Add($"local {k} reg {x.Reg} start {x.Start}: table order puts it in register {actual}");
                if (x.Reg >= f.MaxStack) probs.Add($"local {k} reg {x.Reg} >= maxstacksize {f.MaxStack}");
                if (x.End < x.Start) probs.Add($"local {k} ends before it starts");
            }
            return probs;
        }

        static int? RegLocal(Proto f, int pc, int reg)
        {
            var act = new List<int>();
            for (int i = 0; i < f.LocVars.Count; i++) if (f.LocVars[i].start <= pc && pc < f.LocVars[i].end) act.Add(i);
            return reg < act.Count ? act[reg] : (int?)null;
        }

        /// <summary>Name every nested function's upvalues after the parent's local (or upvalue) it captures, so unluac
        /// links them. Only functions in 'renamed' get new names; others keep theirs.</summary>
        static void FillUpNames(Proto f, HashSet<Proto> renamed)
        {
            for (int pc = 0; pc < f.Code.Length; pc++)
            {
                uint raw = f.Code[pc];
                if ((raw & 0x3F) != CLOSURE) continue;
                int bx = (int)((raw >> 14) & 0x3FFFF);
                if (bx >= f.P.Count) continue;
                var sub = f.P[bx];
                if (!renamed.Contains(sub) && !renamed.Contains(f)) continue;
                if (f.LocVars.Count == 0 && f.Code.Length > 0 && f.LineInfo.Length == 0) { sub.Upvalues = new List<byte[]>(); continue; }
                var names = new List<byte[]>();
                for (int j = 0; j < sub.Nups; j++)
                {
                    if (pc + 1 + j >= f.Code.Length) { names.Add(Encoding.ASCII.GetBytes("up" + j)); continue; }
                    uint pr = f.Code[pc + 1 + j];
                    int op2 = (int)(pr & 0x3F), b2 = (int)((pr >> 23) & 0x1FF);
                    if (op2 == MOVE)
                    {
                        var li = RegLocal(f, pc, b2) ?? RegLocal(f, pc + 1 + sub.Nups, b2);   // 'local function f' sees itself after the closure
                        names.Add(li != null && f.LocVars[li.Value].name != null ? f.LocVars[li.Value].name : Encoding.ASCII.GetBytes("up" + j));
                    }
                    else names.Add(b2 < f.Upvalues.Count && f.Upvalues[b2] != null ? f.Upvalues[b2] : Encoding.ASCII.GetBytes("up" + j));
                }
                sub.Upvalues = names;
            }
            foreach (var c in f.P) FillUpNames(c, renamed);
        }

        static bool Apply(Proto f, int fid, string variant) => Apply(f, fid, variant, out _);

        static bool Apply(Proto f, int fid, string variant, out List<Local> raw)
        {
            raw = null;
            // "|nounthread": unluac leaves this function's threaded break jumps as they are (see ControlFlowHandler)
            foreach (var mark in new[] { "nounthread", "unthreadall" })
                if (variant != null && variant.EndsWith("|" + mark))
                {
                    variant = variant.Substring(0, variant.Length - mark.Length - 1);
                    f.Source = Encoding.ASCII.GetBytes("=" + mark);
                }
            if (variant == "STRIPPED") { f.LocVars = new List<(byte[], int, int)>(); f.LineInfo = Array.Empty<int>(); return true; }
            if (variant != null && variant.StartsWith("STUB:")) { StubOut(f, variant.Substring(5)); return true; }
            raw = Infer(f, fid, variant);
            if (Validate(f, raw).Count > 0) return false;
            f.LocVars = raw.Select(x => (x.Name, x.Start, x.End.Value)).ToList();
            f.LineInfo = Enumerable.Repeat(1, f.Code.Length).ToArray();
            return true;
        }

        // ------------------------------------------------------------------ driver

        public sealed class Options
        {
            public string UnluacJar;         // null = the built-in C# port of unluac (default); a path = run that jar with Java
            public string HomeLuac;          // an outside compiler with Home's settings to prove with instead (testing); null = the built-in one (HomeLuaCompiler)
            public string Java = "java";
            public int UnluacTimeoutMs = 120000;
            public bool ReadableNames = true;   // name restored locals from their use (self, i, k/v, field names), verified
            public string UnluacRsCli;          // optional unluac-cli (unluac-rs 2.0): its version of any function unluac gets wrong is tried
            public Action<string> Log;
            public CancellationToken Cancel;
        }

        public sealed class Result
        {
            public bool Success;
            public byte[] Source;                 // the decompiled Lua (with a short header comment)
            public int Functions, Identical, Restored, Unverified;
            public bool Verified;                 // the proof step ran
            public bool HadDebugInfo;
            public bool Named;                    // readable names were applied (and verified)
            public int FromUnluacRs;              // functions whose text came from unluac-rs because unluac's did not verify
            public List<string> Differing = new List<string>();
            public string Error;
            public string Summary;
        }

        static readonly string[] Variants = { "", "nocut", "nochain", "nocut,nochain", "STRIPPED" };

        static (int code, byte[] stdout, string stderr) Run(string exe, string args, int timeoutMs, CancellationToken ct)
        {
            var psi = new ProcessStartInfo(exe, args)
            {
                UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true
            };
            using var p = Process.Start(psi);
            var ms = new MemoryStream();
            var outTask = p.StandardOutput.BaseStream.CopyToAsync(ms);
            var errTask = p.StandardError.ReadToEndAsync();
            var sw = Stopwatch.StartNew();
            while (!p.WaitForExit(100))
            {
                if (ct.IsCancellationRequested || sw.ElapsedMilliseconds > timeoutMs)
                {
                    try { p.Kill(true); } catch { }
                    return (-999, Array.Empty<byte>(), ct.IsCancellationRequested ? "cancelled" : "timed out");
                }
            }
            outTask.Wait(5000);
            errTask.Wait(5000);
            return (p.ExitCode, ms.ToArray(), errTask.IsCompleted ? errTask.Result : "");
        }

        /// <summary>Developer aid for the C# unluac port: with NAUTILUS_UNLUAC_DUMP set to a folder, every input the jar is given
        /// is saved with the jar's output and exit code, building the corpus the port must reproduce byte for byte.</summary>
        static void DumpForPort(byte[] luac, int code, byte[] stdout, string err)
        {
            string dir = Environment.GetEnvironmentVariable("NAUTILUS_UNLUAC_DUMP");
            if (string.IsNullOrEmpty(dir)) return;
            try
            {
                Directory.CreateDirectory(dir);
                string h = Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(luac)).ToLowerInvariant();
                string b = Path.Combine(dir, h);
                if (File.Exists(b + ".luac")) return;
                File.WriteAllBytes(b + ".out", stdout ?? Array.Empty<byte>());
                File.WriteAllText(b + ".code", code.ToString());
                File.WriteAllBytes(b + ".luac", luac);
            }
            catch { }
        }

        static bool IsEmptyChunk(byte[] luac)
        {
            try
            {
                var m = Chunk.Read(luac).Main;
                return m.P.Count == 0 && m.Code.Length == 1 && (m.Code[0] & 0x3F) == RETURN;
            }
            catch { return false; }
        }

        static byte[] Unluac(Options o, byte[] luac, string tmp)
        {
            int code;
            byte[] stdout;
            string err;
            if (string.IsNullOrEmpty(o.UnluacJar))
            {
                // the built-in C# port of unluac (byte-identical to the 2023-12-24 jar): no Java, no temp files
                stdout = Nautilus2027.Unluac.UnluacEngine.Decompile(luac, out err, o.UnluacTimeoutMs, o.Cancel);
                code = stdout == null ? 1 : 0;
                stdout ??= Array.Empty<byte>();
            }
            else
            {
                File.WriteAllBytes(tmp, luac);
                (code, stdout, err) = Run(o.Java, $"-jar \"{o.UnluacJar}\" \"{tmp}\"", o.UnluacTimeoutMs, o.Cancel);
            }
            DumpForPort(luac, code, stdout, err);
            // A script that is only comments compiles to a lone RETURN, and unluac prints nothing for it. That is a correct
            // decompile (the empty file recompiles to the same bytecode), so return a marker comment instead of failing.
            if (code == 0 && stdout.All(b => b == ' ' || b == '\n' || b == '\r' || b == '\t') && IsEmptyChunk(luac))
                return Encoding.ASCII.GetBytes("-- (empty script: the original contained only comments)\n");
            if (code != 0 || stdout.Length == 0 || stdout.All(b => b == ' ' || b == '\n' || b == '\r' || b == '\t'))
            {
                if (DebugLog.On) DebugLog.Write("LUA", $"unluac exit {code}: {Trim(err, 400)}");
                return null;
            }
            return FixNonAsciiNames(stdout);
        }

        /// <summary>unluac (Java) treats letters such as 'ª' (byte 0xAA) as identifier characters and prints t.ª or { ª = 1 },
        /// but Lua only allows ASCII names. Rewrite those to t["\170"] / { ["\170"] = 1 }, which compile to the same bytecode.</summary>
        static byte[] FixNonAsciiNames(byte[] src)
        {
            if (!src.Any(b => b >= 0x80)) return src;
            string s = Encoding.Latin1.GetString(src);
            var sb = new StringBuilder(s.Length + 64);
            int i = 0, n = s.Length;
            bool IdStart(char c) => c < 128 ? (char.IsLetter(c) || c == '_') : char.IsLetter(c);
            bool IdChar(char c) => IdStart(c) || (c < 128 && char.IsDigit(c));
            string Quote(string w)
            {
                var q = new StringBuilder("\"");
                foreach (char c in w) { if (c >= 32 && c < 127 && c != '"' && c != '\\') q.Append(c); else q.Append('\\').Append(((int)c).ToString()); }
                return q.Append('"').ToString();
            }
            char PrevNonSpace(int p) { for (int q = p - 1; q >= 0; q--) if (!char.IsWhiteSpace(s[q])) return s[q]; return '\0'; }
            while (i < n)
            {
                char c = s[i];
                if (c == '-' && i + 1 < n && s[i + 1] == '-')
                {
                    int st = i;
                    if (i + 3 < n && s[i + 2] == '[' && (s[i + 3] == '[' || s[i + 3] == '='))
                    {
                        int lv = 0, q = i + 3; while (q < n && s[q] == '=') { lv++; q++; }
                        string close = "]" + new string('=', lv) + "]";
                        int e = s.IndexOf(close, q, StringComparison.Ordinal); i = e < 0 ? n : e + close.Length;
                    }
                    else { while (i < n && s[i] != '\n') i++; }
                    sb.Append(s, st, i - st); continue;
                }
                if (c == '[' && i + 1 < n && (s[i + 1] == '[' || s[i + 1] == '='))
                {
                    int lv = 0, q = i + 1; while (q < n && s[q] == '=') { lv++; q++; }
                    if (q < n && s[q] == '[')
                    {
                        string close = "]" + new string('=', lv) + "]";
                        int e = s.IndexOf(close, q, StringComparison.Ordinal); int end = e < 0 ? n : e + close.Length;
                        sb.Append(s, i, end - i); i = end; continue;
                    }
                }
                if (c == '"' || c == '\'')
                {
                    int st = i++;
                    while (i < n && s[i] != c) { if (s[i] == '\\') i++; i++; }
                    i = Math.Min(i + 1, n);
                    sb.Append(s, st, i - st); continue;
                }
                if (IdStart(c))
                {
                    int st = i;
                    while (i < n && IdChar(s[i])) i++;
                    string w = s.Substring(st, i - st);
                    if (w.Any(ch => ch >= 128))
                    {
                        char prev = PrevNonSpace(st);
                        int q = i; while (q < n && (s[q] == ' ' || s[q] == '\t')) q++;
                        bool assignKey = q < n && s[q] == '=' && !(q + 1 < n && s[q + 1] == '=');
                        if (prev == '.' && !(st >= 2 && s[st - 2] == '.'))
                        {
                            // drop the '.' already written, then index with the quoted key
                            int k = sb.Length - 1; while (k >= 0 && char.IsWhiteSpace(sb[k])) k--;
                            if (k >= 0 && sb[k] == '.') sb.Length = k;
                            sb.Append('[').Append(Quote(w)).Append(']');
                        }
                        else if (assignKey && (prev == '{' || prev == ',' || prev == ';')) sb.Append('[').Append(Quote(w)).Append(']');
                        else sb.Append(w);
                    }
                    else sb.Append(w);
                    continue;
                }
                sb.Append(c); i++;
            }
            return Encoding.Latin1.GetBytes(sb.ToString());
        }

        static string Trim(string s, int n) => s == null ? "" : (s.Length > n ? s.Substring(0, n) + "..." : s).Replace("\r", " ").Replace("\n", " ");

        static bool Compiles(Options o, byte[] src, string tmp)
        {
            if (o.HomeLuac == null) return HomeLuaCompiler.TryCompile(src, "@" + tmp, true, out _, out _);
            File.WriteAllBytes(tmp, src);
            return Run(o.HomeLuac, $"-p \"{tmp}\"", 60000, o.Cancel).code == 0;
        }

        static bool HasGoto(byte[] src)
        {
            string s = Encoding.Latin1.GetString(src);
            return Regex.IsMatch(s, @"^\s*goto lbl_\d+\s*$", RegexOptions.Multiline) || Regex.IsMatch(s, @"^\s*::lbl_\d+::\s*$", RegexOptions.Multiline);
        }

        /// <summary>Lua 5.1 has no goto: where unluac could only express a jump with one, comment it out with a marker so
        /// the rest of the file stays valid and checkable. The function that held it is reported as unverified.</summary>
        static byte[] QuarantineGotos(byte[] src, out int count)
        {
            var lines = Encoding.Latin1.GetString(src).Split('\n');
            int n = 0;
            for (int i = 0; i < lines.Length; i++)
            {
                string st = lines[i].Trim();
                string ind = lines[i].Substring(0, lines[i].Length - lines[i].TrimStart().Length);
                if (Regex.IsMatch(st, @"^goto lbl_\d+$"))
                {
                    lines[i] = ind + "error(\"decompile: unstructured jump (" + st + "), this function is not verified\") -- NAUTILUS-UNVERIFIED";
                    n++;
                }
                else if (Regex.IsMatch(st, @"^::lbl_\d+::$")) lines[i] = ind + "-- " + st + " NAUTILUS-UNVERIFIED";
            }
            count = n;
            return Encoding.Latin1.GetBytes(string.Join("\n", lines));
        }

        static uint Enc(int op, int a = 0, int b = 0, int c = 0) => (uint)(op | (a << 6) | (c << 14) | (b << 23));
        static uint EncBx(int op, int a, int bx) => (uint)(op | (a << 6) | (bx << 14));

        /// <summary>Last resort for a function that unluac cannot turn into code that even compiles: its body is replaced by a
        /// marker that keeps its nested functions (each stored in the global NAUTILUS_UNDECOMPILED, capturing as many upvalues
        /// as it had), so the rest of the file still compiles and is proved. The function itself shows as not identical.</summary>
        static void StubOut(Proto f, string path)
        {
            int np = f.NumParams + ((f.IsVararg & 1) != 0 ? 1 : 0);
            int m = f.P.Count == 0 ? 0 : f.P.Max(c => c.Nups);
            var code = new List<uint>();
            int k = f.K.Count;
            f.K = new List<(byte, object)>(f.K) { (4, Encoding.ASCII.GetBytes("NAUTILUS_UNDECOMPILED")), (4, Encoding.ASCII.GetBytes(path)) };
            code.Add(EncBx(LOADK, np, k + 1)); code.Add(EncBx(SETGLOBAL, np, k));   // NAUTILUS_UNDECOMPILED = "main.3"
            // name every upvalue once, in order, so the enclosing function's closure still captures the same values
            for (int i = 0; i < f.Nups; i++) { code.Add(Enc(GETUPVAL, np, i)); code.Add(EncBx(SETGLOBAL, np, k)); }
            if (m > 0) code.Add(Enc(LOADNIL, np, np + m - 1));
            int decl = code.Count;
            for (int i = 0; i < f.P.Count; i++)
            {
                code.Add(EncBx(CLOSURE, np + m, i));
                for (int u = 0; u < f.P[i].Nups; u++) code.Add(Enc(MOVE, 0, np + u));
                code.Add(EncBx(SETGLOBAL, np + m, k));
            }
            code.Add(Enc(RETURN, 0, 1));
            f.Code = code.ToArray();
            int end = f.Code.Length - 1;
            f.MaxStack = Math.Max(2, np + m + 1);
            f.LineInfo = Enumerable.Repeat(1, f.Code.Length).ToArray();
            f.LocVars = Enumerable.Range(0, np).Select(i => (i < f.NumParams ? Encoding.ASCII.GetBytes("a" + i) : Encoding.ASCII.GetBytes("arg"), 0, end))
                .Concat(Enumerable.Range(0, m).Select(i => (Encoding.ASCII.GetBytes("undecompiled_upvalue" + i), decl, end))).ToList();
        }

        static Proto Stub(Proto f)
        {
            int np = f.NumParams + ((f.IsVararg & 1) != 0 ? 1 : 0);
            return new Proto
            {
                Source = f.Source, Nups = f.Nups, NumParams = f.NumParams, IsVararg = f.IsVararg, MaxStack = Math.Max(2, np),
                Code = new[] { Enc(RETURN, 0, 1) }, Upvalues = new List<byte[]>(f.Upvalues), LineInfo = new[] { 1 },
                LocVars = Enumerable.Range(0, np).Select(i => (i < f.NumParams ? Encoding.ASCII.GetBytes("a" + i) : Encoding.ASCII.GetBytes("arg"), 0, 0)).ToList()
            };
        }

        /// <summary>A chunk that captures its locals into the function's upvalues (a chunk itself cannot have upvalues)
        /// and stores the function in a global so unluac prints it.</summary>
        static Proto Wrap(Proto g)
        {
            int n = g.Nups;
            var code = new List<uint>();
            if (n > 0) code.Add(Enc(LOADNIL, 0, n - 1));
            code.Add(EncBx(CLOSURE, n, 0));
            for (int i = 0; i < n; i++) code.Add(Enc(MOVE, 0, i));
            code.Add(EncBx(SETGLOBAL, n, 0));
            code.Add(Enc(RETURN, 0, 1));
            g.Upvalues = Enumerable.Range(0, n).Select(i => Encoding.ASCII.GetBytes("upv" + i)).ToList();
            return new Proto
            {
                Source = g.Source != null && Encoding.ASCII.GetString(g.Source).StartsWith("=") && Encoding.ASCII.GetString(g.Source).Contains("unthread") ? null : g.Source,   // keep the marker on g alone
                IsVararg = 2, MaxStack = n + 2, Code = code.ToArray(), P = new List<Proto> { g },
                K = new List<(byte, object)> { (4, Encoding.ASCII.GetBytes("f")) },
                LineInfo = Enumerable.Repeat(1, code.Count).ToArray(),
                LocVars = Enumerable.Range(0, n).Select(i => (Encoding.ASCII.GetBytes("upv" + i), 1, code.Count - 1)).ToList()
            };
        }

        /// <summary>true = clean, "goto" = only needs quarantined jumps, false = unusable.</summary>
        /// <summary>unluac's text for one function on its own (as "f = function ... end"), or null.</summary>
        static byte[] StandaloneText(Options o, Chunk hdr, Proto f, int fid, string variant, string tmp)
        {
            var g = new Proto
            {
                Source = f.Source, LineDefined = f.LineDefined, LastLineDefined = f.LastLineDefined, Nups = f.Nups, NumParams = f.NumParams,
                IsVararg = f.IsVararg, MaxStack = f.MaxStack, Code = f.Code, K = f.K, P = f.P.Select(Stub).ToList()
            };
            if (!Apply(g, fid, variant)) return null;
            foreach (var c in g.P) c.Upvalues = new List<byte[]>();
            FillUpNames(g, new HashSet<Proto>(g.P.Append(g)));
            var w = new Chunk { Header = hdr.Header, BigEndian = hdr.BigEndian, IntSize = hdr.IntSize, SizeTSize = hdr.SizeTSize, InstrSize = hdr.InstrSize, NumSize = hdr.NumSize, Integral = hdr.Integral, Main = Wrap(g) };
            return Unluac(o, w.Write(), tmp + ".st.luac");
        }

        /// <summary>Puts unluac's own (uncompilable) text for each stubbed function, as a comment, above its marker line.</summary>
        static byte[] AnnotateStubs(byte[] src, Dictionary<string, byte[]> texts)
        {
            if (texts.Count == 0) return src;
            var lines = Encoding.Latin1.GetString(src).Split('\n').ToList();
            foreach (var kv in texts)
            {
                int at = lines.FindIndex(l => l.TrimStart() == $"NAUTILUS_UNDECOMPILED = \"{kv.Key}\"");
                if (at < 0) continue;
                string ind = lines[at].Substring(0, lines[at].Length - lines[at].TrimStart().Length);
                string body = kv.Value == null ? "(unluac produced no output)" : Encoding.Latin1.GetString(kv.Value).TrimEnd();
                string eq = "=";
                while (body.Contains("]" + eq + "]")) eq += "=";
                var block = new List<string> { ind + "-- NAUTILUS-UNVERIFIED: this function could not be decompiled into Lua that compiles;",
                    ind + "-- unluac's attempt is kept below as a comment, and the code after it is a placeholder.", ind + "--[" + eq + "[" };
                block.AddRange(body.Split('\n'));
                block.Add("]" + eq + "]");
                lines.InsertRange(at, block);
            }
            return Encoding.Latin1.GetBytes(string.Join("\n", lines));
        }

        static object StandaloneOk(Options o, Chunk hdr, Proto f, int fid, string variant, string tmp)
        {
            var g = new Proto
            {
                Source = f.Source, LineDefined = f.LineDefined, LastLineDefined = f.LastLineDefined, Nups = f.Nups, NumParams = f.NumParams,
                IsVararg = f.IsVararg, MaxStack = f.MaxStack, Code = f.Code, K = f.K, P = f.P.Select(Stub).ToList()
            };
            if (!Apply(g, fid, variant)) return false;
            foreach (var c in g.P) c.Upvalues = new List<byte[]>();
            FillUpNames(g, new HashSet<Proto>(g.P.Append(g)));
            var w = new Chunk { Header = hdr.Header, BigEndian = hdr.BigEndian, IntSize = hdr.IntSize, SizeTSize = hdr.SizeTSize, InstrSize = hdr.InstrSize, NumSize = hdr.NumSize, Integral = hdr.Integral, Main = Wrap(g) };
            var outp = Unluac(o, w.Write(), tmp + ".sa.luac");
            if (outp == null) return false;
            if (HasGoto(outp))
            {
                var q = QuarantineGotos(outp, out _);
                return Compiles(o, q, tmp + ".sa.lua") ? "goto" : (object)false;
            }
            return Compiles(o, outp, tmp + ".sa.lua") ? true : (object)false;
        }

        /// <summary>The .luac with restored local tables (and readable names) written in, for any Lua 5.1 decompiler.</summary>
        public static byte[] Annotate(byte[] data, bool readableNames = true) =>
            Build(data, new Dictionary<string, string>(), out _, readableNames ? new HashSet<string>() : null);

        static byte[] Build(byte[] data, Dictionary<string, string> choice, out int restored, HashSet<string> plain = null)
        {
            var c = Chunk.Read(data);
            var renamed = new HashSet<Proto>();
            var raws = new Dictionary<Proto, List<Local>>();
            var paths = new Dictionary<Proto, string>();
            int fid = 0;
            restored = 0;
            foreach (var (p, f) in Flat(c.Main))
            {
                fid++;
                paths[f] = p;
                if (!f.Stripped) continue;            // keep real debug information
                choice.TryGetValue(p, out var v);
                if (!Apply(f, fid, v ?? "", out var raw)) Apply(f, fid, "STRIPPED");
                else if ((v ?? "") != "STRIPPED" && !(v ?? "").StartsWith("STUB:")) { restored++; raws[f] = raw; }
                renamed.Add(f);
            }
            if (plain != null)
            {
                var globals = new Dictionary<Proto, HashSet<string>>();
                CollectGlobals(c.Main, globals);
                NameTree(c.Main, renamed, raws, paths, plain, globals);
            }
            if (renamed.Count > 0) FillUpNames(c.Main, renamed);
            return c.Write();
        }

        // ------------------------------------------------------------------ readable names
        // Stripped files have no names, so the restored locals get names from how they are used (self for methods, i/j/k
        // and k,v / i,v for loops, a field or function name for values read from one). Names are kept apart from every
        // global the function uses and from the upvalues it captures, so the meaning cannot change; the recompile check
        // then confirms it per function, and any function whose bytecode changes goes back to plain numbered names.

        static readonly HashSet<string> LuaKeywords = new HashSet<string> { "and", "break", "do", "else", "elseif", "end", "false", "for", "function",
            "if", "in", "local", "nil", "not", "or", "repeat", "return", "then", "true", "until", "while", "arg", "self", "_G", "_ENV" };

        static HashSet<string> CollectGlobals(Proto f, Dictionary<Proto, HashSet<string>> acc)
        {
            var set = new HashSet<string>();
            foreach (var raw in f.Code)
            {
                int op = (int)(raw & 0x3F);
                if (op == GETGLOBAL || op == SETGLOBAL)
                {
                    int bx = (int)((raw >> 14) & 0x3FFFF);
                    if (bx < f.K.Count && f.K[bx].type == 4) set.Add(Encoding.Latin1.GetString((byte[])f.K[bx].value));
                }
            }
            foreach (var ch in f.P) set.UnionWith(CollectGlobals(ch, acc));
            acc[f] = set;
            return set;
        }

        static string KStr(Proto f, int rk)
        {
            if (rk < 256 || rk - 256 >= f.K.Count || f.K[rk - 256].type != 4) return null;
            return Encoding.Latin1.GetString((byte[])f.K[rk - 256].value);
        }

        static string NiceName(string s)
        {
            if (string.IsNullOrEmpty(s)) return null;
            foreach (var pre in new[] { "Get", "get", "Create", "create", "Find", "find", "Load", "load", "New", "new" })
                if (s.Length > pre.Length + 1 && s.StartsWith(pre) && char.IsUpper(s[pre.Length])) { s = s.Substring(pre.Length); break; }
            var sb = new StringBuilder();
            foreach (char ch in s) if (char.IsLetterOrDigit(ch) && ch < 128 || ch == '_') sb.Append(ch);
            s = sb.ToString();
            if (s.Length == 0 || char.IsDigit(s[0])) return null;
            if (s.Length > 1 && !(s.Length > 1 && char.IsUpper(s[1]) && char.IsUpper(s[0]))) s = char.ToLowerInvariant(s[0]) + s.Substring(1);
            else if (s.Length == 1) s = s.ToLowerInvariant();
            if (s.Length > 28) s = s.Substring(0, 28);
            return s;
        }

        /// <summary>The name of the function a CALL at callPc calls (the last write to its base register before it).</summary>
        static string CalleeName(Proto f, List<Ins> ins, int callPc)
        {
            int a = ins[callPc].A;
            for (int p = callPc - 1; p >= 0 && p >= callPc - 64; p--)
            {
                var i = ins[p];
                if (i.Pseudo || !i.Writes.Contains(a)) continue;
                if (i.Op == GETGLOBAL && i.Bx < f.K.Count && f.K[i.Bx].type == 4) return Encoding.Latin1.GetString((byte[])f.K[i.Bx].value);
                if (i.Op == GETTABLE)
                {
                    string key = KStr(f, i.C);
                    // Vector4.Create(), Thing.New(): a bare verb says less than the table it belongs to
                    if (key != null && Array.IndexOf(new[] { "Create", "create", "New", "new", "Clone", "clone", "Copy", "copy", "Get", "get", "Load", "load", "Find", "find" }, key) >= 0)
                        for (int q = p - 1; q >= 0 && q >= p - 16; q--)
                        {
                            var j = ins[q];
                            if (j.Pseudo || !j.Writes.Contains(i.B)) continue;
                            if (j.Op == GETGLOBAL && j.Bx < f.K.Count && f.K[j.Bx].type == 4) return Encoding.Latin1.GetString((byte[])f.K[j.Bx].value);
                            if (j.Op == GETTABLE) return KStr(f, j.C) ?? key;
                            break;
                        }
                    return key;
                }
                if (i.Op == SELF && i.A == a) return KStr(f, i.C);
                return null;
            }
            return null;
        }

        static string Suggest(Proto f, List<Ins> ins, Local l, bool method)
        {
            if (l.Kind == "param")
            {
                if (l.Index == 0 && method) return "self";
                foreach (var i in ins)    // a parameter stored into a field is usually named after it: obj.url = url
                    if (!i.Pseudo && i.Op == SETTABLE && i.C == l.Reg && KStr(f, i.B) is string key) return NiceName(key);
                return null;
            }
            if (l.Kind == "for") return "i";
            if (l.Kind == "tfor")
            {
                // the loop's generator: CALL right before the opening JMP
                string gen = l.DeclPc > 0 && ins[l.DeclPc - 1].Op == CALL ? CalleeName(f, ins, l.DeclPc - 1) : null;
                if (l.Index == 0) return gen == "ipairs" ? "i" : (gen == "gmatch" ? "m" : "k");
                if (l.Index == 1 && (gen == "pairs" || gen == "ipairs"))
                {
                    // for k, item in pairs(self.items): the singular of the collection's name
                    string coll = CollectionName(f, ins, l.DeclPc - 1);
                    string one = Singular(coll);
                    if (one != null) return one;
                }
                return l.Index == 1 ? "v" : "v" + l.Index;
            }
            if (l.DeclPc < 0 || l.DeclPc >= ins.Count) return null;
            var d = ins[l.DeclPc];
            switch (d.Op)
            {
                case GETGLOBAL: return d.Bx < f.K.Count && f.K[d.Bx].type == 4 ? NiceName(Encoding.Latin1.GetString((byte[])f.K[d.Bx].value)) : null;
                case GETTABLE:
                    {
                        if (d.C >= 256 && d.C - 256 < f.K.Count && f.K[d.C - 256].type == 3)
                        {
                            // local v = t.contentStack[1]: an element of a collection read by number
                            for (int p = l.DeclPc - 1; p >= 0 && p >= l.DeclPc - 16; p--)
                            {
                                var j = ins[p];
                                if (j.Pseudo || !j.Writes.Contains(d.B)) continue;
                                if (j.Op == GETTABLE && Singular(KStr(f, j.C)) is string one) return one;
                                break;
                            }
                            return null;
                        }
                        return NiceName(KStr(f, d.C));
                    }
                case CALL:
                    {
                        string fn = CalleeName(f, ins, l.DeclPc);
                        string n = NiceName(fn);
                        if (n == null) return null;
                        return l.Reg == d.A ? n : n + (l.Reg - d.A + 1);
                    }
                case NEWTABLE: return "t";
                case CLOSURE: return "fn";
                case CONCAT: return "str";
                case LEN: return "count";
                case LOADBOOL: return "flag";
                case LOADK: return d.Bx < f.K.Count && f.K[d.Bx].type == 4 ? "str" : "n";
                case VARARG: return "args";
                default: return IsArith(d.Op) || d.Op == UNM ? "n" : null;
            }
        }

        static readonly HashSet<string> GenericNames = new HashSet<string> { "t", "v", "n", "str", "fn", "flag", "count", "args" };

        /// <summary>A name that says little: a generic one, or a type name taken from a constructor call (Vector4.Create()).</summary>
        static bool IsWeakName(Proto f, List<Ins> ins, Local l, string name)
        {
            if (GenericNames.Contains(name)) return true;
            if (l.DeclPc >= 0 && l.DeclPc < ins.Count && ins[l.DeclPc].Op == CALL)
            {
                int a = ins[l.DeclPc].A;
                for (int p = l.DeclPc - 1; p >= 0 && p >= l.DeclPc - 64; p--)
                {
                    var i = ins[p];
                    if (i.Pseudo || !i.Writes.Contains(a)) continue;
                    string key = i.Op == GETTABLE || i.Op == SELF ? KStr(f, i.C) : null;
                    return key != null && Array.IndexOf(new[] { "Create", "create", "New", "new", "Clone", "clone", "Copy", "copy" }, key) >= 0;
                }
            }
            return false;
        }

        /// <summary>The field a local's value is stored into while it is in scope (self.pos = v -> "pos").</summary>
        static string StoredFieldName(Proto f, List<Ins> ins, Local l)
        {
            int end = Math.Min(l.End ?? ins.Count, ins.Count);
            for (int p = Math.Max(0, l.Start); p < end; p++)
            {
                var i = ins[p];
                if (i.Pseudo) continue;
                if (i.Writes.Contains(l.Reg) && p > l.Start) break;   // reassigned: later stores hold another value
                if (i.Op == SETTABLE && i.C == l.Reg && i.A != l.Reg && KStr(f, i.B) is string key)
                {
                    string n = NiceName(key);
                    if (n != null && !GenericNames.Contains(n)) return n;
                }
            }
            return null;
        }

        /// <summary>A name from a call that fills the local in (e:GetPosition(v) -> "position"): buffers made with
        /// Vector4.Create() are usually filled in by a call whose result is discarded.</summary>
        static string ArgUseName(Proto f, List<Ins> ins, Local l)
        {
            int end = Math.Min(l.End ?? ins.Count, ins.Count);
            int looked = 0;
            for (int p = Math.Max(0, l.Start); p < end && looked < 6; p++)
            {
                var i = ins[p];
                if (i.Pseudo) continue;
                if (i.Writes.Contains(l.Reg) && p > l.Start) break;
                if (i.Op != MOVE || i.B != l.Reg || i.A <= l.Reg) continue;
                looked++;
                for (int q = p + 1; q < end && q < p + 24; q++)   // the call this argument goes to
                {
                    var c = ins[q];
                    if (c.Op != CALL || c.A >= i.A || !c.Reads.Contains(i.A)) continue;
                    if (c.C != 1) break;   // a call that fills its argument in returns nothing (GetDistance(v, w) returns a value)
                    string fn = CalleeName(f, ins, q);
                    if (fn == null) break;
                    foreach (var pre in new[] { "Get", "get", "Compute", "compute", "Calc", "calc", "Read", "read", "Fill", "fill" })
                        if (fn.Length > pre.Length + 1 && fn.StartsWith(pre) && char.IsUpper(fn[pre.Length]))
                        {
                            string n = NiceName(fn.Substring(pre.Length));
                            if (n != null && !GenericNames.Contains(n) && n.Length > 2) return n;
                        }
                    break;
                }
            }
            return null;
        }

        /// <summary>A table's role: setmetatable(t, X) makes it an object; return t makes it the result.</summary>
        static string RoleName(Proto f, List<Ins> ins, Local l)
        {
            if (l.DeclPc < 0 || l.DeclPc >= ins.Count || ins[l.DeclPc].Op != NEWTABLE) return null;
            int end = Math.Min(l.End ?? ins.Count, ins.Count);
            for (int p = Math.Max(0, l.Start); p < end; p++)
            {
                var i = ins[p];
                if (i.Pseudo) continue;
                if (i.Writes.Contains(l.Reg) && p > l.Start) break;
                if (i.Op == MOVE && i.B == l.Reg && i.A > l.Reg)
                    for (int q = p + 1; q < end && q < p + 8; q++)
                    {
                        var c = ins[q];
                        if (c.Op != CALL || c.A >= i.A || !c.Reads.Contains(i.A)) continue;
                        if (i.A == c.A + 1 && CalleeName(f, ins, q) == "setmetatable") return "obj";
                        break;
                    }
                if (i.Op == RETURN && i.A == l.Reg && i.B == 2) return "result";
            }
            return null;
        }

        static readonly string[] FillPrefixes = { "Get", "get", "Compute", "compute", "Calc", "calc", "Read", "read", "Fill", "fill" };
        static readonly string[] SetPrefixes = { "Set", "set" };

        static string FillCallName(Proto f, List<Ins> ins, int argReg, int from, int end, bool setter = false)
        {
            for (int q = from; q < end && q < from + 24; q++)   // the call the argument goes to
            {
                var c = ins[q];
                if (c.Op != CALL || c.A >= argReg || !c.Reads.Contains(argReg)) continue;
                if (c.C != 1) return null;   // a call that fills its argument in returns nothing
                string fn = CalleeName(f, ins, q);
                if (fn == null) return null;
                // e:SetPosition(v) / SetPosition(v): only the sole argument of a setter is named after it
                if (setter && !(c.B == 3 && argReg == c.A + 2 && q > 0 && IsSelfCall(ins, c)) && !(c.B == 2 && argReg == c.A + 1)) return null;
                foreach (var pre in setter ? SetPrefixes : FillPrefixes)
                    if (fn.Length > pre.Length + 1 && fn.StartsWith(pre) && char.IsUpper(fn[pre.Length]))
                    {
                        string n = NiceName(fn.Substring(pre.Length));
                        return n != null && !GenericNames.Contains(n) && n.Length > 2 ? n : null;
                    }
                return null;
            }
            return null;
        }

        static bool IsSelfCall(List<Ins> ins, Ins call)
        {
            for (int p = call.Pc - 1; p >= 0 && p >= call.Pc - 24; p--)
                if (!ins[p].Pseudo && ins[p].Writes.Contains(call.A)) return ins[p].Op == SELF;
            return false;
        }

        /// <summary>e:SetPosition(v) -> position: a value whose first use is as the only argument of a setter.</summary>
        static string SetterArgName(Proto f, List<Ins> ins, Local l)
        {
            int end = Math.Min(l.End ?? ins.Count, ins.Count);
            for (int p = Math.Max(0, l.Start); p < end; p++)
            {
                var i = ins[p];
                if (i.Pseudo) continue;
                if (i.Writes.Contains(l.Reg) && p > l.Start) break;
                if (i.Op != MOVE || i.B != l.Reg || i.A <= l.Reg) continue;
                return FillCallName(f, ins, i.A, p + 1, end, setter: true);
            }
            return null;
        }

        /// <summary>do local v = Vector4.Create(); function X.Update() e:GetPosition(v) end end: a buffer made once and
        /// captured by the functions that fill it in.</summary>
        static string CapturedArgUseName(Proto f, List<Ins> ins, Local l, bool setter = false)
        {
            int end = Math.Min(l.End ?? ins.Count, ins.Count);
            for (int p = Math.Max(0, l.Start); p < end; p++)
            {
                var i = ins[p];
                if (i.Pseudo || i.Op != CLOSURE || i.Bx >= f.P.Count) continue;
                var child = f.P[i.Bx];
                for (int u = 0; u < child.Nups && p + 1 + u < ins.Count; u++)
                {
                    var cap = ins[p + 1 + u];
                    if (cap.Op != MOVE || cap.B != l.Reg) continue;
                    var cins = Analyse(child);
                    foreach (var g in cins)
                        if (!g.Pseudo && g.Op == GETUPVAL && g.B == u)
                        {
                            string n = FillCallName(child, cins, g.A, g.Pc + 1, cins.Count, setter);
                            if (n != null) return n;
                        }
                }
            }
            return null;
        }

        /// <summary>The name of the collection passed to pairs()/ipairs() by the CALL at callPc (a field or global).</summary>
        static string CollectionName(Proto f, List<Ins> ins, int callPc)
        {
            if (callPc < 0 || ins[callPc].Op != CALL) return null;
            int arg = ins[callPc].A + 1;
            for (int p = callPc - 1; p >= 0 && p >= callPc - 32; p--)
            {
                var i = ins[p];
                if (i.Pseudo || !i.Writes.Contains(arg)) continue;
                if (i.Op == GETTABLE) return KStr(f, i.C);
                if (i.Op == GETGLOBAL && i.Bx < f.K.Count && f.K[i.Bx].type == 4) return Encoding.Latin1.GetString((byte[])f.K[i.Bx].value);
                return null;
            }
            return null;
        }

        static string Singular(string plural)
        {
            string n = NiceName(plural);
            if (n == null || n.Length < 4) return null;
            if (n.EndsWith("ies")) return n.Substring(0, n.Length - 3) + "y";
            if (n.EndsWith("sses") || n.EndsWith("xes") || n.EndsWith("ches") || n.EndsWith("shes")) return n.Substring(0, n.Length - 2);
            if (n.EndsWith("s") && !n.EndsWith("ss") && !n.EndsWith("us")) return n.Substring(0, n.Length - 1);
            if (n.EndsWith("List") && n.Length > 4) return n.Substring(0, n.Length - 4);
            if (n.EndsWith("Table") && n.Length > 5) return n.Substring(0, n.Length - 5);
            return null;
        }

        static bool IsMethod(Proto f, List<Ins> ins)
        {
            if (f.NumParams == 0) return false;
            foreach (var i in ins)
            {
                if (i.Pseudo) continue;
                if (i.Op == SELF && i.B == 0) return true;
                if ((i.Op == GETTABLE && i.B == 0 || i.Op == SETTABLE && i.A == 0) && (i.Op == GETTABLE ? KStr(f, i.C) : KStr(f, i.B)) != null) return true;
            }
            return false;
        }

        static void NameTree(Proto f, HashSet<Proto> renamed, Dictionary<Proto, List<Local>> raws, Dictionary<Proto, string> paths,
                             HashSet<string> plain, Dictionary<Proto, HashSet<string>> globals)
        {
            if (raws.TryGetValue(f, out var raw) && !plain.Contains(paths[f]) && f.LocVars.Count == raw.Count)
            {
                var ins = Analyse(f);
                var taken = new HashSet<string>(globals[f]);
                foreach (var u in f.Upvalues) if (u != null) taken.Add(Encoding.Latin1.GetString(u));
                bool method = IsMethod(f, ins) && !taken.Contains("self");
                var names = new string[raw.Count];
                for (int k = 0; k < raw.Count; k++)
                {
                    var l = raw[k];
                    string cur = Encoding.Latin1.GetString(f.LocVars[k].name);
                    if (l.Kind == "hidden") { names[k] = cur; continue; }
                    string want = Suggest(f, ins, l, method) ?? (l.Kind == "param" ? ((char)('a' + Math.Min(l.Index, 25))).ToString() : "v");
                    if (l.Kind == "local" && IsWeakName(f, ins, l, want))
                        want = StoredFieldName(f, ins, l) ?? ArgUseName(f, ins, l) ?? CapturedArgUseName(f, ins, l) ?? RoleName(f, ins, l)
                            ?? SetterArgName(f, ins, l) ?? CapturedArgUseName(f, ins, l, setter: true) ?? want;   // self.items = t -> items; e:GetPosition(v) -> position
                    bool Clash(string nm)
                    {
                        if (nm != "self" && (LuaKeywords.Contains(nm) || taken.Contains(nm))) return true;
                        for (int j = 0; j < k; j++)
                        {
                            var o = raw[j];
                            bool overlap = (o.Start <= l.Start && l.Start < o.End) || o.Start == l.Start || (l.Start <= o.Start && o.Start < l.End);
                            if (overlap && names[j] == nm) return true;
                        }
                        return false;
                    }
                    string pick = null;
                    if (l.Kind == "for")
                        foreach (var c in new[] { "i", "j", "k", "n" }) if (!Clash(c)) { pick = c; break; }
                    if (pick == null && want == "self" && !Clash("self")) pick = "self";
                    if (pick == null && want != "self")
                        for (int n = 1; n < 100 && pick == null; n++) { string c = n == 1 ? want : want + n; if (!Clash(c)) pick = c; }
                    names[k] = pick ?? cur;
                }
                f.LocVars = f.LocVars.Select((t, k) => (Encoding.Latin1.GetBytes(names[k]), t.start, t.end)).ToList();
            }
            // children see this function's names as their upvalue names
            var one = new HashSet<Proto>(f.P.Where(renamed.Contains));
            if (one.Count > 0) FillUpNamesShallow(f, one);
            foreach (var c in f.P) NameTree(c, renamed, raws, paths, plain, globals);
        }

        static void FillUpNamesShallow(Proto f, HashSet<Proto> targets)
        {
            var saveChildren = f.P.Select(c => c.P).ToList();
            // reuse FillUpNames on f alone: temporarily hide grandchildren
            for (int i = 0; i < f.P.Count; i++) f.P[i].P = new List<Proto>();
            FillUpNames(f, targets);
            for (int i = 0; i < f.P.Count; i++) f.P[i].P = saveChildren[i];
        }

        static bool SameK((byte type, object value) x, (byte type, object value) y)
        {
            if (x.type != y.type) return false;
            return x.type switch
            {
                0 => true,
                1 => (bool)x.value == (bool)y.value,
                3 => (float)(double)x.value == (float)(double)y.value || (double)x.value == (double)y.value,
                _ => ((byte[])x.value).SequenceEqual((byte[])y.value)
            };
        }

        static bool SameFn(Proto a, Proto b) =>
            a.Code.SequenceEqual(b.Code) && a.K.Count == b.K.Count && a.K.Zip(b.K).All(t => SameK(t.First, t.Second))
            && a.NumParams == b.NumParams && a.IsVararg == b.IsVararg && a.Nups == b.Nups && a.P.Count == b.P.Count;

        static (List<bool> flags, string error) Verify(Options o, byte[] src, List<(string path, Proto f)> fo, string tmp)
        {
            byte[] re;
            if (o.HomeLuac == null)
            {
                // Home's compiler, built in: byte for byte what HomeLuaC.exe writes
                if (!HomeLuaCompiler.TryCompile(src, "@" + tmp + ".out.lua", true, out re, out var cerr))
                    return (null, "(the decompiled source does not compile: " + Trim(cerr.Short, 200) + ")");
            }
            else
            {
                File.WriteAllBytes(tmp + ".out.lua", src);
                var (code, _, err) = Run(o.HomeLuac, $"-s -o \"{tmp}.re.luac\" \"{tmp}.out.lua\"", 60000, o.Cancel);
                if (code != 0) return (null, "(the decompiled source does not compile: " + Trim(err, 200) + ")");
                re = File.ReadAllBytes(tmp + ".re.luac");
            }
            var fn = Flat(Chunk.Read(re).Main);
            if (fn.Count != fo.Count) return (null, $"(function count differs: {fo.Count} vs {fn.Count})");
            return (Enumerable.Range(0, fo.Count).Select(i => SameFn(fo[i].f, fn[i].f)).ToList(), null);
        }

        // ------------------------------------------------------------------ unluac-rs fallback

        static byte[] SpliceFromUnluacRs(Options o, byte[] data, Dictionary<string, string> choice, HashSet<string> plain, byte[] baseSrc,
                                         List<bool> flags, List<(string path, Proto f)> fo, string tmp, out List<bool> outFlags, out int used)
        {
            outFlags = null; used = 0;
            // unluac-rs always gets the inferred tables, even where unluac needed its own stripped mode
            var rsChoice = choice.Where(kv => kv.Value != "STRIPPED").ToDictionary(kv => kv.Key, kv => kv.Value);
            File.WriteAllBytes(tmp + ".rs.luac", Build(data, rsChoice, out _, plain));
            var (code, _, err) = Run(o.UnluacRsCli, $"\"{tmp}.rs.luac\" -D lua5.1 --comment none -o \"{tmp}.rs.lua\"", o.UnluacTimeoutMs, o.Cancel);
            if ((code != 0 && code != 2) || !File.Exists(tmp + ".rs.lua")) { if (DebugLog.On) DebugLog.Write("LUA", $"unluac-cli exit {code}: {Trim(err, 300)}"); return null; }
            byte[] rsSrc = File.ReadAllBytes(tmp + ".rs.lua");
            var (rsFlags, _) = Verify(o, rsSrc, fo, tmp + "r");
            if (rsFlags == null) return null;
            string baseText = Encoding.Latin1.GetString(baseSrc), rsText = Encoding.Latin1.GetString(rsSrc);
            var baseSpans = FunctionBodies(baseText);
            var rsSpans = FunctionBodies(rsText);
            if (baseSpans == null || rsSpans == null || baseSpans.Count != fo.Count - 1 || rsSpans.Count != fo.Count - 1) return null;
            // outermost functions unluac got wrong and unluac-rs got right (a nested one comes along with its parent)
            var cand = new List<int>();
            for (int i = 1; i < fo.Count; i++)
                if (!flags[i] && rsFlags[i] && !cand.Any(c => fo[i].path.StartsWith(fo[c].path + "."))) cand.Add(i);
            for (int round = 0; round < 4 && cand.Count > 0; round++)
            {
                var text = new StringBuilder(baseText);
                foreach (var i in cand.OrderByDescending(i => baseSpans[i - 1].start))
                {
                    var (bs, be) = baseSpans[i - 1];
                    var (rs, re) = rsSpans[i - 1];
                    text.Remove(bs, be - bs).Insert(bs, rsText.Substring(rs, re - rs));
                }
                var candidate = Encoding.Latin1.GetBytes(text.ToString());
                var (nflags, _) = Verify(o, candidate, fo, tmp + "s");
                if (nflags == null) { cand.RemoveAt(cand.Count - 1); continue; }
                // drop swaps that left their function unverified or broke something that verified before
                var bad = cand.Where(c => !nflags[c] || Enumerable.Range(0, fo.Count).Any(j => (j == c || fo[j].path.StartsWith(fo[c].path + ".")) && flags[j] && !nflags[j])).ToList();
                bool elsewhere = Enumerable.Range(0, fo.Count).Any(j => flags[j] && !nflags[j] && !cand.Any(c => j == c || fo[j].path.StartsWith(fo[c].path + ".")));
                if (bad.Count == 0 && !elsewhere && nflags.Count(x => x) > flags.Count(x => x))
                {
                    outFlags = nflags; used = cand.Count;
                    return candidate;
                }
                if (bad.Count == 0) return null;
                cand = cand.Except(bad).ToList();
            }
            return null;
        }

        /// <summary>For every function in decompiled Lua text, in source order (which is the bytecode's function order), the
        /// span of its parameters and body: from its '(' to the start of its closing 'end'. Null if the text could
        /// not be scanned.</summary>
        static List<(int start, int end)> FunctionBodies(string s)
        {
            var result = new List<(int start, int end)>();
            var stack = new Stack<(char kind, int fn)>();   // f = function, b = block (if/do), r = repeat
            int i = 0, n = s.Length;
            int pendingFn = -1, parenDepth = 0;
            bool IsId(char c) => char.IsLetterOrDigit(c) || c == '_';
            int LongBracket(int p)   // at '[': returns level if [==[ form, else -1
            {
                int q = p + 1, lvl = 0;
                while (q < n && s[q] == '=') { lvl++; q++; }
                return q < n && s[q] == '[' ? lvl : -1;
            }
            int SkipLong(int p, int lvl)   // p at first '[': returns index after closing bracket
            {
                string close = "]" + new string('=', lvl) + "]";
                int e = s.IndexOf(close, p + lvl + 2, StringComparison.Ordinal);
                return e < 0 ? n : e + close.Length;
            }
            while (i < n)
            {
                char c = s[i];
                if (char.IsWhiteSpace(c)) { i++; continue; }
                if (c == '-' && i + 1 < n && s[i + 1] == '-')
                {
                    if (i + 2 < n && s[i + 2] == '[' && LongBracket(i + 2) >= 0) { i = SkipLong(i + 2, LongBracket(i + 2)); continue; }
                    while (i < n && s[i] != '\n') i++;
                    continue;
                }
                if (c == '[' && LongBracket(i) >= 0) { i = SkipLong(i, LongBracket(i)); continue; }
                if (c == '"' || c == '\'')
                {
                    i++;
                    while (i < n && s[i] != c) { if (s[i] == '\\') i++; i++; }
                    i++;
                    continue;
                }
                if (char.IsDigit(c) || (c == '.' && i + 1 < n && char.IsDigit(s[i + 1])))
                {
                    while (i < n && (IsId(s[i]) || s[i] == '.' || ((s[i] == '+' || s[i] == '-') && (s[i - 1] == 'e' || s[i - 1] == 'E') && !(i > 1 && (s[i - 2] == '0') && (s[i - 1] == 'x' || s[i - 1] == 'X'))))) i++;
                    continue;
                }
                if (char.IsLetter(c) || c == '_')
                {
                    int st = i;
                    while (i < n && IsId(s[i])) i++;
                    string w = s.Substring(st, i - st);
                    switch (w)
                    {
                        case "function": result.Add((-1, -1)); pendingFn = result.Count - 1; parenDepth = 0; break;
                        case "if": case "do": stack.Push(('b', -1)); break;
                        case "repeat": stack.Push(('r', -1)); break;
                        case "until": if (stack.Count == 0 || stack.Pop().kind != 'r') return null; break;
                        case "end":
                            {
                                if (stack.Count == 0) return null;
                                var top = stack.Pop();
                                if (top.kind == 'r') return null;
                                if (top.kind == 'f') result[top.fn] = (result[top.fn].start, st);
                                break;
                            }
                    }
                    continue;
                }
                if (pendingFn >= 0)
                {
                    if (c == '(' && parenDepth++ == 0) result[pendingFn] = (i, -1);   // swap from the parameter list on
                    else if (c == ')' && --parenDepth == 0)
                    {
                        stack.Push(('f', pendingFn));
                        pendingFn = -1;
                    }
                }
                i++;
            }
            if (stack.Count != 0 || pendingFn >= 0 || result.Any(r => r.start < 0 || r.end < 0)) return null;
            return result;
        }

        /// <summary>Decompile one .luac file. Throws nothing: problems come back in Result.Error.</summary>
        /// <summary>A file with debug info is decompiled in one go with its own local table, with no per-function fallback,
        /// so one function unluac gets wrong can make the whole file uncompilable. When that happens, the same file without
        /// its debug info goes through the full restore (inferred locals, per-function fallbacks, unluac-rs) and the result
        /// that proves more functions is kept.</summary>
        static Result ViaStrippedCopy(byte[] data, Options o, Result direct, string tmpDir, Action<string> log)
        {
            if (Off("debugstrip")) return direct;
            try
            {
                var ch = Chunk.Read(data);
                void Strip(Proto f)
                {
                    f.Source = null; f.LineInfo = Array.Empty<int>(); f.LocVars = new List<(byte[], int, int)>(); f.Upvalues = new List<byte[]>();
                    foreach (var c in f.P) Strip(c);
                }
                Strip(ch.Main);
                string sp = Path.Combine(tmpDir, "stripped.luac");
                File.WriteAllBytes(sp, ch.Write());
                log?.Invoke("   the file's own local table did not decompile cleanly; trying the full restore on a copy without debug info");
                var r = Restore(sp, o);
                if (r.Success && (!direct.Success || r.Identical > direct.Identical))
                {
                    r.Summary = "had debug info; decompiled from a copy without it (" + r.Summary + ")";
                    string body = Encoding.Latin1.GetString(r.Source);
                    int nl = body.IndexOf('\n');
                    r.Source = Encoding.Latin1.GetBytes($"-- Decompiled by Nautilus (unluac + Home local restore): {r.Summary}\n" + body.Substring(nl + 1));
                    return r;
                }
            }
            catch (Exception ex) { if (DebugLog.On) DebugLog.Error("LUA", "stripped-copy fallback", ex); }
            return direct;
        }

        public static Result Restore(string luacPath, Options o)
        {
            var res = new Result();
            string tmpDir = Path.Combine(Path.GetTempPath(), "nautilus_luarestore_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(tmpDir);
            string tmp = Path.Combine(tmpDir, "f");
            void Log(string s) { o.Log?.Invoke(s); if (DebugLog.On) DebugLog.Write("LUA", s); }
            try
            {
                byte[] data = File.ReadAllBytes(luacPath);
                var orig = Chunk.Read(data);
                var fo = Flat(orig.Main);
                res.Functions = fo.Count;
                res.HadDebugInfo = fo.All(t => !t.f.Stripped);
                if (DebugLog.On)
                    DebugLog.Write("LUA", $"{Path.GetFileName(luacPath)}: {fo.Count} function(s), header {BitConverter.ToString(orig.Header)}, "
                        + $"{fo.Count(t => t.f.Stripped)} stripped");

                var choice = new Dictionary<string, string>();
                var stubText = new Dictionary<string, byte[]>();
                var markedFrom = new Dictionary<string, string>();
                byte[] src = Unluac(o, Build(data, choice, out int restored), tmp + ".in.luac");
                bool wholeOk = src != null && !HasGoto(src) && Compiles(o, src, tmp + ".chk.lua");
                if (!wholeOk && !res.HadDebugInfo)
                {
                    Log($"   whole-file decompile failed; checking {fo.Count} function(s) one by one");
                    for (int fid = 1; fid <= fo.Count; fid++)
                    {
                        o.Cancel.ThrowIfCancellationRequested();
                        var (p, f) = fo[fid - 1];
                        if (!f.Stripped) continue;
                        string fallback = null;
                        bool found = false;
                        int cleanAt = Variants.Length;
                        for (int vi = 0; vi < Variants.Length; vi++)
                        {
                            string v = Variants[vi];
                            var r = StandaloneOk(o, orig, f, fid, v, tmp);
                            if (r is bool b && b)
                            {
                                if (v != "") { choice[p] = v; Log($"   {p}: {(v == "STRIPPED" ? "using unluac's default handling" : "using alternative table (" + v + ")")}"); }
                                found = true; cleanAt = vi;
                                break;
                            }
                            if (r is string && fallback == null) fallback = v;
                        }
                        // the earlier tables with unluac's break unthreading turned off, or forced, may decompile cleanly too;
                        // the first choice is kept to go back to if the function then does not prove
                        if (cleanAt > 0 && !Off("nounthread"))
                        {
                            string before = found ? (choice.TryGetValue(p, out var cb) ? cb : "") : (fallback ?? "STRIPPED");
                            bool got = false;
                            for (int vi = 0; vi < Math.Min(cleanAt, Variants.Length) && !got; vi++)
                                foreach (var mark in new[] { "|nounthread", "|unthreadall" })
                                    if (StandaloneOk(o, orig, f, fid, Variants[vi] + mark, tmp) is bool b1 && b1)
                                    {
                                        choice[p] = Variants[vi] + mark; markedFrom[p] = before; found = true; got = true;
                                        Log($"   {p}: using alternative table ({Variants[vi] + mark})");
                                        break;
                                    }
                        }
                        if (!found && fallback == null && !Off("stub"))
                        {
                            // not even unluac's default output compiles: keep the rest of the file provable
                            choice[p] = "STUB:" + p;
                            stubText[p] = StandaloneText(o, orig, f, fid, "", tmp) ?? StandaloneText(o, orig, f, fid, "STRIPPED", tmp);
                            Log($"   {p}: could not be decompiled into code that compiles; replaced by a marked stub (NAUTILUS_UNDECOMPILED)");
                        }
                        else if (!found)
                        {
                            choice[p] = fallback ?? "STRIPPED";
                            Log($"   {p}: no clean decompile; unstructured jumps will be commented out (marked unverified)");
                        }
                    }
                    src = Unluac(o, Build(data, choice, out restored), tmp + ".in.luac");
                }
                res.Restored = restored;
                if (src == null)
                {
                    res.Error = "unluac could not decompile this file";
                    return res.HadDebugInfo ? ViaStrippedCopy(data, o, res, tmpDir, Log) : res;
                }
                if (HasGoto(src)) { src = QuarantineGotos(src, out int nq); res.Unverified = nq; }

                bool canProve = o.HomeLuac == null || File.Exists(o.HomeLuac);
                List<bool> flags = null;
                string verr = null;
                if (canProve) (flags, verr) = Verify(o, src, fo, tmp);

                // functions that compile but do not prove: retry them with unluac's break unthreading turned off, then forced
                foreach (var mark in new[] { "|nounthread", "|unthreadall" })
                {
                    if (!(canProve && flags != null && flags.Contains(false) && !res.HadDebugInfo && !Off("nounthread"))) break;
                    var alt = new Dictionary<string, string>(choice);
                    var tried = new List<int>();
                    for (int i = 0; i < fo.Count; i++)
                    {
                        if (flags[i] || !fo[i].f.Stripped) continue;
                        choice.TryGetValue(fo[i].path, out var cv); cv ??= "";
                        if (cv.EndsWith("|nounthread") || cv.EndsWith("|unthreadall") || cv.StartsWith("STUB:")) continue;
                        alt[fo[i].path] = cv + mark; tried.Add(i);
                    }
                    if (tried.Count == 0) continue;
                    var asrc = Unluac(o, Build(data, alt, out int arestored), tmp + ".nu.luac");
                    int anq = 0;
                    if (asrc != null && HasGoto(asrc)) asrc = QuarantineGotos(asrc, out anq);
                    var (aflags, _) = asrc == null ? (null, null) : Verify(o, asrc, fo, tmp + "u");
                    if (aflags != null && Enumerable.Range(0, fo.Count).All(i => !flags[i] || aflags[i]) && aflags.Count(x => x) > flags.Count(x => x))
                    {
                        foreach (var i in tried) if (aflags[i]) choice[fo[i].path] = alt[fo[i].path];
                        src = asrc; flags = aflags; res.Unverified = anq; restored = arestored; res.Restored = restored;
                    }
                }

                // a function given a break-unthreading table that still does not prove goes back to its first choice, kept only
                // if that proves more (its text can change how the enclosing function's closure is read)
                if (canProve && flags != null && markedFrom.Count > 0 && !res.HadDebugInfo)
                {
                    var alt = new Dictionary<string, string>(choice);
                    bool any = false;
                    for (int i = 0; i < fo.Count; i++)
                        if (!flags[i] && markedFrom.TryGetValue(fo[i].path, out var back) && choice.TryGetValue(fo[i].path, out var cur) && cur.Contains("unthread"))
                        { alt[fo[i].path] = back; any = true; }
                    if (any)
                    {
                        var asrc = Unluac(o, Build(data, alt, out int arestored), tmp + ".rv.luac");
                        int anq = 0;
                        if (asrc != null && HasGoto(asrc)) asrc = QuarantineGotos(asrc, out anq);
                        var (aflags, _) = asrc == null ? (null, null) : Verify(o, asrc, fo, tmp + "v");
                        if (aflags != null && aflags.Count(x => x) > flags.Count(x => x))
                        {
                            foreach (var kv in alt) choice[kv.Key] = kv.Value;
                            src = asrc; flags = aflags; res.Unverified = anq; restored = arestored; res.Restored = restored;
                        }
                    }
                }

                HashSet<string> finalPlain = null;
                // readable names, kept only where every function still recompiles identically
                if (o.ReadableNames && !res.HadDebugInfo && canProve && flags != null)
                {
                    var plain = new HashSet<string>();
                    for (int round = 0; round < 4; round++)
                    {
                        var named = Unluac(o, Build(data, choice, out _, plain), tmp + ".nm.luac");
                        if (named == null) break;
                        int nq2 = 0;
                        if (HasGoto(named)) named = QuarantineGotos(named, out nq2);
                        var (nflags, _) = Verify(o, named, fo, tmp + "n");
                        if (nflags == null) break;
                        var worse = Enumerable.Range(0, fo.Count).Where(i => flags[i] && !nflags[i]).Select(i => fo[i].path).ToList();
                        if (worse.Count == 0)
                        {
                            src = named; flags = nflags; res.Unverified = nq2; res.Named = true; finalPlain = plain;
                            if (plain.Count > 0) Log($"   {plain.Count} function(s) kept numbered names: {string.Join(", ", plain.Take(8))}");
                            break;
                        }
                        foreach (var w in worse) plain.Add(w);
                    }
                }

                // functions unluac got wrong: try unluac-rs's version of just those functions (same restored names, so the
                // texts are interchangeable), keeping each swap only if it verifies and breaks nothing else
                if (canProve && flags != null && flags.Contains(false) && !res.HadDebugInfo && o.UnluacRsCli != null && File.Exists(o.UnluacRsCli))
                {
                    try
                    {
                        var spliced = SpliceFromUnluacRs(o, data, choice, finalPlain, src, flags, fo, tmp, out var sflags, out int used);
                        if (spliced != null) { src = spliced; flags = sflags; res.FromUnluacRs = used; Log($"   {used} function(s) taken from unluac-rs"); }
                    }
                    catch (Exception ex) { if (DebugLog.On) DebugLog.Error("LUA", "unluac-rs fallback", ex); }
                }

                if (canProve)
                {
                    res.Verified = true;
                    if (flags == null) res.Differing.Add(verr);
                    else for (int i = 0; i < fo.Count; i++) { if (flags[i]) res.Identical++; else res.Differing.Add(fo[i].path); }
                }
                string proof = res.Verified
                    ? (res.Differing.Count == 0 ? $"all {res.Functions} functions recompile to identical bytecode"
                       : $"{res.Identical} of {res.Functions} functions recompile to identical bytecode; check: {string.Join(", ", res.Differing.Take(12))}{(res.Differing.Count > 12 ? ", ..." : "")}")
                    : "not verified (Home compiler not found)";
                res.Summary = (res.HadDebugInfo ? "had debug info" : $"locals restored in {res.Restored} of {res.Functions} functions" + (res.Named ? ", readable names" : "")
                    + (res.FromUnluacRs > 0 ? $", {res.FromUnluacRs} from unluac-rs" : "")) + "; " + proof;
                src = AnnotateStubs(src, stubText);
                var head = Encoding.Latin1.GetBytes($"-- Decompiled by Nautilus (unluac + Home local restore): {res.Summary}\n");
                res.Source = head.Concat(src).ToArray();
                res.Success = true;
                if (res.HadDebugInfo && canProve && res.Identical < res.Functions) return ViaStrippedCopy(data, o, res, tmpDir, Log);
                return res;
            }
            catch (OperationCanceledException) { res.Error = "cancelled"; return res; }
            catch (Exception ex)
            {
                if (DebugLog.On) DebugLog.Error("LUA", "restore " + luacPath, ex);
                res.Error = ex.Message;
                return res;
            }
            finally
            {
                try { Directory.Delete(tmpDir, true); } catch { }
            }
        }
    }
}
