#nullable disable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;

namespace Nautilus2027.Formats.Home
{
    public sealed class ProbeLight
    {
        public int Index, Offset;
        public string Name;
        public uint Type;
        /// <summary>The record's float blocks: shape settings, position, direction, extent, colour (x intensity); 4 floats each.</summary>
        public float[] Shape = new float[4], Position = new float[4], Direction = new float[4], Extent = new float[4], Colour = new float[4];
    }

    /// <summary>One baked probe sample positioned in the volume, with an approximate ambient colour.</summary>
    public sealed class ProbeGridSample
    {
        public int X, Y, Z, ClusterId;
        public byte Flags;
        public float Red, Green, Blue;
    }

    public sealed class ProbeFile
    {
        public byte[] Data;
        public int Version, MinorVersion;
        public bool IsLegacy;
        public bool SubVolumeLayoutValid = true, SubVolumeTreeValid = true;
        public int ClusterCount, PcaCount, ClusterBytes;
        public int[] GridSize = new int[3];
        public int SubVolumeCount, SubVolumeNodeCount, SampleCount;
        public float[] GridOrigin = new float[3], GridSpacing = new float[3];
        public int LightsAt, ClustersAt, SamplesAt;
        // BORP stores one U32 cluster ID array followed by N * numPca float weights.
        // PR v1 stores the same per-cell fields interleaved as 8-byte Sample records.
        public int LegacyWeightsAt, LegacyFlagsAt = -1;
        public List<ProbeLight> Lights = new List<ProbeLight>();
        public List<string> Warnings = new List<string>();
    }

    /// <summary>
    /// Home light probes: original BORP volumes, modern PR v1 dense volumes, and PR v2 sparse subvolume volumes.
    /// Modern PR files may also contain editable scene-light records; the baked grid stays unchanged when those are edited.
    /// </summary>
    public static class HmProbe
    {
        private const int HeaderSize = 0x40, Record = 0x70, NameLen = 0x1c;
        private const int SampleRecord = 8, SubVolumeRecord = 16, SubVolumeNodeRecord = 16;
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        public static readonly string[] TypeNames = { "sun", "point", "spot", "area" };

        public static string TypeName(uint t) => t < TypeNames.Length ? TypeNames[t] : "type " + t;

        private static uint U32(byte[] d, int o) => BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(o, 4));
        private static ushort U16(byte[] d, int o) => BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(o, 2));
        private static float F32(byte[] d, int o) => BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32BigEndian(d.AsSpan(o, 4)));
        private static void PutF32(byte[] d, int o, float v) => BinaryPrimitives.WriteInt32BigEndian(d.AsSpan(o, 4), BitConverter.SingleToInt32Bits(v));
        private static void PutU16(byte[] d, int o, ushort v) => BinaryPrimitives.WriteUInt16BigEndian(d.AsSpan(o, 2), v);
        private static void PutU32(byte[] d, int o, uint v) => BinaryPrimitives.WriteUInt32BigEndian(d.AsSpan(o, 4), v);

        private static bool IsBorp(byte[] d) => d != null && d.Length >= HeaderSize &&
            d[0] == (byte)'B' && d[1] == (byte)'O' && d[2] == (byte)'R' && d[3] == (byte)'P';

        public static bool Looks(byte[] d) => d != null && d.Length >= HeaderSize &&
            ((d[0] == (byte)'P' && d[1] == (byte)'R') || IsBorp(d));

        private static long GridCellCount(ProbeFile f) => (long)f.GridSize[0] * f.GridSize[1] * f.GridSize[2];
        private static long Align16(long n) => (n + 15) & ~15L;

        // The debug-symbolled runtime computes each cluster record as 108 * (numPca + 1) bytes.
        // Modern PR aligns the block to 16 bytes; the original BORP pointer arithmetic does not.
        private static long RawClusterBlockSize(ProbeFile f) => (long)f.ClusterCount * 108 * (f.PcaCount + 1L);

        private static int ClusterBlockSize(ProbeFile f)
        {
            // The original BORP constructor points straight past the unpadded cluster block.
            // Modern PR readers align the cluster table to 16 bytes.
            long n = RawClusterBlockSize(f);
            if (!f.IsLegacy) n = Align16(n);
            if (n > int.MaxValue) throw new InvalidDataException("PROBE cluster table is too large");
            return (int)n;
        }

        private static long ExpectedLength(ProbeFile f)
        {
            long samplesAt = (long)f.SamplesAt;
            if (f.IsLegacy)
            {
                // Legacy payload: U32 IDs[N], float PCA weights[N * numPca], and (in some files)
                // an N-byte SunOcc table immediately after the weights.
                long cells = GridCellCount(f);
                return checked(samplesAt + checked(cells * 4L * (1L + f.PcaCount)) + (f.LegacyFlagsAt >= 0 ? cells : 0));
            }
            long sampleCount = f.Version == 2 ? f.SampleCount : GridCellCount(f);
            return samplesAt + Align16(sampleCount * SampleRecord);
        }

        private static int CheckedCount(uint n, string field, int maximum)
        {
            if (n > maximum) throw new InvalidDataException($"PROBE {field} count {n:N0} is outside the supported range");
            return (int)n;
        }

        public static ProbeFile Read(byte[] d)
        {
            try { return ReadCore(d); }
            catch (OverflowException ex)
            {
                throw new InvalidDataException("PROBE header contains sizes or offsets that overflow the supported file bounds", ex);
            }
        }

        private static ProbeFile ReadCore(byte[] d)
        {
            if (!Looks(d)) throw new InvalidDataException("not a Home light probe (expected PR or BORP header)");
            bool legacy = IsBorp(d);
            var f = new ProbeFile
            {
                Data = d,
                IsLegacy = legacy,
                Version = legacy ? 0 : d[2],
                MinorVersion = legacy ? 0 : d[3]
            };

            if (!legacy)
            {
                bool supported = (f.Version == 1 && f.MinorVersion == 0) || (f.Version == 2 && f.MinorVersion == 1);
                if (!supported)
                    throw new NotSupportedException($"PROBE version {f.Version:x2}.{f.MinorVersion:x2} is not yet supported; supported versions are PR 1.0, PR 2.1 and legacy BORP");
            }

            int lightCount = 0;
            if (legacy)
            {
                // The original PS3 LightProbeVolume::Header has no dynamic-light count.
                f.ClusterCount = CheckedCount(U32(d, 4), "cluster", 1_000_000);
                f.PcaCount = CheckedCount(U32(d, 8), "PCA", 1_000_000);
                for (int i = 0; i < 3; i++) f.GridSize[i] = CheckedCount(U32(d, 0x10 + 4 * i), "grid dimension", 1_000_000);
                f.LightsAt = HeaderSize;
                f.ClustersAt = HeaderSize;
                f.Warnings.Add("legacy BORP stores the baked lighting volume but has no editable scene-light records");
            }
            else
            {
                lightCount = CheckedCount(U32(d, 4), "light", 4096);
                f.ClusterCount = CheckedCount(U32(d, 8), "cluster", 1_000_000);
                f.PcaCount = CheckedCount(U32(d, 12), "PCA", 1_000_000);
                if (f.Version == 2)
                {
                    for (int i = 0; i < 3; i++) f.GridSize[i] = U16(d, 0x10 + 2 * i);
                    f.SubVolumeCount = U16(d, 0x16);
                    f.SampleCount = CheckedCount(U32(d, 0x18), "sample", 100_000_000);
                    f.SubVolumeNodeCount = CheckedCount(U32(d, 0x1c), "subvolume-node", 1_000_000);
                    f.LightsAt = checked(HeaderSize + f.SubVolumeCount * SubVolumeRecord + f.SubVolumeNodeCount * SubVolumeNodeRecord);
                }
                else
                {
                    for (int i = 0; i < 3; i++) f.GridSize[i] = CheckedCount(U32(d, 0x10 + 4 * i), "grid dimension", 1_000_000);
                    f.LightsAt = HeaderSize;
                }
                f.ClustersAt = checked(f.LightsAt + lightCount * Record);
            }

            if (f.ClusterCount <= 0)
                throw new InvalidDataException("PROBE header declares zero clusters");
            if (f.GridSize.Any(x => x <= 0))
                throw new InvalidDataException("PROBE header contains an empty or zero grid dimension");
            long cells = GridCellCount(f);
            if (cells <= 0 || cells > 100_000_000)
                throw new InvalidDataException($"PROBE grid describes {cells:N0} cells, outside the supported range");

            for (int i = 0; i < 3; i++)
            {
                f.GridOrigin[i] = F32(d, 0x20 + 4 * i);
                f.GridSpacing[i] = F32(d, 0x30 + 4 * i);
                if (!float.IsFinite(f.GridOrigin[i])) f.Warnings.Add($"grid origin component {i} is not finite");
                if (!float.IsFinite(f.GridSpacing[i])) f.Warnings.Add($"grid spacing component {i} is not finite");
                else if (f.GridSpacing[i] == 0) f.Warnings.Add($"grid spacing component {i} is zero; preview positions on this axis will collapse");
            }

            f.ClusterBytes = ClusterBlockSize(f);
            f.SamplesAt = checked(f.ClustersAt + f.ClusterBytes);
            if (legacy)
            {
                long idBytes = checked(cells * 4L);
                if (f.SamplesAt + idBytes > int.MaxValue) throw new InvalidDataException("BORP sample table is too large");
                f.LegacyWeightsAt = checked(f.SamplesAt + (int)idBytes);
                long baseLength = checked((long)f.LegacyWeightsAt + checked(cells * 4L * f.PcaCount));
                // Older builds append SunOcc[N] after the split ID and weight arrays. Accept it
                // even when an unrelated trailer follows, then report that trailer separately.
                if (d.LongLength == checked(baseLength + cells))
                    f.LegacyFlagsAt = checked((int)baseLength);
                else if (d.LongLength == baseLength)
                    f.Warnings.Add("no separate legacy SunOcc byte table is present; modern sample flags will default to zero when upgrading");
                else if (d.LongLength > baseLength)
                    f.Warnings.Add($"{d.LongLength - baseLength:N0} trailing byte(s) follow the BORP ID/weight arrays; the optional SunOcc table cannot be distinguished safely from an unknown trailer, so format conversion is blocked");
            }

            long expected = ExpectedLength(f);
            if (expected > int.MaxValue || expected > d.LongLength)
                throw new InvalidDataException($"PROBE header describes {expected:N0} bytes but the file contains only {d.Length:N0}; the volume tables are truncated or inconsistent");
            if (expected < d.LongLength) f.Warnings.Add($"{d.LongLength - expected:N0} trailing byte(s) follow the described probe data; they will be preserved in JSON but not rewritten by format conversion");

            for (int i = 0; i < lightCount; i++)
            {
                int o = checked(f.LightsAt + i * Record);
                int e = o;
                while (e < o + NameLen && d[e] != 0) e++;
                var l = new ProbeLight { Index = i, Offset = o, Name = Encoding.Latin1.GetString(d, o, e - o), Type = U32(d, o + 0x1c) };
                for (int k = 0; k < 4; k++)
                {
                    l.Shape[k] = F32(d, o + 0x20 + 4 * k);
                    l.Position[k] = F32(d, o + 0x30 + 4 * k);
                    l.Direction[k] = F32(d, o + 0x40 + 4 * k);
                    l.Extent[k] = F32(d, o + 0x50 + 4 * k);
                    l.Colour[k] = F32(d, o + 0x60 + 4 * k);
                }
                if (l.Shape.Concat(l.Position).Concat(l.Direction).Concat(l.Extent).Concat(l.Colour).Any(v => !float.IsFinite(v)))
                    f.Warnings.Add($"live light {i} contains one or more non-finite float fields; raw values are retained");
                f.Lights.Add(l);
            }

            if (!legacy && f.Version == 2)
                ValidateSubVolumes(f);
            return f;
        }

        private sealed class ProbeSubVolume
        {
            public int Index, X, Y, Z, SizeX, SizeY, SizeZ;
            public long SampleStart, SampleEnd;
            public long CellCount => (long)SizeX * SizeY * SizeZ;
        }

        private static bool BoxesOverlap(ProbeSubVolume a, ProbeSubVolume b) =>
            a.X < b.X + b.SizeX && b.X < a.X + a.SizeX &&
            a.Y < b.Y + b.SizeY && b.Y < a.Y + a.SizeY &&
            a.Z < b.Z + b.SizeZ && b.Z < a.Z + a.SizeZ;

        private static bool BoxContains(int[] parent, int[] child) =>
            child[0] >= parent[0] && child[1] >= parent[1] && child[2] >= parent[2] &&
            child[0] + child[3] <= parent[0] + parent[3] &&
            child[1] + child[4] <= parent[1] + parent[4] &&
            child[2] + child[5] <= parent[2] + parent[5];

        private static List<ProbeSubVolume> ReadSubVolumes(ProbeFile f)
        {
            var result = new List<ProbeSubVolume>(f.SubVolumeCount);
            for (int i = 0; i < f.SubVolumeCount; i++)
            {
                int o = HeaderSize + i * SubVolumeRecord;
                int x = U16(f.Data, o), y = U16(f.Data, o + 2), z = U16(f.Data, o + 4);
                int sx = U16(f.Data, o + 6), sy = U16(f.Data, o + 8), sz = U16(f.Data, o + 10);
                long sampleStart = U32(f.Data, o + 12);
                long count = (long)sx * sy * sz;
                result.Add(new ProbeSubVolume
                {
                    Index = i, X = x, Y = y, Z = z, SizeX = sx, SizeY = sy, SizeZ = sz,
                    SampleStart = sampleStart, SampleEnd = sampleStart + count
                });
            }
            return result;
        }

        private static void ValidateSubVolumes(ProbeFile f)
        {
            var volumes = ReadSubVolumes(f);
            bool layoutValid = true;
            long coveredCells = 0;
            var ranges = new List<(long Start, long End)>();
            foreach (var v in volumes)
            {
                if (v.SizeX <= 0 || v.SizeY <= 0 || v.SizeZ <= 0 ||
                    v.X + v.SizeX > f.GridSize[0] || v.Y + v.SizeY > f.GridSize[1] || v.Z + v.SizeZ > f.GridSize[2])
                {
                    layoutValid = false;
                    f.Warnings.Add($"subvolume {v.Index} has empty or out-of-bounds grid extents");
                }
                if (v.SampleStart < 0 || v.SampleEnd > f.SampleCount || v.SampleEnd < v.SampleStart)
                {
                    layoutValid = false;
                    f.Warnings.Add($"subvolume {v.Index} references samples outside the declared sample table");
                }
                coveredCells = checked(coveredCells + v.CellCount);
                ranges.Add((v.SampleStart, v.SampleEnd));
            }

            // Overlap detection on a swept axis. The active set is pruned by its end coordinate;
            // only boxes whose intervals overlap on that axis need Y/Z comparisons.
            int axis = Enumerable.Range(0, 3).OrderBy(a => volumes.Count == 0 ? 0 : volumes.Average(v => a == 0 ? v.SizeX : a == 1 ? v.SizeY : v.SizeZ)).First();
            Func<ProbeSubVolume, int> start = v => axis == 0 ? v.X : axis == 1 ? v.Y : v.Z;
            Func<ProbeSubVolume, int> size = v => axis == 0 ? v.SizeX : axis == 1 ? v.SizeY : v.SizeZ;
            var sorted = volumes.OrderBy(start).ToList();
            var active = new List<ProbeSubVolume>();
            bool overlap = false;
            foreach (var current in sorted)
            {
                active.RemoveAll(v => start(v) + size(v) <= start(current));
                foreach (var other in active)
                    if (BoxesOverlap(current, other)) { overlap = true; break; }
                if (overlap) break;
                active.Add(current);
            }
            if (overlap)
            {
                layoutValid = false;
                f.Warnings.Add("subvolume boxes overlap; sparse-grid reconstruction would not be safe");
            }

            ranges.Sort((a, b) => a.Start.CompareTo(b.Start));
            long next = 0;
            foreach (var range in ranges)
            {
                if (range.Start != next)
                {
                    layoutValid = false;
                    f.Warnings.Add("subvolume sample ranges overlap or leave gaps in the stored sample table");
                    break;
                }
                next = range.End;
            }
            if (next != f.SampleCount || coveredCells != f.SampleCount)
            {
                layoutValid = false;
                f.Warnings.Add($"subvolume extents account for {coveredCells:N0} cell(s), but the header stores {f.SampleCount:N0} sample(s)");
            }
            f.SubVolumeLayoutValid = layoutValid;

            ValidateSubVolumeTree(f, volumes);
        }

        private static void ValidateSubVolumeTree(ProbeFile f, List<ProbeSubVolume> volumes)
        {
            if (f.SubVolumeNodeCount == 0)
            {
                f.SubVolumeTreeValid = false;
                f.Warnings.Add("PR 2.1 has no subvolume acceleration tree; the runtime's linear subvolume fallback is required");
                return;
            }

            var nodes = new int[f.SubVolumeNodeCount][];
            bool valid = true;
            for (int i = 0; i < f.SubVolumeNodeCount; i++)
            {
                int o = HeaderSize + f.SubVolumeCount * SubVolumeRecord + i * SubVolumeNodeRecord;
                int[] n = new int[8];
                for (int k = 0; k < 8; k++) n[k] = U16(f.Data, o + k * 2);
                nodes[i] = n;
                if (n[3] <= 0 || n[4] <= 0 || n[5] <= 0 || n[0] + n[3] > f.GridSize[0] || n[1] + n[4] > f.GridSize[1] || n[2] + n[5] > f.GridSize[2])
                {
                    valid = false;
                    f.Warnings.Add($"subvolume tree node {i} has empty or out-of-bounds extents");
                }
            }

            var state = new byte[f.SubVolumeNodeCount]; // 0 unseen, 1 active, 2 complete
            var leafSeen = new bool[f.SubVolumeCount];
            var stack = new Stack<(int Index, bool Exit, int[] Parent)>();
            stack.Push((0, false, null));
            int reached = 0;
            while (stack.Count > 0)
            {
                var item = stack.Pop();
                int index = item.Index;
                if (index < 0 || index >= nodes.Length) { valid = false; f.Warnings.Add($"subvolume tree references missing node {index}"); continue; }
                if (item.Exit) { state[index] = 2; continue; }
                if (state[index] == 1) { valid = false; f.Warnings.Add($"subvolume tree contains a cycle at node {index}"); continue; }
                if (state[index] == 2) continue;
                state[index] = 1; reached++;
                int[] parent = nodes[index];
                if (item.Parent != null && !BoxContains(item.Parent, parent))
                {
                    valid = false;
                    f.Warnings.Add($"subvolume tree node {index} extends outside its parent node");
                }
                stack.Push((index, true, null));
                for (int side = 1; side >= 0; side--)
                {
                    int child = parent[6 + side];
                    if ((child & 0x8000) != 0)
                    {
                        int volumeIndex = child & 0x7fff;
                        if (volumeIndex >= volumes.Count)
                        {
                            valid = false;
                            f.Warnings.Add($"subvolume tree node {index} references missing subvolume {volumeIndex}");
                            continue;
                        }
                        var v = volumes[volumeIndex];
                        int[] vb = { v.X, v.Y, v.Z, v.SizeX, v.SizeY, v.SizeZ };
                        if (!BoxContains(parent, vb))
                        {
                            valid = false;
                            f.Warnings.Add($"subvolume {volumeIndex} extends outside its tree leaf parent");
                        }
                        leafSeen[volumeIndex] = true;
                    }
                    else
                    {
                        if (child >= nodes.Length)
                        {
                            valid = false;
                            f.Warnings.Add($"subvolume tree node {index} references missing child node {child}");
                            continue;
                        }
                        stack.Push((child, false, parent));
                    }
                }
            }
            if (reached != f.SubVolumeNodeCount)
            {
                valid = false;
                f.Warnings.Add($"subvolume acceleration tree reaches {reached:N0} of {f.SubVolumeNodeCount:N0} nodes");
            }
            int unreferenced = leafSeen.Count(x => !x);
            if (unreferenced > 0)
            {
                valid = false;
                f.Warnings.Add($"subvolume acceleration tree does not reference {unreferenced:N0} subvolume(s)");
            }
            f.SubVolumeTreeValid = valid;
        }

        /// <summary>
        /// Convert BORP's split ID/weight/(optional SunOcc) arrays to interleaved PR v1 Sample records.
        /// If the legacy file omits its SunOcc table, modern flags are initialized to zero.
        /// </summary>
        public static ProbeFile UpgradeLegacyToV1(ProbeFile source)
        {
            if (source == null || !source.IsLegacy) throw new InvalidDataException("only a legacy BORP probe can be upgraded to PR version 1");
            if (source.PcaCount != 1)
                throw new NotSupportedException($"BORP has {source.PcaCount} PCA weights per cell; the modern PR v1 Sample record stores one weight, so this file cannot be upgraded losslessly");
            if (source.Data.Length != ExpectedLength(source))
                throw new InvalidDataException("BORP contains trailing or unrecognised data; refusing to rewrite it as PR v1");

            long cellsLong = GridCellCount(source);
            if (cellsLong > int.MaxValue / SampleRecord) throw new InvalidDataException("BORP grid is too large to upgrade");
            int cells = (int)cellsLong;
            int targetSamplesAt = checked(HeaderSize + (int)Align16(RawClusterBlockSize(source)));
            int sampleBytes = checked((int)Align16(cellsLong * SampleRecord));
            int outputLength = checked(targetSamplesAt + sampleBytes);
            var d = new byte[outputLength];

            // The first 64 bytes mostly have the same layout; only the four leading words change meaning.
            Buffer.BlockCopy(source.Data, 0, d, 0, HeaderSize);
            d[0] = (byte)'P'; d[1] = (byte)'R'; d[2] = 1; d[3] = 0;
            PutU32(d, 4, 0); // PR v1 has no editable light records in a BORP source.
            PutU32(d, 8, (uint)source.ClusterCount);
            PutU32(d, 12, (uint)source.PcaCount);
            Buffer.BlockCopy(source.Data, source.ClustersAt, d, source.ClustersAt, checked((int)RawClusterBlockSize(source)));

            for (int i = 0; i < cells; i++)
            {
                uint id = U32(source.Data, source.SamplesAt + i * 4);
                if (id >= source.ClusterCount || id > ushort.MaxValue)
                    throw new InvalidDataException($"BORP cell {i:N0} references cluster {id}, outside the declared {source.ClusterCount:N0} clusters");
                int dst = targetSamplesAt + i * SampleRecord;
                BinaryPrimitives.WriteUInt16BigEndian(d.AsSpan(dst, 2), (ushort)id);
                if (source.LegacyFlagsAt >= 0) d[dst + 2] = source.Data[source.LegacyFlagsAt + i];
                // d[dst+3] is reserved and remains zero.
                Buffer.BlockCopy(source.Data, source.LegacyWeightsAt + i * 4, d, dst + 4, 4);
            }
            return Read(d);
        }

        /// <summary>
        /// Convert dense PR v1 Sample records back to BORP's split ID/weight arrays and optional SunOcc table.
        /// Rejects live lights and non-zero reserved bytes because BORP has no equivalent fields.
        /// </summary>
        public static ProbeFile DowngradeV1ToLegacy(ProbeFile source)
        {
            if (source == null || source.IsLegacy || source.Version != 1)
                throw new InvalidDataException("only a modern PR version 1 probe can be exported as legacy BORP; PR version 2 uses a different sparse subvolume layout");
            if (source.PcaCount != 1)
                throw new NotSupportedException($"PR v1 declares {source.PcaCount} PCA set(s); the supplied BORP structure only supports the verified one-weight-per-cell mapping");
            if (source.Lights.Count != 0)
                throw new NotSupportedException($"PR v1 contains {source.Lights.Count} editable scene-light record(s), which BORP cannot store; remove or export those lights separately before downgrading");
            if (source.Data.Length != ExpectedLength(source))
                throw new InvalidDataException("PR v1 contains trailing or unrecognised data; refusing to discard it during BORP export");

            int rawClusterBytes = checked((int)RawClusterBlockSize(source));
            for (int i = source.ClustersAt + rawClusterBytes; i < source.SamplesAt; i++)
                if (source.Data[i] != 0)
                    throw new NotSupportedException("PR v1 has non-zero cluster-table alignment bytes that BORP cannot represent");

            long cellsLong = GridCellCount(source);
            if (cellsLong > int.MaxValue / 8) throw new InvalidDataException("PR v1 grid is too large to export");
            int cells = (int)cellsLong;
            int targetSamplesAt = checked(HeaderSize + rawClusterBytes);
            int legacySampleBytes = checked(cells * 8);
            int modernSampleEnd = checked(source.SamplesAt + legacySampleBytes);
            for (int i = modernSampleEnd; i < source.Data.Length; i++)
                if (source.Data[i] != 0)
                    throw new NotSupportedException("PR v1 has non-zero sample alignment bytes that BORP cannot represent");
            bool hasSunOcc = false;
            for (int i = 0; i < cells; i++)
            {
                int src = source.SamplesAt + i * SampleRecord;
                if (source.Data[src + 3] != 0)
                    throw new NotSupportedException($"PR v1 cell {i:N0} has a non-zero reserved byte ({source.Data[src + 3]:x2}); BORP has no field to preserve it");
                if (source.Data[src + 2] != 0) hasSunOcc = true;
            }
            int legacyFlagsBytes = hasSunOcc ? cells : 0;
            int outputLength = checked(targetSamplesAt + legacySampleBytes + legacyFlagsBytes);
            var d = new byte[outputLength];
            Buffer.BlockCopy(source.Data, 0, d, 0, HeaderSize);
            d[0] = (byte)'B'; d[1] = (byte)'O'; d[2] = (byte)'R'; d[3] = (byte)'P';
            PutU32(d, 4, (uint)source.ClusterCount);
            PutU32(d, 8, (uint)source.PcaCount);
            PutU32(d, 12, 0);
            Buffer.BlockCopy(source.Data, source.ClustersAt, d, source.ClustersAt, checked((int)RawClusterBlockSize(source)));

            int weightsAt = targetSamplesAt + cells * 4;
            for (int i = 0; i < cells; i++)
            {
                int src = source.SamplesAt + i * SampleRecord;
                byte flags = source.Data[src + 2];
                ushort id = U16(source.Data, src);
                if (id >= source.ClusterCount)
                    throw new InvalidDataException($"PR v1 cell {i:N0} references cluster {id}, outside the declared {source.ClusterCount:N0} clusters");
                PutU32(d, targetSamplesAt + i * 4, id);
                Buffer.BlockCopy(source.Data, src + 4, d, weightsAt + i * 4, 4);
                if (hasSunOcc) d[weightsAt + cells * 4 + i] = flags;
            }
            return Read(d);
        }

        private static void ValidateDenseSampleClusterReferences(ProbeFile source)
        {
            long cells = GridCellCount(source);
            for (long i = 0; i < cells; i++)
            {
                int sampleAt = checked(source.SamplesAt + (int)i * SampleRecord);
                uint cluster = U16(source.Data, sampleAt);
                if (cluster >= source.ClusterCount)
                    throw new InvalidDataException($"PR v1 sample {i:N0} references cluster {cluster}, outside the declared {source.ClusterCount:N0} clusters");
            }
        }

        /// <summary>
        /// Convert a dense PR v1 volume to PR v2.1. A single full-grid subvolume is sufficient:
        /// the runtime's tree lookup uses one root node whose two leaf references both identify
        /// the full-grid subvolume. This also remains valid when hierarchical lookup is enabled.
        /// </summary>
        public static ProbeFile UpgradeV1ToV2(ProbeFile source)
        {
            if (source == null || source.IsLegacy || source.Version != 1)
                throw new InvalidDataException("only a modern dense PR version 1 probe can be upgraded to PR version 2.1");
            if (source.Data.Length != ExpectedLength(source))
                throw new InvalidDataException("PR v1 contains trailing or unrecognised data; refusing to rewrite it as PR v2.1");
            ValidateDenseSampleClusterReferences(source);

            long cellsLong = GridCellCount(source);
            if (cellsLong <= 0 || cellsLong > uint.MaxValue || cellsLong > int.MaxValue / SampleRecord)
                throw new InvalidDataException("PR v1 grid is too large for a PR v2.1 subvolume");
            for (int i = 0; i < 3; i++)
                if (source.GridSize[i] <= 0 || source.GridSize[i] > ushort.MaxValue)
                    throw new NotSupportedException($"PR v2.1 stores grid dimensions as 16-bit values; dimension {i} ({source.GridSize[i]}) is out of range");

            int cells = (int)cellsLong;
            int lightBytes = checked(source.Lights.Count * Record);
            int targetLightsAt = HeaderSize + SubVolumeRecord + SubVolumeNodeRecord;
            int targetClustersAt = checked(targetLightsAt + lightBytes);
            int targetSamplesAt = checked(targetClustersAt + source.ClusterBytes);
            int sampleBytes = checked((int)Align16(cellsLong * SampleRecord));
            var d = new byte[checked(targetSamplesAt + sampleBytes)];

            Buffer.BlockCopy(source.Data, 0, d, 0, HeaderSize);
            d[0] = (byte)'P'; d[1] = (byte)'R'; d[2] = 2; d[3] = 1;
            PutU32(d, 4, (uint)source.Lights.Count);
            PutU32(d, 8, (uint)source.ClusterCount);
            PutU32(d, 12, (uint)source.PcaCount);
            for (int i = 0; i < 3; i++) PutU16(d, 0x10 + i * 2, (ushort)source.GridSize[i]);
            PutU16(d, 0x16, 1); // one full-grid subvolume
            PutU32(d, 0x18, (uint)cells);
            PutU32(d, 0x1c, 1); // one root acceleration-tree node

            // SubVolume: origin (0,0,0), extents equal the complete grid, first sample index 0.
            int sv = HeaderSize;
            PutU16(d, sv + 0, 0); PutU16(d, sv + 2, 0); PutU16(d, sv + 4, 0);
            PutU16(d, sv + 6, (ushort)source.GridSize[0]);
            PutU16(d, sv + 8, (ushort)source.GridSize[1]);
            PutU16(d, sv + 10, (ushort)source.GridSize[2]);
            PutU32(d, sv + 12, 0);

            // The runtime's default lightProbeSearchHier CVar is enabled. A single root node
            // whose two leaf references both identify subvolume 0 is a valid one-volume tree.
            int node = HeaderSize + SubVolumeRecord;
            PutU16(d, node + 0, 0); PutU16(d, node + 2, 0); PutU16(d, node + 4, 0);
            PutU16(d, node + 6, (ushort)source.GridSize[0]);
            PutU16(d, node + 8, (ushort)source.GridSize[1]);
            PutU16(d, node + 10, (ushort)source.GridSize[2]);
            PutU16(d, node + 12, 0x8000); // leaf reference: subvolume index 0
            PutU16(d, node + 14, 0x8000);

            if (lightBytes != 0)
                Buffer.BlockCopy(source.Data, source.LightsAt, d, targetLightsAt, lightBytes);
            Buffer.BlockCopy(source.Data, source.ClustersAt, d, targetClustersAt, source.ClusterBytes);
            Buffer.BlockCopy(source.Data, source.SamplesAt, d, targetSamplesAt, sampleBytes);
            return Read(d);
        }

        /// <summary>Upgrade either BORP or PR v1 to the current PR v2.1 sparse-container format.</summary>
        public static ProbeFile UpgradeToV2(ProbeFile source)
        {
            if (source == null) throw new InvalidDataException("no probe was supplied");
            if (source.IsLegacy) return UpgradeV1ToV2(UpgradeLegacyToV1(source));
            if (source.Version == 1 && source.MinorVersion == 0) return UpgradeV1ToV2(source);
            if (source.Version == 2 && source.MinorVersion == 1)
                return source; // JSON / model sidecars may be edited and then written back in the same format.
            throw new NotSupportedException($"PR version {source.Version:x2}.{source.MinorVersion:x2} cannot be upgraded by this converter");
        }

        /// <summary>
        /// Convert PR v2.1 to dense PR v1 when its subvolumes cover every grid cell exactly once.
        /// Live lights, sample flags, reserved bytes, coefficient blocks and the sample alignment
        /// bytes are retained. The acceleration tree is omitted because PR v1 has no tree table.
        /// </summary>
        public static ProbeFile DowngradeV2ToV1(ProbeFile source)
        {
            if (source == null || source.IsLegacy || source.Version != 2 || source.MinorVersion != 1)
                throw new InvalidDataException("only a modern PR version 2.1 probe can be exported as dense PR version 1.0");
            if (source.Data.LongLength != ExpectedLength(source))
                throw new InvalidDataException("PR 2.1 contains trailing or unrecognised data; refusing to discard it during PR 1.0 export");
            if (!source.SubVolumeLayoutValid)
                throw new NotSupportedException("PR 2.1 has invalid subvolume bounds, overlaps or sample ranges; its dense grid cannot be reconstructed safely");

            long cellsLong = GridCellCount(source);
            if (cellsLong <= 0 || cellsLong > int.MaxValue / SampleRecord || source.SampleCount != cellsLong)
                throw new NotSupportedException($"PR 2.1 stores {source.SampleCount:N0} samples for a {cellsLong:N0}-cell grid; PR 1.0 requires one sample per grid cell");
            var volumes = ReadSubVolumes(source);
            if (volumes.Count == 0)
                throw new NotSupportedException("PR 2.1 has no subvolumes; PR 1.0 requires a complete dense grid");

            int cells = (int)cellsLong;
            int lightBytes = checked(source.Lights.Count * Record);
            int targetLightsAt = HeaderSize;
            int targetClustersAt = checked(targetLightsAt + lightBytes);
            int targetSamplesAt = checked(targetClustersAt + source.ClusterBytes);
            int sampleBytes = checked((int)Align16(cellsLong * SampleRecord));
            var d = new byte[checked(targetSamplesAt + sampleBytes)];

            Buffer.BlockCopy(source.Data, 0, d, 0, HeaderSize);
            d[0] = (byte)'P'; d[1] = (byte)'R'; d[2] = 1; d[3] = 0;
            PutU32(d, 4, (uint)source.Lights.Count);
            PutU32(d, 8, (uint)source.ClusterCount);
            PutU32(d, 12, (uint)source.PcaCount);
            for (int i = 0; i < 3; i++) PutU32(d, 0x10 + i * 4, (uint)source.GridSize[i]);
            PutU32(d, 0x1c, 0); // PR 1.0 reserves this word; PR 2.1 used it for the tree-node count.

            if (lightBytes > 0) Buffer.BlockCopy(source.Data, source.LightsAt, d, targetLightsAt, lightBytes);
            Buffer.BlockCopy(source.Data, source.ClustersAt, d, targetClustersAt, source.ClusterBytes);

            int gridX = source.GridSize[0], gridY = source.GridSize[1];
            long gridXY = (long)gridX * gridY;
            for (int i = 0; i < volumes.Count; i++)
            {
                var v = volumes[i];
                for (int rz = 0; rz < v.SizeZ; rz++)
                    for (int ry = 0; ry < v.SizeY; ry++)
                        for (int rx = 0; rx < v.SizeX; rx++)
                        {
                            long local = v.SampleStart + rx + (long)ry * v.SizeX + (long)rz * v.SizeX * v.SizeY;
                            long global = v.X + rx + (long)(v.Y + ry) * gridX + (long)(v.Z + rz) * gridXY;
                            int src = checked(source.SamplesAt + (int)(local * SampleRecord));
                            int dst = checked(targetSamplesAt + (int)(global * SampleRecord));
                            ushort cluster = U16(source.Data, src);
                            if (cluster >= source.ClusterCount)
                                throw new InvalidDataException($"PR 2.1 sample {local:N0} references cluster {cluster}, outside the declared {source.ClusterCount:N0} clusters");
                            Buffer.BlockCopy(source.Data, src, d, dst, SampleRecord);
                        }
            }

            int sampleDataEnd = checked(source.SamplesAt + source.SampleCount * SampleRecord);
            int samplePadding = checked((int)(source.Data.Length - sampleDataEnd));
            if (samplePadding > 0)
                Buffer.BlockCopy(source.Data, sampleDataEnd, d, targetSamplesAt + cells * SampleRecord, samplePadding);
            return Read(d);
        }

        private static List<ProbeSubVolume> RequireDenseSubVolumes(ProbeFile source)
        {
            if (!source.SubVolumeLayoutValid)
                throw new NotSupportedException("PR 2.1 has invalid subvolume bounds, overlaps or sample ranges; its dense grid cannot be reconstructed safely");
            long cells = GridCellCount(source);
            if (cells <= 0 || cells > int.MaxValue / 8 || source.SampleCount != cells)
                throw new NotSupportedException($"PR 2.1 stores {source.SampleCount:N0} samples for a {cells:N0}-cell grid; a legacy BORP file requires one sample per grid cell");
            var volumes = ReadSubVolumes(source);
            if (volumes.Count == 0)
                throw new NotSupportedException("PR 2.1 has no subvolumes; a legacy BORP file requires a complete dense grid");
            long covered = volumes.Sum(v => v.CellCount);
            if (covered != cells)
                throw new NotSupportedException($"PR 2.1 subvolumes cover {covered:N0} cell(s), not the full {cells:N0}-cell grid; BORP cannot represent missing probes");
            return volumes;
        }

        /// <summary>Convert a dense PR v2.1 volume to legacy BORP after a lossless PR 1.0 layout conversion.</summary>
        public static ProbeFile DowngradeV2ToLegacy(ProbeFile source)
        {
            if (source == null || source.IsLegacy || source.Version != 2 || source.MinorVersion != 1)
                throw new InvalidDataException("only a modern PR version 2.1 probe can use the PR v2 downgrade path");
            // Validate density before allocating the intermediate dense file; this also rejects the
            // real sparse PSHomeTube sample before any potentially large allocation.
            RequireDenseSubVolumes(source);
            return DowngradeV1ToLegacy(DowngradeV2ToV1(source));
        }

        /// <summary>Remove only the editable live-light table, retaining every byte after the cluster table.</summary>
        private static ProbeFile WithoutLiveLights(ProbeFile source)
        {
            if (source == null) throw new InvalidDataException("no probe was supplied");
            if (source.IsLegacy || source.Lights.Count == 0) return source;

            int lightBytes = checked(source.Lights.Count * Record);
            int expectedClustersAt = checked(source.LightsAt + lightBytes);
            if (source.LightsAt < HeaderSize || source.ClustersAt != expectedClustersAt ||
                source.ClustersAt > source.Data.Length)
                throw new InvalidDataException("the live-light table does not have a safe contiguous layout; refusing to remove it");

            int suffixBytes = checked(source.Data.Length - source.ClustersAt);
            var data = new byte[checked(source.Data.Length - lightBytes)];
            Buffer.BlockCopy(source.Data, 0, data, 0, source.LightsAt);
            Buffer.BlockCopy(source.Data, source.ClustersAt, data, source.LightsAt, suffixBytes);
            PutU32(data, 4, 0);
            return Read(data);
        }

        /// <summary>Export a modern dense PR v1 or fully dense PR v2.1 volume to legacy BORP.
        /// Editable live-light records are refused by default. They may be explicitly discarded only
        /// after the UI has warned the user that BORP cannot store them.</summary>
        public static ProbeFile DowngradeToLegacy(ProbeFile source, bool discardLiveLights = false)
        {
            if (source == null) throw new InvalidDataException("no probe was supplied");
            if (source.IsLegacy) return source; // Allow an edited sidecar to be written back in its original format.

            int discardedLights = 0;
            if (source.Lights.Count > 0)
            {
                if (!discardLiveLights)
                    throw new NotSupportedException($"PR v{source.Version} contains {source.Lights.Count} editable scene-light record(s), which BORP cannot store; remove or export those lights separately before downgrading");
                discardedLights = source.Lights.Count;
                source = WithoutLiveLights(source);
            }

            ProbeFile result;
            if (source.Version == 1) result = DowngradeV1ToLegacy(source);
            else if (source.Version == 2 && source.MinorVersion == 1) result = DowngradeV2ToLegacy(source);
            else throw new NotSupportedException($"PR version {source.Version} is not supported for BORP export");

            if (discardedLights > 0)
                result.Warnings.Add($"LOSSY DOWNGRADE: explicitly discarded {discardedLights:N0} editable live-light record(s); BORP cannot store these records. The baked probe samples, cluster coefficients and supported sample flags were retained. Keep the original PR file if you may need the editable lights later.");
            return result;
        }

        private static void AppendClusterSummary(StringBuilder sb, ProbeFile f)
        {
            // Every 108-byte cluster basis stores three nine-float colour bands. The first
            // float of each band is the DC term used by the preview. Audit those terms rather
            // than scanning every higher-order coefficient in a potentially huge file.
            long basisCount = (long)f.PcaCount + 1;
            long dcValues = (long)f.ClusterCount * basisCount * 3;
            if (dcValues <= 0) return;
            const int maxAudit = 5_000_000;
            long step = Math.Max(1, (long)Math.Ceiling(dcValues / (double)maxAudit));
            long scanned = 0, nonFinite = 0;
            float min = float.PositiveInfinity, max = float.NegativeInfinity;
            long clusterStride = 108L * basisCount;
            for (long value = 0; value < dcValues; value += step)
            {
                long cluster = value / (basisCount * 3);
                long component = value % (basisCount * 3);
                long basis = component / 3;
                long channel = component % 3;
                int offset = checked(f.ClustersAt + (int)(cluster * clusterStride + basis * 108 + channel * 36));
                float coefficient = F32(f.Data, offset);
                scanned++;
                if (!float.IsFinite(coefficient)) nonFinite++;
                else { min = Math.Min(min, coefficient); max = Math.Max(max, coefficient); }
            }
            sb.AppendLine(float.IsFinite(min)
                ? $"     Cluster DC coefficients: {min:0.######} to {max:0.######}; {nonFinite:N0} non-finite of {scanned:N0} audited"
                : $"     Cluster DC coefficients: no finite values; {nonFinite:N0} non-finite of {scanned:N0} audited");
            if (step > 1) sb.AppendLine($"     Cluster audit scanned every {step:N0}th DC coefficient to bound inspection time");
        }

        private static void AppendSampleSummary(StringBuilder sb, ProbeFile f)
        {
            long stored = f.Version == 2 && !f.IsLegacy ? f.SampleCount : GridCellCount(f);
            if (stored <= 0) return;
            const int maxAudit = 5_000_000;
            long step = Math.Max(1, (long)Math.Ceiling(stored / (double)maxAudit));
            var clusters = new HashSet<uint>();
            long invalidIds = 0, nonFiniteWeights = 0, reservedBytes = 0, nonZeroFlags = 0, scanned = 0;
            float minWeight = float.PositiveInfinity, maxWeight = float.NegativeInfinity;
            for (long sample = 0; sample < stored; sample += step)
            {
                int o;
                uint id;
                float weight = 0;
                if (f.IsLegacy)
                {
                    o = checked(f.SamplesAt + (int)sample * 4);
                    id = U32(f.Data, o);
                    if (f.PcaCount > 0) weight = F32(f.Data, checked(f.LegacyWeightsAt + (int)sample * 4));
                    if (f.LegacyFlagsAt >= 0 && f.Data[checked(f.LegacyFlagsAt + (int)sample)] != 0) nonZeroFlags++;
                }
                else
                {
                    o = checked(f.SamplesAt + (int)sample * SampleRecord);
                    id = U16(f.Data, o);
                    if (f.Data[o + 2] != 0) nonZeroFlags++;
                    if (f.Data[o + 3] != 0) reservedBytes++;
                    weight = F32(f.Data, o + 4);
                }
                scanned++;
                if (id >= f.ClusterCount) invalidIds++;
                else clusters.Add(id);
                if (f.PcaCount > 0)
                {
                    if (!float.IsFinite(weight)) nonFiniteWeights++;
                    else { minWeight = Math.Min(minWeight, weight); maxWeight = Math.Max(maxWeight, weight); }
                }
            }
            sb.AppendLine($"     Baked samples: {stored:N0} stored; {clusters.Count:N0} cluster(s) referenced; {invalidIds:N0} invalid cluster reference(s)");
            if (f.PcaCount > 0)
                sb.AppendLine(float.IsFinite(minWeight)
                    ? $"     PCA sample weight range: {minWeight:0.######} to {maxWeight:0.######}; {nonFiniteWeights:N0} non-finite value(s)"
                    : $"     PCA sample weights: no finite values; {nonFiniteWeights:N0} non-finite value(s)");
            sb.AppendLine($"     Sample flags: {nonZeroFlags:N0} non-zero; {reservedBytes:N0} non-zero reserved byte(s)");
            if (step > 1) sb.AppendLine($"     Sample audit scanned every {step:N0}th record ({scanned:N0} of {stored:N0}) to bound inspection time");
        }

        /// <summary>
        /// A copy of the probe scaled about the world origin: the grid origin and spacing (so the baked volume covers the
        /// scaled scene, with the same samples), and each live light's position and extent. Light directions, colours,
        /// cone angles and dropoff, and all baked lighting are unchanged. Works on PR 1.0, PR 2.1 and BORP alike (the
        /// grid header is at the same place in all three; subvolumes are in grid cells, so they need nothing).
        /// </summary>
        public static ProbeFile Scale(ProbeFile f, double s, List<string> notes)
        {
            if (s == 1) return f;
            if (!(s > 0) || !double.IsFinite(s)) throw new ArgumentOutOfRangeException(nameof(s));
            var d = (byte[])f.Data.Clone();
            void Mul(int o)
            {
                float v = F32(d, o);
                if (float.IsFinite(v)) PutF32(d, o, (float)(v * s));
            }
            for (int i = 0; i < 3; i++) { Mul(0x20 + 4 * i); Mul(0x30 + 4 * i); }
            foreach (var l in f.Lights)
                for (int k = 0; k < 3; k++) { Mul(l.Offset + 0x30 + 4 * k); Mul(l.Offset + 0x50 + 4 * k); }
            var r = Read(d);
            notes?.Add($"scaled to {s * 100:0.##}% about the world origin: grid origin and spacing ({string.Join(" ", r.GridSpacing.Select(x => x.ToString("0.###", Inv)))} per cell), " +
                       $"{f.Lights.Count} live light position(s) and extent(s); the baked lighting, light colours, directions and cone angles are unchanged");
            return r;
        }

        public static string Describe(ProbeFile f)
        {
            var sb = new StringBuilder();
            string format = f.IsLegacy ? "legacy BORP" : $"PR version {f.Version:x2}.{f.MinorVersion:x2}";
            sb.AppendLine($"     Home light probe ({format}), {f.Lights.Count} live light(s), grid {f.GridSize[0]} x {f.GridSize[1]} x {f.GridSize[2]}, {f.ClusterCount:N0} cluster(s), {f.PcaCount:N0} PCA set(s), origin ({V(f.GridOrigin)}), spacing ({V(f.GridSpacing)}), {f.Data.Length:N0} bytes");
            var worldEnd = Enumerable.Range(0, 3).Select(i => f.GridOrigin[i] + (f.GridSize[i] - 1) * f.GridSpacing[i]).ToArray();
            sb.AppendLine($"     Grid world bounds: ({V(f.GridOrigin)}) to ({V(worldEnd)})");
            sb.AppendLine($"     Data offsets: lights 0x{f.LightsAt:x}, clusters 0x{f.ClustersAt:x} ({f.ClusterBytes:N0} bytes), samples 0x{f.SamplesAt:x}");
            if (f.Version == 2 && !f.IsLegacy)
            {
                sb.AppendLine($"     Sparse grid: {f.SubVolumeCount:N0} subvolume(s), {f.SubVolumeNodeCount:N0} tree node(s), {f.SampleCount:N0} stored sample(s)");
                sb.AppendLine($"     Subvolume layout: {(f.SubVolumeLayoutValid ? "valid" : "INVALID")}; acceleration tree: {(f.SubVolumeTreeValid ? "valid" : "INVALID / fallback required")}");
            }
            AppendClusterSummary(sb, f);
            AppendSampleSummary(sb, f);
            foreach (var w in f.Warnings) sb.AppendLine("     Warning: " + w);
            foreach (var g in f.Lights.GroupBy(l => TypeName(l.Type))) sb.AppendLine($"       {g.Count()} {g.Key} light(s)");
            foreach (var l in f.Lights.Take(40))
                sb.AppendLine($"       {l.Index}: {l.Name} ({TypeName(l.Type)}) at ({V(l.Position)})" +
                              (l.Type == 0 ? $" toward ({V(l.Direction)})" : "") + $", colour ({V(l.Colour)})");
            if (f.Lights.Count > 40) sb.AppendLine($"       ... and {f.Lights.Count - 40} more");
            return sb.ToString();
        }

        /// <summary>
        /// Read baked sample positions for preview. The displayed RGB is reconstructed from the first
        /// spherical-harmonic/DC coefficient in the selected cluster (base + first PCA * sample weight).
        /// It is a useful ambient-colour visualisation, not a full directional SH lighting evaluation.
        /// </summary>
        public static List<ProbeGridSample> BuildPreviewSamples(ProbeFile f, int maximumSamples,
            out int invalidClusterSamples, out bool decimated)
        {
            if (f == null) throw new InvalidDataException("no probe was supplied");
            if (maximumSamples < 1) throw new ArgumentOutOfRangeException(nameof(maximumSamples));
            int invalidCount = 0;
            invalidClusterSamples = 0;

            long denseCount = GridCellCount(f);
            if (f.GridSize.Any(x => x <= 0) || denseCount <= 0)
                throw new InvalidDataException("the probe grid has an empty or invalid dimension");
            if (f.GridOrigin.Any(x => !float.IsFinite(x)) || f.GridSpacing.Any(x => !float.IsFinite(x)))
                throw new InvalidDataException("the probe has a non-finite grid origin or spacing; baked sample positions cannot be previewed safely");

            long storedCount = f.Version == 2 && !f.IsLegacy ? f.SampleCount : denseCount;
            if (storedCount <= 0) throw new InvalidDataException("the probe contains no baked samples");
            int step = (int)Math.Max(1, Math.Ceiling(storedCount / (double)maximumSamples));
            decimated = step > 1;

            if (!f.IsLegacy && f.Version == 2)
            {
                if (!f.SubVolumeLayoutValid)
                {
                    string[] invalidVolumeWarnings = f.Warnings
                        .Where(w => w.StartsWith("subvolume", StringComparison.OrdinalIgnoreCase))
                        .ToArray();
                    throw new InvalidDataException("the PR 2.1 subvolume table is not safe to preview: " + string.Join("; ", invalidVolumeWarnings));
                }
            }

            var result = new List<ProbeGridSample>((int)Math.Min(storedCount, maximumSamples));
            void Add(long sampleIndex, int x, int y, int z)
            {
                if (sampleIndex < 0 || sampleIndex > int.MaxValue) return;
                int sampleAt;
                uint clusterId;
                float weight;
                byte flags = 0;
                if (f.IsLegacy)
                {
                    sampleAt = checked(f.SamplesAt + (int)sampleIndex * 4);
                    clusterId = U32(f.Data, sampleAt);
                    weight = f.PcaCount > 0 ? F32(f.Data, checked(f.LegacyWeightsAt + (int)sampleIndex * 4)) : 0;
                    if (f.LegacyFlagsAt >= 0) flags = f.Data[checked(f.LegacyFlagsAt + (int)sampleIndex)];
                }
                else
                {
                    sampleAt = checked(f.SamplesAt + (int)sampleIndex * SampleRecord);
                    clusterId = U16(f.Data, sampleAt);
                    flags = f.Data[sampleAt + 2];
                    weight = F32(f.Data, sampleAt + 4);
                }

                if (clusterId >= f.ClusterCount || clusterId > int.MaxValue)
                {
                    invalidCount++;
                    return;
                }

                long clusterStride = 108L * (f.PcaCount + 1L);
                int clusterAt = checked(f.ClustersAt + (int)(clusterId * clusterStride));
                float Channel(int channel)
                {
                    float value = F32(f.Data, clusterAt + channel * 36);
                    // The runtime's per-sample record carries one scalar PCA weight. Use the first
                    // coefficient set; all supplied probe generations currently declare one PCA set.
                    if (f.PcaCount > 0 && float.IsFinite(weight))
                        value += weight * F32(f.Data, clusterAt + 108 + channel * 36);
                    return float.IsFinite(value) ? value : 0;
                }

                result.Add(new ProbeGridSample
                {
                    X = x, Y = y, Z = z, ClusterId = (int)clusterId, Flags = flags,
                    Red = Channel(0), Green = Channel(1), Blue = Channel(2)
                });
            }

            if (f.Version == 2 && !f.IsLegacy)
            {
                for (int volume = 0; volume < f.SubVolumeCount; volume++)
                {
                    int o = HeaderSize + volume * SubVolumeRecord;
                    int x0 = U16(f.Data, o), y0 = U16(f.Data, o + 2), z0 = U16(f.Data, o + 4);
                    int sx = U16(f.Data, o + 6), sy = U16(f.Data, o + 8), sz = U16(f.Data, o + 10);
                    long sampleStart = U32(f.Data, o + 12);
                    long volumeSamples = (long)sx * sy * sz;
                    if (sx <= 0 || sy <= 0 || sz <= 0 || x0 + sx > f.GridSize[0] ||
                        y0 + sy > f.GridSize[1] || z0 + sz > f.GridSize[2] || sampleStart + volumeSamples > f.SampleCount)
                        throw new InvalidDataException($"PR 2.1 subvolume {volume} has invalid bounds or sample references");

                    long local = (step - (sampleStart % step)) % step;
                    for (; local < volumeSamples; local += step)
                    {
                        int z = (int)(local / (sx * (long)sy));
                        long rem = local - (long)z * sx * sy;
                        int y = (int)(rem / sx), x = (int)(rem % sx);
                        Add(sampleStart + local, x0 + x, y0 + y, z0 + z);
                    }
                }
            }
            else
            {
                long plane = (long)f.GridSize[0] * f.GridSize[1];
                for (long i = 0; i < denseCount; i += step)
                {
                    int x = (int)(i % f.GridSize[0]);
                    int y = (int)((i / f.GridSize[0]) % f.GridSize[1]);
                    int z = (int)(i / plane);
                    Add(i, x, y, z);
                }
            }
            invalidClusterSamples = invalidCount;
            return result;
        }

        private static string V(float[] v) => string.Join(" ", v.Take(3).Select(x => x.ToString("0.###", Inv)));

        private static JsonArray Arr(float[] v, int n)
        {
            var result = new JsonArray();
            foreach (float x in v.Take(n))
                result.Add(float.IsFinite(x) ? JsonValue.Create(Math.Round((double)x, 6)) : null);
            return result;
        }

        public static JsonObject ToJson(ProbeFile f, string sourceName)
        {
            var lights = new JsonArray();
            foreach (var l in f.Lights)
                lights.Add(new JsonObject
                {
                    ["index"] = l.Index,
                    ["name"] = l.Name,
                    ["type"] = TypeName(l.Type),
                    ["shape"] = Arr(l.Shape, 4),
                    ["position"] = Arr(l.Position, 4),
                    ["direction"] = Arr(l.Direction, 4),
                    ["extent"] = Arr(l.Extent, 4),
                    ["colour"] = Arr(l.Colour, 4),
                });
            return new JsonObject
            {
                ["format"] = "Home PROBE",
                ["source"] = sourceName,
                ["note"] = f.IsLegacy
                    ? "legacy BORP contains a dense baked grid with split cluster-ID and PCA-weight arrays and has no live-light table; adding lights in this JSON automatically upgrades the baked grid to PR version 1 when imported"
                    : "edit, add or remove the lights (name up to 27 ASCII characters, type, position, direction, shape, extent and colour); the baked lighting grid is kept as it is, so bake the probe again in the Home tools for the baked light to follow",
                ["sourceFormat"] = f.IsLegacy ? "BORP" : $"PR {f.Data[2]:x2}.{f.Data[3]:x2}",
                ["grid"] = new JsonObject { ["size"] = new JsonArray(f.GridSize.Select(x => (JsonNode)JsonValue.Create(x)).ToArray()), ["origin"] = Arr(f.GridOrigin, 3), ["spacing"] = Arr(f.GridSpacing, 3) },
                ["lights"] = lights,
                ["file"] = new JsonObject { ["data"] = Convert.ToBase64String(f.Data) },
            };
        }

        private static string JStr(JsonNode n) => n is JsonValue v && v.TryGetValue(out string s) ? s : null;

        private static void Floats(JsonNode n, float[] into, int count)
        {
            if (!(n is JsonArray a)) return;
            for (int i = 0; i < Math.Min(count, a.Count); i++)
            {
                if (!(a[i] is JsonValue v)) continue;
                double d;
                bool valid = (v.TryGetValue(out d) && double.IsFinite(d)) ||
                    (v.TryGetValue(out string text) && double.TryParse(text, NumberStyles.Float, Inv, out d) && double.IsFinite(d));
                if (!valid) throw new InvalidDataException($"PROBE light float component {i} must be a finite number");
                if (Math.Abs(d) > float.MaxValue)
                    throw new InvalidDataException($"PROBE light float component {i} ({d.ToString("R", Inv)}) is outside the 32-bit float range");
                // The JSON displays values to 6 places: an unchanged one keeps its exact original bits.
                if (!float.IsFinite(into[i]) || d != Math.Round((double)into[i], 6))
                    into[i] = (float)d;
            }
        }

        private static int JsonLightIndex(JsonNode node, int fallback, int originalCount)
        {
            // A missing index always means a new light, wherever it sits in the array (exported
            // JSON writes an index for every original light, and the JSON note documents this).
            if (!(node is JsonObject obj) || !(obj["index"] is JsonValue value)) return -1;
            if (value.TryGetValue(out int index)) return index;
            if (value.TryGetValue(out long longIndex) && longIndex >= int.MinValue && longIndex <= int.MaxValue) return (int)longIndex;
            if (value.TryNum(out double number) && double.IsFinite(number) && number >= int.MinValue && number <= int.MaxValue && number == Math.Truncate(number)) return (int)number;
            throw new InvalidDataException("a PROBE light index must be an integer (use -1 or omit it for a new light)");
        }

        private static byte[] BuildLightRecord(byte[] originalData, ProbeLight original, JsonObject json, int index, List<string> notes)
        {
            var record = new byte[Record];
            if (original != null) Buffer.BlockCopy(originalData, original.Offset, record, 0, Record);

            string requestedName = JStr(json["name"]);
            if (original == null || (requestedName != null && requestedName != original.Name))
            {
                string name = requestedName ?? $"pointLight{index}";
                string safeName = new string(name.Where(c => c >= 32 && c < 127).Take(NameLen - 1).ToArray());
                if (safeName.Length != name.Length) notes?.Add($"light {index}: non-ASCII/control characters or excess name length were removed (maximum {NameLen - 1} ASCII characters)");
                Array.Clear(record, 0, NameLen);
                var nameBytes = Encoding.ASCII.GetBytes(safeName);
                Buffer.BlockCopy(nameBytes, 0, record, 0, nameBytes.Length);
            }

            uint type = original?.Type ?? 1;
            string typeText = JStr(json["type"]);
            if (typeText != null)
            {
                int named = Array.FindIndex(TypeNames, x => string.Equals(x, typeText, StringComparison.OrdinalIgnoreCase));
                if (named >= 0) type = (uint)named;
                else if (typeText.StartsWith("type ", StringComparison.OrdinalIgnoreCase) && uint.TryParse(typeText.Substring(5), NumberStyles.Integer, Inv, out uint rawType)) type = rawType;
                else notes?.Add($"light {index}: unknown type \"{typeText}\"; {(original == null ? "default point type used" : "original type retained")}");
            }
            if (original == null || typeText != null) PutU32(record, 0x1c, type);

            float[] shape = original == null ? new float[4] : (float[])original.Shape.Clone();
            float[] position = original == null ? new float[4] : (float[])original.Position.Clone();
            float[] direction = original == null ? new float[] { 0, -1, 0, 0 } : (float[])original.Direction.Clone();
            float[] extent = original == null ? new float[4] : (float[])original.Extent.Clone();
            float[] colour = original == null ? new float[] { 1, 1, 1, 1 } : (float[])original.Colour.Clone();
            Floats(json["shape"], shape, 4);
            Floats(json["position"], position, 4);
            Floats(json["direction"], direction, 4);
            Floats(json["extent"], extent, 4);
            Floats(json["colour"], colour, 4);
            for (int k = 0; k < 4; k++)
            {
                PutF32(record, 0x20 + 4 * k, shape[k]);
                PutF32(record, 0x30 + 4 * k, position[k]);
                PutF32(record, 0x40 + 4 * k, direction[k]);
                PutF32(record, 0x50 + 4 * k, extent[k]);
                PutF32(record, 0x60 + 4 * k, colour[k]);
            }
            return record;
        }

        /// <summary>The probe with the JSON's live-light edits written into a copy of the original bytes.
        /// Existing records retain unchanged bit patterns; deleting JSON entries removes lights and entries
        /// with index -1 / no index append new 112-byte records. The baked volume is not rebaked.</summary>
        public static ProbeFile FromJson(JsonNode root, List<string> notes)
        {
            if (!(root is JsonObject) || JStr(root["format"]) != "Home PROBE") throw new InvalidDataException("not a PROBE JSON made by this tool (\"format\": \"Home PROBE\")");
            byte[] data;
            try { data = Convert.FromBase64String(JStr(root["file"].At("data")) ?? ""); }
            catch (FormatException) { throw new InvalidDataException("the JSON's \"file\" / \"data\" isn't valid base64 (it holds the original probe; don't edit it)"); }
            var f = Read(data);
            if (!(root["lights"] is JsonArray lights))
                return f; // A missing lights property means "leave the live-light table unchanged".

            var records = new List<byte[]>();
            var usedOriginal = new HashSet<int>();
            int added = 0;
            for (int position = 0; position < lights.Count; position++)
            {
                if (!(lights[position] is JsonObject lj))
                {
                    notes?.Add($"light entry {position}: not an object and was ignored");
                    continue;
                }
                int originalIndex = JsonLightIndex(lj, position, f.Lights.Count);
                ProbeLight original = null;
                int outputIndex = records.Count;
                if (originalIndex >= 0)
                {
                    if (originalIndex >= f.Lights.Count)
                        throw new InvalidDataException($"PROBE light entry {position} references missing original light index {originalIndex}");
                    if (!usedOriginal.Add(originalIndex))
                        throw new InvalidDataException($"PROBE light index {originalIndex} appears more than once in the JSON");
                    original = f.Lights[originalIndex];
                }
                else
                {
                    if (originalIndex < -1) throw new InvalidDataException("a new PROBE light must use index -1 or omit the index");
                    added++;
                }
                records.Add(BuildLightRecord(data, original, lj, outputIndex, notes));
            }

            int removed = f.Lights.Count - usedOriginal.Count;
            if (added > 0) notes?.Add($"{added:N0} new live-light record(s) added from JSON");
            if (removed > 0) notes?.Add($"{removed:N0} original live-light record(s) removed from JSON");
            if (records.Count > 4096) throw new InvalidDataException($"PROBE has {records.Count:N0} light records; the supported maximum is 4,096");
            if (f.IsLegacy && records.Count == 0) return Read((byte[])data.Clone());
            if (f.IsLegacy && records.Count > 0)
            {
                // A BORP JSON sidecar can add live scene lights while the same conversion upgrades
                // its baked volume. Build the modern dense payload first, then insert the new records.
                f = UpgradeLegacyToV1(f);
                data = f.Data;
                notes?.Add("legacy BORP was upgraded to PR 1.0 so the newly added live-light records have a modern table");
            }

            int newLightBytes = checked(records.Count * Record);
            int newClustersAt = checked(f.LightsAt + newLightBytes);
            int suffixBytes = checked(data.Length - f.ClustersAt);
            var rebuilt = new byte[checked(newClustersAt + suffixBytes)];
            Buffer.BlockCopy(data, 0, rebuilt, 0, f.LightsAt);
            for (int i = 0; i < records.Count; i++)
                Buffer.BlockCopy(records[i], 0, rebuilt, f.LightsAt + i * Record, Record);
            Buffer.BlockCopy(data, f.ClustersAt, rebuilt, newClustersAt, suffixBytes);
            PutU32(rebuilt, 4, (uint)records.Count);
            return Read(rebuilt);
        }

    }
}