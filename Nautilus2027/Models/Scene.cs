using System.Xml.Linq;

namespace Nautilus2027
{
    public class Scene
    {
        public string Url { get; set; }
        public string Sha1 { get; set; }
        public XElement XElement { get; set; }  // Store the original XElement for modification
    }
}
