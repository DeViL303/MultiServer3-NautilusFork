using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace HomeTools.SDAT
{
    /// <summary>
    /// Native replacement for make_npdata.exe v1.3.4 (Hykem, GPLv3: https://github.com/Sorvigolova/make_npdata),
    /// the PS3 EDAT/SDAT encrypter/decrypter, for its -e (encrypt) and -d (decrypt) modes.
    /// <para>
    /// Encryption gives the exe's bytes exactly, including its "random" fields: the exe fills the NPD digest and
    /// the two ECDSA signature fields from the MSVC rand() reseeded with time(0) for every fill, so they depend only
    /// on the second the file is made. Pass the same <c>unixTime</c> to get the same file; leave it out for now.
    /// </para>
    /// </summary>
    public static class MakeNpData
    {
        public const uint SDAT_FLAG = 0x01000000;
        public const uint EDAT_COMPRESSED_FLAG = 0x00000001;
        public const uint EDAT_FLAG_0x02 = 0x00000002;
        public const uint EDAT_ENCRYPTED_KEY_FLAG = 0x00000008;
        public const uint EDAT_FLAG_0x10 = 0x00000010;
        public const uint EDAT_FLAG_0x20 = 0x00000020;
        public const uint EDAT_DEBUG_DATA_FLAG = 0x80000000;

        private static readonly byte[] SDAT_KEY = { 0x0D, 0x65, 0x5E, 0xF8, 0xE6, 0x74, 0xA9, 0x8A, 0xB8, 0x50, 0x5C, 0xFA, 0x7D, 0x01, 0x29, 0x33 };
        private static readonly byte[] EDAT_KEY_0 = { 0xBE, 0x95, 0x9C, 0xA8, 0x30, 0x8D, 0xEF, 0xA2, 0xE5, 0xE1, 0x80, 0xC6, 0x37, 0x12, 0xA9, 0xAE };
        private static readonly byte[] EDAT_HASH_0 = { 0xEF, 0xFE, 0x5B, 0xD1, 0x65, 0x2E, 0xEB, 0xC1, 0x19, 0x18, 0xCF, 0x7C, 0x04, 0xD4, 0xF0, 0x11 };
        private static readonly byte[] EDAT_KEY_1 = { 0x4C, 0xA9, 0xC1, 0x4B, 0x01, 0xC9, 0x53, 0x09, 0x96, 0x9B, 0xEC, 0x68, 0xAA, 0x0B, 0xC0, 0x81 };
        private static readonly byte[] EDAT_HASH_1 = { 0x3D, 0x92, 0x69, 0x9B, 0x70, 0x5B, 0x07, 0x38, 0x54, 0xD8, 0xFC, 0xC6, 0xC7, 0x67, 0x27, 0x47 };
        private static readonly byte[] EDAT_IV = new byte[16];

        public static readonly byte[] NPDRM_PSP_KEY_1 = { 0x2A, 0x6A, 0xFB, 0xCF, 0x43, 0xD1, 0x57, 0x9F, 0x7D, 0x73, 0x87, 0x41, 0xA1, 0x3B, 0xD4, 0x2E };
        public static readonly byte[] NPDRM_PSP_KEY_2 = { 0x0D, 0xB8, 0x57, 0x32, 0x36, 0x6C, 0xD7, 0x34, 0xFC, 0x87, 0x9E, 0x74, 0x33, 0x43, 0xBB, 0x4F };
        public static readonly byte[] NPDRM_PSX_KEY = { 0x52, 0xC0, 0xB5, 0xCA, 0x76, 0xD6, 0x13, 0x4B, 0xB4, 0x5F, 0xC6, 0x6C, 0xA6, 0x37, 0xF2, 0xC1 };
        public static readonly byte[] NPDRM_KLIC_KEY = { 0xF2, 0xFB, 0xCA, 0x7A, 0x75, 0xB0, 0x4E, 0xDC, 0x13, 0x90, 0x63, 0x8C, 0xCD, 0xFD, 0xD1, 0xEE };
        public static readonly byte[] NPDRM_OMAC_KEY_1 = { 0x72, 0xF9, 0x90, 0x78, 0x8F, 0x9C, 0xFF, 0x74, 0x57, 0x25, 0xF0, 0x8E, 0x4C, 0x12, 0x83, 0x87 };
        public static readonly byte[] NPDRM_OMAC_KEY_2 = { 0x6B, 0xA5, 0x29, 0x76, 0xEF, 0xDA, 0x16, 0xEF, 0x3C, 0x33, 0x9F, 0xB2, 0x97, 0x1E, 0x25, 0x6B };
        public static readonly byte[] NPDRM_OMAC_KEY_3 = { 0x9B, 0x51, 0x5F, 0xEA, 0xCF, 0x75, 0x06, 0x49, 0x81, 0xAA, 0x60, 0x4D, 0x91, 0xA5, 0x4E, 0x97 };

        private static readonly byte[] RAP_KEY = { 0x86, 0x9F, 0x77, 0x45, 0xC1, 0x3F, 0xD8, 0x90, 0xCC, 0xF2, 0x91, 0x88, 0xE3, 0xCC, 0x3E, 0xDF };
        private static readonly byte[] RAP_PBOX = { 0x0C, 0x03, 0x06, 0x04, 0x01, 0x0B, 0x0F, 0x08, 0x02, 0x07, 0x00, 0x05, 0x0A, 0x0E, 0x0D, 0x09 };
        private static readonly byte[] RAP_E1 = { 0xA9, 0x3E, 0x1F, 0xD6, 0x7C, 0x55, 0xA3, 0x29, 0xB7, 0x5F, 0xDD, 0xA6, 0x2A, 0x95, 0xC7, 0xA5 };
        private static readonly byte[] RAP_E2 = { 0x67, 0xD4, 0x5D, 0xA3, 0x29, 0x6D, 0x00, 0x6A, 0x4E, 0x7C, 0x53, 0x7B, 0xF5, 0x53, 0x8C, 0x74 };

        /// <summary>The exe's &lt;klic&gt; argument values 0 to 7 (8, a custom klic, is passed as bytes instead).</summary>
        public static byte[] KlicForMode(int mode)
        {
            switch (mode)
            {
                case 0: return new byte[16];
                case 1: return (byte[])NPDRM_OMAC_KEY_1.Clone();
                case 2: return (byte[])NPDRM_OMAC_KEY_2.Clone();
                case 3: return (byte[])NPDRM_OMAC_KEY_3.Clone();
                case 4: return (byte[])NPDRM_KLIC_KEY.Clone();
                case 5: return (byte[])NPDRM_PSX_KEY.Clone();
                case 6: return (byte[])NPDRM_PSP_KEY_1.Clone();
                case 7: return (byte[])NPDRM_PSP_KEY_2.Clone();
                default: throw new ArgumentOutOfRangeException(nameof(mode), "Invalid klic mode!");
            }
        }

        // ------------------------------------------------------------------ public API

        /// <summary>
        /// "make_npdata -e input output format data version compress block license type cID klic rap" as bytes.
        /// <paramref name="outputFileName"/> is the output path as the exe was given it: its file name goes into the
        /// NPD title hash. For SDAT (<paramref name="isEdat"/> false) and for debug data the licence, type, content
        /// id, klic and RIF key are ignored, as in the exe. Returns null with <paramref name="error"/> on failure.
        /// </summary>
        public static byte[] Encrypt(byte[] input, string outputFileName, bool isEdat, bool isFinalized, int version,
            bool useCompression, int blockKB, out string error, int license = 0, int type = 0, string contentId = null,
            byte[] devklic = null, byte[] rifkey = null, long? unixTime = null)
        {
            error = null;
            if (input == null)
                throw new ArgumentNullException(nameof(input));
            if (version < 1 || version > 4 || (blockKB != 1 && blockKB != 2 && blockKB != 4 && blockKB != 8 && blockKB != 16 && blockKB != 32))
            {
                error = "ERROR: Invalid parameters!";
                return null;
            }
            byte[] cid = new byte[0x30];
            byte[] klic = new byte[16];
            byte[] rif = new byte[16];
            if (isEdat && isFinalized)
            {
                if (license > 3 || license < 1)
                {
                    error = "ERROR: Invalid finalized EDAT parameters!";
                    return null;
                }
                if (contentId != null)
                {
                    byte[] c = Encoding.ASCII.GetBytes(contentId);
                    Buffer.BlockCopy(c, 0, cid, 0, Math.Min(c.Length, 0x30));
                }
                if (devklic != null)
                    Buffer.BlockCopy(devklic, 0, klic, 0, 16);
                if (rifkey != null)
                    Buffer.BlockCopy(rifkey, 0, rif, 0, 16);
            }
            else
            {
                license = 0;
                type = 0;
            }
            uint seed = (uint)(unixTime ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            return PackData(input, outputFileName ?? string.Empty, cid, klic, rif, version, license, type, blockKB,
                useCompression, isEdat, isFinalized, seed, out error);
        }

        /// <summary>
        /// A finalized SDAT of NPD version 2 ("SDATA 2.4.0.W"), 3 ("SDATA 3.3.0.W") or 4 ("SDATA 4.0.0.W") with no
        /// compression flag, laid out as Sony's own SDATs: version 2 with 32 KB blocks and flags 0x0100000C, versions
        /// 3 and 4 with 16 KB blocks and flags 0x0100003C (checked against retail Home SDATs of versions 2 and 4). Instead of the current time, the "random" fields are seeded from the SHA1 of the input, so the
        /// same input and file name always give the same SDAT.
        /// </summary>
        public static byte[] EncryptSdatReproducible(byte[] input, string outputFileName, int version, out string error)
        {
            byte[] sha1;
            using (SHA1 s = SHA1.Create())
                sha1 = s.ComputeHash(input);
            uint seed = (uint)(sha1[0] << 24 | sha1[1] << 16 | sha1[2] << 8 | sha1[3]);
            int blockKB = version == 2 ? 32 : 16;
            return Encrypt(input, outputFileName, false, true, version, false, blockKB, out error, unixTime: seed);
        }

        /// <summary>
        /// The call Nautilus made: "make_npdata -e in out 0 1 version 1 4 3 00 "" 0", a finalized SDAT of the given
        /// NPD version with the compression flag and 4 KB blocks. Writes <paramref name="outputPath"/>.
        /// </summary>
        public static bool EncryptSdatFile(string inputPath, string outputPath, int version, out string error, long? unixTime = null)
        {
            byte[] input;
            try
            {
                input = File.ReadAllBytes(inputPath);
            }
            catch (Exception)
            {
                error = "ERROR: Please check your input file!";
                return false;
            }
            byte[] output = Encrypt(input, outputPath, false, true, version, true, 4, out error, unixTime: unixTime);
            if (output == null)
                return false;
            File.WriteAllBytes(outputPath, output);
            return true;
        }

        /// <summary>
        /// "make_npdata -d input output klic rap" as bytes. <paramref name="inputFileName"/> is the input path as
        /// the exe was given it (an EDAT's title hash is checked against its file name). Returns null with
        /// <paramref name="error"/> when the exe would fail (and delete its output).
        /// </summary>
        public static byte[] Decrypt(byte[] input, string inputFileName, out string error, byte[] devklic = null, byte[] rifkey = null)
        {
            error = null;
            byte[] klic = new byte[16];
            byte[] rif = new byte[16];
            if (devklic != null)
                Buffer.BlockCopy(devklic, 0, klic, 0, 16);
            if (rifkey != null)
                Buffer.BlockCopy(rifkey, 0, rif, 0, 16);
            MemoryStream output = new MemoryStream();
            if (!ExtractData(input, output, inputFileName ?? string.Empty, klic, rif, out error))
                return null;
            return output.ToArray();
        }

        /// <summary>"make_npdata -d in out 0": decrypts an SDAT (or a free EDAT) to <paramref name="outputPath"/>.</summary>
        public static bool DecryptFile(string inputPath, string outputPath, out string error, byte[] devklic = null, byte[] rifkey = null)
        {
            byte[] input;
            try
            {
                input = File.ReadAllBytes(inputPath);
            }
            catch (Exception)
            {
                error = "ERROR: Please check your input file!";
                return false;
            }
            byte[] output = Decrypt(input, inputPath, out error, devklic, rifkey);
            if (output == null)
                return false;
            File.WriteAllBytes(outputPath, output);
            return true;
        }

        /// <summary>rap2rifkey: the RIF key the exe derives from a 16-byte RAP file.</summary>
        public static byte[] GetRifKey(byte[] rap)
        {
            byte[] key = AesCbcDecrypt(RAP_KEY, new byte[16], rap, 0, 16);
            for (int round = 0; round < 5; ++round)
            {
                for (int i = 0; i < 16; ++i)
                {
                    int p = RAP_PBOX[i];
                    key[p] ^= RAP_E1[p];
                }
                for (int i = 15; i >= 1; --i)
                {
                    int p = RAP_PBOX[i];
                    int pp = RAP_PBOX[i - 1];
                    key[p] ^= key[pp];
                }
                int o = 0;
                for (int i = 0; i < 16; ++i)
                {
                    int p = RAP_PBOX[i];
                    byte kc = (byte)(key[p] - o);
                    byte ec2 = RAP_E2[p];
                    if (o != 1 || kc != 0xFF)
                    {
                        o = kc < ec2 ? 1 : 0;
                        key[p] = (byte)(kc - ec2);
                    }
                    else if (kc == 0xFF)
                        key[p] = (byte)(kc - ec2);
                    else
                        key[p] = kc;
                }
            }
            return key;
        }

        // ------------------------------------------------------------------ crypto primitives

        private static byte[] AesCbcDecrypt(byte[] key, byte[] iv, byte[] data, int offset, int length)
        {
            using (Aes aes = Aes.Create())
            {
                aes.Key = key;
                return aes.DecryptCbc(new ReadOnlySpan<byte>(data, offset, length), iv, PaddingMode.None);
            }
        }

        private static byte[] AesCbcEncrypt(byte[] key, byte[] iv, byte[] data, int offset, int length)
        {
            using (Aes aes = Aes.Create())
            {
                aes.Key = key;
                return aes.EncryptCbc(new ReadOnlySpan<byte>(data, offset, length), iv, PaddingMode.None);
            }
        }

        private static byte[] AesEcbEncrypt(byte[] key, byte[] block)
        {
            using (Aes aes = Aes.Create())
            {
                aes.Key = key;
                return aes.EncryptEcb(block, PaddingMode.None);
            }
        }

        // AES-CMAC (RFC 4493), as the exe's aes_cmac.
        private static byte[] Cmac(byte[] key, byte[] data, int offset, int length)
        {
            using (Aes aes = Aes.Create())
            {
                aes.Key = key;
                byte[] L = aes.EncryptEcb(new byte[16], PaddingMode.None);
                byte[] k1 = ShiftXor(L);
                byte[] k2 = ShiftXor(k1);
                int n = (length + 15) / 16;
                bool complete;
                if (n == 0)
                {
                    n = 1;
                    complete = false;
                }
                else
                    complete = (length % 16) == 0;
                byte[] last = new byte[16];
                int lastStart = offset + 16 * (n - 1);
                if (complete)
                {
                    for (int i = 0; i < 16; i++)
                        last[i] = (byte)(data[lastStart + i] ^ k1[i]);
                }
                else
                {
                    int rem = length % 16;
                    for (int i = 0; i < 16; i++)
                    {
                        byte pad = i < rem ? data[lastStart + i] : (i == rem ? (byte)0x80 : (byte)0);
                        last[i] = (byte)(pad ^ k2[i]);
                    }
                }
                byte[] x = new byte[16];
                byte[] y = new byte[16];
                for (int b = 0; b < n - 1; b++)
                {
                    for (int i = 0; i < 16; i++)
                        y[i] = (byte)(x[i] ^ data[offset + 16 * b + i]);
                    x = aes.EncryptEcb(y, PaddingMode.None);
                }
                for (int i = 0; i < 16; i++)
                    y[i] = (byte)(x[i] ^ last[i]);
                return aes.EncryptEcb(y, PaddingMode.None);
            }
        }

        private static byte[] ShiftXor(byte[] input)
        {
            byte[] output = new byte[16];
            int overflow = 0;
            for (int i = 15; i >= 0; i--)
            {
                output[i] = (byte)((input[i] << 1) | overflow);
                overflow = (input[i] & 0x80) != 0 ? 1 : 0;
            }
            if ((input[0] & 0x80) != 0)
                output[15] ^= 0x87;
            return output;
        }

        private static byte[] HmacSha1(byte[] key, byte[] data, int offset, int length)
        {
            using (HMACSHA1 h = new HMACSHA1(key))
                return h.ComputeHash(data, offset, length);
        }

        // The exe's prng(): srand(time(0)) then rand() & 0xFF per byte, with the MSVC rand().
        private static byte[] Prng(uint seed, int size)
        {
            byte[] b = new byte[size];
            uint state = seed;
            for (int i = 0; i < size; i++)
            {
                state = unchecked(state * 214013u + 2531011u);
                b[i] = (byte)(((state >> 16) & 0x7FFF) & 0xFF);
            }
            return b;
        }

        // ------------------------------------------------------------------ key and hash setup (generate_key / generate_hash)

        private static void GenerateKey(int cryptoMode, bool v4, byte[] keyFinal, byte[] ivFinal, byte[] key, byte[] iv)
        {
            switch (cryptoMode & unchecked((int)0xF0000000))
            {
                case 0x10000000:
                    Buffer.BlockCopy(AesCbcDecrypt(v4 ? EDAT_KEY_1 : EDAT_KEY_0, EDAT_IV, key, 0, 16), 0, keyFinal, 0, 16);
                    Buffer.BlockCopy(iv, 0, ivFinal, 0, 16);
                    break;
                case 0x20000000:
                    Buffer.BlockCopy(v4 ? EDAT_KEY_1 : EDAT_KEY_0, 0, keyFinal, 0, 16);
                    Buffer.BlockCopy(EDAT_IV, 0, ivFinal, 0, 16);
                    break;
                case 0x00000000:
                    Buffer.BlockCopy(key, 0, keyFinal, 0, 16);
                    Buffer.BlockCopy(iv, 0, ivFinal, 0, 16);
                    break;
            }
        }

        private static void GenerateHash(int hashMode, bool v4, byte[] hashFinal, byte[] hash)
        {
            switch (hashMode & unchecked((int)0xF0000000))
            {
                case 0x10000000:
                    Buffer.BlockCopy(AesCbcDecrypt(v4 ? EDAT_KEY_1 : EDAT_KEY_0, EDAT_IV, hash, 0, 16), 0, hashFinal, 0, 16);
                    break;
                case 0x20000000:
                    Buffer.BlockCopy(v4 ? EDAT_HASH_1 : EDAT_HASH_0, 0, hashFinal, 0, 16);
                    break;
                case 0x00000000:
                    Buffer.BlockCopy(hash, 0, hashFinal, 0, 16);
                    break;
            }
        }

        // decrypt(): returns false when the crypto or hash mode is unknown or the hash does not match.
        private static bool DecryptBlock(int hashMode, int cryptoMode, bool v4, byte[] input, byte[] output, int length,
            byte[] key, byte[] iv, byte[] hash, byte[] testHash)
        {
            byte[] keyFinal = new byte[16];
            byte[] ivFinal = new byte[16];
            byte[] hashFinal10 = new byte[16];
            byte[] hashFinal14 = new byte[20];
            GenerateKey(cryptoMode, v4, keyFinal, ivFinal, key, iv);
            if ((hashMode & 0xFF) == 0x01)
                GenerateHash(hashMode, v4, hashFinal14, hash);
            else
                GenerateHash(hashMode, v4, hashFinal10, hash);

            if ((cryptoMode & 0xFF) == 0x01)
                Buffer.BlockCopy(input, 0, output, 0, length);
            else if ((cryptoMode & 0xFF) == 0x02)
            {
                if (length % 16 == 0)
                    Buffer.BlockCopy(AesCbcDecrypt(keyFinal, ivFinal, input, 0, length), 0, output, 0, length);
            }
            else
                return false;

            byte[] computed;
            int hashLen;
            if ((hashMode & 0xFF) == 0x01)
            {
                computed = HmacSha1(hashFinal14, input, 0, length);
                hashLen = 0x14;
            }
            else if ((hashMode & 0xFF) == 0x02)
            {
                computed = Cmac(hashFinal10, input, 0, length);
                hashLen = 0x10;
            }
            else if ((hashMode & 0xFF) == 0x04)
            {
                computed = HmacSha1(hashFinal10, input, 0, length);
                hashLen = 0x10;
            }
            else
                return false;
            for (int i = 0; i < hashLen; i++)
                if (computed[i] != testHash[i])
                    return false;
            return true;
        }

        // encrypt(): writes the (encrypted) data to output and the forged hash to testHash.
        private static bool EncryptBlock(int hashMode, int cryptoMode, bool v4, byte[] input, byte[] output, int length,
            byte[] key, byte[] iv, byte[] hash, byte[] testHash)
        {
            byte[] keyFinal = new byte[16];
            byte[] ivFinal = new byte[16];
            byte[] hashFinal10 = new byte[16];
            byte[] hashFinal14 = new byte[20];
            GenerateKey(cryptoMode, v4, keyFinal, ivFinal, key, iv);
            if ((hashMode & 0xFF) == 0x01)
                GenerateHash(hashMode, v4, hashFinal14, hash);
            else
                GenerateHash(hashMode, v4, hashFinal10, hash);

            if ((cryptoMode & 0xFF) == 0x01)
                Buffer.BlockCopy(input, 0, output, 0, length);
            else if ((cryptoMode & 0xFF) == 0x02)
            {
                if (length % 16 == 0)
                    Buffer.BlockCopy(AesCbcEncrypt(keyFinal, ivFinal, input, 0, length), 0, output, 0, length);
            }
            else
                return false;

            byte[] h;
            if ((hashMode & 0xFF) == 0x01)
                h = HmacSha1(hashFinal14, output, 0, length);
            else if ((hashMode & 0xFF) == 0x02)
                h = Cmac(hashFinal10, output, 0, length);
            else if ((hashMode & 0xFF) == 0x04)
                h = HmacSha1(hashFinal10, output, 0, length);
            else
                return false;
            Buffer.BlockCopy(h, 0, testHash, 0, h.Length);
            return true;
        }

        private static byte[] DecSection(byte[] m)
        {
            byte[] d = new byte[16];
            d[0x00] = (byte)(m[0xC] ^ m[0x8] ^ m[0x10]);
            d[0x01] = (byte)(m[0xD] ^ m[0x9] ^ m[0x11]);
            d[0x02] = (byte)(m[0xE] ^ m[0xA] ^ m[0x12]);
            d[0x03] = (byte)(m[0xF] ^ m[0xB] ^ m[0x13]);
            d[0x04] = (byte)(m[0x4] ^ m[0x8] ^ m[0x14]);
            d[0x05] = (byte)(m[0x5] ^ m[0x9] ^ m[0x15]);
            d[0x06] = (byte)(m[0x6] ^ m[0xA] ^ m[0x16]);
            d[0x07] = (byte)(m[0x7] ^ m[0xB] ^ m[0x17]);
            d[0x08] = (byte)(m[0xC] ^ m[0x0] ^ m[0x18]);
            d[0x09] = (byte)(m[0xD] ^ m[0x1] ^ m[0x19]);
            d[0x0A] = (byte)(m[0xE] ^ m[0x2] ^ m[0x1A]);
            d[0x0B] = (byte)(m[0xF] ^ m[0x3] ^ m[0x1B]);
            d[0x0C] = (byte)(m[0x4] ^ m[0x0] ^ m[0x1C]);
            d[0x0D] = (byte)(m[0x5] ^ m[0x1] ^ m[0x1D]);
            d[0x0E] = (byte)(m[0x6] ^ m[0x2] ^ m[0x1E]);
            d[0x0F] = (byte)(m[0x7] ^ m[0x3] ^ m[0x1F]);
            return d;
        }

        private sealed class Npd
        {
            public int Version, License, Type;
            public byte[] ContentId = new byte[0x30];
            public byte[] Digest = new byte[16];
            public byte[] TitleHash = new byte[16];
            public byte[] DevHash = new byte[16];
            public ulong Unk1, Unk2;

            // The first 0x60 bytes of the header, big-endian (what the dev hash covers).
            public byte[] First60()
            {
                byte[] d = new byte[0x60];
                d[0] = 0x4E; d[1] = 0x50; d[2] = 0x44; d[3] = 0x00;
                PutBE32(d, 4, (uint)Version);
                PutBE32(d, 8, (uint)License);
                PutBE32(d, 12, (uint)Type);
                Buffer.BlockCopy(ContentId, 0, d, 0x10, 0x30);
                Buffer.BlockCopy(Digest, 0, d, 0x40, 0x10);
                Buffer.BlockCopy(TitleHash, 0, d, 0x50, 0x10);
                return d;
            }
        }

        private static byte[] GetBlockKey(int block, Npd npd)
        {
            byte[] k = new byte[16];
            if (npd.Version > 1)
                Buffer.BlockCopy(npd.DevHash, 0, k, 0, 12);
            k[0xC] = (byte)(block >> 24);
            k[0xD] = (byte)(block >> 16);
            k[0xE] = (byte)(block >> 8);
            k[0xF] = (byte)block;
            return k;
        }

        private static string ExtractFileName(string path)
        {
            int p = path.LastIndexOf('/');
            if (p < 0)
                p = path.LastIndexOf('\\');
            return p >= 0 ? path.Substring(p + 1) : path;
        }

        private static void PutBE32(byte[] b, int at, uint v)
        {
            b[at] = (byte)(v >> 24);
            b[at + 1] = (byte)(v >> 16);
            b[at + 2] = (byte)(v >> 8);
            b[at + 3] = (byte)v;
        }

        private static void PutBE64(byte[] b, int at, ulong v)
        {
            PutBE32(b, at, (uint)(v >> 32));
            PutBE32(b, at + 4, (uint)v);
        }

        private static uint BE32(byte[] b, int at) => (uint)(b[at] << 24 | b[at + 1] << 16 | b[at + 2] << 8 | b[at + 3]);
        private static ulong BE64(byte[] b, int at) => ((ulong)BE32(b, at) << 32) | BE32(b, at + 4);

        private static void CryptoModes(uint flags, out int cryptoMode, out int hashMode)
        {
            cryptoMode = (flags & EDAT_FLAG_0x02) == 0 ? 0x2 : 0x1;
            if ((flags & EDAT_FLAG_0x10) == 0)
                hashMode = 0x02;
            else if ((flags & EDAT_FLAG_0x20) == 0)
                hashMode = 0x04;
            else
                hashMode = 0x01;
            if ((flags & EDAT_ENCRYPTED_KEY_FLAG) != 0)
            {
                cryptoMode |= 0x10000000;
                hashMode |= 0x10000000;
            }
            if ((flags & EDAT_DEBUG_DATA_FLAG) != 0)
            {
                cryptoMode |= 0x01000000;
                hashMode |= 0x01000000;
            }
        }

        // ------------------------------------------------------------------ encryption (pack_data / encrypt_data / forge_data)

        // A growable output "file" with seek-and-write, like the exe's FILE* opened "wb+".
        private sealed class OutFile
        {
            public byte[] Buf = new byte[0x1000];
            public long Length;
            public long Pos;

            public void Seek(long pos) => Pos = pos;

            public void Write(byte[] data, int offset, int count)
            {
                long end = Pos + count;
                if (end > Buf.Length)
                {
                    long n = Buf.Length;
                    while (n < end)
                        n *= 2;
                    Array.Resize(ref Buf, (int)n);
                }
                Buffer.BlockCopy(data, offset, Buf, (int)Pos, count);
                Pos = end;
                if (end > Length)
                    Length = end;
            }

            public byte[] Read(long pos, int count)
            {
                byte[] r = new byte[count];
                long avail = Math.Max(0, Math.Min(count, Length - pos));
                if (avail > 0)
                    Buffer.BlockCopy(Buf, (int)pos, r, 0, (int)avail);
                return r;
            }

            public byte[] ToArray()
            {
                byte[] r = new byte[Length];
                Buffer.BlockCopy(Buf, 0, r, 0, (int)Length);
                return r;
            }
        }

        private static byte[] PackData(byte[] input, string outputFileName, byte[] contentId, byte[] devklic, byte[] rifkey,
            int version, int license, int type, int block, bool useCompression, bool isEdat, bool isFinalized, uint seed, out string error)
        {
            error = null;
            Npd npd = new Npd();
            byte[] fakeDigest = Prng(seed, 0x10);
            npd.Version = (version == 1 && !isFinalized) ? 0 : version;

            if (isFinalized)
            {
                npd.License = license;
                npd.Type = type;
                Buffer.BlockCopy(contentId, 0, npd.ContentId, 0, 0x30);
                Buffer.BlockCopy(fakeDigest, 0, npd.Digest, 0, 0x10);
                // forge_npd_title_hash: CMAC over content id + the output's file name.
                byte[] name = Encoding.Latin1.GetBytes(ExtractFileName(outputFileName));
                byte[] t = new byte[0x30 + name.Length];
                Buffer.BlockCopy(npd.ContentId, 0, t, 0, 0x30);
                Buffer.BlockCopy(name, 0, t, 0x30, name.Length);
                npd.TitleHash = Cmac(NPDRM_OMAC_KEY_3, t, 0, t.Length);
                // forge_npd_dev_hash: CMAC over the first 0x60 header bytes, keyed with klic ^ OMAC key 2.
                byte[] k = new byte[16];
                for (int i = 0; i < 16; i++)
                    k[i] = (byte)(devklic[i] ^ NPDRM_OMAC_KEY_2[i]);
                npd.DevHash = Cmac(k, npd.First60(), 0, 0x60);
            }

            uint flags;
            if (version == 1)
            {
                if (!isEdat)
                {
                    error = "ERROR: Invalid version for SDAT!";
                    return null;
                }
                flags = 0;
                if (useCompression) flags |= EDAT_COMPRESSED_FLAG;
                if (!isFinalized) flags |= EDAT_DEBUG_DATA_FLAG;
            }
            else if (version == 2)
            {
                flags = 0x0C;
                if (useCompression) flags |= EDAT_COMPRESSED_FLAG;
                if (!isEdat) flags |= SDAT_FLAG;
                if (!isFinalized) flags |= EDAT_DEBUG_DATA_FLAG;
            }
            else
            {
                flags = 0x3C;
                if (useCompression) flags = 0x0C | EDAT_COMPRESSED_FLAG;
                if (!isEdat) flags |= SDAT_FLAG;
                if (!isFinalized) flags |= EDAT_DEBUG_DATA_FLAG;
            }
            uint blockSize = (uint)block * 1024;
            ulong fileSize = (ulong)input.Length;

            byte[] key = new byte[16];
            if ((flags & SDAT_FLAG) == SDAT_FLAG)
            {
                for (int i = 0; i < 16; i++)
                    key[i] = (byte)(npd.DevHash[i] ^ SDAT_KEY[i]);
            }
            else
            {
                if ((npd.License & 0x3) == 0x3)
                    Buffer.BlockCopy(devklic, 0, key, 0, 16);
                else if ((npd.License & 0x2) == 0x2)
                {
                    Buffer.BlockCopy(rifkey, 0, key, 0, 16);
                    bool any = false;
                    for (int i = 0; i < 16; i++)
                        any |= key[i] != 0;
                    if (!any)
                    {
                        error = "ERROR: A valid RAP/RIF file is needed for this EDAT file!";
                        return null;
                    }
                }
                else if ((npd.License & 0x1) == 0x1)
                {
                    error = "ERROR: Network license not supported!";
                    return null;
                }
            }

            OutFile f = new OutFile();
            byte[] head = new byte[0x90];
            head[0] = 0x4E; head[1] = 0x50; head[2] = 0x44; head[3] = 0x00;
            PutBE32(head, 4, (uint)npd.Version);
            PutBE32(head, 8, (uint)npd.License);
            PutBE32(head, 12, (uint)npd.Type);
            Buffer.BlockCopy(npd.ContentId, 0, head, 0x10, 0x30);
            Buffer.BlockCopy(npd.Digest, 0, head, 0x40, 0x10);
            Buffer.BlockCopy(npd.TitleHash, 0, head, 0x50, 0x10);
            Buffer.BlockCopy(npd.DevHash, 0, head, 0x60, 0x10);
            PutBE64(head, 0x70, npd.Unk1);
            PutBE64(head, 0x78, npd.Unk2);
            PutBE32(head, 0x80, flags);
            PutBE32(head, 0x84, blockSize);
            PutBE64(head, 0x88, fileSize);
            f.Write(head, 0, 0x90);

            EncryptData(input, f, flags, blockSize, fileSize, npd, key, seed);

            if (isFinalized)
                ForgeData(key, flags, blockSize, fileSize, npd, f, seed);

            return f.ToArray();
        }

        private static readonly byte[][] Footers =
        {
            Encoding.ASCII.GetBytes("EDATA packager\0\0"),
            Encoding.ASCII.GetBytes("EDATA 2.4.0.W\0\0\0"),
            Encoding.ASCII.GetBytes("EDATA 3.3.0.W\0\0\0"),
            Encoding.ASCII.GetBytes("EDATA 4.0.0.W\0\0\0"),
            Encoding.ASCII.GetBytes("SDATA packager\0\0"),
            Encoding.ASCII.GetBytes("SDATA 2.4.0.W\0\0\0"),
            Encoding.ASCII.GetBytes("SDATA 3.3.0.W\0\0\0"),
            Encoding.ASCII.GetBytes("SDATA 4.0.0.W\0\0\0"),
        };

        private static void EncryptData(byte[] input, OutFile f, uint flags, uint blockSize, ulong fileSize, Npd npd, byte[] cryptKey, uint seed)
        {
            int blockNum = (int)((fileSize + blockSize - 1) / blockSize);
            const int metadataOffset = 0x100;
            byte[] emptyIv = new byte[16];
            CryptoModes(flags, out int cryptoMode, out int hashMode);

            for (int i = 0; i < blockNum; i++)
            {
                byte[] hashResult = new byte[0x14];
                long offset = (long)i * blockSize;
                int length = (int)blockSize;
                if (i == blockNum - 1 && (fileSize % blockSize) != 0)
                    length = (int)(fileSize % blockSize);
                int padLength = length;
                length = (padLength + 0xF) & ~0xF;

                byte[] encData = new byte[length];
                byte[] decData = new byte[length];
                Buffer.BlockCopy(input, (int)offset, decData, 0, padLength);

                byte[] bKey = GetBlockKey(i, npd);
                byte[] keyResult = AesEcbEncrypt(cryptKey, bKey);
                byte[] hash = (flags & EDAT_FLAG_0x10) != 0 ? AesEcbEncrypt(cryptKey, keyResult) : (byte[])keyResult.Clone();

                if ((flags & EDAT_DEBUG_DATA_FLAG) != 0)
                    Buffer.BlockCopy(decData, 0, encData, 0, length);
                else
                {
                    byte[] iv = npd.Version <= 1 ? emptyIv : npd.Digest;
                    EncryptBlock(hashMode, cryptoMode, npd.Version == 4, decData, encData, length, keyResult, iv, hash, hashResult);
                }

                if ((flags & EDAT_COMPRESSED_FLAG) != 0)
                {
                    ulong dataOffset = metadataOffset + (ulong)i * blockSize + (ulong)blockNum * 0x20;
                    byte[] decMetadata = new byte[0x20];
                    Buffer.BlockCopy(hashResult, 0, decMetadata, 0, 0x10);
                    PutBE64(decMetadata, 0x10, dataOffset);
                    PutBE32(decMetadata, 0x18, (uint)padLength);
                    PutBE32(decMetadata, 0x1C, 0); // compression end (the exe does not compress)
                    byte[] encMetadata = new byte[0x20];
                    if (npd.Version <= 1)
                        Buffer.BlockCopy(decMetadata, 0, encMetadata, 0, 0x20);
                    else
                    {
                        Buffer.BlockCopy(decMetadata, 0, encMetadata, 0, 0x10);
                        Buffer.BlockCopy(DecSection(decMetadata), 0, encMetadata, 0x10, 0x10);
                    }
                    if ((flags & EDAT_DEBUG_DATA_FLAG) == 0)
                    {
                        f.Seek(metadataOffset + (long)i * 0x20);
                        f.Write(encMetadata, 0, 0x20);
                    }
                    f.Seek((long)dataOffset);
                    f.Write(encData, 0, length);
                }
                else if ((flags & EDAT_FLAG_0x20) != 0)
                {
                    ulong dataOffset = metadataOffset + (ulong)i * blockSize + ((ulong)i + 1) * 0x20;
                    byte[] hashResult2 = Prng(seed, 0x10);
                    Buffer.BlockCopy(hashResult, 0x10, hashResult2, 0, 4);
                    byte[] metadata = new byte[0x20];
                    for (int j = 0; j < 0x10; j++)
                        metadata[j] = (byte)(hashResult[j] ^ hashResult2[j]);
                    Buffer.BlockCopy(hashResult2, 0, metadata, 0x10, 0x10);
                    if ((flags & EDAT_DEBUG_DATA_FLAG) == 0)
                    {
                        f.Seek(metadataOffset + (long)i * 0x20 + offset);
                        f.Write(metadata, 0, 0x20);
                    }
                    f.Seek((long)dataOffset);
                    f.Write(encData, 0, length);
                }
                else
                {
                    ulong dataOffset = metadataOffset + (ulong)i * blockSize + (ulong)blockNum * 0x10;
                    if ((flags & EDAT_DEBUG_DATA_FLAG) == 0)
                    {
                        f.Seek(metadataOffset + (long)i * 0x10);
                        f.Write(hashResult, 0, 0x10);
                    }
                    f.Seek((long)dataOffset);
                    f.Write(encData, 0, length);
                }
            }

            if (fileSize == 0)
                f.Seek(metadataOffset);

            int v = npd.Version <= 1 ? 0 : npd.Version - 1;
            byte[] footer = Footers[v + ((flags & SDAT_FLAG) == SDAT_FLAG ? 4 : 0)];
            f.Write(footer, 0, 0x10);
        }

        private static void ForgeData(byte[] key, uint flags, uint blockSize, ulong fileSize, Npd npd, OutFile f, uint seed)
        {
            int cryptoMode = 0x1;
            int hashMode = (flags & EDAT_ENCRYPTED_KEY_FLAG) == 0 ? 0x00000002 : 0x10000002;
            if ((flags & EDAT_DEBUG_DATA_FLAG) != 0)
                hashMode |= 0x01000000;
            byte[] headerKey = new byte[16];
            byte[] headerIv = new byte[16];

            int metadataSectionSize = ((flags & EDAT_COMPRESSED_FLAG) != 0 || (flags & EDAT_FLAG_0x20) != 0) ? 0x20 : 0x10;
            int blockNum = (int)((fileSize + blockSize - 1) / blockSize);
            const int metadataOffset = 0x100;
            int metadataSize = metadataSectionSize * blockNum;
            long sectionOffset = metadataOffset;
            byte[] metadata = new byte[metadataSize];
            int read = 0;
            while (read < metadataSize)
            {
                Buffer.BlockCopy(f.Read(sectionOffset, metadataSectionSize), 0, metadata, read, metadataSectionSize);
                read += metadataSectionSize;
                if ((flags & EDAT_FLAG_0x20) != 0)
                    sectionOffset += metadataSectionSize + blockSize;
                else
                    sectionOffset += metadataSectionSize;
            }

            bool v4 = npd.Version == 4;
            byte[] metadataHash = new byte[0x14];
            EncryptBlock(hashMode, cryptoMode, v4, metadata, new byte[metadataSize], metadataSize, headerKey, headerIv, key, metadataHash);
            f.Seek(0x90);
            f.Write(metadataHash, 0, 0x10);

            byte[] header = f.Read(0, 0xA0);
            byte[] headerHash = new byte[0x14];
            EncryptBlock(hashMode, cryptoMode, v4, header, new byte[0xA0], 0xA0, headerKey, headerIv, key, headerHash);
            f.Seek(0xA0);
            f.Write(headerHash, 0, 0x10);

            // ECDSA header and metadata signatures: random data, as in the exe.
            f.Seek(0xB0);
            f.Write(Prng(seed, 0x28), 0, 0x28);
            f.Seek(0xD8);
            f.Write(Prng(seed, 0x28), 0, 0x28);
        }

        // ------------------------------------------------------------------ decryption (extract_data / check_data / decrypt_data)

        private static bool ExtractData(byte[] input, MemoryStream output, string inputFileName, byte[] devklic, byte[] rifkey, out string error)
        {
            error = null;
            byte[] head = new byte[0x90];
            Buffer.BlockCopy(input, 0, head, 0, Math.Min(0x90, input.Length));
            if (head[0] != 0x4E || head[1] != 0x50 || head[2] != 0x44 || head[3] != 0x00)
            {
                error = "ERROR: File has invalid NPD header.";
                return false;
            }
            Npd npd = new Npd
            {
                Version = (int)BE32(head, 4),
                License = (int)BE32(head, 8),
                Type = (int)BE32(head, 12),
                Unk1 = BE64(head, 0x70),
                Unk2 = BE64(head, 0x78),
            };
            Buffer.BlockCopy(head, 0x10, npd.ContentId, 0, 0x30);
            Buffer.BlockCopy(head, 0x40, npd.Digest, 0, 0x10);
            Buffer.BlockCopy(head, 0x50, npd.TitleHash, 0, 0x10);
            Buffer.BlockCopy(head, 0x60, npd.DevHash, 0, 0x10);
            uint flags = BE32(head, 0x80);
            uint blockSize = BE32(head, 0x84);
            ulong fileSize = BE64(head, 0x88);

            byte[] key = new byte[16];
            if ((flags & SDAT_FLAG) == SDAT_FLAG)
            {
                for (int i = 0; i < 16; i++)
                    key[i] = (byte)(npd.DevHash[i] ^ SDAT_KEY[i]);
            }
            else
            {
                if (!ValidateNpdHashes(ExtractFileName(inputFileName), devklic, npd) && (flags & EDAT_DEBUG_DATA_FLAG) != EDAT_DEBUG_DATA_FLAG)
                {
                    error = "ERROR: NPD hash validation failed!";
                    return false;
                }
                if ((npd.License & 0x3) == 0x3)
                    Buffer.BlockCopy(devklic, 0, key, 0, 16);
                else if ((npd.License & 0x2) == 0x2 || (npd.License & 0x1) == 0x1)
                {
                    Buffer.BlockCopy(rifkey, 0, key, 0, 16);
                    bool any = false;
                    for (int i = 0; i < 16; i++)
                        any |= key[i] != 0;
                    if (!any)
                    {
                        error = "ERROR: A valid RAP/RIF file is needed for this EDAT file!";
                        return false;
                    }
                }
            }

            if (!CheckData(key, flags, blockSize, fileSize, npd, input, out error))
                return false;
            if (!DecryptData(input, output, flags, blockSize, fileSize, npd, key, out error))
                return false;
            return true;
        }

        private static bool ValidateNpdHashes(string fileName, byte[] klicensee, Npd npd)
        {
            byte[] name = Encoding.Latin1.GetBytes(fileName);
            byte[] t = new byte[0x30 + name.Length];
            Buffer.BlockCopy(npd.ContentId, 0, t, 0, 0x30);
            Buffer.BlockCopy(name, 0, t, 0x30, name.Length);
            bool titleOk = Equal16(Cmac(NPDRM_OMAC_KEY_3, t, 0, t.Length), npd.TitleHash);

            bool empty = true;
            for (int i = 0; i < 16; i++)
                empty &= klicensee[i] == 0;
            bool devOk;
            if (empty)
                devOk = true;
            else
            {
                byte[] k = new byte[16];
                for (int i = 0; i < 16; i++)
                    k[i] = (byte)(klicensee[i] ^ NPDRM_OMAC_KEY_2[i]);
                devOk = Equal16(Cmac(k, npd.First60(), 0, 0x60), npd.DevHash);
            }
            return titleOk && devOk;
        }

        private static bool Equal16(byte[] a, byte[] b)
        {
            for (int i = 0; i < 16; i++)
                if (a[i] != b[i])
                    return false;
            return true;
        }

        private static byte[] ReadAt(byte[] file, long offset, int count)
        {
            // fread past the end leaves the rest of the (zeroed) buffer as it was.
            byte[] r = new byte[count];
            if (offset < file.Length)
                Buffer.BlockCopy(file, (int)offset, r, 0, (int)Math.Min(count, file.Length - offset));
            return r;
        }

        private static bool CheckData(byte[] key, uint flags, uint blockSize, ulong fileSize, Npd npd, byte[] file, out string error)
        {
            error = null;
            if (npd.Version == 0 || npd.Version == 1)
            {
                if ((flags & 0x7EFFFFFE) != 0)
                {
                    error = "ERROR: Bad header flags!";
                    return false;
                }
            }
            else if (npd.Version == 2)
            {
                if ((flags & 0x7EFFFFE0) != 0)
                {
                    error = "ERROR: Bad header flags!";
                    return false;
                }
            }
            else if (npd.Version == 3 || npd.Version == 4)
            {
                if ((flags & 0x7EFFFFC0) != 0)
                {
                    error = "ERROR: Bad header flags!";
                    return false;
                }
            }
            else
            {
                error = "ERROR: Unknown version!";
                return false;
            }

            byte[] header = ReadAt(file, 0, 0xA0);
            byte[] headerHash = ReadAt(file, 0xA0, 0x10);
            int cryptoMode = 0x1;
            int hashMode = (flags & EDAT_ENCRYPTED_KEY_FLAG) == 0 ? 0x00000002 : 0x10000002;
            if ((flags & EDAT_DEBUG_DATA_FLAG) != 0)
                hashMode |= 0x01000000;

            if (!DecryptBlock(hashMode, cryptoMode, npd.Version == 4, header, new byte[0xA0], 0xA0, new byte[16], new byte[16], key, headerHash))
            {
                if ((flags & EDAT_DEBUG_DATA_FLAG) != EDAT_DEBUG_DATA_FLAG)
                {
                    error = "ERROR: RAP/RIF/KLIC key is invalid!";
                    return false;
                }
            }
            // The metadata hash and the ECDSA signatures are only reported by the exe, never fatal.
            return true;
        }

        private static bool DecryptData(byte[] file, MemoryStream output, uint flags, uint blockSize, ulong fileSize, Npd npd, byte[] cryptKey, out string error)
        {
            error = null;
            if (blockSize == 0)
            {
                error = "ERROR: Bad block size!";
                return false;
            }
            int blockNum = (int)((fileSize + blockSize - 1) / blockSize);
            int metadataSectionSize = ((flags & EDAT_COMPRESSED_FLAG) != 0 || (flags & EDAT_FLAG_0x20) != 0) ? 0x20 : 0x10;
            const int metadataOffset = 0x100;
            byte[] emptyIv = new byte[16];
            ulong remaining = fileSize;
            int length = 0;
            CryptoModes(flags, out int cryptoMode, out int hashMode);

            for (int i = 0; i < blockNum; i++)
            {
                byte[] hashResult = new byte[0x14];
                ulong offset;
                int compressionEnd = 0;
                if ((flags & EDAT_COMPRESSED_FLAG) != 0)
                {
                    long secOffset = metadataOffset + (long)i * metadataSectionSize;
                    byte[] metadata = ReadAt(file, secOffset, 0x20);
                    if (npd.Version <= 1)
                    {
                        offset = BE64(metadata, 0x10);
                        length = (int)BE32(metadata, 0x18);
                        compressionEnd = (int)BE32(metadata, 0x1C);
                    }
                    else
                    {
                        byte[] r = DecSection(metadata);
                        offset = BE64(r, 0);
                        length = (int)BE32(r, 8);
                        compressionEnd = (int)BE32(r, 12);
                    }
                    Buffer.BlockCopy(metadata, 0, hashResult, 0, 0x10);
                }
                else if ((flags & EDAT_FLAG_0x20) != 0)
                {
                    long secOffset = metadataOffset + (long)i * (metadataSectionSize + length);
                    byte[] metadata = ReadAt(file, secOffset, 0x20);
                    Buffer.BlockCopy(metadata, 0, hashResult, 0, 0x14);
                    for (int j = 0; j < 0x10; j++)
                        hashResult[j] = (byte)(metadata[j] ^ metadata[j + 0x10]);
                    offset = (ulong)secOffset + 0x20;
                    length = (int)blockSize;
                    if (i == blockNum - 1 && (fileSize % blockSize) != 0)
                        length = (int)(fileSize % blockSize);
                }
                else
                {
                    long secOffset = metadataOffset + (long)i * metadataSectionSize;
                    Buffer.BlockCopy(ReadAt(file, secOffset, 0x10), 0, hashResult, 0, 0x10);
                    offset = metadataOffset + (ulong)i * blockSize + (ulong)blockNum * (ulong)metadataSectionSize;
                    length = (int)blockSize;
                    if (i == blockNum - 1 && (fileSize % blockSize) != 0)
                        length = (int)(fileSize % blockSize);
                }

                int padLength = length;
                length = (padLength + 0xF) & ~0xF;
                if (length < 0)
                {
                    error = "Decryption failed!";
                    return false;
                }
                byte[] encData = ReadAt(file, (long)offset, length);
                byte[] decData = new byte[length];

                byte[] bKey = GetBlockKey(i, npd);
                byte[] keyResult = AesEcbEncrypt(cryptKey, bKey);
                byte[] hash = (flags & EDAT_FLAG_0x10) != 0 ? AesEcbEncrypt(cryptKey, keyResult) : (byte[])keyResult.Clone();

                if ((flags & EDAT_DEBUG_DATA_FLAG) != 0)
                    Buffer.BlockCopy(encData, 0, decData, 0, length);
                else
                {
                    byte[] iv = npd.Version <= 1 ? emptyIv : npd.Digest;
                    if (!DecryptBlock(hashMode, cryptoMode, npd.Version == 4, encData, decData, length, keyResult, iv, hash, hashResult))
                    {
                        error = $"Decryption failed! (block at offset 0x{offset:x} has an invalid hash)";
                        return false;
                    }
                }

                if ((flags & EDAT_COMPRESSED_FLAG) != 0 && compressionEnd != 0)
                {
                    int decompSize = (int)remaining;
                    byte[] decomp = new byte[decompSize];
                    int res = Decompress(decomp, decData, (uint)decompSize);
                    if (res > 0)
                        output.Write(decomp, 0, res);
                    remaining -= (ulong)(long)res;
                    if (remaining == 0 && res < 0)
                    {
                        error = "EDAT/SDAT decompression failed!";
                        return false;
                    }
                }
                else
                    output.Write(decData, 0, Math.Min(padLength, decData.Length));
            }
            return true;
        }

        // ------------------------------------------------------------------ the exe's LZ decompressor (lz.cpp)

        private sealed class LzState
        {
            public uint Range = 0xFFFFFFFF;
            public uint Code;
            public byte[] Src;
            public int Pos;
            public byte[] Tmp;
        }

        private static void DecodeRange(LzState s)
        {
            if ((s.Range >> 24) == 0)
            {
                s.Range <<= 8;
                s.Code = (s.Code << 8) + s.Src[s.Pos + 5];
                s.Pos++;
            }
        }

        private static int DecodeBit(LzState s, ref int index, bool useIndex, int c)
        {
            DecodeRange(s);
            uint val = (s.Range >> 8) * s.Tmp[c];
            s.Tmp[c] -= (byte)(s.Tmp[c] >> 3);
            if (useIndex)
                index <<= 1;
            if (s.Code < val)
            {
                s.Range = val;
                s.Tmp[c] += 31;
                if (useIndex)
                    index++;
                return 1;
            }
            s.Code -= val;
            s.Range -= val;
            return 0;
        }

        private static int DecodeNumber(LzState s, int ptr, int index, out int bitFlag)
        {
            int i = 1;
            if (index >= 3)
            {
                DecodeBit(s, ref i, true, ptr + 0x18);
                if (index >= 4)
                {
                    DecodeBit(s, ref i, true, ptr + 0x18);
                    if (index >= 5)
                    {
                        DecodeRange(s);
                        for (; index >= 5; index--)
                        {
                            i <<= 1;
                            s.Range >>= 1;
                            if (s.Code < s.Range)
                                i++;
                            else
                                s.Code -= s.Range;
                        }
                    }
                }
            }
            bitFlag = DecodeBit(s, ref i, true, ptr);
            if (index >= 1)
            {
                DecodeBit(s, ref i, true, ptr + 0x8);
                if (index >= 2)
                    DecodeBit(s, ref i, true, ptr + 0x10);
            }
            return i;
        }

        private static int DecodeWord(LzState s, int ptr, int index, out int bitFlag)
        {
            int i = 1;
            index /= 8;
            if (index >= 3)
            {
                DecodeBit(s, ref i, true, ptr + 4);
                if (index >= 4)
                {
                    DecodeBit(s, ref i, true, ptr + 4);
                    if (index >= 5)
                    {
                        DecodeRange(s);
                        for (; index >= 5; index--)
                        {
                            i <<= 1;
                            s.Range >>= 1;
                            if (s.Code < s.Range)
                                i++;
                            else
                                s.Code -= s.Range;
                        }
                    }
                }
            }
            bitFlag = DecodeBit(s, ref i, true, ptr);
            if (index >= 1)
            {
                DecodeBit(s, ref i, true, ptr + 1);
                if (index >= 2)
                    DecodeBit(s, ref i, true, ptr + 2);
            }
            return i;
        }

        /// <summary>The EDAT LZ decompressor; returns the bytes written or -1.</summary>
        public static int Decompress(byte[] output, byte[] input, uint size)
        {
            try
            {
                return DecompressCore(output, input, size);
            }
            catch (IndexOutOfRangeException)
            {
                return -1;
            }
        }

        private static int DecompressCore(byte[] output, byte[] input, uint size)
        {
            LzState s = new LzState { Src = input, Tmp = new byte[0xCC8] };
            int offset = 0;
            int bitFlag;
            int dataLength;
            int dataOffset;
            byte prev = 0;
            int start = 0;
            int end = (int)size;
            byte head = input[0];
            s.Code = (uint)(input[1] << 24 | input[2] << 16 | input[3] << 8 | input[4]);

            for (int i = 0; i < 0xCA8; i++)
                s.Tmp[i] = 0x80;
            int dummy = 0;
            for (;;)
            {
                int sect1 = offset + 0xB68;
                if (DecodeBit(s, ref dummy, false, sect1) == 0)
                {
                    if (offset > 0)
                        offset--;
                    if (start == end)
                        return start;
                    int sect = (((((start & 7) << 8) + prev) >> head) & 7) * 0xFF - 1;
                    int index = 1;
                    do
                    {
                        DecodeBit(s, ref index, true, sect + index);
                    }
                    while ((index >> 8) == 0);
                    output[start++] = (byte)index;
                }
                else
                {
                    int index = -1;
                    do
                    {
                        sect1 += 8;
                        bitFlag = DecodeBit(s, ref dummy, false, sect1);
                        index += bitFlag;
                    }
                    while (bitFlag != 0 && index < 6);

                    int bSize = 0x160;
                    int sect2 = index + 0x7F1;
                    if (index >= 0 || bitFlag != 0)
                    {
                        int sect = (index << 5) | (((start << index) & 3) << 3) | (offset & 7);
                        sect1 = 0xBA8 + sect;
                        dataLength = DecodeNumber(s, sect1, index, out bitFlag);
                        if (dataLength == 0xFF)
                            return start;
                    }
                    else
                        dataLength = 1;

                    if (dataLength <= 2)
                    {
                        sect2 += 0xF8;
                        bSize = 0x40;
                    }

                    int diff;
                    int shift = 1;
                    do
                    {
                        diff = (shift << 4) - bSize;
                        bitFlag = DecodeBit(s, ref shift, true, sect2 + (shift << 3));
                    }
                    while (diff < 0);

                    if (diff > 0 || bitFlag != 0)
                    {
                        if (bitFlag == 0)
                            diff -= 8;
                        int sect3 = 0x928 + diff;
                        dataOffset = DecodeWord(s, sect3, diff, out bitFlag);
                    }
                    else
                        dataOffset = 1;

                    int bufStart = start - dataOffset;
                    int bufEnd = start + dataLength + 1;
                    if (bufStart < 0)
                        return -1;
                    if (bufEnd > end)
                        return -1;
                    offset = ((bufEnd + 1) & 1) + 6;
                    do
                    {
                        output[start++] = output[bufStart++];
                    }
                    while (start < bufEnd);
                }
                prev = output[start - 1];
            }
        }
    }
}
