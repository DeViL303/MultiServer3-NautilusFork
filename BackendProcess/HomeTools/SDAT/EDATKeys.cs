namespace HomeTools.SDAT
{
    internal class EDATKeys
    {

        public static byte[] SDATKEY = new byte[16]
        {
           13,
           101,
           94,
           248,
           230,
           116,
           169,
           138,
           184,
           80,
           92,
           250,
           125,
           1,
           41,
           51
        };

        public static byte[] EDATKEY0 = new byte[16]
        {
           190,
           149,
           156,
           168,
           48,
           141,
           239,
           162,
           229,
           225,
           128,
           198,
           55,
           18,
           169,
           174
        };

        public static byte[] EDATKEY1 = new byte[16]
        {
           0x4C,
           0xA9,
           0xC1,
           0x4B,
           0x01,
           0xC9,
           0x53,
           0x09,
           0x96,
           0x9B,
           0xEC,
           0x68,
           0xAA,
           0x0B,
           0xC0,
           0x81
        };

        public static byte[] EDATIV = new byte[16];

        public static byte[] EDATHASH0 = new byte[16]
        {
           239,
           254,
           91,
           209,
           101,
           46,
           235,
           193,
           25,
           24,
           207,
           124,
           4,
           212,
           240,
           17
        };

        public static byte[] EDATHASH1 = new byte[16]
        {
           0x3D,
           0x92,
           0x69,
           0x9B,
           0x70,
           0x5B,
           0x07,
           0x38,
           0x54,
           0xD8,
           0xFC,
           0xC6,
           0xC7,
           0x67,
           0x27,
           0x47
        };
    }
}