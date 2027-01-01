using ComponentAce.Compression.Libs.zlib;
using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;

namespace CompressionLibrary.Edge
{
    /// <summary>
    /// zlib as Home's archives use it. Unpacking is .NET's; packing stays with the zlib port here, so that an archive gets the same bytes
    /// on every PC and .NET version.
    /// </summary>
    public static class Zlib
    {
        /// <summary>Edge zlib: pieces of up to 65535 bytes, each with its packed and unpacked size in front. The same two sizes mean it is stored as it is.</summary>
        public static byte[] EdgeZlibDecompress(byte[] inData)
        {
            var result = new MemoryStream();
            byte[] sizes = new byte[4];
            for (int at = 0; at < inData.Length;)
            {
                at += Take(inData, at, sizes);
                byte[] piece = new byte[BinaryPrimitives.ReadUInt16BigEndian(sizes.AsSpan(2))];
                at += Take(inData, at, piece);
                result.Write(piece.Length == BinaryPrimitives.ReadUInt16BigEndian(sizes) ? piece : Inflate(piece, false));
            }
            return result.ToArray();
        }

        public static byte[] EdgeZlibCompress(byte[] inData)
        {
            var result = new MemoryStream(inData.Length);
            byte[] sizes = new byte[4];
            for (int at = 0; at < inData.Length;)
            {
                byte[] piece = new byte[Math.Min(inData.Length - at, 65535)];
                at += Take(inData, at, piece);
                byte[] packed = Deflate(piece, false);
                if (packed.Length >= piece.Length) packed = piece;
                BinaryPrimitives.WriteUInt16BigEndian(sizes, (ushort)piece.Length);
                BinaryPrimitives.WriteUInt16BigEndian(sizes.AsSpan(2), (ushort)packed.Length);
                result.Write(sizes);
                result.Write(packed);
            }
            return result.ToArray();
        }

        public static byte[] Inflate(byte[] data, bool header)
        {
            var result = new MemoryStream();
            using (var packed = new MemoryStream(data))
            using (Stream z = header ? new ZLibStream(packed, CompressionMode.Decompress) : new DeflateStream(packed, CompressionMode.Decompress))
                z.CopyTo(result);
            return result.ToArray();
        }

        public static byte[] Deflate(byte[] data, bool header)
        {
            const int best = 9, finish = 4, done = 1;
            var result = new MemoryStream();
            byte[] buffer = new byte[4096];
            var z = new ZStream { next_in = data, avail_in = data.Length };
            z.deflateInit(best, header ? 15 : -15);
            foreach (int flush in new[] { 0, finish })
            {
                if (flush == 0 && data.Length == 0) continue;
                int state;
                do
                {
                    z.next_out = buffer;
                    z.next_out_index = 0;
                    z.avail_out = buffer.Length;
                    state = z.deflate(flush);
                    if (state != 0 && state != done) throw new InvalidDataException("deflating: " + z.msg);
                    result.Write(buffer, 0, buffer.Length - z.avail_out);
                }
                while ((z.avail_in > 0 || z.avail_out == 0) && state == 0);
            }
            return result.ToArray();
        }

        // what is there; when the data stops short the rest stays zero
        private static int Take(byte[] from, int at, byte[] to)
        {
            int count = Math.Min(to.Length, from.Length - at);
            Buffer.BlockCopy(from, at, to, 0, count);
            return count;
        }
    }
}
