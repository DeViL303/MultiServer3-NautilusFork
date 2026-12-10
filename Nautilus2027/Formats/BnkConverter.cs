#nullable disable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using NAudio.Wave;
using Nautilus2027.Formats.Home;

namespace Nautilus2027.Formats
{
    public enum BnkOutputFormat { Wav, Mp3 }

    /// <summary>A bank wave shown in the BNK / SMT preview window.</summary>
    public sealed class BnkPreviewItem
    {
        public string BankName { get; set; }
        public string WaveName { get; set; }
        public string SourceBankPath { get; set; }
        public int WaveIndex { get; set; }
        public BnkCodec Codec { get; set; }
        public int SampleRate { get; set; }
        public double DurationSeconds { get; set; }
        public string Error { get; set; }
        public bool CanPlay => string.IsNullOrEmpty(Error);
    }

    /// <summary>
    /// Native Sony SCREAM/SBlk BNK unpacking and repacking. Waves are decoded to WAV or MP3; the original bank and a
    /// manifest are always retained so that the original data can be repacked byte-for-byte when no wave is changed.
    /// </summary>
    public static class BnkConverter
    {
        public const string OriginalName = "_ORIGINAL.BNK";
        private const int CombinedSampleRate = 44100;
        private static readonly JsonSerializerOptions Pretty = new JsonSerializerOptions { WriteIndented = true };

        private static string Safe(string s)
        {
            var sb = new StringBuilder();
            foreach (char c in s ?? "") sb.Append(char.IsLetterOrDigit(c) || c == '_' || c == '-' ? c : '_');
            return sb.Length == 0 ? "wave" : sb.ToString();
        }

        public static string Describe(string path)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"-- {Path.GetFileName(path)} ({new FileInfo(path).Length:N0} bytes)");
            if (path.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            {
                var (bank, waves, _) = LoadManifest(path);
                sb.AppendLine($"     Unpacked bank {bank.Waves.Count} wave(s); {waves.Count} listed in the JSON");
                return sb.ToString();
            }
            sb.Append(HmBnk.Describe(HmBnk.Read(File.ReadAllBytes(path))));
            return sb.ToString();
        }

        /// <summary>Backwards-compatible WAV / individual-wave default.</summary>
        public static List<string> Unpack(string bnkPath, string outputRoot) =>
            Unpack(bnkPath, outputRoot, BnkOutputFormat.Wav, false);

        /// <summary>Unpacks a bank to WAV or MP3, optionally concatenating all waves into one audio file.</summary>
        public static List<string> Unpack(string bnkPath, string outputRoot, BnkOutputFormat outputFormat, bool combineAll)
        {
            var log = new List<string>();
            var bytes = File.ReadAllBytes(bnkPath);
            var f = HmBnk.Read(bytes); // also validates SBlk payloads that happen to use an .smt extension
            string name = Path.GetFileNameWithoutExtension(bnkPath).ToUpperInvariant();
            string dir = Path.Combine(outputRoot, name);
            Directory.CreateDirectory(dir);
            File.WriteAllBytes(Path.Combine(dir, OriginalName), bytes);

            bool needsEncoder = outputFormat == BnkOutputFormat.Mp3 &&
                                (combineAll || f.Waves.Any(w => w.Codec != BnkCodec.Mpeg));
            string ffmpegPath = GetFfmpegPath();
            if (needsEncoder && !File.Exists(ffmpegPath))
                throw new FileNotFoundException("MP3 conversion needs ffmpeg.exe. Put it in Nautilus' dependencies folder (the same location used by the video converter), then retry.", ffmpegPath);

            var list = new JsonArray();
            int ok = 0;
            if (combineAll)
            {
                string extension = outputFormat == BnkOutputFormat.Mp3 ? ".mp3" : ".wav";
                string combinedName = name + "_Combined" + extension;
                string combinedPath = Path.Combine(dir, combinedName);
                string tempWav = Path.Combine(dir, "." + name + "_Combined.tmp.wav");
                try
                {
                    WriteCombinedWav(f, tempWav);
                    if (outputFormat == BnkOutputFormat.Mp3)
                        EncodeWavToMp3(tempWav, combinedPath, ffmpegPath);
                    else
                        File.Copy(tempWav, combinedPath, true);
                }
                finally
                {
                    try { if (File.Exists(tempWav)) File.Delete(tempWav); } catch { }
                }

                foreach (var w in f.Waves)
                {
                    var entry = new JsonObject
                    {
                        ["index"] = w.Index,
                        ["name"] = w.Name,
                        ["codec"] = w.Codec.ToString(),
                        ["rate"] = w.SampleRate,
                        ["loop"] = w.Loop,
                        ["file"] = null,
                        ["note"] = "Included in the combined export; this wave is left unchanged when repacking."
                    };
                    list.Add(entry);
                    ok++;
                }
                log.Add($"     {combinedName} (all {f.Waves.Count} wave(s), concatenated in bank order)");
            }
            else
            {
                foreach (var w in f.Waves)
                {
                    string baseName = $"{w.Index:00}_{Safe(w.Name)}";
                    string ext = outputFormat == BnkOutputFormat.Mp3 ? ".mp3" : ".wav";
                    string outputName = baseName + ext;
                    var entry = new JsonObject
                    {
                        ["index"] = w.Index,
                        ["name"] = w.Name,
                        ["codec"] = w.Codec.ToString(),
                        ["rate"] = w.SampleRate,
                        ["loop"] = w.Loop,
                    };
                    try
                    {
                        // MPEG waves already contain MP3 frames, so preserve those frames directly when MP3 is selected.
                        if (w.Codec == BnkCodec.Mpeg && outputFormat == BnkOutputFormat.Mp3)
                        {
                            File.WriteAllBytes(Path.Combine(dir, outputName), ExtractMpegPayload(f, w));
                            entry["file"] = outputName;
                            entry["note"] = "MPEG wave: extracted as stored, without re-encoding";
                            log.Add($"     {outputName} (MPEG, as stored)");
                        }
                        else
                        {
                            var (pcm, rate, loopStart, loopEnd) = DecodeWave(f, w);
                            if (pcm == null || pcm.Length == 0) throw new InvalidDataException("the wave decoded to no samples");
                            byte[] wav = HmBnk.Wav(pcm, rate, loopStart, loopEnd);
                            string outPath = Path.Combine(dir, outputName);
                            if (outputFormat == BnkOutputFormat.Mp3)
                            {
                                string tempWav = Path.Combine(dir, "." + baseName + ".tmp.wav");
                                try
                                {
                                    File.WriteAllBytes(tempWav, wav);
                                    EncodeWavToMp3(tempWav, outPath, ffmpegPath);
                                }
                                finally { try { if (File.Exists(tempWav)) File.Delete(tempWav); } catch { } }
                            }
                            else File.WriteAllBytes(outPath, wav);

                            entry["file"] = outputName;
                            entry["hash"] = HmBnk.PcmHash(pcm).ToString("x8");
                            if (outputFormat == BnkOutputFormat.Mp3)
                                entry["fileHash"] = FileSha256(outPath);
                            entry["seconds"] = Math.Round(pcm.Length / (double)Math.Max(1, rate), 3);
                            if (w.Loop) { entry["loopStart"] = Math.Max(0, loopStart); entry["loopEnd"] = loopEnd < 0 ? pcm.Length : loopEnd; }
                            if (outputFormat == BnkOutputFormat.Mp3)
                                entry["note"] = "Lossy MP3 export; the packer can decode this file back to the bank's original codec.";
                            log.Add($"     {outputName} ({w.Codec}, {rate:N0} Hz)");
                        }
                        ok++;
                    }
                    catch (Exception ex)
                    {
                        log.Add($"     {baseName}: could not be exported ({ex.Message})");
                        entry["error"] = ex.Message;
                    }
                    list.Add(entry);
                }
            }

            var manifest = new JsonObject
            {
                ["format"] = "Home BNK",
                ["source"] = Path.GetFileName(bnkPath),
                ["original"] = OriginalName,
                ["outputFormat"] = outputFormat.ToString(),
                ["combined"] = combineAll,
                ["note"] = combineAll
                    ? "This is a combined listening export. Individual wave files are not created; repacking keeps the original bank waves unchanged."
                    : "Replace the listed WAV or MP3 files to edit supported waves, set \"loop\" if needed, then repack this .bnk.json. Unchanged MP3 exports are detected by file hash and leave the original wave byte-for-byte intact; edited MP3s are decoded back to the bank's original codec. MPEG bank waves are kept unchanged when repacking.",
                ["waves"] = list,
            };
            string manifestPath = Path.Combine(dir, name + ".bnk.json");
            File.WriteAllText(manifestPath, manifest.ToJsonString(Pretty), new UTF8Encoding(false));
            log.Insert(0, $"-- Unpacked: {Path.GetFileName(bnkPath)} -> {dir} ({ok} of {f.Waves.Count} wave(s)){(combineAll ? ", combined" : "")}");
            foreach (var w in f.Warnings) log.Add("     Warning: " + w);
            return log;
        }

        private static string GetFfmpegPath()
        {
            string appDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? AppDomain.CurrentDomain.BaseDirectory;
            return Path.Combine(appDir, "dependencies", "ffmpeg.exe");
        }

        private static string FileSha256(string path)
        {
            using var sha = SHA256.Create();
            using var stream = File.OpenRead(path);
            return Convert.ToHexString(sha.ComputeHash(stream));
        }

        private static void EncodeWavToMp3(string wavPath, string mp3Path, string ffmpegPath)
        {
            string partialPath = mp3Path + ".partial.mp3";
            try
            {
                var info = new ProcessStartInfo
                {
                    FileName = ffmpegPath,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardError = true,
                };
                foreach (string arg in new[] { "-hide_banner", "-loglevel", "error", "-y", "-i", wavPath, "-vn", "-c:a", "libmp3lame", "-q:a", "2", partialPath })
                    info.ArgumentList.Add(arg);
                using var process = Process.Start(info);
                if (process == null) throw new InvalidOperationException("ffmpeg could not be started");
                string error = process.StandardError.ReadToEnd();
                process.WaitForExit();
                if (process.ExitCode != 0 || !File.Exists(partialPath))
                    throw new InvalidOperationException("ffmpeg could not encode the MP3: " + (string.IsNullOrWhiteSpace(error) ? $"exit code {process.ExitCode}" : error.Trim()));
                File.Copy(partialPath, mp3Path, true);
            }
            finally { try { if (File.Exists(partialPath)) File.Delete(partialPath); } catch { } }
        }

        private static byte[] ExtractMpegPayload(BnkFile f, BnkWave w)
        {
            long at = f.DataAt + (long)w.Offset + 0x80;
            long len = (long)w.Size - 0x80;
            if (len <= 0 || at < 0 || at + len > f.Data.Length)
                throw new InvalidDataException("the MPEG payload is empty or runs past the bank data");
            return f.Data.AsSpan((int)at, (int)len).ToArray();
        }

        private static (short[] Pcm, int Rate, int LoopStart, int LoopEnd) DecodeWave(BnkFile f, BnkWave w)
        {
            if (w.Codec == BnkCodec.Mpeg)
            {
                int rate;
                var pcm = DecodeMp3Bytes(ExtractMpegPayload(f, w), out rate);
                return (pcm, rate, -1, -1);
            }
            var samples = HmBnk.Decode(f, w, out int loopStart, out int loopEnd);
            return (samples, w.SampleRate, loopStart, loopEnd);
        }

        private static short[] DecodeMp3Bytes(byte[] mp3, out int rate)
        {
            using var stream = new MemoryStream(mp3, false);
            using var reader = new Mp3FileReader(stream);
            return ReadMp3Reader(reader, out rate);
        }

        private static short[] ReadMp3Reader(Mp3FileReader reader, out int rate)
        {
            rate = reader.WaveFormat.SampleRate;
            int channels = Math.Max(1, reader.WaveFormat.Channels);
            if (reader.WaveFormat.BitsPerSample != 16)
                throw new NotSupportedException($"MP3 decoder returned {reader.WaveFormat.BitsPerSample}-bit PCM; 16-bit output was expected");
            int frameBytes = channels * 2;
            var buffer = new byte[65536];
            var mono = new List<short>();
            int read;
            while ((read = reader.Read(buffer, 0, buffer.Length)) > 0)
            {
                int usable = read - (read % frameBytes);
                for (int p = 0; p < usable; p += frameBytes)
                {
                    int sum = 0;
                    for (int ch = 0; ch < channels; ch++) sum += BitConverter.ToInt16(buffer, p + ch * 2);
                    mono.Add((short)Math.Clamp(sum / channels, short.MinValue, short.MaxValue));
                }
            }
            return mono.ToArray();
        }

        private static void WriteCombinedWav(BnkFile f, string path)
        {
            using var writer = new WaveFileWriter(path, new WaveFormat(CombinedSampleRate, 16, 1));
            int written = 0;
            foreach (var wave in f.Waves.OrderBy(w => w.Index))
            {
                var (pcm, rate, _, _) = DecodeWave(f, wave);
                if (pcm == null || pcm.Length == 0) continue;
                short[] converted = Resample(pcm, rate, CombinedSampleRate);
                var bytes = new byte[converted.Length * 2];
                Buffer.BlockCopy(converted, 0, bytes, 0, bytes.Length);
                writer.Write(bytes, 0, bytes.Length);
                written++;
            }
            if (written == 0) throw new InvalidDataException("the bank contains no decodable waves to combine");
        }

        private static short[] Resample(short[] input, int sourceRate, int targetRate)
        {
            if (input == null || input.Length == 0) return Array.Empty<short>();
            if (sourceRate <= 0 || sourceRate == targetRate) return input;
            int count = Math.Max(1, (int)Math.Round(input.Length * (double)targetRate / sourceRate));
            var output = new short[count];
            for (int i = 0; i < count; i++)
            {
                double pos = i * (double)sourceRate / targetRate;
                int left = Math.Min((int)pos, input.Length - 1);
                int right = Math.Min(left + 1, input.Length - 1);
                double fraction = pos - left;
                output[i] = (short)Math.Clamp((int)Math.Round(input[left] + (input[right] - input[left]) * fraction), short.MinValue, short.MaxValue);
            }
            return output;
        }

        /// <summary>Lists all playable waves from BNK files, or from unpacked .bnk.json manifests.</summary>
        public static List<BnkPreviewItem> GetPreviewItems(IEnumerable<string> paths)
        {
            var result = new List<BnkPreviewItem>();
            foreach (string path in (paths ?? Enumerable.Empty<string>()).Where(File.Exists).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                try
                {
                    BnkFile bank;
                    string sourcePath;
                    string bankName;
                    if (path.EndsWith(".bnk.json", StringComparison.OrdinalIgnoreCase))
                    {
                        var loaded = LoadManifest(path);
                        bank = loaded.Bank;
                        sourcePath = GetManifestOriginalPath(path, loaded.Dir);
                        bankName = Path.GetFileNameWithoutExtension(Path.GetFileNameWithoutExtension(path));
                    }
                    else
                    {
                        bank = HmBnk.Read(File.ReadAllBytes(path));
                        sourcePath = path;
                        bankName = Path.GetFileNameWithoutExtension(path);
                    }

                    foreach (var wave in bank.Waves)
                    {
                        int rate = wave.SampleRate;
                        double seconds = 0;
                        string waveError = null;
                        try
                        {
                            if (wave.Codec == BnkCodec.Mpeg)
                            {
                                using var stream = new MemoryStream(ExtractMpegPayload(bank, wave), false);
                                using var reader = new Mp3FileReader(stream);
                                seconds = reader.TotalTime.TotalSeconds;
                                rate = reader.WaveFormat.SampleRate;
                            }
                            else
                            {
                                var pcm = HmBnk.Decode(bank, wave, out _, out _);
                                if (pcm == null || pcm.Length == 0)
                                    throw new InvalidDataException("the wave contains no decodable audio samples");
                                seconds = pcm.Length / (double)Math.Max(1, rate);
                            }
                        }
                        catch (Exception ex)
                        {
                            // Keep the remaining waves visible even when one entry is damaged or uses an unsupported codec.
                            waveError = ex.Message;
                        }
                        result.Add(new BnkPreviewItem
                        {
                            BankName = bankName,
                            WaveName = wave.Name,
                            SourceBankPath = sourcePath,
                            WaveIndex = wave.Index,
                            Codec = wave.Codec,
                            SampleRate = rate,
                            DurationSeconds = seconds,
                            Error = waveError,
                        });
                    }
                }
                catch (Exception ex)
                {
                    result.Add(new BnkPreviewItem
                    {
                        BankName = Path.GetFileName(path),
                        WaveName = "Could not read this file",
                        SourceBankPath = path,
                        Error = ex.Message,
                    });
                }
            }
            return result;
        }

        /// <summary>Writes one preview wave to the preview window's temporary folder and returns its path.</summary>
        public static string CreatePreviewFile(BnkPreviewItem item, string tempDirectory)
        {
            if (item == null || !item.CanPlay) throw new InvalidOperationException(item?.Error ?? "No wave was selected");
            var bank = HmBnk.Read(File.ReadAllBytes(item.SourceBankPath));
            var wave = bank.Waves.FirstOrDefault(w => w.Index == item.WaveIndex);
            if (wave == null) throw new InvalidDataException("the selected wave is no longer present in the bank");
            Directory.CreateDirectory(tempDirectory);
            string safeName = Safe(wave.Name);
            if (wave.Codec == BnkCodec.Mpeg)
            {
                string mp3Path = Path.Combine(tempDirectory, $"{Guid.NewGuid():N}_{safeName}.mp3");
                File.WriteAllBytes(mp3Path, ExtractMpegPayload(bank, wave));
                return mp3Path;
            }
            var pcm = HmBnk.Decode(bank, wave, out int loopStart, out int loopEnd);
            if (pcm == null || pcm.Length == 0) throw new InvalidDataException("the selected wave contains no decodable samples");
            string wavPath = Path.Combine(tempDirectory, $"{Guid.NewGuid():N}_{safeName}.wav");
            File.WriteAllBytes(wavPath, HmBnk.Wav(pcm, wave.SampleRate, loopStart, loopEnd));
            return wavPath;
        }

        private static string GetManifestOriginalPath(string manifestPath, string dir)
        {
            JsonNode root = JsonNode.Parse(File.ReadAllText(manifestPath));
            string original = root is JsonObject j ? Str(j["original"]) ?? OriginalName : OriginalName;
            if (original.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || original.Contains("..")) original = OriginalName;
            return Path.Combine(dir, original);
        }

        private static (BnkFile Bank, List<JsonObject> Waves, string Dir) LoadManifest(string manifestPath)
        {
            JsonNode root;
            try { root = JsonNode.Parse(File.ReadAllText(manifestPath), documentOptions: new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip }); }
            catch (JsonException ex) { throw new InvalidDataException("the .bnk.json can't be read: " + ex.Message); }
            if (!(root is JsonObject j) || !(j["format"] is JsonValue fv && fv.TryGetValue(out string fmt) && fmt == "Home BNK"))
                throw new InvalidDataException("not a BNK list made by this tool (\"format\": \"Home BNK\")");
            string dir = Path.GetDirectoryName(Path.GetFullPath(manifestPath));
            string orig = j["original"] is JsonValue ov && ov.TryGetValue(out string o) ? o : OriginalName;
            if (orig.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || orig.Contains("..")) orig = OriginalName;
            string origPath = Path.Combine(dir, orig);
            if (!File.Exists(origPath)) throw new InvalidDataException($"{orig} (the original bank) isn't beside the .bnk.json");
            var bank = HmBnk.Read(File.ReadAllBytes(origPath));
            var waves = ((j["waves"] as JsonArray) ?? new JsonArray()).OfType<JsonObject>().ToList();
            return (bank, waves, dir);
        }

        private static int? Int(JsonNode n) => n is JsonValue v && v.TryGetValue(out double d) && double.IsFinite(d) ? (int)d : (int?)null;
        private static bool? Bool(JsonNode n) => n is JsonValue v && v.TryGetValue(out bool b) ? b : (bool?)null;
        private static string Str(JsonNode n) => n is JsonValue v && v.TryGetValue(out string s) ? s : null;

        /// <summary>Repacks an unpacked bank (its .bnk.json) to outputDir\NAME.BNK; returns the lines to report.</summary>
        public static List<string> Pack(string manifestPath, string outputDir, OverwriteBehavior overwrite)
        {
            var log = new List<string>();
            var (bank, waves, dir) = LoadManifest(manifestPath);
            var edits = new List<HmBnk.WaveEdit>();
            int changed = 0;
            foreach (var wj in waves)
            {
                int? idx = Int(wj["index"]);
                if (idx == null || idx < 0 || idx >= bank.Waves.Count) { log.Add($"     a wave in the JSON has no valid index: skipped"); continue; }
                var w = bank.Waves[idx.Value];
                string file = Str(wj["file"]);
                if (w.Codec == BnkCodec.Mpeg)
                {
                    if (Str(wj["file"]) != null) log.Add($"     wave {idx} ({w.Name}): MPEG waves are kept as they are when repacking");
                    continue;
                }
                if (file == null || file.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) { log.Add($"     wave {idx}: no file named: kept"); continue; }
                string audioPath = Path.Combine(dir, file);
                if (!File.Exists(audioPath)) { log.Add($"     {file} is missing: wave kept as it was"); continue; }
                if (Path.GetExtension(audioPath).Equals(".mp3", StringComparison.OrdinalIgnoreCase))
                {
                    string exportedHash = Str(wj["fileHash"]);
                    if (!string.IsNullOrEmpty(exportedHash) && string.Equals(exportedHash, FileSha256(audioPath), StringComparison.OrdinalIgnoreCase))
                    {
                        log.Add($"     {file}: unchanged MP3 export, original wave kept byte-for-byte");
                        continue;
                    }
                }
                short[] pcm;
                int rate, ls, le;
                try
                {
                    if (Path.GetExtension(audioPath).Equals(".mp3", StringComparison.OrdinalIgnoreCase))
                    {
                        pcm = DecodeMp3Bytes(File.ReadAllBytes(audioPath), out rate);
                        ls = le = -1;
                    }
                    else pcm = HmBnk.ReadWav(File.ReadAllBytes(audioPath), out rate, out ls, out le);
                }
                catch (Exception ex) { log.Add($"     {file}: {ex.Message}: wave kept as it was"); continue; }
                if (pcm.Length == 0) { log.Add($"     {file} is empty: wave kept as it was"); continue; }
                bool loop = Bool(wj["loop"]) ?? w.Loop;
                // Loop points: the WAV's smpl loop wins, then the JSON's loopStart / loopEnd.
                int exportedLoopStart = Int(wj["loopStart"]) ?? 0;
                int exportedLoopEnd = Int(wj["loopEnd"]) ?? -1;
                int loopStart = ls >= 0 ? ls : exportedLoopStart;
                int loopEnd = ls >= 0 ? le : exportedLoopEnd;
                string hash = HmBnk.PcmHash(pcm).ToString("x8");
                bool samePcm = hash == Str(wj["hash"]);
                bool sameLoop = loop == w.Loop;
                bool sameLoopPoints = !loop || !w.Loop || (loopStart == exportedLoopStart &&
                    (loopEnd < 0 || loopEnd >= pcm.Length || exportedLoopEnd < 0 || loopEnd == exportedLoopEnd));
                bool sameRate = rate == w.SampleRate;
                if (samePcm && sameLoop && sameLoopPoints && sameRate) continue;
                var e = new HmBnk.WaveEdit { Wave = w };
                var loopNotes = new List<string>();
                if (!samePcm || !sameLoop || !sameLoopPoints)
                {
                    int encodeLoopStart = loopStart;
                    if (loop) pcm = HmBnk.PrepareLoop(w.Codec, pcm, loopStart, loopEnd, out encodeLoopStart, loopNotes);
                    if (loop && Path.GetExtension(audioPath).Equals(".mp3", StringComparison.OrdinalIgnoreCase))
                        loopNotes.Add("looping wave rebuilt from an MP3: MP3 encoding adds silence at the start, so the loop point may be off; use WAV for looping waves");
                    e.Bytes = HmBnk.Encode(w.Codec, pcm, loop, encodeLoopStart);
                    e.Loop = loop;
                }
                if (!sameRate) e.SampleRate = rate;
                edits.Add(e);
                changed++;
                log.Add($"     {file}: " + string.Join(", ", new[]
                {
                    !samePcm ? $"re-encoded ({w.Codec}, {pcm.Length / (double)rate:0.00} s)" : null,
                    !sameRate ? $"rate {w.SampleRate} -> {rate} Hz (pitch changed to match)" : null,
                    !sameLoop ? (loop ? "now loops" : "no longer loops") : null,
                    sameLoop && !sameLoopPoints ? $"loop points changed (start {loopStart:N0})" : null,
                }.Concat(loopNotes).Where(x => x != null)));
            }
            byte[] outBytes = changed == 0 ? bank.Data : HmBnk.Rebuild(bank, edits);
            var back = HmBnk.Read(outBytes);
            if (back.Waves.Count != bank.Waves.Count) throw new InvalidDataException("read-back check failed (wave count changed)");
            string name = Path.GetFileNameWithoutExtension(Path.GetFileNameWithoutExtension(manifestPath)).ToUpperInvariant();
            Directory.CreateDirectory(outputDir);
            string outName = ModelConverter.ReserveName(name, n => Path.Combine(outputDir, n + ".BNK"), overwrite, out bool renamed);
            if (outName == null) { log.Insert(0, $"-- SKIPPED: {name}.BNK already exists - See settings to change"); return log; }
            string outPath = Path.Combine(outputDir, outName + ".BNK");
            File.WriteAllBytes(outPath, outBytes);
            log.Insert(0, $"-- Success: {Path.GetFileName(manifestPath)} -> {outPath}{(renamed ? " (Renamed)" : "")} ({changed} wave(s) changed, {outBytes.Length:N0} bytes)" +
                          (changed == 0 ? " - identical to the original" : ""));
            return log;
        }
    }
}
