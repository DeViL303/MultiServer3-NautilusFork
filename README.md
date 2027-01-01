<h1 align="center">
   Nautilus Toolset v1.40
</h1>
<h2 align="center">
   
Download Latest Compiled Release [HERE](https://github.com/DeViL303/MultiServer3-NautilusFork/releases)

<img src="docs/images/tab-avatar.webp" alt="Nautilus Toolset" />


<h1 align="center">
   Nautilus Fork by Home Laboratory
   </h1>

This repository contains the source code for Nautilus. For the full Multiserver the official repo is available [HERE](https://github.com/GitHubProUser67/MultiServer3). 

This application is the product of the PlayStation Home research and testing done by Home Laboratory team members over the last few years. 

Massive Credits to the developers of Horizon and Multiserver, unluac (tehtmi, built in as a C# port), unluac-rs, make_npdata (Hykem), ffmpeg, HomeLuac :). Special credits to AgentDark447 and Jumpsuit for their work on Home.

<h1 align="center">
   What is Nautilus?
   </h1>
   
Nautilus is a Windows GUI designed to work on Playstation Home assets on a deeper level than has ever been possible before. The end goal is to have an All-in-One solution for automating common tasks and dealing with the many custom file types used in Home. 

Note: Due to the nature of Homes millions of assets and the many edge cases involved this application will most likely never be "finished".

### Important: Use of Nautilus is entirely at your own risk! It is recommended to backup your data beforehand!

<h1 align="center">
   Explorer Right-Click Menu
</h1>

<div align="center">

<img src="docs/images/window-right-click-menu.webp" alt="Explorer Right-Click Menu" width="500" />

</div>

The first time Nautilus starts it asks whether to add a **Nautilus Tools** sub-menu to Windows Explorer's right-click menu, with a tick box for each file type (Home types and GLB / glTF / FBX / OBJ models are ticked; common formats such as PNG, WAV, JSON, SQL and XML are not). Change or remove it any time with **Settings > Explorer Right-Click Menu > Set Up...**. It is written to your Windows account only (HKEY_CURRENT_USER, no administrator rights).

**Windows 11 main menu:** with *Also show it in Windows 11's main right-click menu* ticked (the default on Windows 11 x64), Nautilus Tools also appears in the top-level menu, like WinRAR, not only under **Show more options**. Windows only allows that for apps with a package identity, so Nautilus installs a small unsigned sparse package (`Nautilus2027.ShellMenu`) and a shell extension, `dependencies\ShellExt\NautilusShellExt.dll` (source and build scripts in `Nautilus2027\ShellExt`). The extension shows the same entries as the classic menu, read from the registry, so both always match. Windows may ask for administrator permission once when it is added; with Developer Mode on it usually doesn't. If it doesn't appear straight away, restart Explorer (or sign out and in).

| Right-click on | Nautilus Tools offers |
| --- | --- |
| BAR / SDAT / SHARC | Extract Here, Extract to... |
| Folder | Create BAR / BAR (Secure) / SDAT / SDAT SHARC / CORE SHARC / CONFIG SHARC, Create BNK, Extract All Archives Inside (each next to itself), Compile / Decompile all LUA / LUAC, HCDB <-> SQL, CDS Encrypt / Decrypt all |
| MDL | Convert to GLB / FBX / OBJ / MDL (HM) / MDL (MR04 GDC), Make Collision (HKX 5.0), Preview |
| HKX | Convert to GLB / FBX / OBJ / JSON, Preview |
| ANI, SKN | Convert to GLB / FBX, Preview |
| ATMOS | Convert to GLB / FBX / JSON, Preview |
| CDATA | Convert to JSON / CSV / PLY, Preview |
| EFX | Convert to GLB / JSON, Preview |
| PROBE | Convert to GLB / FBX / JSON / PROBE (PR 2.1), Preview |
| AGF / RIG | Convert to PNG (+ Preview) / Convert to JSON |
| AVTR | Edit in Nautilus (opens the Avatar tab), Convert to JSON, Update to 1.40 Format (`NAME_140.AVTR`), Export Face Only, Export Outfit Only |
| BNK / SMT | Extract Here, Extract to..., Preview |
| LUA / LUAC | Compile to LUAC / Decompile to LUA |
| HCDB / SQL | Decrypt to SQL / Encrypt to HCDB |
| SDC / ODC / XML | CDS Encrypt, CDS Decrypt |
| XML scene list | Create Encrypted SceneList (`NAME_encrypted.xml`), or for an encrypted one Decrypt SceneList (`NAME_decrypted.xml`); the SHA1 is shown to copy. The Windows 11 main menu only shows the entries that fit (encrypt for plain XML, decrypt for encrypted) |
| GLB / glTF / FBX / OBJ | Create Full Body Suit, Rig for Avatar (MDL with LODs), Convert to MDL (HM / MR04), Convert to MDL with Skeleton and Animations, Convert to GLB / FBX / OBJ, Make Collision (HKX 5.0), Convert to ANI / SKN, Preview |
| PNG / TGA / BMP / JPG / TIFF | Convert to AGF |
| WAV / FLAC / MP3 | Create Soundbank (BNK) |
| JSON | Convert back to HKX / ATMOS / CDATA / EFX / PROBE / RIG / AVTR, Pack Soundbank (.bnk.json) |

How it works:
- Jobs run **in the background**: no Nautilus window and no questions (except **Extract to...**, which asks where). A small "Please wait" box shows in the bottom-right corner while it works, with the step it is on (extracting shows each mapping step as it runs), then "Done" (click it to show the result in Explorer) or what went wrong (click it for the log, `logs\RightClickMenu.log`). Preview entries just open the preview window. **Create Full Body Suit** and **Rig for Avatar** open the rig editor, without the rest of Nautilus.
- The output **appears straight away** as an empty file (or folder) with the expected name, and is filled in when the job finishes; if nothing could be made it is deleted again.
- Everything made is saved **next to the file or folder you right-clicked**, not in the Output folders. A converter's folder output (MDL + TEXTURES) is named after the input. An archive made from a folder is named after the folder (`foo` -> `foo.sdat`).
- **Extract Here** extracts an archive (BAR / SDAT / SHARC) or soundbank (BNK / SMT) into a folder named like it, next to it (`foo.sdat` -> `foo`). **Extract to...** asks for a folder (Windows' folder picker, once for the whole selection) and makes the same folder there. Archives found inside are extracted too, into the same folder.
- Extracting maps the files in one go, each step only for what is still unmapped: normal mapping, then the known COREDATA file names (what Coredata Mode did), then guessing the object's UUID (what Raw Cache / Guess UUID Mode did; a guess is only used if it names more files). There are no separate modes any more. Files that still have no name are listed, and in the window the folder gets `_CHECK`.
- Right-click jobs **never overwrite** anything: an output file or folder whose name is taken gets ` (1)`, ` (2)`... added (`foo (1)`, `foo (1).sdat`), whatever Settings says for the tabs. An output that would have the input's own name gets `_encrypted` / `_decrypted` (CDS).
- Nothing extra is left next to your files: jobs work in Nautilus's own **Temp** folder (next to `Nautilus2027.exe`; `%TEMP%\Nautilus2027` if that folder can't be written) and delete their part of it when they finish. Output that couldn't be moved to its place is kept in `Temp\Kept` and the job says so.
- The tab's own options are used, as you last set them in Nautilus: every tool's options are now remembered between runs (output formats, HM / MR04 version, max texture size, scale, collision complexity, animation encoding / key reduction / speed, LUAC strip debug, CDS / HCDB add SHA1, mapper toggles, SDAT version, soundbank options...). The output format is the one picked in the menu. Prompts get their usual answer: inner archives are unpacked too, chosen conversions go ahead, a new soundbank uses the New Soundbank window's defaults.
- A menu set up by an older Nautilus gets new entries by itself the next time Nautilus starts. That also adds GLB / glTF / FBX / OBJ once; untick them in Settings and they stay off.
- Selecting many files runs them as one batch. It doesn't touch a Nautilus window you have open.
- "Create" from a folder always uses timestamp **FFFFFFFF** (the Timestamp field and any timestamp.txt are ignored, not deleted) and doesn't use the CDN / USRDIR renaming toggles. Extract doesn't use Repack All or Offline Mode.
- After **CDS Encrypt** the box stays open with each original file's name and **SHA1** (needed for the scene / object listing), with Copy buttons, until you close it.
- With **Enable Debug Logs** on, right-click jobs write to `logs\debug.log` too, their lines starting `[Right-click]`.
- **Right-click jobs always end** (1.40). The background copy of Nautilus that runs them closes a second after its last job. The **X** on the "Please wait" box stops a running job (it asks first; anything not finished isn't saved). A job that shows no progress for 20 minutes (unless it has a window open for you) is stopped, and so is the background copy if Nautilus stops responding for 10 minutes or it has nothing to do for a minute and still hasn't closed. Each stop is written to `logs\RightClickMenu.log`. Each version of Nautilus runs its own background copy, so switching versions can't leave items with the wrong one.
- Opening a copy of Nautilus from another folder: if the menu was set up by a copy that no longer exists it moves to this one by itself; if that copy still exists (e.g. a previous version) you're asked whether to switch.
- **Moving Nautilus**: the menu runs a small helper, `%LOCALAPPDATA%\Nautilus2027\NautilusShell.exe` (built when the menu is set up, with the C# compiler that comes with Windows), which remembers where Nautilus2027.exe is. If it isn't there any more, right-clicking asks whether Nautilus has been moved and lets you show where it is now (or remove the menu). Opening Nautilus from its new folder also updates the menu.

**Nautilus never stays running after it closes** (1.40): closing the Nautilus window ends the program, whatever is still open or running; if anything still holds it a few seconds later, the process is ended. Programs Nautilus starts (ffmpeg, unluac-cli) end with it, and a Lua decompile that times out really stops instead of using a CPU core until Nautilus closes. `logs\Processes.log` has a line for every start and exit of Nautilus (process id, version, and whether it is the window or a right-click job), so a Nautilus process in Task Manager can be matched to what started it.

**Dragging files between tabs:** while dragging files from Explorer into Nautilus, hold them over another tab's button for 2 seconds and that tab opens, so you can drop them there.

<h1 align="center">
   Tab 1: BAR/SDAT/SHARC TOOL
</h1>

<div align="center">
   
<img src="docs/images/tab-archive.webp" alt="BAR/SDAT/SHARC TOOL tab" />







</div>

<h2 align="center">
   Home Archive Creator
</h2>



<div align="center">
   
<img src="docs/images/tool-archive-creator.webp" alt="Home Archive Creator" />

</div>

### Important Note:
For inputs into the Archive Creator, it is recommended to use the drag-and-drop functionality from Windows File Explorer, as it has support for both folders and zip files. The "click to browse" function currently only supports choosing zip files.

#### Usage Instructions for Archive Creator:
- Drag and drop one or more folders into the application and select the desired archive type before initiating the creation process. This tool is capable of handling extensive operations, such as creating 70,000+ objects in a single operation.
- Insert an 8-byte timestamp to align with the timestamp field in your SDC, if applicable.
- The default output path for the Archive Creator tool is located adjacent to the exe in Output/Archives/. This setting can be altered in the preferences.
#### Options for Archive Creator:

##### Timestamp:
   - Enter a timestamp here. The default is FFFFFFFF. If less than 8 bytes are entered, they will be padded to 8 bytes with a prefix of 0.
   - If the field is empty or not valid hex, FFFFFFFF is used (and noted in the debug log).
   - If a timestamp.txt file is present in your input folder, this GUI field will normally be disregarded.

##### SDAT Version:
   - The NPD version of the SDAT: **4.0.0**, **3.3.0** or **2.4.0** (the SDAT's footer reads "SDATA 4.0.0.W" and so on). It is remembered separately for each type: SDAT defaults to 2.4.0 and SDAT SHARC to 4.0.0. It is greyed out for the types that make no SDAT.
   - 4.0.0 and 2.4.0 are laid out exactly like Sony's own retail SDATs: 4.0.0 with 16 KB blocks, 2.4.0 with 32 KB blocks. Header, block and footer layout and the file size match the retail files; only the keys and hashes differ.
   - All three versions give exactly the same SDAT every time for the same files and output name.

##### Same files, same archive:
   - files.txt lists every file in order of its path name (including itself), and the archive's manifest lists folders and files by name. It is made in memory and put straight into the archive (1.38): nothing is written to the folder being packed, and a files.txt already in it is left alone (the new list is used). Packing order is fixed too (see below), so a BAR or SDAT made again from the same files, timestamp and name has the same SHA1.

##### Start-up files first (1.37):
   - For each object in the folder (each RESOURCES.XML), the files the game reads when that object loads are packed first, back to back: OBJECT.XML, RESOURCES.XML, LOCALISATION.XML, then every resource in RESOURCES.XML that is not deferred (`deferred_loading` not `1`, `true` or `yes`), in the order they are listed. Everything else follows in name order.
   - On the PS3 this lets an object's start-up files be read in one pass instead of one seek per file. It matters most for big objects such as the avatar rigs, which read about 160 files spread over about 30 MB when they load.
   - The archive's lookup table is sorted by name hash on its own, so the game finds files exactly as before; only where the data sits in the file changes. Paths, compression and contents are unchanged.
   - A folder with no RESOURCES.XML (scenes, plain archives), or one whose RESOURCES.XML can't be read, is packed in name order as before.
   - BAR Secure and the SHARC types use random encryption IVs, so those differ each time.



##### Types of Archives:
- **BAR:** The most basic form of Home Archive, historically used in early retail home editions and later restricted to developer versions. These archives are the quickest to read, mount, create, and dump due to their simple zlib compression and lack of additional security layers.
- **BAR Secure:** An encrypted version of BAR used in conjunction with SHA1 in the TSS in some of the earlier pre-sharc versions of Home.
- **SDAT:** Similar to BAR but augmented with an NPD encryption layer.
- **SDAT SHARC:** A secure archive format introduced in version 1.82 to combat hacking and piracy. These are both encrypted with NPD key, and with content server key found in the TSS.
- **CORE SHARC:** First introduced in version 1.82+, this format secures local COREDATA sharc files within the client package. These are encrypted with a local key that is built into 1.82+ Retail EBOOTS (Also Online Debug aka QA EBOOTs).
- **Config SHARC:** Employed for encrypting online mode configuration files that are transmitted to clients upon initial connection. These are encrypted with the content server key but no NPD layer.

#### Rename for CDN
   - This setting when enabled will rename created object archives to suit CDN naming format if certain conditions are met:
     - The input folder must have the UUID in the name like 00000000-00000000-00000000-0000000B_T035
     - The Archive type must be set to either BAR, SDAT or SDAT SHARC.
     - If those conditions are met it will rename the output to suit online CDN use:
     - eg: Objects/00000000-00000000-00000000-0000000B/object_T037.sdat
     - eg: Objects/00000000-00000000-00000000-0000000B/object_T037.bar
    
   - This setting when enabled will also rename scenes to suit CDN naming format if certain conditions are met:
     - The input folder must have a $ in the name like Sci_Fi_Apt_A08E_30B2$scifi_T037
     - The Archive type must be set to either BAR, SDAT or SDAT SHARC.
     - If those conditions are met it will rename the output to suit online CDN use:
     - eg: Scenes/Sci_Fi_Apt_A08E_30B2/scifi_T037.sdat
     - eg: Scenes/Sci_Fi_Apt_A08E_30B2/scifi_T037.bar

#### Rename For Local
- This setting when enabled will rename objects to suit local USRDIR use if certain conditions are met:
     - The input folder must have the UUID in the name like 00000000-00000000-00000000-0000000B_T035
     - The Archive type must be set to either BAR or CORE SHARC.
     - If those conditions are met it will rename the output to suit OFFLINE and "Semi Online" use :)
     - eg: OBJECTS/00000000-00000000-00000000-0000000B/00000000-00000000-00000000-0000000B.BAR
     - eg: OBJECTS/00000000-00000000-00000000-0000000B/00000000-00000000-00000000-0000000B.SHARC
     - Scenes are not affected by this setting as there is no official format for local scene naming (afaik?) 

#### Ignore Timestamp.txt
   - Use this setting to force every archive packed in the current task to take its timestamp from the GUI field above.
   - Only really useful if you plan to use FFFFFFF for everything.
   - This setting simply saves the bother of deleting all the timestamp.txt files.   


<h2 align="center">
   Home Archive Unpacker
</h2>

<div align="center">
   
<img src="docs/images/tool-archive-unpacker.webp" alt="Home Archive Unpacker" />

</div>

### Important Note:
For the Archive Unpacker, utilizing the drag-and-drop functionality from Windows File Explorer is recommended as it has support for adding folders. Upon dragging a folder into the Unpacker drag area, it will recursively scan for any compatible archives and automatically add all of them. 

#### Usage Instructions for Archive Unpacker:
- Drag and drop one or more compatible archives or folders into the tool. It is designed to manage large-scale tasks, such as unpacking 70,000+ objects in a single operation.
- The tool generates a timestamp.txt in the output folder containing the original timestamp of the archive, which should be retained for future repacking of that folder if you dont want to have to edit timestamps field in SDC.
- The default output path for the Archive Unpacker tool is next to the exe in Output/Mapped/. This setting can be modified in the preferences.
- When unpacking objects, if the input archive includes the string "object," then the output folder name will replace this with the UUID (e.g., 00000000-00000000-00000000-0000000B/object_T037.sdat will be extracted to the 00000000-00000000-00000000-0000000B_T037 folder).
- **Extract** (was Unpack and Map) maps in up to three steps by itself (see *Mapping steps* below), each shown in the log box as it runs.
- Archives inside archives: when an extract finishes and the mapped files contain archives of their own (.bar / .sharc / .sdat, or unnamed files that start like one), a popup asks whether to extract those too. Each round runs as its own operation, as if the inner archives had been dragged in, and it asks again if those contain further archives. An unnamed inner archive is read from a copy with the right extension in Nautilus's Temp folder (deleted afterwards). The decrypted .dat an SDAT is extracted from is deleted once it is extracted.
- Newer SHARCs such as 1.86's CORE_OBJECTS.SHARC extract fully, including the object SHARCs inside it: entries encrypted despite their flag, big-endian SHARCs (the key and IV byte order is worked out per entry) and encrypted entries stored without compression are all handled. Each object .SHARC inside CORE_OBJECTS holds a normal object.

#### Options for Archive Unpacker:

##### UUID/Path Prefix:
- A UUID or a complete path prefix can be entered here, which will be appended to any paths identified during the mapping process.
- It will detect the UUID and handle it differently than a normal path prefix.
- Additionally, it will scan for any UUIDs present anywhere in the input file path and attempt to utilize them for mapping.

##### Validate Files:
- This feature is enabled by default. Disabling this option can speed up the mapping process for bulk tasks, although it is not recommended.
- If enabled, this feature will attempt to ensure that all files have been correctly dumped. It employs a combination of header/string byte-level checks and specific libraries to check media files such as mp3, wav, png, jpg.
- It also analyzes xml, json, scene, sdc, odc, etc., searching for indications of corruption, encryption, or compression.
- Lua files are checked for syntax errors with the built-in Home Lua compiler (the same one the LUA tab uses), which may occasionally result in false flags, as developers sometimes wrote non-standard Lua. However, this check is generally beneficial. An empty LUA file is a valid script and is not flagged (several official ones are empty on purpose).
- The tool will also record any 0-byte files for additional inspection. Although this sometimes results in false flags, as developers occasionally used 0-byte files, it is advantageous to flag these for further review.
- Lastly, any items with unmapped files will be logged. This check occurs regardless of whether the validate files feature is enabled. If unmapped files are detected, a _CHECK suffix will be added to the output folder name.
- Should any warnings or file validation failures occur during the validation process, a JobReport.txt will be generated in your output folder.

#### Mapping steps (1.38: no Coredata Mode / Bruteforce UUID toggles):
Extract maps each archive in up to three steps, each one only for the files the steps before left unmapped, and shows each step in the log box as it runs:
   1. **Normal mapping**: paths found inside the files, the UUID or path prefix from the box (or from the archive's path), known scene file names.
   2. **Known COREDATA file names** (what Coredata Mode did): a preset list of names for 1.8x COREDATA.SHARC/BAR, CORE_OBJECTS.SHARC, SHADERS.SHARC/BAR, LOCAL_CORE_OBJECTS.BAR, CONFIG***.SHARC/BAR, older NPBOOT.BAR, CHARACTERS.BAR, FURNITURE.BAR, DEV_ARCHIVE.BAR, DYNFILES.BAR etc., and the 0.41 "GDC" era scenes and coredata (not 0.41 Arcade BARs).
   3. **Guess the object's UUID** (what Raw Cache / Bruteforce UUID did): for SDATs with no UUID in their path, such as straight from a raw CACHE folder. A guessed UUID is only used if it names at least one more file, so a hash clash can't rename the folder to a wrong UUID. When it is used, folders are renamed as before (XXXXXX_DAT -> UUID_XXXXXX_DAT).

##### Extract for Offline:
- This setting affects only the extraction of objects; when enabled, it extracts objects into the "offline" folder structure with all files and folders at the root level. This configuration is ideal for running in extracted form on HDK builds.
- This was the standard practice until recently. If you have previously extracted objects using older tools like Gaz's HomeTool, you will be familiar with this structure. However, it is not the correct folder structure needed for rebuilding archives, so caution is advised. Only enable this option if you dont intend to repack the objects into archives.
- Given the revival of Online, this is no longer the default folder structure required, It is important to note that unlike other settings, this one does not persist between sessions.

#### Compatibility Patches:
 - This does some patches on the fly that allow newer items to work on older clients.
   - Patche 1: Every 4th byte of every MDL gets patched from 04 to 03. This allows older clients such as 1.00 to load newer MDL files.
   - Patch 2: Changes .SCENE files to use file:// links instead of file:///
   - More might be added here as they are discovered.
  
#### Delete File.txt/Manifest
 - This deletes these 2 extra custom files that are created during the packing proccess and can help with mapping.
 - These are not really needed once the item is mapped.
 - If you recreate the archive these will be recreated inside it again.
 - Enabling this option just means you wont ever see them, but they will still be there when needed

#### Repack All
- This mode sends each unpacked folder directly into the repacker tab and repacks it with the chosen settings.
- Make sure to choose the correct repack format BEFORE starting the unpack process.
- This will act like a converter - eg bulk repack sdat to bar, or sharc type sdats to normal for HDK builds.
  
<div align="center">


</div>

<div align="center">


</div>


<h1 align="center">
   Tab 2: CDS Tool 
</h1>

<div align="center">
   
<img src="docs/images/tab-cds.webp" alt="CDS Tool tab" />





</div>

This tab handles all the smaller xml files that are encrypted with their SHA1. 99.9% of the time you dont need to supply any SHA1 as it can use another method to get the IV, however in some rare cases where the file has a non standard header you might need to supply a SHA1 to decrypt. 

<h2 align="center">
   CDS Encrypter Tool
</h2>

<div align="center">

<img src="docs/images/tool-cds-encrypter.webp" alt="CDS Encrypter Tool" />

</div>

### Note:
- The CDS encrypter tool will automatically generate the SHA1 for input files and then use the first 16 bytes of that SHA1 to encrypt the file.
- CDS Encrypter tool by default will output to Output/CDSEncrypt/ next to the exe. Change this in settings.

#### Options:
- Append SHA1 to filenames: Append the original SHA1 to the output filenames. This essentially means the decryption key is attached to the file.
- Rename for CDN: If input files are named like UUID.odc or UUID_TXXX.odc this will rename them to suit CDN format (eg. Objects/9178D77B-417940EC-9BA99895-B1CA1179/object_T045.odc)

<h2 align="center">
   CDS Decrypter Tool
</h2>

<div align="center">

<img src="docs/images/tool-cds-decrypter.webp" alt="CDS Decrypter Tool" />

</div>

### Note:
- CDS Decrypter Tool can decrypt almost all ODC / SDC / SceneList xmls wihout any SHA1 provided. It uses an exploit to "work backwards" and "guess" the IV used.
- This exploit will work as long as the header of the xml has one of several expected byte sequences. 
- In rare cases where there is a modified header you will need to supply a sha1 for decryption, this can be supplied either in the filename, or typed into SHA1 input box.
- If any SHA1 is typed into input box it will override the SHA1 found in filename if one exists.
- CDS Encrypter tool by default will output to Output/CDSDecrypt/ next to the exe.


<div align="center">


</div>

<div align="center">


</div>

<h1 align="center">
   Tab 3: HCDB / SQL Encrypter / Decrypter
</h1>

<div align="center">

<img src="docs/images/tab-hcdb.webp" alt="HCDB / SQL Encrypter / Decrypter tab" />





</div>

### Notes:
- Playstation Home HCDB object catalogues are natively SQL files that are LMZA compressed to a segs file which reduces the filesize by about 80%.
- Then that segs file (compressed SQL) is encrypted in a similar way to SDC/ODC with the first 16 bytes of the segs SHA1 used as the encryption IV.
- The segs compression is built in (no external exe) and writes exactly the bytes Sony's own lzma_segs tool does, so an HCDB made here has the same SHA1 as one made with Sony's tool.
- You don't need the segs file's SHA1 to decrypt: without one, Nautilus works out the IV from the segs header. With the SHA1 in the file name or typed in, that is used.
- Smaller HCDB for EBOOT v47 and later: in the DB Editor's Bulk Editor, **Remove SHA1 Column (EBOOT v47+)** takes the `OdcSha1Digest` column out of the Objects table (about 20 bytes of random, uncompressible data per object, roughly a quarter of the HCDB download for a full catalogue). EBOOT v47 loads SDC / ODC files without a SHA1 and works with the column or without it; stock EBOOTs need it, so **Add SHA1 Column Back (empty)** puts an empty one back. EBOOT v48 also works without the `ArchiveTimeStamp` and `Version` columns (a missing Version reads as 0). The DB Editor and its exports work with any of the three missing.


</div>

<h1 align="center">
   Tab 4: DB Editor
</h1>

<div align="center">

<img src="docs/images/tab-db-editor.webp" alt="DB Editor tab" />




</div>

### Features:
- Open PS Home Object Catalogue SQL files and Add/Remove items
- Import SQL, Export to old style XML which is stil supported in new versions. It not known if there is a limit on item count in XML style catalogue.
- Shows plaintext hex timestamp and sha1 in GUI so its easier to read and edit data, No need to worry about converting data types anymore.
- It will convert data entered to int and 20 byte blob or whatever is needed when you click "Add Item". 
- Edit existing sha1, timestamp, version, keyname, value fields and simply press enter to save changes back to SQL instantly. 
- Export to 4 x HCDB, one for each region when finished editing SQL (Gives you SHA1 for TSS when you export to HCDB)
- Jump to and load any UUID or index, to load a range of indexes put in 2 values hyphen separated like 71345-71435). Loading more than 100 at a time will make GUI slow.
- Delete any item or range of items in same way as loading, enter hyphen separated values, it will reorder all remaining items to suit.
- Adding items - By default it will autofill next index, If you override this with existing UUID or index, if it does exist already it will ask if you want to replace the item.
- Verifies all fields are correct format, that UUID is 8-8-8-8, SHA1 is 20bytes etc 
- Easy add option, Drag in ODC, plaintext or encrypted and it will autofill out UUID, Timestamp, Version, SHA1 fields.
- Deleting items renumbers every table that uses the Object Index, so items and their metadata always stay lined up.
- Edits are saved per metadata row, so editing one row never changes another row with the same keyname.
- Add / Replace runs as one transaction and checks for UUID clashes first, so a failed add can't leave a half-written item.
- Timestamps show as 8 hex digits (e.g. FFFFFFFF) however they are stored in the SQL. This also applies to the CSV export.
- Dragging in an ODC that has no timestamp fills in FFFFFFFF.
- Export HCDB uses the built-in segs compression (see the HCDB tab).
  
</div>


#### DB Editor Usage
- First you will need to Decrypt your HCDB to SQL once with HCDB tab (the SHA1 is only needed when Nautilus can't work out the key from the file itself)
- Then in DB editor Tab open the SQL - You can keep editing and repacking this same SQL from now on.
- To add an item, Drag in the ODC. It does not matter if its encrypted or plaintext. This will set all top row fields correctly.
- Alternatively you can enter in top row details manually.
  - The Fields with NULL do not need to be touched normally, just enter your new items UUID, Version and SHA1.
  - The Object Index should automatically get set to the next available index when you load an SQL.
  - When you click Add Item the Object Index will increment by 1 to the next available index.
  - Note: If needed double clicking the UUID textbox on top row will generate a random UUID.   
- Once top row fields are set, then choose type in first keyname dropdown such as CLOTHING, FURNITURE, MINIGAME etc.
- This will fill out all other required fields with default values making it easy to see what needs to be set for each type.
- Choose subtype in first Value dropdown, CHAIR, HAIR etc. Subtype Options will change depending on which Keyname was chosen.
- For entitlement it sets CLOTHING and FURNITURE as LUA_REWARD by default.
- Note: IF you try to add an item with an existing object index or UUID, it will ask if you want to replace the existing item. 
- When you have set the dropdown menus click Add Item. If you have more items to add repeat the above.
- When all items have been added, click Export HCDB, it will create all 4 HCDB files and provide the segs SHA1 aka HCDB decryption key (Needed for TSS) 
 


### Bulk Metadata Editor
- Add new Metadata fields to all items easily
- Simple Find and Replace for Metadata values
- Add metadata based on matching an existing metadata keyname or value.
- Allows applying some experimental patches to all items


<div align="center">

<img src="docs/images/window-bulk-editor.webp" alt="Bulk Metadata Editor" />


</div>

<h1 align="center">
   Tab 5: SceneList Viewer/Editor
</h1>

<div align="center">

<img src="docs/images/tab-scenelist.webp" alt="SceneList Viewer/Editor tab" />

</div>

<h1 align="center">
   Tab 6: TSS Viewer/Editor
</h1>

<div align="center">

<img src="docs/images/tab-tss.webp" alt="TSS Viewer/Editor tab" />


</div>

<h1 align="center">
   Tab 7: SceneID Generator / Decrypter
</h1>

<div align="center">
   
<img src="docs/images/tab-sceneid.webp" alt="SceneID Generator / Decrypter tab" />


</div>

### Note:
Scene IDs, also known as Channel IDs, are critical for instancing in PlayStation Home. If two scenes share a Scene ID listed in SceneList.xml, players will be placed into the same instance. Generally, each scene must have a unique Scene ID, although under certain conditions where scenes are VERY similar, sharing IDs may be feasible.

<h2 align="center">
  Scene ID Generator
</h2>

<div align="center">
   
<img src="docs/images/tool-sceneid-generator.webp" alt="Scene ID Generator" />

</div>

#### Usage:
- Enter a number between 1 and 65535 and click 'Encrypt'.
- The tool also accepts hyphen-separated ranges for bulk generation.

#### Options:
- Legacy Mode, when activated, facilitates the decryption of early type IDs suitable for earlier Home builds.
- Generally, this setting does not require modification; keep it on default (Disabled) for newer Home versions.

<h2 align="center">
   Scene ID Decrypter
</h2>

<div align="center">
   
<img src="docs/images/tool-sceneid-decrypter.webp" alt="Scene ID Decrypter" />

</div>

#### Usage:
- Enter one or more Scene IDs (separated by spaces, commas, or lines).
- You can also drag a plaintext SceneList.xml into the right-hand side of the tab, and it will parse and decrypt all IDs. Ensure not to drag the XML directly onto the textbox.

#### Options:
- Legacy Mode, when activated, facilitates the decryption of early type IDs suitable for earlier Home builds.
- Generally, this setting does not require modification; keep it on default (Disabled) for newer Home versions.


<div align="center">


</div>

<div align="center">


</div>


<h1 align="center">
   Tab 8: LUA / LUAC TOOL
</h1>

<div align="center">
   
<img src="docs/images/tab-lua.webp" alt="LUA / LUAC TOOL tab" />


</div>

<h2 align="center">
  Home LUA Compiler
</h2>

<div align="center">

<img src="docs/images/tool-lua-compiler.webp" alt="Home LUA Compiler" />

</div>

This Tool parses and/or compiles LUA to LUAC for Playstation Home with a built-in copy of Home's own Lua compiler (Lua 5.1.1 with Home's settings, no exe needed). Its output is byte for byte the same as Home's compiler, with and without debug info, and scripts that don't compile fail with the same error message. Generally not much point in compiling LUA to LUAC for home but parsing it to check for syntax errors can be useful.

Both the compiler and the decompiler also take Objects and Scenes as zips, BAR, SDAT or SHARC archives (1.40): they are unpacked (BAR / SDAT / SHARC extracted and mapped by the Archive tab), the LUA or LUAC files in them are listed with tick boxes (Select All / None), and only the chosen ones are kept, in `Output/Objects/NAME`. See the converter tabs' notes for the details.

### Note: 
If you have the "Validate Files" option enabled in TAB 1 mapper tool it will automatically check all mapped LUA files for errors with the same built-in compiler.

### Usage:
- Drag LUA files or folders containing LUA files into the tools drag area.
- It will scan all sub folders recursively for LUA files and add all to the current task

### Options:
- Parse Only: This will just run all LUA files through the compiler without writing anything. This will log any syntax errors found in the gui text area. An empty LUA file is a valid script.
- Strip Debug Info: When compiling LUA to LUAC this option removes the extra debug information (like luac -s) - stripping this information potentially makes future modification more difficult and adds a small bit of security. 

<h2 align="center">
   Home LUAC Decompiler
</h2>

<div align="center">
   
<img src="docs/images/tool-luac-decompiler.webp" alt="Home LUAC Decompiler" />

</div>

### How it works:
Home ships its scripts stripped (no local names or line numbers). The decompiler works out each function's local variables from the bytecode, gives them readable names from how they are used (`self`, `i`, `k, v`, a field or function name such as `local position = self:GetPosition()`), and decompiles with its built-in C# port of unluac (no Java needed).

### Proof:
Every decompiled script is recompiled with Home's compiler and compared with the original, function by function. Scripts where every function recompiles to identical bytecode are written to the output folder as NAME.LUA; any script with a function that does not goes to the CHECK subfolder, and the log names the functions to look at. On a run over 22,356 Home scripts (371,573 functions), 99.917% of functions were proven identical.

### Usage:
- Drag LUAC files or folders containing LUAC files into the tools drag area.
- It will scan all sub folders recursively for LUAC files and add all to the current task

### Decompiler:
- Custom (built in) is the only engine.
- A function unluac can't turn into code that compiles is replaced by a marked placeholder (`NAUTILUS_UNDECOMPILED`, with unluac's attempt kept above it as a comment), so the rest of the file is still decompiled and proven.
- Optional unluac-rs fallback: put `unluac-cli.exe` (from https://github.com/x3zvawq/unluac-rs/releases, MIT) in the dependencies folder. For any function unluac gets wrong but unluac-rs gets right, its version of just that function is used, with the same restored names, and kept only if everything still verifies.

<div align="center">


</div>

<div align="center">


</div>

<h1 align="center">
   Tab 9: MDL / HKX Tool
</h1>

<div align="center">

<img src="docs/images/tab-mdl-hkx.webp" alt="MDL / HKX Tool tab" />

</div>

### Notes for the MDL / ANI / ATMOS / EFX / AGF tabs:
- Debug log: with **Enable Debug Logs** on in Settings, these tabs and the Soundbank tab write detailed information to logs\debug.log next to the exe:
  - each run's settings (format, scale, speed, encoding, output folder, overwrite rule) and the app / OS / .NET / culture;
  - for every file: size, date, SHA-1 and first bytes, its full Inspect text, the time taken, the result and every detail line;
  - every output file (and the files written beside it) with its own Inspect text;
  - errors in full, with the exception type and stack trace;
  - Inspect reports, and Preview loads (time taken, layers, meshes, triangles, playback info).
  - Nothing is written while the setting is off.
  - The logs folder is created when needed.
- Every tool on these tabs takes Objects or Scenes as zips, BAR, SDAT or SHARC archives (1.40), folders or single files. Folders are scanned recursively for files the tool can use.
- A dropped or browsed archive is unpacked into Nautilus's Temp folder. BAR, SDAT and SHARC are extracted and mapped by the Archive tab exactly as if you had dragged them there (normal mapping, then the COREDATA list, then the UUID guess; one archive at a time). Archives inside them are left as they are.
- If a dropped object has more than one usable file (several LODs, clips, skeletons, scripts etc.), a picker opens so you can tick the ones to add. It has Select All / None / Best LODs only. Files the object scan doesn't describe (LUA, LUAC, CDATA, images...) are listed with their size and path; the catalogue thumbnails start unticked.
- From an archive, only the chosen files are kept, in a new `Output/Objects/NAME` folder (never over an existing one: `NAME (1)`, `NAME (2)`...), with the folder layout kept and the object files they need to convert properly: the object's XML files and skeletons, all its textures for a model, a collision's scene, a sky's cloud data, a scene's sky, effects and probes. The Temp folder is then deleted. The list's log says what was kept and where.
- The drop areas and the list / log boxes under them both take drops.
- Every converter works both ways: convert out to an open format, edit it in Blender / a text editor / an image editor, then convert it back.
- Inspect shows what is in each listed file without converting anything.
- Results go to that tab's output folder (set in Settings), with one folder per tool and format, e.g. Output/MDL_HKX/MDL/GLB/.
- Corrupt, missing or half-finished XML and data files are reported in the log and skipped, they do not stop the rest of the task.

<h2 align="center">
   Model Converter
</h2>

<div align="center">

<img src="docs/images/tool-model.webp" alt="Model Converter" />

</div>

#### Usage Instructions for Model Converter:
- Drag in Object zips, folders or MDL / GLB / FBX / OBJ files, choose the output format and click Convert.
- MDL -> GLB / FBX / OBJ: meshes, materials and DDS textures are exported so the model can be opened in Blender.
- GLB / FBX / OBJ -> MDL: build a Home MDL from your own model. If it has bones, a face or the form of a person, Nautilus asks what to do with them (see below).
- Results go to Output/MDL_HKX/MDL/ next to the exe by default. Change this in Settings.

#### Options for Model Converter:
##### Output Format:
   - **MDL (HM)**, **MDL (MR04 GDC)**, GLB, FBX or OBJ.
   - **MDL (HM)** is the current Home model type; **MDL (MR04 GDC)** is the older HDK's model type (the one THE_HUB.MDL uses). Either can be made from GLB / FBX / OBJ, and MDL -> MDL converts between them: an MR04 model to HM, or an HM model to MR04.
##### HM Version:
   - For MDL (HM) output, choose the version to write: 1.01, 1.02, 1.03 or 1.04 (the default). It doesn't apply to MR04 or to files exported to GLB / FBX / OBJ.
##### MR04 notes:
   - MR04 is written for static models (scenery, props). Skinned models, blend shapes and cloth are stored in separate records in that type which the converter doesn't write; it refuses them instead (use an HM version).
   - Each MR04 file is read back after writing and checked against the model (geometry, vertex layout, materials and textures). The layout follows THE_HUB.MDL; an HM model rewritten as MR04 has not yet been tested in an old Home build.
##### Scale %:
   - 0.10 to 10000.00 with up to two decimals (default 100 = as is). The model is scaled about its origin (0, 0, 0), the point Home places it by, so it keeps its place and its collision, scaled by the same amount, still lines up.
   - Beside it is how tall the model will be in Home, in metres: the one on the clicked line, or the first one. Point at it for the width and length too.
   - Home's own avatars are 1.82 m (male) and 1.74 m (female). The report gives every MDL's size in Home.
   - Vertex positions and bounding spheres are scaled; materials, textures, normals and UVs stay the same. It applies to every output, including the same type as the input (MDL (HM) -> MDL (HM) keeps the source's HM version).
   - Skinned models (with bones) can be scaled too: scale their skeleton (SKN) and animations (ANI) by the same % on the ANI / SKN tab so the mesh stays on its bones. When an MDL is exported to GLB / FBX with its skeleton and clips, those are scaled with it. Models with cloth can't be scaled (that extra position data isn't rewritten).
##### Max Texture Size:
   - Sets the maximum texture dimension used when converting to or building an MDL. Larger textures are resized while keeping their aspect ratio.
   - **As is** keeps the original texture dimensions and does not resize them.
##### Specular (shine):
   - Building an MDL from GLB / FBX / OBJ, a surface's specular map is used as it is. A surface without one points at Home's own `\tools\generic_shared_textures\placeholder_s.dds`, which is black (no shine): the same thing Home's own models do. Roughness and metallic maps are not specular maps and are left out.
   - MDL -> GLB / FBX -> MDL keeps every material setting, texture path and texture exactly as it was.

##### Models with bones or animations:
   - When a GLB, FBX or OBJ has bones, a face or the form of a person, Nautilus says what it found and asks what to make of it. It also looks for animations next to the model, or in a folder called Animations there: GLB and FBX files for the same bones, such as Mixamo's *Without Skin* downloads, and ANI files for avatars.
   - **Full body suit with its animations** makes the whole object. The rig editor opens first, to check the points. The animations are moved onto the avatar's skeleton and put in the boxes by their names: walk, run, idle, turns, and dances and the rest in the emote menu (five at most). *Change Animations* on the next window shows all of them.
   - **Only the model, rigged for an avatar** makes an MDL on the male or female avatar's skeleton, for clothes. It opens the rig editor too.
   - **Convert it completely, as it is** writes the MDL with its own skeleton (SKN), and its animations (ANI) in an ANIMATIONS folder. For things that aren't worn, such as companions.
   - **No skeleton** makes a still model.
   - **Height in Home** is for the last two: type a height in metres, or click *As It Is*. The skeleton and animations are scaled with the model. A model that would be over 10 m or under 10 cm was surely made in other units, so it starts at an avatar's height. Worn models always get an avatar's size.
   - Animations need bones with names Nautilus knows (the same ones as below). The avatar's face moves along when the file has it: shapes that change over time (as from a face recording), or bones for the jaw and the eyes. A file that only moves a face goes in the emote menu, with Home's idle body. What the file doesn't move does what it does when an avatar stands still, and walking and running always use Home's own face. **Convert it completely** has no face movement, because Home only moves the faces of avatars.
   - Models that are on the avatar's skeleton already, and models without bones or a face, are converted without asking. Right-click jobs never ask: the menu has an entry for each answer. A part without skin weights that hangs on a bone, such as a robot's arm, moves with that bone.
##### Rig editor:

<div align="center">

<img src="docs/images/window-rig-editor.webp" alt="Rig editor" />

</div>

   - Nautilus finds the hips, knees, elbows, eyes, lips and so on by itself: from the model's bones, from its face shapes, or from its form alone when it has neither. Drag any point to correct it, from the front or the side, for the body and for the face. The arrow keys move the picked point a little, Ctrl+Z puts it back.
   - Beside it is the result on the avatar's skeleton, standing, walking, waving or making faces. It follows every change.
   - The model is bent from the pose it was made in (T-pose, A-pose) into the avatar's, and arms, legs and back get the avatar's lengths, because Home's animations need that. The head keeps its shape and size.
   - **Skin weights from the file** are used when its bones are known: Mixamo, Unity, VRM / VRoid, Unreal, Rigify, Maya, 3ds Max Biped, Source, Daz, Character Creator, MikuMikuDance, Second Life and XNALara names. Otherwise the weights are worked out from the points and the avatar's own body.
   - **Face movements:** the model's own shapes, the avatar's (copied onto the model's face by the points), or both. A mouth that opens by a jaw bone keeps doing so. All of Home's own expressions, talking and blinking work with them. **Parts** says what goes into the model and what moves with the face. Untick hats and glasses there.
   - **Triangles** is the most the model may have. A dressed avatar in Home has about 12,000 and Home's own full body suits have 12,000 to 18,000, so heavier models start at 18,000. Type a number, or click one of the buttons; *All* leaves the model as it is. The preview shows the result. The face loses the least, and texture, bones and face shapes stay as they are. LOD2 has 45% of it and LOD3 15%, as in Home's own; the list above the result shows each of them. A full body suit is still made lighter when it is bigger than Home's own.
   - **Make MDL** converts it to NAME_LOD1.MDL, NAME_LOD2.MDL and NAME_LOD3.MDL, which share one TEXTURES folder. **Full Body Suit** makes the whole object, as Export Fullbodysuit on the Avatar tab does.
   - **Turn** and **Tip** are for models that look the other way or lie down.
##### Blend shapes (face movements):
   - Shapes in a GLB or FBX are written into the MDL when the model has bones. An MDL's shapes come out in GLB and FBX too, and go back unchanged.
   - Home moves a face by the names of its shapes, 43 in all: `blink_l`, `blink_r`, `jawopen`, `lipcornerpuller_l`, `oo`, `ee` and so on. On an avatar model, names from other programs are changed to these: ARKit (also Ready Player Me, VRChat face tracking), MetaHuman, Character Creator, Mixamo Fuse, Daz, VRM / VRoid, MikuMikuDance, the Oculus / VRChat mouth shapes and FACS numbers. A shape for both sides is split in two where Home has two. The log says what was made from what.
   - The game moves the shapes of a model's first mesh, and the eyelids and jaw in one more mesh each (eyelashes, lower teeth). Nautilus puts the meshes in that order and names them.

#### Buttons:
- Convert: Convert all listed models.
- Inspect: Show meshes, vertices, materials and textures for each listed file.
- Preview: Open the 3D viewer on the listed models.
- Rig for Avatar: Open the rig editor for the file on the clicked line (or the first one).

<h2 align="center">
   Collision Converter
</h2>

<div align="center">

<img src="docs/images/tool-collision.webp" alt="Collision Converter" />

</div>

#### Usage Instructions for Collision Converter:
- Drag in Object zips, folders, HKX collision files or model files (MDL / GLB / FBX / OBJ).
- HKX -> OBJ / GLB / FBX: export collision geometry from older Havok 3.3 files and newer Home/Havok files for viewing or editing.
- Model -> HKX: turn any model into a Havok collision file.
- HKX exports contain the visible collision geometry; physics-specific data such as MOPP structures, filters and simulation properties are not represented in OBJ / GLB / FBX.
- Results go to Output/MDL_HKX/HKX/ next to the exe by default.

#### Options for Collision Converter:
##### Output Format:
   - **HKX (5.0)**, **HKX (3.3 GDC)**, GLB, FBX, OBJ or JSON.
   - **HKX (5.0)** is Home's Havok 5.0.0 collision; **HKX (3.3 GDC)** is the older Havok 3.3.0 collision (the one THE_HUB.HKX uses). Both directions work for HKX files, collision JSON and models:
     - 3.3 -> 5.0: MOPP mesh bodies become 5.0 mesh bodies with the same vertices and triangles; MOPP code is regenerated.
     - 5.0 -> 3.3: written as native 3.3 MOPP / simple-mesh bodies with the same triangles, laid out like THE_HUB.HKX (MOPP code generated and checked against every triangle). Convex and primitive shapes become closed triangle meshes, since the 3.3 output uses mesh bodies only. A file of convex bodies only is still written as 3.3 convex bodies.
     - Model -> HKX (3.3 GDC): the collision is generated as for 5.0, then written as 3.3.
     - Every body is written static; physics materials, collision filters and dynamic motion are not carried over. Round trips of THE_HUB.HKX and SODIUM_MAIN.HKX (3.3 -> 5.0 -> 3.3 and 5.0 -> 3.3 -> 5.0) keep every triangle.
     - The 3.3 writer has been checked by reading its output back, not yet in an old Home build.
   - A collision JSON converted back with the HKX version it came from is restored byte-for-byte.
##### Scale %:
   - 0.10 to 10000.00 with up to two decimals (default 100 = as is). The collision is scaled about the world origin, so it lines up with a model scaled by the same amount on the Model Converter.
   - An HKX (5.0 or 3.3, including after a version conversion) is scaled in place: rigid-body positions, centres of mass and radii, and every shape's lengths (convex vertices and planes, boxes, spheres, capsules, mesh vertices, convex radii); MOPP origins and quantisation scales are adjusted so the MOPP code itself stays valid unchanged. Names, materials and filters aren't touched. A shape type it doesn't know stops the scaling instead of being left unscaled.
   - Collision made from a model is generated at the model's own size (so floors, steps and reachability are judged as they are), then scaled.
   - Applies to OBJ / GLB / FBX / JSON output too.
##### Complexity:
   - Controls the detail used when generating HKX collision from a model. It does not change the detail of an HKX being exported to OBJ / GLB / FBX.
   - 1 = fewest, biggest boxes (smallest file).
   - 2 = verified working in Home (recommended for a simpler collision).
   - **As is** = preset 5, the highest-detail / closest-fit generated collision. This is the default; it can be slower and produce larger files.
   - **As is** means use the highest-detail generation preset, not copy the source render mesh or preserve the original HKX physics data verbatim.

#### Buttons:
- Convert: Convert all listed files.
- Inspect: Show details for each listed collision or model file.
- Preview: Show collisions as shapes. For models, it shows the collision this converter would make at the chosen complexity, and the scene's original collision too when it is found.

### 3D Preview Window
- Left-drag: look around (the camera turns where it stands), Right / Middle-drag: pan, Wheel: zoom.
- W/S: forward / back, A/D or Left/Right: strafe, Up/Down or E/Q: up / down, J/L and I/K: turn.
- Moving starts slowly and builds to full speed over 1.5 seconds of holding the key.
- Shift: faster, Ctrl: slower, F or R: reset view.
- T: textures on / off, B: back faces, G: floor grid.
- Each layer (model, collision, emitters, lights etc.) can be shown or hidden from the layer bar at the top.
- If the list has more than one file, the file on the line you clicked opens first and you can step through the rest.
- Files that move (EFX particles, ANI clips) get a play bar: Play / Pause, back to start, speed (0.1x - 4x) and a time slider. Space: play / pause, comma / full stop: step one frame.

<div align="center">


</div>

<div align="center">


</div>

<h1 align="center">
   Tab 10: ANI / SKN Tool
</h1>

<div align="center">

<img src="docs/images/tab-ani-skn.webp" alt="ANI / SKN Tool tab" />

</div>

<h2 align="center">
   Animation Converter
</h2>

<div align="center">

<img src="docs/images/tool-animation.webp" alt="Animation Converter" />

</div>

#### Usage Instructions for Animation Converter:
- Drag in Object zips, folders or ANI / GLB / FBX files, choose the output format and click Convert.
- ANI -> GLB: exact conversion, with the skeleton and a skinned model found beside it, so you can play it in Blender.
- ANI -> FBX: baked at 30 fps (plus every original key time, and extra keys where the curve turns fast), skinned.
- GLB / FBX -> ANI: one ANI per animation / take in the file.
- The matching skeleton is found automatically: from the object, the files beside it, or the built-in avatar rigs.
- Results go to Output/ANI_SKN/ANI/ next to the exe by default.

#### Options for Animation Converter:
##### Output Format:
   - ANI, GLB or FBX.
##### ANI Encoding:
   - When ANI is selected as the output format, choose how the keys are stored:
   - **Full**: Full Hermite, float keys (32 bytes each), exact.
   - **Half**: Half Hermite, half-float keys (16 bytes each), about half the size; rotations stay within about 0.06 degrees. Any channel half precision would change more than that (for example a root that travels far) is kept full automatically.
   - **Packed**: the smallest; quantised the way the game's own clips are: each channel gets a transform along the main axes of its motion, its own bit count per component, and for rotations one quaternion component rebuilt from the others. Every channel stays within about 0.06 degrees and 0.5 mm of the source (checked after writing); a channel that can't be packed (for example a root that travels more than 2 m) is written half or full instead. On the 28 sample game clips, re-encoding gave 39-108% of the original game file size (game clips are packed already); on a 3-second, 81-joint baked walk it gave 26% of Full, and 13% with Normal key reduction. This writer is checked against the reader and the shipped clips' layout, not yet in the game: test a converted clip in Home before relying on it.
##### Scale %:
   - 0.10 to 10000.00 with up to two decimals (default 100 = as is). Joint translations and root motion are scaled; rotations and joint scales stay the same. Use the same % as the skeleton and model the clip goes with.
##### Speed %:
   - 1 to 400 with up to two decimals (default 100 = as is). 200 plays twice as fast (half as long), 50 at half speed.
   - Key times and slopes are rescaled, so the poses are exactly the same, only reached sooner or later. Root motion covers the same distance in the new time.
   - Applies to every output, including ANI -> ANI, so a clip can be added and exported at another speed. 200% then 50% gives back the original.
##### Keys (key reduction):
   - Key reduction for ANI output. Exports from Blender and similar tools usually have a key on every frame; reduction removes the keys that the curve through the others already reproduces. The kept keys are unchanged.
   - **Off** keeps every key. **Fine** keeps rotations within about 0.02 degrees and positions within 0.25 mm, **Normal** (recommended) within about 0.06 degrees and 1 mm, **Strong** within about 0.25 degrees and 4 mm.
   - On a 3-second, 81-joint baked walk, Normal reduction with Half Hermite gave 21% of the Full Hermite size, and with Packed 13%.
##### Space savings in every encoding:
   - Key times are stored as byte or short steps when the keys sit on a regular grid, as in game clips (1 or 2 bytes per key instead of 4). In Half and Packed, times may move onto the grid by up to 0.02 ms.
   - Repeated constant values (scale 1, visibility 1, zero offsets) are stored once and shared (constant-indexed channels).
##### Root motion:
   - Clips with locomotion (root motion) data keep it through ANI -> ANI, ANI -> GLB / FBX -> ANI. Home uses it to move the avatar root; without it a walk clip plays in place.
##### Extra channels:
   - Many game avatar clips also carry channels other than rotate / translate / scale: Maya's "visibility" on every joint, and two more unnamed ones. These have no glTF / FBX curve; they are kept in the clip's Home data and put back on GLB / FBX -> ANI (through Blender too, with Custom Properties).
   - Packed game clips store rotations slightly short of unit length (down to 0.86); Home normalises them after evaluating. GLB / FBX export normalises each key, so other programs see proper rotations.
##### Working in Blender:
   - Set Blender's frame rate to the clip's (ANI -> GLB / FBX notes it, usually 30 fps) **before** importing; at Blender's default 24 fps the motion is resampled on export.
   - Tick **Include > Custom Properties** when exporting (glTF or FBX) to keep the clip's Home data (root motion, clip flags). The skeleton key and joint data are kept on the bones.
   - Without Custom Properties, a skeleton whose joints match an SKN beside the file or a bundled avatar rig gets that rig's key, joint order, joint flags and (FBX without a mesh) bind pose back automatically.
   - Blender FBX quirks are handled: the "_end" leaf bones (Add Leaf Bones) are left out and the 100x unit scale on the armature is taken out.
   - A clip animated from frame 1 starts 1/30 s late in the export; it is shifted to start at 0 so it doesn't hold its first pose in Home.
   - Blender ignores the curve slopes stored in a glTF file and puts its own automatic handles on the keys. ANI -> GLB therefore adds a key on every frame of longer spans (exact points of the same curve; GLB -> ANI removes them again), so held poses don't sag in Blender.
   - Tested with Blender 5.0: avatar clips round-trip within 0.001 degrees (GLB at 30 fps) or 0.05 degrees (FBX), and a rig built and keyed in Blender converts exactly, stepped (Constant) keys included. The sample game clips go through Blender (import, export, back to ANI) within about 1 degree; motion faster than a frame (one sample clip turns a forearm 13 degrees in 4 ms) can't survive Blender's per-frame export.

##### Limits (from the Home runtime):
   - At most 128 animated joints and 512 channels per clip; the converter refuses clips beyond that instead of writing files Home would reject.
   - Skeletons for animation can have at most 168 joints (GLB / FBX -> SKN refuses larger ones).
   - glTF STEP curves are held (each value is kept until the next key) rather than blended.

#### Buttons:
- Convert: Convert all listed clips.
- Inspect: Show joints, channels, keys and the matching skeleton / model for each listed file.
- Preview: Play the clip on its skeleton. Bones are drawn as lines (root red, moving joints yellow, still joints grey).
  - If a skinned model is found beside it, it moves with the clip and is drawn see-through so the bones show.
  - For GLB / FBX files with several animations, the first one plays.

<h2 align="center">
   Skeleton Converter
</h2>

<div align="center">

<img src="docs/images/tool-skeleton.webp" alt="Skeleton Converter" />

</div>

#### Usage Instructions for Skeleton Converter:
- Drag in Object zips, folders or SKN / GLB / FBX files.
- SKN -> GLB / FBX: exported with a skinned model that uses it, when one is found beside it.
- GLB / FBX -> SKN: build a Home skeleton.
- Results go to Output/ANI_SKN/SKN/ next to the exe by default.

#### Options for Skeleton Converter:
##### Scale %:
   - 0.10 to 10000.00 with up to two decimals (default 100 = as is). The bind-pose joint offsets are scaled; rotations and joint scales stay the same. Use the same % as the skinned model and its clips.
##### Output Format:
   - **SKN**, **SKN (legacy)**, **SKN (extended)**, GLB or FBX.
   - **SKN** leaves the input skeleton unchanged. This is the default and is the right choice when you do not need to change the face-rig generation.
   - **SKN (legacy)** converts a recognised standard male or female extended face skeleton to the legacy face rig.
   - **SKN (extended)** converts a recognised standard legacy male or female face skeleton to the extended face rig. Both directions reproduce the reference rigs exactly.
   - The extended face profiles contain 15 additional joints and also change one existing joint's parent. Downgrading therefore removes joints and changes the hierarchy; review the confirmation warning before continuing.
   - Profile conversion is only performed for recognised standard face rigs. Custom or modified skeletons are not guessed or rebuilt from a reference profile. The supplied body skeletons are identical between the tested generations and do not need conversion; the standalone male bind skeleton has no matching newer reference in the supplied set.

#### Buttons:
- Convert, Inspect, Clear as above.
- Preview: Show the skeleton's bones and joints in the bind pose, with the skinned model found beside it.

<div align="center">


</div>

<div align="center">


</div>

<h1 align="center">
   Tab 11: ATMOS / CDATA Tool
</h1>

<div align="center">

<img src="docs/images/tab-atmos-cdata.webp" alt="ATMOS / CDATA Tool tab" />

</div>

<h2 align="center">
   ATMOS Converter
</h2>

<div align="center">

<img src="docs/images/tool-atmos.webp" alt="ATMOS Converter" />

</div>

ATMOS files are the skies of Home scenes: sky dome, sun, fog and clouds. The cloud sprites themselves are stored in the .CDATA beside it.

#### Usage Instructions for ATMOS Converter:
- Drag in Scene / Object zips, folders or ATMOS / PROBE / SCENE / JSON / GLB / FBX files.
- ATMOS -> JSON: every setting, converts back exactly.
- ATMOS -> GLB / FBX: sky dome, sun, wispy clouds and every cloud sprite as a textured card, to edit in Blender.
  - Sizes are in Home units (metres) and the sky is several km across, so zoom out in Blender and raise the camera's clip end.
  - All settings are saved in a NAME.atmos.json beside the model (and inside the GLB). Keep it with the model to convert back.
- JSON / GLB / FBX -> ATMOS + CDATA: moved / reshaped clouds and a moved sun are taken from the model.
- .PROBE files can be converted or edited in the same way; when PROBE is picked, the selected probe format/version is written back.
- .SCENE files convert the sky and probe they use (ATMOS picked copies them out).
- Scene zips without a sky are not added to this tool.
- Results go to Output/ATMOS_CDATA/ATMOS/ next to the exe by default.
- Scale % (second row, 0.10 to 10000.00, two decimals, default 100):
  - Scales the sky about the origin, like the MDL and HKX tools. Use the same % to keep a scene and its sky together.
  - Fog distances and heights, the cloud dome, sprite clouds and every particle cloud (position, size, sprites) are scaled. Height fog density is divided by the scale.
  - Colours, brightness and the sun's direction and size are unchanged.
  - The CDATA bytes stay the same, because sprites are stored relative to their cloud's size.
  - Works for ATMOS -> ATMOS too.

#### Buttons:
- Convert: Convert all listed files.
- Inspect: Show the sky type, sun, fogs and clouds (or a probe's lights, or a scene's sky and probe).
- Preview: Open the 3D viewer on the sky.

<h2 align="center">
   CDATA Converter
</h2>

<div align="center">

<img src="docs/images/tool-cdata.webp" alt="CDATA Converter" />

</div>

#### Usage Instructions for CDATA Converter:
- Drag in Scene / Object zips, folders or CDATA / ATMOS / JSON / CSV / PLY / OBJ files.
- The CDATA is read with the .ATMOS beside it.
- CDATA -> JSON, CSV (spreadsheet) or PLY (point cloud for Blender / MeshLab / CloudCompare). One sprite per row / point, in world positions, with its cloud number and baked shading.
- JSON / CSV / PLY / OBJ -> CDATA + ATMOS: move, add or delete sprites, and the counts and addresses are rebuilt for you. Keep the sky's .ATMOS beside the file.
- Results go to Output/ATMOS_CDATA/CDATA/ next to the exe by default.
- Scale % (second row): the sprites are scaled with their sky. CSV / PLY / JSON positions come out scaled, and the .ATMOS written beside the output is scaled too.
- ATMOS and CDATA have one version each. The older GDC build has neither: its sky is just a texture named in the scene settings. So there is no old type to choose.

#### Options for CDATA Converter:
##### Output Format:
   - CDATA, JSON, CSV or PLY.

#### Buttons:
- Convert: Convert all listed files.
- Inspect: Show the clouds of each file: sprite counts, centres, radius, and any sprites stuck at the edge or size mismatches.
- Preview: Open the 3D viewer on the cloud sprites.

<div align="center">


</div>

<div align="center">


</div>

<h1 align="center">
   Tab 12: EFX / PROBE Tool
</h1>

<div align="center">

<img src="docs/images/tab-efx-probe.webp" alt="EFX / PROBE Tool tab" />

</div>

<h2 align="center">
   EFX Converter
</h2>

<div align="center">

<img src="docs/images/tool-efx.webp" alt="EFX Converter" />

</div>

EFX files are Home's particle effects (smoke, fire, sparkles, water etc.). Each effect is made of groups, and each group has an emitter, an update node graph and a texture.

#### Usage Instructions for EFX Converter:
- Drag in Scene / Object zips, folders or EFX / SCENE / JSON / GLB files.
- EFX -> JSON: every node setting, texture and count. Converts back exactly.
- EFX -> GLB: the emitter shapes, placed where the effect places them. Move / turn / scale them in Blender.
- JSON / GLB -> EFX.
- .SCENE files: their effect placements are written as JSON or a GLB layout (move / turn / scale the FX boxes).
  - Converting those back with EFX picked writes the updated .SCENE.
  - A .SCENE with EFX picked copies out the effects it uses.
- Results go to Output/EFX_PROBE/EFX/ next to the exe by default (scenes go to EFX/Scenes/).
- No scale or speed option:
  - An effect's speeds, lifetimes and particle sizes are unlabelled numbers, wired into the game's particle code through command buffers. Scaling or speeding up only the parts that can be identified would make the effect look wrong.
  - Home 1.82 does have a per-effect speed multiplier, but only its own code uses it (the coin-toss emote). Scenes and Lua can't set it, and an EFX file has no speed field.
  - The Preview window's play speed (0.1x - 4x) shows an effect faster or slower.
- EFX versions:
  - Home 1.82 loads EFX versions 9, 10 and 11, and updates the older ones itself as it loads them, so they don't need converting.
  - Version 11 is fully edited. Versions 9 and 10 are shown for reference only. Converting them back keeps the original file unchanged.
  - The older GDC build has no EFX at all (only its own on-screen menu particles), so there's no old type to choose.
- Preview playback:
  - Sprite-sheet (flipbook) textures show one frame per particle, not the whole sheet.
    - The frame grid is found from the clear gaps between frames.
    - When the picture has no gaps, the grid comes from the AnimatedTexture node's numbers.
    - With an AnimatedTexture node, the frames play over each particle's life. Without one, each particle gets a random frame.
  - Fire / glow textures on a black background lose the black (as if drawn added on), instead of showing as squares.
    - Home stores the AnimatedTexture grid as packed bytes (HOVERBLAST: 2 x 2, 4 frames). That grid wins over the picture.
  - VelocityQuad / VelocityTrail effects (sparks, rain, streaks) are stretched along their motion.
  - Quad render stages (smoke rings, ground splashes) are drawn as flat cards, not facing the camera.
  - Groups with several render stages (a glow plus a ring wave, say) draw each one, with its own texture.
  - Render stage attributes are used:
    - 3: size, or width and stretch for trails.
    - 4: colour.
    - 5: the part of the texture used.
  - Attractor nodes pull particles towards their own point. Wind, Vortex / Twister are roughly shown. Cone emitters fed by other nodes play as a cone.
  - Each group's own particle count, max emission and textures are used.
  - Checked on 20 Home effects (SPARKS, SMOKE, FOG_MACHINE, DRY_ICE_MACHINE, HOVERBLAST, PORTALDEVICE, JETTHRUST and others): all read, convert to JSON and back byte-for-byte, and play.

#### Options for EFX Converter:
##### Output Format:
   - EFX, GLB or JSON.

#### Buttons:
- Convert: Convert all listed files.
- Inspect: Show the groups, particle counts, node graph and textures of each effect (or the effects a scene places, and where).
- Preview: Open the 3D viewer on the effect's emitter shapes and textures, with the particles playing.
  - This is a rough playback. Emitter placement, particle counts, lifetimes, gravity, floor collision and fade curves are read from the file. Speeds, spread and sizes are guessed and colours are not used, as the real effect runs a node graph on the PS3.
  - Animated sprite sheets show the whole sheet. Scene files with several placed effects stay still.

<h2 align="center">
   PROBE Converter
</h2>

<div align="center">

<img src="docs/images/tool-probe.webp" alt="PROBE Converter" />

</div>

PROBE files hold a scene's lights and its baked lighting grid.

#### Usage Instructions for PROBE Converter:
- Drag in Scene / Object zips, folders or PROBE / SCENE / JSON / GLB / FBX files.
- PROBE -> JSON: every light (name, type, position, direction, colour). Converts back exactly.
- PROBE -> GLB / FBX: a ball per light and a cone for the sun. Move / turn them in Blender.
- JSON / GLB / FBX -> PROBE.
- A .SCENE converts the probe it uses (PROBE picked copies it out).
- The baked lighting grid is kept as it is.
- Results go to Output/EFX_PROBE/PROBE/ next to the exe by default.
- Scale % (second row, 0.10 to 10000.00, default 100):
  - Scales about the origin, like the MDL and HKX tools. Use the same % as the scene's model and collision.
  - The baked grid's origin and spacing are scaled, so the same baked samples cover the scaled scene. Live lights' positions and sizes are scaled.
  - Baked lighting, light colours, directions and cone angles are unchanged.
  - Works for PR 1.0, PR 2.1 and BORP, and for the same type as the input.

#### Options for PROBE Converter:
##### Output Format:
   - **PROBE (PR 1.0)**, **PROBE (PR 2.1)**, **PROBE (BORP GDC)**, GLB, FBX or JSON.
##### PROBE Versions:
   - The three PROBE buttons choose the binary generation to write: **BORP** (legacy), **PR 1.0** or **PR 2.1**; each converts to and from the others.
   - BORP and PR 1.0 use a dense baked grid. PR 2.1 can also store sparse grids using subvolumes.
   - Dense BORP / PR 1.0 data can be upgraded to PR 2.1. A PR 2.1 file can be downgraded to a dense format only when its subvolumes cover the complete grid without gaps or overlaps; sparse data is not flattened or silently discarded.
   - BORP cannot store editable scene-light records. When converting a newer probe with live lights to BORP, a confirmation warning lists the records that will be removed. The baked lighting grid is retained, but the live-light records are not; keep the original or export a JSON copy first if you need them.
   - Older BORP files may contain only the baked lighting grid and no editable scene-light records. Missing legacy SunOcc data is treated as zero flags when upgrading.

#### Buttons:
- Convert: Convert all listed files.
- Inspect: Show the version, grid, subvolumes and live lights of each probe (or the probe a scene uses).
- Preview: Open the 3D viewer on both the live lights and the baked probe-sample grid. The sample grid is a point-based colour preview of baked ambient lighting, not a fully shaded room render.

<div align="center">


</div>

<div align="center">


</div>

<h1 align="center">
   Tab 13: AGF / RIG Tool
</h1>

<div align="center">

<img src="docs/images/tab-agf-rig.webp" alt="AGF / RIG Tool tab" />

</div>

<h2 align="center">
   AGF Converter
</h2>

<div align="center">

<img src="docs/images/tool-agf.webp" alt="AGF Converter" />

</div>

AGF files are the 256-colour image layers used for avatar faces and similar.

#### Usage Instructions for AGF Converter:
- Drag in Object zips, folders or AGF / PNG / TGA / BMP / JPG files.
- AGF -> PNG: an indexed (256-colour) PNG with the AGF's own palette. The original AGF is kept inside the PNG.
- PNG / TGA / BMP / JPG -> AGF:
  - An indexed PNG keeps its palette and pixels exactly.
  - Any other image is matched to the original AGF's palette. That palette is taken from inside a PNG made here, or from an .AGF of the same name beside the image.
  - Unchanged parts keep their original bytes.
- Results go to Output/AGF_RIG/AGF/ next to the exe by default.

#### Options for AGF Converter:
##### Output Format:
   - AGF or PNG.

#### Buttons:
- Convert: Convert all listed files.
- Inspect: Show the size, palette, background and drawn area of each layer, and its name in RESOURCES.XML.
- Preview: Open the viewer on the layer.

<h2 align="center">
   RIG Converter
</h2>

<div align="center">

<img src="docs/images/tool-rig.webp" alt="RIG Converter" />

</div>

RIG files are face rigs: the face controls that sliders in Home move.

#### Usage Instructions for RIG Converter:
- Drag in Object zips, folders or RIG / JSON files.
- RIG -> JSON: every face control by name (atg_fa_ctrl_...) with its four values. Controls that the object's HEADCONTROLRIG.XML shows as a slider are marked.
- JSON -> RIG: change values, rename, add or remove controls. They are kept in the hash order the game needs.
- Results go to Output/AGF_RIG/RIG/ next to the exe by default.

#### Options for RIG Converter:
##### Output Format:
   - RIG or JSON.

#### Buttons:
- Convert: Convert all listed files.
- Inspect: Show the controls of each rig, which ones are sliders, and anything the XML lists that the rig lacks.

<div align="center">


</div>

<div align="center">


</div>

<h1 align="center">
   Tab 14: Avatar Editor
</h1>

<div align="center">

<img src="docs/images/tab-avatar.webp" alt="Avatar Editor tab" />

</div>

AVTR files are saved PlayStation Home avatars: the body used, the clothing worn, 107 appearance settings and any active collections.

#### Opening and saving:
- Drag in or open an **.AVTR** of any version: 1.40 and later, before 1.40 (89 settings, colours by number) and the oldest layout without block names. An avatar in the game's **JSON** opens too.
- **Face-only** and **outfit-only** files, which the game also saves, only replace that half of the current avatar.
- **Save** and **Save As** write the 1.40 layout. **Export Face** and **Export Outfit** write the game's partial files.
- **Export JSON** writes the JSON that the game sends to its server (rigId, customCharacterId, components...). The type of an item that isn't in Nautilus' list, and of the base body, is left blank, because each body's own XML names those.
- Settings the game doesn't use and values outside a slider's range are kept as they are.

#### Settings:
- Every setting has a slider and a number box, grouped as in the game: body, skin details, heritage, head, brow, eyes, ears, cheeks, nose, mouth, chin and neck, make-up, asymmetry. The ranges are the game's own.
- **Find** searches all sections. **Raw** lists all 107 numbers as stored.
- **Heritage** is the game's mix of nine backgrounds (New Asian came with 1.40; Home's own menu doesn't have it). With **Keep at 100%** on, moving one takes from or gives to the others the way the game does.
- **Colours**: red, green and blue sliders, a colour field (click the swatch), RRGGBB, and the colours the game offered before 1.40. **Match Hair** copies the hair colour.
- Changed settings are shown in italics with an arrow that puts the opened value back. The **padlock** keeps a setting out of Randomise and Mix With. Double-click a name for 0.

#### 3D preview:
- The avatar is built from the game's own head and body models, skeletons and slider rules, and follows every change as you make it. Drag to turn, wheel to zoom to the mouse (from an eye filling the picture to far away), arrow keys (or WASD, or right-drag) to move the camera, Q / E to turn, R / F to tilt, + / - to zoom (Shift makes all of these faster), 1 / 2 / 3 for front, side and back, double-click or Home to reset the view. The keys work while the mouse is over the preview. **Face** / **Body** choose what it shows and **Bigger** opens it in its own window, with the same controls. **Front**, **Side**, **Back** and **Reset** are also buttons on the preview, and **?** lists the keys.
- **Online** (on by default) gets the real models of what the avatar wears. Nautilus downloads the item's SDAT from the PSHome Cache Depot on Hugging Face, the same place psho.me uses, unpacks it in the temp folder and builds the item from its OBJECT.XML and RESOURCES.XML. Each item is downloaded once. Right-click **Online** to delete what was downloaded.
- The bottom row shows what is happening to each item: looking for its SDAT, downloading (size, percent and speed), decrypting and unpacking, reading OBJECT.XML and RESOURCES.XML, loading models and textures, and why an item couldn't be loaded. Click the row for the list of everything done, with times.
- **Objects Folder** (optional): your own unpacked objects, used before downloading. Folders or zips named with the item's UUID (or the last 8 characters, for the game's own items), up to two folders deep, with the MDL and DDS files inside.
- What is worn stays on until a new item has been downloaded. Items that can't be found are shown as a default item or left out. The line under the preview says how many; point at it for names and reasons, and use **Try Again** to look again.
- Materials follow the game's rules: OBJECT.XML gives a texture to the first material with the same type, shading group and map, by its name in RESOURCES.XML; otherwise the model keeps its own. Opaque, cut-out, see-through, additive and glowing (emissive) materials are told apart by the model, not by the picture.
- **Moving textures** play as in the game: scrolling (textureScrollU / V) and frames in a grid (frameAnimFPS, NumX, NumY). **Space** stops or starts them. The MDL preview window plays them too. A GLB has the first frame.
- **Animations:** the **Bigger** window has two lists, **Body** and **Face**, with all of the game's default animations for the avatar's body: emotes, dances, poses, sitting, walking, moods and more, under the game's own names. *Same as the body* plays the face the game puts with it. **Space** stops and starts them. They come from the two rig objects (dependencies/avatar/animations).
- **Special items:** full costumes and masks hide the head and whatever else they cover, as the game's rig objects say. Models made for the older face skeletons are moved onto the current one. Models without skinning, old MR04 models, shine maps (specularMap) and mirroring materials (envMap, reflectMap) are shown too.
- Skin, eyebrows and the dark brown eye are the game's pictures. The other eye colours, make-up, freckles and wrinkles are painted by Nautilus, so they are close but not exact.
- **Export GLB** saves the model as shown (standing, without a skeleton), with its colours in the textures.
- **Export MDL** saves a zip with CHARACTERS_V2\MALE\NAME\NAME.MDL (or FEMALE) and its TEXTURES folder next to it: the avatar as it looks now, on the body's skeleton, with its colours painted in and the face's expressions as blend shapes.

#### Export Fullbodysuit:
- Makes the avatar with everything it wears into a full body suit object: a zip with OBJECTS\UUID in it, ready for the Archive tab. It has the models in three levels of detail, the textures, OBJECT.XML, RESOURCES.XML, LOCALISATION.XML, the pictures and an ODC. The description lists the clothes used with their UUIDs, and can be changed.
- **Face:**
  - **The wearer's own:** face and build are those of whoever wears it, and all of Home's settings work as usual, also eyebrows, make-up, freckles and wrinkles.
  - **This one, adjustable:** starts from this avatar's face, and Home's face settings change it from there. It looks like this avatar when they are all in the middle.
  - **This one, fixed:** this face and build on anyone. It blinks, talks and shows every expression. Home's face settings do nothing, and it can't look to the left and right or move its tongue.
- **Changeable:** skin, hair and eye colour are the ones chosen in Home. Untick one to keep it as it is on this avatar.
- **A model from the MDL tab's rig editor** has a fourth tick, Face shape: Home's face settings shape it and its eyes look round. What can't be found on the model (skin like a person's, hair, eyeballs) is greyed out. Parts called Hair, Beard, Eye and Skin are always found. Body weight works too.
  - Skin is made of two layers: the game's own skin, and above it a see-through picture of what is painted on the face. Very dark or thickly painted faces show less of the wearer's colour.
- **Add Animations:** boxes for walk, fast walk, run, idle, idle left and right, turn left and right, and five dances. **Add** shows the animation packs, locomotion items, outfits or the whole catalogue with pictures, and the game's own animations. Click one to get it and see every animation in it, playing on the avatar, and choose the one for that box. An ANI file or an object zip of your own works too, and so does a GLB or FBX with animations of a person, such as Mixamo's. An animation for the other body is fitted to this one.
- Home has no separate animations for walking left or right: *idle left / right* are other ways to stand, and *turn left / right* a glance to the side now and then. Dances are in the emote menu under the suit's name.
- Cloth that swings by itself is stiff in the suit.

#### Clothing:
- **Wearing** lists the items with their picture, place and name, and marks those made for the other gender, which Home doesn't show properly.
- **Wardrobe** shows pictures from psho.me. Search about 41,000 wearable items by name or UUID and choose a place, or look through **Bundles**, **Furniture**, **Portables** or the **Whole catalogue** (about 68,500 objects, built in). Clothes for the avatar's gender are listed. Sort by name, newest or oldest. Ctrl + wheel changes the picture size.
- Double-click an item, press **Wear**, or drag it onto the avatar to put it on. It takes the place of what is worn there; a one-piece takes the place of top and trousers, and a hat takes the place of hair. **Add as Extra** doesn't take anything off. A bundle puts on everything in it that fits.
- Drag a worn item onto the wardrobe to take it off.
- Right-click any item for its details, more from the same maker, its UUID, its SDAT and its unpacked files. **Details** shows the picture, description, maker, version and files, and what is in a bundle.
- **Random Outfit** dresses the avatar in random clothes for its body.
- Changing the **Body** swaps each item for the same one made for that body, or for the default item when there is none.

#### Buttons:
- Presets: the game's own avatars. Use the whole avatar, only the face or only the outfit.
- Randomise: a new look around the current one, with a strength and a choice of body, face and colours.
- Mix With: blend the look with another avatar's, from 0 to 100%.
- Zero Face: all face shape and asymmetry sliders to 0.
- Undo / Redo (Ctrl+Z / Ctrl+Y), Open (Ctrl+O), Save (Ctrl+S).

<h1 align="center">
   Tab 15: SDC / ODC Tool
</h1>

<div align="center">

<img src="docs/images/tab-sdc-odc.webp" alt="SDC / ODC Tool tab" />


</div>

<div align="center">

### Use this tab to Create Plaintext or Encrypted SDC and ODC files.

</div>

<div align="center">
   
<img src="docs/images/tool-sdc.webp" alt="SDC Creator" />

</div>

### SDC Creator:

- SDCs are small XML based files used for storing scene information.
- Usage: Fill out the fields and click create. If you want to create an encrypted SDC in one step, enable the toggle switch.
- Whether you choose to encrypt it or not, The SHA1 of the plaintext file will be shown when you click create. This is what becomes the encryption key.
- Choose Offline mode to exclude the archive element from the SDC. These offline SDCs in plaintext form are suitable for using with HDK builds and local files so no archive download needed.
- The created file will have the name autofilled to match the sdat name in the archive element if there is one. 
- The SDC Content box will show the generated SDC for review.
- Use the clear button to revert all fields to default before creating a new SDC.

<div align="center">

<img src="docs/images/tool-odc.webp" alt="ODC Creator" />

</div>
### ODC Creator:

- ODCs are small XML based files used for storing object information.
- Usage: Fill out the fields and click create. If you want to create an encrypted ODC in one step, enable the toggle switch.
- Whether you choose to encrypt it or not, The SHA1 of the plaintext file will be shown when you click create. This is what becomes the encryption key.
- Generate random UUIDs here with one click. The chances of generating a clashing UUID are extremely small. Not worth worrying about IMO.
- The created file will have the name autofilled to UUID.odc or UUID_TXXX.odc if you included a version.
- The ODC Content box will show the generated ODC for review.
- Use the clear button to revert all fields to default before creating a new ODC.


<h1 align="center">
   Tab 16: Path2Hash Tool
</h1>

<div align="center">

<img src="docs/images/tab-path2hash.webp" alt="Path2Hash Tool tab" />



</div>

Use this tab for debugging mapping issues. It allows you to attempt to discover the paths to unmapped files.

If you know the path to a file and it refuses to map normally, you can add the path here by clicking "Add to Mapper". Once added if this file is ever encountered again it will map automatically.

<div align="center">


</div>

<div align="center">


</div>

<h1 align="center">
   Tab 17: Home EBOOT Information
</h1>

<div align="center">

<img src="docs/images/tab-eboot.webp" alt="Home EBOOT Information tab" />

</div>

Identify Home EBOOTs and view their details. This tab is information only, nothing is patched or written.

#### Usage:
- Drag in a decrypted EBOOT (ELF), or click to browse.
- The build is identified by the SHA1 of the first 500KB of the ELF, looked up in dependencies/ebootdefs.json.
- For known builds it shows: Build type and version, Title ID, App ID, MUIS / SSFW version, Service ID, NP Comm ID, TSS URL and Offline Name. Other Title IDs in the EBOOT are listed below.
- If the MUIS version in the EBOOT doesn't match the build, it is shown as spoofed.
- Unknown builds are searched for Title IDs, NP Comm IDs and a TSS URL instead, marked "(found by search)".
- Also shows the ELF header details and the signature SHA1 (handy for adding new builds to ebootdefs.json).

### Note:
- Encrypted EBOOT.BIN / SELF files are recognised and their plain SCE header is shown, but they are not decrypted. Decrypt them first, for example in RPCS3: Utilities > Decrypt PS3 Binaries, then drop the .elf here.

<div align="center">


</div>

<div align="center">


</div>

<h1 align="center">
   Tab 18: Checker
</h1>

<div align="center">
   
<img src="docs/images/tab-checker.webp" alt="Checker tab" />


</div>

SHA1 Checker: Used for checking SHA1s and building lists for comparison

Validate Files: This is a standalone version of the file validator used in the mapper tool. Use this tool on already mapped content. Drag in files or folders to run through validator.
- This uses a combination of header checks, byte sequence checks, and loading media files with specific libaries, mostly to confirm files are decrypted correctly.  

<h1 align="center">
   Tab 19: Catalog
</h1>

<div align="center">
   
![image](https://github.com/user-attachments/assets/023c2af4-6441-478e-a9f7-4b85ce7f00dc)


</div>


#### Catalogue Usage
- This tab is a web browser for the online Home object catalogue (psho.me). Browse, search and view items as you would on the website.
- Use Online Catalogue in Settings is on by default. Advanced users can turn it off to use a local copy in dependencies/psho.me/ instead.
- Files you download from the catalogue are saved to Output/Catalogue/Downloads/ next to the exe, and the folder opens when the download finishes.


<h1 align="center">
   Tab 20: Soundbank Tool
</h1>

<div align="center">

<img src="docs/images/tab-soundbank.webp" alt="Soundbank Tool tab" />

</div>

Many Home assets store their sound effects in Sony's SCREAM soundbank format (.BNK). This tab unpacks them to WAV, FLAC or MP3, packs them back and makes new banks from your own sounds, natively (no external tools needed). PS-ADPCM and PCM16 sounds are decoded and encoded in the app; MPEG sounds are kept as they are. Like the Archive tab, the packer is on the left and the unpacker on the right.

<h2 align="center">
   Soundbank Packer
</h2>

<div align="center">

<img src="docs/images/tool-soundbank-packer.webp" alt="Soundbank Packer" />

</div>

#### Usage:
- **New bank from WAV / FLAC / MP3:** drag in WAV, FLAC or MP3 files (or a folder of them). A window opens where you choose:
  - **All in one bank** (give it a name) or **one bank per file** (each named after its file).
  - Each sound's name: what the game or a script plays it by. Up to 15 letters, digits or _, filled in from the file names.
  - Whether each sound loops. A WAV's (smpl) or FLAC's (LOOPSTART / LOOPLENGTH tags) own loop points are kept; otherwise a looping sound loops whole.
  - **Make an editable copy (.bnk.json):** on by default. The new bank is also unpacked to Output/Soundbank/Unpacked/, so it can be edited and packed again later.
  - The bank is made in Output/Soundbank/Packed/.
  - New banks are laid out exactly like Home's own banks, and the format was checked against Home's sound code (SCREAM) in both the old GDC build and 1.8x: both load the same bank format and play PS-ADPCM and PCM16 sounds, so one bank works in both.
- **Repack:** drag in unpacked soundbank folders or their NAME.bnk.json files (made by the unpacker), then click Pack.
  - Replace or edit any of the WAV / FLAC / MP3 files first. Any sample rate, bit depth (WAV: 8 / 16 / 24 / 32-bit, 32 / 64-bit float) or channel count is accepted (channels are mixed to mono).
  - Each bank is rebuilt to NAME.BNK in Output/Soundbank/Packed/. Everything you didn't change is kept byte for byte, and a bank with no changes comes out identical to the original.
- Compressed or RF64 WAVs and empty files are refused with a clear message. A bank holds up to 65,000 sounds.

#### Options:
- **Sample rate:** one setting for packing and for new banks.
  - **Keep** (the default): a replaced sound keeps the rate of the sound it replaces (the new file is resampled to it, so the bank keeps its rates and doesn't grow), and a new bank's sounds keep each file's own rate (above 48000 Hz is brought down to 48000).
  - **A rate** (48000 down to 11025): every replaced or new sound is resampled to it, and the bank's rate for it is set to match so it plays at the right pitch. 22050 Hz is what most of Home's banks use; 44100 or 48000 for music.
  - Sounds you didn't change are never touched, whatever the setting.
- **Codec:** for new banks (a repacked sound keeps the codec of the sound it replaces).
  - **PS-ADPCM** (the default): about a quarter of the size, what most of Home's sounds use.
  - **PCM16:** uncompressed, best quality, four times the size. A PCM16 sound always loops from its start.

#### Buttons:
- Pack: rebuild each listed bank.
- Clear: empty the list.

<h2 align="center">
   Soundbank Unpacker
</h2>

<div align="center">

<img src="docs/images/tool-soundbank-extractor.webp" alt="Soundbank Unpacker" />

</div>

#### Usage:
- Drag in folders, BNK files or SBlk-compatible SMT files, then click Unpack and Map.
- Each bank is unpacked to its own folder in Output/Soundbank/Unpacked/: one file per sound (named from the bank), a copy of the bank and NAME.bnk.json, which the packer rebuilds the bank from.

#### Options:
- **WAV / MP3 / FLAC:**
  - **WAV** keeps loop points and is best for editing.
  - **FLAC** is lossless like WAV (exactly the same sound, loop points kept as LOOPSTART / LOOPLENGTH tags) at about half the size, and repacks the same way.
  - **MP3** is for listening: sounds already stored as MP3 are copied out as they are, and the rest are encoded with ffmpeg.exe if it is in the dependencies folder, otherwise with Windows' own MP3 encoder. MP3s can be repacked too, but use WAV or FLAC for looping sounds.
- **Combine all:** join all of a bank's sounds, in bank order, into one listening file instead of one file per sound. The bank and its .bnk.json are still saved.
- The options are remembered between sessions.

#### Buttons:
- Unpack and Map: unpack each listed bank.
- Inspect: list each bank's sounds (name, codec, rate, length, looping).
- Preview: open a window with a Play button for every sound.
- Clear: empty the list.

<div align="center">


</div>

<div align="center">


</div>

<h1 align="center">
   Tab 21: Settings
</h1>

<div align="center">

<img src="docs/images/tab-settings.webp" alt="Settings tab" />


</div>

Set your output paths and various other options here. 

At first boot, a settings.xml is created next to the exe. This also sets all output paths next to the exe in Output folder. 

Output Folders:
- There is one output folder per tab, and each tool on that tab writes into its own folder inside it.
- eg: Output/MDL_HKX/MDL/ for the Model Converter and Output/MDL_HKX/HKX/ for the Collision Converter.
- Tabs that don't write files (SceneIDs, Path2Hash etc.) have no output folder.

Interface Size:
- Auto (default) makes the window smaller on high-DPI screens such as 4K at 200% or more, where Windows would otherwise show it very large.
- Or choose a fixed size from 100% down to 50%.

Debug Logs: If this is enabled you will find detailed logs of all operations performed in logs/debug.log next to the exe. 

Tooltips:
- Hover over any setting (radio button, toggle, drop-down or text box), or its label, for a short explanation of what it does.
- Tooltips use the app's dark style, wrap onto several lines and stay up for up to a minute. Tooltips on the file lists wait 1.5 seconds so they don't get in the way.

Log Box Layout:
- Every tab's log box ends at the same place, and tabs with two tools have their two log boxes the same width. The spacing scales with the Interface Size.

Log Boxes:
- To keep big bulk tasks fast, the log box on each tab only keeps the last 500 lines. Everything is still written to the debug log.
- When a task starts, the file list is taken from the text box so you can still add 100k+ files.

For the catalogue:
- Use Online Catalogue: On by default. Advanced users can disable this to use offline files. 

### Integration between tabs 
- The tabs work together to reduce the steps involved in working on CDN files
- Some examples of this are:
  - Create an ODC and its SHA1 and UUID get auto added to DB editor ready for the next step which is usually adding that item to the SQL.
  - Create an SDC and its SHA1 gets auto added to scenelist editor and a new SceneID is created ready for the next step which is usually adding that item to the SceneList.xml
  - Edit the Scenelist or the HCDB and their SHA1s are auto added to TSS editor, with the files held in a temporary folder until ready to be deployed.
  - When ready all changed files and the new TSS files can be deployed to the live CDN with one click. This avoids timing issues in cases where someone is connecting just as you swap the files manually.
