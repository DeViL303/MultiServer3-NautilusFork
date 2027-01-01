using CustomLogger;
using System;
using System.Buffers.Binary;
using System.Numerics;
using System.Security.Cryptography;

namespace HomeTools.Crypto
{
    /// <summary>
    /// The ciphers Home's files use: Blowfish (CDS files, old BARs), XTEA (SHARC entries) and AES (SHARC headers), all in counter mode.
    /// In that mode encrypting and decrypting are the same thing. A wrong key or IV is logged and gives null.
    /// </summary>
    public static class LIBSECURE
    {
        public static byte[] InitiateBlowfishBuffer(byte[] FileBytes, byte[] KeyBytes, byte[] m_iv) =>
            Fits("Blowfish", KeyBytes.Length == 32, m_iv, 8) ? Counter(FileBytes, m_iv, new Blowfish(KeyBytes).Encrypt) : null;

        public static byte[] InitiateXTEABuffer(byte[] FileBytes, byte[] KeyBytes, byte[] m_iv) =>
            Fits("XTEA", KeyBytes.Length == 16, m_iv, 8) ? Counter(FileBytes, m_iv, Xtea(KeyBytes)) : null;

        public static byte[] InitiateAESBuffer(byte[] FileBytes, byte[] KeyBytes, byte[] m_iv)
        {
            if (!Fits("AES", KeyBytes.Length >= 16, m_iv, 16)) return null;

            // the counter for each block, encrypted, is what the file is XORed with
            byte[] stream = new byte[(FileBytes.Length + 15) / 16 * 16], counter = (byte[])m_iv.Clone();
            for (int i = 0; i < stream.Length; i += 16)
            {
                counter.CopyTo(stream, i);
                ToolsImplementation.IncrementIVBytes(counter, 1);
            }
            using (Aes aes = Aes.Create())
            {
                aes.Key = KeyBytes;
                stream = aes.EncryptEcb(stream, PaddingMode.None);
            }

            byte[] result = new byte[FileBytes.Length];
            for (int i = 0; i < result.Length; i++) result[i] = (byte)(FileBytes[i] ^ stream[i]);
            return result;
        }

        /// <summary>One 8 byte block decrypted on its own: finds the IV when the start of the file is known (CDS brute force).</summary>
        public static byte[] DecryptBlowfishBlock(byte[] block, byte[] KeyBytes)
        {
            byte[] result = new byte[8];
            BinaryPrimitives.WriteUInt64BigEndian(result, new Blowfish(KeyBytes).Decrypt(BinaryPrimitives.ReadUInt64BigEndian(block)));
            return result;
        }

        private static bool Fits(string cipher, bool key, byte[] iv, int ivLength)
        {
            bool fits = key && iv != null && iv.Length == ivLength;
            if (!fits) LoggerAccessor.LogError($"[LIBSECURE] - {cipher} - Invalid {(key ? "IV" : "key")}!");
            return fits;
        }

        private static byte[] Counter(byte[] data, byte[] iv, Func<ulong, ulong> encrypt)
        {
            byte[] result = new byte[data.Length];
            ulong counter = BinaryPrimitives.ReadUInt64BigEndian(iv);
            int i = 0;
            for (; i + 8 <= data.Length; i += 8)
                BinaryPrimitives.WriteUInt64BigEndian(result.AsSpan(i), BinaryPrimitives.ReadUInt64BigEndian(data.AsSpan(i)) ^ encrypt(counter++));
            if (i < data.Length)
            {
                ulong last = encrypt(counter);
                for (int shift = 56; i < data.Length; i++, shift -= 8) result[i] = (byte)(data[i] ^ (byte)(last >> shift));
            }
            return result;
        }

        /// <summary>XTEA as Sony's libsecure has it: 16 rounds, and the bytes of key, IV and output the other way round in each word.</summary>
        private static Func<ulong, ulong> Xtea(byte[] key)
        {
            uint[] k = new uint[4];
            for (int i = 0; i < 4; i++) k[i] = BinaryPrimitives.ReadUInt32LittleEndian(key.AsSpan(i * 4));

            return block =>
            {
                uint a = BinaryPrimitives.ReverseEndianness((uint)(block >> 32)), b = BinaryPrimitives.ReverseEndianness((uint)block), sum = 0;
                for (int round = 0; round < 16; round++)
                {
                    a += ((b << 4 ^ b >> 5) + b) ^ (sum + k[sum & 3]);
                    sum += 0x9E3779B9;
                    b += ((a << 4 ^ a >> 5) + a) ^ (sum + k[sum >> 11 & 3]);
                }
                return (ulong)BinaryPrimitives.ReverseEndianness(a) << 32 | BinaryPrimitives.ReverseEndianness(b);
            };
        }

        private sealed class Blowfish
        {
            // Blowfish starts from the digits of pi: 18 words, then four tables of 256
            private static readonly uint[] Pi = PiDigits(18 + 4 * 256);

            private readonly uint[] _p = Pi.AsSpan(0, 18).ToArray(), _s = Pi.AsSpan(18).ToArray();

            public Blowfish(byte[] key)
            {
                for (int i = 0, k = 0; i < _p.Length; i++)
                {
                    uint word = 0;
                    for (int n = 0; n < 4; n++, k++) word = word << 8 | key[k % key.Length];
                    _p[i] ^= word;
                }
                ulong block = 0;
                foreach (uint[] table in new[] { _p, _s })
                {
                    for (int i = 0; i < table.Length; i += 2)
                    {
                        block = Encrypt(block);
                        table[i] = (uint)(block >> 32);
                        table[i + 1] = (uint)block;
                    }
                }
            }

            public ulong Encrypt(ulong block) => Run(block, 0, 1);
            public ulong Decrypt(ulong block) => Run(block, 17, -1);

            private ulong Run(ulong block, int at, int step)
            {
                uint[] p = _p, s = _s;
                uint a = (uint)(block >> 32), b = (uint)block;
                for (int round = 0; round < 16; round++, at += step)
                {
                    a ^= p[at];
                    b ^= ((s[a >> 24] + s[256 + (a >> 16 & 255)]) ^ s[512 + (a >> 8 & 255)]) + s[768 + (a & 255)];
                    (a, b) = (b, a);
                }
                return (ulong)(b ^ p[at + step]) << 32 | (a ^ p[at]);
            }

            /// <summary>The first words of pi after the point: 16 atan(1/5) - 4 atan(1/239).</summary>
            private static uint[] PiDigits(int words)
            {
                int bits = words * 32;
                const int spare = 64;
                BigInteger one = BigInteger.One << (bits + spare);

                BigInteger Atan(int x)
                {
                    BigInteger power = one / x, sum = power;
                    for (int n = 3, sign = -1; !power.IsZero; n += 2, sign = -sign)
                    {
                        power /= x * x;
                        sum += sign * (power / n);
                    }
                    return sum;
                }

                byte[] digits = ((16 * Atan(5) - 4 * Atan(239) - 3 * one) >> spare).ToByteArray(isUnsigned: true, isBigEndian: true);
                uint[] result = new uint[words];
                for (int i = 0; i < words; i++) result[i] = BinaryPrimitives.ReadUInt32BigEndian(digits.AsSpan(digits.Length - (words - i) * 4));
                return result;
            }
        }
    }
}
