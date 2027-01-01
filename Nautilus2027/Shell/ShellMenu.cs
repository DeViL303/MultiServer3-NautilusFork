#nullable disable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace Nautilus2027
{
    /// <summary>A kind of file (or folders) that can get the "Nautilus Tools" right-click menu: one tick box in the setup window.</summary>
    internal sealed class ShellFileType
    {
        public string Id;
        public string Label;
        public string[] Extensions;     // empty for folders
        public bool Folders;
        public bool OnByDefault;
    }

    /// <summary>One entry of a "Nautilus Tools" sub-menu.</summary>
    internal sealed class ShellAction
    {
        public string Id;               // passed on the command line: Nautilus2027.exe --shell <Id> "<path>"
        public string Label;
        public string Type;             // ShellFileType.Id
        public string Tab;              // the main window tab (TabItem.Tag) shown while it runs
        public bool SeparatorBefore;
        public string[] OnlyFor;        // only these extensions of the type (null = all)
        public Func<string[], Task> Run;
        public bool Window;             // works in a window of its own (the rig editor) instead of in the background
        public string OutExt;           // a converter's output: ".glb" -> FOO.glb, "/" -> a folder FOO (see ShellMenu.Predictor)
        /// <summary>The outputs expected for one selected item: empty placeholders are put there straight away (ShellRun).</summary>
        public Func<string, IEnumerable<(string Path, bool Folder)>> Outputs;
        /// <summary>
        /// Shown only for some contents (Windows 11 main menu; the classic menu can't look inside files and always shows it):
        /// "plain" (text XML), "encrypted" (not), "plain:TEXT" (text XML containing TEXT). Written as NautilusShow.
        /// </summary>
        public string Show;
    }

    /// <summary>
    /// The "Nautilus Tools" sub-menu in Windows Explorer's right-click menu: what it offers for each file type, and adding it
    /// to / removing it from the registry. Written to HKEY_CURRENT_USER only (no administrator rights needed):
    ///   Software\Classes\SystemFileAssociations\.mdl\shell\Nautilus2027.Tools   (and Directory\shell\... for folders)
    ///     MUIVerb = Nautilus Tools, SubCommands = "", Icon = the exe
    ///     shell\01_m.glb   MUIVerb = Convert to GLB, command = "Nautilus2027.exe" --shell m.glb "%1"
    /// On Windows 11 the classic menu (and so this sub-menu) is under "Show more options".
    /// </summary>
    internal static class ShellMenu
    {
        private const string ClassesRoot = @"Software\Classes\";
        private const string VerbName = "Nautilus2027.Tools";
        private const string MenuTitle = "Nautilus Tools";
        public const string ArgumentSwitch = "--shell";
        private const string Models = "model3d";
        /// <summary>Goes up when the entries change: a menu in the registry with a lower number is written again. 1: GLB / FBX / OBJ on by default, with full body suits.</summary>
        private const int Version = 2;   // 2 (v1.38): Extract Here / Extract to... (no Unpack and Map, no Coredata Mode); older menus are rewritten
        /// <summary>The one entry that opens the Nautilus window (on the Avatar tab) instead of running in the background.</summary>
        public const string EditAvatar = "av.edit";

        public static readonly ShellFileType[] Types =
        {
            T("archives", "BAR / SDAT / SHARC archives", true, ".bar", ".sdat", ".sharc"),
            new ShellFileType { Id = "folders", Label = "Folders (create archives, pack soundbanks, batch tools)", Extensions = new string[0], Folders = true, OnByDefault = true },
            T("mdl", "MDL models", true, ".mdl"),
            T("hkx", "HKX collision", true, ".hkx"),
            T("ani", "ANI animations", true, ".ani"),
            T("skn", "SKN skeletons", true, ".skn"),
            T("atmos", "ATMOS skies", true, ".atmos"),
            T("cdata", "CDATA cloud data", true, ".cdata"),
            T("efx", "EFX particle effects", true, ".efx"),
            T("probe", "PROBE light probes", true, ".probe"),
            T("agf", "AGF TexGen layers", true, ".agf"),
            T("rig", "RIG face rigs", true, ".rig"),
            T("avtr", "AVTR avatars", true, ".avtr"),
            T("bnk", "BNK / SMT soundbanks", true, ".bnk", ".smt"),
            T("lua", "LUA scripts", true, ".lua"),
            T("luac", "LUAC compiled scripts", true, ".luac"),
            T("hcdb", "HCDB databases", true, ".hcdb"),
            T("sdcodc", "SDC / ODC files (CDS)", true, ".sdc", ".odc"),
            T(Models, "GLB / glTF / FBX / OBJ models (to MDL, full body suits, HKX, ANI, SKN)", true, ".glb", ".gltf", ".fbx", ".obj"),
            // common formats other programs use too: off unless ticked
            T("images", "PNG / TGA / BMP / JPG / TIFF images (to AGF)", false, ".png", ".tga", ".bmp", ".jpg", ".jpeg", ".tif", ".tiff"),
            T("audio", "WAV / FLAC / MP3 sounds (new soundbank)", false, ".wav", ".flac", ".mp3"),
            T("json", "JSON (Nautilus exports back to Home formats)", false, ".json"),
            T("sql", "SQL databases (to HCDB)", false, ".sql"),
            T("xml", "XML (scene lists, CDS encrypt / decrypt)", false, ".xml"),
        };

        private static ShellFileType T(string id, string label, bool on, params string[] extensions) =>
            new ShellFileType { Id = id, Label = label, Extensions = extensions, OnByDefault = on };

        public static readonly ShellAction[] Actions = BuildActions().Select(a => { a.Outputs = Predictor(a); return a; }).ToArray();

        private static IEnumerable<ShellAction> BuildActions()
        {
            ShellAction A(string id, string label, string type, string tab, Func<string[], Task> run, bool sep = false, string[] only = null, string outExt = null, string show = null) =>
                new ShellAction { Id = id, Label = label, Type = type, Tab = tab, Run = run, SeparatorBefore = sep, OnlyFor = only, OutExt = outExt, Show = show };

            // BAR / SDAT / SHARC
            yield return A("a.unpack", "Extract Here", "archives", "ArchiveTool", ShellJobs.Extract);
            yield return Opens(A("a.extractto", "Extract to...", "archives", "ArchiveTool", ShellJobs.ExtractTo));

            // folders
            yield return A("f.bar", "Create BAR", "folders", "ArchiveTool", p => ShellJobs.Create(p, ArchiveTypeSetting.BAR));
            yield return A("f.bars", "Create BAR (Secure)", "folders", "ArchiveTool", p => ShellJobs.Create(p, ArchiveTypeSetting.BAR_S));
            yield return A("f.sdat", "Create SDAT", "folders", "ArchiveTool", p => ShellJobs.Create(p, ArchiveTypeSetting.SDAT));
            yield return A("f.sdatsharc", "Create SDAT SHARC", "folders", "ArchiveTool", p => ShellJobs.Create(p, ArchiveTypeSetting.SDAT_SHARC));
            yield return A("f.coresharc", "Create CORE SHARC", "folders", "ArchiveTool", p => ShellJobs.Create(p, ArchiveTypeSetting.CORE_SHARC));
            yield return A("f.configsharc", "Create CONFIG SHARC", "folders", "ArchiveTool", p => ShellJobs.Create(p, ArchiveTypeSetting.CONFIG_SHARC));
            yield return A("f.bnk", "Create BNK (Pack Soundbank)", "folders", "SoundbankTool", ShellJobs.PackBank, sep: true);
            yield return A("f.unpack", "Extract All Archives Inside (each next to itself)", "folders", "ArchiveTool", ShellJobs.Extract, sep: true);
            yield return A("f.lua", "Compile All LUA Inside", "folders", "LUACTool", ShellJobs.CompileLua);
            yield return A("f.luac", "Decompile All LUAC Inside", "folders", "LUACTool", ShellJobs.DecompileLuac);
            yield return A("f.hcdb", "Decrypt All HCDB Inside to SQL", "folders", "HCDBTool", ShellJobs.HcdbToSql);
            yield return A("f.sql", "Encrypt All SQL Inside to HCDB", "folders", "HCDBTool", ShellJobs.SqlToHcdb);
            yield return A("f.cdsenc", "CDS Encrypt All SDC / ODC / XML Inside", "folders", "CDSTool", ShellJobs.CdsEncrypt);
            yield return A("f.cdsdec", "CDS Decrypt All SDC / ODC / XML Inside", "folders", "CDSTool", ShellJobs.CdsDecrypt);

            // MDL
            yield return A("m.glb", "Convert to GLB", "mdl", "ModelTool", p => ShellJobs.ModelTo(p, "GLB"), outExt: ".glb");
            yield return A("m.fbx", "Convert to FBX", "mdl", "ModelTool", p => ShellJobs.ModelTo(p, "FBX"), outExt: ".fbx");
            yield return A("m.obj", "Convert to OBJ", "mdl", "ModelTool", p => ShellJobs.ModelTo(p, "OBJ"), outExt: ".obj");
            yield return A("m.hm", "Convert to MDL (HM)", "mdl", "ModelTool", p => ShellJobs.ModelTo(p, "MDL"), outExt: "/");
            yield return A("m.mr04", "Convert to MDL (MR04 GDC)", "mdl", "ModelTool", p => ShellJobs.ModelTo(p, "MDL_MR04"), outExt: "/");
            yield return A("m.hkx", "Make Collision (HKX 5.0)", "mdl", "ModelTool", p => ShellJobs.CollisionTo(p, "HKX"), sep: true, outExt: ".HKX");
            yield return A("m.preview", "Preview", "mdl", "ModelTool", ShellJobs.PreviewModel, sep: true);

            // HKX
            yield return A("h.glb", "Convert to GLB", "hkx", "ModelTool", p => ShellJobs.CollisionTo(p, "GLB"), outExt: ".glb");
            yield return A("h.fbx", "Convert to FBX", "hkx", "ModelTool", p => ShellJobs.CollisionTo(p, "FBX"), outExt: ".fbx");
            yield return A("h.obj", "Convert to OBJ", "hkx", "ModelTool", p => ShellJobs.CollisionTo(p, "OBJ"), outExt: ".obj");
            yield return A("h.json", "Convert to JSON", "hkx", "ModelTool", p => ShellJobs.CollisionTo(p, "JSON"), outExt: ".json");
            yield return A("h.preview", "Preview", "hkx", "ModelTool", ShellJobs.PreviewCollision, sep: true);

            // ANI / SKN
            yield return A("an.glb", "Convert to GLB", "ani", "AnimationTool", p => ShellJobs.AnimationTo(p, "GLB"), outExt: ".glb");
            yield return A("an.fbx", "Convert to FBX", "ani", "AnimationTool", p => ShellJobs.AnimationTo(p, "FBX"), outExt: ".fbx");
            yield return A("an.preview", "Preview", "ani", "AnimationTool", ShellJobs.PreviewAnimation, sep: true);
            yield return A("sk.glb", "Convert to GLB", "skn", "AnimationTool", p => ShellJobs.SkeletonTo(p, "GLB"), outExt: ".glb");
            yield return A("sk.fbx", "Convert to FBX", "skn", "AnimationTool", p => ShellJobs.SkeletonTo(p, "FBX"), outExt: ".fbx");
            yield return A("sk.preview", "Preview", "skn", "AnimationTool", ShellJobs.PreviewSkeleton, sep: true);

            // ATMOS / CDATA
            yield return A("at.glb", "Convert to GLB", "atmos", "AtmosEffectsTool", p => ShellJobs.AtmosTo(p, "GLB"), outExt: ".glb");
            yield return A("at.fbx", "Convert to FBX", "atmos", "AtmosEffectsTool", p => ShellJobs.AtmosTo(p, "FBX"), outExt: ".fbx");
            yield return A("at.json", "Convert to JSON", "atmos", "AtmosEffectsTool", p => ShellJobs.AtmosTo(p, "JSON"), outExt: ".atmos.json");
            yield return A("at.preview", "Preview", "atmos", "AtmosEffectsTool", ShellJobs.PreviewAtmos, sep: true);
            yield return A("cd.json", "Convert to JSON", "cdata", "AtmosEffectsTool", p => ShellJobs.CdataTo(p, "JSON"), outExt: ".cdata.json");
            yield return A("cd.csv", "Convert to CSV", "cdata", "AtmosEffectsTool", p => ShellJobs.CdataTo(p, "CSV"), outExt: ".csv");
            yield return A("cd.ply", "Convert to PLY", "cdata", "AtmosEffectsTool", p => ShellJobs.CdataTo(p, "PLY"), outExt: ".ply");
            yield return A("cd.preview", "Preview", "cdata", "AtmosEffectsTool", ShellJobs.PreviewCdata, sep: true);

            // EFX / PROBE
            yield return A("ef.glb", "Convert to GLB", "efx", "EfxProbeTool", p => ShellJobs.EfxTo(p, "GLB"), outExt: ".glb");
            yield return A("ef.json", "Convert to JSON", "efx", "EfxProbeTool", p => ShellJobs.EfxTo(p, "JSON"), outExt: ".efx.json");
            yield return A("ef.preview", "Preview", "efx", "EfxProbeTool", ShellJobs.PreviewEfx, sep: true);
            yield return A("pr.glb", "Convert to GLB", "probe", "EfxProbeTool", p => ShellJobs.ProbeTo(p, "GLB"), outExt: ".glb");
            yield return A("pr.fbx", "Convert to FBX", "probe", "EfxProbeTool", p => ShellJobs.ProbeTo(p, "FBX"), outExt: ".fbx");
            yield return A("pr.json", "Convert to JSON", "probe", "EfxProbeTool", p => ShellJobs.ProbeTo(p, "JSON"), outExt: ".probe.json");
            yield return A("pr.pr2", "Convert to PROBE (PR 2.1)", "probe", "EfxProbeTool", p => ShellJobs.ProbeTo(p, "PR2"), outExt: ".PROBE");
            yield return A("pr.preview", "Preview", "probe", "EfxProbeTool", ShellJobs.PreviewProbe, sep: true);

            // AGF / RIG
            yield return A("ag.png", "Convert to PNG", "agf", "AgfRigTool", p => ShellJobs.AgfTo(p, "PNG"), outExt: ".PNG");
            yield return A("ag.preview", "Preview", "agf", "AgfRigTool", ShellJobs.PreviewAgf, sep: true);
            yield return A("rg.json", "Convert to JSON", "rig", "AgfRigTool", p => ShellJobs.RigTo(p, "JSON"), outExt: ".rig.json");

            // AVTR
            yield return A(EditAvatar, "Edit in Nautilus", "avtr", "AvatarTool", p => Task.CompletedTask);   // opens the window: ShellHost.Start
            yield return A("av.json", "Convert to JSON", "avtr", "AvatarTool", p => ShellJobs.AvatarTo(p, "JSON"), sep: true, outExt: ".avtr.json");
            yield return A("av.140", "Update to 1.40 Format", "avtr", "AvatarTool", p => ShellJobs.AvatarTo(p, "140"), outExt: "_140.AVTR");
            yield return A("av.face", "Export Face Only", "avtr", "AvatarTool", p => ShellJobs.AvatarTo(p, "FACE"), sep: true, outExt: "_FACE.AVTR");
            yield return A("av.outfit", "Export Outfit Only", "avtr", "AvatarTool", p => ShellJobs.AvatarTo(p, "OUTFIT"), outExt: "_OUTFIT.AVTR");

            // soundbanks
            yield return A("bk.unpack", "Extract Here", "bnk", "SoundbankTool", ShellJobs.ExtractBank);
            yield return Opens(A("bk.extractto", "Extract to...", "bnk", "SoundbankTool", ShellJobs.ExtractBankTo));
            yield return A("bk.preview", "Preview", "bnk", "SoundbankTool", ShellJobs.PreviewBank, sep: true);

            // LUA / LUAC, HCDB, CDS
            yield return A("lu.compile", "Compile to LUAC", "lua", "LUACTool", ShellJobs.CompileLua);
            yield return A("lc.decompile", "Decompile to LUA", "luac", "LUACTool", ShellJobs.DecompileLuac);
            yield return A("hc.sql", "Decrypt to SQL", "hcdb", "HCDBTool", ShellJobs.HcdbToSql);
            yield return A("sq.hcdb", "Encrypt to HCDB", "sql", "HCDBTool", ShellJobs.SqlToHcdb);
            yield return A("cds.enc", "CDS Encrypt", "sdcodc", "CDSTool", ShellJobs.CdsEncrypt, show: "plain");
            yield return A("cds.dec", "CDS Decrypt", "sdcodc", "CDSTool", ShellJobs.CdsDecrypt, show: "encrypted");
            yield return A("x.enc", "CDS Encrypt", "xml", "CDSTool", ShellJobs.CdsEncrypt, show: "plain");
            yield return A("x.dec", "CDS Decrypt", "xml", "CDSTool", ShellJobs.CdsDecrypt, show: "encrypted");
            yield return A("x.slenc", "Create Encrypted SceneList", "xml", "CDSTool", ShellJobs.SceneListEncrypt, sep: true, show: "plain:<SCENELIST");
            yield return A("x.sldec", "Decrypt SceneList", "xml", "CDSTool", ShellJobs.SceneListDecrypt, sep: true, show: "encrypted");

            // GLB / FBX / OBJ, images, sounds
            var animated = new[] { ".glb", ".gltf", ".fbx" };
            ShellAction Opens(ShellAction a) { a.Window = true; return a; }
            string[] Not(string ext) => new[] { ".glb", ".gltf", ".fbx", ".obj" }.Where(x => x != ext).ToArray();
            yield return Opens(A("g.suit", "Create Full Body Suit...", Models, "ModelTool", p => ShellJobs.RigModel(p, true)));
            yield return Opens(A("g.rig", "Rig for Avatar (MDL with LODs)...", Models, "ModelTool", p => ShellJobs.RigModel(p, false)));
            yield return A("g.mdl", "Convert to MDL (HM)", Models, "ModelTool", p => ShellJobs.ModelTo(p, "MDL"), sep: true, outExt: "/");
            yield return A("g.own", "Convert to MDL with Skeleton and Animations", Models, "ModelTool", ShellJobs.ModelWithBones, only: animated, outExt: "/");
            yield return A("g.mr04", "Convert to MDL (MR04 GDC)", Models, "ModelTool", p => ShellJobs.ModelTo(p, "MDL_MR04"), outExt: "/");
            yield return A("g.glb", "Convert to GLB", Models, "ModelTool", p => ShellJobs.ModelTo(p, "GLB"), sep: true, only: Not(".glb"), outExt: ".glb");
            yield return A("g.fbx", "Convert to FBX", Models, "ModelTool", p => ShellJobs.ModelTo(p, "FBX"), only: Not(".fbx"), outExt: ".fbx");
            yield return A("g.obj", "Convert to OBJ", Models, "ModelTool", p => ShellJobs.ModelTo(p, "OBJ"), only: Not(".obj"), outExt: ".obj");
            yield return A("g.hkx", "Make Collision (HKX 5.0)", Models, "ModelTool", p => ShellJobs.CollisionTo(p, "HKX"), sep: true, outExt: ".HKX");
            yield return A("g.ani", "Convert to ANI", Models, "AnimationTool", p => ShellJobs.AnimationTo(p, "ANI"), only: animated, outExt: ".ANI");
            yield return A("g.skn", "Convert to SKN", Models, "AnimationTool", p => ShellJobs.SkeletonTo(p, "SKN"), only: animated, outExt: ".SKN");
            yield return A("g.preview", "Preview", Models, "ModelTool", ShellJobs.PreviewModel, sep: true);
            yield return A("im.agf", "Convert to AGF", "images", "AgfRigTool", p => ShellJobs.AgfTo(p, "AGF"), outExt: ".AGF");
            yield return A("au.bnk", "Create Soundbank (BNK)", "audio", "SoundbankTool", ShellJobs.NewBank);

            // Nautilus JSON exports back to Home formats (the converter checks the file is the right kind)
            yield return A("js.hkx", "Convert to HKX (collision JSON)", "json", "ModelTool", p => ShellJobs.CollisionTo(p, "HKX"), outExt: ".HKX");
            yield return A("js.atmos", "Convert to ATMOS (.atmos.json)", "json", "AtmosEffectsTool", p => ShellJobs.AtmosTo(p, "ATMOS"), outExt: ".ATMOS");
            yield return A("js.cdata", "Convert to CDATA (.cdata.json)", "json", "AtmosEffectsTool", p => ShellJobs.CdataTo(p, "CDATA"), outExt: ".CDATA");
            yield return A("js.efx", "Convert to EFX (.efx.json)", "json", "EfxProbeTool", p => ShellJobs.EfxTo(p, "EFX"), outExt: ".EFX");
            yield return A("js.probe", "Convert to PROBE (.probe.json)", "json", "EfxProbeTool", p => ShellJobs.ProbeTo(p, "PROBE"), outExt: ".PROBE");
            yield return A("js.rig", "Convert to RIG (.rig.json)", "json", "AgfRigTool", p => ShellJobs.RigTo(p, "RIG"), outExt: ".RIG");
            yield return A("js.avtr", "Convert to AVTR (.avtr.json)", "json", "AvatarTool", p => ShellJobs.AvatarTo(p, "AVTR"), outExt: ".AVTR");
            yield return A("js.bnk", "Pack Soundbank (.bnk.json)", "json", "SoundbankTool", ShellJobs.PackBank, sep: true);
        }

        // ------------------------------------------------------------------ expected outputs (placeholders)

        /// <summary>
        /// Name of the file an input gives its output names from: foo.mdl -> FOO, foo.atmos.json -> FOO (the converters write
        /// upper-case names; Windows doesn't mind the case when the placeholder is replaced).
        /// </summary>
        private static string Stem(string path)
        {
            string s = System.IO.Path.GetFileNameWithoutExtension(path.TrimEnd('\\', '/'));
            foreach (string x in new[] { ".atmos", ".efx", ".probe", ".rig", ".cdata", ".bnk", ".avtr", ".home" })
                if (s.EndsWith(x, StringComparison.OrdinalIgnoreCase)) { s = s.Substring(0, s.Length - x.Length); break; }
            return s.ToUpperInvariant();
        }

        private static string Dir(string path) => ShellRun.BesideInput(path);
        private static string Name(string path) => System.IO.Path.GetFileName(path.TrimEnd('\\', '/'));

        private static IEnumerable<(string Path, bool Folder)> None(string input) => Enumerable.Empty<(string, bool)>();

        /// <summary>One output per file (of these input types) selected or found in a selected folder: FOO + outExt next to it.</summary>
        private static Func<string, IEnumerable<(string Path, bool Folder)>> Each(string[] inputs, string outExt) =>
            input => ShellRun.Expand(new[] { input }, inputs).Select(f => (System.IO.Path.Combine(Dir(f), Stem(f) + outExt), false));

        private static Func<string, IEnumerable<(string Path, bool Folder)>> Predictor(ShellAction a)
        {
            string[] cds = { ".sdc", ".odc", ".xml" };
            switch (a.Id)
            {
                case "a.unpack": case "f.unpack":
                    return input => ShellRun.Expand(new[] { input }, ShellJobs.ArchiveExtensions)
                        .Select(f => (System.IO.Path.Combine(Dir(f), ShellRun.ExtractedName(f)), true));
                case "f.bar": return ArchiveOf(".BAR");
                case "f.bars": return ArchiveOf(".bar");
                case "f.sdat": case "f.sdatsharc": return ArchiveOf(".sdat");
                case "f.coresharc": return ArchiveOf(".SHARC");
                case "f.configsharc": return ArchiveOf(".sharc");
                case "f.bnk": case "js.bnk":
                    return input =>
                    {
                        if (System.IO.File.Exists(input)) return new[] { (System.IO.Path.Combine(Dir(input), Stem(input) + ".BNK"), false) };
                        var lists = ShellRun.Expand(new[] { input }, ".bnk.json");
                        if (lists.Count == 0) return new[] { (System.IO.Path.Combine(Dir(input), Formats.BnkConverter.BankNameFor(Name(input)) + ".BNK"), false) };
                        return lists.Select(f => (System.IO.Path.Combine(Dir(input), Stem(f) + ".BNK"), false));
                    };
                case "f.lua": case "lu.compile": return Each(new[] { ".lua" }, ".LUAC");
                case "f.luac": case "lc.decompile": return Each(new[] { ".luac" }, ".lua");
                case "f.hcdb": case "hc.sql": return Each(new[] { ".hcdb" }, ".sql");
                case "f.sql": case "sq.hcdb": return Each(new[] { ".sql" }, ".hcdb");
                case "f.cdsenc": case "cds.enc": case "x.enc": case "x.slenc": return SameName(cds, "_encrypted");
                case "x.sldec": return SameName(cds, "_decrypted");
                case "f.cdsdec": case "cds.dec": case "x.dec": return SameName(cds, "_decrypted");
                case "bk.unpack": return input => new[] { (System.IO.Path.Combine(Dir(input), ShellRun.ExtractedName(input)), true) };
            }
            if (a.OutExt == "/") return input => new[] { (System.IO.Path.Combine(Dir(input), Stem(input)), true) };   // MDL + TEXTURES folder
            if (a.OutExt != null) return input => new[] { (System.IO.Path.Combine(Dir(input), Stem(input) + a.OutExt), false) };
            return None;   // previews, new soundbanks
        }

        private static Func<string, IEnumerable<(string Path, bool Folder)>> ArchiveOf(string ext) =>
            input => System.IO.Directory.Exists(input)
                ? new[] { (System.IO.Path.Combine(Dir(input), Name(input) + ext), false) }
                : new (string, bool)[0];

        private static Func<string, IEnumerable<(string Path, bool Folder)>> SameName(string[] inputs, string suffix) =>
            input => ShellRun.Expand(new[] { input }, inputs).Select(f =>
                (System.IO.Path.Combine(Dir(f), System.IO.Path.GetFileNameWithoutExtension(f) + suffix + System.IO.Path.GetExtension(f)), false));

        public static ShellAction FindAction(string id)
        {
            // a menu written by v1.37 or older may still have the Coredata Mode entry until it is rewritten: same job now
            if (string.Equals(id, "a.unpackcore", StringComparison.OrdinalIgnoreCase)) id = "a.unpack";
            return Actions.FirstOrDefault(a => string.Equals(a.Id, id, StringComparison.OrdinalIgnoreCase));
        }

        // ------------------------------------------------------------------ settings

        /// <summary>The type ids saved in Settings (empty = no menu).</summary>
        public static HashSet<string> SavedTypes(AppSettings settings) =>
            new HashSet<string>((settings?.ShellMenuTypes ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()),
                StringComparer.OrdinalIgnoreCase);

        private static string ExePath()
        {
            string exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe)) exe = Process.GetCurrentProcess().MainModule?.FileName;
            return exe;
        }

        private static IEnumerable<string> KeysFor(ShellFileType type) =>
            type.Folders ? new[] { "Directory" } : type.Extensions.Select(x => @"SystemFileAssociations\" + x);

        // ------------------------------------------------------------------ registry

        /// <summary>
        /// Adds the menu for exactly these types (removing it from all others) and saves the choice. The menu runs the launcher
        /// (ShellLauncher.cs), which finds Nautilus2027.exe even after it is moved. Returns a note for the user when the
        /// launcher couldn't be built (the menu then runs Nautilus2027.exe directly), else null.
        /// </summary>
        public static string Apply(IEnumerable<string> typeIds, AppSettings settings)
        {
            var chosen = new HashSet<string>(typeIds, StringComparer.OrdinalIgnoreCase);
            RemoveVerbs();
            string exe = ExePath();
            if (chosen.Count > 0 && string.IsNullOrEmpty(exe))
                throw new InvalidOperationException("Could not find the path of Nautilus2027.exe.");

            string note = null, runner = exe;
            if (chosen.Count > 0)
            {
                ShellLauncher.SaveNautilusPath(exe);
                string launcher = ShellLauncher.Ensure(out string problem);
                if (launcher != null) runner = launcher;
                else note = "The menu was added, but the helper that finds Nautilus after it has been moved couldn't be made (" + problem +
                            "). The menu runs Nautilus2027.exe directly: if you move Nautilus, open it once and the menu is updated.";
            }

            foreach (var type in Types.Where(t => chosen.Contains(t.Id)))
            {
                foreach (string ext in type.Folders ? new string[] { null } : type.Extensions)
                {
                    bool Fits(ShellAction a) => a.Type == type.Id && (a.OnlyFor == null || (ext != null && a.OnlyFor.Contains(ext, StringComparer.OrdinalIgnoreCase)));
                    var actions = Actions.Where(Fits).ToList();
                    if (actions.Count == 0) continue;
                    string keyPath = ClassesRoot + (type.Folders ? "Directory" : @"SystemFileAssociations\" + ext) + @"\shell\" + VerbName;
                    using (RegistryKey verb = Registry.CurrentUser.CreateSubKey(keyPath))
                    {
                        verb.SetValue("MUIVerb", MenuTitle);
                        verb.SetValue("Icon", exe + ",0");
                        verb.SetValue("SubCommands", "");
                        verb.SetValue("NautilusMenu", Version, RegistryValueKind.DWord);
                        int n = 0;
                        bool line = false;      // carried on when the first entry of a group isn't for this extension
                        foreach (var action in Actions.Where(a => a.Type == type.Id))
                        {
                            line |= action.SeparatorBefore;
                            if (!Fits(action)) continue;
                            n++;
                            using (RegistryKey sub = verb.CreateSubKey($@"shell\{n:D2}_{action.Id}"))
                            {
                                sub.SetValue("MUIVerb", action.Label);
                                sub.SetValue("MultiSelectModel", "Player");   // offered for any number of selected items
                                if (line && n > 1) sub.SetValue("CommandFlags", 0x20, RegistryValueKind.DWord);   // ECF_SEPARATORBEFORE
                                line = false;
                                if (action.Show != null) sub.SetValue("NautilusShow", action.Show);   // read by NautilusShellExt.dll only
                                using (RegistryKey cmd = sub.CreateSubKey("command"))
                                    cmd.SetValue("", $"\"{runner}\" {ArgumentSwitch} {action.Id} \"%1\"");
                            }
                        }
                    }
                }
            }

            if (settings != null)
            {
                settings.ShellMenuTypes = string.Join(",", Types.Where(t => chosen.Contains(t.Id)).Select(t => t.Id));
                settings.ShellMenuPromptShown = true;
                SettingsManager.SaveSettings(settings);
            }
            NotifyExplorer();
            if (note != null) Debug.WriteLine("ShellMenu: " + note);
            return note;
        }

        /// <summary>Removes the menu from every file type and from folders, and the launcher.</summary>
        public static void RemoveAll()
        {
            RemoveVerbs();
            ShellLauncher.Remove();
            NotifyExplorer();
        }

        private static void RemoveVerbs()
        {
            foreach (string key in Types.SelectMany(KeysFor).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                try { Registry.CurrentUser.DeleteSubKeyTree(ClassesRoot + key + @"\shell\" + VerbName, false); }
                catch (Exception ex) { Debug.WriteLine($"ShellMenu: could not remove {key}: {ex.Message}"); }
            }
        }

        /// <summary>True when the menu is in the registry for at least one type.</summary>
        public static bool IsInstalled() =>
            Types.SelectMany(KeysFor).Any(key =>
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(ClassesRoot + key + @"\shell\" + VerbName))
                    return k != null;
            });

        // ------------------------------------------------------------------ which copy of Nautilus the menu runs

        public enum MenuOwner { None, ThisCopy, Missing, OtherCopy }

        /// <summary>The file types that have the menu in the registry now.</summary>
        public static HashSet<string> InstalledTypes() =>
            new HashSet<string>(Types.Where(t => KeysFor(t).Any(key =>
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(ClassesRoot + key + @"\shell\" + VerbName))
                    return k != null;
            })).Select(t => t.Id), StringComparer.OrdinalIgnoreCase);

        /// <summary>The command of the first menu entry of the first type that has the menu (null if none).</summary>
        private static string RegisteredCommand(out string icon)
        {
            icon = null;
            foreach (string key in Types.SelectMany(KeysFor))
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(ClassesRoot + key + @"\shell\" + VerbName))
                {
                    if (k == null) continue;
                    icon = k.GetValue("Icon") as string;
                    using (RegistryKey shell = k.OpenSubKey("shell"))
                    {
                        string firstVerb = shell?.GetSubKeyNames().OrderBy(n => n, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
                        if (firstVerb == null) return null;
                        using (RegistryKey cmd = shell.OpenSubKey(firstVerb + @"\command"))
                            return cmd?.GetValue("") as string;
                    }
                }
            }
            return null;
        }

        /// <summary>
        /// Which Nautilus2027.exe the menu starts: the one the launcher remembers, or (menus set up before the launcher, or
        /// when it couldn't be built) the exe written in the command itself.
        /// </summary>
        public static MenuOwner Owner(out string registeredExe)
        {
            registeredExe = null;
            string command = RegisteredCommand(out _);
            if (command == null) return MenuOwner.None;
            if (command.IndexOf(ShellLauncher.ExePath, StringComparison.OrdinalIgnoreCase) >= 0)
                registeredExe = ShellLauncher.SavedNautilusPath();
            else if (command.StartsWith("\""))
            {
                int end = command.IndexOf('"', 1);
                if (end > 1) registeredExe = command.Substring(1, end - 1);
            }
            string exe = ExePath();
            if (!string.IsNullOrEmpty(registeredExe) && !string.IsNullOrEmpty(exe) &&
                string.Equals(System.IO.Path.GetFullPath(registeredExe), System.IO.Path.GetFullPath(exe), StringComparison.OrdinalIgnoreCase))
                return MenuOwner.ThisCopy;
            return string.IsNullOrEmpty(registeredExe) || !System.IO.File.Exists(registeredExe) ? MenuOwner.Missing : MenuOwner.OtherCopy;
        }

        /// <summary>
        /// The types to keep when (re)writing the menu: this copy's saved choice, else what the registry has now. A menu from before GLB / FBX / OBJ were on by default gets
        /// them once; unticked after that, they stay off.
        /// </summary>
        private static HashSet<string> TypesToKeep(AppSettings settings)
        {
            var types = SavedTypes(settings);
            if (types.Count == 0) types = InstalledTypes();
            if (types.Count > 0 && RegisteredVersion() < 1) types.Add(Models);
            return types;
        }

        private static int RegisteredVersion()
        {
            foreach (string key in Types.SelectMany(KeysFor))
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(ClassesRoot + key + @"\shell\" + VerbName))
                    if (k != null) return k.GetValue("NautilusMenu") is int v ? v : 0;
            return 0;
        }

        /// <summary>Points the menu at this copy, keeping the same file types. Returns Apply's note.</summary>
        public static string TakeOver(AppSettings settings)
        {
            string note = Apply(TypesToKeep(settings), settings);
            ShellModernMenu.UpdateDllIfChanged();
            return note;
        }

        /// <summary>
        /// When the menu runs this copy: rewrite it if anything is out of date (icon, launcher missing or old). Used at
        /// startup, and by the background worker (which the menu always runs, so it is this copy). Quiet; errors only logged.
        /// </summary>
        public static void RefreshIfMoved(AppSettings settings)
        {
            try
            {
                if (Owner(out _) != MenuOwner.ThisCopy) return;
                ShellModernMenu.UpdateDllIfChanged();   // a newer Windows 11 menu DLL shipped with this copy
                string exe = ExePath();
                string command = RegisteredCommand(out string icon);
                bool usesLauncher = command != null && command.IndexOf(ShellLauncher.ExePath, StringComparison.OrdinalIgnoreCase) >= 0;
                bool stale = RegisteredVersion() < Version || !string.Equals(icon, exe + ",0", StringComparison.OrdinalIgnoreCase)
                             || (usesLauncher && !ShellLauncher.IsCurrent())
                             || (!usesLauncher && !ShellLauncher.IsCurrent() && System.IO.File.Exists(System.IO.Path.Combine(
                                    Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"Microsoft.NET\Framework64\v4.0.30319\csc.exe")) &&
                                    !string.Equals(ShellLauncher.SavedNautilusPath(), exe, StringComparison.OrdinalIgnoreCase));   // set up by an older build
                if (stale) TakeOver(settings);
            }
            catch (Exception ex) { Debug.WriteLine("ShellMenu: refresh failed: " + ex.Message); }
        }

        [DllImport("shell32.dll")]
        private static extern void SHChangeNotify(int wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);

        private static void NotifyExplorer()
        {
            try { SHChangeNotify(0x08000000 /* SHCNE_ASSOCCHANGED */, 0 /* SHCNF_IDLIST */, IntPtr.Zero, IntPtr.Zero); }
            catch (Exception) { }
        }
    }
}
