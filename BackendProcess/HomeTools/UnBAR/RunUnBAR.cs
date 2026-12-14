using CustomLogger;
using HomeTools.BARFramework;
using HomeTools.Crypto;
using System.Diagnostics;
using System.Text;
using EndianTools;
using System.Threading.Tasks;
using System;
using System.IO;
using System.Collections.Generic;
using CompressionLibrary.Edge;
using NetworkLibrary.Extension;
using HomeTools.SDAT;
using HashLib;

namespace HomeTools.UnBAR
{
    public static class RunUnBAR
    {
        public static async Task Run(string converterPath, string filePath, string outputpath, bool edat, ushort cdnMode)
        {
            if (edat)
                await RunDecrypt(converterPath, filePath, outputpath, cdnMode);
            else
                await RunExtract(filePath, outputpath, cdnMode);

            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect(); // We have no choice and it's not possible to remove them, HomeTools create a BUNCH of necessary objects.
        }
#if MAKE_NP_DATA_MODE
        // make_npdata-style SDAT (NPD version 'version', compression flag, 4 KB blocks), made by the built-in port
        // of make_npdata v1.3.4 (it used to run "make_npdata -e in out 0 1 version 1 4 3 00 \"\" 0").
        public static void RunEncrypt(string converterPath, string filePath, string sdatfilePath, ushort version)
        {
            try
            {
                if (!MakeNpData.EncryptSdatFile(filePath, sdatfilePath, version, out string error))
                    LoggerAccessor.LogError($"[RunUnBAR] - RunEncrypt failed : {error}");
            }
            catch (Exception ex)
            {
                LoggerAccessor.LogError($"[RunUnBAR] - RunEncrypt failed with assertion : {ex}");
            }
        }
#else
        public static void RunEncrypt(string filePath, string sdatfilePath)
        {
            try
            {
                int ExitCode = EDAT.EncryptFile(filePath, sdatfilePath);

                if (ExitCode != 0)
                    LoggerAccessor.LogError($"[RunUnBAR] - RunEncrypt failed with status code : {ExitCode}");
            }
            catch (Exception ex)
            {
                LoggerAccessor.LogError($"[RunUnBAR] - RunEncrypt failed with assertion : {ex}");
            }
        }
#endif
        /// <summary>
        /// Encrypts a BAR/SHARC into an SDAT of the chosen NPD version: 3 ("SDATA 3.3.0.W", what Nautilus has always
        /// made, unchanged), 4 ("SDATA 4.0.0.W") or 2 ("SDATA 2.4.0.W"). All three give the same file every time for
        /// the same input and name.
        /// </summary>
        public static void RunEncrypt(string filePath, string sdatfilePath, int sdatVersion)
        {
            try
            {
                if (sdatVersion != 2 && sdatVersion != 4)
                {
                    int ExitCode = EDAT.EncryptFile(filePath, sdatfilePath);
                    if (ExitCode != 0)
                        LoggerAccessor.LogError($"[RunUnBAR] - RunEncrypt failed with status code : {ExitCode}");
                    return;
                }
                byte[] output = MakeNpData.EncryptSdatReproducible(File.ReadAllBytes(filePath), sdatfilePath, sdatVersion, out string error);
                if (output == null)
                    LoggerAccessor.LogError($"[RunUnBAR] - RunEncrypt failed : {error}");
                else
                    File.WriteAllBytes(sdatfilePath, output);
            }
            catch (Exception ex)
            {
                LoggerAccessor.LogError($"[RunUnBAR] - RunEncrypt failed with assertion : {ex}");
            }
        }

        private static async Task RunDecrypt(string converterPath, string sdatfilePath, string outDir, ushort cdnMode)
        {
            string datfilePath = Path.Combine(outDir, Path.GetFileNameWithoutExtension(sdatfilePath) + ".dat");

#if MAKE_NP_DATA_MODE
            // Built-in port of make_npdata v1.3.4 (it used to run "make_npdata -d in out 0").
            bool decrypted = false;
            try
            {
                decrypted = MakeNpData.DecryptFile(sdatfilePath, datfilePath, out string error);
                if (!decrypted)
                    LoggerAccessor.LogError($"[RunUnBAR] - RunDecrypt failed : {error}");
            }
            catch (Exception ex)
            {
                LoggerAccessor.LogError($"[RunUnBAR] - RunDecrypt failed with assertion : {ex}");
            }
            if (decrypted)
                await RunExtract(datfilePath, outDir, cdnMode);
#else
            try
            {
                int ExitCode = EDAT.DecryptFile(sdatfilePath, datfilePath);

                if (ExitCode != 0)
                    LoggerAccessor.LogError($"[RunUnBAR] - RunDecrypt failed with status code : {ExitCode}");
                else
                    await RunExtract(datfilePath, outDir, cdnMode);
            }
            catch (Exception ex) 
            {
                LoggerAccessor.LogError($"[RunUnBAR] - RunDecrypt failed with assertion : {ex}");
            }
#endif
        }

        private static async Task RunExtract(string filePath, string outDir, ushort cdnMode)
        {
            bool isSharc = false;
            bool isLittleEndian = false;
            string options = ToolsImplementation.base64CDNKey2;
            byte[] RawBarData = null;

            if (File.Exists(filePath))
            {
                string barDirectoryPath = Path.Combine(outDir, Path.GetFileNameWithoutExtension(filePath));

                try
                {
                    RawBarData = File.ReadAllBytes(filePath);

                    if (RawBarData.Length < 12)
                        return; // File not a BAR.
                    else
                    {
                        if (RawBarData[0] == 0xAD && RawBarData[1] == 0xEF && RawBarData[2] == 0x17 && RawBarData[3] == 0xE1)
                        {

                        }
                        else if (RawBarData[0] == 0xE1 && RawBarData[1] == 0x17 && RawBarData[2] == 0xEF && RawBarData[3] == 0xAD)
                            isLittleEndian = true;
                        else
                            return; // File not a BAR.

                        switch (isLittleEndian)
                        {
                            case true:
                                if (RawBarData[4] == 0x00 && RawBarData[5] == 0x00 && RawBarData[6] == 0x00 && RawBarData[7] == 0x02)
                                    isSharc = true;
                                break;
                            default:
                                if (RawBarData[4] == 0x02 && RawBarData[5] == 0x00 && RawBarData[6] == 0x00 && RawBarData[7] == 0x00)
                                    isSharc = true;
                                break;
                        }
                    }

                    if (isSharc && RawBarData.Length > 52)
                    {
                        try
                        {
                            byte[] HeaderIV = new byte[16];

                            Buffer.BlockCopy(RawBarData, 8, HeaderIV, 0, HeaderIV.Length);

                            if (HeaderIV != null)
                            {
                                byte[] EmptyArray = new byte[4];
                                byte[] SharcHeader = new byte[28];

                                Buffer.BlockCopy(RawBarData, 24, SharcHeader, 0, SharcHeader.Length);

                                SharcHeader = LIBSECURE.InitiateAESBuffer(SharcHeader,
                                 Convert.FromBase64String(options), HeaderIV, "CTR");

                                if (SharcHeader == null)
                                    return; // Sharc Header failed to decrypt.
                                else if (!OtherExtensions.AreArraysIdentical(new byte[] { SharcHeader[0], SharcHeader[1], SharcHeader[2], SharcHeader[3] }, EmptyArray))
                                {
                                    options = ToolsImplementation.base64CDNKey1;

                                    Buffer.BlockCopy(RawBarData, 24, SharcHeader, 0, SharcHeader.Length);

                                    SharcHeader = LIBSECURE.InitiateAESBuffer(SharcHeader,
                                     Convert.FromBase64String(options), HeaderIV, "CTR");

                                    if (SharcHeader == null)
                                        return; // Sharc Header failed to decrypt.
                                    else if (!OtherExtensions.AreArraysIdentical(new byte[] { SharcHeader[0], SharcHeader[1], SharcHeader[2], SharcHeader[3] }, EmptyArray))
                                    {
                                        options = ToolsImplementation.base64DefaultSharcKey;

                                        Buffer.BlockCopy(RawBarData, 24, SharcHeader, 0, SharcHeader.Length);

                                        SharcHeader = LIBSECURE.InitiateAESBuffer(SharcHeader,
                                         Convert.FromBase64String(options), HeaderIV, "CTR");

                                        if (SharcHeader == null)
                                            return; // Sharc Header failed to decrypt.
                                        else if (!OtherExtensions.AreArraysIdentical(new byte[] { SharcHeader[0], SharcHeader[1], SharcHeader[2], SharcHeader[3] }, EmptyArray))
                                            return; // All keys failed to decrypt.
                                    }
                                }

                                byte[] NumOfFiles = new byte[4];

                                if (isLittleEndian == true)
                                    Buffer.BlockCopy(SharcHeader, SharcHeader.Length - 20, NumOfFiles, 0, NumOfFiles.Length);
                                else
                                    Buffer.BlockCopy(EndianUtils.EndianSwap(SharcHeader), SharcHeader.Length - 20, NumOfFiles, 0, NumOfFiles.Length);

                                if (!BitConverter.IsLittleEndian)
                                    Array.Reverse(NumOfFiles);

                                byte[] SharcTOC = new byte[24 * BitConverter.ToUInt32(NumOfFiles, 0)];

                                Buffer.BlockCopy(RawBarData, 52, SharcTOC, 0, SharcTOC.Length);

                                if (SharcTOC != null)
                                {
                                    byte[] OriginalIV = new byte[HeaderIV.Length];

                                    Buffer.BlockCopy(HeaderIV, 0, OriginalIV, 0, OriginalIV.Length);

                                    ToolsImplementation.IncrementIVBytes(HeaderIV, 1); // IV so we increment.

                                    SharcTOC = LIBSECURE.InitiateAESBuffer(SharcTOC, Convert.FromBase64String(options), HeaderIV, "CTR");

                                    if (SharcTOC != null)
                                    {
                                        byte[] SharcData = new byte[RawBarData.Length - (52 + SharcTOC.Length)];

                                        Buffer.BlockCopy(RawBarData, 52 + SharcTOC.Length, SharcData, 0, SharcData.Length);

                                        byte[] FileBytes = Array.Empty<byte>();

                                        if (isLittleEndian)
                                        {
                                            FileBytes = OtherExtensions.CombineByteArrays(new byte[] { 0xE1, 0x17, 0xEF, 0xAD, 0x00, 0x00, 0x00, 0x02 }, new byte[][]
                                            {
                                                    OriginalIV,
                                                    SharcHeader,
                                                    SharcTOC,
                                                    SharcData
                                            });
                                        }
                                        else
                                        {
                                            FileBytes = OtherExtensions.CombineByteArrays(new byte[] { 0xAD, 0xEF, 0x17, 0xE1, 0x02, 0x00, 0x00, 0x00 }, new byte[][]
                                            {
                                                    OriginalIV,
                                                    SharcHeader,
                                                    SharcTOC,
                                                    SharcData
                                            });
                                        }

                                        Directory.CreateDirectory(barDirectoryPath);

                                        File.WriteAllBytes(filePath, FileBytes);

                                        LoggerAccessor.LogInfo("Loading SHARC/dat: {0}", filePath);
                                    }
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            LoggerAccessor.LogError($"[RunUnBAR] - SHARC Decryption failed! with error - {ex}");
                        }
                    }
                    else
                    {
                        Directory.CreateDirectory(barDirectoryPath);

                        LoggerAccessor.LogInfo("Loading BAR/dat: {0}", filePath);
                    }
                }
                catch (Exception ex)
                {
                    LoggerAccessor.LogError($"[RunUnBAR] - Initial archive loading failed with error - {ex}");
                }

                if (Directory.Exists(barDirectoryPath))
                {
                    try
                    {
                        BARArchive archive = new BARArchive(filePath, outDir);
                        archive.Load();
                        archive.WriteMap(filePath);
                        File.WriteAllText(barDirectoryPath + "/timestamp.txt", archive.BARHeader.UserData.ToString("X"));

                        // Create a list to hold the tasks
                        List<Task> TOCTasks = new List<Task>();

                        foreach (TOCEntry tableOfContent in archive.TableOfContents)
                        {
                            byte[] FileData = tableOfContent.GetData(archive.GetHeader().Flags);

                            if (FileData != null)
                            {
                                // Create a task for each iteration
                                Task task = Task.Run(() =>
                                {
                                    try
                                    {
                                        if (archive.GetHeader().Version == 512)
                                            ExtractToFileBarVersion2(archive.GetHeader().Key, archive, tableOfContent.FileName, barDirectoryPath);
                                        else
                                        {
                                            using (MemoryStream memoryStream = new MemoryStream(FileData))
                                            {
                                                ExtractToFileBarVersion1(RawBarData, archive, tableOfContent.FileName, barDirectoryPath,
                                                    FileTypeAnalyser.Instance.GetRegisteredExtension(FileTypeAnalyser.Instance.Analyse(memoryStream)), cdnMode);
                                                memoryStream.Flush();
                                            }
                                        }
                                    }
                                    catch (Exception ex)
                                    {
                                        LoggerAccessor.LogWarn($"[RunUnBAR] - RunExtract Errored out on file:{tableOfContent.FileName} or failed to scan for extension - {ex}");

                                        if (archive.GetHeader().Version == 512)
                                            ExtractToFileBarVersion2(archive.GetHeader().Key, archive, tableOfContent.FileName, barDirectoryPath);
                                        else
                                            ExtractToFileBarVersion1(RawBarData, archive, tableOfContent.FileName, barDirectoryPath, ".unknown", cdnMode);
                                    }
                                });

                                TOCTasks.Add(task);
                            }
                        }

                        // Wait for all tasks to complete
                        await Task.WhenAll(TOCTasks).ConfigureAwait(false);

                        TOCTasks = null;

                        if (File.Exists(filePath + ".map"))
                            File.Move(filePath + ".map", barDirectoryPath + $"/{Path.GetFileName(filePath)}.map");
                        else if (filePath.Length > 4 && File.Exists(filePath.Substring(0, filePath.Length - 4) + ".sharc.map"))
                            File.Move(filePath.Substring(0, filePath.Length - 4) + ".sharc.map", barDirectoryPath + $"/{Path.GetFileName(filePath)}.map");
                        else if (filePath.Length > 4 && File.Exists(filePath.Substring(0, filePath.Length - 4) + ".bar.map"))
                            File.Move(filePath.Substring(0, filePath.Length - 4) + ".bar.map", barDirectoryPath + $"/{Path.GetFileName(filePath)}.map");
                    }
                    catch (Exception ex)
                    {
                        LoggerAccessor.LogError($"[RunUnBAR] - RunExtract Errored out - {ex}");
                    }
                }
            }
        }

        private static async void ExtractToFileBarVersion1(byte[] RawBarData, BARArchive archive, HashedFileName FileName, string outDir, string fileType, int cdnMode)
        {
            TOCEntry tableOfContent = archive.TableOfContents[FileName];
            string path = string.Empty;
            if (string.IsNullOrEmpty(tableOfContent.Path))
                path = string.Format("{0}{1}{2:X8}{3}", outDir, Path.DirectorySeparatorChar, FileName.Value, fileType).ToUpper();
            else
                path = string.Format("{0}{1}{2}", outDir, Path.DirectorySeparatorChar, tableOfContent.Path.Replace('/', Path.DirectorySeparatorChar)).ToUpper();
            string outdirectory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(outdirectory))
            {
                Directory.CreateDirectory(outdirectory);
                using (FileStream fileStream = File.Open(path, (FileMode)2))
                {
                    byte[] data = tableOfContent.GetData(archive.GetHeader().Flags);
                    if (tableOfContent.Compression == CompressionMethod.Encrypted && 
                        ((data[0] == 0x00 && data[1] == 0x00 && data[2] == 0x00 && data[3] == 0x01) || (data[0] == 0x01 && data[1] == 0x00 && data[2] == 0x00 && data[3] == 0x00)))
                    {
                        int dataStart = FindDataPositionInBinary(RawBarData, data);

                        if (dataStart != -1)
                        {
                            uint compressedSize = tableOfContent.CompressedSize;
                            uint fileSize = tableOfContent.Size;
                            int userData = archive.BARHeader.UserData;
                            byte[] EncryptedSignatureHeader = new byte[24];
#if DEBUG
                            LoggerAccessor.LogInfo("[RunUnBAR] - Encrypted Content Detected!, Running Decryption.");
                            LoggerAccessor.LogInfo($"CompressedSize - {compressedSize}");
                            LoggerAccessor.LogInfo($"Size - {fileSize}");
                            LoggerAccessor.LogInfo($"dataStart - 0x{dataStart:X}");
                            LoggerAccessor.LogInfo($"UserData - 0x{userData:X}");
#endif
                            byte[] SignatureIV = BitConverter.GetBytes(ToolsImplementation.BuildSignatureIv((int)fileSize, (int)compressedSize, dataStart, userData));

                            if (BitConverter.IsLittleEndian)
                                Array.Reverse(SignatureIV);

                            // Copy the first 24 bytes from the source array to the destination array
                            Buffer.BlockCopy(data, 4, EncryptedSignatureHeader, 0, EncryptedSignatureHeader.Length);

                            byte[] DecryptedSignatureHeader;

                            switch (cdnMode)
                            {
                                case 2:
                                    DecryptedSignatureHeader = LIBSECURE.InitiateBlowfishBuffer(EncryptedSignatureHeader, ToolsImplementation.HDKSignatureKey, SignatureIV, "CTR");
                                    break;
                                case 1:
                                    DecryptedSignatureHeader = LIBSECURE.InitiateBlowfishBuffer(EncryptedSignatureHeader, ToolsImplementation.BetaSignatureKey, SignatureIV, "CTR");
                                    break;
                                default:
                                    DecryptedSignatureHeader = LIBSECURE.InitiateBlowfishBuffer(EncryptedSignatureHeader, ToolsImplementation.SignatureKey, SignatureIV, "CTR");
                                    break;
                            }

                            if (DecryptedSignatureHeader != null)
                            {
                                string SignatureHeaderHexString = OtherExtensions.ByteArrayToHexString(DecryptedSignatureHeader);

                                // Create a new byte array to store the remaining content
                                byte[] FileBytes = new byte[data.Length - 28];

                                // Copy the content after the first 28 bytes to the new array
                                Array.Copy(data, 28, FileBytes, 0, FileBytes.Length);

                                string SHA1HexString = NetHasher.ComputeSHA1String(FileBytes);

                                if (string.Equals(SHA1HexString, SignatureHeaderHexString.Substring(0, SignatureHeaderHexString.Length - 8))) // We strip the original file Compression size.
                                {
                                    if (tableOfContent.Size == 0) // The original Encryption Proxy seemed to only check for "lua" or "scene" file types, regardless if empty or not.
                                    {
                                        fileStream.Write(FileBytes, 0, FileBytes.Length);
                                        fileStream.Close();
                                    }
                                    else
                                    {
                                        ToolsImplementation.IncrementIVBytes(SignatureIV, 3);

                                        switch (cdnMode)
                                        {
                                            case 2:
                                                FileBytes = LIBSECURE.InitiateBlowfishBuffer(FileBytes, ToolsImplementation.HDKBlowfishKey, SignatureIV, "CTR");
                                                break;
                                            case 1:
                                                FileBytes = LIBSECURE.InitiateBlowfishBuffer(FileBytes, ToolsImplementation.BetaBlowfishKey, SignatureIV, "CTR");
                                                break;
                                            default:
                                                FileBytes = LIBSECURE.InitiateBlowfishBuffer(FileBytes, ToolsImplementation.BlowfishKey, SignatureIV, "CTR");
                                                break;
                                        }

                                        if (FileBytes != null)
                                        {
                                            try
                                            {
                                                FileBytes = await Zlib.EdgeZlibDecompress(FileBytes).ConfigureAwait(false);
                                            }
                                            catch
                                            {
                                                // Explanation, some files requires ICSharp handling for decompression, this is an expected behaviour.

                                                LoggerAccessor.LogDebug($"[RunUnBar] - ComponentAce failed to decompress file, switching to ICSharp engine...");

                                                try
                                                {
                                                    FileBytes = await Zlib.EdgeZlibDecompress(FileBytes, true).ConfigureAwait(false);
                                                }
                                                catch (Exception ex)
                                                {
                                                    LoggerAccessor.LogError($"[RunUnBar] - Errored out when processing Encryption Proxy encrypted content - {ex}");

                                                    FileBytes = data;
                                                }
                                            }

                                            fileStream.Write(FileBytes, 0, FileBytes.Length);
                                            fileStream.Close();
                                        }
                                        else
                                        {
                                            LoggerAccessor.LogError($"[RunUnBAR] - Encrypted file failed to decrypt, Writing original data.");
                                            fileStream.Write(data, 0, data.Length);
                                            fileStream.Close();
                                        }
                                    }
                                }
                                else
                                {
                                    LoggerAccessor.LogError($"[RunUnBAR] - Encrypted file (SHA1 - {SHA1HexString}) has been tempered with! (Reference SHA1 - {SignatureHeaderHexString.Substring(0, SignatureHeaderHexString.Length - 8)}), Aborting decryption.");
                                    fileStream.Write(data, 0, data.Length);
                                    fileStream.Close();
                                }
                            }
                            else
                            {
                                LoggerAccessor.LogError("[RunUnBAR] - Encrypted data SignatureHeader Decryption has failed.");
                                fileStream.Write(data, 0, data.Length);
                                fileStream.Close();
                            }
                        }
                        else
                        {
                            LoggerAccessor.LogError("[RunUnBAR] - Encrypted data not found in BAR or false positive! Decryption has failed.");
                            fileStream.Write(data, 0, data.Length);
                            fileStream.Close();
                        }
                    }
                    else
                    {
                        fileStream.Write(data, 0, data.Length);
                        fileStream.Close();
                    }
                }
#if DEBUG
                LoggerAccessor.LogInfo("Extracted file {0}", new object[1]
                {
                    Path.GetFileName(path)
                });
#endif
            }

            tableOfContent = null;
        }

        /// <summary>
        /// Whether XTEA-decrypted bytes are a real file rather than noise: a BAR / SHARC archive (either byte order), an SDAT,
        /// a type the analyser recognises, or exactly the entry's stated size.
        /// </summary>
        private static bool LooksDecrypted(byte[] bytes, TOCEntry entry)
        {
            if (bytes == null || bytes.Length < 4) return false;
            if ((bytes[0] == 0xAD && bytes[1] == 0xEF && bytes[2] == 0x17 && bytes[3] == 0xE1) ||
                (bytes[0] == 0xE1 && bytes[1] == 0x17 && bytes[2] == 0xEF && bytes[3] == 0xAD) ||
                (bytes[0] == 0x4E && bytes[1] == 0x50 && bytes[2] == 0x44 && bytes[3] == 0x00))
                return true;
            try
            {
                using (MemoryStream ms = new MemoryStream(bytes))
                {
                    string ext = FileTypeAnalyser.Instance.GetRegisteredExtension(FileTypeAnalyser.Instance.Analyse(ms));
                    if (!string.IsNullOrEmpty(ext) && !ext.Equals(".unknown", StringComparison.OrdinalIgnoreCase)) return true;
                }
            }
            catch { }
            return entry != null && entry.Size == entry.CompressedSize && bytes.Length == entry.Size;
        }

        /// <summary>The first bytes of a known container or file type (not just "anything the analyser accepts").</summary>
        private static bool HasKnownHeader(byte[] bytes)
        {
            if (bytes == null || bytes.Length < 4) return false;
            if ((bytes[0] == 0xAD && bytes[1] == 0xEF && bytes[2] == 0x17 && bytes[3] == 0xE1) ||
                (bytes[0] == 0xE1 && bytes[1] == 0x17 && bytes[2] == 0xEF && bytes[3] == 0xAD) ||
                (bytes[0] == 0x4E && bytes[1] == 0x50 && bytes[2] == 0x44 && bytes[3] == 0x00))
                return true;
            try
            {
                using (MemoryStream ms = new MemoryStream(bytes))
                {
                    string ext = FileTypeAnalyser.Instance.GetRegisteredExtension(FileTypeAnalyser.Instance.Analyse(ms));
                    return !string.IsNullOrEmpty(ext) && !ext.Equals(".unknown", StringComparison.OrdinalIgnoreCase);
                }
            }
            catch { return false; }
        }

        private static async Task<byte[]> TryEdgeZlibAsync(byte[] bytes)
        {
            try { return await Zlib.EdgeZlibDecompress(bytes).ConfigureAwait(false); }
            catch
            {
                try { return await Zlib.EdgeZlibDecompress(bytes, true).ConfigureAwait(false); }
                catch { return null; }
            }
        }

        /// <summary>
        /// The real content of a SHARC entry. Besides the plain case it handles what newer archives (1.86's CORE_OBJECTS.SHARC
        /// and the object SHARCs inside it) do:
        /// - entries that are XTEA-encrypted although their flag says edge-zlib / stored (the flag is the compression under
        ///   the encryption; CORE_OBJECTS stores its object SHARCs that way);
        /// - big-endian archives whose key and IV must be used as stored, not byte-swapped as the reader does for big
        ///   endian. Both byte orders are tried and the one that gives a valid file wins.
        /// </summary>
        private static async Task<byte[]> DecodeSharcEntryAsync(byte[] key, TOCEntry entry, byte[] data)
        {
            byte[] iv = entry.IV;
            if (key == null || key.Length != 16 || iv == null || iv.Length != 8) return data;
            var orders = new (byte[] Key, byte[] IV, string Name)[]
            {
                (key, iv, "as read"),
                (EndianUtils.EndianSwap(key), EndianUtils.EndianSwap(iv), "byte-swapped key and IV"),
            };

            if (entry.Compression == CompressionMethod.Encrypted)
            {
                byte[] fallback = null;
                foreach (var (k, v, name) in orders)
                {
                    byte[] dec = await ToolsImplementation.ProcessXTEAProxyAsync(data, k, (byte[])v.Clone()).ConfigureAwait(false);
                    byte[] inflated = await TryEdgeZlibAsync(dec).ConfigureAwait(false);
                    if (inflated != null && inflated.Length == entry.Size)
                    {
                        if (name != "as read") LoggerAccessor.LogInfo($"[RunUnBar] - Entry {entry.FileName.Value:X8} decrypted with the {name}.");
                        return inflated;
                    }
                    // encrypted but stored (an archive inside an archive): the decrypted bytes are the file
                    if (fallback == null && LooksDecrypted(dec, entry) && HasKnownHeader(dec)) fallback = dec;
                }
                if (fallback != null) return fallback;
                LoggerAccessor.LogError($"[RunUnBar] - Entry {entry.FileName.Value:X8} could not be decrypted; writing it as stored.");
                return data;
            }

            // flagged as not encrypted: keep it when it reads as a real file or decompressed fine. Retry with decryption only
            // when decompression failed, when an edge-zlib entry is no bigger than its "compressed" size (a real edge-zlib
            // stream has chunk headers, so it can't be), or when a stored entry isn't a recognisable file.
            if (HasKnownHeader(data)) return data;
            bool decompressFailed = entry.Compression != CompressionMethod.Uncompressed && ReferenceEquals(data, entry.RawData);
            bool sizesImpossible = entry.Compression == CompressionMethod.EdgeZLib && entry.Size <= entry.CompressedSize;
            if (!decompressFailed && !sizesImpossible && entry.Compression != CompressionMethod.Uncompressed) return data;
            byte[] raw = entry.RawData ?? data;
            foreach (var (k, v, name) in orders)
            {
                byte[] dec = await ToolsImplementation.ProcessXTEAProxyAsync(raw, k, (byte[])v.Clone()).ConfigureAwait(false);
                if (entry.Compression == CompressionMethod.EdgeZLib && entry.Size > entry.CompressedSize)
                {
                    byte[] inflated = await TryEdgeZlibAsync(dec).ConfigureAwait(false);
                    if (inflated != null && inflated.Length == entry.Size)
                    {
                        LoggerAccessor.LogInfo($"[RunUnBar] - Entry {entry.FileName.Value:X8} is encrypted although flagged {entry.Compression}; decrypted ({name}) and inflated.");
                        return inflated;
                    }
                }
                if (HasKnownHeader(dec))
                {
                    LoggerAccessor.LogInfo($"[RunUnBar] - Entry {entry.FileName.Value:X8} is encrypted although flagged {entry.Compression}; decrypted ({name}).");
                    return dec;
                }
            }
            return data;
        }

        private static async void ExtractToFileBarVersion2(byte[] Key, BARArchive archive, HashedFileName FileName, string outDir)
        {
            TOCEntry tableOfContent = archive.TableOfContents[FileName];
            string path = string.Empty;
            if (!string.IsNullOrEmpty(tableOfContent.Path))
                path = string.Format("{0}{1}{2}", outDir, Path.DirectorySeparatorChar, tableOfContent.Path.Replace('/', Path.DirectorySeparatorChar)).ToUpper();
            byte[] data = tableOfContent.GetData(archive.GetHeader().Flags);
            byte[] decoded = await DecodeSharcEntryAsync(Key, tableOfContent, data).ConfigureAwait(false);
            if (tableOfContent.Compression == CompressionMethod.Encrypted)
            {
#if DEBUG
                LoggerAccessor.LogInfo("[RunUnBAR] - Encrypted Content Detected!, Running Decryption.");
                LoggerAccessor.LogInfo($"Key - {OtherExtensions.ByteArrayToHexString(Key)}");
                LoggerAccessor.LogInfo($"IV - {OtherExtensions.ByteArrayToHexString(tableOfContent.IV)}");
#endif

                byte[] FileBytes = decoded;

                using (MemoryStream memoryStream = new MemoryStream(FileBytes))
                {
                    string registeredExtension = string.Empty;

                    try
                    {
                        registeredExtension = FileTypeAnalyser.Instance.GetRegisteredExtension(FileTypeAnalyser.Instance.Analyse(memoryStream));
                    }
                    catch
                    {
                        registeredExtension = ".unknown";
                    }


                    if (path == string.Empty)
                        path = string.Format("{0}{1}{2:X8}{3}", outDir, Path.DirectorySeparatorChar, FileName.Value, registeredExtension).ToUpper();

                    string outdirectory = Path.GetDirectoryName(path);
                    if (!string.IsNullOrEmpty(outdirectory))
                    {
                        Directory.CreateDirectory(outdirectory);

                        using (FileStream fileStream = File.Open(path, (FileMode)2))
                        {
                            fileStream.Write(FileBytes, 0, FileBytes.Length);
                            fileStream.Close();
                        }
                    }

                    memoryStream.Flush();
                }
            }
            else
            {
                using (MemoryStream memoryStream = new MemoryStream(decoded))
                {
                    string registeredExtension = string.Empty;

                    try
                    {
                        registeredExtension = FileTypeAnalyser.Instance.GetRegisteredExtension(FileTypeAnalyser.Instance.Analyse(memoryStream));
                    }
                    catch
                    {
                        registeredExtension = ".unknown";
                    }

                    if (path == string.Empty)
                        path = string.Format("{0}{1}{2:X8}{3}", outDir, Path.DirectorySeparatorChar, FileName.Value, registeredExtension).ToUpper();

                    string outdirectory = Path.GetDirectoryName(path);
                    if (!string.IsNullOrEmpty(outdirectory))
                    {
                        Directory.CreateDirectory(outdirectory);

                        using (FileStream fileStream = File.Open(path, (FileMode)2))
                        {
                            fileStream.Write(decoded, 0, decoded.Length);
                            fileStream.Close();
                        }
                    }

                    memoryStream.Flush();
                }
            }
#if DEBUG
            LoggerAccessor.LogInfo("Extracted file {0}", new object[1]
            {
                Path.GetFileName(path)
            });
#endif
            tableOfContent = null;
        }


        /// <summary>
        /// Finds a matching byte array within an other byte array.
        /// <para>Trouve un tableau de bytes correspondant dans un autre tableau de bytes.</para>
        /// </summary>
        /// <param name="data1">The data to search for.</param>
        /// <param name="data2">The data to search into for the data1.</param>
        /// <returns>A int (-1 if not found).</returns>
        private static int FindDataPositionInBinary(byte[] data1, byte[] data2)
        {
            if (data1 == null || data2 == null)
                return -1;

            for (int i = 0; i < data1.Length - data2.Length + 1; i++)
            {
                bool found = true;
                for (int j = 0; j < data2.Length; j++)
                {
                    if (data1[i + j] != data2[j])
                    {
                        found = false;
                        break;
                    }
                }

                if (found)
                    return i;
            }

            return -1; // Data2 not found in Data1
        }

        
    }
}
