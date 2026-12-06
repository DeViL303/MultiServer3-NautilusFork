#nullable disable
using System;
using System.Collections.Generic;
using System.IO;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Mdl2Hkx;

namespace Nautilus2027.Formats
{
    /// <summary>
    /// Readable JSON view of the collision data Nautilus understands, plus the untouched source bytes
    /// so unknown Havok fields and the original packfile layout can be restored without loss.
    /// </summary>
    public static partial class HkxCollisionJson
    {
        public const int CurrentSchemaVersion = 13;
        public const int MaxDecodedArrayElements = 512;
        public const string FormatName = "Nautilus.HKX.Collision";

        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
            MaxDepth = 128
        };

        private static readonly JsonSerializerOptions HashJsonOptions = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            MaxDepth = 128
        };

        public static string ExportToJson(byte[] hkxBytes, string originalFileName)
        {
            // The complete binary can be reconstructed from headerAndSectionHeadersHex plus each
            // section's rawBytesHex. Do not duplicate it in a second Base64 losslessOriginal field.
            var document = CreateDocument(hkxBytes, originalFileName, includeOriginalBytes: false);
            return JsonSerializer.Serialize(document, JsonOptions);
        }

        public static HkxCollisionDocument ReadDocument(string jsonPath)
        {
            var json = File.ReadAllText(jsonPath, Encoding.UTF8);
            var document = JsonSerializer.Deserialize<HkxCollisionDocument>(json, JsonOptions);
            ValidateDocument(document);
            return document;
        }

        /// <summary>Build a validated structured view directly from an HKX byte buffer.</summary>
        public static HkxCollisionDocument ReadDocument(byte[] hkxBytes, string originalFileName)
        {
            var document = CreateDocument(hkxBytes, originalFileName, includeOriginalBytes: false);
            ValidateDocument(document);
            return document;
        }

        /// <summary>Reconstructs the HKX from JSON structure and applies supported semantic edits. Unchanged JSON remains byte-identical.</summary>
        public static byte[] RestoreOriginalHkx(string jsonPath, out string originalFileName)
        {
            var document = ReadDocument(jsonPath);
            originalFileName = document.Source.FileName;
            return BuildHkxFromDocument(document);
        }

        /// <summary>Returns normalized structured collision bodies for preview or mesh export after validating the semantic rebuild path.</summary>
        public static List<HkxBody> ReadBodies(string jsonPath)
        {
            var document = ReadDocument(jsonPath);
            // Synchronize edited world/local coordinates and derived convex planes for preview/export.
            _ = BuildHkxFromDocument(document);
            return document.Bodies.Select(ToHkxBody).ToList();
        }

        private static HkxCollisionDocument CreateDocument(byte[] bytes, string originalFileName, bool includeOriginalBytes, int documentSchemaVersion = CurrentSchemaVersion)
        {
            if (bytes == null || !HkxPackfile.IsPackfile(bytes))
                throw new InvalidDataException("This is not a supported Havok packfile HKX.");

            var packfile = HkxPackfile.Read(bytes);
            // The modern collision reader/writer is specific to Home's Havok 5.0.0-r1 layout.
            // Legacy Havok 3.3 uses a different index/reflection model and is decoded by the
            // separate bounded FIX8 legacy reader below; never pass it to the Havok 5 geometry reader.
            bool supportedHomeGeometry = !packfile.LittleEndian &&
                string.Equals(packfile.ContentsVersion, "Havok-5.0.0-r1", StringComparison.Ordinal);
            var bodies = supportedHomeGeometry ? HkxReader.Read(bytes) : new List<HkxBody>();
            bool legacy33Profile = string.Equals(packfile.ContentsVersion, "Havok-3.3.0-b2", StringComparison.Ordinal);
            var result = new HkxCollisionDocument
            {
                SchemaVersion = documentSchemaVersion,
                Format = FormatName,
                CoordinateSystem = legacy33Profile
                    ? "Havok 3.3 collision vertices/planes are retained in shape-local coordinates. Motion transform bytes are raw only; no world transform interpretation is made."
                    : (supportedHomeGeometry ? "Home world space, metres, Y-up. World vertices include the rigid-body transform; local vertices are shape-local." : "Coordinate semantics are not inferred for this Havok profile."),
                DecodedScope = legacy33Profile && documentSchemaVersion >= 12
                    ? "Havok 3.3.0-b2 legacy __classindex__ and __types__ reflection is decoded using the old 36-byte hkClass, 20-byte hkClassMember, 12-byte hkClassEnum and 8-byte enum-item records. Pointer/CHAR members are bounded by the referenced section payload. Schema 13 additionally exposes a read-only legacyCollisionBodies view for directly linked hkConvexVerticesShape objects; all vertices and planes remain shape-local, while motion transforms are retained as 16 uninterpreted raw floats. No legacy geometry writer is enabled. Exact source reconstruction remains section-byte based."
                    : "Havok 5.0.0-r1 objects are decoded through embedded hkClass reflection or the bundled Home EBOOT member registry. Known scalar, string, vector, pointer and array fields expose values and fixup targets; supported array writes preserve existing allocation/fixup constraints. Collision extraction resolves supported convex/list/primitive shapes, MOPP bytecode and simple meshes. Legacy Havok 3.3 packfiles use __classindex__/__dataindex__ sections, a plain C-string class-name pool and legacy fixup boundaries; their reflection/geometry are only decoded in schema 12/13 and remain read-only. Exact source reconstruction uses the header and per-section raw hex; a separate Base64 lossless blob is not included.",
                GeometryDecodeStatus = supportedHomeGeometry
                    ? "Decoded using the PlayStation Home big-endian Havok 5.0.0-r1 collision reader."
                    : (legacy33Profile && documentSchemaVersion >= 13
                        ? "Decoded read-only: fixture-backed legacy convex-vertices and MOPP/simple-mesh views are shape/mesh-local; motion transforms and MOPP metadata remain raw."
                        : $"Not decoded: {packfile.ContentsVersion} uses a serialization/layout profile not handled by the Home 5.0.0-r1 geometry reader. Structural data remains available."),
                Source = new HkxJsonSource
                {
                    FileName = Path.GetFileName(originalFileName ?? "collision.HKX"),
                    ByteLength = bytes.LongLength,
                    Sha256 = Sha256(bytes)
                },
                Packfile = new HkxJsonPackfile
                {
                    UserTag = packfile.UserTag,
                    FileVersion = packfile.FileVersion,
                    PointerSize = packfile.PointerSize,
                    ByteOrder = packfile.ByteOrder,
                    LittleEndian = packfile.LittleEndian,
                    ReusePaddingOptimization = packfile.ReusePaddingOptimization,
                    EmptyBaseClassOptimization = packfile.EmptyBaseClassOptimization,
                    ContentsSectionIndex = packfile.ContentsSectionIndex,
                    ContentsSectionOffset = packfile.ContentsSectionOffset,
                    ContentsClassNameSectionIndex = packfile.ContentsClassNameSectionIndex,
                    ContentsClassNameSectionOffset = packfile.ContentsClassNameSectionOffset,
                    ContentsVersion = packfile.ContentsVersion,
                    Flags = packfile.Flags,
                    MaxPredicate = packfile.MaxPredicate,
                    RootClassName = packfile.RootClassName,
                    ContentsDescription = packfile.DescribeContents(),
                    OffsetConvention = "Fixup/object offsets are relative to their owning section. Each section rawBytesHex begins at its AbsoluteDataStart. HeaderAndSectionHeadersHex covers the file from offset 0 up to the first section data start.",
                    Sections = packfile.Sections.Select(s => new HkxJsonSection
                    {
                        Tag = s.Tag,
                        AbsoluteDataStart = s.AbsoluteDataStart,
                        LocalFixupsOffset = s.LocalFixupsOffset,
                        GlobalFixupsOffset = s.GlobalFixupsOffset,
                        VirtualFixupsOffset = s.VirtualFixupsOffset,
                        ExportsOffset = s.ExportsOffset,
                        ImportsOffset = s.ImportsOffset,
                        EndOffset = s.EndOffset
                    }).ToList(),
                    ClassNames = new List<string>(packfile.ClassNames)
                },
                Bodies = new List<HkxJsonBody>()
            };
            if (legacy33Profile && documentSchemaVersion >= 13)
            {
                result.LegacyCollisionBodies = new List<HkxJsonLegacyCollisionBody>();
                result.LegacyCollisionMeshBodies = new List<HkxJsonLegacyCollisionMeshBody>();
            }

            var dataSection = packfile.Sections.FirstOrDefault(s => string.Equals(s.Tag, "__data__", StringComparison.Ordinal));
            int dataSectionStart = dataSection?.AbsoluteDataStart ?? 0;
            result.Bodies = bodies.Select((body, index) => ToJsonBody(body, index, bytes, dataSectionStart)).ToList();

            PopulatePackfileDetails(bytes, packfile, result.Packfile, documentSchemaVersion >= 12);
            // Preserve FIX7 container decoding for every schema generation. The new legacy
            // reflection/geometry views are additive and must not erase the existing root/scene
            // semantic view on older Havok 3.3 JSONs.
            PopulateKnownContainerObjects(bytes, packfile, result);
            if (string.Equals(packfile.ContentsVersion, "Havok-3.3.0-b2", StringComparison.Ordinal) && documentSchemaVersion >= 13)
            {
                PopulateLegacy33CollisionBodies(bytes, packfile, result.Packfile, result);
                PopulateLegacy33CollisionMeshBodies(bytes, packfile, result.Packfile, result);
            }
            if (string.Equals(packfile.ContentsVersion, "Havok-3.3.0-b2", StringComparison.Ordinal) && documentSchemaVersion >= 12)
            {
                result.LegacyReflectionSha256 = Legacy33ReflectionHash(result);
                if (documentSchemaVersion >= 13)
                {
                    result.LegacyCollisionBodiesSha256 = Legacy33CollisionBodiesHash(result);
                    result.LegacyCollisionMeshBodiesSha256 = Legacy33CollisionMeshBodiesHash(result);
                }
            }
            result.PackfileDumpSha256 = PackfileHashV4(result.Packfile);
            result.GeometrySha256 = GeometryHash(result.Bodies);
            result.StructuredDataSha256 = StructuredDataHash(result);
            if (includeOriginalBytes)
            {
                result.LosslessOriginal = new HkxJsonOriginalData
                {
                    Encoding = "base64",
                    ByteLength = bytes.LongLength,
                    Sha256 = Sha256(bytes),
                    DataBase64 = Convert.ToBase64String(bytes),
                    Purpose = "Exact source bytes preserve Havok fields and packfile data not decoded into the readable JSON fields."
                };
            }
            return result;
        }

        /// <summary>
        /// Dump the complete packfile structure: original header/section-header bytes, every section's
        /// exact bytes, all fixup-table entries, class-name signatures and every virtual object record.
        /// Havok 5 class field schemas are not present in the supplied files' empty __types__ section,
        /// so unrecognised object fields remain available losslessly in the section hex dumps.
        /// </summary>
        private static void PopulatePackfileDetails(byte[] bytes, HkxPackfile packfile, HkxJsonPackfile target, bool includeLegacy33Reflection)
        {
            if (packfile.Sections.Count == 0) return;

            var typeSection = packfile.Sections.FirstOrDefault(s => string.Equals(s.Tag, "__types__", StringComparison.Ordinal));
            target.TypeSectionDataLength = typeSection?.EndOffset ?? 0;
            target.FieldSchemaStatus = string.Equals(packfile.ContentsVersion, "Havok-3.3.0-b2", StringComparison.Ordinal) && !includeLegacy33Reflection
                ? "Legacy Havok 3.3.0-b2: __classindex__ and __dataindex__ are retained byte-for-byte; the class-name pool and legacy virtual object references are decoded. The older __types__ member-layout representation is not yet decoded, so legacy object fields and collision geometry remain raw."
                : target.TypeSectionDataLength == 0
                    ? "This file has no embedded __types__ reflection section. Field schemas come from the bundled Havok 5.0.0-r1 EBOOT debug-symbol registry where available; decoded values include scalars, strings, vectors, fixup-linked pointers and bounded array samples."
                    : "Embedded hkClass/hkClassMember reflection definitions are decoded from __types__; the EBOOT registry fills missing classes. Known fields are decoded into values and object references; unknown compound data remains in raw section bytes.";

            int firstDataOffset = packfile.Sections.Min(s => s.AbsoluteDataStart);
            target.HeaderAndSectionHeadersHex = HexSlice(bytes, 0, firstDataOffset);

            // Include each full section byte-for-byte, including alignment, unknown data and fixup tables.
            for (int i = 0; i < packfile.Sections.Count; i++)
            {
                var source = packfile.Sections[i];
                var section = target.Sections[i];
                int length = Math.Max(0, Math.Min(source.EndOffset, bytes.Length - source.AbsoluteDataStart));
                section.DataLength = length;
                section.RawBytesSha256 = length > 0 ? Sha256(bytes.AsSpan(source.AbsoluteDataStart, length).ToArray()) : Sha256(Array.Empty<byte>());
                section.RawBytesHex = HexSlice(bytes, source.AbsoluteDataStart, length);
            }

            // Class-name table records: u32 signature, marker 0x09, null-terminated class name.
            int classIndex = packfile.ContentsClassNameSectionIndex;
            if (classIndex >= 0 && classIndex < packfile.Sections.Count)
            {
                var classSection = packfile.Sections[classIndex];
                int start = classSection.AbsoluteDataStart;
                int end = SafeAbsoluteEnd(start, classSection.LocalFixupsOffset, bytes.Length);
                int pos = start;
                while (pos + 5 < end)
                {
                    uint signature = ReadU32(bytes, pos, packfile.LittleEndian);
                    if (signature == 0xFFFFFFFF || bytes[pos + 4] != 0x09) break;
                    string name = ReadCString(bytes, pos + 5, end);
                    if (name.Length == 0) break;
                    target.ClassNameRecords.Add(new HkxJsonClassNameRecord
                    {
                        Offset = pos + 5 - start,
                        Signature = signature,
                        SignatureHex = "0x" + signature.ToString("X8"),
                        Marker = bytes[pos + 4],
                        Name = name
                    });
                    pos += 5 + Encoding.ASCII.GetByteCount(name) + 1;
                }
            }

            // Parse local/global/virtual fixups in every section, rather than assuming only __data__ exists.
            for (int sectionIndex = 0; sectionIndex < packfile.Sections.Count; sectionIndex++)
            {
                var section = packfile.Sections[sectionIndex];
                int absoluteStart = section.AbsoluteDataStart;

                int localStart = SafeAbsoluteEnd(absoluteStart, section.LocalFixupsOffset, bytes.Length);
                int globalStart = SafeAbsoluteEnd(absoluteStart, section.GlobalFixupsOffset, bytes.Length);
                int virtualStart = SafeAbsoluteEnd(absoluteStart, section.VirtualFixupsOffset, bytes.Length);
                // Havok 3.3 writes ExportsOffset=0xFFFFFFFF and places the end of the
                // virtual-fixup list at ImportsOffset. Newer packfiles use ExportsOffset.
                int virtualFixupEnd = section.ExportsOffset >= section.VirtualFixupsOffset
                    ? section.ExportsOffset
                    : section.ImportsOffset;
                int exportsStart = SafeAbsoluteEnd(absoluteStart, virtualFixupEnd, bytes.Length);

                for (int p = localStart; p + 8 <= globalStart; p += 8)
                {
                    uint source = ReadU32(bytes, p, packfile.LittleEndian);
                    if (source == 0xFFFFFFFF) continue;
                    target.LocalFixups.Add(new HkxJsonFixupRecord
                    {
                        SourceSection = section.Tag,
                        SourceSectionIndex = sectionIndex,
                        SourceOffset = source,
                        TargetSectionIndex = sectionIndex,
                        TargetOffset = ReadU32(bytes, p + 4, packfile.LittleEndian)
                    });
                }

                for (int p = globalStart; p + 12 <= virtualStart; p += 12)
                {
                    uint source = ReadU32(bytes, p, packfile.LittleEndian);
                    if (source == 0xFFFFFFFF) continue;
                    target.GlobalFixups.Add(new HkxJsonFixupRecord
                    {
                        SourceSection = section.Tag,
                        SourceSectionIndex = sectionIndex,
                        SourceOffset = source,
                        TargetSectionIndex = ReadI32(bytes, p + 4, packfile.LittleEndian),
                        TargetOffset = ReadU32(bytes, p + 8, packfile.LittleEndian)
                    });
                }

                for (int p = virtualStart; p + 12 <= exportsStart; p += 12)
                {
                    uint source = ReadU32(bytes, p, packfile.LittleEndian);
                    if (source == 0xFFFFFFFF) continue;
                    int targetSectionIndex = ReadI32(bytes, p + 4, packfile.LittleEndian);
                    uint classNameOffset = ReadU32(bytes, p + 8, packfile.LittleEndian);
                    string className = null;
                    if (targetSectionIndex >= 0 && targetSectionIndex < packfile.Sections.Count)
                    {
                        var nameSection = packfile.Sections[targetSectionIndex];
                        int nameAt = nameSection.AbsoluteDataStart + (int)classNameOffset;
                        int nameEnd = SafeAbsoluteEnd(nameSection.AbsoluteDataStart, nameSection.EndOffset, bytes.Length);
                        if (nameAt >= nameSection.AbsoluteDataStart && nameAt < nameEnd)
                            className = ReadCString(bytes, nameAt, nameEnd);
                    }

                    var record = new HkxJsonFixupRecord
                    {
                        SourceSection = section.Tag,
                        SourceSectionIndex = sectionIndex,
                        SourceOffset = source,
                        TargetSectionIndex = targetSectionIndex,
                        TargetOffset = classNameOffset,
                        TargetClassName = className
                    };
                    target.VirtualFixups.Add(record);
                    target.VirtualObjects.Add(new HkxJsonObjectRecord
                    {
                        Section = section.Tag,
                        SectionIndex = sectionIndex,
                        ObjectOffset = source,
                        ClassNameSectionIndex = targetSectionIndex,
                        ClassNameOffset = classNameOffset,
                        ClassName = className
                    });
                }
            }

            // Havok 3.3 uses the old 36-byte hkClass / 20-byte hkClassMember schema reached from
            // __classindex__. Never pass those records to the Havok 5 embedded-reflection decoder.
            if (string.Equals(packfile.ContentsVersion, "Havok-3.3.0-b2", StringComparison.Ordinal) && includeLegacy33Reflection)
            {
                PopulateLegacy33Reflection(bytes, packfile, target);
                PopulateLegacy33DecodedObjectFields(bytes, packfile, target);
            }
            else
            {
                // Decode in-file reflection objects first, then use the bundled EBOOT-derived registry.
                PopulateClassSchemas(bytes, packfile, target);
                PopulateDecodedObjectFields(bytes, packfile, target);
            }

            // Human-readable NUL-terminated strings throughout the section payloads (names, scene paths,
            // environment values and exporter strings), each with an exact section-relative offset.
            foreach (var section in packfile.Sections)
            {
                int stringLength = string.Equals(packfile.ContentsVersion, "Havok-3.3.0-b2", StringComparison.Ordinal) && includeLegacy33Reflection
                    ? Math.Min(section.EndOffset, section.LocalFixupsOffset > 0 ? section.LocalFixupsOffset : section.EndOffset)
                    : section.EndOffset;
                int sectionEnd = SafeAbsoluteEnd(section.AbsoluteDataStart, stringLength, bytes.Length);
                int p = Math.Max(0, section.AbsoluteDataStart);
                while (p < sectionEnd)
                {
                    if (bytes[p] == 0 || bytes[p] < 0x20 || bytes[p] > 0x7E) { p++; continue; }
                    int start = p;
                    while (p < sectionEnd && bytes[p] >= 0x20 && bytes[p] <= 0x7E) p++;
                    int length = p - start;
                    if (length >= 4 && p < sectionEnd && bytes[p] == 0)
                    {
                        string value = Encoding.ASCII.GetString(bytes, start, length);
                        target.Strings.Add(new HkxJsonStringRecord
                        {
                            Section = section.Tag,
                            Offset = start - section.AbsoluteDataStart,
                            Value = value,
                            Classification = "NUL-terminated printable ASCII run; it may be a string or an incidental printable sequence in untyped binary data."
                        });
                    }
                    p++;
                }
            }
        }

        private static readonly string[] HavokTypeNames =
        {
            "VOID", "BOOL", "CHAR", "INT8", "UINT8", "INT16", "UINT16", "INT32", "UINT32",
            "INT64", "UINT64", "REAL", "VECTOR4", "QUATERNION", "MATRIX3", "ROTATION", "QSTRANSFORM",
            "MATRIX4", "TRANSFORM", "ZERO", "POINTER", "FUNCTIONPOINTER", "ARRAY", "INPLACEARRAY",
            "ENUM", "STRUCT", "SIMPLEARRAY", "HOMOGENEOUSARRAY", "VARIANT", "CSTRING", "ULONG", "FLAGS", "MAX"
        };

        private static void PopulateClassSchemas(byte[] bytes, HkxPackfile packfile, HkxJsonPackfile target)
        {
            int typeIndex = packfile.Sections.FindIndex(s => s.Tag == "__types__");
            if (typeIndex >= 0 && packfile.Sections[typeIndex].EndOffset > 0)
                PopulateEmbeddedClassSchemas(bytes, packfile, target, typeIndex);

            // The EBOOT's symbols contain Havok 5 hkInternalClassMember descriptors. They are
            // an independent registry, and are especially useful for collision files whose
            // __types__ section is empty.
            PopulateFallbackClassSchemas(target);
            target.FieldSchemaClassCount = target.ClassSchemas.Count;
            bool usedEmbeddedFileSupplement = target.ClassSchemas.Any(c => c.Origin == "real Home embedded-reflection supplement");
            target.FieldSchemaSource = target.ClassSchemas.Any(c => c.Origin == "embedded __types__")
                ? (usedEmbeddedFileSupplement
                    ? "Embedded Havok hkClass reflection plus EBOOT debug-symbol registry and real Home HKX embedded-reflection supplement"
                    : "Embedded Havok hkClass reflection plus EBOOT debug-symbol registry")
                : (usedEmbeddedFileSupplement
                    ? "EBOOT Havok 5.0.0-r1 debug-symbol registry plus real Home HKX embedded-reflection supplement"
                    : "EBOOT Havok 5.0.0-r1 debug-symbol registry");
        }

        private static void PopulateEmbeddedClassSchemas(byte[] bytes, HkxPackfile packfile, HkxJsonPackfile target, int typeIndex)
        {
            var section = packfile.Sections[typeIndex];
            int start = section.AbsoluteDataStart;
            int end = SafeAbsoluteEnd(start, section.EndOffset, bytes.Length);
            var local = target.LocalFixups
                .Where(f => f.SourceSectionIndex == typeIndex && f.SourceOffset <= int.MaxValue && f.TargetOffset <= int.MaxValue)
                .GroupBy(f => (int)f.SourceOffset).ToDictionary(g => g.Key, g => (int)g.Last().TargetOffset);
            var global = target.GlobalFixups
                .Where(f => f.SourceSectionIndex == typeIndex && f.SourceOffset <= int.MaxValue && f.TargetOffset <= int.MaxValue)
                .GroupBy(f => (int)f.SourceOffset).ToDictionary(g => g.Key, g => (int)g.Last().TargetOffset);
            var objectClasses = target.VirtualObjects
                .Where(o => o.SectionIndex == typeIndex && o.ObjectOffset <= int.MaxValue)
                .GroupBy(o => (int)o.ObjectOffset).ToDictionary(g => g.Key, g => g.First().ClassName);

            string TypeString(int relative)
            {
                if (relative < 0 || (long)start + relative >= end) return null;
                string value = ReadCString(bytes, start + relative, end);
                return value.Length == 0 ? null : value;
            }

            var classObjectNames = new Dictionary<int, string>();
            foreach (var kv in objectClasses)
            {
                if (!string.Equals(kv.Value, "hkClass", StringComparison.Ordinal)) continue;
                string name = local.TryGetValue(kv.Key, out int nameOffset) ? TypeString(nameOffset) : null;
                if (!string.IsNullOrWhiteSpace(name)) classObjectNames[kv.Key] = name;
            }

            foreach (var kv in classObjectNames.OrderBy(k => k.Key))
            {
                int objectOffset = kv.Key;
                if ((long)objectOffset + 0x30 > end - start) continue;
                uint memberCount = ReadU32(bytes, start + objectOffset + 0x1C, packfile.LittleEndian);
                uint enumCount = ReadU32(bytes, start + objectOffset + 0x14, packfile.LittleEndian);
                int membersOffset = local.TryGetValue(objectOffset + 0x18, out int memberArray) ? memberArray : -1;
                int enumArrayOffset = local.TryGetValue(objectOffset + 0x10, out int enumArray) ? enumArray : -1;
                int parentOffset = global.TryGetValue(objectOffset + 0x04, out int parent) ? parent : -1;
                string parentName = classObjectNames.TryGetValue(parentOffset, out string pn) ? pn : null;
                int objectSize = ReadI32(bytes, start + objectOffset + 0x08, packfile.LittleEndian);
                int interfaceCount = ReadI32(bytes, start + objectOffset + 0x0C, packfile.LittleEndian);

                var schema = new HkxJsonClassSchema
                {
                    Name = kv.Value,
                    Origin = "embedded __types__",
                    ObjectOffset = objectOffset,
                    ObjectSize = objectSize,
                    ParentClassName = parentName,
                    ImplementedInterfaceCount = interfaceCount,
                    DeclaredEnumCount = enumCount,
                    DeclaredEnumArrayOffset = enumArrayOffset,
                    DeclaredMemberCount = memberCount,
                    DeclaredMemberArrayOffset = membersOffset
                };

                if (membersOffset >= 0 && memberCount <= 20000 && (long)membersOffset + memberCount * 24L <= end - start)
                {
                    for (int i = 0; i < (int)memberCount; i++)
                    {
                        int memberOffset = membersOffset + i * 24;
                        int nameOffset = local.TryGetValue(memberOffset, out int nm) ? nm : -1;
                        string memberName = TypeString(nameOffset) ?? $"member_{i}";
                        int classOffset = global.TryGetValue(memberOffset + 4, out int classRef) ? classRef : -1;
                        int enumOffset = global.TryGetValue(memberOffset + 8, out int enumRef) ? enumRef : -1;
                        byte typeCode = bytes[start + memberOffset + 12];
                        byte subTypeCode = bytes[start + memberOffset + 13];
                        byte cArraySize = bytes[start + memberOffset + 14];
                        ushort flags = ReadU16(bytes, start + memberOffset + 16, packfile.LittleEndian);
                        ushort fieldOffset = ReadU16(bytes, start + memberOffset + 18, packfile.LittleEndian);
                        int attributesOffset = local.TryGetValue(memberOffset + 20, out int attr) ? attr : -1;

                        schema.Members.Add(new HkxJsonClassMemberSchema
                        {
                            Index = i,
                            Name = memberName,
                            Offset = fieldOffset,
                            TypeCode = typeCode,
                            Type = HavokTypeName(typeCode),
                            SubTypeCode = subTypeCode,
                            SubType = HavokTypeName(subTypeCode),
                            CArraySize = cArraySize,
                            Flags = flags,
                            ClassReferenceOffset = classOffset,
                            ClassReferenceName = classObjectNames.TryGetValue(classOffset, out string cn) ? cn : null,
                            EnumReferenceOffset = enumOffset,
                            AttributesOffset = attributesOffset
                        });
                    }
                }
                else if (memberCount != 0)
                {
                    schema.SchemaWarning = "Member array is absent or outside the __types__ section bounds.";
                }
                target.ClassSchemas.Add(schema);
            }

            PopulateEmbeddedEnums(bytes, packfile, target, typeIndex, start, end, local);
        }

        private static void PopulateEmbeddedEnums(byte[] bytes, HkxPackfile packfile, HkxJsonPackfile target,
            int typeIndex, int start, int end, Dictionary<int, int> local)
        {
            foreach (var obj in target.VirtualObjects.Where(o => o.SectionIndex == typeIndex && o.ClassName == "hkClassEnum" && o.ObjectOffset <= int.MaxValue))
            {
                int offset = (int)obj.ObjectOffset;
                if ((long)start + offset + 20 > end) continue;
                string name = local.TryGetValue(offset, out int nameOffset) && nameOffset >= 0
                    ? ReadCString(bytes, start + nameOffset, end) : null;
                int itemsOffset = local.TryGetValue(offset + 4, out int items) ? items : -1;
                uint itemCount = ReadU32(bytes, start + offset + 8, packfile.LittleEndian);
                var schema = new HkxJsonEnumSchema { Name = name, ObjectOffset = offset, ItemsOffset = itemsOffset, ItemCount = itemCount };
                if (itemsOffset >= 0 && itemCount <= 10000 && (long)itemsOffset + itemCount * 8L <= end - start)
                {
                    for (int i = 0; i < (int)itemCount; i++)
                    {
                        int entry = itemsOffset + i * 8;
                        int itemNameOffset = local.TryGetValue(entry + 4, out int itemName) ? itemName : -1;
                        schema.Items.Add(new HkxJsonEnumItem
                        {
                            Index = i,
                            Value = ReadI32(bytes, start + entry, packfile.LittleEndian),
                            Name = itemNameOffset >= 0 ? ReadCString(bytes, start + itemNameOffset, end) : null
                        });
                    }
                }
                target.EnumSchemas.Add(schema);
            }
        }

        private static void PopulateFallbackClassSchemas(HkxJsonPackfile target)
        {
            string baseDirectory = AppDomain.CurrentDomain.BaseDirectory;
            string[] candidates =
            {
                Path.Combine(baseDirectory, "Havok5ClassRegistry.json"),
                Path.Combine(baseDirectory, "Formats", "Havok5ClassRegistry.json")
            };
            string registryPath = candidates.FirstOrDefault(File.Exists);
            if (registryPath == null) return;

            HkxJsonHavokRegistry registry;
            try
            {
                registry = JsonSerializer.Deserialize<HkxJsonHavokRegistry>(File.ReadAllText(registryPath), JsonOptions);
            }
            catch
            {
                target.FieldSchemaStatus += " Bundled registry could not be read.";
                return;
            }
            if (registry?.Classes == null) return;
            if (!string.Equals(registry.Version, target.ContentsVersion, StringComparison.OrdinalIgnoreCase) ||
                registry.PointerSize != target.PointerSize ||
                !string.Equals(registry.ByteOrder, target.ByteOrder, StringComparison.OrdinalIgnoreCase))
            {
                target.FieldSchemaStatus += $" Bundled registry {registry.Version}/{registry.PointerSize}-byte/{registry.ByteOrder} does not match this packfile {target.ContentsVersion}/{target.PointerSize}-byte/{target.ByteOrder}; only embedded reflection is used.";
                return;
            }

            // The primary registry remains the EBOOT-derived ABI authority. This small, separately
            // provenance-labelled supplement adds only classes missing from it and independently
            // confirmed by two real Home 5.0.0-r1 __types__ sections. Never let the supplement
            // override a primary EBOOT member descriptor.
            var registryClasses = new Dictionary<string, HkxJsonRegistryClass>(registry.Classes, StringComparer.Ordinal);
            var supplementalClasses = new HashSet<string>(StringComparer.Ordinal);
            string[] supplementCandidates =
            {
                Path.Combine(baseDirectory, "Havok5EmbeddedClassRegistry_FIX8.json"),
                Path.Combine(baseDirectory, "Formats", "Havok5EmbeddedClassRegistry_FIX8.json")
            };
            string supplementPath = supplementCandidates.FirstOrDefault(File.Exists);
            if (supplementPath != null)
            {
                try
                {
                    var supplement = JsonSerializer.Deserialize<HkxJsonHavokRegistry>(File.ReadAllText(supplementPath), JsonOptions);
                    if (supplement?.Classes != null &&
                        string.Equals(supplement.Version, target.ContentsVersion, StringComparison.OrdinalIgnoreCase) &&
                        supplement.PointerSize == target.PointerSize &&
                        string.Equals(supplement.ByteOrder, target.ByteOrder, StringComparison.OrdinalIgnoreCase))
                    {
                        foreach (var pair in supplement.Classes)
                        {
                            if (string.IsNullOrWhiteSpace(pair.Key) || pair.Value == null || registryClasses.ContainsKey(pair.Key))
                                continue;
                            registryClasses.Add(pair.Key, pair.Value);
                            supplementalClasses.Add(pair.Key);
                        }
                        if (supplementalClasses.Count > 0)
                            target.FieldSchemaStatus += $" Loaded {supplementalClasses.Count} descriptor-identical classes from the two-real-HKX embedded-reflection supplement.";
                    }
                    else
                    {
                        target.FieldSchemaStatus += " Home HKX embedded-reflection supplement profile does not match; it was ignored.";
                    }
                }
                catch
                {
                    target.FieldSchemaStatus += " Home HKX embedded-reflection supplement could not be read; it was ignored.";
                }
            }

            var existing = new HashSet<string>(target.ClassSchemas.Select(s => s.Name), StringComparer.Ordinal);
            var required = new HashSet<string>(target.VirtualObjects.Select(o => o.ClassName).Where(n => !string.IsNullOrWhiteSpace(n)), StringComparer.Ordinal);
            // Add schema dependencies too: wrappers refer to child container classes, list shapes to ChildInfo, etc.
            // EBOOT member tables contain declared members. Include the known Havok 5 base
            // classes for rigid bodies so their inherited fields are decoded as well.
            if (required.Contains("hkpRigidBody"))
            {
                required.Add("hkpEntity");
                required.Add("hkpWorldObject");
                required.Add("hkReferencedObject");
                required.Add("hkpLinkedCollidable");
                required.Add("hkpCollidable");
            }
            var pending = new Queue<string>(required);
            while (pending.Count > 0)
            {
                string className = pending.Dequeue();
                if (!registryClasses.TryGetValue(className, out var item)) continue;
                string parent = NormalizeRegistryClassName(item.ParentClassName);
                if (!string.IsNullOrWhiteSpace(parent) && required.Add(parent)) pending.Enqueue(parent);
                foreach (var member in item.Members ?? new List<HkxJsonRegistryMember>())
                {
                    string referenced = NormalizeRegistryClassName(member.ClassType);
                    if (!string.IsNullOrWhiteSpace(referenced) && required.Add(referenced)) pending.Enqueue(referenced);
                }
            }

            foreach (string className in required.OrderBy(n => n, StringComparer.Ordinal))
            {
                if (existing.Contains(className) || !registryClasses.TryGetValue(className, out var item)) continue;
                var schema = new HkxJsonClassSchema
                {
                    Name = className,
                    Origin = supplementalClasses.Contains(className) ? "real Home embedded-reflection supplement" : "EBOOT debug-symbol registry",
                    SourceSymbol = item.SourceSymbol,
                    ObjectSize = item.ObjectSize,
                    ParentClassName = NormalizeRegistryClassName(item.ParentClassName),
                    DeclaredMemberCount = (uint)(item.Members?.Count ?? 0)
                };
                int index = 0;
                foreach (var member in item.Members ?? new List<HkxJsonRegistryMember>())
                {
                    schema.Members.Add(new HkxJsonClassMemberSchema
                    {
                        Index = index++,
                        Name = member.Name,
                        Offset = member.Offset,
                        TypeCode = member.TypeCode,
                        Type = member.Type,
                        SubTypeCode = member.SubTypeCode,
                        SubType = member.SubType,
                        CArraySize = member.CArraySize,
                        Flags = member.Flags,
                        ClassReferenceName = NormalizeRegistryClassName(member.ClassType),
                        ClassReferenceOffset = -1,
                        EnumReferenceOffset = -1
                    });
                }
                target.ClassSchemas.Add(schema);
                existing.Add(className);
            }
        }

        private static string NormalizeRegistryClassName(string name)
        {
            if (string.Equals(name, "hkpListShapeChildInfo", StringComparison.Ordinal))
                return "hkpListShape_ChildInfo";
            if (string.Equals(name, "hkxEnvironmentVariable", StringComparison.Ordinal))
                return "hkxEnvironment_Variable";
            return name;
        }

        private static string HavokTypeName(int code) => code >= 0 && code < HavokTypeNames.Length ? HavokTypeNames[code] : $"UNKNOWN_{code}";

        // A small explicit inheritance map supplements per-file hkClass.parent data. The
        // EBOOT descriptors store member offsets relative to the complete concrete object.
        private static readonly Dictionary<string, string[]> KnownBaseClasses = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["hkpRigidBody"] = new[] { "hkpEntity", "hkpWorldObject", "hkReferencedObject" },
            ["hkpEntity"] = new[] { "hkpWorldObject", "hkReferencedObject" },
            ["hkpWorldObject"] = new[] { "hkReferencedObject" },
            ["hkpLinkedCollidable"] = new[] { "hkpCollidable" }
        };

        private static Dictionary<int, int[]> BuildVirtualObjectOffsetsBySection(IEnumerable<HkxJsonObjectRecord> objects)
        {
            return (objects ?? Enumerable.Empty<HkxJsonObjectRecord>())
                .Where(o => o != null && o.SectionIndex >= 0 && o.ObjectOffset <= int.MaxValue)
                .GroupBy(o => o.SectionIndex)
                .ToDictionary(g => g.Key, g => g.Select(o => (int)o.ObjectOffset).Distinct().OrderBy(o => o).ToArray());
        }

        private static int GetVirtualObjectEndOffset(Dictionary<int, int[]> offsetsBySection,
            int sectionIndex, int objectOffset, int sectionPayloadEndOffset)
        {
            if (offsetsBySection != null && offsetsBySection.TryGetValue(sectionIndex, out var offsets))
            {
                int index = Array.BinarySearch(offsets, objectOffset);
                index = index >= 0 ? index + 1 : ~index;
                if (index >= 0 && index < offsets.Length && offsets[index] > objectOffset)
                    return Math.Min(sectionPayloadEndOffset, offsets[index]);
            }
            return sectionPayloadEndOffset;
        }

        private static void PopulateDecodedObjectFields(byte[] bytes, HkxPackfile packfile, HkxJsonPackfile target)
        {
            var schemas = target.ClassSchemas
                .Where(c => !string.IsNullOrWhiteSpace(c.Name))
                .GroupBy(c => c.Name, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            if (schemas.Count == 0) return;

            var fixupsBySection = new Dictionary<int, (Dictionary<int, int> Local, Dictionary<int, (int Section, int Offset)> Global)>();
            foreach (var group in target.LocalFixups.GroupBy(f => f.SourceSectionIndex))
            {
                if (!fixupsBySection.TryGetValue(group.Key, out var maps))
                    maps = (new Dictionary<int, int>(), new Dictionary<int, (int, int)>());
                foreach (var f in group)
                    if (f.SourceOffset <= int.MaxValue && f.TargetOffset <= int.MaxValue)
                        maps.Local[(int)f.SourceOffset] = (int)f.TargetOffset;
                fixupsBySection[group.Key] = maps;
            }
            foreach (var group in target.GlobalFixups.GroupBy(f => f.SourceSectionIndex))
            {
                if (!fixupsBySection.TryGetValue(group.Key, out var maps))
                    maps = (new Dictionary<int, int>(), new Dictionary<int, (int, int)>());
                foreach (var f in group)
                    if (f.SourceOffset <= int.MaxValue && f.TargetOffset <= int.MaxValue)
                        maps.Global[(int)f.SourceOffset] = (f.TargetSectionIndex, (int)f.TargetOffset);
                fixupsBySection[group.Key] = maps;
            }

            var objectClasses = target.VirtualObjects
                .GroupBy(o => (o.SectionIndex, o.ObjectOffset))
                .ToDictionary(g => g.Key, g => g.First().ClassName);
            var objectOffsetsBySection = BuildVirtualObjectOffsetsBySection(target.VirtualObjects);
            var enumSchemas = target.EnumSchemas
                .Where(e => e.ObjectOffset >= 0)
                .GroupBy(e => e.ObjectOffset)
                .ToDictionary(g => g.Key, g => g.First());
            int typeSectionIndex = packfile.Sections.FindIndex(s => s.Tag == "__types__");
            var classDescriptorNames = target.ClassSchemas
                .Where(s => s.Origin == "embedded __types__" && s.ObjectOffset >= 0 && typeSectionIndex >= 0)
                .GroupBy(s => (typeSectionIndex, (uint)s.ObjectOffset))
                .ToDictionary(g => g.Key, g => g.First().Name);

            foreach (var obj in target.VirtualObjects)
            {
                if (obj.SectionIndex < 0 || obj.SectionIndex >= packfile.Sections.Count ||
                    obj.ObjectOffset > int.MaxValue || string.IsNullOrWhiteSpace(obj.ClassName)) continue;
                var section = packfile.Sections[obj.SectionIndex];
                int sectionDataEnd = SafeAbsoluteEnd(section.AbsoluteDataStart, section.LocalFixupsOffset, bytes.Length);
                int objectOffset = (int)obj.ObjectOffset;
                int objectAbsolute = section.AbsoluteDataStart + objectOffset;
                if (objectAbsolute < section.AbsoluteDataStart || objectAbsolute >= sectionDataEnd) continue;
                int sectionPayloadEndOffset = Math.Max(0, sectionDataEnd - section.AbsoluteDataStart);
                int objectEndOffset = GetVirtualObjectEndOffset(objectOffsetsBySection, obj.SectionIndex,
                    objectOffset, sectionPayloadEndOffset);
                // An embedded hkClass objectSize is authoritative for the concrete class.
                // Otherwise the next virtual-object start is a conservative boundary. Never
                // decode a reflected field by reading into the following serialized object.
                if (schemas.TryGetValue(obj.ClassName, out var concreteSchema) && concreteSchema.ObjectSize > 0)
                {
                    long schemaEnd = (long)objectOffset + concreteSchema.ObjectSize;
                    if (schemaEnd > objectOffset)
                        objectEndOffset = Math.Min(objectEndOffset, (int)Math.Min(schemaEnd, int.MaxValue));
                }
                int objectDataEnd = SafeAbsoluteEnd(section.AbsoluteDataStart, objectEndOffset, bytes.Length);

                if (!fixupsBySection.TryGetValue(obj.SectionIndex, out var maps))
                    maps = (new Dictionary<int, int>(), new Dictionary<int, (int, int)>());

                obj.DecodedFields ??= new List<HkxJsonDecodedField>();
                foreach (var schema in GetSchemasForObject(obj.ClassName, schemas))
                {
                    foreach (var member in schema.Members.OrderBy(m => m.Offset).ThenBy(m => m.Index))
                    {
                        if (member.Offset < 0) continue;
                        var decoded = DecodeSchemaField(bytes, packfile, section, objectAbsolute, sectionDataEnd, objectDataEnd,
                            objectOffset + member.Offset, member, maps.Local, maps.Global, objectClasses,
                            classDescriptorNames, schemas, enumSchemas, schema.Name, 0);
                        if (decoded != null) obj.DecodedFields.Add(decoded);
                    }
                }
                obj.DecodedFields = obj.DecodedFields.OrderBy(f => f.Offset)
                    .ThenBy(f => f.DeclaringClass, StringComparer.Ordinal).ToList();
            }
        }

        private static List<HkxJsonClassSchema> GetSchemasForObject(
            string className, Dictionary<string, HkxJsonClassSchema> schemas)
        {
            var result = new List<HkxJsonClassSchema>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            void Add(string name)
            {
                if (string.IsNullOrWhiteSpace(name) || !seen.Add(name)) return;
                if (schemas.TryGetValue(name, out var schema))
                {
                    result.Add(schema);
                    if (!string.IsNullOrWhiteSpace(schema.ParentClassName)) Add(schema.ParentClassName);
                }
                if (KnownBaseClasses.TryGetValue(name, out var parents))
                    foreach (var parent in parents) Add(parent);
            }
            Add(className);
            return result;
        }

        private static HkxJsonDecodedField DecodeSchemaField(
            byte[] bytes, HkxPackfile packfile, HkxPackfile.Section section,
            int objectAbsolute, int sectionDataEnd, int objectDataEnd, int fieldOffset,
            HkxJsonClassMemberSchema member,
            Dictionary<int, int> local,
            Dictionary<int, (int Section, int Offset)> global,
            Dictionary<(int Section, uint Offset), string> objectClasses,
            Dictionary<(int Section, uint Offset), string> classDescriptorNames,
            Dictionary<string, HkxJsonClassSchema> schemas,
            Dictionary<int, HkxJsonEnumSchema> enumSchemas,
            string declaringClass, int depth)
        {
            int accessibleSectionEnd = Math.Min(sectionDataEnd, bytes.Length);
            int accessibleObjectEnd = objectDataEnd > objectAbsolute
                ? Math.Min(accessibleSectionEnd, objectDataEnd) : accessibleSectionEnd;
            long absoluteLong = (long)section.AbsoluteDataStart + fieldOffset;
            if (fieldOffset < 0 || absoluteLong < objectAbsolute || absoluteLong < section.AbsoluteDataStart ||
                absoluteLong >= accessibleSectionEnd) return null;
            int absolute = (int)absoluteLong;
            int valueType = GetMemberStorageTypeCode(member);
            int valueWidth = GetDecodedFieldStorageWidth(member, valueType, packfile.PointerSize);

            var field = new HkxJsonDecodedField
            {
                Name = member.Name, DeclaringClass = declaringClass, Offset = member.Offset,
                TypeCode = member.TypeCode, SubTypeCode = member.SubTypeCode,
                Type = member.Type, SubType = member.SubType
            };
            if (absoluteLong >= accessibleObjectEnd || (valueWidth > 0 && absoluteLong + valueWidth > accessibleObjectEnd))
            {
                field.ValueText = "not decoded; reflected member extends beyond its virtual-object boundary";
                string boundsCode = member.TypeCode == 22 || member.TypeCode == 23 || member.TypeCode == 26 || member.TypeCode == 27
                    ? "ARRAY_HEADER_OBJECT_BOUNDS" : "OBJECT_FIELD_BOUNDS";
                field.DecodeWarning = $"{boundsCode}: {member.Name} requires {valueWidth} byte(s) at section offset 0x{fieldOffset:X}, beyond object end 0x{accessibleObjectEnd - section.AbsoluteDataStart:X}.";
                return field;
            }
            if (member.TypeCode == 31 && valueType == 0)
            {
                field.ValueText = "unknown FLAGS storage subtype; raw section bytes retained";
                field.DecodeWarning = $"FLAGS_STORAGE_UNKNOWN: subtype code {member.SubTypeCode} does not identify a supported integer storage width.";
                return field;
            }
            int rawWidth = valueWidth;
            if (member.TypeCode == 22 || member.TypeCode == 23 || member.TypeCode == 27) rawWidth = 12;
            else if (member.TypeCode == 26) rawWidth = 8;
            else if (member.TypeCode == 14 || member.TypeCode == 15 || member.TypeCode == 16) rawWidth = 48;
            else if (member.TypeCode == 17 || member.TypeCode == 18) rawWidth = 64;
            else if (member.TypeCode == 25)
            {
                rawWidth = 16;
                if (!string.IsNullOrWhiteSpace(member.ClassReferenceName) && schemas.TryGetValue(member.ClassReferenceName, out var nestedSchema))
                    rawWidth = Math.Max(rawWidth, GetSchemaSize(nestedSchema));
            }
            rawWidth = Math.Min(Math.Max(rawWidth, 0), Math.Min(64, accessibleObjectEnd - absolute));
            field.RawBytesHex = rawWidth > 0 ? HexSlice(bytes, absolute, rawWidth) : "";
            string Number(double n) => n.ToString("R", CultureInfo.InvariantCulture);

            switch (valueType)
            {
                case 1: field.ValueText = bytes[absolute] == 0 ? "false" : "true"; break;
                case 2: case 3: field.ValueText = unchecked((sbyte)bytes[absolute]).ToString(CultureInfo.InvariantCulture); break;
                case 4: field.ValueText = bytes[absolute].ToString(CultureInfo.InvariantCulture); break;
                case 5: field.ValueText = unchecked((short)ReadU16(bytes, absolute, packfile.LittleEndian)).ToString(CultureInfo.InvariantCulture); break;
                case 6: field.ValueText = ReadU16(bytes, absolute, packfile.LittleEndian).ToString(CultureInfo.InvariantCulture); break;
                case 7: field.ValueText = ReadI32(bytes, absolute, packfile.LittleEndian).ToString(CultureInfo.InvariantCulture); break;
                case 8: field.ValueText = ReadU32(bytes, absolute, packfile.LittleEndian).ToString(CultureInfo.InvariantCulture); break;
                case 9: field.ValueText = unchecked((long)ReadU64(bytes, absolute, packfile.LittleEndian)).ToString(CultureInfo.InvariantCulture); break;
                case 10: field.ValueText = ReadU64(bytes, absolute, packfile.LittleEndian).ToString(CultureInfo.InvariantCulture); break;
                case 30:
                    // Havok ULONG is native-width (four bytes in the Home PS3 packfile profile).
                    field.ValueText = (packfile.PointerSize == 8
                        ? ReadU64(bytes, absolute, packfile.LittleEndian)
                        : ReadU32(bytes, absolute, packfile.LittleEndian)).ToString(CultureInfo.InvariantCulture);
                    break;
                case 11: field.ValueText = Number(ReadF32(bytes, absolute, packfile.LittleEndian)); break;
                case 12: case 13:
                    if ((long)absolute + 16 <= accessibleObjectEnd)
                    {
                        for (int i = 0; i < 4; i++) field.NumericValues.Add(ReadF32(bytes, absolute + i * 4, packfile.LittleEndian));
                        field.ValueText = "[" + string.Join(", ", field.NumericValues.Select(Number)) + "]";
                    }
                    break;
                case 20: case 21:
                    if (global.TryGetValue(fieldOffset, out var pointer))
                    {
                        field.TargetSectionIndex = pointer.Section; field.TargetOffset = pointer.Offset;
                        objectClasses.TryGetValue((pointer.Section, (uint)pointer.Offset), out string pointerClassName);
                        field.TargetClassName = pointerClassName;
                        field.ValueText = $"{field.TargetClassName ?? "object"} -> section {pointer.Section}, offset 0x{pointer.Offset:X}";
                    }
                    else field.ValueText = "null or unresolved pointer";
                    break;
                case 29:
                    if (local.TryGetValue(fieldOffset, out int stringOffset) && stringOffset >= 0)
                    {
                        long stringAbsoluteLong = (long)section.AbsoluteDataStart + stringOffset;
                        if (stringAbsoluteLong >= section.AbsoluteDataStart && stringAbsoluteLong < accessibleSectionEnd)
                        {
                            field.TargetOffset = stringOffset;
                            field.ValueText = ReadCString(bytes, (int)stringAbsoluteLong, accessibleSectionEnd);
                        }
                        else field.ValueText = "string target outside accessible section/file payload";
                    }
                    else field.ValueText = "null or unresolved string";
                    break;
                case 22: case 23: case 26: case 27:
                    DecodeArrayField(bytes, packfile, section, fieldOffset, sectionDataEnd, objectDataEnd, member,
                        local, global, objectClasses, classDescriptorNames, schemas, enumSchemas, field);
                    break;
                case 25:
                    field.ValueText = string.IsNullOrWhiteSpace(member.ClassReferenceName) ? "inline structure" : "inline " + member.ClassReferenceName;
                    if (depth < 2 && !string.IsNullOrWhiteSpace(member.ClassReferenceName) && schemas.ContainsKey(member.ClassReferenceName))
                    {
                        // Inline structs can themselves inherit fields (for example
                        // hkpLinkedCollidable extends hkpCollidable); include those layouts too.
                        foreach (var inlineSchema in GetSchemasForObject(member.ClassReferenceName, schemas))
                        {
                            foreach (var child in inlineSchema.Members)
                            {
                                var nested = DecodeSchemaField(bytes, packfile, section, objectAbsolute, sectionDataEnd, objectDataEnd,
                                    fieldOffset + child.Offset, child, local, global, objectClasses, classDescriptorNames, schemas,
                                    enumSchemas, inlineSchema.Name, depth + 1);
                                if (nested != null) field.Children.Add(nested);
                            }
                        }
                    }
                    break;
                case 28:
                    // hkVariant stores two independent pointer slots: the object and its
                    // hkClass descriptor. Some valid Home packfiles omit the descriptor
                    // fixup while retaining a valid object pointer. Keep partial evidence
                    // instead of discarding the object reference; RawBytesHex always keeps
                    // the original pointer pair bytes.
                    bool hasVariantObject = global.TryGetValue(fieldOffset, out var variantObject);
                    bool hasVariantClass = global.TryGetValue(fieldOffset + packfile.PointerSize, out var variantClass);
                    if (hasVariantObject || hasVariantClass)
                    {
                        string variantObjectClassName = null;
                        string variantDescriptorClassName = null;
                        string objectDetail = "null or unresolved";
                        string descriptorDetail = "null or unresolved";
                        if (hasVariantObject)
                        {
                            field.TargetSectionIndex = variantObject.Section;
                            field.TargetOffset = variantObject.Offset;
                            objectClasses.TryGetValue((variantObject.Section, (uint)variantObject.Offset), out variantObjectClassName);
                            objectDetail = $"{variantObjectClassName ?? "object"} -> section {variantObject.Section}, offset 0x{variantObject.Offset:X}";
                        }
                        if (hasVariantClass)
                        {
                            classDescriptorNames.TryGetValue((variantClass.Section, (uint)variantClass.Offset), out variantDescriptorClassName);
                            descriptorDetail = $"{variantDescriptorClassName ?? "unresolved"} -> section {variantClass.Section}, offset 0x{variantClass.Offset:X}";
                        }
                        field.TargetClassName = variantObjectClassName ?? variantDescriptorClassName;
                        field.ValueText = $"variant object {objectDetail}; class descriptor {descriptorDetail}";
                    }
                    else
                    {
                        field.ValueText = "variant object/class pointers null or unresolved; raw bytes retained";
                    }
                    break;
                case 14: case 15: case 16: case 17: case 18:
                    int floatCount = valueType == 14 || valueType == 15 || valueType == 16 ? 12 : 16;
                    if ((long)absolute + floatCount * 4 <= accessibleObjectEnd)
                        for (int i = 0; i < floatCount; i++) field.NumericValues.Add(ReadF32(bytes, absolute + i * 4, packfile.LittleEndian));
                    field.ValueText = $"{valueType} compound numeric values; {field.NumericValues.Count} components retained";
                    break;
                default: field.ValueText = "not decoded; raw bytes retained"; break;
            }
            if (member.TypeCode == 24 && member.EnumReferenceOffset >= 0 &&
                enumSchemas.TryGetValue(member.EnumReferenceOffset, out var enumSchema))
            {
                field.EnumName = enumSchema.Name;
                if (long.TryParse(field.ValueText, NumberStyles.Integer, CultureInfo.InvariantCulture, out long enumValue))
                {
                    var enumItem = enumSchema.Items.FirstOrDefault(item => item.Value == enumValue);
                    if (enumItem != null) field.EnumValueName = enumItem.Name;
                }
            }
            return field;
        }

        private static void DecodeArrayField(
            byte[] bytes, HkxPackfile packfile, HkxPackfile.Section section, int fieldOffset,
            int sectionDataEnd, int objectDataEnd, HkxJsonClassMemberSchema member,
            Dictionary<int, int> local,
            Dictionary<int, (int Section, int Offset)> global,
            Dictionary<(int Section, uint Offset), string> objectClasses,
            Dictionary<(int Section, uint Offset), string> classDescriptorNames,
            Dictionary<string, HkxJsonClassSchema> schemas,
            Dictionary<int, HkxJsonEnumSchema> enumSchemas,
            HkxJsonDecodedField field)
        {
            int arrayOffset = -1;
            int sectionIndex = packfile.Sections.IndexOf(section);
            int targetSectionIndex = sectionIndex;
            bool pointerResolved = false;
            bool crossSection = false;
            if (local.TryGetValue(fieldOffset, out int localTarget))
            {
                arrayOffset = localTarget;
                pointerResolved = true;
            }
            else if (global.TryGetValue(fieldOffset, out var globalTarget))
            {
                arrayOffset = globalTarget.Offset;
                targetSectionIndex = globalTarget.Section;
                pointerResolved = true;
                crossSection = globalTarget.Section != sectionIndex;
            }

            // The array count/capacity live in the owning object even when its data
            // pointer is unresolved or points into another section. Decode this header
            // first so Inspect does not hide useful count information on those paths.
            long absoluteFieldLong = (long)section.AbsoluteDataStart + fieldOffset;
            int headerSize = member.TypeCode == 26 ? 8 : 12;
            int accessibleObjectEnd = objectDataEnd > 0
                ? Math.Min(Math.Min(sectionDataEnd, bytes.Length), objectDataEnd)
                : Math.Min(sectionDataEnd, bytes.Length);
            if (fieldOffset < 0 || absoluteFieldLong < section.AbsoluteDataStart ||
                absoluteFieldLong + headerSize > sectionDataEnd || absoluteFieldLong + headerSize > bytes.Length)
            {
                field.DecodeWarning = $"ARRAY_HEADER_BOUNDS: {headerSize}-byte array header at section offset 0x{fieldOffset:X} extends beyond the section/file data payload.";
                return;
            }
            if (absoluteFieldLong + headerSize > accessibleObjectEnd)
            {
                field.DecodeWarning = $"ARRAY_HEADER_OBJECT_BOUNDS: {headerSize}-byte array header at section offset 0x{fieldOffset:X} extends beyond virtual-object end 0x{accessibleObjectEnd - section.AbsoluteDataStart:X}.";
                return;
            }
            int absoluteField = (int)absoluteFieldLong;
            uint count = ReadU32(bytes, absoluteField + 4, packfile.LittleEndian);
            uint capacityFlags = headerSize == 12 ? ReadU32(bytes, absoluteField + 8, packfile.LittleEndian) : 0;
            if (pointerResolved)
            {
                field.TargetSectionIndex = targetSectionIndex;
                field.TargetOffset = arrayOffset;
            }
            field.ElementCount = count;
            field.CapacityFlags = capacityFlags;
            string targetText = !pointerResolved ? "data pointer unresolved" :
                $"data section {targetSectionIndex}, offset 0x{arrayOffset:X}";
            field.ValueText = $"count {count}, {targetText}" + (headerSize == 8 ? "" : $", capacity/flags 0x{capacityFlags:X8}");
            if (count == 0) return;
            if (count > 100000)
            {
                field.ElementsTruncated = true;
                field.ElementsDecodedCount = 0;
                field.DecodeWarning = $"ARRAY_COUNT_LIMIT: declared count {count} exceeds the hard decode limit of 100000; no elements were expanded.";
                if (!pointerResolved) field.DecodeWarning += " ARRAY_POINTER_UNRESOLVED: the data pointer also has no local/global fixup.";
                return;
            }
            if (!pointerResolved)
            {
                field.DecodeWarning = "ARRAY_POINTER_UNRESOLVED: non-empty array has no local/global data-pointer fixup; count/capacity were read from its header.";
                return;
            }
            if (targetSectionIndex < 0 || targetSectionIndex >= packfile.Sections.Count)
            {
                field.DecodeWarning = $"ARRAY_TARGET_SECTION: Home array pointer resolves to invalid section index {targetSectionIndex}.";
                return;
            }
            if (crossSection)
            {
                field.DecodeWarning = $"ARRAY_CROSS_SECTION: array data is in section {targetSectionIndex}; count/capacity were read, but element expansion across sections is not supported.";
                return;
            }

            long arrayAbsoluteLong = (long)section.AbsoluteDataStart + arrayOffset;
            if (arrayOffset < 0 || arrayAbsoluteLong < section.AbsoluteDataStart || arrayAbsoluteLong >= sectionDataEnd || arrayAbsoluteLong >= bytes.Length)
            {
                field.DecodeWarning = $"ARRAY_DATA_BOUNDS: non-empty array data target 0x{arrayOffset:X} is outside the owning section/file payload.";
                return;
            }
            int arrayAbsolute = (int)arrayAbsoluteLong;
            int stride = HavokFieldWidth(member.SubTypeCode, packfile.PointerSize);
            string elementClass = member.ClassReferenceName;
            if (member.SubTypeCode == 25)
            {
                if (string.IsNullOrWhiteSpace(elementClass) || !schemas.TryGetValue(elementClass, out var childSchema))
                {
                    field.DecodeWarning = $"ARRAY_STRIDE_UNKNOWN: STRUCT array has no resolved class schema for {elementClass ?? "(none)"}; raw array bytes are retained.";
                    return;
                }
                if (childSchema.ObjectSize > 0)
                {
                    stride = childSchema.ObjectSize;
                }
                else if (TryGetVerifiedHomeStructArrayStride(elementClass, out int verifiedStride))
                {
                    stride = verifiedStride;
                }
                else
                {
                    int estimatedExtent = GetSchemaSize(childSchema);
                    field.DecodeWarning = $"ARRAY_STRIDE_UNVERIFIED: {elementClass} has no authoritative ObjectSize; the maximum member extent suggests {estimatedExtent} byte(s), but tail padding/alignment are unverified, so elements were not expanded.";
                    return;
                }
            }
            if (member.SubTypeCode == 20 || member.SubTypeCode == 21) stride = packfile.PointerSize;
            if (stride <= 0 || stride > 256)
            {
                field.DecodeWarning = $"ARRAY_STRIDE_UNKNOWN: cannot establish a safe element stride for subtype {member.SubTypeCode} ({member.SubType ?? "unknown"}) and class reference {elementClass ?? "(none)"}.";
                return;
            }

            int accessibleSectionEnd = Math.Min(sectionDataEnd, bytes.Length);
            int available = Math.Max(0, (accessibleSectionEnd - arrayAbsolute) / stride);
            int sampleCount = (int)Math.Min(Math.Min(count, (uint)available), (uint)MaxDecodedArrayElements);
            field.ElementsDecodedCount = sampleCount;
            field.ElementsTruncated = sampleCount < count;
            if (available < count)
                field.DecodeWarning = $"ARRAY_DATA_TRUNCATED: section payload fits only {available} of {count} declared elements at stride {stride}; remaining elements were not read.";
            else if (sampleCount < count)
                field.DecodeWarning = $"ARRAY_SAMPLE_LIMIT: decoded {sampleCount} of {count} elements because the inspection sample limit is {MaxDecodedArrayElements}; remaining bytes stay available in the raw section.";
            for (int i = 0; i < sampleCount; i++)
            {
                int itemOffset = arrayOffset + i * stride;
                int itemAbsolute = section.AbsoluteDataStart + itemOffset;
                var item = new HkxJsonArrayElement { Index = i, Offset = itemOffset };
                if (member.SubTypeCode == 25 && !string.IsNullOrWhiteSpace(elementClass) && schemas.TryGetValue(elementClass, out var structSchema))
                {
                    item.ClassName = elementClass;
                    item.RawBytesHex = HexSlice(bytes, itemAbsolute, Math.Min(stride, 64));
                    foreach (var elementSchema in GetSchemasForObject(elementClass, schemas))
                    {
                        foreach (var child in elementSchema.Members)
                        {
                            var nested = DecodeSchemaField(bytes, packfile, section, itemAbsolute, sectionDataEnd,
                                itemAbsolute + stride, itemOffset + child.Offset, child, local, global,
                                objectClasses, classDescriptorNames, schemas, enumSchemas, elementSchema.Name, 1);
                            if (nested != null) item.Fields.Add(nested);
                        }
                    }
                }
                else if (member.SubTypeCode == 20 || member.SubTypeCode == 21)
                {
                    if (global.TryGetValue(itemOffset, out var target))
                    {
                        item.TargetSectionIndex = target.Section; item.TargetOffset = target.Offset;
                        objectClasses.TryGetValue((target.Section, (uint)target.Offset), out string targetClassName);
                        item.TargetClassName = targetClassName;
                        item.ValueText = $"{item.TargetClassName ?? "object"} -> section {target.Section}, offset 0x{target.Offset:X}";
                    }
                    item.RawBytesHex = HexSlice(bytes, itemAbsolute, stride);
                }
                else if (member.SubTypeCode == 12 || member.SubTypeCode == 13)
                {
                    for (int k = 0; k < 4; k++) item.NumericValues.Add(ReadF32(bytes, itemAbsolute + k * 4, packfile.LittleEndian));
                    item.ValueText = "[" + string.Join(", ", item.NumericValues.Select(v => v.ToString("R", CultureInfo.InvariantCulture))) + "]";
                }
                else
                {
                    switch (member.SubTypeCode)
                    {
                        case 1: item.ValueText = bytes[itemAbsolute] == 0 ? "false" : "true"; break;
                        case 2: case 3: item.ValueText = unchecked((sbyte)bytes[itemAbsolute]).ToString(CultureInfo.InvariantCulture); break;
                        case 4: item.ValueText = bytes[itemAbsolute].ToString(CultureInfo.InvariantCulture); break;
                        case 5: item.ValueText = unchecked((short)ReadU16(bytes, itemAbsolute, packfile.LittleEndian)).ToString(CultureInfo.InvariantCulture); break;
                        case 6: item.ValueText = ReadU16(bytes, itemAbsolute, packfile.LittleEndian).ToString(CultureInfo.InvariantCulture); break;
                        case 7: item.ValueText = ReadI32(bytes, itemAbsolute, packfile.LittleEndian).ToString(CultureInfo.InvariantCulture); break;
                        case 8: case 31: item.ValueText = ReadU32(bytes, itemAbsolute, packfile.LittleEndian).ToString(CultureInfo.InvariantCulture); break;
                        case 9: item.ValueText = unchecked((long)ReadU64(bytes, itemAbsolute, packfile.LittleEndian)).ToString(CultureInfo.InvariantCulture); break;
                        case 10: item.ValueText = ReadU64(bytes, itemAbsolute, packfile.LittleEndian).ToString(CultureInfo.InvariantCulture); break;
                        case 11: item.ValueText = ReadF32(bytes, itemAbsolute, packfile.LittleEndian).ToString("R", CultureInfo.InvariantCulture); break;
                        case 24:
                            item.ValueText = ReadI32(bytes, itemAbsolute, packfile.LittleEndian).ToString(CultureInfo.InvariantCulture);
                            if (member.EnumReferenceOffset >= 0 && enumSchemas.TryGetValue(member.EnumReferenceOffset, out var itemEnum))
                            {
                                item.EnumName = itemEnum.Name;
                                if (long.TryParse(item.ValueText, NumberStyles.Integer, CultureInfo.InvariantCulture, out long itemEnumValue))
                                    item.EnumValueName = itemEnum.Items.FirstOrDefault(e => e.Value == itemEnumValue)?.Name;
                            }
                            break;
                        default:
                            if (stride == 4) item.ValueText = ReadU32(bytes, itemAbsolute, packfile.LittleEndian).ToString(CultureInfo.InvariantCulture);
                            else item.RawBytesHex = HexSlice(bytes, itemAbsolute, Math.Min(stride, 64));
                            break;
                    }
                }
                field.Elements.Add(item);
            }
        }

        // These are the only Home struct-array sizes allowed without an ObjectSize from
        // embedded __types__ hkClass reflection. Both sizes are corroborated by the 101-file
        // Home corpus: hkxEnvironment_Variable is 8 bytes (17 environments, 165 records and
        // 330 resolved name/value CSTRING fixups); hkpListShape_ChildInfo is 16 bytes (7 list
        // shapes, 34 records and all child-shape references resolve).
        private static bool TryGetVerifiedHomeStructArrayStride(string className, out int stride)
        {
            if (string.Equals(className, "hkxEnvironment_Variable", StringComparison.Ordinal))
            {
                stride = 8;
                return true;
            }
            if (string.Equals(className, "hkpListShape_ChildInfo", StringComparison.Ordinal))
            {
                stride = 16;
                return true;
            }
            stride = 0;
            return false;
        }

        private static int GetDecodedFieldStorageWidth(HkxJsonClassMemberSchema member, int storageTypeCode, int pointerSize)
        {
            if (member == null) return HavokFieldWidth(storageTypeCode, pointerSize);
            switch (member.TypeCode)
            {
                case 14: case 15: case 16: return 48;
                case 17: case 18: return 64;
                case 25:
                    // The inline struct's individual members are checked recursively. A
                    // schema class reference is not itself a pointer-sized serialized field.
                    return 1;
                default: return HavokFieldWidth(storageTypeCode, pointerSize);
            }
        }

        private static int GetMemberStorageTypeCode(HkxJsonClassMemberSchema member)
        {
            if (member == null) return 0;
            if (member.TypeCode == 24) return member.SubTypeCode; // ENUM storage type
            if (member.TypeCode == 31)
            {
                // Home FLAGS uses its reflected subtype to select the actual integer width
                // (for example hkClassMember.flags is UINT16, while hkClass.flags is UINT32).
                return member.SubTypeCode >= 2 && member.SubTypeCode <= 10 ? member.SubTypeCode : 0;
            }
            return member.TypeCode;
        }

        private static int GetSchemaSize(HkxJsonClassSchema schema)
        {
            if (schema == null) return 0;
            if (schema.ObjectSize > 0) return schema.ObjectSize;
            int max = 0;
            foreach (var member in schema.Members)
            {
                int type = GetMemberStorageTypeCode(member);
                int width = HavokFieldWidth(type, 4);
                if (member.TypeCode == 22 || member.TypeCode == 23 || member.TypeCode == 27) width = 12;
                else if (member.TypeCode == 26) width = 8;
                else if (member.TypeCode == 17 || member.TypeCode == 18) width = 64;
                else if (member.TypeCode == 25) width = 4;
                if (width <= 0) width = 4;
                max = Math.Max(max, member.Offset + width);
            }
            return max;
        }

        private static int HavokFieldWidth(int typeCode, int pointerSize)
        {
            switch (typeCode)
            {
                case 1: case 2: case 3: case 4: return 1;
                case 5: case 6: return 2;
                case 7: case 8: case 11: case 19: case 24: case 31: return 4;
                case 9: case 10: return 8;
                case 12: case 13: return 16;
                case 20: case 21: case 29: return pointerSize;
                case 22: case 23: case 27: return 12;
                case 26: return 8;
                case 28: return pointerSize * 2;
                case 30: return pointerSize;
                default: return 0;
            }
        }

        private static float ReadF32(byte[] bytes, int offset, bool littleEndian)
        {
            if (offset < 0 || offset > bytes.Length - 4) return 0;
            return BitConverter.Int32BitsToSingle(unchecked((int)ReadU32(bytes, offset, littleEndian)));
        }

        private static ulong ReadU64(byte[] bytes, int offset, bool littleEndian)
        {
            if (offset < 0 || offset > bytes.Length - 8) return 0;
            return littleEndian
                ? ((ulong)ReadU32(bytes, offset + 4, true) << 32) | ReadU32(bytes, offset, true)
                : ((ulong)ReadU32(bytes, offset, false) << 32) | ReadU32(bytes, offset + 4, false);
        }

        /// <summary>
        /// Decode the common Havok root-level container, environment strings, scene string references,
        /// and physics-system/body arrays using the known Havok 5 packfile layouts.
        /// </summary>
        private static void PopulateKnownContainerObjects(byte[] bytes, HkxPackfile packfile, HkxCollisionDocument document)
        {
            int dataIndex = packfile.Sections.FindIndex(s => string.Equals(s.Tag, "__data__", StringComparison.Ordinal));
            if (dataIndex < 0) return;
            var dataSection = packfile.Sections[dataIndex];
            int dataStart = dataSection.AbsoluteDataStart;
            int dataEnd = SafeAbsoluteEnd(dataStart, dataSection.EndOffset, bytes.Length);

            var local = document.Packfile.LocalFixups
                .Where(f => f.SourceSectionIndex == dataIndex && f.SourceOffset <= int.MaxValue && f.TargetOffset <= int.MaxValue)
                .ToDictionary(f => (int)f.SourceOffset, f => (int)f.TargetOffset);
            var global = document.Packfile.GlobalFixups
                .Where(f => f.SourceSectionIndex == dataIndex && f.SourceOffset <= int.MaxValue && f.TargetOffset <= int.MaxValue)
                .ToDictionary(f => (int)f.SourceOffset, f => (int)f.TargetOffset);
            var classByObject = document.Packfile.VirtualObjects
                .Where(o => o.SectionIndex == dataIndex && o.ObjectOffset <= int.MaxValue)
                .GroupBy(o => (int)o.ObjectOffset)
                .ToDictionary(g => g.Key, g => g.First().ClassName);
            // A list shape expands one rigid body into several leaf bodies, so offsets are intentionally repeated.
            // Physics-system references name the hkpRigidBody object itself, not an individual semantic leaf
            // (for example, the object name is "Collision" while its list-shape leaves are "Collision/0" etc.).
            // Prefer the decoded hkpWorldObject.name CSTRING from the actual rigid-body object. Falling back to
            // a leaf name with its exact ChildPath suffix removed keeps references stable when that CSTRING is
            // unavailable in a partially decoded file.
            var rigidBodyObjectNames = document.Packfile.VirtualObjects
                .Where(o => o.SectionIndex == dataIndex && o.ClassName == "hkpRigidBody")
                .GroupBy(o => (int)o.ObjectOffset)
                .ToDictionary(g => g.Key, g => g.SelectMany(o => o.DecodedFields ?? new List<HkxJsonDecodedField>())
                    .FirstOrDefault(f => f.Name == "name" && f.DeclaringClass == "hkpWorldObject" && f.TypeCode == 29)?.ValueText);
            var bodyByOffset = document.Bodies.GroupBy(b => b.HavokBodyOffset)
                .ToDictionary(g => g.Key, g =>
                {
                    if (rigidBodyObjectNames.TryGetValue(g.Key, out string objectName) &&
                        !string.IsNullOrWhiteSpace(objectName) && objectName != "null or unresolved string")
                        return objectName;
                    var first = g.OrderBy(b => b.Index).First();
                    string leafName = first.Name ?? "";
                    string childPath = first.ChildPath ?? "";
                    string suffix = childPath.Length == 0 ? "" : "/" + childPath;
                    return suffix.Length > 0 && leafName.EndsWith(suffix, StringComparison.Ordinal)
                        ? leafName.Substring(0, leafName.Length - suffix.Length) : leafName;
                });

            string ReadDataString(int relativeOffset)
            {
                if (relativeOffset < 0 || dataStart + relativeOffset >= dataEnd) return null;
                string value = ReadCString(bytes, dataStart + relativeOffset, dataEnd);
                if (value.Length == 0) return null;
                int printable = 0;
                foreach (char c in value)
                    if ((c >= 0x20 && c <= 0x7E) || c == '\t' || c == '\r' || c == '\n') printable++;
                // Known string pointers can contain line breaks and occasional embedded control bytes
                // (for example exporter info strings), so allow a small amount of non-printable data.
                if (printable / (double)value.Length < 0.80) return null;
                return value;
            }

            // Root object and its named variants.
            if (packfile.ContentsSectionIndex == dataIndex)
            {
                int rootOffset = packfile.ContentsSectionOffset;
                uint variantCount = ReadU32(bytes, dataStart + rootOffset + 4, packfile.LittleEndian);
                var root = new HkxJsonRootContainer
                {
                    ObjectOffset = rootOffset,
                    NamedVariantCount = variantCount
                };
                if (local.TryGetValue(rootOffset, out int variantArray) && variantCount <= 10000)
                {
                    root.NamedVariantArrayOffset = variantArray;
                    for (int i = 0; i < (int)variantCount; i++)
                    {
                        int entry = variantArray + i * 16;
                        string name = local.TryGetValue(entry, out int nameOffset) ? ReadDataString(nameOffset) : null;
                        string className = local.TryGetValue(entry + 4, out int classOffset) ? ReadDataString(classOffset) : null;
                        int objectOffset = global.TryGetValue(entry + 8, out int objectTarget) ? objectTarget : -1;
                        classByObject.TryGetValue(objectOffset, out string objectClass);
                        root.NamedVariants.Add(new HkxJsonNamedVariant
                        {
                            Index = i,
                            Name = name,
                            ClassName = className,
                            ObjectOffset = objectOffset,
                            ObjectClassName = objectClass
                        });
                    }
                }
                document.RootContainer = root;
            }

            // hkxEnvironment.variables is a contiguous array of name/value string pointers.
            foreach (var obj in document.Packfile.VirtualObjects.Where(o => o.SectionIndex == dataIndex && o.ClassName == "hkxEnvironment"))
            {
                int envOffset = (int)obj.ObjectOffset;
                uint count = ReadU32(bytes, dataStart + envOffset + 4, packfile.LittleEndian);
                var environment = new HkxJsonEnvironment
                {
                    ObjectOffset = envOffset,
                    VariableCount = count,
                    CapacityFlags = ReadU32(bytes, dataStart + envOffset + 8, packfile.LittleEndian)
                };
                if (local.TryGetValue(envOffset, out int arrayOffset) && count <= 10000)
                {
                    environment.VariableArrayOffset = arrayOffset;
                    for (int i = 0; i < (int)count; i++)
                    {
                        int entry = arrayOffset + i * 8;
                        bool hasName = local.TryGetValue(entry, out int nameOffset);
                        bool hasValue = local.TryGetValue(entry + 4, out int valueOffset);
                        environment.Variables.Add(new HkxJsonEnvironmentVariable
                        {
                            Index = i,
                            NameOffset = hasName ? nameOffset : -1,
                            ValueOffset = hasValue ? valueOffset : -1,
                            Name = hasName ? ReadDataString(nameOffset) : null,
                            Value = hasValue ? ReadDataString(valueOffset) : null
                        });
                    }
                }
                document.Environments.Add(environment);
            }

            // Scene object string pointers are retained as labelled source-field offsets.
            foreach (var obj in document.Packfile.VirtualObjects.Where(o => o.SectionIndex == dataIndex && o.ClassName == "hkxScene"))
            {
                int sceneOffset = (int)obj.ObjectOffset;
                var scene = new HkxJsonScene { ObjectOffset = sceneOffset };
                foreach (var fixup in document.Packfile.LocalFixups.Where(f =>
                    f.SourceSectionIndex == dataIndex && f.SourceOffset >= sceneOffset && f.SourceOffset < sceneOffset + 0x100))
                {
                    if (fixup.SourceOffset > int.MaxValue || fixup.TargetOffset > int.MaxValue) continue;
                    string value = ReadDataString((int)fixup.TargetOffset);
                    if (value == null) continue;
                    scene.StringReferences.Add(new HkxJsonStringReference
                    {
                        FieldOffset = (int)fixup.SourceOffset - sceneOffset,
                        TargetOffset = (int)fixup.TargetOffset,
                        Value = value
                    });
                }
                document.Scenes.Add(scene);
            }

            // hkpPhysicsData.systems[] -> hkpPhysicsSystem.rigidBodies[].
            foreach (var obj in document.Packfile.VirtualObjects.Where(o => o.SectionIndex == dataIndex && o.ClassName == "hkpPhysicsData"))
            {
                int physicsOffset = (int)obj.ObjectOffset;
                uint count = ReadU32(bytes, dataStart + physicsOffset + 0x10, packfile.LittleEndian);
                var physics = new HkxJsonPhysicsData { ObjectOffset = physicsOffset, SystemCount = count };
                if (local.TryGetValue(physicsOffset + 0x0C, out int systemsOffset) && count <= 10000)
                {
                    physics.SystemArrayOffset = systemsOffset;
                    for (int i = 0; i < (int)count; i++)
                    {
                        if (!global.TryGetValue(systemsOffset + i * 4, out int systemOffset)) continue;
                        var system = new HkxJsonPhysicsSystem
                        {
                            ObjectOffset = systemOffset,
                            Name = local.TryGetValue(systemOffset + 0x38, out int systemNameOffset) ? ReadDataString(systemNameOffset) : null,
                            BodyCount = ReadU32(bytes, dataStart + systemOffset + 0x0C, packfile.LittleEndian),
                            BodyCapacityFlags = ReadU32(bytes, dataStart + systemOffset + 0x10, packfile.LittleEndian)
                        };
                        if (local.TryGetValue(systemOffset + 0x08, out int rigidBodiesOffset) && system.BodyCount <= 1000000)
                        {
                            system.BodyArrayOffset = rigidBodiesOffset;
                            for (int j = 0; j < (int)system.BodyCount; j++)
                            {
                                if (!global.TryGetValue(rigidBodiesOffset + j * 4, out int bodyOffset)) continue;
                                bodyByOffset.TryGetValue(bodyOffset, out string bodyName);
                                system.RigidBodies.Add(new HkxJsonPhysicsBodyReference
                                {
                                    Index = j,
                                    ObjectOffset = bodyOffset,
                                    Name = bodyName,
                                    ClassName = classByObject.TryGetValue(bodyOffset, out string bodyClass) ? bodyClass : null
                                });
                            }
                        }
                        physics.Systems.Add(system);
                    }
                }
                document.PhysicsData.Add(physics);
            }
        }

        private static int SafeAbsoluteEnd(int start, int relativeEnd, int dataLength)
        {
            long end = (long)start + relativeEnd;
            return (int)Math.Max(Math.Min(end, dataLength), Math.Min(start, dataLength));
        }

        private static uint ReadU32(byte[] bytes, int offset, bool littleEndian)
        {
            if (offset < 0 || offset > bytes.Length - 4) return 0;
            if (littleEndian)
                return (uint)(bytes[offset] | (bytes[offset + 1] << 8) | (bytes[offset + 2] << 16) | (bytes[offset + 3] << 24));
            return (uint)((bytes[offset] << 24) | (bytes[offset + 1] << 16) | (bytes[offset + 2] << 8) | bytes[offset + 3]);
        }

        private static int ReadI32(byte[] bytes, int offset, bool littleEndian) =>
            unchecked((int)ReadU32(bytes, offset, littleEndian));

        private static ushort ReadU16(byte[] bytes, int offset, bool littleEndian)
        {
            if (offset < 0 || offset > bytes.Length - 2) return 0;
            return littleEndian
                ? (ushort)(bytes[offset] | (bytes[offset + 1] << 8))
                : (ushort)((bytes[offset] << 8) | bytes[offset + 1]);
        }

        private static short ReadI16(byte[] bytes, int offset, bool littleEndian) =>
            unchecked((short)ReadU16(bytes, offset, littleEndian));

        private static string ReadCString(byte[] bytes, int offset, int absoluteEnd)
        {
            if (offset < 0 || offset >= bytes.Length || offset >= absoluteEnd) return "";
            int end = offset;
            int limit = Math.Min(bytes.Length, absoluteEnd);
            while (end < limit && bytes[end] != 0) end++;
            return Encoding.ASCII.GetString(bytes, offset, end - offset);
        }

        private static string HexSlice(byte[] bytes, int offset, int length)
        {
            if (bytes == null || offset < 0 || length <= 0 || offset >= bytes.Length) return "";
            int safeLength = Math.Min(length, bytes.Length - offset);
            return Convert.ToHexString(bytes.AsSpan(offset, safeLength));
        }

        private static HkxJsonBody ToJsonBody(HkxBody body, int index, byte[] sourceBytes, int dataSectionStart)
        {
            var vertices = body.Verts ?? Array.Empty<Vec3>();
            var localVertices = body.LocalVerts ?? Array.Empty<Vec3>();
            var triangles = body.Kind == "mesh" || body.Kind == "sphere" || body.Kind == "triangle"
                ? (body.Tris ?? Array.Empty<(int, int, int)>()).Select(t => new[] { t.Item1, t.Item2, t.Item3 }).ToList()
                : body.SurfaceTriangles().Select(t => new[] { t.Item1, t.Item2, t.Item3 }).ToList();

            HkxJsonBounds bounds = null;
            if (vertices.Length > 0)
            {
                bounds = new HkxJsonBounds
                {
                    Min = new HkxJsonVector3(vertices.Min(v => v.X), vertices.Min(v => v.Y), vertices.Min(v => v.Z)),
                    Max = new HkxJsonVector3(vertices.Max(v => v.X), vertices.Max(v => v.Y), vertices.Max(v => v.Z))
                };
            }

            var rotation = body.RotationMatrix ?? Array.Empty<double>();
            if (rotation.Length != 9) rotation = new[] { 1d, 0, 0, 0, 1, 0, 0, 0, 1 };

            return new HkxJsonBody
            {
                Index = index,
                Name = body.Name,
                Kind = body.Kind,
                HavokBodyOffset = body.HavokBodyOffset,
                HavokShapeOffset = body.HavokShapeOffset,
                HavokChildShapeOffset = body.HavokChildShapeOffset,
                HavokMoppCodeOffset = body.HavokMoppCodeOffset,
                HavokMoppCodeDataOffset = body.HavokMoppCodeDataOffset,
                HavokMoppCodeByteLength = body.HavokMoppCodeByteLength,
                HavokMoppCodeCapacityFlags = body.HavokMoppCodeCapacityFlags,
                HavokVerticesDataOffset = body.HavokVerticesDataOffset,
                HavokPlanesDataOffset = body.HavokPlanesDataOffset,
                HavokMeshVerticesDataOffset = body.HavokMeshVerticesDataOffset,
                HavokMeshTrianglesDataOffset = body.HavokMeshTrianglesDataOffset,
                HavokMeshMaterialIndicesDataOffset = body.HavokMeshMaterialIndicesDataOffset,
                ChildPath = body.ChildPath,
                ShapeChain = (body.ShapeChain ?? new List<HkxShapeChainNode>()).Select(n => new HkxJsonShapeChainNode
                {
                    ClassName = n.ClassName,
                    ObjectOffset = n.ObjectOffset,
                    ChildIndex = n.ChildIndex,
                    CollisionFilterInfo = n.CollisionFilterInfo,
                    ChildShapeSize = n.ChildShapeSize,
                    NumChildShapes = n.NumChildShapes,
                    Translation = ToJsonVector(n.Translation),
                    TransformComponents = (n.TransformComponents ?? Array.Empty<double>()).ToList()
                }).ToList(),
                MoppCodeHeaderValues = (body.MoppCodeHeaderValues ?? Array.Empty<double>()).ToList(),
                // The exact bytes are already present once in packfile.sections[].rawBytesHex.
                // Keep decoded MOPP code as a convenient semantic field, but avoid duplicating
                // rigid-body/shape headers in every leaf-body record (list shapes share them).
                MoppCodeHeaderRawBytesHex = null,
                MoppCodeBytesHex = HexSlice(sourceBytes, dataSectionStart + body.HavokMoppCodeDataOffset, body.HavokMoppCodeByteLength),
                BodyRawBytesHex = null,
                ShapeRawBytesHex = null,
                ChildShapeRawHeaderHex = null,
                Shape = new HkxJsonShape
                {
                    Type = body.ShapeType,
                    ChildType = body.ChildShapeType,
                    LocalAabbHalfExtents = body.Kind == "convex" && body.ShapeType != "hkpBoxShape" ? ToJsonVector(body.ShapeLocalAabbHalfExtents) : null,
                    LocalAabbCenter = body.Kind == "convex" && body.ShapeType != "hkpBoxShape" ? ToJsonVector(body.ShapeLocalAabbCenter) : null,
                    ConvexRadius = body.Kind == "convex" && body.ShapeType != "hkpBoxShape" ? (double?)body.ShapeConvexRadius : null,
                    BoxHalfExtents = body.ShapeType == "hkpBoxShape" ? ToJsonVector(body.BoxHalfExtents) : null,
                    SphereRadius = body.ShapeType == "hkpSphereShape" ? (double?)body.SphereRadius : null,
                    CapsuleRadius = body.ShapeType == "hkpCapsuleShape" ? (double?)body.CapsuleRadius : null,
                    CapsuleVertexA = body.ShapeType == "hkpCapsuleShape" ? ToJsonVector(body.CapsuleVertexA) : null,
                    CapsuleVertexB = body.ShapeType == "hkpCapsuleShape" ? ToJsonVector(body.CapsuleVertexB) : null,
                    TriangleRadius = body.ShapeType == "hkpTriangleShape" ? (double?)body.TriangleRadius : null,
                    TriangleVertexA = body.ShapeType == "hkpTriangleShape" ? ToJsonVector(body.TriangleVertexA) : null,
                    TriangleVertexB = body.ShapeType == "hkpTriangleShape" ? ToJsonVector(body.TriangleVertexB) : null,
                    TriangleVertexC = body.ShapeType == "hkpTriangleShape" ? ToJsonVector(body.TriangleVertexC) : null,
                    TriangleWeldingInfo = body.ShapeType == "hkpTriangleShape" ? (ushort?)body.TriangleWeldingInfo : null,
                    TriangleWeldingType = body.ShapeType == "hkpTriangleShape" ? (byte?)body.TriangleWeldingType : null,
                    TriangleIsExtruded = body.ShapeType == "hkpTriangleShape" ? (byte?)body.TriangleIsExtruded : null,
                    TriangleExtrusion = body.ShapeType == "hkpTriangleShape" ? ToJsonVector(body.TriangleExtrusion) : null,
                    CylinderConvexRadius = body.ShapeType == "hkpCylinderShape" ? (double?)body.CylinderConvexRadius : null,
                    CylinderRadius = body.ShapeType == "hkpCylinderShape" ? (double?)body.CylinderRadius : null,
                    CylinderBaseRadiusFactorForHeightFieldCollisions = body.ShapeType == "hkpCylinderShape" ? (double?)body.CylinderBaseRadiusFactorForHeightFieldCollisions : null,
                    CylinderVertexA = body.ShapeType == "hkpCylinderShape" ? ToJsonVector(body.CylinderVertexA) : null,
                    CylinderVertexB = body.ShapeType == "hkpCylinderShape" ? ToJsonVector(body.CylinderVertexB) : null,
                    CylinderPerpendicular1 = body.ShapeType == "hkpCylinderShape" ? ToJsonVector(body.CylinderPerpendicular1) : null,
                    CylinderPerpendicular2 = body.ShapeType == "hkpCylinderShape" ? ToJsonVector(body.CylinderPerpendicular2) : null,
                    PlaneNormal = body.ShapeType == "hkpPlaneShape" ? ToJsonVector(body.PlaneNormal) : null,
                    PlaneDistance = body.ShapeType == "hkpPlaneShape" ? (double?)body.PlaneDistance : null,
                    PlaneAabbCenter = body.ShapeType == "hkpPlaneShape" ? ToJsonVector(body.PlaneAabbCenter) : null,
                    PlaneAabbHalfExtents = body.ShapeType == "hkpPlaneShape" ? ToJsonVector(body.PlaneAabbHalfExtents) : null,
                    MultiSphereCount = body.ShapeType == "hkpMultiSphereShape" ? (int?)body.MultiSphereComponents.Length : null,
                    MultiSpheres = body.ShapeType == "hkpMultiSphereShape"
                        ? body.MultiSphereComponents.Select(s => new HkxJsonMultiSphereComponent
                        {
                            Center = ToJsonVector(s.Center), Radius = s.Radius
                        }).ToList()
                        : null,
                    VertexBlockCount = body.ShapeVertexBlockCount,
                    VertexCapacityFlags = body.ShapeVertexCapacityFlags,
                    VertexCount = body.ShapeVertexCount,
                    PlaneCount = body.ShapePlaneCount,
                    PlaneCapacityFlags = body.ShapePlaneCapacityFlags,
                    MeshVertexCount = body.MeshVertexCount,
                    MeshTriangleCount = body.MeshTriangleCount,
                    MeshMaterialIndexCount = body.MeshMaterialIndexCount
                },
                RigidBody = new HkxJsonRigidBodyProperties
                {
                    AllowedPenetrationDepth = body.RigidBody.AllowedPenetrationDepth,
                    MaterialResponseType = body.RigidBody.MaterialResponseType,
                    Friction = body.RigidBody.Friction,
                    Restitution = body.RigidBody.Restitution,
                    CollidableFlags0x28 = body.RigidBody.CollidableFlags0x28,
                    CollidableFlags0x30 = body.RigidBody.CollidableFlags0x30,
                    BroadPhaseHandle = body.RigidBody.BroadPhaseHandle,
                    ObjectRadius = body.RigidBody.ObjectRadius,
                    MotionProperty = body.RigidBody.MotionProperty,
                    MotionTypeQualityFlags = body.RigidBody.MotionTypeQualityFlags,
                    TranslationW = body.RigidBody.TranslationW,
                    RotationColumn0 = body.RigidBody.RotationColumn0.ToList(),
                    RotationColumn1 = body.RigidBody.RotationColumn1.ToList(),
                    RotationColumn2 = body.RigidBody.RotationColumn2.ToList(),
                    SweptTransformCenter0 = body.RigidBody.SweptTransformCenter0.ToList(),
                    SweptTransformCenter1 = body.RigidBody.SweptTransformCenter1.ToList(),
                    SweptTransformRotation0 = body.RigidBody.SweptTransformRotation0.ToList(),
                    SweptTransformRotation1 = body.RigidBody.SweptTransformRotation1.ToList()
                },
                MeshVertexW = (body.MeshVertexW ?? Array.Empty<double>()).ToList(),
                MeshTriangleTrailingData = (body.MeshTriangleTrailingData ?? Array.Empty<int>()).ToList(),
                MeshMaterialIndices = (body.MeshMaterialIndices ?? Array.Empty<byte>()).Select(value => (int)value).ToList(),
                TriangleData = body.Kind == "mesh"
                    ? "Stored triangle indices read from the HKX."
                    : body.Kind == "sphere"
                        ? "Preview-only triangle tessellation derived from shape.sphereRadius; the HKX stores only the sphere radius, not these vertices or triangles."
                        : body.Kind == "multiSphere"
                            ? "Preview-only concatenated sphere tessellations derived from shape.multiSpheres center/radius records; the HKX stores inline VECTOR4 sphere records, not these vertices or triangles."
                            : body.Kind == "plane"
                                ? "Preview-only polygon formed by clipping shape.plane against shape.planeAabbCenter/planeAabbHalfExtents; the HKX stores the plane equation and clipping AABB, not these vertices or triangles."
                                : "Surface triangles derived from the convex plane equations for viewing; the HKX stores a convex hull, not these triangle indices.",
                Transform = new HkxJsonTransform
                {
                    RotationMatrixRowMajor = rotation.ToList(),
                    Translation = ToJsonVector(body.Translation)
                },
                LocalVertices = localVertices.Select(ToJsonVector).ToList(),
                Vertices = vertices.Select(ToJsonVector).ToList(),
                Triangles = triangles,
                LocalPlanes = (body.LocalPlanes ?? Array.Empty<(Vec3, double)>())
                    .Select(p => new HkxJsonPlane { Normal = ToJsonVector(p.Item1), Distance = p.Item2 }).ToList(),
                Planes = (body.Planes ?? Array.Empty<(Vec3, double)>())
                    .Select(p => new HkxJsonPlane { Normal = ToJsonVector(p.Item1), Distance = p.Item2 }).ToList(),
                Bounds = bounds
            };
        }

        private static HkxBody ToHkxBody(HkxJsonBody body)
        {
            var rotation = body.Transform?.RotationMatrixRowMajor?.ToArray();
            if (rotation == null || rotation.Length != 9) rotation = new[] { 1d, 0, 0, 0, 1, 0, 0, 0, 1 };

            return new HkxBody
            {
                Kind = body.Kind ?? "",
                Name = body.Name ?? "",
                ShapeType = body.Shape?.Type ?? "",
                ShapeLocalAabbHalfExtents = body.Shape?.LocalAabbHalfExtents == null ? new Vec3(0, 0, 0) : ToVec3(body.Shape.LocalAabbHalfExtents),
                ShapeLocalAabbCenter = body.Shape?.LocalAabbCenter == null ? new Vec3(0, 0, 0) : ToVec3(body.Shape.LocalAabbCenter),
                BoxHalfExtents = body.Shape?.BoxHalfExtents == null ? new Vec3(0, 0, 0) : ToVec3(body.Shape.BoxHalfExtents),
                SphereRadius = body.Shape?.SphereRadius ?? 0,
                PlaneNormal = body.Shape?.PlaneNormal == null ? new Vec3(0, 0, 0) : ToVec3(body.Shape.PlaneNormal),
                PlaneDistance = body.Shape?.PlaneDistance ?? 0,
                PlaneAabbCenter = body.Shape?.PlaneAabbCenter == null ? new Vec3(0, 0, 0) : ToVec3(body.Shape.PlaneAabbCenter),
                PlaneAabbHalfExtents = body.Shape?.PlaneAabbHalfExtents == null ? new Vec3(0, 0, 0) : ToVec3(body.Shape.PlaneAabbHalfExtents),
                MultiSphereComponents = (body.Shape?.MultiSpheres ?? new List<HkxJsonMultiSphereComponent>())
                    .Where(s => s?.Center != null)
                    .Select(s => (ToVec3(s.Center), s.Radius)).ToArray(),
                ShapeConvexRadius = body.Shape?.ConvexRadius ?? 0,
                ShapeVertexBlockCount = body.Shape?.VertexBlockCount ?? 0,
                ShapeVertexCapacityFlags = body.Shape?.VertexCapacityFlags ?? 0,
                ShapeVertexCount = body.Shape?.VertexCount ?? 0,
                ShapePlaneCount = body.Shape?.PlaneCount ?? 0,
                ShapePlaneCapacityFlags = body.Shape?.PlaneCapacityFlags ?? 0,
                MeshVertexCount = body.Shape?.MeshVertexCount ?? 0,
                MeshTriangleCount = body.Shape?.MeshTriangleCount ?? 0,
                MeshMaterialIndexCount = body.Shape?.MeshMaterialIndexCount ?? (uint)(body.MeshMaterialIndices?.Count ?? 0),
                ChildShapeType = body.Shape?.ChildType ?? "",
                RigidBody = new HkxRigidBodyProperties
                {
                    AllowedPenetrationDepth = body.RigidBody?.AllowedPenetrationDepth ?? 0,
                    MaterialResponseType = body.RigidBody?.MaterialResponseType ?? 0,
                    Friction = body.RigidBody?.Friction ?? 0,
                    Restitution = body.RigidBody?.Restitution ?? 0,
                    CollidableFlags0x28 = body.RigidBody?.CollidableFlags0x28 ?? 0,
                    CollidableFlags0x30 = body.RigidBody?.CollidableFlags0x30 ?? 0,
                    BroadPhaseHandle = body.RigidBody?.BroadPhaseHandle ?? 0,
                    ObjectRadius = body.RigidBody?.ObjectRadius ?? 0,
                    MotionProperty = body.RigidBody?.MotionProperty ?? 0,
                    MotionTypeQualityFlags = body.RigidBody?.MotionTypeQualityFlags ?? 0,
                    TranslationW = body.RigidBody?.TranslationW ?? 0,
                    RotationColumn0 = body.RigidBody?.RotationColumn0?.ToArray() ?? Array.Empty<double>(),
                    RotationColumn1 = body.RigidBody?.RotationColumn1?.ToArray() ?? Array.Empty<double>(),
                    RotationColumn2 = body.RigidBody?.RotationColumn2?.ToArray() ?? Array.Empty<double>(),
                    SweptTransformCenter0 = body.RigidBody?.SweptTransformCenter0?.ToArray() ?? Array.Empty<double>(),
                    SweptTransformCenter1 = body.RigidBody?.SweptTransformCenter1?.ToArray() ?? Array.Empty<double>(),
                    SweptTransformRotation0 = body.RigidBody?.SweptTransformRotation0?.ToArray() ?? Array.Empty<double>(),
                    SweptTransformRotation1 = body.RigidBody?.SweptTransformRotation1?.ToArray() ?? Array.Empty<double>()
                },
                MeshVertexW = (body.MeshVertexW ?? new List<double>()).ToArray(),
                MeshTriangleTrailingData = (body.MeshTriangleTrailingData ?? new List<int>()).ToArray(),
                MeshMaterialIndices = (body.MeshMaterialIndices ?? new List<int>()).Select(value =>
                {
                    if (value < 0 || value > 255) throw new InvalidDataException("A mesh material index is outside UINT8 range.");
                    return (byte)value;
                }).ToArray(),
                HavokBodyOffset = body.HavokBodyOffset,
                HavokShapeOffset = body.HavokShapeOffset,
                HavokChildShapeOffset = body.HavokChildShapeOffset,
                HavokMoppCodeOffset = body.HavokMoppCodeOffset,
                HavokMoppCodeDataOffset = body.HavokMoppCodeDataOffset,
                HavokMoppCodeByteLength = body.HavokMoppCodeByteLength,
                HavokMoppCodeCapacityFlags = body.HavokMoppCodeCapacityFlags,
                HavokVerticesDataOffset = body.HavokVerticesDataOffset,
                HavokPlanesDataOffset = body.HavokPlanesDataOffset,
                HavokMeshVerticesDataOffset = body.HavokMeshVerticesDataOffset,
                HavokMeshTrianglesDataOffset = body.HavokMeshTrianglesDataOffset,
                HavokMeshMaterialIndicesDataOffset = body.HavokMeshMaterialIndicesDataOffset,
                ChildPath = body.ChildPath ?? "",
                ShapeChain = (body.ShapeChain ?? new List<HkxJsonShapeChainNode>()).Select(n => new HkxShapeChainNode
                {
                    ClassName = n.ClassName ?? "",
                    ObjectOffset = n.ObjectOffset,
                    ChildIndex = n.ChildIndex,
                    CollisionFilterInfo = n.CollisionFilterInfo,
                    ChildShapeSize = n.ChildShapeSize,
                    NumChildShapes = n.NumChildShapes,
                    Translation = n.Translation == null ? new Vec3(0, 0, 0) : ToVec3(n.Translation),
                    TransformComponents = (n.TransformComponents ?? new List<double>()).ToArray()
                }).ToList(),
                MoppCodeHeaderValues = (body.MoppCodeHeaderValues ?? new List<double>()).ToArray(),
                MoppCodeBytes = string.IsNullOrEmpty(body.MoppCodeBytesHex) ? Array.Empty<byte>() : Convert.FromHexString(body.MoppCodeBytesHex),
                LocalVerts = (body.LocalVertices ?? new List<HkxJsonVector3>()).Select(ToVec3).ToArray(),
                Verts = TransformLocalVerticesToWorld(body, body.LocalVertices ?? new List<HkxJsonVector3>()).Select(ToVec3).ToArray(),
                Tris = (body.Triangles ?? new List<int[]>())
                    .Where(t => t != null && t.Length >= 3)
                    .Select(t => (t[0], t[1], t[2])).ToArray(),
                LocalPlanes = (body.LocalPlanes ?? new List<HkxJsonPlane>())
                    .Where(p => p?.Normal != null)
                    .Select(p => (ToVec3(p.Normal), p.Distance)).ToArray(),
                Planes = TransformLocalPlanesToWorld(body, body.LocalPlanes ?? new List<HkxJsonPlane>()),
                Translation = body.Transform?.Translation == null ? new Vec3(0, 0, 0) : ToVec3(body.Transform.Translation),
                RotationMatrix = rotation
            };
        }

        private static HkxJsonVector3 ToJsonVector(Vec3 v) => new HkxJsonVector3(v.X, v.Y, v.Z);
        private static Vec3 ToVec3(HkxJsonVector3 v) => new Vec3(v.X, v.Y, v.Z);

        private static string GeometryHash(List<HkxJsonBody> bodies)
        {
            byte[] data = JsonSerializer.SerializeToUtf8Bytes(bodies ?? new List<HkxJsonBody>(), HashJsonOptions);
            return Sha256(data);
        }

        private static string PackfileHash(HkxJsonPackfile packfile)
        {
            byte[] data = JsonSerializer.SerializeToUtf8Bytes(packfile, HashJsonOptions);
            return Sha256(data);
        }

        // v1 and v2 JSONs predate VirtualObjects.DecodedFields. Rebuild their exact hash shape
        // without serializing the new empty field list, so old exports remain importable.
        private static List<HkxJsonObjectRecord> LegacyObjectRecords(HkxJsonPackfile p) =>
            p.VirtualObjects.Select(o => new HkxJsonObjectRecord
            {
                Section = o.Section,
                SectionIndex = o.SectionIndex,
                ObjectOffset = o.ObjectOffset,
                ClassNameSectionIndex = o.ClassNameSectionIndex,
                ClassNameOffset = o.ClassNameOffset,
                ClassName = o.ClassName,
                DecodedFields = null
            }).ToList();

        private static string PackfileHashV1(HkxJsonPackfile p)
        {
            byte[] data = JsonSerializer.SerializeToUtf8Bytes(new
            {
                p.UserTag, p.FileVersion, p.PointerSize, p.ByteOrder, p.LittleEndian,
                p.ReusePaddingOptimization, p.EmptyBaseClassOptimization,
                p.ContentsSectionIndex, p.ContentsSectionOffset,
                p.ContentsClassNameSectionIndex, p.ContentsClassNameSectionOffset,
                p.ContentsVersion, p.Flags, p.MaxPredicate, p.RootClassName,
                p.ContentsDescription, p.OffsetConvention, p.HeaderAndSectionHeadersHex,
                p.TypeSectionDataLength, p.FieldSchemaStatus, p.Sections, p.ClassNames,
                p.ClassNameRecords, VirtualObjects = LegacyObjectRecords(p), p.LocalFixups, p.GlobalFixups,
                p.VirtualFixups, p.Strings
            }, HashJsonOptions);
            return Sha256(data);
        }

        private static string PackfileHashV2(HkxJsonPackfile p)
        {
            var legacyShape = new HkxJsonPackfile
            {
                UserTag = p.UserTag, FileVersion = p.FileVersion, PointerSize = p.PointerSize,
                ByteOrder = p.ByteOrder, LittleEndian = p.LittleEndian,
                ReusePaddingOptimization = p.ReusePaddingOptimization,
                EmptyBaseClassOptimization = p.EmptyBaseClassOptimization,
                ContentsSectionIndex = p.ContentsSectionIndex, ContentsSectionOffset = p.ContentsSectionOffset,
                ContentsClassNameSectionIndex = p.ContentsClassNameSectionIndex,
                ContentsClassNameSectionOffset = p.ContentsClassNameSectionOffset,
                ContentsVersion = p.ContentsVersion, Flags = p.Flags, MaxPredicate = p.MaxPredicate,
                RootClassName = p.RootClassName, ContentsDescription = p.ContentsDescription,
                OffsetConvention = p.OffsetConvention, HeaderAndSectionHeadersHex = p.HeaderAndSectionHeadersHex,
                TypeSectionDataLength = p.TypeSectionDataLength, FieldSchemaStatus = p.FieldSchemaStatus,
                FieldSchemaSource = p.FieldSchemaSource, FieldSchemaClassCount = p.FieldSchemaClassCount,
                ClassSchemas = p.ClassSchemas, EnumSchemas = p.EnumSchemas, Sections = p.Sections,
                ClassNames = p.ClassNames, ClassNameRecords = p.ClassNameRecords,
                VirtualObjects = LegacyObjectRecords(p), LocalFixups = p.LocalFixups,
                GlobalFixups = p.GlobalFixups, VirtualFixups = p.VirtualFixups, Strings = p.Strings
            };
            return Sha256(JsonSerializer.SerializeToUtf8Bytes(legacyShape, HashJsonOptions));
        }

        private static string StructuredDataHash(HkxCollisionDocument document)
        {
            byte[] data = JsonSerializer.SerializeToUtf8Bytes(new
            {
                document.Bodies,
                document.RootContainer,
                document.Environments,
                document.Scenes,
                document.PhysicsData
            }, HashJsonOptions);
            return Sha256(data);
        }

        private static string Sha256(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

        /// <summary>
        /// Reconstruct the original packfile from the header and complete per-section byte dumps.
        /// This is deliberately separate from semantic object rebuilding: it proves the lossless
        /// transport no longer depends on a duplicate Base64 copy, while retaining every unknown byte.
        /// </summary>
        private static byte[] RebuildFromStructuralDump(HkxCollisionDocument document)
        {
            if (document?.Source == null || document.Packfile == null || document.Packfile.Sections == null)
                throw new InvalidDataException("The JSON is missing its structural packfile data.");
            if (document.Source.ByteLength < 64 || document.Source.ByteLength > int.MaxValue)
                throw new InvalidDataException("The declared HKX byte length is outside the supported range.");
            if (string.IsNullOrWhiteSpace(document.Packfile.HeaderAndSectionHeadersHex))
                throw new InvalidDataException("The JSON does not contain headerAndSectionHeadersHex.");

            byte[] header;
            try { header = Convert.FromHexString(document.Packfile.HeaderAndSectionHeadersHex); }
            catch (FormatException) { throw new InvalidDataException("The header/section-header hex is invalid."); }

            byte[] output = new byte[(int)document.Source.ByteLength];
            if (header.Length > output.Length)
                throw new InvalidDataException("The header dump is larger than the declared HKX.");
            Buffer.BlockCopy(header, 0, output, 0, header.Length);
            var ranges = new List<(int Start, int End, string Name)> { (0, header.Length, "header/section headers") };

            foreach (var section in document.Packfile.Sections)
            {
                if (section == null) throw new InvalidDataException("A section record is null.");
                if (section.AbsoluteDataStart < 0 || section.DataLength < 0 ||
                    (long)section.AbsoluteDataStart + section.DataLength > output.Length)
                    throw new InvalidDataException($"Section {section.Tag} has invalid byte bounds.");
                byte[] raw;
                try { raw = string.IsNullOrEmpty(section.RawBytesHex) ? Array.Empty<byte>() : Convert.FromHexString(section.RawBytesHex); }
                catch (FormatException) { throw new InvalidDataException($"Section {section.Tag} contains invalid rawBytesHex."); }
                if (raw.Length != section.DataLength)
                    throw new InvalidDataException($"Section {section.Tag} raw byte count does not match dataLength.");
                if (section.EndOffset != section.DataLength)
                    throw new InvalidDataException($"Section {section.Tag} dataLength does not match its endOffset.");
                string sectionHash = Sha256(raw);
                if (!string.Equals(sectionHash, section.RawBytesSha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"Section {section.Tag} SHA-256 verification failed.");
                Buffer.BlockCopy(raw, 0, output, section.AbsoluteDataStart, raw.Length);
                if (raw.Length > 0) ranges.Add((section.AbsoluteDataStart, section.AbsoluteDataStart + raw.Length, section.Tag));
            }

            ranges.Sort((a, b) => a.Start.CompareTo(b.Start));
            int coveredTo = 0;
            foreach (var range in ranges)
            {
                if (range.Start != coveredTo)
                {
                    string issue = range.Start < coveredTo ? "overlap" : "gap";
                    throw new InvalidDataException($"Structural byte ranges contain a {issue} before {range.Name} at 0x{range.Start:X}.");
                }
                coveredTo = range.End;
            }
            if (coveredTo != output.Length)
                throw new InvalidDataException($"Structural byte ranges cover {coveredTo:N0} of {output.Length:N0} bytes; trailing data is missing.");

            if (!HkxPackfile.IsPackfile(output))
                throw new InvalidDataException("The reconstructed data does not have a supported Havok packfile signature.");
            string fullHash = Sha256(output);
            if (!string.Equals(fullHash, document.Source.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Reconstructed HKX SHA-256 does not match the source metadata.");

            // Backward compatibility: if an older JSON has losslessOriginal, verify that it agrees
            // with the section reconstruction rather than relying on it.
            if (document.LosslessOriginal != null && !string.IsNullOrWhiteSpace(document.LosslessOriginal.DataBase64))
            {
                byte[] legacy;
                try { legacy = Convert.FromBase64String(document.LosslessOriginal.DataBase64); }
                catch (FormatException) { throw new InvalidDataException("The legacy losslessOriginal payload is not valid Base64."); }
                if (!legacy.SequenceEqual(output))
                    throw new InvalidDataException("The legacy Base64 payload differs from the reconstructed section data.");
            }
            return output;
        }

        private static void ValidateDocument(HkxCollisionDocument document)
        {
            // Validate against a deep copy so that the initial read does not mutate user JSON values.
            // BuildHkxFromDocument may derive local vertices/planes from edited world coordinates.
            var copy = JsonSerializer.Deserialize<HkxCollisionDocument>(
                JsonSerializer.Serialize(document, JsonOptions), JsonOptions);
            _ = BuildHkxFromDocument(copy);
        }

    }

    public sealed class HkxCollisionDocument
    {
        public int SchemaVersion { get; set; }
        public string Format { get; set; }
        public string CoordinateSystem { get; set; }
        public string DecodedScope { get; set; }
        public string GeometryDecodeStatus { get; set; }
        public HkxJsonSource Source { get; set; }
        public HkxJsonPackfile Packfile { get; set; }
        public List<HkxJsonBody> Bodies { get; set; } = new List<HkxJsonBody>();
        public string GeometrySha256 { get; set; }
        public string PackfileDumpSha256 { get; set; }
        public string StructuredDataSha256 { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string LegacyReflectionSha256 { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string LegacyCollisionBodiesSha256 { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<HkxJsonLegacyCollisionBody> LegacyCollisionBodies { get; set; }
        // Added independently of legacyCollisionBodies so existing schema-13 digests
        // remain valid when reading older FIX8 JSON exports.
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string LegacyCollisionMeshBodiesSha256 { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<HkxJsonLegacyCollisionMeshBody> LegacyCollisionMeshBodies { get; set; }
        public HkxJsonRootContainer RootContainer { get; set; }
        public List<HkxJsonEnvironment> Environments { get; set; } = new List<HkxJsonEnvironment>();
        public List<HkxJsonScene> Scenes { get; set; } = new List<HkxJsonScene>();
        public List<HkxJsonPhysicsData> PhysicsData { get; set; } = new List<HkxJsonPhysicsData>();
        // Read old Base64-based exports, but omit this field entirely for new section-based exports.
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public HkxJsonOriginalData LosslessOriginal { get; set; }
    }

    public sealed class HkxJsonRootContainer
    {
        public int ObjectOffset { get; set; }
        public int NamedVariantArrayOffset { get; set; }
        public uint NamedVariantCount { get; set; }
        public List<HkxJsonNamedVariant> NamedVariants { get; set; } = new List<HkxJsonNamedVariant>();
    }

    public sealed class HkxJsonNamedVariant
    {
        public int Index { get; set; }
        public string Name { get; set; }
        public string ClassName { get; set; }
        public int ObjectOffset { get; set; }
        public string ObjectClassName { get; set; }
    }

    public sealed class HkxJsonEnvironment
    {
        public int ObjectOffset { get; set; }
        public int VariableArrayOffset { get; set; }
        public uint VariableCount { get; set; }
        public uint CapacityFlags { get; set; }
        public List<HkxJsonEnvironmentVariable> Variables { get; set; } = new List<HkxJsonEnvironmentVariable>();
    }

    public sealed class HkxJsonEnvironmentVariable
    {
        public int Index { get; set; }
        public int NameOffset { get; set; }
        public int ValueOffset { get; set; }
        public string Name { get; set; }
        public string Value { get; set; }
    }

    public sealed class HkxJsonScene
    {
        public int ObjectOffset { get; set; }
        public List<HkxJsonStringReference> StringReferences { get; set; } = new List<HkxJsonStringReference>();
    }

    public sealed class HkxJsonStringReference
    {
        public int FieldOffset { get; set; }
        public int TargetOffset { get; set; }
        public string Value { get; set; }
    }

    public sealed class HkxJsonPhysicsData
    {
        public int ObjectOffset { get; set; }
        public int SystemArrayOffset { get; set; }
        public uint SystemCount { get; set; }
        public List<HkxJsonPhysicsSystem> Systems { get; set; } = new List<HkxJsonPhysicsSystem>();
    }

    public sealed class HkxJsonPhysicsSystem
    {
        public int ObjectOffset { get; set; }
        public string Name { get; set; }
        public int BodyArrayOffset { get; set; }
        public uint BodyCount { get; set; }
        public uint BodyCapacityFlags { get; set; }
        public List<HkxJsonPhysicsBodyReference> RigidBodies { get; set; } = new List<HkxJsonPhysicsBodyReference>();
    }

    public sealed class HkxJsonPhysicsBodyReference
    {
        public int Index { get; set; }
        public int ObjectOffset { get; set; }
        public string Name { get; set; }
        public string ClassName { get; set; }
    }

    public sealed class HkxJsonSource
    {
        public string FileName { get; set; }
        public long ByteLength { get; set; }
        public string Sha256 { get; set; }
    }

    public sealed class HkxJsonPackfile
    {
        public int UserTag { get; set; }
        public int FileVersion { get; set; }
        public byte PointerSize { get; set; }
        public string ByteOrder { get; set; }
        public bool LittleEndian { get; set; }
        public bool ReusePaddingOptimization { get; set; }
        public bool EmptyBaseClassOptimization { get; set; }
        public int ContentsSectionIndex { get; set; }
        public int ContentsSectionOffset { get; set; }
        public int ContentsClassNameSectionIndex { get; set; }
        public int ContentsClassNameSectionOffset { get; set; }
        public string ContentsVersion { get; set; }
        public int Flags { get; set; }
        public int MaxPredicate { get; set; }
        public string RootClassName { get; set; }
        public string ContentsDescription { get; set; }
        public string OffsetConvention { get; set; }
        public string HeaderAndSectionHeadersHex { get; set; }
        public int TypeSectionDataLength { get; set; }
        public string FieldSchemaStatus { get; set; }
        public string FieldSchemaSource { get; set; }
        public int FieldSchemaClassCount { get; set; }
        public List<HkxJsonClassSchema> ClassSchemas { get; set; } = new List<HkxJsonClassSchema>();
        public List<HkxJsonEnumSchema> EnumSchemas { get; set; } = new List<HkxJsonEnumSchema>();
        public List<HkxJsonSection> Sections { get; set; } = new List<HkxJsonSection>();
        public List<string> ClassNames { get; set; } = new List<string>();
        public List<HkxJsonClassNameRecord> ClassNameRecords { get; set; } = new List<HkxJsonClassNameRecord>();
        public List<HkxJsonObjectRecord> VirtualObjects { get; set; } = new List<HkxJsonObjectRecord>();
        public List<HkxJsonFixupRecord> LocalFixups { get; set; } = new List<HkxJsonFixupRecord>();
        public List<HkxJsonFixupRecord> GlobalFixups { get; set; } = new List<HkxJsonFixupRecord>();
        public List<HkxJsonFixupRecord> VirtualFixups { get; set; } = new List<HkxJsonFixupRecord>();
        public List<HkxJsonStringRecord> Strings { get; set; } = new List<HkxJsonStringRecord>();
    }

    public sealed class HkxJsonClassSchema
    {
        public string Name { get; set; }
        public string Origin { get; set; }
        public string SourceSymbol { get; set; }
        public int ObjectOffset { get; set; } = -1;
        public int ObjectSize { get; set; }
        public string ParentClassName { get; set; }
        public int ImplementedInterfaceCount { get; set; }
        public uint DeclaredEnumCount { get; set; }
        public int DeclaredEnumArrayOffset { get; set; } = -1;
        public uint DeclaredMemberCount { get; set; }
        public int DeclaredMemberArrayOffset { get; set; } = -1;
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? LegacyObjectSectionIndex { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? LegacyEnumArraySectionIndex { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? LegacyMemberArraySectionIndex { get; set; }
        public string SchemaWarning { get; set; }
        public List<HkxJsonClassMemberSchema> Members { get; set; } = new List<HkxJsonClassMemberSchema>();
    }

    public sealed class HkxJsonClassMemberSchema
    {
        public int Index { get; set; }
        public string Name { get; set; }
        public int Offset { get; set; }
        public byte TypeCode { get; set; }
        public string Type { get; set; }
        public byte SubTypeCode { get; set; }
        public string SubType { get; set; }
        public byte CArraySize { get; set; }
        public ushort Flags { get; set; }
        public int ClassReferenceOffset { get; set; } = -1;
        public string ClassReferenceName { get; set; }
        public int EnumReferenceOffset { get; set; } = -1;
        public int AttributesOffset { get; set; } = -1;
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? LegacyClassReferenceSectionIndex { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? LegacyEnumReferenceSectionIndex { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public short? LegacyCArraySize { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string LegacyEnumReferenceName { get; set; }
    }

    public sealed class HkxJsonEnumSchema
    {
        public string Name { get; set; }
        public int ObjectOffset { get; set; }
        public int ItemsOffset { get; set; }
        public uint ItemCount { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string LegacyDeclaringClassName { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? LegacyObjectSectionIndex { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? LegacyItemsSectionIndex { get; set; }
        public List<HkxJsonEnumItem> Items { get; set; } = new List<HkxJsonEnumItem>();
    }

    public sealed class HkxJsonEnumItem
    {
        public int Index { get; set; }
        public int Value { get; set; }
        public string Name { get; set; }
    }

    public sealed class HkxJsonHavokRegistry
    {
        public string Format { get; set; }
        public string Version { get; set; }
        public string Source { get; set; }
        public int PointerSize { get; set; }
        public string ByteOrder { get; set; }
        public Dictionary<string, HkxJsonRegistryClass> Classes { get; set; } = new Dictionary<string, HkxJsonRegistryClass>();
    }

    public sealed class HkxJsonRegistryClass
    {
        public string Name { get; set; }
        public string SourceSymbol { get; set; }
        public int MemberCount { get; set; }
        public int ObjectSize { get; set; }
        public string ParentClassName { get; set; }
        public List<HkxJsonRegistryMember> Members { get; set; } = new List<HkxJsonRegistryMember>();
    }

    public sealed class HkxJsonRegistryMember
    {
        public string Name { get; set; }
        public int Offset { get; set; }
        public byte TypeCode { get; set; }
        public string Type { get; set; }
        public byte SubTypeCode { get; set; }
        public string SubType { get; set; }
        public byte CArraySize { get; set; }
        public ushort Flags { get; set; }
        public string ClassType { get; set; }
    }

    public sealed class HkxJsonSection
    {
        public string Tag { get; set; }
        public int AbsoluteDataStart { get; set; }
        public int LocalFixupsOffset { get; set; }
        public int GlobalFixupsOffset { get; set; }
        public int VirtualFixupsOffset { get; set; }
        public int ExportsOffset { get; set; }
        public int ImportsOffset { get; set; }
        public int EndOffset { get; set; }
        public int DataLength { get; set; }
        public string RawBytesSha256 { get; set; }
        public string RawBytesHex { get; set; }
    }

    public sealed class HkxJsonStringRecord
    {
        public string Section { get; set; }
        public int Offset { get; set; }
        public string Value { get; set; }
        public string Classification { get; set; }
    }

    public sealed class HkxJsonClassNameRecord
    {
        public int Offset { get; set; }
        public uint Signature { get; set; }
        public string SignatureHex { get; set; }
        public byte Marker { get; set; }
        public string Name { get; set; }
    }

    public sealed class HkxJsonObjectRecord
    {
        public string Section { get; set; }
        public int SectionIndex { get; set; }
        public uint ObjectOffset { get; set; }
        public int ClassNameSectionIndex { get; set; }
        public uint ClassNameOffset { get; set; }
        public string ClassName { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<HkxJsonDecodedField> DecodedFields { get; set; }
    }

    public sealed class HkxJsonDecodedField
    {
        public string Name { get; set; }
        public string DeclaringClass { get; set; }
        public int Offset { get; set; }
        public byte TypeCode { get; set; }
        public byte SubTypeCode { get; set; }
        public string Type { get; set; }
        public string SubType { get; set; }
        public string ValueText { get; set; }
        public string EnumName { get; set; }
        public string EnumValueName { get; set; }
        public string RawBytesHex { get; set; }
        public int? TargetSectionIndex { get; set; }
        public int? TargetOffset { get; set; }
        public string TargetClassName { get; set; }
        public uint? ElementCount { get; set; }
        public uint? CapacityFlags { get; set; }
        public int ElementsDecodedCount { get; set; }
        public bool ElementsTruncated { get; set; }
        // Runtime-only inspection diagnostic. It is intentionally excluded from JSON so
        // existing schema-13 documents and semantic write-back identity remain compatible.
        [JsonIgnore]
        public string DecodeWarning { get; set; }
        public List<double> NumericValues { get; set; } = new List<double>();
        public List<HkxJsonDecodedField> Children { get; set; } = new List<HkxJsonDecodedField>();
        public List<HkxJsonArrayElement> Elements { get; set; } = new List<HkxJsonArrayElement>();
    }

    public sealed class HkxJsonArrayElement
    {
        public int Index { get; set; }
        public int Offset { get; set; }
        public string ClassName { get; set; }
        public string ValueText { get; set; }
        public string EnumName { get; set; }
        public string EnumValueName { get; set; }
        public string RawBytesHex { get; set; }
        public int? TargetSectionIndex { get; set; }
        public int? TargetOffset { get; set; }
        public string TargetClassName { get; set; }
        public List<double> NumericValues { get; set; } = new List<double>();
        public List<HkxJsonDecodedField> Fields { get; set; } = new List<HkxJsonDecodedField>();
    }

    public sealed class HkxJsonFixupRecord
    {
        public string SourceSection { get; set; }
        public int SourceSectionIndex { get; set; }
        public uint SourceOffset { get; set; }
        public int TargetSectionIndex { get; set; }
        public uint TargetOffset { get; set; }
        public string TargetClassName { get; set; }
    }

    public sealed class HkxJsonBody
    {
        public int Index { get; set; }
        public string Name { get; set; }
        public string Kind { get; set; }
        public int HavokBodyOffset { get; set; }
        public int HavokShapeOffset { get; set; }
        public int HavokChildShapeOffset { get; set; }
        public int HavokMoppCodeOffset { get; set; }
        public int HavokMoppCodeDataOffset { get; set; }
        public int HavokMoppCodeByteLength { get; set; }
        public uint HavokMoppCodeCapacityFlags { get; set; }
        public int HavokVerticesDataOffset { get; set; }
        public int HavokPlanesDataOffset { get; set; }
        public int HavokMeshVerticesDataOffset { get; set; }
        public int HavokMeshTrianglesDataOffset { get; set; }
        public int HavokMeshMaterialIndicesDataOffset { get; set; }
        public string ChildPath { get; set; }
        public List<HkxJsonShapeChainNode> ShapeChain { get; set; } = new List<HkxJsonShapeChainNode>();
        public List<double> MoppCodeHeaderValues { get; set; } = new List<double>();
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string MoppCodeHeaderRawBytesHex { get; set; }
        public string MoppCodeBytesHex { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string BodyRawBytesHex { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string ShapeRawBytesHex { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string ChildShapeRawHeaderHex { get; set; }
        public HkxJsonShape Shape { get; set; }
        public HkxJsonRigidBodyProperties RigidBody { get; set; }
        public string TriangleData { get; set; }
        public HkxJsonTransform Transform { get; set; }
        public List<HkxJsonVector3> LocalVertices { get; set; } = new List<HkxJsonVector3>();
        public List<HkxJsonVector3> Vertices { get; set; } = new List<HkxJsonVector3>();
        public List<int[]> Triangles { get; set; } = new List<int[]>();
        public List<double> MeshVertexW { get; set; } = new List<double>();
        public List<int> MeshTriangleTrailingData { get; set; } = new List<int>();
        public List<int> MeshMaterialIndices { get; set; }
        public List<HkxJsonPlane> LocalPlanes { get; set; } = new List<HkxJsonPlane>();
        public List<HkxJsonPlane> Planes { get; set; } = new List<HkxJsonPlane>();
        public HkxJsonBounds Bounds { get; set; }
    }

    public sealed class HkxJsonShapeChainNode
    {
        public string ClassName { get; set; }
        public int ObjectOffset { get; set; }
        public int ChildIndex { get; set; } = -1;
        public uint CollisionFilterInfo { get; set; }
        public int ChildShapeSize { get; set; }
        public int NumChildShapes { get; set; }
        public HkxJsonVector3 Translation { get; set; }
        public List<double> TransformComponents { get; set; } = new List<double>();
    }

    public sealed class HkxJsonShape
    {
        public string Type { get; set; }
        public string ChildType { get; set; }
        public HkxJsonVector3 LocalAabbHalfExtents { get; set; }
        public HkxJsonVector3 LocalAabbCenter { get; set; }
        // Present only for hkpBoxShape; unlike convex-vertices shapes, boxes have no vertex arrays.
        // Omitting null preserves the exact structured-hash serialization of pre-FIX3 JSON files.
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public HkxJsonVector3 BoxHalfExtents { get; set; }
        // Present only for hkpSphereShape. The preview mesh is derived and is not stored in HKX.
        // Omitting null preserves legacy geometry/structured hashes for non-sphere JSON files.
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public double? SphereRadius { get; set; }
        // Capsule geometry is derived from these authoritative Havok fields; endpoint W lanes remain raw-byte-only.
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public double? CapsuleRadius { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public HkxJsonVector3 CapsuleVertexA { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public HkxJsonVector3 CapsuleVertexB { get; set; }
        // hkpTriangleShape's base-face values. The displayed single-triangle surface is derived;
        // welding metadata/extrusion are retained, but are not currently writable.
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public double? TriangleRadius { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public HkxJsonVector3 TriangleVertexA { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public HkxJsonVector3 TriangleVertexB { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public HkxJsonVector3 TriangleVertexC { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public ushort? TriangleWeldingInfo { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public byte? TriangleWeldingType { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public byte? TriangleIsExtruded { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public HkxJsonVector3 TriangleExtrusion { get; set; }
        // hkpCylinderShape geometry parameters are currently read-only; preview triangles are derived.
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public double? CylinderConvexRadius { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public double? CylinderRadius { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public double? CylinderBaseRadiusFactorForHeightFieldCollisions { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public HkxJsonVector3 CylinderVertexA { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public HkxJsonVector3 CylinderVertexB { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public HkxJsonVector3 CylinderPerpendicular1 { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public HkxJsonVector3 CylinderPerpendicular2 { get; set; }
        // hkpPlaneShape fields are immutable in this stage. The preview polygon is clipped to the stored local AABB.
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public HkxJsonVector3 PlaneNormal { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public double? PlaneDistance { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public HkxJsonVector3 PlaneAabbCenter { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public HkxJsonVector3 PlaneAabbHalfExtents { get; set; }
        // hkpMultiSphereShape has inline VECTOR4 records: center.xyz and radius.w. The concatenated preview is derived.
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public int? MultiSphereCount { get; set; }
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<HkxJsonMultiSphereComponent> MultiSpheres { get; set; }
        public double? ConvexRadius { get; set; }
        public uint VertexBlockCount { get; set; }
        public uint VertexCapacityFlags { get; set; }
        public uint VertexCount { get; set; }
        public uint PlaneCount { get; set; }
        public uint PlaneCapacityFlags { get; set; }
        public uint MeshVertexCount { get; set; }
        public uint MeshTriangleCount { get; set; }
        public uint MeshMaterialIndexCount { get; set; }
    }

    public sealed class HkxJsonRigidBodyProperties
    {
        public double AllowedPenetrationDepth { get; set; }
        public byte MaterialResponseType { get; set; }
        public double Friction { get; set; }
        public double Restitution { get; set; }
        public uint CollidableFlags0x28 { get; set; }
        public uint CollidableFlags0x30 { get; set; }
        public uint BroadPhaseHandle { get; set; }
        public double ObjectRadius { get; set; }
        public double MotionProperty { get; set; }
        public uint MotionTypeQualityFlags { get; set; }
        public double TranslationW { get; set; }
        public List<double> RotationColumn0 { get; set; } = new List<double>();
        public List<double> RotationColumn1 { get; set; } = new List<double>();
        public List<double> RotationColumn2 { get; set; } = new List<double>();
        public List<double> SweptTransformCenter0 { get; set; } = new List<double>();
        public List<double> SweptTransformCenter1 { get; set; } = new List<double>();
        public List<double> SweptTransformRotation0 { get; set; } = new List<double>();
        public List<double> SweptTransformRotation1 { get; set; } = new List<double>();
    }

    public sealed class HkxJsonTransform
    {
        public List<double> RotationMatrixRowMajor { get; set; } = new List<double>();
        public HkxJsonVector3 Translation { get; set; }
    }

    public sealed class HkxJsonVector3
    {
        public HkxJsonVector3() { }
        public HkxJsonVector3(double x, double y, double z) { X = x; Y = y; Z = z; }
        public double X { get; set; }
        public double Y { get; set; }
        public double Z { get; set; }
    }

    public sealed class HkxJsonPlane
    {
        public HkxJsonVector3 Normal { get; set; }
        public double Distance { get; set; }
    }

    public sealed class HkxJsonMultiSphereComponent
    {
        public HkxJsonVector3 Center { get; set; }
        public double Radius { get; set; }
    }

    public sealed class HkxJsonBounds
    {
        public HkxJsonVector3 Min { get; set; }
        public HkxJsonVector3 Max { get; set; }
    }

    public sealed class HkxJsonOriginalData
    {
        public string Encoding { get; set; }
        public long ByteLength { get; set; }
        public string Sha256 { get; set; }
        public string DataBase64 { get; set; }
        public string Purpose { get; set; }
    }
}
