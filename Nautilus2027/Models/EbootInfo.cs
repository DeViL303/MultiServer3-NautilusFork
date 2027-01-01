using System.Collections.Generic;

namespace Nautilus2027
{
    public class EbootInfo
    {
        public string Version { get; set; }
        public string Type { get; set; }
        public Dictionary<string, string> Offsets { get; set; } // Changed from long to string

        public EbootInfo(string version, string type, Dictionary<string, string> offsets)
        {
            Version = version;
            Type = type;
            Offsets = offsets;
        }
    }
}
