using System.IO;

namespace HomeTools.BARFramework
{
    public abstract class EndianAwareBinaryWriter
    {
        public EndianAwareBinaryWriter(Stream output)
        {
            m_bw = new BinaryWriter(output);
        }

        public static EndianAwareBinaryWriter Create(Stream output, EndianType endian)
        {
            if (endian == EndianType.LittleEndian)
                return new LEBinaryWriter(output);
            return new BEBinaryWriter(output);
        }

        public abstract void Write(byte[] bytes);

        public abstract void Write(uint val);

        public abstract void Write(int val);

        public void Close()
        {
            m_bw.Close();
        }

        protected BinaryWriter m_bw;
    }
}