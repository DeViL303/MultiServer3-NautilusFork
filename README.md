<h1 align="center">
   Nautilus Toolset v1.35
</h1>
<h2 align="center">
   
Download Latest Compiled Release [HERE](https://github.com/DeViL303/MultiServer3-NautilusFork/releases)

<img width="1478" height="843" alt="image" src="https://github.com/user-attachments/assets/cf0fbb77-21b6-4853-968a-b96fe1024e5b" />

<img width="1477" height="846" alt="image" src="https://github.com/user-attachments/assets/651e7211-4b02-483b-b3e5-66c32a91d57a" />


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

<div align="center">


</div>


<h1 align="center">
   Tab 1: BAR/SDAT/SHARC TOOL
</h1>

<div align="center">
   
![image](https://github.com/user-attachments/assets/9446cdef-d6b8-453f-b357-863cd4aef538)







</div>

<h2 align="center">
   Home Archive Creator
</h2>



<div align="center">
   
![image](https://github.com/DeViL303/MultiServer3-NuatilusFork/assets/24411577/228eaad1-84ed-48c4-9099-4242ab975d77)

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
   - Files are always packed in order of their path name, files.txt lists them in that order (including itself), and the archive's manifest lists folders and files by name. So a BAR or SDAT made again from the same files, timestamp and name has the same SHA1.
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
   
![image](https://github.com/DeViL303/MultiServer3-NuatilusFork/assets/24411577/6d442843-623c-404e-9c67-096ecbed3522)

</div>

### Important Note:
For the Archive Unpacker, utilizing the drag-and-drop functionality from Windows File Explorer is recommended as it has support for adding folders. Upon dragging a folder into the Unpacker drag area, it will recursively scan for any compatible archives and automatically add all of them. 

#### Usage Instructions for Archive Unpacker:
- Drag and drop one or more compatible archives or folders into the tool. It is designed to manage large-scale tasks, such as unpacking 70,000+ objects in a single operation.
- The tool generates a timestamp.txt in the output folder containing the original timestamp of the archive, which should be retained for future repacking of that folder if you dont want to have to edit timestamps field in SDC.
- The default output path for the Archive Unpacker tool is next to the exe in Output/Mapped/. This setting can be modified in the preferences.
- When unpacking objects, if the input archive includes the string "object," then the output folder name will replace this with the UUID (e.g., 00000000-00000000-00000000-0000000B/object_T037.sdat will be extracted to the 00000000-00000000-00000000-0000000B_T037 folder).
- Archives inside archives: when an unpack and map finishes and the mapped files contain archives of their own (.bar / .sharc / .sdat, or unnamed files that start like one), a popup asks whether to unpack and map those too. Each round runs as its own operation, as if the inner archives had been dragged in, and it asks again if those contain further archives. An unnamed inner archive gets a copy with the right extension so it can be unpacked.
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

#### Coredata Mode:
   - This mode skips normal mapping techniques completely as they are not reliable for coredata, instead it uses a preset list of known coredata file names to rename the files.
   - Use this mode for 1.8x COREDATA.SHARC/BAR, CORE_OBJECTS.SHARC, SHADERS.SHARC/BAR, LOCAL_CORE_OBJECTS.BAR, CONFIG***.SHARC/BAR
   - Also works on older builds with varying degrees of success. NPBOOT.BAR, CHARACTERS.BAR, LOCAL_CORE_OBJECTS.BAR, FURNITURE.BAR, DEV_ARCHIVE.BAR, DYNFILES.BAR etc.
   - Bonus: This mode Maps all the 0.41 "GDC" era scenes and coredata pretty much 100% (Not including 0.41 Arcade BARs which are currently not mappable)

#### Bruteforce UUID:
   - This mode is only VERY rarely needed. DO NOT use it normally to map objects it will be slower and due to hash clashes it can sometimes get the UUID wrong. Under normal circumstances the UUID will be somewhere in the input file path either as part of the sdat name, or the folder its in so it will be automatically picked up.
   - This option is only for the rare cases where you have an unknown sdat, such as when there is no inf file available due to being corrupt, or a random source.
   - One bonus of this mode is that it can be used to map sdats directly from raw cache, without having to deinf first.
      - If this mode is used on a CACHE/OBJECTSDEF/ it will rename all the folders from XXXXXX_DAT to UUID_XXXXXX_DAT. 
      - If this mode is used on a CACHE/SCENES/ folder it will rename all the output folders from XXXXXX_DAT to match the scene file + XXXXXX_DAT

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
   
![image](https://github.com/user-attachments/assets/4b9b5a10-9d5b-4c39-a197-17ec8abe2dfb)





</div>

This tab handles all the smaller xml files that are encrypted with their SHA1. 99.9% of the time you dont need to supply any SHA1 as it can use another method to get the IV, however in some rare cases where the file has a non standard header you might need to supply a SHA1 to decrypt. 

<h2 align="center">
   CDS Encrypter Tool
</h2>

<div align="center">

![image](https://github.com/DeViL303/MultiServer3-NuatilusFork/assets/24411577/c8223ead-645b-4524-a011-1858d07ab816)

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

![image](https://github.com/DeViL303/MultiServer3-NuatilusFork/assets/24411577/1ba691f4-a95e-4a04-b5c2-73af5676f207)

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

![image](https://github.com/user-attachments/assets/7b229e81-715b-4bbb-9be9-192d1bccaa72)





</div>

### Notes:
- Playstation Home HCDB object catalogues are natively SQL files that are LMZA compressed to a segs file which reduces the filesize by about 80%.
- Then that segs file (compressed SQL) is encrypted in a similar way to SDC/ODC with the first 16 bytes of the segs SHA1 used as the encryption IV.
- The segs compression is built in (no external exe) and writes exactly the bytes Sony's own lzma_segs tool does, so an HCDB made here has the same SHA1 as one made with Sony's tool.
- Currently you DO need to supply the segs files SHA1 to decrypt. In later versions it will be able to brute force the IV as most bytes of the segs file header are known.


</div>

<h1 align="center">
   Tab 4: DB Editor
</h1>

<div align="center">

![image](https://github.com/user-attachments/assets/881de220-2fca-4309-aeb0-49ba423fce64)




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
- First you will need to Decrypt your HCDB to SQL once with HCDB tab (SHA1 Required)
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

![image](https://github.com/user-attachments/assets/b0fa4b8e-bb0c-4651-a912-70a9b7352a3c)


</div>

<h1 align="center">
   Tab 5: SceneList Viewer/Editor
</h1>

<div align="center">

![image](https://github.com/user-attachments/assets/8793fbb2-a34c-4ec5-a9b5-ee5b9f8a05df)

</div>

<h1 align="center">
   Tab 6: TSS Viewer/Editor
</h1>

<div align="center">

![image](https://github.com/user-attachments/assets/2310ea31-f1c0-4537-a6da-99944aa54d90)


</div>

<h1 align="center">
   Tab 7: SceneID Generator / Decrypter
</h1>

<div align="center">
   
![image](https://github.com/user-attachments/assets/f5bcced2-cd9c-4cad-900a-d5fa552ac05b)


</div>

### Note:
Scene IDs, also known as Channel IDs, are critical for instancing in PlayStation Home. If two scenes share a Scene ID listed in SceneList.xml, players will be placed into the same instance. Generally, each scene must have a unique Scene ID, although under certain conditions where scenes are VERY similar, sharing IDs may be feasible.

<h2 align="center">
  Scene ID Generator
</h2>

<div align="center">
   
![image](https://github.com/DeViL303/MultiServer3-NuatilusFork/assets/24411577/f436ec03-fdc3-4b4a-9f5e-70fafdbbc1aa)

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
   
![image](https://github.com/DeViL303/MultiServer3-NuatilusFork/assets/24411577/b74a8359-684d-43ab-8bdc-f9325676c8dc)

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
   
![image](https://github.com/user-attachments/assets/a9cc8362-f5b3-4b16-9c59-51e49ce6fecf)


</div>

<h2 align="center">
  Home LUA Compiler
</h2>

<div align="center">

![image](https://github.com/DeViL303/MultiServer3-NuatilusFork/assets/24411577/9ef4a655-2dea-4606-8d44-4fa7c85ddb6b)

</div>

This Tool parses and/or compiles LUA to LUAC for Playstation Home with a built-in copy of Home's own Lua compiler (Lua 5.1.1 with Home's settings, no exe needed). Its output is byte for byte the same as Home's compiler, with and without debug info, and scripts that don't compile fail with the same error message. Generally not much point in compiling LUA to LUAC for home but parsing it to check for syntax errors can be useful.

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
   
![image](https://github.com/DeViL303/MultiServer3-NuatilusFork/assets/24411577/508fcbe9-aac7-41f6-a122-57efdaaa34ff)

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

<!-- screenshot -->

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
- Every tool on these tabs takes Object or Scene zips, folders or single files. Folders are scanned recursively for files the tool can use.
- If a dropped object has more than one usable file (several LODs, clips, skeletons etc.), a picker opens so you can tick the ones to add. It has Select All / None / Best LODs only.
- Every converter works both ways: convert out to an open format, edit it in Blender / a text editor / an image editor, then convert it back.
- Inspect shows what is in each listed file without converting anything.
- Results go to that tab's output folder (set in Settings), with one folder per tool and format, e.g. Output/MDL_HKX/MDL/GLB/.
- Corrupt, missing or half-finished XML and data files are reported in the log and skipped, they do not stop the rest of the task.

<h2 align="center">
   Model Converter
</h2>

#### Usage Instructions for Model Converter:
- Drag in Object zips, folders or MDL / GLB / FBX / OBJ files, choose the output format and click Convert.
- MDL -> GLB / FBX / OBJ: meshes, materials and DDS textures are exported so the model can be opened in Blender.
- GLB / FBX / OBJ -> MDL: build a Home MDL from your own model.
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
   - Vertex positions and bounding spheres are scaled; materials, textures, normals and UVs stay the same. It applies to every output, including the same type as the input (MDL (HM) -> MDL (HM) keeps the source's HM version).
   - Skinned models (with bones) can be scaled too: scale their skeleton (SKN) and animations (ANI) by the same % on the ANI / SKN tab so the mesh stays on its bones. When an MDL is exported to GLB / FBX with its skeleton and clips, those are scaled with it. Models with blend shapes or cloth can't be scaled (that extra position data isn't rewritten).
##### Max Texture Size:
   - Sets the maximum texture dimension used when converting to or building an MDL. Larger textures are resized while keeping their aspect ratio.
   - **As is** keeps the original texture dimensions and does not resize them.
##### Specular (shine):
   - Building an MDL from GLB / FBX / OBJ, a surface's specular map is used as it is. A surface without one points at Home's own `\tools\generic_shared_textures\placeholder_s.dds`, which is black (no shine): the same thing Home's own models do. Roughness and metallic maps are not specular maps and are left out.
   - MDL -> GLB / FBX -> MDL keeps every material setting, texture path and texture exactly as it was.

#### Buttons:
- Convert: Convert all listed models.
- Inspect: Show meshes, vertices, materials and textures for each listed file.
- Preview: Open the 3D viewer on the listed models.

<h2 align="center">
   Collision Converter
</h2>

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

<!-- screenshot -->

</div>

<h2 align="center">
   Animation Converter
</h2>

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

<!-- screenshot -->

</div>

<h2 align="center">
   ATMOS Converter
</h2>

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

<!-- screenshot -->

</div>

<h2 align="center">
   EFX Converter
</h2>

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

<!-- screenshot -->

</div>

<h2 align="center">
   AGF Converter
</h2>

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
   Tab 14: SDC / ODC Tool
</h1>

<div align="center">

![image](https://github.com/user-attachments/assets/cec3301a-b0bb-4e4d-93f5-6e0abaa1c53b)


</div>

<div align="center">

### Use this tab to Create Plaintext or Encrypted SDC and ODC files.

</div>

<div align="center">
   
![image](https://github.com/DeViL303/MultiServer3-NuatilusFork/assets/24411577/b5be8545-46af-4356-b3cc-854b37537ca6)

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

![image](https://github.com/DeViL303/MultiServer3-NuatilusFork/assets/24411577/94eb9854-3c6a-4a38-a48a-fa539b3f97eb)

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
   Tab 15: Path2Hash Tool
</h1>

<div align="center">

![image](https://github.com/user-attachments/assets/727bcb69-f252-4120-9473-bf39bcdf8ffc)



</div>

Use this tab for debugging mapping issues. It allows you to attempt to discover the paths to unmapped files.

If you know the path to a file and it refuses to map normally, you can add the path here by clicking "Add to Mapper". Once added if this file is ever encountered again it will map automatically.

<div align="center">


</div>

<div align="center">


</div>

<h1 align="center">
   Tab 16: Home EBOOT Information
</h1>

<div align="center">

<!-- screenshot -->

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
   Tab 17: Checker
</h1>

<div align="center">
   
![image](https://github.com/user-attachments/assets/a3727b73-fdc9-49dc-b1f0-f175a5508d2d)


</div>

SHA1 Checker: Used for checking SHA1s and building lists for comparison

Validate Files: This is a standalone version of the file validator used in the mapper tool. Use this tool on already mapped content. Drag in files or folders to run through validator.
- This uses a combination of header checks, byte sequence checks, and loading media files with specific libaries, mostly to confirm files are decrypted correctly.  


<div align="center">


</div>

<div align="center">


</div>

<h1 align="center">
   Tab 18: CDN Audit
</h1>

<div align="center">

<!-- screenshot -->

</div>

Use this tab to check a live CDN for missing or broken files.

#### Usage:
- Enter the TSS URL, choose a Territory (SCEE, SCEA, SCEJ, SCEAsia) and click Start.
- It downloads the TSS and reads the SHA1s for ObjectCatalogue_5_<territory>.hcdb and SceneList.xml, and the content server URL.
- It downloads and decrypts the HCDB to SQL, and exports it to CSV.
- It downloads and decrypts the SceneList.xml.
- It then downloads every SDC and ODC listed and checks each one against its SHA1.
- Download failures and SHA1 verification failures are counted in the log and written to a fails log in the output folder.
- Results go to Output/CDN_Audit/Audit/ next to the exe by default.

#### Options:
- Skip SDC Verification: Don't download / check the SDCs.
- Skip ODC Verification: Don't download / check the ODCs (much faster on a big catalogue).

<div align="center">


</div>

<div align="center">


</div>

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

<!-- screenshot -->

</div>

Many Home assets store their sound effects in Sony's SCREAM soundbank format (.BNK). This tab unpacks them to WAV, FLAC or MP3, packs them back and makes new banks from your own sounds, natively (no external tools needed). PS-ADPCM and PCM16 sounds are decoded and encoded in the app; MPEG sounds are kept as they are. Like the Archive tab, the packer is on the left and the unpacker on the right.

<h2 align="center">
   Soundbank Packer
</h2>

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

![image](https://github.com/user-attachments/assets/91aa867c-0839-41da-a1dd-e0ea068a5fbf)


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
