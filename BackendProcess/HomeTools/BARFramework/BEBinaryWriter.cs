using EndianTools;
using System;
using System.IO;

namespace HomeTools.BARFramework
{
    internal class BEBinaryWriter : EndianAwareBinaryWriter
    {
        internal BEBinaryWriter(Stream output) : base(output)
        {
        }

        public override void Write(byte[] bytes)
        {
            m_bw.Write(EndianUtils.EndianSwap(bytes));
        }

        public override void Write(uint val)
        {
            byte[] bytes = BitConverter.GetBytes(!BitConverter.IsLittleEndian ? EndianUtils.ReverseUint(val) : val);
            Array.Reverse(bytes);
            m_bw.Write(bytes);
        }

        public override void Write(int val)
        {
            byte[] bytes = BitConverter.GetBytes(!BitConverter.IsLittleEndian ? EndianUtils.ReverseInt(val) : val);
            Array.Reverse(bytes);
            m_bw.Write(bytes);
        }
    }
}