using System;
using System.IO;

namespace HomeTools.BARFramework
{
    internal class LEBinaryReader : EndianAwareBinaryReader
    {
        internal LEBinaryReader(Stream input) : base(input)
        {
        }

        public override byte[] ReadBytes(int length)
        {
            //.NET8 m_br.BaseStream will have length 0 sometimes.like:https://github.com/dotnet/wcf/issues/5205
            if (m_br.BaseStream.Length == 0)
                return Array.Empty<byte>();

            return m_br.ReadBytes(length);
        }

        public override int ReadInt32()
        {
            //.NET8 m_br.BaseStream will have length 0 sometimes.like:https://github.com/dotnet/wcf/issues/5205
            if (m_br.BaseStream.Length == 0)
                return 0;

            return m_br.ReadInt32();
        }

        public override uint ReadUInt32()
        {
            //.NET8 m_br.BaseStream will have length 0 sometimes.like:https://github.com/dotnet/wcf/issues/5205
            if (m_br.BaseStream.Length == 0)
                return 0;

            return m_br.ReadUInt32();
        }
    }
}