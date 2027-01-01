using CustomLogger;
using System;
using System.Security.Cryptography;

namespace HomeTools.SDAT
{
    public class CryptUtils
    {
        public static int ENCRYPT_MODE = 1;
        public static int DECRYPT_MODE = 2;

        public static void Fail(string a)
        {
            LoggerAccessor.LogError($"[CryptUtils] - Failed with error {a}");
        }

        public static void AesecbEncrypt(
          byte[] key,
          byte[] i,
          int inOffset,
          byte[] o,
          int outOffset,
          int len)
        {
            CipherMode mode = CipherMode.ECB;
            PaddingMode padding = PaddingMode.None;
            int encryptMode = ENCRYPT_MODE;
            Crypto(key, mode, padding, null, encryptMode, i, inOffset, len, o, outOffset);
        }

        public static void AescbcDecrypt(
          byte[] key,
          byte[] iv,
          byte[] i,
          int inOffset,
          byte[] o,
          int outOffset,
          int len)
        {
            CipherMode mode = CipherMode.CBC;
            PaddingMode padding = PaddingMode.None;
            int decryptMode = DECRYPT_MODE;
            Crypto(key, mode, padding, iv, decryptMode, i, inOffset, len, o, outOffset);
        }

        private static void Crypto(
          byte[] key,
          CipherMode mode,
          PaddingMode padding,
          byte[] iv,
          int opMode,
          byte[] i,
          int inOffset,
          int len,
          byte[] o,
          int outOffset)
        {
            try
            {
                Aes rijndaelManaged = Aes.Create();
                rijndaelManaged.Padding = padding;
                rijndaelManaged.Mode = mode;
                rijndaelManaged.KeySize = 128;
                rijndaelManaged.BlockSize = 128;
                rijndaelManaged.Key = key;
                if (iv != null)
                    rijndaelManaged.IV = iv;
                byte[] src = null;
                if (opMode == DECRYPT_MODE)
                    src = rijndaelManaged.CreateDecryptor().TransformFinalBlock(i, inOffset, len);
                else if (opMode == ENCRYPT_MODE)
                    src = rijndaelManaged.CreateEncryptor().TransformFinalBlock(i, inOffset, len);
                else
                    Fail("NOT SUPPORTED OPMODE");
                ConversionUtils.Arraycopy(src, 0, o, outOffset, len);
            }
            catch (Exception ex)
            {
                Fail(ex.Message);
            }
        }

        public static void XOR(byte[] output, byte[] inputA, byte[] inputB)
        {
            for (int index = 0; index < inputA.Length; ++index)
                output[index] = (byte)(inputA[index] ^ (uint)inputB[index]);
        }
    }
}
