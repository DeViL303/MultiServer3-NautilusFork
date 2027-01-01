using EndianTools;
using System;
using System.IO;

namespace HomeTools.BARFramework
{
    internal class BEBinaryReader : EndianAwareBinaryReader
    {
        internal BEBinaryReader(Stream input) : base(input)
        {
        }

        public override byte[] ReadBytes(int length)
        {
            //.NET8 m_br.BaseStream will have length 0 sometimes.like:https://github.com/dotnet/wcf/issues/5205
            if (m_br.BaseStream.Length == 0)
                return Array.Empty<byte>();

            return EndianUtils.EndianSwap(m_br.ReadBytes(length));
        }

        public override int ReadInt32()
        {
            //.NET8 m_br.BaseStream will have length 0 sometimes.like:https://github.com/dotnet/wcf/issues/5205
            if (m_br.BaseStream.Length == 0)
                return 0;

            int num = 4;
            byte[] array = new byte[num];
            m_br.Read(array, 0, num);
            Array.Reverse(array);
            return BitConverter.ToInt32(!BitConverter.IsLittleEndian ? EndianUtils.ReverseArray(array) : array, 0);
        }

        public override uint ReadUInt32()
        {
            //.NET8 m_br.BaseStream will have length 0 sometimes.like:https://github.com/dotnet/wcf/issues/5205
            if (m_br.BaseStream.Length == 0)
                return 0;

            int num = 4;
            byte[] array = new byte[num];
            m_br.Read(array, 0, num);
            Array.Reverse(array);
            return BitConverter.ToUInt32(!BitConverter.IsLittleEndian ? EndianUtils.ReverseArray(array) : array, 0);
        }
    }
}