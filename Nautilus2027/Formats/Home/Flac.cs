#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Nautilus2027.Formats.Home
{
    /// <summary>
    /// FLAC (lossless audio), read and written natively for the Soundbank tool. Reading takes any FLAC file (any bit depth from
    /// 4 to 32, any channel count, mixed down to 16-bit mono like the WAV reader); writing makes a standard 16-bit mono FLAC.
    /// Loop points go in the Vorbis comments as LOOPSTART / LOOPLENGTH (the usual tags; LOOPEND is read too).
    /// </summary>
    public static class Flac
    {
        // ------------------------------------------------------------------ reading

        private sealed class BitReader
        {
            private readonly byte[] _d;
            private long _bit;
            public BitReader(byte[] d, int at) { _d = d; _bit = (long)at * 8; }
            public int BytePos => (int)(_bit >> 3);
            public bool AtEnd => (_bit >> 3) >= _d.Length;
            public void AlignToByte() => _bit = (_bit + 7) & ~7L;

            public uint Bits(int n)
            {
                if (n == 0) return 0;
                if ((_bit + n + 7) >> 3 > _d.Length) throw new InvalidDataException("the FLAC file ends in the middle of a frame");
                uint v = 0;
                for (int i = 0; i < n; i++)
                {
                    v = (v << 1) | (uint)((_d[_bit >> 3] >> (7 - (int)(_bit & 7))) & 1);
                    _bit++;
                }
                return v;
            }

            public int Signed(int n)
            {
                if (n == 0) return 0;
                uint v = Bits(n);
                return n == 32 ? (int)v : (int)(v << (32 - n)) >> (32 - n);
            }

            public int Unary()
            {
                int n = 0;
                while (true)
                {
                    if (_bit >> 3 >= _d.Length) throw new InvalidDataException("the FLAC file ends in the middle of a frame");
                    if (((_d[_bit >> 3] >> (7 - (int)(_bit & 7))) & 1) != 0) { _bit++; return n; }
                    _bit++;
                    n++;
                }
            }

            public long Utf8Number()
            {
                uint b = Bits(8);
                int extra = b < 0x80 ? 0 : b >= 0xFE ? 6 : b >= 0xFC ? 5 : b >= 0xF8 ? 4 : b >= 0xF0 ? 3 : b >= 0xE0 ? 2 : b >= 0xC0 ? 1 : -1;
                if (extra < 0) throw new InvalidDataException("bad frame number in a FLAC frame header");
                long v = extra == 0 ? b : b & (0x3F >> extra);
                for (int i = 0; i < extra; i++) v = (v << 6) | (Bits(8) & 0x3F);
                return v;
            }
        }

        /// <summary>True for data that starts like a FLAC file (an ID3 tag in front is allowed).</summary>
        public static bool Looks(byte[] d) => d != null && Start(d) >= 0;

        private static int Start(byte[] d)
        {
            int at = 0;
            if (d.Length >= 10 && d[0] == 'I' && d[1] == 'D' && d[2] == '3')
                at = 10 + ((d[6] & 0x7f) << 21 | (d[7] & 0x7f) << 14 | (d[8] & 0x7f) << 7 | (d[9] & 0x7f));
            return at + 4 <= d.Length && d[at] == 'f' && d[at + 1] == 'L' && d[at + 2] == 'a' && d[at + 3] == 'C' ? at : -1;
        }

        /// <summary>A FLAC file as 16-bit mono (channels mixed down), with its rate and loop points (-1 when it has none).</summary>
        public static short[] Read(byte[] d, out int rate, out int loopStart, out int loopEnd)
        {
            loopStart = loopEnd = -1;
            int at = Start(d);
            if (at < 0) throw new InvalidDataException("not a FLAC file");
            at += 4;
            int channels = 0, bps = 0;
            rate = 0;
            long total = 0;
            int loopLength = -1;
            bool last = false;
            while (!last)
            {
                if (at + 4 > d.Length) throw new InvalidDataException("the FLAC file ends in its header");
                last = (d[at] & 0x80) != 0;
                int type = d[at] & 0x7f, len = d[at + 1] << 16 | d[at + 2] << 8 | d[at + 3];
                int body = at + 4;
                if (body + len > d.Length) throw new InvalidDataException("the FLAC file ends in its header");
                if (type == 0 && len >= 18)
                {
                    rate = d[body + 10] << 12 | d[body + 11] << 4 | d[body + 12] >> 4;
                    channels = ((d[body + 12] >> 1) & 7) + 1;
                    bps = ((d[body + 12] & 1) << 4 | d[body + 13] >> 4) + 1;
                    total = (long)(d[body + 13] & 0xF) << 32 | (long)d[body + 14] << 24 | (long)d[body + 15] << 16 | (long)d[body + 16] << 8 | d[body + 17];
                }
                else if (type == 4)
                    ReadComments(d, body, len, ref loopStart, ref loopEnd, ref loopLength);
                at = body + len;
            }
            if (rate <= 0 || channels <= 0) throw new InvalidDataException("the FLAC file has no stream information");
            if (loopStart >= 0 && loopEnd < 0 && loopLength > 0) loopEnd = loopStart + loopLength;

            var outp = new List<short>(total > 0 && total < int.MaxValue ? (int)total : 1 << 16);
            var r = new BitReader(d, at);
            var ch = new int[8][];
            while (true)
            {
                // find the next frame sync (14 bits of 1s then 0): normally right here
                int p = r.BytePos;
                while (p + 1 < d.Length && !(d[p] == 0xFF && (d[p + 1] & 0xFE) == 0xF8)) p++;
                if (p + 1 >= d.Length) break;
                r = new BitReader(d, p);
                r.Bits(15); r.Bits(1);
                int bsCode = (int)r.Bits(4), srCode = (int)r.Bits(4), chAssign = (int)r.Bits(4), ssCode = (int)r.Bits(3);
                r.Bits(1);
                r.Utf8Number();
                int block = bsCode switch
                {
                    1 => 192,
                    >= 2 and <= 5 => 576 << (bsCode - 2),
                    6 => (int)r.Bits(8) + 1,
                    7 => (int)r.Bits(16) + 1,
                    >= 8 => 256 << (bsCode - 8),
                    _ => throw new InvalidDataException("reserved FLAC block size"),
                };
                if (srCode == 12) r.Bits(8); else if (srCode == 13 || srCode == 14) r.Bits(16);
                r.Bits(8);   // header CRC-8
                int frameBps = ssCode switch { 1 => 8, 2 => 12, 4 => 16, 5 => 20, 6 => 24, 7 => 32, _ => bps };
                int nch = chAssign < 8 ? chAssign + 1 : 2;
                for (int c = 0; c < nch; c++)
                {
                    // the side channel of a stereo pair has one bit more
                    int sbps = frameBps + ((chAssign == 8 && c == 1) || (chAssign == 9 && c == 0) || (chAssign == 10 && c == 1) ? 1 : 0);
                    if (ch[c] == null || ch[c].Length < block) ch[c] = new int[Math.Max(block, 4096)];
                    Subframe(r, ch[c], block, sbps);
                }
                if (chAssign == 8) for (int i = 0; i < block; i++) ch[1][i] = ch[0][i] - ch[1][i];          // left / side
                else if (chAssign == 9) for (int i = 0; i < block; i++) ch[0][i] = ch[0][i] + ch[1][i];     // side / right
                else if (chAssign == 10)                                                                   // mid / side
                    for (int i = 0; i < block; i++)
                    {
                        long mid = ((long)ch[0][i] << 1) | (ch[1][i] & 1), side = ch[1][i];
                        ch[0][i] = (int)((mid + side) >> 1);
                        ch[1][i] = (int)((mid - side) >> 1);
                    }
                r.AlignToByte();
                r.Bits(16);  // frame CRC-16
                double scale = 32768.0 / (1L << (frameBps - 1));
                for (int i = 0; i < block; i++)
                {
                    double sum = 0;
                    for (int c = 0; c < nch; c++) sum += ch[c][i];
                    outp.Add((short)Math.Clamp(Math.Round(sum / nch * scale), short.MinValue, short.MaxValue));
                }
                if (r.AtEnd) break;
            }
            if (total > 0 && outp.Count > total) outp.RemoveRange((int)total, outp.Count - (int)total);
            return outp.ToArray();
        }

        private static void Subframe(BitReader r, int[] s, int n, int bps)
        {
            r.Bits(1);
            int type = (int)r.Bits(6);
            int wasted = 0;
            if (r.Bits(1) == 1) wasted = r.Unary() + 1;
            bps -= wasted;
            if (type == 0) { int v = r.Signed(bps); for (int i = 0; i < n; i++) s[i] = v; }
            else if (type == 1) for (int i = 0; i < n; i++) s[i] = r.Signed(bps);
            else if (type >= 8 && type <= 12)
            {
                int order = type - 8;
                for (int i = 0; i < order; i++) s[i] = r.Signed(bps);
                Residual(r, s, n, order);
                for (int i = order; i < n; i++)
                    s[i] += order switch
                    {
                        1 => s[i - 1],
                        2 => 2 * s[i - 1] - s[i - 2],
                        3 => 3 * s[i - 1] - 3 * s[i - 2] + s[i - 3],
                        4 => 4 * s[i - 1] - 6 * s[i - 2] + 4 * s[i - 3] - s[i - 4],
                        _ => 0,
                    };
            }
            else if (type >= 32)
            {
                int order = type - 31;
                for (int i = 0; i < order; i++) s[i] = r.Signed(bps);
                int precision = (int)r.Bits(4) + 1;
                if (precision == 16) throw new InvalidDataException("bad LPC precision in a FLAC frame");
                int shift = r.Signed(5);
                var coef = new int[order];
                for (int i = 0; i < order; i++) coef[i] = r.Signed(precision);
                Residual(r, s, n, order);
                for (int i = order; i < n; i++)
                {
                    long sum = 0;
                    for (int j = 0; j < order; j++) sum += (long)coef[j] * s[i - 1 - j];
                    s[i] += (int)(sum >> shift);
                }
            }
            else throw new InvalidDataException($"reserved FLAC subframe type {type}");
            if (wasted > 0) for (int i = 0; i < n; i++) s[i] <<= wasted;
        }

        private static void Residual(BitReader r, int[] s, int n, int order)
        {
            int method = (int)r.Bits(2);
            if (method > 1) throw new InvalidDataException("reserved FLAC residual coding");
            int paramBits = method == 0 ? 4 : 5, escape = method == 0 ? 15 : 31;
            int partOrder = (int)r.Bits(4), parts = 1 << partOrder, i = order;
            for (int p = 0; p < parts; p++)
            {
                int count = partOrder == 0 ? n - order : p == 0 ? (n >> partOrder) - order : n >> partOrder;
                int k = (int)r.Bits(paramBits);
                if (k == escape)
                {
                    int raw = (int)r.Bits(5);
                    for (int j = 0; j < count; j++) s[i++] = r.Signed(raw);
                }
                else
                    for (int j = 0; j < count; j++)
                    {
                        uint q = (uint)r.Unary();
                        uint v = (q << k) | r.Bits(k);
                        s[i++] = (int)(v >> 1) ^ -(int)(v & 1);
                    }
            }
        }

        private static void ReadComments(byte[] d, int at, int len, ref int loopStart, ref int loopEnd, ref int loopLength)
        {
            try
            {
                int end = at + len, p = at;
                int vendor = BitConverter.ToInt32(d, p); p += 4 + vendor;
                int count = BitConverter.ToInt32(d, p); p += 4;
                for (int i = 0; i < count && p + 4 <= end; i++)
                {
                    int l = BitConverter.ToInt32(d, p); p += 4;
                    if (l < 0 || p + l > end) break;
                    string c = Encoding.UTF8.GetString(d, p, l); p += l;
                    int eq = c.IndexOf('=');
                    if (eq <= 0) continue;
                    string key = c.Substring(0, eq).ToUpperInvariant();
                    if (!int.TryParse(c.Substring(eq + 1).Trim(), out int v) || v < 0) continue;
                    if (key == "LOOPSTART") loopStart = v;
                    else if (key == "LOOPEND") loopEnd = v;
                    else if (key == "LOOPLENGTH") loopLength = v;
                }
            }
            catch (Exception) { }   // tags are optional
        }

        // ------------------------------------------------------------------ writing

        private sealed class BitWriter
        {
            private readonly MemoryStream _ms = new MemoryStream();
            private ulong _acc;
            private int _n;
            public void Bits(ulong v, int n)
            {
                for (int i = n - 1; i >= 0; i--)
                {
                    _acc = (_acc << 1) | ((v >> i) & 1);
                    if (++_n == 8) { _ms.WriteByte((byte)_acc); _acc = 0; _n = 0; }
                }
            }
            public void Signed(int v, int n) => Bits((ulong)(uint)v & (n == 32 ? 0xFFFFFFFFUL : (1UL << n) - 1), n);
            public void Unary(uint q) { for (uint i = 0; i < q; i++) Bits(0, 1); Bits(1, 1); }
            public void Align() { if (_n > 0) Bits(0, 8 - _n); }
            public byte[] ToArray() { Align(); return _ms.ToArray(); }
            public long Length => _ms.Length;
        }

        private static byte Crc8(byte[] d, int at, int len)
        {
            int c = 0;
            for (int i = at; i < at + len; i++)
            {
                c ^= d[i];
                for (int b = 0; b < 8; b++) c = (c & 0x80) != 0 ? ((c << 1) ^ 0x07) & 0xff : (c << 1) & 0xff;
            }
            return (byte)c;
        }

        private static ushort Crc16(byte[] d, int at, int len)
        {
            int c = 0;
            for (int i = at; i < at + len; i++)
            {
                c ^= d[i] << 8;
                for (int b = 0; b < 8; b++) c = (c & 0x8000) != 0 ? ((c << 1) ^ 0x8005) & 0xffff : (c << 1) & 0xffff;
            }
            return (ushort)c;
        }

        private const int BlockSize = 4096;

        /// <summary>16-bit mono samples as a FLAC file, with loop points in its Vorbis comments when given (loopStart &gt;= 0).</summary>
        public static byte[] Write(short[] pcm, int rate, int loopStart = -1, int loopEnd = -1)
        {
            if (rate <= 0 || rate > 655350) throw new ArgumentOutOfRangeException(nameof(rate));
            var ms = new MemoryStream();
            ms.Write(Encoding.ASCII.GetBytes("fLaC"));

            // STREAMINFO
            var si = new byte[34];
            int minBlock = pcm.Length >= BlockSize ? BlockSize : Math.Max(16, pcm.Length);
            si[0] = (byte)(minBlock >> 8); si[1] = (byte)minBlock;
            si[2] = BlockSize >> 8; si[3] = BlockSize & 0xff;
            si[10] = (byte)(rate >> 12); si[11] = (byte)(rate >> 4);
            si[12] = (byte)((rate & 0xF) << 4 | 0 << 1 | ((16 - 1) >> 4));   // 1 channel, 16 bits
            long total = pcm.Length;
            si[13] = (byte)(((16 - 1) & 0xF) << 4 | (int)(total >> 32) & 0xF);
            si[14] = (byte)(total >> 24); si[15] = (byte)(total >> 16); si[16] = (byte)(total >> 8); si[17] = (byte)total;
            var raw = new byte[pcm.Length * 2];
            Buffer.BlockCopy(pcm, 0, raw, 0, raw.Length);
            if (!BitConverter.IsLittleEndian) for (int i = 0; i < raw.Length; i += 2) (raw[i], raw[i + 1]) = (raw[i + 1], raw[i]);
            Buffer.BlockCopy(MD5.HashData(raw), 0, si, 18, 16);

            // VORBIS_COMMENT
            var vc = new MemoryStream();
            void Str(string s) { var b = Encoding.UTF8.GetBytes(s); vc.Write(BitConverter.GetBytes(b.Length)); vc.Write(b); }
            var comments = new List<string>();
            if (loopStart >= 0)
            {
                int le = loopEnd < 0 || loopEnd > pcm.Length ? pcm.Length : loopEnd;
                comments.Add("LOOPSTART=" + loopStart);
                comments.Add("LOOPLENGTH=" + Math.Max(0, le - loopStart));
            }
            Str("Nautilus Toolset");
            vc.Write(BitConverter.GetBytes(comments.Count));
            foreach (var c in comments) Str(c);
            var vcb = vc.ToArray();

            ms.WriteByte(0x00); ms.WriteByte(0); ms.WriteByte(0); ms.WriteByte(34);
            ms.Write(si);
            ms.WriteByte(0x84); ms.WriteByte((byte)(vcb.Length >> 16)); ms.WriteByte((byte)(vcb.Length >> 8)); ms.WriteByte((byte)vcb.Length);
            ms.Write(vcb);

            long frameNo = 0;
            for (int start = 0; start < pcm.Length; start += BlockSize, frameNo++)
            {
                int n = Math.Min(BlockSize, pcm.Length - start);
                var f = Frame(pcm, start, n, frameNo);
                ms.Write(f);
            }
            return ms.ToArray();
        }

        private static byte[] Frame(short[] pcm, int start, int n, long frameNo)
        {
            var w = new BitWriter();
            w.Bits(0x3FFE, 14); w.Bits(0, 1); w.Bits(0, 1);                       // sync, reserved, fixed block size
            int bsCode = n == BlockSize ? 12 : n <= 256 ? 6 : 7;
            w.Bits((ulong)bsCode, 4);
            w.Bits(0, 4);                                                          // rate: from STREAMINFO
            w.Bits(0, 4);                                                          // mono
            w.Bits(4, 3);                                                          // 16 bits
            w.Bits(0, 1);
            // frame number, UTF-8 coded
            if (frameNo < 0x80) w.Bits((ulong)frameNo, 8);
            else
            {
                int bytes = frameNo < 0x800 ? 2 : frameNo < 0x10000 ? 3 : frameNo < 0x200000 ? 4 : frameNo < 0x4000000 ? 5 : 6;
                w.Bits((ulong)((0xFF00 >> bytes) & 0xFF) | ((ulong)frameNo >> (6 * (bytes - 1))), 8);
                for (int i = bytes - 2; i >= 0; i--) w.Bits(0x80 | ((ulong)frameNo >> (6 * i) & 0x3F), 8);
            }
            if (bsCode == 6) w.Bits((ulong)(n - 1), 8); else if (bsCode == 7) w.Bits((ulong)(n - 1), 16);
            var head = w.ToArray();
            var fw = new BitWriter();
            foreach (var b in head) fw.Bits(b, 8);
            fw.Bits(Crc8(head, 0, head.Length), 8);

            // subframe: the best fixed predictor (order 0 to 4) with Rice-coded residuals, or verbatim if that's smaller
            var x = new int[n];
            for (int i = 0; i < n; i++) x[i] = pcm[start + i];
            int bestOrder = 0;
            long bestCost = long.MaxValue;
            int[] bestRes = null;
            for (int order = 0; order <= Math.Min(4, n - 1); order++)
            {
                var res = new int[n - order];
                long cost = 0;
                for (int i = order; i < n; i++)
                {
                    int p = order switch
                    {
                        1 => x[i - 1],
                        2 => 2 * x[i - 1] - x[i - 2],
                        3 => 3 * x[i - 1] - 3 * x[i - 2] + x[i - 3],
                        4 => 4 * x[i - 1] - 6 * x[i - 2] + 4 * x[i - 3] - x[i - 4],
                        _ => 0,
                    };
                    res[i - order] = x[i] - p;
                    cost += Math.Abs((long)res[i - order]);
                }
                if (cost < bestCost) { bestCost = cost; bestOrder = order; bestRes = res; }
            }
            var sub = new BitWriter();
            sub.Bits(0, 1); sub.Bits((ulong)(8 + bestOrder), 6); sub.Bits(0, 1);
            for (int i = 0; i < bestOrder; i++) sub.Signed(x[i], 16);
            WriteResidual(sub, bestRes, n, bestOrder);
            var subBytes = sub.ToArray();
            if (subBytes.Length > 2 + n * 2)
            {
                sub = new BitWriter();
                sub.Bits(0, 1); sub.Bits(1, 6); sub.Bits(0, 1);
                for (int i = 0; i < n; i++) sub.Signed(x[i], 16);
                subBytes = sub.ToArray();
            }
            foreach (var b in subBytes) fw.Bits(b, 8);   // subframe ends on a byte boundary (padding is the frame's own)
            var body = fw.ToArray();
            var outp = new byte[body.Length + 2];
            Buffer.BlockCopy(body, 0, outp, 0, body.Length);
            ushort crc = Crc16(body, 0, body.Length);
            outp[body.Length] = (byte)(crc >> 8); outp[body.Length + 1] = (byte)crc;
            return outp;
        }

        private static void WriteResidual(BitWriter w, int[] res, int n, int order)
        {
            // choose the partition order (0 to 8, where the block divides evenly) and a Rice parameter per partition
            int bestPo = 0;
            long bestBits = long.MaxValue;
            for (int po = 0; po <= 8; po++)
            {
                if ((n & ((1 << po) - 1)) != 0 || (n >> po) <= order) break;
                long bits = 0;
                foreach (var (from, count) in Partitions(n, order, po)) bits += 4 + RiceCost(res, from, count, BestParam(res, from, count));
                if (bits < bestBits) { bestBits = bits; bestPo = po; }
            }
            w.Bits(0, 2);
            w.Bits((ulong)bestPo, 4);
            foreach (var (from, count) in Partitions(n, order, bestPo))
            {
                int k = BestParam(res, from, count);
                w.Bits((ulong)k, 4);
                for (int i = from; i < from + count; i++)
                {
                    uint u = (uint)((res[i] << 1) ^ (res[i] >> 31));
                    w.Unary(u >> k);
                    if (k > 0) w.Bits(u & ((1u << k) - 1), k);
                }
            }
        }

        private static IEnumerable<(int From, int Count)> Partitions(int n, int order, int po)
        {
            int size = n >> po, at = 0;
            for (int p = 0; p < 1 << po; p++)
            {
                int count = p == 0 ? size - order : size;
                yield return (at, count);
                at += count;
            }
        }

        private static int BestParam(int[] res, int from, int count)
        {
            if (count <= 0) return 0;
            long sum = 0;
            for (int i = from; i < from + count; i++) sum += (uint)((res[i] << 1) ^ (res[i] >> 31));
            int k = 0;
            while (k < 14 && ((long)count << (k + 1)) < sum) k++;
            return k;
        }

        private static long RiceCost(int[] res, int from, int count, int k)
        {
            long bits = 0;
            for (int i = from; i < from + count; i++) bits += ((uint)((res[i] << 1) ^ (res[i] >> 31)) >> k) + 1 + k;
            return bits;
        }
    }
}
