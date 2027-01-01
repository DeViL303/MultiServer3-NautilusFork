using CompressionLibrary.Edge;

namespace HomeTools.BARFramework
{
    /// <summary>A BAR entry's data packed or unpacked the way its entry says. Encrypted and stored entries come back as they are.</summary>
    public static class CompressionFactory
    {
        public static byte[] Compress(byte[] inData, CompressionMethod method, ArchiveFlags flags)
        {
            switch (method)
            {
                case CompressionMethod.Uncompressed: case CompressionMethod.Encrypted: return inData;
                case CompressionMethod.ZLib: return Zlib.Deflate(inData, !Lean(flags));
                case CompressionMethod.EdgeZLib: return Zlib.EdgeZlibCompress(inData);
                default: return null;
            }
        }

        public static byte[] Decompress(byte[] inData, CompressionMethod method, ArchiveFlags flags)
        {
            switch (method)
            {
                case CompressionMethod.Uncompressed: case CompressionMethod.Encrypted: return inData;
                case CompressionMethod.ZLib: return Zlib.Inflate(inData, !Lean(flags));
                case CompressionMethod.EdgeZLib: return Zlib.EdgeZlibDecompress(inData);
                default: return null;
            }
        }

        // lean: without zlib's own header and checksum
        private static bool Lean(ArchiveFlags flags) => (flags & ArchiveFlags.Bar_Flag_LeanZLib) == ArchiveFlags.Bar_Flag_LeanZLib;
    }
}
