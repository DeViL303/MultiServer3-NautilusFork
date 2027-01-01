using System.ComponentModel;

namespace Nautilus2027
{
    public class SceneListEditor : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;

        private void NotifyPropertyChanged(string propertyName = "")
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        private string id;
        public string ID
        {
            get { return id; }
            set { if (id != value) { id = value; NotifyPropertyChanged(nameof(ID)); } }
        }

        private string type;
        public string Type
        {
            get { return type; }
            set { if (type != value) { type = value; NotifyPropertyChanged(nameof(Type)); } }
        }

        private string description;
        public string Description
        {
            get { return description; }
            set { if (description != value) { description = value; NotifyPropertyChanged(nameof(Description)); } }
        }

        private string config;
        public string Config
        {
            get { return config; }
            set { if (config != value) { config = value; NotifyPropertyChanged(nameof(Config)); } }
        }

        private string sceneID;
        public string SceneID
        {
            get { return sceneID; }
            set { if (sceneID != value) { sceneID = value; NotifyPropertyChanged(nameof(SceneID)); } }
        }

        private string version;
        public string Version
        {
            get { return version; }
            set { if (version != value) { version = value; NotifyPropertyChanged(nameof(Version)); } }
        }

        private string sha1;
        public string SHA1
        {
            get { return sha1; }
            set { if (sha1 != value) { sha1 = value; NotifyPropertyChanged(nameof(SHA1)); } }
        }

        private string flags;
        public string Flags
        {
            get { return flags; }
            set { if (flags != value) { flags = value; NotifyPropertyChanged(nameof(Flags)); } }
        }

        private string softcap;
        public string Softcap
        {
            get { return softcap; }
            set { if (softcap != value) { softcap = value; NotifyPropertyChanged(nameof(Softcap)); } }
        }

        private string capacity;
        public string Capacity
        {
            get { return capacity; }
            set { if (capacity != value) { capacity = value; NotifyPropertyChanged(nameof(Capacity)); } }
        }

        private string host;
        public string Host
        {
            get { return host; }
            set { if (host != value) { host = value; NotifyPropertyChanged(nameof(Host)); } }
        }

        private string homeUID;
        public string HomeUID
        {
            get { return homeUID; }
            set { if (homeUID != value) { homeUID = value; NotifyPropertyChanged(nameof(HomeUID)); } }
        }
    }
}
