using System.IO;

namespace HomeTools.BARFramework
{
    internal class LEBinaryWriter : EndianAwareBinaryWriter
    {
        internal LEBinaryWriter(Stream output) : base(output)
        {
        }

        public override void Write(byte[] bytes)
        {
            m_bw.Write(bytes);
        }

        public override void Write(uint val)
        {
            m_bw.Write(val);
        }

        public override void Write(int val)
        {
            m_bw.Write(val);
        }
    }
}