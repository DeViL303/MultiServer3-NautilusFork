using System;
using System.IO;

namespace Nautilus2027
{
    public class AppSettings
    {
        // ------------------------------------------------------------------ output folders
        // One folder per tab (set in Settings); each tool of the tab writes to its own folder inside it.

        private static string DefaultRoot(string tab) => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Output", tab);
        private static string UnderRoot(string root, string tab, string tool) => Path.Combine(string.IsNullOrWhiteSpace(root) ? DefaultRoot(tab) : root.Trim(), tool);

        // While an Explorer right-click job runs (Shell\ShellRun.cs), a tab's tools all write to that job's own staging folder
        // beside the input instead; the job then moves what was made next to the input. Keyed by the tab name used below.
        [System.Xml.Serialization.XmlIgnore]
        public System.Collections.Concurrent.ConcurrentDictionary<string, string> StagingOverrides { get; } =
            new System.Collections.Concurrent.ConcurrentDictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        private string Under(string root, string tab, string tool) =>
            StagingOverrides.TryGetValue(tab, out string staging) && !string.IsNullOrEmpty(staging) ? staging : UnderRoot(root, tab, tool);

        public string ArchiveOutputRoot { get; set; }
        public string CdsOutputRoot { get; set; }
        public string HcdbOutputRoot { get; set; }
        public string LuaOutputRoot { get; set; }
        public string ModelOutputRoot { get; set; }
        public string AnimationOutputRoot { get; set; }
        public string AtmosOutputRoot { get; set; }
        public string EfxOutputRoot { get; set; }
        public string AgfRigOutputRoot { get; set; }
        public string AvatarOutputRoot { get; set; }
        /// <summary>The user's unpacked objects, for the Avatar tab's 3D preview (may be empty).</summary>
        public string AvatarObjectsFolder { get; set; }
        public string SoundbankOutputRoot { get; set; }
        public string CatalogueOutputRoot { get; set; }
        public string SceneListOutputRoot { get; set; }

        // the tools' folders (worked out from the tab folders, not saved)
        public string BarSdatSharcOutputDirectory => Under(ArchiveOutputRoot, "BAR_SDAT_SHARC", "Created");
        public string MappedOutputDirectory => Under(ArchiveOutputRoot, "BAR_SDAT_SHARC", "Unpacked");
        public string CdsEncryptOutputDirectory => Under(CdsOutputRoot, "CDS", "Encrypted");
        public string CdsDecryptOutputDirectory => Under(CdsOutputRoot, "CDS", "Decrypted");
        public string HcdbOutputDirectory => Under(HcdbOutputRoot, "HCDB_SQL", "HCDB");
        public string SqlOutputDirectory => Under(HcdbOutputRoot, "HCDB_SQL", "SQL");
        public string TicketListOutputDirectory => Under(HcdbOutputRoot, "HCDB_SQL", "LST");
        public string LuacOutputDirectory => Under(LuaOutputRoot, "LUA_LUAC", "LUAC");
        public string LuaOutputDirectory => Under(LuaOutputRoot, "LUA_LUAC", "LUA");
        public string ModelToolDirectory => Under(ModelOutputRoot, "MDL_HKX", "MDL");
        public string CollisionToolDirectory => Under(ModelOutputRoot, "MDL_HKX", "HKX");
        public string AnimationToolDirectory => Under(AnimationOutputRoot, "ANI_SKN", "ANI");
        public string SkeletonToolDirectory => Under(AnimationOutputRoot, "ANI_SKN", "SKN");
        public string AtmosToolDirectory => Under(AtmosOutputRoot, "ATMOS_CDATA", "ATMOS");
        public string CdataToolDirectory => Under(AtmosOutputRoot, "ATMOS_CDATA", "CDATA");
        public string EfxToolDirectory => Under(EfxOutputRoot, "EFX_PROBE", "EFX");
        public string ProbeToolDirectory => Under(EfxOutputRoot, "EFX_PROBE", "PROBE");
        public string AgfToolDirectory => Under(AgfRigOutputRoot, "AGF_RIG", "AGF");
        public string RigToolDirectory => Under(AgfRigOutputRoot, "AGF_RIG", "RIG");
        public string AvatarToolDirectory => Under(AvatarOutputRoot, "AVATAR", "AVTR");
        public string SoundbankPackedDirectory => Under(SoundbankOutputRoot, "Soundbank", "Packed");
        public string SoundbankUnpackedDirectory => Under(SoundbankOutputRoot, "Soundbank", "Unpacked");
        public string CatalogueDownloadsDirectory => Under(CatalogueOutputRoot, "Catalogue", "Downloads");
        public string SceneListDeployDirectory => Under(SceneListOutputRoot, "SceneList", "ToDeploy");


        public string ThemeColor { get; set; }

        public string SceneListSavePath { get; set; }

        public string SceneListPathURL { get; set; }

        public string TSSURL { get; set; }

        public string TSSeditorSavePath { get; set; }
        public OverwriteBehavior FileOverwriteBehavior { get; set; }
        public SaveDebugLog SaveDebugLogToggle { get; set; }
        public bool LiteCatalogueEnabled { get; set; }
        public ArchiveTypeSetting ArchiveTypeSettingRem { get; set; }
        public ArchiveMapperSetting ArchiveMapperSettingRem { get; set; }
        /// <summary>NPD version of SDATs made by the Archive Creator's SDAT type: 2 ("2.4.0", the default), 3 ("3.3.0") or 4 ("4.0.0").</summary>
        public int SdatVersionBar { get; set; }
        /// <summary>NPD version of SDATs made by the Archive Creator's SDAT SHARC type: 4 ("4.0.0", the default), 3 or 2.</summary>
        public int SdatVersionSharc { get; set; }
        /// <summary>Soundbank unpacker: export MP3 instead of WAV.</summary>
        public bool SoundbankUnpackMp3 { get; set; }
        /// <summary>Soundbank unpacker: export FLAC (lossless) instead of WAV.</summary>
        public bool SoundbankUnpackFlac { get; set; }
        /// <summary>Soundbank unpacker: also join all of a bank's sounds into one listening file.</summary>
        public bool SoundbankCombineAll { get; set; }
        /// <summary>
        /// Soundbank packer sample rate: 0 = keep (a replaced sound keeps the rate of the one it replaces; a new bank's sounds keep
        /// each file's own rate), otherwise the rate in Hz that replaced and new sounds are resampled to.
        /// </summary>
        public int SoundbankSampleRate { get; set; }
        /// <summary>New banks from WAV / MP3: PCM16 instead of PS-ADPCM.</summary>
        public bool SoundbankNewPcm16 { get; set; }
        /// <summary>New banks from WAV / MP3: also unpack them to the Unpacked folder (.bnk.json) for editing.</summary>
        public bool SoundbankNewEditableCopy { get; set; } = true;
        public RememberLastTabUsed LastTabUsed { get; set; }
        /// <summary>Show the online psho.me catalogue (true) or the local copy in dependencies/psho.me (false).
        /// Saved under a new name so it starts on for everyone, as the old IsOfflineMode setting defaulted to off.</summary>
        public bool UseOnlineCatalogue { get; set; }

        /// <summary>Interface size in percent (0 = automatic: smaller on high-DPI screens such as 4K at 200% or more).</summary>
        public int UiScalePercent { get; set; }

        /// <summary>Tabs unticked in Settings (TabItem.Tag values, comma-separated), or empty. The hidden ones are
        /// saved, not the shown ones, so a tab added in a later version shows up by itself.</summary>
        public string HiddenTabs { get; set; } = "";

        /// <summary>The tabs in the order set by dragging them in Settings (TabItem.Tag values, comma-separated), or empty for the normal order.</summary>
        public string TabOrder { get; set; } = "";

        /// <summary>True once the "add Explorer right-click menu?" question has been answered (or the menu was set up).</summary>
        public bool ShellMenuPromptShown { get; set; }

        /// <summary>The file types given a "Nautilus Tools" right-click menu (ids from Shell\ShellMenu.cs, comma-separated), or empty.</summary>
        public string ShellMenuTypes { get; set; } = "";

        /// <summary>When the menu runs another copy of Nautilus and the user chose to keep it: that copy's exe (don't ask again).</summary>
        public string ShellMenuKeepOther { get; set; } = "";

        /// <summary>Also show the menu in Windows 11's main right-click menu, not only under "Show more options" (Shell\ShellModernMenu.cs).</summary>
        public bool ShellMenuModern { get; set; } = true;

        /// <summary>The tools' remembered options: output formats, toggles, drop-downs, scale... (Shared\UiStateStore.cs).</summary>
        public System.Collections.Generic.List<UiValue> UiState { get; set; } = new System.Collections.Generic.List<UiValue>();


        // Constructor to initialize default values
        public AppSettings()
        {
            // Set default values
            ArchiveOutputRoot = DefaultRoot("BAR_SDAT_SHARC");
            CdsOutputRoot = DefaultRoot("CDS");
            HcdbOutputRoot = DefaultRoot("HCDB_SQL");
            LuaOutputRoot = DefaultRoot("LUA_LUAC");
            ModelOutputRoot = DefaultRoot("MDL_HKX");
            AnimationOutputRoot = DefaultRoot("ANI_SKN");
            AtmosOutputRoot = DefaultRoot("ATMOS_CDATA");
            EfxOutputRoot = DefaultRoot("EFX_PROBE");
            AgfRigOutputRoot = DefaultRoot("AGF_RIG");
            AvatarOutputRoot = DefaultRoot("AVATAR");
            SoundbankOutputRoot = DefaultRoot("Soundbank");
            CatalogueOutputRoot = DefaultRoot("Catalogue");
            SceneListOutputRoot = DefaultRoot("SceneList");
            SceneListSavePath = "C:\\PSMultiserver\\static\\wwwroot\\Environments\\"; 
            SceneListPathURL = "https://pshomeologylab.net/Environments/SceneList_dec.xml"; 
            TSSURL = "https://pshomeologylab.net/tss/coreHztFmpQrx0002_en-US.xml"; 
            TSSeditorSavePath = "C:\\PSMultiserver\\static\\wwwroot\\"; 
            ThemeColor = "#fc030f"; // Default color as a string
            SaveDebugLogToggle = SaveDebugLog.True;
            LiteCatalogueEnabled = true;
            ArchiveTypeSettingRem = ArchiveTypeSetting.SDAT;
            ArchiveMapperSettingRem = ArchiveMapperSetting.EXP;
            SdatVersionBar = 2;
            SdatVersionSharc = 4;
            LastTabUsed = RememberLastTabUsed.ArchiveTool;
            UseOnlineCatalogue = true; // on by default
        }
    }


}
