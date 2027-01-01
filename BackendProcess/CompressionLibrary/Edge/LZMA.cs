using CustomLogger;
using System;
using System.Buffers.Binary;
using System.IO;

namespace CompressionLibrary.Edge
{
    /// <summary>Unpacks Edge LZMA "segs" files (HCDB). <see cref="LzmaSegs"/> makes them.</summary>
    public static class LZMA
    {
        /// <summary>The unpacked file, or null (and a line in the log) when it isn't one or is damaged.</summary>
        public static byte[] Decompress(byte[] file)
        {
            try
            {
                if (file.Length <= 4 || file[0] != 's' || file[1] != 'e' || file[2] != 'g' || file[3] != 's')
                {
                    LoggerAccessor.LogError("[Edge] - LZMA - Segs: File is not a valid segment based EdgeLzma compressed file!");
                    return null;
                }

                int segments = BinaryPrimitives.ReadInt16BigEndian(file.AsSpan(6)), size = BinaryPrimitives.ReadInt32BigEndian(file.AsSpan(8));
                var result = new MemoryStream();
                for (int i = 0; i < segments; i++)
                {
                    ReadOnlySpan<byte> entry = file.AsSpan(16 + i * 8, 8);
                    int packed = BinaryPrimitives.ReadUInt16BigEndian(entry), offset = BinaryPrimitives.ReadInt32BigEndian(entry.Slice(4));
                    // no packed size means 64 KB. An odd offset marks a packed segment, the others are stored as they are
                    ReadOnlySpan<byte> segment = file.AsSpan(offset & ~1, packed == 0 ? 65536 : packed);
                    bool lzma = (offset & 1) == 1;
                    result.Write(lzma ? Unpack(segment) : segment);
                }

                if (result.Length == size) return result.ToArray();
                LoggerAccessor.LogError("[Edge] - LZMA - Segs: File size is different than the one indicated in TOC!.");
            }
            catch (Exception ex)
            {
                LoggerAccessor.LogError($"[Edge] - LZMA - Segs: SegmentsDecompress thrown an assertion : {ex}");
            }
            return null;
        }

        /// <summary>One .lzma stream: 5 bytes of properties, 8 of unpacked size, then the data.</summary>
        private static byte[] Unpack(ReadOnlySpan<byte> stream)
        {
            long size = BinaryPrimitives.ReadInt64LittleEndian(stream.Slice(5));
            if (stream[0] >= 9 * 5 * 5 || size < 0 || size > int.MaxValue) throw new InvalidDataException("LZMA: bad header");
            return new Decoder(stream.Slice(13).ToArray(), stream[0], BinaryPrimitives.ReadUInt32LittleEndian(stream.Slice(1))).Run((int)size);
        }

        private sealed class Decoder
        {
            private const int LenChoices = 2 + 16 * 8 + 16 * 8 + 256;     // two choices, short and middle lengths for each position, long ones

            private readonly byte[] _in;
            private readonly int _lc, _lp, _pb;
            private readonly uint _dictionary;
            private int _at = 5;
            private uint _range = 0xFFFFFFFF, _code;

            private readonly ushort[] _literal, _isMatch = Fresh(12 * 16), _isRep = Fresh(12), _isRep0 = Fresh(12), _isRep1 = Fresh(12), _isRep2 = Fresh(12),
                _isRep0Long = Fresh(12 * 16), _slot = Fresh(4 * 64), _distance = Fresh(128), _align = Fresh(16), _len = Fresh(LenChoices), _repLen = Fresh(LenChoices);

            public Decoder(byte[] data, byte properties, uint dictionary)
            {
                _in = data;
                _lc = properties % 9;
                _lp = properties / 9 % 5;
                _pb = properties / 45;
                _dictionary = Math.Max(dictionary, 1);
                _literal = Fresh(0x300 << (_lc + _lp));
                for (int i = 1; i < 5; i++) _code = _code << 8 | Next(i);
            }

            private static ushort[] Fresh(int count)
            {
                ushort[] odds = new ushort[count];
                Array.Fill(odds, (ushort)1024);
                return odds;
            }

            private byte Next(int at) => at < _in.Length ? _in[at] : (byte)0xFF;

            private void Normalize()
            {
                if (_range >= 1 << 24) return;
                _range <<= 8;
                _code = _code << 8 | Next(_at++);
            }

            private int Bit(ushort[] odds, int i)
            {
                uint bound = (_range >> 11) * odds[i];
                int bit = _code < bound ? 0 : 1;
                if (bit == 0) { _range = bound; odds[i] += (ushort)((2048 - odds[i]) >> 5); }
                else { _range -= bound; _code -= bound; odds[i] -= (ushort)(odds[i] >> 5); }
                Normalize();
                return bit;
            }

            private int Tree(ushort[] odds, int start, int bits)
            {
                int m = 1;
                for (int i = 0; i < bits; i++) m = m << 1 | Bit(odds, start + m);
                return m - (1 << bits);
            }

            private int TreeReversed(ushort[] odds, int start, int bits)
            {
                int m = 1, value = 0;
                for (int i = 0; i < bits; i++)
                {
                    int bit = Bit(odds, start + m);
                    m = m << 1 | bit;
                    value |= bit << i;
                }
                return value;
            }

            private int Length(ushort[] odds, int position)
            {
                if (Bit(odds, 0) == 0) return Tree(odds, 2 + position * 8, 3);
                if (Bit(odds, 1) == 0) return 8 + Tree(odds, 2 + 128 + position * 8, 3);
                return 16 + Tree(odds, 2 + 256, 8);
            }

            private uint Distance(int length)
            {
                int slot = Tree(_slot, Math.Min(length, 3) * 64, 6);
                if (slot < 4) return (uint)slot;
                int bits = (slot >> 1) - 1;
                uint distance = (uint)(2 | slot & 1) << bits;
                if (slot < 14) return distance + (uint)TreeReversed(_distance, (int)distance - slot, bits);
                uint direct = 0;
                for (int i = 0; i < bits - 4; i++)
                {
                    _range >>= 1;
                    uint bit = _code >= _range ? 1u : 0;
                    if (bit == 1) _code -= _range;
                    direct = direct << 1 | bit;
                    Normalize();
                }
                return distance + (direct << 4) + (uint)TreeReversed(_align, 0, 4);
            }

            public byte[] Run(int size)
            {
                byte[] o = new byte[Math.Min(size, 65536)];
                int state = 0, n = 0;
                uint rep0 = 0, rep1 = 0, rep2 = 0, rep3 = 0;
                while (n < size)
                {
                    if (n == o.Length) Array.Resize(ref o, (int)Math.Min(size, o.Length * 2L));
                    int position = n & (1 << _pb) - 1;
                    if (Bit(_isMatch, state * 16 + position) == 0)
                    {
                        int table = 0x300 * (((n & (1 << _lp) - 1) << _lc) + ((n > 0 ? o[n - 1] : 0) >> 8 - _lc)), symbol = 1;
                        if (state >= 7)
                        {
                            for (int match = o[n - 1 - (int)rep0]; symbol < 256;)
                            {
                                int expected = match >> 7 & 1;
                                match <<= 1;
                                int bit = Bit(_literal, table + (1 + expected << 8) + symbol);
                                symbol = symbol << 1 | bit;
                                if (bit != expected) break;
                            }
                        }
                        while (symbol < 256) symbol = symbol << 1 | Bit(_literal, table + symbol);
                        o[n++] = (byte)symbol;
                        state = state < 4 ? 0 : state < 10 ? state - 3 : state - 6;
                        continue;
                    }

                    int length;
                    if (Bit(_isRep, state) == 0)
                    {
                        (rep3, rep2, rep1) = (rep2, rep1, rep0);
                        length = Length(_len, position);
                        rep0 = Distance(length);
                        if (rep0 == 0xFFFFFFFF) break;     // the end mark
                        state = state < 7 ? 7 : 10;
                    }
                    else
                    {
                        bool same = Bit(_isRep0, state) == 0;
                        if (!same)
                        {
                            uint distance;
                            if (Bit(_isRep1, state) == 0) distance = rep1;
                            else
                            {
                                if (Bit(_isRep2, state) == 0) distance = rep2;
                                else { distance = rep3; rep3 = rep2; }
                                rep2 = rep1;
                            }
                            (rep1, rep0) = (rep0, distance);
                        }
                        if (same && Bit(_isRep0Long, state * 16 + position) == 0)
                        {
                            length = -1;     // one byte
                            state = state < 7 ? 9 : 11;
                        }
                        else
                        {
                            length = Length(_repLen, position);
                            state = state < 7 ? 8 : 11;
                        }
                    }

                    length += 2;
                    if (rep0 >= n || rep0 >= _dictionary || length > size - n) throw new InvalidDataException("LZMA: damaged data");
                    for (; length > 0; length--)
                    {
                        if (n == o.Length) Array.Resize(ref o, (int)Math.Min(size, o.Length * 2L));
                        o[n] = o[n - 1 - (int)rep0];
                        n++;
                    }
                }
                return n == o.Length ? o : o.AsSpan(0, n).ToArray();
            }
        }
    }
}
