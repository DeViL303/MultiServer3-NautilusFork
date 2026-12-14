using System;
using System.IO;

namespace CompressionLibrary.Edge
{
    /// <summary>
    /// Native replacement for Sony's lzma_segs.exe ("lzma-segcomp-sample"), which packs a file into the Edge
    /// "segs" container used by PlayStation Home (for example the .sql.segs database that becomes the HCDB).
    /// The output is byte-for-byte what the exe writes:
    /// <list type="bullet">
    /// <item>A 16-byte big-endian header: "segs", 0x0105, number of segments, original size, total file size.</item>
    /// <item>One 8-byte entry per segment: compressed size, original size (both 16-bit, 0 meaning 65536) and the
    /// segment's file offset, with bit 0 set when the segment is LZMA compressed. The table is padded to 16 bytes.</item>
    /// <item>Each segment (65536 bytes of input by default) is either an LZMA-alone stream (5 property bytes, 8-byte
    /// little-endian size, then the range-coded data) or, if that would not be smaller, the raw bytes. Every
    /// segment starts on a 16-byte boundary.</item>
    /// </list>
    /// The exe was built with the LZMA SDK 4.57 C++ encoder, but without the object that fills the CRC table the
    /// match finder hashes with, so it hashes with an all-zero table. That changes which matches it finds and so
    /// the compressed bytes; <see cref="EdgeLzmaEncoder"/> reproduces it, including that quirk.
    /// </summary>
    public static class LzmaSegs
    {
        public const int DefaultLevel = 9;
        public const int DefaultSegmentSize = 0x10000;

        // The exe's level table: algorithm (0 = fast), dictionary size, fast bytes, lc, lp, pb.
        private static readonly uint[,] LevelTable =
        {
            { 0, 0x1000, 0x20, 0, 0, 0 },
            { 1, 0x1000, 0x20, 0, 0, 0 },
            { 1, 0x2000, 0x20, 0, 0, 1 },
            { 1, 0x2000, 0x40, 1, 0, 1 },
            { 1, 0x4000, 0x40, 1, 0, 1 },
            { 1, 0x4000, 0x40, 1, 0, 2 },
            { 1, 0x8000, 0x40, 1, 0, 2 },
            { 1, 0x10000, 0x40, 3, 0, 1 },
            { 1, 0x10000, 0x40, 3, 0, 2 },
        };

        /// <summary>Compresses <paramref name="input"/> into a segs container, or returns false with the exe's error text.</summary>
        /// <param name="level">0 to 9, as the exe's -level switch (default 9).</param>
        /// <param name="segmentSize">Bytes of input per segment, as the exe's -seg-size= switch (default and maximum 65536).</param>
        public static bool TryCompress(byte[] input, out byte[] output, out string error, int level = DefaultLevel, int segmentSize = DefaultSegmentSize)
        {
            output = null;
            error = null;
            if (input == null)
                throw new ArgumentNullException(nameof(input));
            if (level < 0 || level > 9)
            {
                error = "ERROR: level must be 0 through 9";
                return false;
            }
            if (segmentSize > 0x10000)
            {
                error = "ERROR: segment size is greater than 64K";
                return false;
            }
            if (segmentSize <= 0)
            {
                error = "ERROR: segment size must be at least 1";
                return false;
            }
            if (input.Length == 0)
            {
                error = "ERROR: Bad file size";
                return false;
            }

            uint total = (uint)input.Length;
            uint segSize = (uint)segmentSize;
            uint numSegs = (uint)(((ulong)total + segSize - 1) / segSize);
            uint tocSize = (numSegs * 8 + 0x1f) & 0xfffffff0;
            byte[] header = new byte[tocSize];
            header[0] = (byte)'s'; header[1] = (byte)'e'; header[2] = (byte)'g'; header[3] = (byte)'s';
            header[4] = 0x01; header[5] = 0x05;
            PutBE16(header, 6, numSegs);
            PutBE32(header, 8, total);

            // The data buffer is input size * 1.05 (32-bit arithmetic, as the exe), rounded up to 16 bytes.
            uint dataSize = (uint)((ulong)unchecked(total * 21u) * 0xcccccccdUL >> 36);
            dataSize = (dataSize + 0xf) & 0xfffffff0;
            byte[] data = new byte[dataSize];

            // Segments are independent (a fresh encoder each), so they can be encoded in parallel; laying them
            // out is sequential because each one's room in the buffer depends on the ones before it.
            byte[][] streams = new byte[numSegs][];
            System.Threading.Tasks.Parallel.For(0, (int)numSegs, k =>
            {
                int st = (int)(k * segSize);
                int ln = (int)Math.Min(segSize, total - (uint)st);
                streams[k] = EncodeSegment(input, st, ln, level);
            });

            uint offset = tocSize;
            int src = 0;
            for (uint i = 0; i < numSegs; i++)
            {
                uint len = Math.Min(segSize, total - (uint)src);
                uint at = offset - tocSize;
                uint room = dataSize - at;
                byte[] seg = streams[i];
                if ((uint)seg.Length > room)
                {
                    // The exe's RAM output stream refuses the write (E_FAIL).
                    error = $"ERROR: Failed lzma compression, segment={i}, ret=1";
                    return false;
                }
                Buffer.BlockCopy(seg, 0, data, (int)at, seg.Length);
                uint written = (uint)seg.Length;
                int entry = 0x10 + (int)i * 8;
                if (written >= len)
                {
                    // Not smaller: store the raw bytes over what the encoder wrote (any encoder bytes past them
                    // stay in the padding, as in the exe's output).
                    Buffer.BlockCopy(input, src, data, (int)at, (int)len);
                    PutBE16(header, entry, len);
                    PutBE16(header, entry + 2, len);
                    PutBE32(header, entry + 4, offset);
                    offset += len;
                }
                else
                {
                    PutBE16(header, entry, written);
                    PutBE16(header, entry + 2, len);
                    PutBE32(header, entry + 4, offset | 1);
                    offset += written;
                }
                src += (int)len;
                offset = (offset + 0xf) & 0xfffffff0;
            }
            PutBE32(header, 0xc, offset);

            output = new byte[offset];
            Buffer.BlockCopy(header, 0, output, 0, (int)tocSize);
            Buffer.BlockCopy(data, 0, output, (int)tocSize, (int)(offset - tocSize));
            return true;
        }

        /// <summary>Compresses <paramref name="input"/> into a segs container; throws <see cref="InvalidDataException"/> on failure.</summary>
        public static byte[] Compress(byte[] input, int level = DefaultLevel, int segmentSize = DefaultSegmentSize)
        {
            if (!TryCompress(input, out byte[] output, out string error, level, segmentSize))
                throw new InvalidDataException(error);
            return output;
        }

        /// <summary>
        /// Does what "lzma_segs.exe input [-o output]" did: writes <paramref name="outputPath"/>
        /// (default: the input path + ".segs"). Returns false with the error text instead of throwing.
        /// </summary>
        public static bool TryCompressFile(string inputPath, string outputPath, out string error, int level = DefaultLevel, int segmentSize = DefaultSegmentSize)
        {
            error = null;
            if (string.IsNullOrEmpty(outputPath))
                outputPath = inputPath + ".segs";
            byte[] input;
            try
            {
                input = File.ReadAllBytes(inputPath);
            }
            catch (Exception ex)
            {
                error = $"ERROR: Failed to open \"{inputPath}\" for reading ({ex.Message})";
                return false;
            }
            if (!TryCompress(input, out byte[] output, out error, level, segmentSize))
                return false;
            try
            {
                File.WriteAllBytes(outputPath, output);
            }
            catch (Exception ex)
            {
                error = $"ERROR: Failed to open \"{outputPath}\" for writing ({ex.Message})";
                return false;
            }
            return true;
        }

        // One segment, as the exe's RAM-to-RAM helper writes it: 5 property bytes, the 8-byte size, the LZMA stream.
        private static byte[] EncodeSegment(byte[] input, int start, int length, int level)
        {
            EdgeLzmaEncoder enc = new EdgeLzmaEncoder();
            if (level == 0)
            {
                // Row 0 of the exe's table is its list of property ids, so level 0 sets the algorithm to "normal",
                // the dictionary to 1 KB and then fails on the fast-bytes value, keeping the other defaults.
                enc.SetProperties(false, 0x400, 32, 3, 0, 2);
            }
            else
            {
                int r = level - 1;
                enc.SetProperties(LevelTable[r, 0] == 0, LevelTable[r, 1], LevelTable[r, 2],
                    (int)LevelTable[r, 3], (int)LevelTable[r, 4], (int)LevelTable[r, 5]);
            }
            byte[] stream = enc.Encode(input, start, length, out byte[] props);
            byte[] seg = new byte[13 + stream.Length];
            Buffer.BlockCopy(props, 0, seg, 0, 5);
            ulong size = (ulong)length;
            for (int i = 0; i < 8; i++)
                seg[5 + i] = (byte)(size >> (8 * i));
            Buffer.BlockCopy(stream, 0, seg, 13, stream.Length);
            return seg;
        }

        private static void PutBE16(byte[] b, int at, uint v)
        {
            b[at] = (byte)(v >> 8);
            b[at + 1] = (byte)v;
        }

        private static void PutBE32(byte[] b, int at, uint v)
        {
            b[at] = (byte)(v >> 24);
            b[at + 1] = (byte)(v >> 16);
            b[at + 2] = (byte)(v >> 8);
            b[at + 3] = (byte)v;
        }
    }

    /// <summary>
    /// A port of the LZMA SDK 4.57 C++ encoder (NCompress::NLZMA::CEncoder) with its C binary-tree match finder
    /// (BT4), for whole buffers held in memory, hashing with an all-zero CRC table as lzma_segs.exe does.
    /// </summary>
    internal sealed class EdgeLzmaEncoder
    {
        private const int kNumRepDistances = 4;
        private const int kNumStates = 12;
        private const int kNumPosSlotBits = 6;
        private const int kNumLenToPosStates = 4;
        private const int kNumAlignBits = 4;
        private const uint kAlignTableSize = 1 << kNumAlignBits;
        private const uint kAlignMask = kAlignTableSize - 1;
        private const uint kStartPosModelIndex = 4;
        private const uint kEndPosModelIndex = 14;
        private const uint kNumFullDistances = 1 << (int)(kEndPosModelIndex / 2);
        private const int kNumLowBits = 3, kNumMidBits = 3, kNumHighBits = 8;
        private const uint kNumLowSymbols = 1 << kNumLowBits, kNumMidSymbols = 1 << kNumMidBits;
        private const uint kNumSymbolsTotal = kNumLowSymbols + kNumMidSymbols + (1 << kNumHighBits);
        private const uint kNumPosStatesMax = 16;
        private const uint kMatchMinLen = 2;
        private const uint kMatchMaxLen = kMatchMinLen + kNumSymbolsTotal - 1; // 273
        private const int kNumMoveBits = 5;
        private const int kNumBitModelTotalBits = 11;
        private const uint kBitModelTotal = 1 << kNumBitModelTotalBits;
        private const int kNumMoveReducingBits = 2;
        private const int kNumBitPriceShiftBits = 6;
        private const uint kTopValue = 1 << 24;
        private const uint kIfinityPrice = 0xFFFFFFF;
        private const uint kNumOpts = 1 << 12;
        private const int kNumLogBits = 13;
        private const int kDistTableSizeMax = 64;

        private static readonly byte[] kLiteralNextStates = { 0, 0, 0, 0, 1, 2, 3, 4, 5, 6, 4, 5 };
        private static readonly byte[] kMatchNextStates = { 7, 7, 7, 7, 7, 7, 7, 10, 10, 10, 10, 10 };
        private static readonly byte[] kRepNextStates = { 8, 8, 8, 8, 8, 8, 8, 11, 11, 11, 11, 11 };
        private static readonly byte[] kShortRepNextStates = { 9, 9, 9, 9, 9, 9, 9, 11, 11, 11, 11, 11 };

        private static readonly uint[] ProbPrices = MakeProbPrices();
        private static readonly byte[] FastPos = MakeFastPos();

        private static uint[] MakeProbPrices()
        {
            uint[] p = new uint[kBitModelTotal >> kNumMoveReducingBits];
            const int kNumBits = kNumBitModelTotalBits - kNumMoveReducingBits;
            for (int i = kNumBits - 1; i >= 0; i--)
            {
                uint start = 1u << (kNumBits - i - 1);
                uint end = 1u << (kNumBits - i);
                for (uint j = start; j < end; j++)
                    p[j] = ((uint)i << kNumBitPriceShiftBits) + (((end - j) << kNumBitPriceShiftBits) >> (kNumBits - i - 1));
            }
            return p;
        }

        private static byte[] MakeFastPos()
        {
            byte[] f = new byte[1 << kNumLogBits];
            const byte kFastSlots = kNumLogBits * 2;
            int c = 2;
            f[0] = 0;
            f[1] = 1;
            for (byte slotFast = 2; slotFast < kFastSlots; slotFast++)
            {
                uint k = 1u << ((slotFast >> 1) - 1);
                for (uint j = 0; j < k; j++, c++)
                    f[c] = slotFast;
            }
            return f;
        }

        private static uint GetPosSlot(uint pos)
        {
            if (pos < (1 << kNumLogBits))
                return FastPos[pos];
            if (pos < (1 << (kNumLogBits * 2 - 1)))
                return FastPos[pos >> (kNumLogBits - 1)] + (uint)((kNumLogBits - 1) * 2);
            return FastPos[pos >> ((kNumLogBits - 1) * 2)] + (uint)((kNumLogBits - 1) * 4);
        }

        private static uint GetPosSlot2(uint pos)
        {
            int s = 6 + ((kNumLogBits - 1) & (int)((uint)((int)(((1u << (kNumLogBits + 6)) - 1) - pos) >> 31)));
            return FastPos[pos >> s] + (uint)(s * 2);
        }

        private static uint GetLenToPosState(uint len)
        {
            len -= 2;
            return len < kNumLenToPosStates ? len : kNumLenToPosStates - 1;
        }

        // ------------------------------------------------------------------ bit models and prices
        private static uint Price(ushort prob, uint symbol)
            => ProbPrices[(((prob - symbol) ^ unchecked((uint)(-(int)symbol))) & (kBitModelTotal - 1)) >> kNumMoveReducingBits];
        private static uint Price0(ushort prob) => ProbPrices[prob >> kNumMoveReducingBits];
        private static uint Price1(ushort prob) => ProbPrices[(kBitModelTotal - prob) >> kNumMoveReducingBits];

        private static void InitProbs(ushort[] a)
        {
            for (int i = 0; i < a.Length; i++)
                a[i] = (ushort)(kBitModelTotal / 2);
        }

        // ------------------------------------------------------------------ range encoder
        private ulong _low;
        private uint _range;
        private uint _cacheSize;
        private byte _cache;
        private byte[] _out;
        private int _outPos;

        private void RcInit()
        {
            _low = 0;
            _range = 0xFFFFFFFF;
            _cacheSize = 1;
            _cache = 0;
            _out = new byte[4096];
            _outPos = 0;
        }

        private void WriteByte(byte b)
        {
            if (_outPos == _out.Length)
                Array.Resize(ref _out, _out.Length * 2);
            _out[_outPos++] = b;
        }

        private void ShiftLow()
        {
            if ((uint)_low < 0xFF000000u || (int)(_low >> 32) != 0)
            {
                byte temp = _cache;
                do
                {
                    WriteByte((byte)(temp + (byte)(_low >> 32)));
                    temp = 0xFF;
                }
                while (--_cacheSize != 0);
                _cache = (byte)((uint)_low >> 24);
            }
            _cacheSize++;
            _low = (uint)((uint)_low << 8);
        }

        private void EncodeBit(ushort[] probs, int i, uint symbol)
        {
            uint prob = probs[i];
            uint newBound = (_range >> kNumBitModelTotalBits) * prob;
            if (symbol == 0)
            {
                _range = newBound;
                probs[i] = (ushort)(prob + ((kBitModelTotal - prob) >> kNumMoveBits));
            }
            else
            {
                _low += newBound;
                _range -= newBound;
                probs[i] = (ushort)(prob - (prob >> kNumMoveBits));
            }
            if (_range < kTopValue)
            {
                _range <<= 8;
                ShiftLow();
            }
        }

        private void EncodeDirectBits(uint value, int numTotalBits)
        {
            for (int i = numTotalBits - 1; i >= 0; i--)
            {
                _range >>= 1;
                if (((value >> i) & 1) == 1)
                    _low += _range;
                if (_range < kTopValue)
                {
                    _range <<= 8;
                    ShiftLow();
                }
            }
        }

        private void FlushData()
        {
            for (int i = 0; i < 5; i++)
                ShiftLow();
        }

        // Bit trees: models [base + 1 .. base + (1 << numBits) - 1].
        private void BitTreeEncode(ushort[] m, int b, int numBits, uint symbol)
        {
            uint modelIndex = 1;
            for (int bitIndex = numBits; bitIndex != 0;)
            {
                bitIndex--;
                uint bit = (symbol >> bitIndex) & 1;
                EncodeBit(m, b + (int)modelIndex, bit);
                modelIndex = (modelIndex << 1) | bit;
            }
        }

        private void BitTreeReverseEncode(ushort[] m, int b, int numBits, uint symbol)
        {
            uint modelIndex = 1;
            for (int i = 0; i < numBits; i++)
            {
                uint bit = symbol & 1;
                EncodeBit(m, b + (int)modelIndex, bit);
                modelIndex = (modelIndex << 1) | bit;
                symbol >>= 1;
            }
        }

        private static uint BitTreeGetPrice(ushort[] m, int b, int numBits, uint symbol)
        {
            symbol |= 1u << numBits;
            uint price = 0;
            while (symbol != 1)
            {
                price += Price(m[b + (int)(symbol >> 1)], symbol & 1);
                symbol >>= 1;
            }
            return price;
        }

        private static uint BitTreeReverseGetPrice(ushort[] m, int b, int numBits, uint symbol)
        {
            uint price = 0;
            uint modelIndex = 1;
            for (int i = numBits; i != 0; i--)
            {
                uint bit = symbol & 1;
                symbol >>= 1;
                price += Price(m[b + (int)modelIndex], bit);
                modelIndex = (modelIndex << 1) | bit;
            }
            return price;
        }

        // ------------------------------------------------------------------ length encoder with price tables
        private sealed class LenEncoder
        {
            public readonly ushort[] Choice = new ushort[2];
            public readonly ushort[] Low = new ushort[kNumPosStatesMax << kNumLowBits];
            public readonly ushort[] Mid = new ushort[kNumPosStatesMax << kNumMidBits];
            public readonly ushort[] High = new ushort[1 << kNumHighBits];
            public readonly uint[] Prices = new uint[kNumPosStatesMax * kNumSymbolsTotal];
            public readonly uint[] Counters = new uint[kNumPosStatesMax];
            public uint TableSize;

            public void Init()
            {
                InitProbs(Choice);
                InitProbs(Low);
                InitProbs(Mid);
                InitProbs(High);
            }

            public void SetPrices(uint posState, uint numSymbols)
            {
                uint a0 = Price0(Choice[0]);
                uint a1 = Price1(Choice[0]);
                uint b0 = a1 + Price0(Choice[1]);
                uint b1 = a1 + Price1(Choice[1]);
                int baseIdx = (int)(posState * kNumSymbolsTotal);
                uint i;
                for (i = 0; i < kNumLowSymbols; i++)
                {
                    if (i >= numSymbols)
                        return;
                    Prices[baseIdx + i] = a0 + BitTreeGetPrice(Low, (int)(posState << kNumLowBits), kNumLowBits, i);
                }
                for (; i < kNumLowSymbols + kNumMidSymbols; i++)
                {
                    if (i >= numSymbols)
                        return;
                    Prices[baseIdx + i] = b0 + BitTreeGetPrice(Mid, (int)(posState << kNumMidBits), kNumMidBits, i - kNumLowSymbols);
                }
                for (; i < numSymbols; i++)
                    Prices[baseIdx + i] = b1 + BitTreeGetPrice(High, 0, kNumHighBits, i - kNumLowSymbols - kNumMidSymbols);
            }

            public void UpdateTable(uint posState)
            {
                SetPrices(posState, TableSize);
                Counters[posState] = TableSize;
            }

            public void UpdateTables(uint numPosStates)
            {
                for (uint posState = 0; posState < numPosStates; posState++)
                    UpdateTable(posState);
            }

            public uint GetPrice(uint symbol, uint posState) => Prices[posState * kNumSymbolsTotal + symbol];
        }

        private void LenEncode(LenEncoder e, uint symbol, uint posState, bool updatePrice)
        {
            if (symbol < kNumLowSymbols)
            {
                EncodeBit(e.Choice, 0, 0);
                BitTreeEncode(e.Low, (int)(posState << kNumLowBits), kNumLowBits, symbol);
            }
            else
            {
                EncodeBit(e.Choice, 0, 1);
                if (symbol < kNumLowSymbols + kNumMidSymbols)
                {
                    EncodeBit(e.Choice, 1, 0);
                    BitTreeEncode(e.Mid, (int)(posState << kNumMidBits), kNumMidBits, symbol - kNumLowSymbols);
                }
                else
                {
                    EncodeBit(e.Choice, 1, 1);
                    BitTreeEncode(e.High, 0, kNumHighBits, symbol - kNumLowSymbols - kNumMidSymbols);
                }
            }
            if (updatePrice)
                if (--e.Counters[posState] == 0)
                    e.UpdateTable(posState);
        }

        // ------------------------------------------------------------------ literal coder
        private ushort[] _literalProbs;
        private int _litPosMask;

        private int LitBase(uint pos, byte prevByte)
            => (int)((((pos & (uint)_litPosMask) << _numLiteralContextBits) + (uint)(prevByte >> (8 - _numLiteralContextBits))) * 0x300);

        private void LitEncode(int b, byte symbol)
        {
            uint context = 1;
            int i = 8;
            do
            {
                i--;
                uint bit = (uint)(symbol >> i) & 1;
                EncodeBit(_literalProbs, b + (int)context, bit);
                context = (context << 1) | bit;
            }
            while (i != 0);
        }

        private void LitEncodeMatched(int b, byte matchByte, byte symbol)
        {
            uint context = 1;
            int i = 8;
            do
            {
                i--;
                uint bit = (uint)(symbol >> i) & 1;
                uint matchBit = (uint)(matchByte >> i) & 1;
                EncodeBit(_literalProbs, b + (int)(0x100 + (matchBit << 8) + context), bit);
                context = (context << 1) | bit;
                if (matchBit != bit)
                {
                    while (i != 0)
                    {
                        i--;
                        uint bit2 = (uint)(symbol >> i) & 1;
                        EncodeBit(_literalProbs, b + (int)context, bit2);
                        context = (context << 1) | bit2;
                    }
                    break;
                }
            }
            while (i != 0);
        }

        private uint LitGetPrice(int b, bool matchMode, byte matchByte, byte symbol)
        {
            uint price = 0;
            uint context = 1;
            int i = 8;
            if (matchMode)
            {
                do
                {
                    i--;
                    uint matchBit = (uint)(matchByte >> i) & 1;
                    uint bit = (uint)(symbol >> i) & 1;
                    price += Price(_literalProbs[b + (int)(0x100 + (matchBit << 8) + context)], bit);
                    context = (context << 1) | bit;
                    if (matchBit != bit)
                        break;
                }
                while (i != 0);
            }
            while (i != 0)
            {
                i--;
                uint bit = (uint)(symbol >> i) & 1;
                price += Price(_literalProbs[b + (int)context], bit);
                context = (context << 1) | bit;
            }
            return price;
        }

        // ------------------------------------------------------------------ match finder (BT4, zero CRC table)
        private const uint kHash2Size = 1 << 10;
        private const uint kHash3Size = 1 << 16;
        private const uint kFix3HashSize = kHash2Size;
        private const uint kFix4HashSize = kHash2Size + kHash3Size;

        private byte[] _buf;      // the input, padded with zeros (the exe's window memory past the data is zeroed)
        private int _cur;         // index of the match finder's current position in _buf
        private uint _pos, _posLimit, _streamPos, _lenLimit;
        private uint _cyclicBufferPos, _cyclicBufferSize;
        private uint _matchMaxLen, _keepSizeAfter, _hashMask, _cutValue, _hashSizeSum;
        private bool _streamEndWasReached;
        private uint[] _hash;
        private uint[] _son;

        private void MfCreate(uint historySize, uint keepAddBufferBefore, uint matchMaxLen, uint keepAddBufferAfter)
        {
            _keepSizeAfter = matchMaxLen + keepAddBufferAfter;
            _cyclicBufferSize = historySize + 1;
            _matchMaxLen = matchMaxLen;
            uint hs = historySize - 1;
            hs |= hs >> 1;
            hs |= hs >> 2;
            hs |= hs >> 4;
            hs |= hs >> 8;
            hs >>= 1;
            hs |= 0xFFFF;
            if (hs > (1 << 24))
                hs >>= 1;
            _hashMask = hs;
            hs++;
            hs += kHash2Size + kHash3Size;
            _hashSizeSum = hs;
            _hash = new uint[hs];
            _son = new uint[_cyclicBufferSize * 2];
        }

        private void MfInit(byte[] data, int start, int length)
        {
            _buf = new byte[length + 1024];
            Buffer.BlockCopy(data, start, _buf, 0, length);
            _cyclicBufferPos = 0;
            _cur = 0;
            _pos = _streamPos = _cyclicBufferSize;
            _streamEndWasReached = false;
            // MatchFinder_ReadBlock: the RAM stream hands over everything at once.
            if (length == 0)
                _streamEndWasReached = true;
            else
            {
                _streamPos += (uint)length;
                if (_streamPos - _pos <= _keepSizeAfter)
                    _streamEndWasReached = true;
            }
            MfSetLimits();
        }

        private void MfSetLimits()
        {
            uint limit = 0xFFFFFFFF - _pos;
            uint limit2 = _cyclicBufferSize - _cyclicBufferPos;
            if (limit2 < limit)
                limit = limit2;
            limit2 = _streamPos - _pos;
            if (limit2 <= _keepSizeAfter)
            {
                if (limit2 > 0)
                    limit2 = 1;
            }
            else
                limit2 -= _keepSizeAfter;
            if (limit2 < limit)
                limit = limit2;
            uint lenLimit = _streamPos - _pos;
            if (lenLimit > _matchMaxLen)
                lenLimit = _matchMaxLen;
            _lenLimit = lenLimit;
            _posLimit = _pos + limit;
        }

        private void MfCheckLimits()
        {
            // Normalisation (pos reaching 0xFFFFFFFF) cannot happen for one in-memory segment.
            if (!_streamEndWasReached && _keepSizeAfter == _streamPos - _pos)
                _streamEndWasReached = true; // ReadBlock finds nothing more
            if (_cyclicBufferPos == _cyclicBufferSize)
                _cyclicBufferPos = 0;
            MfSetLimits();
        }

        private void MfMovePos()
        {
            ++_cyclicBufferPos;
            _cur++;
            if (++_pos == _posLimit)
                MfCheckLimits();
        }

        private uint MfAvailable => _streamPos - _pos;

        private byte MfIndexByte(int index) => _buf[_cur + index];

        private int GetMatchesSpec1(uint lenLimit, uint curMatch, uint[] distances, int d, uint maxLen)
        {
            uint pos = _pos;
            int cur = _cur;
            byte[] b = _buf;
            uint[] son = _son;
            uint cbPos = _cyclicBufferPos, cbSize = _cyclicBufferSize;
            uint cutValue = _cutValue;
            int ptr0 = (int)(cbPos << 1) + 1;
            int ptr1 = (int)(cbPos << 1);
            uint len0 = 0, len1 = 0;
            for (;;)
            {
                uint delta = pos - curMatch;
                if (cutValue-- == 0 || delta >= cbSize)
                {
                    son[ptr0] = son[ptr1] = 0;
                    return d;
                }
                int pair = (int)((cbPos - delta + ((delta > cbPos) ? cbSize : 0)) << 1);
                int pb = cur - (int)delta;
                uint len = len0 < len1 ? len0 : len1;
                if (b[pb + len] == b[cur + len])
                {
                    if (++len != lenLimit && b[pb + len] == b[cur + len])
                        while (++len != lenLimit)
                            if (b[pb + len] != b[cur + len])
                                break;
                    if (maxLen < len)
                    {
                        distances[d++] = maxLen = len;
                        distances[d++] = delta - 1;
                        if (len == lenLimit)
                        {
                            son[ptr1] = son[pair];
                            son[ptr0] = son[pair + 1];
                            return d;
                        }
                    }
                }
                if (b[pb + len] < b[cur + len])
                {
                    son[ptr1] = curMatch;
                    ptr1 = pair + 1;
                    curMatch = son[ptr1];
                    len1 = len;
                }
                else
                {
                    son[ptr0] = curMatch;
                    ptr0 = pair;
                    curMatch = son[ptr0];
                    len0 = len;
                }
            }
        }

        private void SkipMatchesSpec(uint lenLimit, uint curMatch)
        {
            uint pos = _pos;
            int cur = _cur;
            byte[] b = _buf;
            uint[] son = _son;
            uint cbPos = _cyclicBufferPos, cbSize = _cyclicBufferSize;
            uint cutValue = _cutValue;
            int ptr0 = (int)(cbPos << 1) + 1;
            int ptr1 = (int)(cbPos << 1);
            uint len0 = 0, len1 = 0;
            for (;;)
            {
                uint delta = pos - curMatch;
                if (cutValue-- == 0 || delta >= cbSize)
                {
                    son[ptr0] = son[ptr1] = 0;
                    return;
                }
                int pair = (int)((cbPos - delta + ((delta > cbPos) ? cbSize : 0)) << 1);
                int pb = cur - (int)delta;
                uint len = len0 < len1 ? len0 : len1;
                if (b[pb + len] == b[cur + len])
                {
                    while (++len != lenLimit)
                        if (b[pb + len] != b[cur + len])
                            break;
                    if (len == lenLimit)
                    {
                        son[ptr1] = son[pair];
                        son[ptr0] = son[pair + 1];
                        return;
                    }
                }
                if (b[pb + len] < b[cur + len])
                {
                    son[ptr1] = curMatch;
                    ptr1 = pair + 1;
                    curMatch = son[ptr1];
                    len1 = len;
                }
                else
                {
                    son[ptr0] = curMatch;
                    ptr0 = pair;
                    curMatch = son[ptr0];
                    len0 = len;
                }
            }
        }

        // HASH4_CALC with g_CrcTable all zeros: temp = cur[1].
        private void Hash4(out uint hash2Value, out uint hash3Value, out uint hashValue)
        {
            uint temp = _buf[_cur + 1];
            hash2Value = temp & (kHash2Size - 1);
            uint t3 = temp ^ ((uint)_buf[_cur + 2] << 8);
            hash3Value = t3 & (kHash3Size - 1);
            hashValue = t3 & _hashMask;
        }

        private uint Bt4GetMatches(uint[] distances)
        {
            uint lenLimit = _lenLimit;
            if (lenLimit < 4)
            {
                MfMovePos();
                return 0;
            }
            int cur = _cur;
            Hash4(out uint hash2Value, out uint hash3Value, out uint hashValue);
            uint delta2 = _pos - _hash[hash2Value];
            uint delta3 = _pos - _hash[kFix3HashSize + hash3Value];
            uint curMatch = _hash[kFix4HashSize + hashValue];
            _hash[hash2Value] = _hash[kFix3HashSize + hash3Value] = _hash[kFix4HashSize + hashValue] = _pos;

            uint maxLen = 1;
            int offset = 0;
            if (delta2 < _cyclicBufferSize && _buf[cur - (int)delta2] == _buf[cur])
            {
                distances[0] = maxLen = 2;
                distances[1] = delta2 - 1;
                offset = 2;
            }
            if (delta2 != delta3 && delta3 < _cyclicBufferSize && _buf[cur - (int)delta3] == _buf[cur])
            {
                maxLen = 3;
                distances[offset + 1] = delta3 - 1;
                offset += 2;
                delta2 = delta3;
            }
            if (offset != 0)
            {
                for (; maxLen != lenLimit; maxLen++)
                    if (_buf[cur + (int)maxLen - (int)delta2] != _buf[cur + (int)maxLen])
                        break;
                distances[offset - 2] = maxLen;
                if (maxLen == lenLimit)
                {
                    SkipMatchesSpec(lenLimit, curMatch);
                    MfMovePos();
                    return (uint)offset;
                }
            }
            if (maxLen < 3)
                maxLen = 3;
            offset = GetMatchesSpec1(lenLimit, curMatch, distances, offset, maxLen);
            MfMovePos();
            return (uint)offset;
        }

        private void Bt4Skip(uint num)
        {
            do
            {
                uint lenLimit = _lenLimit;
                if (lenLimit < 4)
                {
                    MfMovePos();
                    continue;
                }
                Hash4(out uint hash2Value, out uint hash3Value, out uint hashValue);
                uint curMatch = _hash[kFix4HashSize + hashValue];
                _hash[hash2Value] = _hash[kFix3HashSize + hash3Value] = _pos;
                _hash[kFix4HashSize + hashValue] = _pos;
                SkipMatchesSpec(lenLimit, curMatch);
                MfMovePos();
            }
            while (--num != 0);
        }

        // ------------------------------------------------------------------ encoder state
        private struct Optimal
        {
            public byte State;
            public bool Prev1IsChar;
            public bool Prev2;
            public uint PosPrev2;
            public uint BackPrev2;
            public uint Price;
            public uint PosPrev;
            public uint BackPrev;
            public uint Backs0, Backs1, Backs2, Backs3;
            public void MakeAsChar() { BackPrev = 0xFFFFFFFF; Prev1IsChar = false; }
            public void MakeAsShortRep() { BackPrev = 0; Prev1IsChar = false; }
            public bool IsShortRep => BackPrev == 0;
            public uint GetBack(uint i) => i == 0 ? Backs0 : i == 1 ? Backs1 : i == 2 ? Backs2 : Backs3;
        }

        private readonly Optimal[] _optimum = new Optimal[kNumOpts];
        private readonly ushort[] _isMatch = new ushort[kNumStates * kNumPosStatesMax];
        private readonly ushort[] _isRep = new ushort[kNumStates];
        private readonly ushort[] _isRepG0 = new ushort[kNumStates];
        private readonly ushort[] _isRepG1 = new ushort[kNumStates];
        private readonly ushort[] _isRepG2 = new ushort[kNumStates];
        private readonly ushort[] _isRep0Long = new ushort[kNumStates * kNumPosStatesMax];
        private readonly ushort[] _posSlotEncoder = new ushort[kNumLenToPosStates << kNumPosSlotBits];
        private readonly ushort[] _posEncoders = new ushort[kNumFullDistances - kEndPosModelIndex];
        private readonly ushort[] _posAlignEncoder = new ushort[1 << kNumAlignBits];
        private readonly LenEncoder _lenEncoder = new LenEncoder();
        private readonly LenEncoder _repMatchLenEncoder = new LenEncoder();
        private readonly uint[] _matchDistances = new uint[kMatchMaxLen * 2 + 2 + 1];
        private readonly uint[] _posSlotPrices = new uint[kNumLenToPosStates * kDistTableSizeMax];
        private readonly uint[] _distancesPrices = new uint[kNumLenToPosStates * kNumFullDistances];
        private readonly uint[] _alignPrices = new uint[kAlignTableSize];
        private readonly uint[] _repDistances = new uint[kNumRepDistances];
        private readonly uint[] _reps = new uint[kNumRepDistances];
        private readonly uint[] _repLens = new uint[kNumRepDistances];

        private byte _state;
        private byte _previousByte;
        private bool _fastMode;
        private uint _numFastBytes = 0x20;
        private uint _longestMatchLength;
        private uint _numDistancePairs;
        private uint _additionalOffset;
        private uint _optimumEndIndex;
        private uint _optimumCurrentIndex;
        private bool _longestMatchWasFound;
        private uint _alignPriceCount;
        private uint _distTableSize = 22 * 2;
        private uint _posStateBits = 2;
        private uint _posStateMask = 3;
        private int _numLiteralPosStateBits;
        private int _numLiteralContextBits = 3;
        private uint _dictionarySize = 1 << 22;
        private uint _matchPriceCount;

        public void SetProperties(bool fastMode, uint dictionarySize, uint numFastBytes, int lc, int lp, int pb)
        {
            _fastMode = fastMode;
            _dictionarySize = dictionarySize;
            uint dicLogSize;
            for (dicLogSize = 0; dicLogSize < 30; dicLogSize++)
                if (dictionarySize <= (1u << (int)dicLogSize))
                    break;
            _distTableSize = dicLogSize * 2;
            _numFastBytes = numFastBytes;
            _numLiteralContextBits = lc;
            _numLiteralPosStateBits = lp;
            _posStateBits = (uint)pb;
            _posStateMask = (1u << pb) - 1;
        }

        private byte[] Properties()
        {
            byte[] p = new byte[5];
            p[0] = (byte)((_posStateBits * 5 + (uint)_numLiteralPosStateBits) * 9 + (uint)_numLiteralContextBits);
            for (int i = 0; i < 4; i++)
                p[1 + i] = (byte)(_dictionarySize >> (8 * i));
            return p;
        }

        private uint GetRepLen1Price(byte state, uint posState)
            => Price0(_isRepG0[state]) + Price0(_isRep0Long[state * kNumPosStatesMax + posState]);

        private uint GetPureRepPrice(uint repIndex, byte state, uint posState)
        {
            uint price;
            if (repIndex == 0)
            {
                price = Price0(_isRepG0[state]);
                price += Price1(_isRep0Long[state * kNumPosStatesMax + posState]);
            }
            else
            {
                price = Price1(_isRepG0[state]);
                if (repIndex == 1)
                    price += Price0(_isRepG1[state]);
                else
                {
                    price += Price1(_isRepG1[state]);
                    price += Price(_isRepG2[state], repIndex - 2);
                }
            }
            return price;
        }

        private uint GetRepPrice(uint repIndex, uint len, byte state, uint posState)
            => _repMatchLenEncoder.GetPrice(len - kMatchMinLen, posState) + GetPureRepPrice(repIndex, state, posState);

        private uint GetPosLenPrice(uint pos, uint len, uint posState)
        {
            uint price;
            uint lenToPosState = GetLenToPosState(len);
            if (pos < kNumFullDistances)
                price = _distancesPrices[lenToPosState * kNumFullDistances + pos];
            else
                price = _posSlotPrices[lenToPosState * kDistTableSizeMax + GetPosSlot2(pos)] + _alignPrices[pos & kAlignMask];
            return price + _lenEncoder.GetPrice(len - kMatchMinLen, posState);
        }

        private void MovePos(uint num)
        {
            if (num != 0)
            {
                _additionalOffset += num;
                Bt4Skip(num);
            }
        }

        private uint ReadMatchDistances(out uint numDistancePairs)
        {
            uint lenRes = 0;
            numDistancePairs = Bt4GetMatches(_matchDistances);
            if (numDistancePairs > 0)
            {
                lenRes = _matchDistances[numDistancePairs - 2];
                if (lenRes == _numFastBytes)
                {
                    uint numAvail = MfAvailable + 1;
                    int pby = _cur - 1;
                    uint distance = _matchDistances[numDistancePairs - 1] + 1;
                    if (numAvail > kMatchMaxLen)
                        numAvail = kMatchMaxLen;
                    int pby2 = pby - (int)distance;
                    for (; lenRes < numAvail && _buf[pby + lenRes] == _buf[pby2 + lenRes]; lenRes++) { }
                }
            }
            _additionalOffset++;
            return lenRes;
        }

        private uint Backward(out uint backRes, uint cur)
        {
            Optimal[] opt = _optimum;
            _optimumEndIndex = cur;
            uint posMem = opt[cur].PosPrev;
            uint backMem = opt[cur].BackPrev;
            do
            {
                if (opt[cur].Prev1IsChar)
                {
                    opt[posMem].MakeAsChar();
                    opt[posMem].PosPrev = posMem - 1;
                    if (opt[cur].Prev2)
                    {
                        opt[posMem - 1].Prev1IsChar = false;
                        opt[posMem - 1].PosPrev = opt[cur].PosPrev2;
                        opt[posMem - 1].BackPrev = opt[cur].BackPrev2;
                    }
                }
                uint posPrev = posMem;
                uint backCur = backMem;

                backMem = opt[posPrev].BackPrev;
                posMem = opt[posPrev].PosPrev;

                opt[posPrev].BackPrev = backCur;
                opt[posPrev].PosPrev = cur;
                cur = posPrev;
            }
            while (cur != 0);
            backRes = opt[0].BackPrev;
            _optimumCurrentIndex = opt[0].PosPrev;
            return _optimumCurrentIndex;
        }

        private uint GetOptimum(uint position, out uint backRes)
        {
            Optimal[] opt = _optimum;
            if (_optimumEndIndex != _optimumCurrentIndex)
            {
                uint lenRes0 = opt[_optimumCurrentIndex].PosPrev - _optimumCurrentIndex;
                backRes = opt[_optimumCurrentIndex].BackPrev;
                _optimumCurrentIndex = opt[_optimumCurrentIndex].PosPrev;
                return lenRes0;
            }
            _optimumCurrentIndex = _optimumEndIndex = 0;

            uint numAvailableBytes = MfAvailable;

            uint lenMain, numDistancePairs;
            if (!_longestMatchWasFound)
                lenMain = ReadMatchDistances(out numDistancePairs);
            else
            {
                lenMain = _longestMatchLength;
                numDistancePairs = _numDistancePairs;
                _longestMatchWasFound = false;
            }

            byte[] buf = _buf;
            int data = _cur - 1;
            if (numAvailableBytes < 2)
            {
                backRes = 0xFFFFFFFF;
                return 1;
            }
            if (numAvailableBytes > kMatchMaxLen)
                numAvailableBytes = kMatchMaxLen;

            uint[] reps = _reps;
            uint[] repLens = _repLens;
            uint repMaxIndex = 0;
            uint i;
            for (i = 0; i < kNumRepDistances; i++)
            {
                reps[i] = _repDistances[i];
                int data2 = data - (int)(reps[i] + 1);
                if (buf[data] != buf[data2] || buf[data + 1] != buf[data2 + 1])
                {
                    repLens[i] = 0;
                    continue;
                }
                uint lenTest;
                for (lenTest = 2; lenTest < numAvailableBytes && buf[data + lenTest] == buf[data2 + lenTest]; lenTest++) { }
                repLens[i] = lenTest;
                if (lenTest > repLens[repMaxIndex])
                    repMaxIndex = i;
            }
            if (repLens[repMaxIndex] >= _numFastBytes)
            {
                backRes = repMaxIndex;
                uint lenRes1 = repLens[repMaxIndex];
                MovePos(lenRes1 - 1);
                return lenRes1;
            }

            uint[] matchDistances = _matchDistances;
            if (lenMain >= _numFastBytes)
            {
                backRes = matchDistances[numDistancePairs - 1] + kNumRepDistances;
                MovePos(lenMain - 1);
                return lenMain;
            }
            byte currentByte = buf[data];
            byte matchByte = buf[data - (int)(reps[0] + 1)];

            if (lenMain < 2 && currentByte != matchByte && repLens[repMaxIndex] < 2)
            {
                backRes = 0xFFFFFFFF;
                return 1;
            }

            opt[0].State = _state;

            uint posState = position & _posStateMask;

            opt[1].Price = Price0(_isMatch[_state * kNumPosStatesMax + posState]) +
                LitGetPrice(LitBase(position, _previousByte), !(_state < 7), matchByte, currentByte);
            opt[1].MakeAsChar();

            uint matchPrice = Price1(_isMatch[_state * kNumPosStatesMax + posState]);
            uint repMatchPrice = matchPrice + Price1(_isRep[_state]);

            if (matchByte == currentByte)
            {
                uint shortRepPrice = repMatchPrice + GetRepLen1Price(_state, posState);
                if (shortRepPrice < opt[1].Price)
                {
                    opt[1].Price = shortRepPrice;
                    opt[1].MakeAsShortRep();
                }
            }
            uint lenEnd = (lenMain >= repLens[repMaxIndex]) ? lenMain : repLens[repMaxIndex];

            if (lenEnd < 2)
            {
                backRes = opt[1].BackPrev;
                return 1;
            }

            opt[1].PosPrev = 0;
            opt[0].Backs0 = reps[0];
            opt[0].Backs1 = reps[1];
            opt[0].Backs2 = reps[2];
            opt[0].Backs3 = reps[3];

            uint len = lenEnd;
            do
                opt[len--].Price = kIfinityPrice;
            while (len >= 2);

            for (i = 0; i < kNumRepDistances; i++)
            {
                uint repLen = repLens[i];
                if (repLen < 2)
                    continue;
                uint price = repMatchPrice + GetPureRepPrice(i, _state, posState);
                do
                {
                    uint curAndLenPrice = price + _repMatchLenEncoder.GetPrice(repLen - 2, posState);
                    if (curAndLenPrice < opt[repLen].Price)
                    {
                        opt[repLen].Price = curAndLenPrice;
                        opt[repLen].PosPrev = 0;
                        opt[repLen].BackPrev = i;
                        opt[repLen].Prev1IsChar = false;
                    }
                }
                while (--repLen >= 2);
            }

            uint normalMatchPrice = matchPrice + Price0(_isRep[_state]);

            len = (repLens[0] >= 2) ? repLens[0] + 1 : 2;
            if (len <= lenMain)
            {
                uint offs = 0;
                while (len > matchDistances[offs])
                    offs += 2;
                for (; ; len++)
                {
                    uint distance = matchDistances[offs + 1];
                    uint curAndLenPrice = normalMatchPrice + GetPosLenPrice(distance, len, posState);
                    if (curAndLenPrice < opt[len].Price)
                    {
                        opt[len].Price = curAndLenPrice;
                        opt[len].PosPrev = 0;
                        opt[len].BackPrev = distance + kNumRepDistances;
                        opt[len].Prev1IsChar = false;
                    }
                    if (len == matchDistances[offs])
                    {
                        offs += 2;
                        if (offs == numDistancePairs)
                            break;
                    }
                }
            }

            uint cur = 0;

            for (;;)
            {
                cur++;
                if (cur == lenEnd)
                    return Backward(out backRes, cur);
                uint numAvailableBytesFull = MfAvailable;
                uint newLen = ReadMatchDistances(out numDistancePairs);
                if (newLen >= _numFastBytes)
                {
                    _numDistancePairs = numDistancePairs;
                    _longestMatchLength = newLen;
                    _longestMatchWasFound = true;
                    return Backward(out backRes, cur);
                }
                position++;
                uint posPrev = opt[cur].PosPrev;
                byte state;
                if (opt[cur].Prev1IsChar)
                {
                    posPrev--;
                    if (opt[cur].Prev2)
                    {
                        state = opt[opt[cur].PosPrev2].State;
                        if (opt[cur].BackPrev2 < kNumRepDistances)
                            state = kRepNextStates[state];
                        else
                            state = kMatchNextStates[state];
                    }
                    else
                        state = opt[posPrev].State;
                    state = kLiteralNextStates[state];
                }
                else
                    state = opt[posPrev].State;
                if (posPrev == cur - 1)
                {
                    if (opt[cur].IsShortRep)
                        state = kShortRepNextStates[state];
                    else
                        state = kLiteralNextStates[state];
                }
                else
                {
                    uint pos;
                    if (opt[cur].Prev1IsChar && opt[cur].Prev2)
                    {
                        posPrev = opt[cur].PosPrev2;
                        pos = opt[cur].BackPrev2;
                        state = kRepNextStates[state];
                    }
                    else
                    {
                        pos = opt[cur].BackPrev;
                        if (pos < kNumRepDistances)
                            state = kRepNextStates[state];
                        else
                            state = kMatchNextStates[state];
                    }
                    if (pos < kNumRepDistances)
                    {
                        reps[0] = opt[posPrev].GetBack(pos);
                        uint k;
                        for (k = 1; k <= pos; k++)
                            reps[k] = opt[posPrev].GetBack(k - 1);
                        for (; k < kNumRepDistances; k++)
                            reps[k] = opt[posPrev].GetBack(k);
                    }
                    else
                    {
                        reps[0] = pos - kNumRepDistances;
                        for (uint k = 1; k < kNumRepDistances; k++)
                            reps[k] = opt[posPrev].GetBack(k - 1);
                    }
                }
                opt[cur].State = state;
                opt[cur].Backs0 = reps[0];
                opt[cur].Backs1 = reps[1];
                opt[cur].Backs2 = reps[2];
                opt[cur].Backs3 = reps[3];
                uint curPrice = opt[cur].Price;
                data = _cur - 1;
                currentByte = buf[data];
                matchByte = buf[data - (int)(reps[0] + 1)];

                posState = position & _posStateMask;

                uint curAnd1Price = curPrice +
                    Price0(_isMatch[state * kNumPosStatesMax + posState]) +
                    LitGetPrice(LitBase(position, buf[data - 1]), !(state < 7), matchByte, currentByte);

                bool nextIsChar = false;
                if (curAnd1Price < opt[cur + 1].Price)
                {
                    opt[cur + 1].Price = curAnd1Price;
                    opt[cur + 1].PosPrev = cur;
                    opt[cur + 1].MakeAsChar();
                    nextIsChar = true;
                }

                matchPrice = curPrice + Price1(_isMatch[state * kNumPosStatesMax + posState]);
                repMatchPrice = matchPrice + Price1(_isRep[state]);

                if (matchByte == currentByte && !(opt[cur + 1].PosPrev < cur && opt[cur + 1].BackPrev == 0))
                {
                    uint shortRepPrice = repMatchPrice + GetRepLen1Price(state, posState);
                    if (shortRepPrice <= opt[cur + 1].Price)
                    {
                        opt[cur + 1].Price = shortRepPrice;
                        opt[cur + 1].PosPrev = cur;
                        opt[cur + 1].MakeAsShortRep();
                        nextIsChar = true;
                    }
                }

                numAvailableBytesFull = Math.Min(kNumOpts - 1 - cur, numAvailableBytesFull);
                numAvailableBytes = numAvailableBytesFull;

                if (numAvailableBytes < 2)
                    continue;
                if (numAvailableBytes > _numFastBytes)
                    numAvailableBytes = _numFastBytes;
                if (!nextIsChar && matchByte != currentByte)
                {
                    // try Literal + rep0
                    int data2 = data - (int)(reps[0] + 1);
                    uint limit = Math.Min(numAvailableBytesFull, _numFastBytes + 1);
                    uint temp;
                    for (temp = 1; temp < limit && buf[data + temp] == buf[data2 + temp]; temp++) { }
                    uint lenTest2 = temp - 1;
                    if (lenTest2 >= 2)
                    {
                        byte state2 = kLiteralNextStates[state];
                        uint posStateNext = (position + 1) & _posStateMask;
                        uint nextRepMatchPrice = curAnd1Price +
                            Price1(_isMatch[state2 * kNumPosStatesMax + posStateNext]) +
                            Price1(_isRep[state2]);
                        uint offset = cur + 1 + lenTest2;
                        while (lenEnd < offset)
                            opt[++lenEnd].Price = kIfinityPrice;
                        uint curAndLenPrice = nextRepMatchPrice + GetRepPrice(0, lenTest2, state2, posStateNext);
                        if (curAndLenPrice < opt[offset].Price)
                        {
                            opt[offset].Price = curAndLenPrice;
                            opt[offset].PosPrev = cur + 1;
                            opt[offset].BackPrev = 0;
                            opt[offset].Prev1IsChar = true;
                            opt[offset].Prev2 = false;
                        }
                    }
                }

                uint startLen = 2;
                for (uint repIndex = 0; repIndex < kNumRepDistances; repIndex++)
                {
                    int data2 = data - (int)(reps[repIndex] + 1);
                    if (buf[data] != buf[data2] || buf[data + 1] != buf[data2 + 1])
                        continue;
                    uint lenTest;
                    for (lenTest = 2; lenTest < numAvailableBytes && buf[data + lenTest] == buf[data2 + lenTest]; lenTest++) { }
                    while (lenEnd < cur + lenTest)
                        opt[++lenEnd].Price = kIfinityPrice;
                    uint lenTestTemp = lenTest;
                    uint price = repMatchPrice + GetPureRepPrice(repIndex, state, posState);
                    do
                    {
                        uint curAndLenPrice = price + _repMatchLenEncoder.GetPrice(lenTest - 2, posState);
                        if (curAndLenPrice < opt[cur + lenTest].Price)
                        {
                            opt[cur + lenTest].Price = curAndLenPrice;
                            opt[cur + lenTest].PosPrev = cur;
                            opt[cur + lenTest].BackPrev = repIndex;
                            opt[cur + lenTest].Prev1IsChar = false;
                        }
                    }
                    while (--lenTest >= 2);
                    lenTest = lenTestTemp;

                    if (repIndex == 0)
                        startLen = lenTest + 1;

                    {
                        uint lenTest2 = lenTest + 1;
                        uint limit = Math.Min(numAvailableBytesFull, lenTest2 + _numFastBytes);
                        for (; lenTest2 < limit && buf[data + lenTest2] == buf[data2 + lenTest2]; lenTest2++) { }
                        lenTest2 -= lenTest + 1;
                        if (lenTest2 >= 2)
                        {
                            byte state2 = kRepNextStates[state];
                            uint posStateNext = (position + lenTest) & _posStateMask;
                            uint curAndLenCharPrice =
                                price + _repMatchLenEncoder.GetPrice(lenTest - 2, posState) +
                                Price0(_isMatch[state2 * kNumPosStatesMax + posStateNext]) +
                                LitGetPrice(LitBase(position + lenTest, buf[data + lenTest - 1]), true, buf[data2 + lenTest], buf[data + lenTest]);
                            state2 = kLiteralNextStates[state2];
                            posStateNext = (position + lenTest + 1) & _posStateMask;
                            uint nextRepMatchPrice = curAndLenCharPrice +
                                Price1(_isMatch[state2 * kNumPosStatesMax + posStateNext]) +
                                Price1(_isRep[state2]);

                            uint offset = cur + lenTest + 1 + lenTest2;
                            while (lenEnd < offset)
                                opt[++lenEnd].Price = kIfinityPrice;
                            uint curAndLenPrice = nextRepMatchPrice + GetRepPrice(0, lenTest2, state2, posStateNext);
                            if (curAndLenPrice < opt[offset].Price)
                            {
                                opt[offset].Price = curAndLenPrice;
                                opt[offset].PosPrev = cur + lenTest + 1;
                                opt[offset].BackPrev = 0;
                                opt[offset].Prev1IsChar = true;
                                opt[offset].Prev2 = true;
                                opt[offset].PosPrev2 = cur;
                                opt[offset].BackPrev2 = repIndex;
                            }
                        }
                    }
                }

                if (newLen > numAvailableBytes)
                {
                    newLen = numAvailableBytes;
                    for (numDistancePairs = 0; newLen > matchDistances[numDistancePairs]; numDistancePairs += 2) { }
                    matchDistances[numDistancePairs] = newLen;
                    numDistancePairs += 2;
                }
                if (newLen >= startLen)
                {
                    normalMatchPrice = matchPrice + Price0(_isRep[state]);
                    while (lenEnd < cur + newLen)
                        opt[++lenEnd].Price = kIfinityPrice;

                    uint offs = 0;
                    while (startLen > matchDistances[offs])
                        offs += 2;
                    uint curBack = matchDistances[offs + 1];
                    uint posSlot = GetPosSlot2(curBack);
                    for (uint lenTest = startLen; ; lenTest++)
                    {
                        uint curAndLenPrice = normalMatchPrice;
                        uint lenToPosState = GetLenToPosState(lenTest);
                        if (curBack < kNumFullDistances)
                            curAndLenPrice += _distancesPrices[lenToPosState * kNumFullDistances + curBack];
                        else
                            curAndLenPrice += _posSlotPrices[lenToPosState * kDistTableSizeMax + posSlot] + _alignPrices[curBack & kAlignMask];

                        curAndLenPrice += _lenEncoder.GetPrice(lenTest - kMatchMinLen, posState);

                        if (curAndLenPrice < opt[cur + lenTest].Price)
                        {
                            opt[cur + lenTest].Price = curAndLenPrice;
                            opt[cur + lenTest].PosPrev = cur;
                            opt[cur + lenTest].BackPrev = curBack + kNumRepDistances;
                            opt[cur + lenTest].Prev1IsChar = false;
                        }

                        if (lenTest == matchDistances[offs])
                        {
                            // Try Match + Literal + Rep0
                            int data2 = data - (int)(curBack + 1);
                            uint lenTest2 = lenTest + 1;
                            uint limit = Math.Min(numAvailableBytesFull, lenTest2 + _numFastBytes);
                            for (; lenTest2 < limit && buf[data + lenTest2] == buf[data2 + lenTest2]; lenTest2++) { }
                            lenTest2 -= lenTest + 1;
                            if (lenTest2 >= 2)
                            {
                                byte state2 = kMatchNextStates[state];
                                uint posStateNext = (position + lenTest) & _posStateMask;
                                uint curAndLenCharPrice = curAndLenPrice +
                                    Price0(_isMatch[state2 * kNumPosStatesMax + posStateNext]) +
                                    LitGetPrice(LitBase(position + lenTest, buf[data + lenTest - 1]), true, buf[data2 + lenTest], buf[data + lenTest]);
                                state2 = kLiteralNextStates[state2];
                                posStateNext = (posStateNext + 1) & _posStateMask;
                                uint nextRepMatchPrice = curAndLenCharPrice +
                                    Price1(_isMatch[state2 * kNumPosStatesMax + posStateNext]) +
                                    Price1(_isRep[state2]);

                                uint offset = cur + lenTest + 1 + lenTest2;
                                while (lenEnd < offset)
                                    opt[++lenEnd].Price = kIfinityPrice;
                                uint curAndLenPrice2 = nextRepMatchPrice + GetRepPrice(0, lenTest2, state2, posStateNext);
                                if (curAndLenPrice2 < opt[offset].Price)
                                {
                                    opt[offset].Price = curAndLenPrice2;
                                    opt[offset].PosPrev = cur + lenTest + 1;
                                    opt[offset].BackPrev = 0;
                                    opt[offset].Prev1IsChar = true;
                                    opt[offset].Prev2 = true;
                                    opt[offset].PosPrev2 = cur;
                                    opt[offset].BackPrev2 = curBack + kNumRepDistances;
                                }
                            }
                            offs += 2;
                            if (offs == numDistancePairs)
                                break;
                            curBack = matchDistances[offs + 1];
                            if (curBack >= kNumFullDistances)
                                posSlot = GetPosSlot2(curBack);
                        }
                    }
                }
            }
        }

        private static bool ChangePair(uint smallDist, uint bigDist) => (bigDist >> 7) > smallDist;

        private uint GetOptimumFast(out uint backRes)
        {
            uint numAvailableBytes = MfAvailable;
            uint lenMain, numDistancePairs;
            if (!_longestMatchWasFound)
                lenMain = ReadMatchDistances(out numDistancePairs);
            else
            {
                lenMain = _longestMatchLength;
                numDistancePairs = _numDistancePairs;
                _longestMatchWasFound = false;
            }

            byte[] buf = _buf;
            int data = _cur - 1;
            if (numAvailableBytes > kMatchMaxLen)
                numAvailableBytes = kMatchMaxLen;
            if (numAvailableBytes < 2)
            {
                backRes = 0xFFFFFFFF;
                return 1;
            }

            uint[] repLens = _repLens;
            uint repMaxIndex = 0;

            for (uint i = 0; i < kNumRepDistances; i++)
            {
                int data2 = data - (int)(_repDistances[i] + 1);
                if (buf[data] != buf[data2] || buf[data + 1] != buf[data2 + 1])
                {
                    repLens[i] = 0;
                    continue;
                }
                uint len;
                for (len = 2; len < numAvailableBytes && buf[data + len] == buf[data2 + len]; len++) { }
                if (len >= _numFastBytes)
                {
                    backRes = i;
                    MovePos(len - 1);
                    return len;
                }
                repLens[i] = len;
                if (len > repLens[repMaxIndex])
                    repMaxIndex = i;
            }
            uint[] matchDistances = _matchDistances;
            if (lenMain >= _numFastBytes)
            {
                backRes = matchDistances[numDistancePairs - 1] + kNumRepDistances;
                MovePos(lenMain - 1);
                return lenMain;
            }

            uint backMain = 0;
            if (lenMain >= 2)
            {
                backMain = matchDistances[numDistancePairs - 1];
                while (numDistancePairs > 2 && lenMain == matchDistances[numDistancePairs - 4] + 1)
                {
                    if (!ChangePair(matchDistances[numDistancePairs - 3], backMain))
                        break;
                    numDistancePairs -= 2;
                    lenMain = matchDistances[numDistancePairs - 2];
                    backMain = matchDistances[numDistancePairs - 1];
                }
                if (lenMain == 2 && backMain >= 0x80)
                    lenMain = 1;
            }

            if (repLens[repMaxIndex] >= 2)
            {
                if (repLens[repMaxIndex] + 1 >= lenMain ||
                    repLens[repMaxIndex] + 2 >= lenMain && (backMain > (1 << 9)) ||
                    repLens[repMaxIndex] + 3 >= lenMain && (backMain > (1 << 15)))
                {
                    backRes = repMaxIndex;
                    uint lenRes = repLens[repMaxIndex];
                    MovePos(lenRes - 1);
                    return lenRes;
                }
            }

            if (lenMain >= 2 && numAvailableBytes > 2)
            {
                numAvailableBytes = MfAvailable;
                _longestMatchLength = ReadMatchDistances(out _numDistancePairs);
                if (_longestMatchLength >= 2)
                {
                    uint newDistance = matchDistances[_numDistancePairs - 1];
                    if (_longestMatchLength >= lenMain && newDistance < backMain ||
                        _longestMatchLength == lenMain + 1 && !ChangePair(backMain, newDistance) ||
                        _longestMatchLength > lenMain + 1 ||
                        _longestMatchLength + 1 >= lenMain && lenMain >= 3 && ChangePair(newDistance, backMain))
                    {
                        _longestMatchWasFound = true;
                        backRes = 0xFFFFFFFF;
                        return 1;
                    }
                }
                data = _cur - 1;
                for (uint i = 0; i < kNumRepDistances; i++)
                {
                    int data2 = data - (int)(_repDistances[i] + 1);
                    if (buf[data + 1] != buf[data2 + 1] || buf[data + 2] != buf[data2 + 2])
                    {
                        repLens[i] = 0;
                        continue;
                    }
                    uint len;
                    for (len = 2; len < numAvailableBytes && buf[data + len] == buf[data2 + len]; len++) { }
                    if (len + 1 >= lenMain)
                    {
                        _longestMatchWasFound = true;
                        backRes = 0xFFFFFFFF;
                        return 1;
                    }
                }
                backRes = backMain + kNumRepDistances;
                MovePos(lenMain - 2);
                return lenMain;
            }
            backRes = 0xFFFFFFFF;
            return 1;
        }

        private void FillDistancesPrices()
        {
            uint[] tempPrices = new uint[kNumFullDistances];
            for (uint i = kStartPosModelIndex; i < kNumFullDistances; i++)
            {
                uint posSlot = GetPosSlot(i);
                int footerBits = (int)((posSlot >> 1) - 1);
                uint baseVal = (2 | (posSlot & 1)) << footerBits;
                tempPrices[i] = BitTreeReverseGetPrice(_posEncoders, (int)(baseVal - posSlot - 1), footerBits, i - baseVal);
            }

            for (uint lenToPosState = 0; lenToPosState < kNumLenToPosStates; lenToPosState++)
            {
                uint posSlot;
                int encBase = (int)(lenToPosState << kNumPosSlotBits);
                uint psBase = lenToPosState * kDistTableSizeMax;
                for (posSlot = 0; posSlot < _distTableSize; posSlot++)
                    _posSlotPrices[psBase + posSlot] = BitTreeGetPrice(_posSlotEncoder, encBase, kNumPosSlotBits, posSlot);
                for (posSlot = kEndPosModelIndex; posSlot < _distTableSize; posSlot++)
                    _posSlotPrices[psBase + posSlot] += (((posSlot >> 1) - 1) - kNumAlignBits) << kNumBitPriceShiftBits;

                uint dpBase = lenToPosState * kNumFullDistances;
                uint i;
                for (i = 0; i < kStartPosModelIndex; i++)
                    _distancesPrices[dpBase + i] = _posSlotPrices[psBase + i];
                for (; i < kNumFullDistances; i++)
                    _distancesPrices[dpBase + i] = _posSlotPrices[psBase + GetPosSlot(i)] + tempPrices[i];
            }
            _matchPriceCount = 0;
        }

        private void FillAlignPrices()
        {
            for (uint i = 0; i < kAlignTableSize; i++)
                _alignPrices[i] = BitTreeReverseGetPrice(_posAlignEncoder, 0, kNumAlignBits, i);
            _alignPriceCount = 0;
        }

        /// <summary>Encodes data[start .. start+length) and returns the range-coded stream (no header, no end marker).</summary>
        public byte[] Encode(byte[] data, int start, int length, out byte[] properties)
        {
            properties = Properties();

            // CEncoder::Create
            _litPosMask = (1 << _numLiteralPosStateBits) - 1;
            _literalProbs = new ushort[0x300 << (_numLiteralPosStateBits + _numLiteralContextBits)];
            uint numCycles = 16 + (_numFastBytes >> 1);
            _cutValue = numCycles;
            MfCreate(_dictionarySize, kNumOpts, _numFastBytes, kMatchMaxLen);

            // CEncoder::Init
            _state = 0;
            _previousByte = 0;
            for (int i = 0; i < kNumRepDistances; i++)
                _repDistances[i] = 0;
            RcInit();
            InitProbs(_isMatch);
            InitProbs(_isRep0Long);
            InitProbs(_isRep);
            InitProbs(_isRepG0);
            InitProbs(_isRepG1);
            InitProbs(_isRepG2);
            InitProbs(_literalProbs);
            InitProbs(_posSlotEncoder);
            InitProbs(_posEncoders);
            _lenEncoder.Init();
            _repMatchLenEncoder.Init();
            InitProbs(_posAlignEncoder);
            _longestMatchWasFound = false;
            _optimumEndIndex = 0;
            _optimumCurrentIndex = 0;
            _additionalOffset = 0;

            if (!_fastMode)
            {
                FillDistancesPrices();
                FillAlignPrices();
            }

            _lenEncoder.TableSize = _numFastBytes + 1 - kMatchMinLen;
            _lenEncoder.UpdateTables(1u << (int)_posStateBits);
            _repMatchLenEncoder.TableSize = _numFastBytes + 1 - kMatchMinLen;
            _repMatchLenEncoder.UpdateTables(1u << (int)_posStateBits);

            // CodeOneBlock
            MfInit(data, start, length);

            if (MfAvailable == 0)
                return Flush();
            {
                ReadMatchDistances(out _);
                uint posState0 = 0;
                EncodeBit(_isMatch, (int)(_state * kNumPosStatesMax + posState0), 0);
                _state = kLiteralNextStates[_state];
                byte curByte = MfIndexByte(-(int)_additionalOffset);
                LitEncode(LitBase(0, _previousByte), curByte);
                _previousByte = curByte;
                _additionalOffset--;
            }

            uint nowPos32 = 1;
            if (MfAvailable == 0)
                return Flush();

            for (;;)
            {
                uint pos, len;
                if (_fastMode)
                    len = GetOptimumFast(out pos);
                else
                    len = GetOptimum(nowPos32, out pos);

                uint posState = nowPos32 & _posStateMask;
                if (len == 1 && pos == 0xFFFFFFFF)
                {
                    EncodeBit(_isMatch, (int)(_state * kNumPosStatesMax + posState), 0);
                    byte curByte = MfIndexByte(-(int)_additionalOffset);
                    int lb = LitBase(nowPos32, _previousByte);
                    if (_state < 7)
                        LitEncode(lb, curByte);
                    else
                    {
                        byte matchByte = MfIndexByte(-(int)_repDistances[0] - 1 - (int)_additionalOffset);
                        LitEncodeMatched(lb, matchByte, curByte);
                    }
                    _state = kLiteralNextStates[_state];
                    _previousByte = curByte;
                }
                else
                {
                    EncodeBit(_isMatch, (int)(_state * kNumPosStatesMax + posState), 1);
                    if (pos < kNumRepDistances)
                    {
                        EncodeBit(_isRep, _state, 1);
                        if (pos == 0)
                        {
                            EncodeBit(_isRepG0, _state, 0);
                            EncodeBit(_isRep0Long, (int)(_state * kNumPosStatesMax + posState), (len == 1) ? 0u : 1u);
                        }
                        else
                        {
                            uint distance = _repDistances[pos];
                            EncodeBit(_isRepG0, _state, 1);
                            if (pos == 1)
                                EncodeBit(_isRepG1, _state, 0);
                            else
                            {
                                EncodeBit(_isRepG1, _state, 1);
                                EncodeBit(_isRepG2, _state, pos - 2);
                                if (pos == 3)
                                    _repDistances[3] = _repDistances[2];
                                _repDistances[2] = _repDistances[1];
                            }
                            _repDistances[1] = _repDistances[0];
                            _repDistances[0] = distance;
                        }
                        if (len == 1)
                            _state = kShortRepNextStates[_state];
                        else
                        {
                            LenEncode(_repMatchLenEncoder, len - kMatchMinLen, posState, !_fastMode);
                            _state = kRepNextStates[_state];
                        }
                    }
                    else
                    {
                        EncodeBit(_isRep, _state, 0);
                        _state = kMatchNextStates[_state];
                        LenEncode(_lenEncoder, len - kMatchMinLen, posState, !_fastMode);
                        pos -= kNumRepDistances;
                        uint posSlot = GetPosSlot(pos);
                        BitTreeEncode(_posSlotEncoder, (int)(GetLenToPosState(len) << kNumPosSlotBits), kNumPosSlotBits, posSlot);

                        if (posSlot >= kStartPosModelIndex)
                        {
                            int footerBits = (int)((posSlot >> 1) - 1);
                            uint baseVal = (2 | (posSlot & 1)) << footerBits;
                            uint posReduced = pos - baseVal;

                            if (posSlot < kEndPosModelIndex)
                                BitTreeReverseEncode(_posEncoders, (int)(baseVal - posSlot - 1), footerBits, posReduced);
                            else
                            {
                                EncodeDirectBits(posReduced >> kNumAlignBits, footerBits - kNumAlignBits);
                                BitTreeReverseEncode(_posAlignEncoder, 0, kNumAlignBits, posReduced & kAlignMask);
                                _alignPriceCount++;
                            }
                        }
                        _repDistances[3] = _repDistances[2];
                        _repDistances[2] = _repDistances[1];
                        _repDistances[1] = _repDistances[0];
                        _repDistances[0] = pos;
                        _matchPriceCount++;
                    }
                    _previousByte = MfIndexByte((int)(len - 1) - (int)_additionalOffset);
                }
                _additionalOffset -= len;
                nowPos32 += len;
                if (_additionalOffset == 0)
                {
                    if (!_fastMode)
                    {
                        if (_matchPriceCount >= (1 << 7))
                            FillDistancesPrices();
                        if (_alignPriceCount >= kAlignTableSize)
                            FillAlignPrices();
                    }
                    if (MfAvailable == 0)
                        return Flush();
                }
            }
        }

        private byte[] Flush()
        {
            // No end marker: the exe never asks for one.
            FlushData();
            byte[] result = new byte[_outPos];
            Buffer.BlockCopy(_out, 0, result, 0, _outPos);
            return result;
        }
    }
}
