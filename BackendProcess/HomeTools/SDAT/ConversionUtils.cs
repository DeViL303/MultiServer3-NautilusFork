using CustomLogger;
using System;
using System.Numerics;

namespace HomeTools.SDAT
{
    internal class ConversionUtils
    {

        public static BigInteger Be64(byte[] buffer, int initOffset)
        {
            BigInteger bigInteger = BigInteger.Zero;
            for (int index = initOffset; index < initOffset + 8; ++index)
                bigInteger = bigInteger * new BigInteger(256) + new BigInteger(buffer[index] & byte.MaxValue);
            return bigInteger;
        }

        public static long Be32(byte[] buffer, int initOffset)
        {
            long num = 0;
            for (int index = initOffset; index < initOffset + 4; ++index)
                num = num * 256L + (buffer[index] & byte.MaxValue);
            return num;
        }

        public static void Arraycopy(byte[] src, int srcPos, byte[] dest, long destPos, int length)
        {
            if (src != null)
                for (int index = 0; index < length; ++index)
                    dest[destPos + index] = src[srcPos + index];
        }

        public static byte[] ReverseByteWithSizeFIX(byte[] b)
        {
            byte[] numArray = b[b.Length - 1] != 0 ? new byte[b.Length] : new byte[b.Length - 1];
            for (int index = 0; index < numArray.Length; ++index)
                numArray[numArray.Length - 1 - index] = b[index];
            return numArray;
        }

        public static byte[] GetByteArray(string hexString) => DecodeHex(hexString.ToCharArray());

        public static byte[] DecodeHex(char[] data)
        {
            int length = data.Length;
            byte[] numArray = (length & 1) == 0 ? new byte[length >> 1] : throw new Exception("Odd number of characters.");
            int index1 = 0;
            int index2 = 0;
            while (index2 < length)
            {
                int num1 = ToDigit(data[index2], index2) << 4;
                int index3 = index2 + 1;
                int num2 = num1 | ToDigit(data[index3], index3);
                index2 = index3 + 1;
                numArray[index1] = (byte)(num2 & byte.MaxValue);
                ++index1;
            }
            return numArray;
        }

        private static int GetIntegerValue(char c, int radix)
        {
            int integerValue = -1;
            if (char.IsDigit(c))
                integerValue = c - 48;
            else if (char.IsLower(c))
                integerValue = c - 97 + 10;
            else if (char.IsUpper(c))
                integerValue = c - 65 + 10;
            if (integerValue >= radix)
                integerValue = -1;
            return integerValue;
        }

        protected static int ToDigit(char ch, int index)
        {
            int integerValue = GetIntegerValue(ch, 16);
            if (integerValue != -1)
                return integerValue;
            else
                LoggerAccessor.LogError("Illegal hexadecimal character " + ch.ToString() + " at index " + index.ToString());

            return -1;
        }
    }
}
