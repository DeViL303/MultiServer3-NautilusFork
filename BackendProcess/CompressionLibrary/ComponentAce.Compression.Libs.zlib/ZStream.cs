using System;

namespace ComponentAce.Compression.Libs.zlib
{
    public sealed class ZStream
    {

        public byte[] next_in;

        public int next_in_index;

        public int avail_in;

        public long total_in;

        public byte[] next_out;

        public int next_out_index;

        public int avail_out;

        public long total_out;

        public string msg;

        internal Deflate dstate;

        internal int data_type;

        public long adler;

        internal Adler32 _adler = new Adler32();

        public int deflateInit(int level, int bits)
        {
            dstate = new Deflate();
            return dstate.deflateInit(this, level, bits);
        }

        public int deflate(int flush)
        {
            if (dstate == null)
                return -2;
            return dstate.deflate(this, flush);
        }

        internal void flush_pending()
        {
            if (dstate != null && dstate.pending_buf != null)
            {
                int pending = dstate.pending;
                if (pending > avail_out)
                    pending = avail_out;
                if (pending != 0)
                {
                    if (dstate.pending_buf.Length > dstate.pending_out && next_out?.Length > next_out_index && dstate.pending_buf.Length >= dstate.pending_out + pending)
                    {
                        _ = next_out.Length;
                        _ = next_out_index + pending;
                    }
                    Array.Copy(dstate.pending_buf, dstate.pending_out, next_out ?? Array.Empty<byte>(), next_out_index, pending);
                    next_out_index += pending;
                    dstate.pending_out += pending;
                    total_out += pending;
                    avail_out -= pending;
                    dstate.pending -= pending;
                    if (dstate.pending == 0)
                        dstate.pending_out = 0;
                }
            }
        }

        internal int read_buf(byte[] buf, int start, int size)
        {
            int num = avail_in;
            if (num > size)
                num = size;
            if (num == 0)
                return 0;
            avail_in -= num;
            if (dstate?.noheader == 0 && _adler != null)
                adler = _adler.adler32(adler, next_in, next_in_index, num);
            if (next_in != null)
                Array.Copy(next_in, next_in_index, buf, start, num);
            next_in_index += num;
            total_in += num;
            return num;
        }
    }
}