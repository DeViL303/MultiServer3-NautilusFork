#nullable disable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Xml.Serialization;

namespace Nautilus2027
{
    /// <summary>One remembered option (AppSettings.UiState): "Tab.ControlName" and its value.</summary>
    public sealed class UiValue
    {
        [XmlAttribute] public string Key { get; set; }
        [XmlAttribute] public string Value { get; set; }
    }

    /// <summary>
    /// Remembers the tools' options between runs: output formats (radio buttons), toggles, drop-downs and option fields
    /// such as scale or timestamp. Each listed control's value is saved in settings.xml (UiState) as soon as it changes
    /// and put back when Nautilus starts. Right-click jobs (Shell\) build the same tabs, so they use these choices too
    /// (only the output format picked in the menu, and the few options listed in the README, are set by the job).
    ///
    /// Options that already had their own setting (archive type, SDAT versions, mapper FAST / EXP, soundbank options,
    /// the Settings tab) keep it and aren't listed here. Per-job fields (lists, SHA1 boxes, the mapper's UUID prefix)
    /// aren't remembered.
    /// </summary>
    internal static class UiStateStore
    {
        private static AppSettings _settings;
        private static readonly Dictionary<string, string> Values = new Dictionary<string, string>(StringComparer.Ordinal);
        private static bool _restoring;
        private static DispatcherTimer _saveTimer;

        /// <summary>Restores and starts remembering the tools' options. Called once from the main window's constructor.</summary>
        public static void AttachToolOptions(MainWindow w)
        {
            _settings = w._settings;
            Values.Clear();
            if (_settings.UiState == null) _settings.UiState = new List<UiValue>();
            foreach (var v in _settings.UiState)
                if (!string.IsNullOrEmpty(v?.Key)) Values[v.Key] = v.Value ?? "";

            Attach(w.ModelToolTabView, "ModelTool",
                "ModelTargetMDL", "ModelTargetMDLMR04", "ModelTargetGLB", "ModelTargetFBX", "ModelTargetOBJ",
                "ModelVersionComboBox", "MaxTextureSizeComboBox", "ModelScaleTextBox",
                "CollisionTargetHKX", "CollisionTargetHKX33", "CollisionTargetGLB", "CollisionTargetFBX", "CollisionTargetOBJ", "CollisionTargetJSON",
                "CollisionComplexityComboBox", "CollisionMaxTrianglesComboBox", "CollisionScaleTextBox");
            Attach(w.AnimationToolTabView, "AnimationTool",
                "AnimationTargetANI", "AnimationTargetGLB", "AnimationTargetFBX",
                "AnimationEncodingComboBox", "AnimationKeyReductionComboBox", "AnimationScaleTextBox", "AnimationSpeedTextBox",
                "SkeletonTargetSKN", "SkeletonTargetSKNLegacy", "SkeletonTargetSKNExtended", "SkeletonTargetGLB", "SkeletonTargetFBX",
                "SkeletonScaleTextBox");
            Attach(w.AtmosEffectsTabView, "AtmosEffects",
                "AtmosTargetATMOS", "AtmosTargetGLB", "AtmosTargetFBX", "AtmosTargetJSON", "AtmosScaleTextBox",
                "CdataTargetCDATA", "CdataTargetJSON", "CdataTargetCSV", "CdataTargetPLY", "CdataScaleTextBox");
            Attach(w.EfxProbeTabView, "EfxProbe",
                "EfxTargetEFX", "EfxTargetGLB", "EfxTargetJSON",
                "ProbeTargetPROBE", "ProbeTargetPR2", "ProbeTargetBORP", "ProbeTargetGLB", "ProbeTargetFBX", "ProbeTargetJSON", "ProbeScaleTextBox");
            Attach(w.AgfRigTabView, "AgfRig",
                "AgfTargetAGF", "AgfTargetPNG", "RigTargetRIG", "RigTargetJSON");
            Attach(w.AvatarTabView, "Avatar",
                "ViewFace", "ViewBody", "PresetAll", "PresetFace", "PresetOutfit", "KeepHeritage", "PastLimits", "OnlineItems", "BodyBox", "RandomStrength", "RandomBody", "RandomFace", "RandomColours");
            Attach(w.ArchiveToolTabView, "ArchiveTool",
                "ArchiveCreatorTimestampTextBox", "CheckBoxArchiveCreatorRenameCDN", "CheckBoxArchiveCreatorRenameLocal",
                "CheckBoxArchiveCreatorDeleteTimestamp",
                "CheckBoxArchiveMapperVerify", "CheckBoxArchiveMapperCoredata", "CheckBoxArchiveMapperUUIDGuesser",
                "CheckBoxArchiveMapperOfflineMode", "CheckBoxArchiveMapperPatchMDLs", "CheckBoxArchiveMapperDeleteFilestxt",
                "CheckBoxArchiveMapperRepackAll");
            Attach(w.CdsToolTabView, "CdsTool", "CDSAddSHA1CheckBox", "CDSRenameForCDNCheckBox");
            Attach(w.HcdbToolTabView, "HcdbTool", "HCDBAddSHA1CheckBox");
            Attach(w.LuaToolTabView, "LuaTool", "CheckBoxParseOnly", "CheckBoxStripDebug", "LUACDecompilerRadioButtonUnluac2023");
            Attach(w.CdnAuditTabView, "CdnAudit", "TerritoryComboBox", "SkipSDCVerificationToggle", "SkipODCVerificationToggle");
            Attach(w.SceneIdsTabView, "SceneIds", "legacyModeCheckBox", "decrypterLegacyModeCheckBox");
            Attach(w.SdcOdcToolTabView, "SdcOdcTool",
                "offlineSDCCheckBox", "EncryptSDCCheckBox", "EncryptODCCheckBox",
                "sdcMakerTextBox", "odcMakerTextBox", "sdcHDKVersionTextBox", "odcHDKVersionTextBox");
            Attach(w.TssTabView, "Tss", "CheckBoxTSSAllregions");
            Attach(w.SceneListTabView, "SceneList", "CheckBoxEncryptSceneList");

            w.Closing += (s, e) => Flush();
        }

        /// <summary>True when a value was saved for this control (so a start-up default shouldn't replace it).</summary>
        public static bool Has(string scope, string name) => Values.ContainsKey(scope + "." + name);

        private static void Attach(FrameworkElement owner, string scope, params string[] names)
        {
            if (owner == null) return;
            foreach (string name in names)
            {
                if (!(owner.FindName(name) is Control c))
                {
                    System.Diagnostics.Debug.WriteLine($"UiStateStore: no control {scope}.{name}");
                    continue;
                }
                string key = scope + "." + name;
                if (Values.TryGetValue(key, out string saved)) Restore(c, saved, key);
                Hook(c, key);
            }
        }

        private static void Restore(Control c, string value, string key)
        {
            _restoring = true;
            try
            {
                switch (c)
                {
                    case RadioButton r:
                        if (bool.TryParse(value, out bool on) && on) r.IsChecked = true;   // choosing one clears the others
                        break;
                    case CheckBox b:
                        if (bool.TryParse(value, out bool ticked)) b.IsChecked = ticked;
                        break;
                    case ComboBox combo:
                        if (int.TryParse(value, out int index) && index >= 0 && index < combo.Items.Count) combo.SelectedIndex = index;
                        break;
                    case TextBox t:
                        t.Text = value;
                        break;
                    case Slider s:
                        if (double.TryParse(value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double at))
                            s.Value = Math.Max(s.Minimum, Math.Min(s.Maximum, at));
                        break;
                }
            }
            catch (Exception ex)
            {
                // a control whose own handler doesn't like the old value: keep its default
                System.Diagnostics.Debug.WriteLine($"UiStateStore: could not restore {key}: {ex.Message}");
            }
            finally { _restoring = false; }
        }

        private static void Hook(Control c, string key)
        {
            switch (c)
            {
                case RadioButton r:
                    r.Checked += (s, e) => Set(key, "True");
                    r.Unchecked += (s, e) => Set(key, "False");
                    break;
                case CheckBox b:
                    b.Checked += (s, e) => Set(key, "True");
                    b.Unchecked += (s, e) => Set(key, "False");
                    break;
                case ComboBox combo:
                    combo.SelectionChanged += (s, e) => { if (combo.SelectedIndex >= 0) Set(key, combo.SelectedIndex.ToString()); };
                    break;
                case TextBox t:
                    t.TextChanged += (s, e) => Set(key, t.Text ?? "");
                    break;
                case Slider slider:
                    slider.ValueChanged += (s, e) => Set(key, e.NewValue.ToString("0", System.Globalization.CultureInfo.InvariantCulture));
                    break;
            }
        }

        private static void Set(string key, string value)
        {
            if (_restoring || _settings == null) return;
            if (Values.TryGetValue(key, out string old) && old == value) return;
            Values[key] = value;
            // kept in the settings object straight away, so any other save of the settings includes it
            var entry = _settings.UiState.FirstOrDefault(v => v.Key == key);
            if (entry != null) entry.Value = value;
            else _settings.UiState.Add(new UiValue { Key = key, Value = value });
            ScheduleSave();
        }

        private static void ScheduleSave()
        {
            if (_saveTimer == null)
            {
                _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
                _saveTimer.Tick += (s, e) => Flush();
            }
            _saveTimer.Stop();
            _saveTimer.Start();
        }

        /// <summary>Saves now if a change is waiting (the background right-click worker never saves: SettingsManager).</summary>
        public static void Flush()
        {
            if (_saveTimer == null || !_saveTimer.IsEnabled) return;
            _saveTimer.Stop();
            try { SettingsManager.SaveSettings(_settings); }
            catch (Exception ex) { System.Diagnostics.Debug.WriteLine("UiStateStore: save failed: " + ex.Message); }
        }
    }
}
