using System.Collections.Generic;

namespace Nautilus2027
{
    public class XmlObject
    {
        public string ObjectIndex { get; set; }
        public string ObjectId { get; set; }
        public string Version { get; set; }
        public string Location { get; set; }
        public string InventoryEntryType { get; set; }
        public string ArchiveTimeStamp { get; set; }
        public string OdcSha1Digest { get; set; }
        public string EntitlementIndex { get; set; }
        public string RewardIndex { get; set; }
        public string UserLocation { get; set; }
        public string UserDateLastUsed { get; set; }
        public List<XmlMetadata> Metadata { get; set; }
    }
}
