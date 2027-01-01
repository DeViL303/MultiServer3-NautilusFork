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
using NAudio.MediaFoundation;
using NAudio.Wave;
using Nautilus2027.Formats.Home;

namespace Nautilus2027.Formats
{
    public enum BnkOutputFormat { Wav, Mp3, Flac }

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
            // MP3 encoding uses ffmpeg.exe from the dependencies folder when it is there, otherwise Windows' own MP3 encoder.
            string ffmpegPath = GetFfmpegPath();

            var list = new JsonArray();
            int ok = 0;
            if (combineAll)
            {
                string extension = outputFormat == BnkOutputFormat.Mp3 ? ".mp3" : outputFormat == BnkOutputFormat.Flac ? ".flac" : ".wav";
                string combinedName = name + "_Combined" + extension;
                string combinedPath = Path.Combine(dir, combinedName);
                string tempWav = Path.Combine(dir, "." + name + "_Combined.tmp.wav");
                try
                {
                    if (outputFormat == BnkOutputFormat.Flac)
                        File.WriteAllBytes(combinedPath, Flac.Write(CombinedPcm(f), CombinedSampleRate));
                    else
                    {
                        WriteCombinedWav(f, tempWav);
                        if (outputFormat == BnkOutputFormat.Mp3)
                            EncodeWavToMp3(tempWav, combinedPath, ffmpegPath);
                        else
                            File.Copy(tempWav, combinedPath, true);
                    }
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
                    string ext = outputFormat == BnkOutputFormat.Mp3 ? ".mp3" : outputFormat == BnkOutputFormat.Flac ? ".flac" : ".wav";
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
                            else if (outputFormat == BnkOutputFormat.Flac)
                                File.WriteAllBytes(outPath, Flac.Write(pcm, rate, loopStart, loopEnd));   // lossless: repacks like a WAV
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
                    : "Replace the listed WAV, FLAC or MP3 files to edit supported waves, set \"loop\" if needed, then repack this .bnk.json. Unchanged MP3 exports are detected by file hash and leave the original wave byte-for-byte intact; edited MP3s are decoded back to the bank's original codec. MPEG bank waves are kept unchanged when repacking.",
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
            if (!File.Exists(ffmpegPath))
            {
                EncodeWavToMp3WithWindows(wavPath, mp3Path);
                return;
            }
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
                using var process = ProcessGuard.Start(info);   // ends with Nautilus (1.40)
                if (process == null) throw new InvalidOperationException("ffmpeg could not be started");
                string error = process.StandardError.ReadToEnd();
                process.WaitForExit();
                if (process.ExitCode != 0 || !File.Exists(partialPath))
                    throw new InvalidOperationException("ffmpeg could not encode the MP3: " + (string.IsNullOrWhiteSpace(error) ? $"exit code {process.ExitCode}" : error.Trim()));
                File.Copy(partialPath, mp3Path, true);
            }
            finally { try { if (File.Exists(partialPath)) File.Delete(partialPath); } catch { } }
        }

        // Windows' Media Foundation MP3 encoder (built into Windows 8 and later). It takes 32, 44.1 or 48 kHz, so other
        // rates are resampled to 44.1 kHz first.
        private static void EncodeWavToMp3WithWindows(string wavPath, string mp3Path)
        {
            string partialPath = mp3Path + ".partial.mp3";
            try
            {
                short[] pcm = HmBnk.ReadWav(File.ReadAllBytes(wavPath), out int rate, out _, out _);
                if (rate != 32000 && rate != 44100 && rate != 48000)
                {
                    pcm = ResampleSinc(pcm, rate, 44100);
                    rate = 44100;
                }
                var bytes = new byte[pcm.Length * 2];
                Buffer.BlockCopy(pcm, 0, bytes, 0, bytes.Length);
                MediaFoundationApi.Startup();
                using (var input = new RawSourceWaveStream(new MemoryStream(bytes, false), new WaveFormat(rate, 16, 1)))
                    MediaFoundationEncoder.EncodeToMp3(input, partialPath, 128000);
                File.Copy(partialPath, mp3Path, true);
            }
            catch (Exception ex) when (ex is not IOException)
            {
                throw new InvalidOperationException("Windows could not encode the MP3 (" + ex.Message + "). Put ffmpeg.exe in the dependencies folder to encode with ffmpeg instead, or export WAV.", ex);
            }
            finally { try { if (File.Exists(partialPath)) File.Delete(partialPath); } catch { } }
        }

        /// <summary>Windowed-sinc resampler (band-limited, so lowering the rate doesn't alias). Mono 16-bit.</summary>
        internal static short[] ResampleSinc(short[] input, int sourceRate, int targetRate)
        {
            if (input == null || input.Length == 0) return Array.Empty<short>();
            if (sourceRate <= 0 || targetRate <= 0 || sourceRate == targetRate) return input;
            double ratio = (double)targetRate / sourceRate;
            int count = Math.Max(1, (int)Math.Round(input.Length * ratio));
            double cutoff = Math.Min(1.0, ratio) * 0.97;        // fraction of the source's Nyquist frequency kept
            int half = (int)Math.Ceiling(16 / cutoff);          // filter half-width in source samples
            var output = new short[count];
            for (int i = 0; i < count; i++)
            {
                double t = i / ratio;
                int centre = (int)Math.Floor(t);
                double sum = 0, weight = 0;
                for (int k = centre - half + 1; k <= centre + half; k++)
                {
                    if (k < 0 || k >= input.Length) continue;
                    double d = t - k;
                    double x = Math.PI * cutoff * d;
                    double sinc = Math.Abs(x) < 1e-9 ? 1.0 : Math.Sin(x) / x;
                    double window = 0.5 * (1 + Math.Cos(Math.PI * d / half));
                    double c = sinc * window;
                    sum += input[k] * c;
                    weight += c;
                }
                double v = weight != 0 ? sum / weight : 0;
                output[i] = (short)Math.Clamp((int)Math.Round(v), short.MinValue, short.MaxValue);
            }
            return output;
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

        /// <summary>Every decodable wave of the bank, in bank order, at <see cref="CombinedSampleRate"/>, one after another.</summary>
        private static short[] CombinedPcm(BnkFile f)
        {
            var all = new List<short>();
            int written = 0;
            foreach (var wave in f.Waves.OrderBy(w => w.Index))
            {
                var (pcm, rate, _, _) = DecodeWave(f, wave);
                if (pcm == null || pcm.Length == 0) continue;
                all.AddRange(Resample(pcm, rate, CombinedSampleRate));
                written++;
            }
            if (written == 0) throw new InvalidDataException("the bank contains no decodable waves to combine");
            return all.ToArray();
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

        private static int? Int(JsonNode n) => n is JsonValue v && v.TryNum(out double d) && double.IsFinite(d) ? (int)d : (int?)null;
        private static bool? Bool(JsonNode n) => n is JsonValue v && v.TryGetValue(out bool b) ? b : (bool?)null;
        private static string Str(JsonNode n) => n is JsonValue v && v.TryGetValue(out string s) ? s : null;

        // ------------------------------------------------------------------ new banks from WAV / MP3

        /// <summary>A sound file to put in a new bank, with the name the game will play it by.</summary>
        public sealed class NewBankSound
        {
            public string Path;
            /// <summary>Sound name in the bank (up to 15 characters; see <see cref="SoundNameFor"/>).</summary>
            public string Name;
            /// <summary>Loop the sound. A WAV's own loop points (smpl chunk) are used if it has them, else the whole sound loops.</summary>
            public bool Loop;
        }

        /// <summary>How new banks are made.</summary>
        public sealed class NewBankOptions
        {
            /// <summary>Sample rate every sound is resampled to; 0 keeps each file's own rate (above 48000 Hz is brought down to 48000).</summary>
            public int SampleRate = 22050;
            public BnkCodec Codec = BnkCodec.PsAdpcm;
            /// <summary>Sound volume, 0 to 127.</summary>
            public int Volume = 120;
            /// <summary>Also unpack the new bank to the Unpacked folder (its .bnk.json), so it can be edited and repacked later.</summary>
            public bool MakeEditableCopy = true;
        }

        public static bool IsAudioFile(string f) =>
            f.EndsWith(".wav", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase) ||
            f.EndsWith(".flac", StringComparison.OrdinalIgnoreCase);

        /// <summary>A sound name from a file name: letters, digits and _ only, at most 15 characters.</summary>
        public static string SoundNameFor(string path)
        {
            string n = System.Text.RegularExpressions.Regex.Replace(System.IO.Path.GetFileNameWithoutExtension(path) ?? "", "[^A-Za-z0-9_]+", "_").Trim('_');
            if (n.Length == 0) n = "Sound";
            return n.Length > HmBnk.MaxNameLength ? n.Substring(0, HmBnk.MaxNameLength) : n;
        }

        /// <summary>A bank file name: A-Z, 0-9 and _ (upper case, as Home's are).</summary>
        public static string BankNameFor(string name)
        {
            string n = System.Text.RegularExpressions.Regex.Replace((name ?? "").Trim(), "[^A-Za-z0-9_]+", "_").Trim('_').ToUpperInvariant();
            return n.Length > 0 ? n : "NEW_BANK";
        }

        /// <summary>Makes names unique (a name used again gets _2, _3 ... kept within 15 characters).</summary>
        public static void MakeNamesUnique(IList<NewBankSound> sounds)
        {
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var s in sounds)
            {
                string baseName = string.IsNullOrWhiteSpace(s.Name) ? SoundNameFor(s.Path) : s.Name.Trim();
                if (baseName.Length > HmBnk.MaxNameLength) baseName = baseName.Substring(0, HmBnk.MaxNameLength);
                string n = baseName;
                for (int k = 2; !used.Add(n); k++)
                {
                    string suffix = "_" + k;
                    n = (baseName.Length + suffix.Length > HmBnk.MaxNameLength ? baseName.Substring(0, HmBnk.MaxNameLength - suffix.Length) : baseName) + suffix;
                }
                s.Name = n;
            }
        }

        /// <summary>
        /// Reads a WAV, FLAC or MP3 as 16-bit mono (channels mixed down) with its rate and loop points (WAV smpl chunk, FLAC
        /// LOOPSTART / LOOPLENGTH tags; -1 when none). The content decides, not the extension, so a misnamed file still reads.
        /// </summary>
        internal static short[] ReadAudioFile(string path, out int rate, out int loopStart, out int loopEnd)
        {
            byte[] bytes = File.ReadAllBytes(path);
            loopStart = loopEnd = -1;
            if (bytes.Length == 0) throw new InvalidDataException("the file is empty");
            if (Flac.Looks(bytes)) return Flac.Read(bytes, out rate, out loopStart, out loopEnd);
            if (bytes.Length >= 12 && bytes[0] == 'R' && bytes[1] == 'I' && bytes[2] == 'F' && bytes[3] == 'F')
                return HmBnk.ReadWav(bytes, out rate, out loopStart, out loopEnd);
            if (bytes.Length >= 4 && bytes[0] == 'R' && bytes[1] == 'F' && bytes[2] == '6' && bytes[3] == '4')
                throw new InvalidDataException("RF64 (over 4 GB) WAV isn't supported: save it as a normal WAV or FLAC");
            return DecodeMp3Bytes(bytes, out rate);
        }

        /// <summary>
        /// Makes one bank, outputDir\BANKNAME.BNK, from WAV / MP3 files: one sound per file, each named as given. Every sound is
        /// resampled to the chosen rate (or keeps its own) and encoded as PS-ADPCM or PCM16 (the two codecs Home's banks use;
        /// both old and new Home builds play them). Returns the lines to report.
        /// </summary>
        public static List<string> CreateBank(string bankName, IList<NewBankSound> sounds, string outputDir, OverwriteBehavior overwrite,
            NewBankOptions options, string editableRoot = null)
        {
            options ??= new NewBankOptions();
            var log = new List<string>();
            if (sounds == null || sounds.Count == 0) throw new ArgumentException("no sound files");
            MakeNamesUnique(sounds);
            var newSounds = new List<HmBnk.NewSound>();
            foreach (var s in sounds)
            {
                short[] pcm;
                int rate, ls, le;
                try { pcm = ReadAudioFile(s.Path, out rate, out ls, out le); }
                catch (Exception ex) when (!(ex is OutOfMemoryException)) { throw new InvalidDataException($"{System.IO.Path.GetFileName(s.Path)}: {ex.Message}"); }
                if (pcm.Length == 0) throw new InvalidDataException($"{System.IO.Path.GetFileName(s.Path)} has no samples");
                int target = options.SampleRate > 0 ? options.SampleRate : Math.Min(rate, 48000);
                string note = "";
                if (target != rate && rate > 0)
                {
                    double scale = (double)target / rate;
                    pcm = ResampleSinc(pcm, rate, target);
                    if (ls >= 0) { ls = (int)Math.Round(ls * scale); if (le >= 0) le = (int)Math.Round(le * scale); }
                    note = $", resampled {rate:N0} -> {target:N0} Hz";
                }
                bool hasLoopPoints = ls >= 0;
                newSounds.Add(new HmBnk.NewSound
                {
                    Name = s.Name, Pcm = pcm, SampleRate = target, Codec = options.Codec, Loop = s.Loop,
                    LoopStart = s.Loop && hasLoopPoints ? ls : 0, LoopEnd = s.Loop && hasLoopPoints ? le : -1,
                    Volume = (byte)Math.Clamp(options.Volume, 0, 127),
                });
                log.Add($"     {s.Name} <- {System.IO.Path.GetFileName(s.Path)} ({pcm.Length / (double)target:0.00} s, {target:N0} Hz{note}" +
                        (s.Loop ? (hasLoopPoints ? ", loops (the file's loop points)" : ", loops (whole sound)") : "") + ")");
                if (s.Loop && System.IO.Path.GetExtension(s.Path).Equals(".mp3", StringComparison.OrdinalIgnoreCase))
                    log.Add("     note: MP3 encoding adds silence at the start, so a looping MP3 may click at the loop; use WAV for looping sounds");
            }
            var notes = new List<string>();
            byte[] bank = HmBnk.Create(newSounds, notes);
            foreach (var n in notes) log.Add("     " + n);
            var back = HmBnk.Read(bank);   // read-back check
            if (back.Waves.Count != newSounds.Count || back.Warnings.Count > 0)
                throw new InvalidDataException("read-back check failed: " + string.Join("; ", back.Warnings));

            string name = BankNameFor(bankName);
            Directory.CreateDirectory(outputDir);
            string outName = ModelConverter.ReserveName(name, n => System.IO.Path.Combine(outputDir, n + ".BNK"), overwrite, out bool renamed);
            if (outName == null) { log.Insert(0, $"-- SKIPPED: {name}.BNK already exists - See settings to change"); return log; }
            string outPath = System.IO.Path.Combine(outputDir, outName + ".BNK");
            File.WriteAllBytes(outPath, bank);
            string codec = options.Codec == BnkCodec.Pcm16BE ? "PCM16" : "PS-ADPCM";
            log.Insert(0, $"-- Success: new bank -> {outPath}{(renamed ? " (Renamed)" : "")} ({sounds.Count} sound(s), {codec}, {bank.Length:N0} bytes)");
            if (options.MakeEditableCopy && !string.IsNullOrEmpty(editableRoot))
            {
                try
                {
                    var unpacked = Unpack(outPath, editableRoot, BnkOutputFormat.Wav, false);
                    log.Add("     editable copy: " + System.IO.Path.Combine(editableRoot, System.IO.Path.GetFileNameWithoutExtension(outPath).ToUpperInvariant(),
                        System.IO.Path.GetFileNameWithoutExtension(outPath).ToUpperInvariant() + ".bnk.json") + " (edit its WAVs and pack it to update the bank)");
                }
                catch (Exception ex) { log.Add("     editable copy not made: " + ex.Message); }
            }
            return log;
        }

        /// <summary>Repacks an unpacked bank (its .bnk.json) to outputDir\NAME.BNK; returns the lines to report.</summary>
        public static List<string> Pack(string manifestPath, string outputDir, OverwriteBehavior overwrite) =>
            Pack(manifestPath, outputDir, overwrite, -1);

        /// <summary>Older form: keepOriginalRates = sample rate 0 (keep), otherwise each file's own rate.</summary>
        public static List<string> Pack(string manifestPath, string outputDir, OverwriteBehavior overwrite, bool keepOriginalRates) =>
            Pack(manifestPath, outputDir, overwrite, keepOriginalRates ? 0 : -1);

        /// <summary>
        /// Repacks an unpacked bank. <paramref name="sampleRate"/> decides the rate of each replaced or edited sound:
        /// 0 = keep the rate of the sound it replaces (the replacement is resampled to it, so the bank keeps its rates and
        /// doesn't grow); a rate in Hz = resample it to that rate (the bank's rate for that sound changes to match, so it
        /// still plays at the right pitch); -1 = use the file's own rate. Sounds left unchanged are kept byte for byte.
        /// </summary>
        public static List<string> Pack(string manifestPath, string outputDir, OverwriteBehavior overwrite, int sampleRate)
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
                    pcm = ReadAudioFile(audioPath, out rate, out ls, out le);   // WAV, FLAC or MP3
                }
                catch (Exception ex) { log.Add($"     {file}: {ex.Message}: wave kept as it was"); continue; }
                if (pcm.Length == 0) { log.Add($"     {file} is empty: wave kept as it was"); continue; }
                int resampledFrom = 0;
                // an exported file that wasn't edited (same samples, same rate) is never resampled, so it stays unchanged
                bool untouched = rate == w.SampleRate && HmBnk.PcmHash(pcm).ToString("x8") == Str(wj["hash"]);
                int target = sampleRate < 0 ? rate : sampleRate == 0 ? w.SampleRate : sampleRate;
                if (!untouched && target > 0 && rate > 0 && target != rate)
                {
                    double scale = (double)target / rate;
                    pcm = ResampleSinc(pcm, rate, target);
                    if (ls >= 0) { ls = (int)Math.Round(ls * scale); if (le >= 0) le = (int)Math.Round(le * scale); }
                    resampledFrom = rate;
                    rate = target;
                }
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
                    resampledFrom != 0 ? $"resampled {resampledFrom} -> {rate} Hz" + (rate == w.SampleRate ? " (original rate kept)" : "") : null,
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
