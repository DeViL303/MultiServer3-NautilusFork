#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Nautilus2027.Formats
{
    public static partial class HkxCollisionJson
    {
        // Havok 3.3 hkType values are not the same as the later Havok 5 member-code table.
        // In particular, value 29 is MAX, while C strings are POINTER / CHAR (20 / 2).
        private static readonly string[] Legacy33TypeNames =
        {
            "VOID", "BOOL", "CHAR", "INT8", "UINT8", "INT16", "UINT16", "INT32", "UINT32",
            "INT64", "UINT64", "REAL", "VECTOR4", "QUATERNION", "MATRIX3", "ROTATION", "QSTRANSFORM",
            "MATRIX4", "TRANSFORM", "ZERO", "POINTER", "FUNCTIONPOINTER", "ARRAY", "INPLACEARRAY",
            "ENUM", "STRUCT", "SIMPLEARRAY", "HOMOGENEOUSARRAY", "VARIANT", "MAX"
        };

        private sealed class Legacy33Pointer
        {
            public int SectionIndex;
            public int Offset;
        }

        private sealed class Legacy33FixupMaps
        {
            public Dictionary<int, int> Local = new Dictionary<int, int>();
            public Dictionary<int, Legacy33Pointer> Global = new Dictionary<int, Legacy33Pointer>();
        }

        private sealed class Legacy33ClassRecord
        {
            public int SectionIndex;
            public int Offset;
            public string Name;
            public Legacy33Pointer Parent;
            public Legacy33Pointer EnumArray;
            public uint EnumCount;
            public Legacy33Pointer MemberArray;
            public uint MemberCount;
            public int ObjectSize;
            public int ImplementedInterfaceCount;
        }

        private static void PopulateLegacy33Reflection(byte[] bytes, HkxPackfile packfile, HkxJsonPackfile target)
        {
            if (!string.Equals(packfile.ContentsVersion, "Havok-3.3.0-b2", StringComparison.Ordinal) ||
                packfile.LittleEndian || packfile.PointerSize != 4 || packfile.FileVersion != 3)
                throw new InvalidDataException("Legacy reflection decoding is restricted to the observed big-endian Havok-3.3.0-b2 32-bit file-version-3 profile.");

            var maps = BuildLegacy33FixupMaps(target);
            int classIndex = packfile.Sections.FindIndex(s => s.Tag == "__classindex__");
            if (classIndex < 0)
                throw new InvalidDataException("Havok 3.3 reflection requires the __classindex__ section.");

            var indexSection = packfile.Sections[classIndex];
            int indexLength = Legacy33PayloadLength(indexSection);
            if (indexLength <= 0 || indexLength % 8 != 0)
                throw new InvalidDataException("The legacy __classindex__ payload is not a bounded array of 8-byte descriptors.");

            var records = new List<Legacy33ClassRecord>();
            int skippedClassIndexSentinels = 0;
            for (int p = 0; p < indexLength; p += 8)
            {
                uint recordSectionRaw = ReadU32(bytes, indexSection.AbsoluteDataStart + p, false);
                uint recordOffsetRaw = ReadU32(bytes, indexSection.AbsoluteDataStart + p + 4, false);
                // A real Home Havok 3.3 PIN.HKX terminates __classindex__ with an
                // 0xFFFFFFFF/0xFFFFFFFF pair. Skip only the complete sentinel; a
                // partial sentinel remains malformed and must not be interpreted.
                if (recordSectionRaw == uint.MaxValue && recordOffsetRaw == uint.MaxValue)
                {
                    skippedClassIndexSentinels++;
                    continue;
                }
                if (recordSectionRaw == uint.MaxValue || recordOffsetRaw == uint.MaxValue)
                    throw new InvalidDataException($"Legacy class-index entry {p / 8} is a malformed partial sentinel.");
                int recordSection = checked((int)recordSectionRaw);
                int recordOffset = checked((int)recordOffsetRaw);
                if (recordSection < 0 || recordSection >= packfile.Sections.Count)
                    throw new InvalidDataException($"Legacy class-index entry {p / 8} points outside the section table.");
                var section = packfile.Sections[recordSection];
                if (!Legacy33RangeFits(section, recordOffset, 36))
                    throw new InvalidDataException($"Legacy hkClass descriptor {p / 8} is outside its section payload.");

                var namePointer = ResolveLegacy33Pointer(maps, recordSection, recordOffset);
                string name = ReadLegacy33PointerString(bytes, packfile, namePointer);
                if (string.IsNullOrWhiteSpace(name))
                    throw new InvalidDataException($"Legacy hkClass descriptor {p / 8} has no bounded m_name string.");

                int absolute = section.AbsoluteDataStart + recordOffset;
                records.Add(new Legacy33ClassRecord
                {
                    SectionIndex = recordSection,
                    Offset = recordOffset,
                    Name = name,
                    Parent = ResolveLegacy33Pointer(maps, recordSection, recordOffset + 4),
                    ObjectSize = ReadI32(bytes, absolute + 8, false),
                    ImplementedInterfaceCount = ReadI32(bytes, absolute + 12, false),
                    EnumArray = ResolveLegacy33Pointer(maps, recordSection, recordOffset + 16),
                    EnumCount = ReadU32(bytes, absolute + 20, false),
                    MemberArray = ResolveLegacy33Pointer(maps, recordSection, recordOffset + 24),
                    MemberCount = ReadU32(bytes, absolute + 28, false)
                });
            }

            var classByLocation = records.ToDictionary(r => (r.SectionIndex, r.Offset), r => r.Name);
            foreach (var record in records)
            {
                string parentName = ResolveLegacy33ClassName(record.Parent, classByLocation);
                var schema = new HkxJsonClassSchema
                {
                    Name = record.Name,
                    Origin = "embedded Havok 3.3 __classindex__/__types__ reflection",
                    ObjectOffset = record.Offset,
                    ObjectSize = record.ObjectSize,
                    ParentClassName = parentName,
                    ImplementedInterfaceCount = record.ImplementedInterfaceCount,
                    DeclaredEnumCount = record.EnumCount,
                    DeclaredEnumArrayOffset = record.EnumArray?.Offset ?? -1,
                    DeclaredMemberCount = record.MemberCount,
                    DeclaredMemberArrayOffset = record.MemberArray?.Offset ?? -1,
                    LegacyObjectSectionIndex = record.SectionIndex,
                    LegacyEnumArraySectionIndex = record.EnumArray?.SectionIndex,
                    LegacyMemberArraySectionIndex = record.MemberArray?.SectionIndex
                };

                if (record.MemberCount > 20000)
                    schema.SchemaWarning = "Declared member count exceeds the conservative legacy reflection bound.";
                else if (record.MemberCount > 0 && record.MemberArray == null)
                    schema.SchemaWarning = "The declared member array pointer has no local/global fixup.";
                else if (record.MemberCount > 0)
                {
                    if (record.MemberArray.SectionIndex < 0 || record.MemberArray.SectionIndex >= packfile.Sections.Count)
                    {
                        schema.SchemaWarning = "The member-array fixup targets a section outside the packfile.";
                        target.ClassSchemas.Add(schema);
                        continue;
                    }
                    var memberSection = packfile.Sections[record.MemberArray.SectionIndex];
                    long requiredBytes = (long)record.MemberCount * 20L;
                    if (requiredBytes > int.MaxValue || !Legacy33RangeFits(memberSection, record.MemberArray.Offset, (int)requiredBytes))
                        schema.SchemaWarning = "The 20-byte hkClassMember array exceeds its target section payload.";
                    else
                    {
                        for (int i = 0; i < (int)record.MemberCount; i++)
                        {
                            int memberOffset = record.MemberArray.Offset + i * 20;
                            int memberAbsolute = memberSection.AbsoluteDataStart + memberOffset;
                            string memberName = ReadLegacy33PointerString(bytes, packfile,
                                ResolveLegacy33Pointer(maps, record.MemberArray.SectionIndex, memberOffset));
                            var classPointer = ResolveLegacy33Pointer(maps, record.MemberArray.SectionIndex, memberOffset + 4);
                            var enumPointer = ResolveLegacy33Pointer(maps, record.MemberArray.SectionIndex, memberOffset + 8);
                            short cArraySize = ReadI16(bytes, memberAbsolute + 14, false);
                            schema.Members.Add(new HkxJsonClassMemberSchema
                            {
                                Index = i,
                                Name = string.IsNullOrEmpty(memberName) ? $"member_{i}" : memberName,
                                Offset = ReadU16(bytes, memberAbsolute + 18, false),
                                TypeCode = bytes[memberAbsolute + 12],
                                Type = Legacy33TypeName(bytes[memberAbsolute + 12]),
                                SubTypeCode = bytes[memberAbsolute + 13],
                                SubType = Legacy33TypeName(bytes[memberAbsolute + 13]),
                                CArraySize = (byte)Math.Max(0, Math.Min(255, (int)cArraySize)),
                                Flags = ReadU16(bytes, memberAbsolute + 16, false),
                                ClassReferenceOffset = classPointer?.Offset ?? -1,
                                ClassReferenceName = ResolveLegacy33ClassName(classPointer, classByLocation),
                                EnumReferenceOffset = enumPointer?.Offset ?? -1,
                                LegacyClassReferenceSectionIndex = classPointer?.SectionIndex,
                                LegacyEnumReferenceSectionIndex = enumPointer?.SectionIndex,
                                LegacyCArraySize = cArraySize
                            });
                        }
                    }
                }

                if (schema.Members.Count != record.MemberCount && record.MemberCount > 0 && schema.SchemaWarning == null)
                    schema.SchemaWarning = "Not all declared member records could be decoded.";
                target.ClassSchemas.Add(schema);
            }

            // Enum arrays are declared on hkClass objects. hkClassEnum records are 12 bytes and
            // hkClassEnum::Item records are 8 bytes in the supplied debug-symbol profile.
            foreach (var record in records)
            {
                if (record.EnumCount == 0) continue;
                if (record.EnumCount > 4096 || record.EnumArray == null)
                    throw new InvalidDataException($"Legacy class {record.Name} has an invalid declared-enum array.");
                if (record.EnumArray.SectionIndex < 0 || record.EnumArray.SectionIndex >= packfile.Sections.Count)
                    throw new InvalidDataException($"Legacy class {record.Name} enum array targets a section outside the packfile.");
                var enumSection = packfile.Sections[record.EnumArray.SectionIndex];
                long enumBytes = (long)record.EnumCount * 12L;
                if (enumBytes > int.MaxValue || !Legacy33RangeFits(enumSection, record.EnumArray.Offset, (int)enumBytes))
                    throw new InvalidDataException($"Legacy class {record.Name} enum array exceeds its target section payload.");

                for (int i = 0; i < (int)record.EnumCount; i++)
                {
                    int enumOffset = record.EnumArray.Offset + i * 12;
                    int enumAbsolute = enumSection.AbsoluteDataStart + enumOffset;
                    string enumName = ReadLegacy33PointerString(bytes, packfile,
                        ResolveLegacy33Pointer(maps, record.EnumArray.SectionIndex, enumOffset));
                    var itemsPointer = ResolveLegacy33Pointer(maps, record.EnumArray.SectionIndex, enumOffset + 4);
                    uint itemCount = ReadU32(bytes, enumAbsolute + 8, false);
                    var enumSchema = new HkxJsonEnumSchema
                    {
                        Name = string.IsNullOrWhiteSpace(enumName) ? $"enum_{i}" : enumName,
                        ObjectOffset = enumOffset,
                        ItemsOffset = itemsPointer?.Offset ?? -1,
                        ItemCount = itemCount,
                        LegacyDeclaringClassName = record.Name,
                        LegacyObjectSectionIndex = record.EnumArray.SectionIndex,
                        LegacyItemsSectionIndex = itemsPointer?.SectionIndex
                    };
                    if (itemCount > 10000)
                        throw new InvalidDataException($"Legacy enum {enumSchema.Name} exceeds the conservative item-count bound.");
                    if (itemCount > 0 && itemsPointer == null)
                        throw new InvalidDataException($"Legacy enum {enumSchema.Name} has no item-array fixup.");
                    if (itemCount > 0)
                    {
                        if (itemsPointer.SectionIndex < 0 || itemsPointer.SectionIndex >= packfile.Sections.Count)
                            throw new InvalidDataException($"Legacy enum {enumSchema.Name} item array targets a section outside the packfile.");
                        var itemSection = packfile.Sections[itemsPointer.SectionIndex];
                        long itemBytes = (long)itemCount * 8L;
                        if (itemBytes > int.MaxValue || !Legacy33RangeFits(itemSection, itemsPointer.Offset, (int)itemBytes))
                            throw new InvalidDataException($"Legacy enum {enumSchema.Name} item array exceeds its target section payload.");
                        for (int j = 0; j < (int)itemCount; j++)
                        {
                            int itemOffset = itemsPointer.Offset + j * 8;
                            int itemAbsolute = itemSection.AbsoluteDataStart + itemOffset;
                            string itemName = ReadLegacy33PointerString(bytes, packfile,
                                ResolveLegacy33Pointer(maps, itemsPointer.SectionIndex, itemOffset + 4));
                            enumSchema.Items.Add(new HkxJsonEnumItem
                            {
                                Index = j,
                                Value = ReadI32(bytes, itemAbsolute, false),
                                Name = itemName
                            });
                        }
                    }
                    target.EnumSchemas.Add(enumSchema);
                }
            }

            // Fill enum reference names after all enum tables have been materialized.
            var enumByLocation = target.EnumSchemas
                .Where(e => e.LegacyObjectSectionIndex.HasValue && e.ObjectOffset >= 0)
                .ToDictionary(e => (e.LegacyObjectSectionIndex.Value, e.ObjectOffset), e => e.Name);
            foreach (var schema in target.ClassSchemas)
            foreach (var member in schema.Members)
            {
                if (member.LegacyEnumReferenceSectionIndex.HasValue && member.EnumReferenceOffset >= 0 &&
                    enumByLocation.TryGetValue((member.LegacyEnumReferenceSectionIndex.Value, member.EnumReferenceOffset), out string enumName))
                    member.LegacyEnumReferenceName = enumName;
            }

            if (target.ClassSchemas.Count != records.Count)
                throw new InvalidDataException("The legacy class-index count does not match the decoded class-descriptor count.");
            target.FieldSchemaClassCount = target.ClassSchemas.Count;
            target.FieldSchemaSource = "Havok 3.3 __classindex__ + 20-byte hkClassMember reflection; layout cross-checked against HubPS3_designers.elf DWARF";
            target.FieldSchemaStatus = $"Decoded {target.ClassSchemas.Count} legacy hkClass records and {target.EnumSchemas.Count} hkClassEnum definitions from the actual Havok 3.3 file; skipped {skippedClassIndexSentinels} terminal class-index sentinel record(s). Member offsets/type codes are section-bounded and resolved through the legacy local/global fixup tables. CHAR* members are treated as POINTER/CHAR and decoded only through bounded pointer targets.";
        }

        private static void PopulateLegacy33DecodedObjectFields(byte[] bytes, HkxPackfile packfile, HkxJsonPackfile target)
        {
            var maps = BuildLegacy33FixupMaps(target);
            var schemas = target.ClassSchemas.Where(s => !string.IsNullOrWhiteSpace(s.Name))
                .GroupBy(s => s.Name, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            var objectClasses = target.VirtualObjects
                .GroupBy(o => (o.SectionIndex, o.ObjectOffset))
                .ToDictionary(g => g.Key, g => g.First().ClassName);
            var enumByLocation = target.EnumSchemas
                .Where(e => e.LegacyObjectSectionIndex.HasValue)
                .GroupBy(e => (e.LegacyObjectSectionIndex.Value, e.ObjectOffset))
                .ToDictionary(g => g.Key, g => g.First());
            var objectOffsetsBySection = BuildVirtualObjectOffsetsBySection(target.VirtualObjects);

            foreach (var obj in target.VirtualObjects)
            {
                if (obj.SectionIndex < 0 || obj.SectionIndex >= packfile.Sections.Count ||
                    obj.ObjectOffset > int.MaxValue || string.IsNullOrWhiteSpace(obj.ClassName)) continue;
                var section = packfile.Sections[obj.SectionIndex];
                int objectOffset = (int)obj.ObjectOffset;
                if (!Legacy33RangeFits(section, objectOffset, 4)) continue;
                int sectionPayloadEndOffset = Legacy33PayloadLength(section);
                int objectEndOffset = GetVirtualObjectEndOffset(objectOffsetsBySection, obj.SectionIndex,
                    objectOffset, sectionPayloadEndOffset);
                if (schemas.TryGetValue(obj.ClassName, out var concreteSchema) && concreteSchema.ObjectSize > 0)
                {
                    long schemaEnd = (long)objectOffset + concreteSchema.ObjectSize;
                    if (schemaEnd > objectOffset)
                        objectEndOffset = Math.Min(objectEndOffset, (int)Math.Min(schemaEnd, int.MaxValue));
                }
                obj.DecodedFields = new List<HkxJsonDecodedField>();
                if (!maps.TryGetValue(obj.SectionIndex, out var objectMaps)) objectMaps = new Legacy33FixupMaps();
                foreach (var schema in GetLegacy33SchemasForObject(obj.ClassName, schemas))
                {
                    foreach (var member in schema.Members.OrderBy(m => m.Offset).ThenBy(m => m.Index))
                    {
                        if (member.Offset < 0) continue;
                        var decoded = DecodeLegacy33Field(bytes, packfile, section, objectOffset, objectEndOffset,
                            objectOffset + member.Offset, member, objectMaps, maps, objectClasses,
                            schemas, enumByLocation, schema.Name, 0);
                        if (decoded != null) obj.DecodedFields.Add(decoded);
                    }
                }
                obj.DecodedFields = obj.DecodedFields.OrderBy(f => f.Offset)
                    .ThenBy(f => f.DeclaringClass, StringComparer.Ordinal).ToList();
            }
        }

        private static HkxJsonDecodedField DecodeLegacy33Field(
            byte[] bytes, HkxPackfile packfile, HkxPackfile.Section ownerSection,
            int ownerObjectOffset, int ownerObjectEndOffset, int fieldSectionOffset, HkxJsonClassMemberSchema member,
            Legacy33FixupMaps ownerMaps, Dictionary<int, Legacy33FixupMaps> allMaps,
            Dictionary<(int Section, uint Offset), string> objectClasses,
            Dictionary<string, HkxJsonClassSchema> schemas,
            Dictionary<(int Section, int Offset), HkxJsonEnumSchema> enumByLocation,
            string declaringClass, int depth)
        {
            int type = member.TypeCode;
            int width = Legacy33FieldWidth(type, member.SubTypeCode, packfile.PointerSize);
            int headerWidth = type == 26 ? 8 : (type == 22 || type == 23 || type == 27 ? 12 : width);
            long absoluteFieldLong = (long)ownerSection.AbsoluteDataStart + fieldSectionOffset;
            if (headerWidth <= 0 || !Legacy33RangeFits(ownerSection, fieldSectionOffset, headerWidth) ||
                absoluteFieldLong < ownerSection.AbsoluteDataStart || absoluteFieldLong + headerWidth > bytes.Length) return null;
            int absolute = (int)absoluteFieldLong;
            var field = new HkxJsonDecodedField
            {
                Name = member.Name,
                DeclaringClass = declaringClass,
                Offset = member.Offset,
                TypeCode = member.TypeCode,
                SubTypeCode = member.SubTypeCode,
                Type = Legacy33TypeName(member.TypeCode),
                SubType = Legacy33TypeName(member.SubTypeCode),
                RawBytesHex = HexSlice(bytes, absolute, Math.Min(Math.Max(headerWidth, 0), 64))
            };
            if (fieldSectionOffset < ownerObjectOffset || (long)fieldSectionOffset + headerWidth > ownerObjectEndOffset)
            {
                field.RawBytesHex = "";
                field.ValueText = "not decoded; reflected member extends beyond its virtual-object boundary";
                string boundsCode = type == 22 || type == 23 || type == 26 || type == 27
                    ? "ARRAY_HEADER_OBJECT_BOUNDS" : "OBJECT_FIELD_BOUNDS";
                field.DecodeWarning = $"{boundsCode}: {member.Name} requires {headerWidth} byte(s) at section offset 0x{fieldSectionOffset:X}, beyond object end 0x{ownerObjectEndOffset:X}.";
                return field;
            }

            string F(float value) => value.ToString("R", CultureInfo.InvariantCulture);
            switch (type)
            {
                case 1: field.ValueText = bytes[absolute] == 0 ? "false" : "true"; break;
                case 2: case 3: field.ValueText = unchecked((sbyte)bytes[absolute]).ToString(CultureInfo.InvariantCulture); break;
                case 4: field.ValueText = bytes[absolute].ToString(CultureInfo.InvariantCulture); break;
                case 5: field.ValueText = ReadI16(bytes, absolute, false).ToString(CultureInfo.InvariantCulture); break;
                case 6: field.ValueText = ReadU16(bytes, absolute, false).ToString(CultureInfo.InvariantCulture); break;
                case 7: field.ValueText = ReadI32(bytes, absolute, false).ToString(CultureInfo.InvariantCulture); break;
                case 8: field.ValueText = ReadU32(bytes, absolute, false).ToString(CultureInfo.InvariantCulture); break;
                case 9: field.ValueText = unchecked((long)ReadU64(bytes, absolute, false)).ToString(CultureInfo.InvariantCulture); break;
                case 10: field.ValueText = ReadU64(bytes, absolute, false).ToString(CultureInfo.InvariantCulture); break;
                case 11: field.ValueText = F(ReadF32(bytes, absolute, false)); break;
                case 12: case 13:
                    for (int i = 0; i < 4; i++) field.NumericValues.Add(ReadF32(bytes, absolute + i * 4, false));
                    field.ValueText = "[" + string.Join(", ", field.NumericValues.Select(value => F((float)value))) + "]";
                    break;
                case 14: case 16: case 17: case 18:
                    int componentCount = type == 14 || type == 16 ? 12 : 16;
                    if (!Legacy33RangeFits(ownerSection, fieldSectionOffset, componentCount * 4)) break;
                    for (int i = 0; i < componentCount; i++) field.NumericValues.Add(ReadF32(bytes, absolute + i * 4, false));
                    field.ValueText = $"{Legacy33TypeName(type)} raw numeric components ({componentCount}); no transform semantics inferred";
                    break;
                case 15:
                    for (int i = 0; i < 4; i++) field.NumericValues.Add(ReadF32(bytes, absolute + i * 4, false));
                    field.ValueText = "ROTATION raw numeric components (4)";
                    break;
                case 19:
                    field.ValueText = "ZERO/raw value retained";
                    break;
                case 20: case 21:
                    var pointer = ResolveLegacy33Pointer(ownerMaps, fieldSectionOffset);
                    if (pointer != null && pointer.SectionIndex < 0)
                        pointer.SectionIndex = packfile.Sections.IndexOf(ownerSection);
                    if (pointer == null)
                    {
                        field.ValueText = "null or unresolved pointer";
                        break;
                    }
                    field.TargetSectionIndex = pointer.SectionIndex;
                    field.TargetOffset = pointer.Offset;
                    if (type == 20 && member.SubTypeCode == 2)
                    {
                        string value = ReadLegacy33CString(bytes, packfile, pointer.SectionIndex, pointer.Offset, 4096);
                        field.ValueText = value ?? "unresolved or unterminated CHAR*";
                        break;
                    }
                    objectClasses.TryGetValue((pointer.SectionIndex, (uint)pointer.Offset), out string pointedClass);
                    field.TargetClassName = pointedClass;
                    field.ValueText = $"{field.TargetClassName ?? "object"} -> section {pointer.SectionIndex}, offset 0x{pointer.Offset:X}";
                    break;
                case 22: case 23: case 26: case 27:
                    DecodeLegacy33Array(bytes, packfile, ownerSection, ownerObjectEndOffset, fieldSectionOffset, member,
                        ownerMaps, allMaps, objectClasses, schemas, enumByLocation, field, depth);
                    break;
                case 24:
                    int enumValue = ReadI32(bytes, absolute, false);
                    field.ValueText = enumValue.ToString(CultureInfo.InvariantCulture);
                    if (member.LegacyEnumReferenceSectionIndex.HasValue && member.EnumReferenceOffset >= 0 &&
                        enumByLocation.TryGetValue((member.LegacyEnumReferenceSectionIndex.Value, member.EnumReferenceOffset), out var enumSchema))
                    {
                        field.EnumName = enumSchema.Name;
                        field.EnumValueName = enumSchema.Items.FirstOrDefault(e => e.Value == enumValue)?.Name;
                    }
                    break;
                case 25:
                    field.ValueText = string.IsNullOrWhiteSpace(member.ClassReferenceName)
                        ? "inline structure" : "inline " + member.ClassReferenceName;
                    if (depth < 3 && !string.IsNullOrWhiteSpace(member.ClassReferenceName) &&
                        schemas.ContainsKey(member.ClassReferenceName))
                    {
                        foreach (var nestedSchema in GetLegacy33SchemasForObject(member.ClassReferenceName, schemas))
                        foreach (var child in nestedSchema.Members.OrderBy(m => m.Offset).ThenBy(m => m.Index))
                        {
                            var nested = DecodeLegacy33Field(bytes, packfile, ownerSection,
                                fieldSectionOffset, ownerObjectEndOffset, fieldSectionOffset + child.Offset, child,
                                ownerMaps, allMaps, objectClasses, schemas, enumByLocation,
                                nestedSchema.Name, depth + 1);
                            if (nested != null) field.Children.Add(nested);
                        }
                    }
                    break;
                case 28: field.ValueText = "VARIANT raw bytes retained"; break;
                case 0: case 29: default: field.ValueText = "not decoded; raw bytes retained"; break;
            }
            return field;
        }

        private static void DecodeLegacy33Array(
            byte[] bytes, HkxPackfile packfile, HkxPackfile.Section ownerSection, int ownerObjectEndOffset, int fieldOffset,
            HkxJsonClassMemberSchema member, Legacy33FixupMaps ownerMaps,
            Dictionary<int, Legacy33FixupMaps> allMaps,
            Dictionary<(int Section, uint Offset), string> objectClasses,
            Dictionary<string, HkxJsonClassSchema> schemas,
            Dictionary<(int Section, int Offset), HkxJsonEnumSchema> enumByLocation,
            HkxJsonDecodedField field, int depth)
        {
            var target = ResolveLegacy33Pointer(ownerMaps, fieldOffset);
            if (target != null && target.SectionIndex < 0)
                target.SectionIndex = packfile.Sections.IndexOf(ownerSection);
            int ownerPayloadLength = Legacy33PayloadLength(ownerSection);
            bool simple = member.TypeCode == 26;
            int headerSize = simple ? 8 : 12;
            long absoluteHeaderLong = (long)ownerSection.AbsoluteDataStart + fieldOffset;
            if (fieldOffset < 0 || (long)fieldOffset + headerSize > ownerPayloadLength ||
                absoluteHeaderLong < ownerSection.AbsoluteDataStart || absoluteHeaderLong + headerSize > bytes.Length)
            {
                field.DecodeWarning = $"ARRAY_HEADER_BOUNDS: legacy {headerSize}-byte array header at section offset 0x{fieldOffset:X} extends beyond the section/file payload.";
                return;
            }
            if ((long)fieldOffset + headerSize > ownerObjectEndOffset)
            {
                field.DecodeWarning = $"ARRAY_HEADER_OBJECT_BOUNDS: legacy {headerSize}-byte array header at section offset 0x{fieldOffset:X} extends beyond virtual-object end 0x{ownerObjectEndOffset:X}.";
                return;
            }
            int absolute = (int)absoluteHeaderLong;
            uint count = ReadU32(bytes, absolute + 4, false);
            uint capacityFlags = simple ? 0u : ReadU32(bytes, absolute + 8, false);
            if (target != null)
            {
                field.TargetSectionIndex = target.SectionIndex;
                field.TargetOffset = target.Offset;
            }
            field.ElementCount = count;
            if (!simple) field.CapacityFlags = capacityFlags;
            field.ValueText = target == null
                ? $"count {count}, data pointer null/unresolved" + (simple ? "" : $", capacity/flags 0x{capacityFlags:X8}")
                : $"count {count}, section {target.SectionIndex}, data offset 0x{target.Offset:X}" +
                    (simple ? "" : $", capacity/flags 0x{capacityFlags:X8}");
            if (count == 0) return;
            if (count > 100000)
            {
                field.ElementsTruncated = true;
                field.DecodeWarning = $"ARRAY_COUNT_LIMIT: legacy declared count {count} exceeds the hard decode limit of 100000; no elements were expanded.";
                if (target == null) field.DecodeWarning += " ARRAY_POINTER_UNRESOLVED: the data pointer also has no resolved local/global fixup.";
                return;
            }
            if (target == null)
            {
                field.DecodeWarning = "ARRAY_POINTER_UNRESOLVED: legacy non-empty array has no resolved local/global data-pointer fixup; count/capacity were read from its header.";
                return;
            }
            if (target.SectionIndex < 0 || target.SectionIndex >= packfile.Sections.Count)
            {
                field.DecodeWarning = $"ARRAY_TARGET_SECTION: legacy array target uses invalid section index {target.SectionIndex}.";
                return;
            }
            var arraySection = packfile.Sections[target.SectionIndex];
            int arrayPayloadLength = Legacy33PayloadLength(arraySection);
            long arrayAbsoluteLong = (long)arraySection.AbsoluteDataStart + target.Offset;
            long arrayPayloadEndLong = Math.Min((long)arraySection.AbsoluteDataStart + arrayPayloadLength, bytes.Length);
            if (target.Offset < 0 || target.Offset >= arrayPayloadLength ||
                arrayAbsoluteLong < arraySection.AbsoluteDataStart || arrayAbsoluteLong >= arrayPayloadEndLong)
            {
                field.DecodeWarning = $"ARRAY_DATA_BOUNDS: legacy non-empty array target 0x{target.Offset:X} is outside section {target.SectionIndex} or file payload.";
                return;
            }
            int arrayAbsolute = (int)arrayAbsoluteLong;
            int arrayPayloadEnd = (int)arrayPayloadEndLong;
            int stride = Legacy33FieldWidth(member.SubTypeCode, 0, packfile.PointerSize);
            if (member.SubTypeCode == 25 && !string.IsNullOrWhiteSpace(member.ClassReferenceName) &&
                schemas.TryGetValue(member.ClassReferenceName, out var elementSchema))
                stride = elementSchema.ObjectSize;
            if (member.SubTypeCode == 20 || member.SubTypeCode == 21) stride = packfile.PointerSize;
            if (stride <= 0 || stride > 512)
            {
                field.DecodeWarning = $"ARRAY_STRIDE_UNKNOWN: legacy cannot establish a safe element stride for subtype {member.SubTypeCode} ({member.SubType ?? "unknown"}) and class reference {member.ClassReferenceName ?? "(none)"}.";
                return;
            }
            int available = Math.Max(0, (arrayPayloadEnd - arrayAbsolute) / stride);
            int sampleCount = (int)Math.Min(Math.Min(count, (uint)available), (uint)MaxDecodedArrayElements);
            field.ElementsDecodedCount = sampleCount;
            field.ElementsTruncated = sampleCount < count;
            if (available < count)
                field.DecodeWarning = $"ARRAY_DATA_TRUNCATED: legacy section payload fits only {available} of {count} declared elements at stride {stride}; remaining elements were not read.";
            else if (sampleCount < count)
                field.DecodeWarning = $"ARRAY_SAMPLE_LIMIT: legacy decoded {sampleCount} of {count} elements because the inspection sample limit is {MaxDecodedArrayElements}; remaining bytes stay available in the raw section.";
            if (!allMaps.TryGetValue(target.SectionIndex, out var arrayMaps)) arrayMaps = new Legacy33FixupMaps();

            for (int i = 0; i < sampleCount; i++)
            {
                int itemOffset = target.Offset + i * stride;
                int itemAbsolute = arrayAbsolute + i * stride;
                var item = new HkxJsonArrayElement { Index = i, Offset = itemOffset };
                if (member.SubTypeCode == 25 && !string.IsNullOrWhiteSpace(member.ClassReferenceName) &&
                    schemas.ContainsKey(member.ClassReferenceName))
                {
                    item.ClassName = member.ClassReferenceName;
                    item.RawBytesHex = HexSlice(bytes, itemAbsolute, Math.Min(stride, 128));
                    foreach (var nestedSchema in GetLegacy33SchemasForObject(member.ClassReferenceName, schemas))
                    foreach (var child in nestedSchema.Members.OrderBy(m => m.Offset).ThenBy(m => m.Index))
                    {
                        var nested = DecodeLegacy33Field(bytes, packfile, arraySection, itemOffset,
                            itemOffset + stride, itemOffset + child.Offset, child, arrayMaps, allMaps, objectClasses,
                            schemas, enumByLocation, nestedSchema.Name, depth + 1);
                        if (nested != null) item.Fields.Add(nested);
                    }
                }
                else if (member.SubTypeCode == 20 || member.SubTypeCode == 21)
                {
                    var elementTarget = ResolveLegacy33Pointer(arrayMaps, itemOffset);
                    if (elementTarget != null && elementTarget.SectionIndex < 0)
                        elementTarget.SectionIndex = target.SectionIndex;
                    if (elementTarget != null)
                    {
                        item.TargetSectionIndex = elementTarget.SectionIndex;
                        item.TargetOffset = elementTarget.Offset;
                        objectClasses.TryGetValue((elementTarget.SectionIndex, (uint)elementTarget.Offset), out string elementClass);
                        item.TargetClassName = elementClass;
                        item.ValueText = $"{elementClass ?? "object"} -> section {elementTarget.SectionIndex}, offset 0x{elementTarget.Offset:X}";
                    }
                    item.RawBytesHex = HexSlice(bytes, itemAbsolute, stride);
                }
                else if (member.SubTypeCode == 12 || member.SubTypeCode == 13)
                {
                    for (int j = 0; j < 4; j++) item.NumericValues.Add(ReadF32(bytes, itemAbsolute + j * 4, false));
                    item.ValueText = "[" + string.Join(", ", item.NumericValues.Select(v => v.ToString("R", CultureInfo.InvariantCulture))) + "]";
                }
                else
                {
                    switch (member.SubTypeCode)
                    {
                        case 1: item.ValueText = bytes[itemAbsolute] == 0 ? "false" : "true"; break;
                        case 2: case 3: item.ValueText = unchecked((sbyte)bytes[itemAbsolute]).ToString(CultureInfo.InvariantCulture); break;
                        case 4: item.ValueText = bytes[itemAbsolute].ToString(CultureInfo.InvariantCulture); break;
                        case 5: item.ValueText = ReadI16(bytes, itemAbsolute, false).ToString(CultureInfo.InvariantCulture); break;
                        case 6: item.ValueText = ReadU16(bytes, itemAbsolute, false).ToString(CultureInfo.InvariantCulture); break;
                        case 7: item.ValueText = ReadI32(bytes, itemAbsolute, false).ToString(CultureInfo.InvariantCulture); break;
                        case 8: item.ValueText = ReadU32(bytes, itemAbsolute, false).ToString(CultureInfo.InvariantCulture); break;
                        case 11: item.ValueText = ReadF32(bytes, itemAbsolute, false).ToString("R", CultureInfo.InvariantCulture); break;
                        case 12: case 13:
                            for (int j = 0; j < 4; j++) item.NumericValues.Add(ReadF32(bytes, itemAbsolute + j * 4, false));
                            break;
                        default: item.RawBytesHex = HexSlice(bytes, itemAbsolute, Math.Min(stride, 64)); break;
                    }
                }
                field.Elements.Add(item);
            }
        }

        private static List<HkxJsonClassSchema> GetLegacy33SchemasForObject(
            string className, Dictionary<string, HkxJsonClassSchema> schemas)
        {
            var result = new List<HkxJsonClassSchema>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            void Add(string name)
            {
                if (string.IsNullOrWhiteSpace(name) || !seen.Add(name)) return;
                if (!schemas.TryGetValue(name, out var schema)) return;
                result.Add(schema);
                Add(schema.ParentClassName);
            }
            Add(className);
            return result;
        }

        private static Dictionary<int, Legacy33FixupMaps> BuildLegacy33FixupMaps(HkxJsonPackfile packfile)
        {
            var result = new Dictionary<int, Legacy33FixupMaps>();
            foreach (var group in packfile.LocalFixups.GroupBy(f => f.SourceSectionIndex))
            {
                if (!result.TryGetValue(group.Key, out var maps))
                    maps = result[group.Key] = new Legacy33FixupMaps();
                foreach (var fixup in group)
                    if (fixup.SourceOffset <= int.MaxValue && fixup.TargetOffset <= int.MaxValue)
                        maps.Local[(int)fixup.SourceOffset] = (int)fixup.TargetOffset;
            }
            foreach (var group in packfile.GlobalFixups.GroupBy(f => f.SourceSectionIndex))
            {
                if (!result.TryGetValue(group.Key, out var maps))
                    maps = result[group.Key] = new Legacy33FixupMaps();
                foreach (var fixup in group)
                    if (fixup.SourceOffset <= int.MaxValue && fixup.TargetOffset <= int.MaxValue)
                        maps.Global[(int)fixup.SourceOffset] = new Legacy33Pointer
                        {
                            SectionIndex = fixup.TargetSectionIndex,
                            Offset = (int)fixup.TargetOffset
                        };
            }
            return result;
        }

        private static Legacy33Pointer ResolveLegacy33Pointer(
            Dictionary<int, Legacy33FixupMaps> maps, int sourceSectionIndex, int sourceOffset)
        {
            if (!maps.TryGetValue(sourceSectionIndex, out var sectionMaps)) return null;
            var pointer = ResolveLegacy33Pointer(sectionMaps, sourceOffset);
            if (pointer != null && pointer.SectionIndex < 0) pointer.SectionIndex = sourceSectionIndex;
            return pointer;
        }

        private static Legacy33Pointer ResolveLegacy33Pointer(Legacy33FixupMaps maps, int sourceOffset)
        {
            if (maps == null) return null;
            if (maps.Local.TryGetValue(sourceOffset, out int localTarget))
                return new Legacy33Pointer { SectionIndex = -1, Offset = localTarget };
            return maps.Global.TryGetValue(sourceOffset, out var globalTarget)
                ? new Legacy33Pointer { SectionIndex = globalTarget.SectionIndex, Offset = globalTarget.Offset }
                : null;
        }

        private static Legacy33Pointer ResolveLegacy33Pointer(Dictionary<int, Legacy33FixupMaps> maps, int sourceSectionIndex, int sourceOffset, bool requireSection)
        {
            var result = ResolveLegacy33Pointer(maps, sourceSectionIndex, sourceOffset);
            if (result != null && result.SectionIndex < 0) result.SectionIndex = sourceSectionIndex;
            return result;
        }

        private static string ResolveLegacy33ClassName(Legacy33Pointer pointer, Dictionary<(int Section, int Offset), string> classByLocation)
        {
            if (pointer == null || pointer.SectionIndex < 0) return null;
            return classByLocation.TryGetValue((pointer.SectionIndex, pointer.Offset), out string value) ? value : null;
        }

        private static string ReadLegacy33PointerString(byte[] bytes, HkxPackfile packfile, Legacy33Pointer pointer)
        {
            return pointer == null || pointer.SectionIndex < 0
                ? null : ReadLegacy33CString(bytes, packfile, pointer.SectionIndex, pointer.Offset, 4096);
        }

        private static string ReadLegacy33CString(byte[] bytes, HkxPackfile packfile, int sectionIndex, int offset, int maxLength)
        {
            if (sectionIndex < 0 || sectionIndex >= packfile.Sections.Count || offset < 0) return null;
            var section = packfile.Sections[sectionIndex];
            int payloadLength = Legacy33PayloadLength(section);
            if (offset >= payloadLength) return null;
            int absolute = section.AbsoluteDataStart + offset;
            int absoluteEnd = section.AbsoluteDataStart + Math.Min(payloadLength, offset + Math.Max(1, maxLength));
            int end = absolute;
            while (end < absoluteEnd && bytes[end] != 0)
            {
                byte b = bytes[end];
                if (b > 0x7E || (b < 0x20 && b != 0x09 && b != 0x0A && b != 0x0D)) return null;
                end++;
            }
            if (end >= absoluteEnd || end == absolute) return end == absolute ? string.Empty : null;
            return Encoding.ASCII.GetString(bytes, absolute, end - absolute);
        }

        private static int Legacy33PayloadLength(HkxPackfile.Section section)
        {
            int end = section.EndOffset;
            if (section.LocalFixupsOffset > 0 && section.LocalFixupsOffset <= end)
                end = section.LocalFixupsOffset;
            return Math.Max(0, end);
        }

        private static bool Legacy33RangeFits(HkxPackfile.Section section, int offset, int length)
        {
            if (offset < 0 || length < 0) return false;
            return (long)offset + length <= Legacy33PayloadLength(section);
        }

        private static int Legacy33FieldWidth(int typeCode, int subTypeCode, int pointerSize)
        {
            switch (typeCode)
            {
                case 1: case 2: case 3: case 4: return 1;
                case 5: case 6: return 2;
                case 7: case 8: case 11: case 19: case 24: return 4;
                case 9: case 10: return 8;
                case 12: case 13: return 16;
                case 14: return 48;
                case 15: return 16;
                case 16: return 48;
                case 17: case 18: return 64;
                case 20: case 21: return pointerSize;
                case 22: case 23: case 27: return 12;
                case 25: return 4;
                case 26: return 8;
                case 28: return pointerSize * 2;
                default: return 0;
            }
        }

        private static string Legacy33TypeName(int code) =>
            code >= 0 && code < Legacy33TypeNames.Length ? Legacy33TypeNames[code] : $"UNKNOWN_{code}";

        private static void PopulateLegacy33CollisionBodies(byte[] bytes, HkxPackfile packfile,
            HkxJsonPackfile packfileJson, HkxCollisionDocument document)
        {
            var maps = BuildLegacy33FixupMaps(packfileJson);
            int dataIndex = packfile.Sections.FindIndex(s => s.Tag == "__data__");
            if (dataIndex < 0) return;
            var dataSection = packfile.Sections[dataIndex];
            var schemas = packfileJson.ClassSchemas.Where(s => !string.IsNullOrWhiteSpace(s.Name))
                .GroupBy(s => s.Name, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            var objects = packfileJson.VirtualObjects
                .Where(o => o.ObjectOffset <= int.MaxValue)
                .GroupBy(o => (o.SectionIndex, o.ObjectOffset))
                .ToDictionary(g => g.Key, g => g.First());
            document.LegacyCollisionBodies ??= new List<HkxJsonLegacyCollisionBody>();
            var bodies = packfileJson.VirtualObjects
                .Where(o => o.SectionIndex == dataIndex && o.ClassName == "hkRigidBody")
                .OrderBy(o => o.ObjectOffset).ToList();

            foreach (var bodyObject in bodies)
            {
                int bodyOffset = checked((int)bodyObject.ObjectOffset);
                if (!TryLegacy33FindMember("hkRigidBody", "collidable", schemas, out _, out var collidableMember) ||
                    string.IsNullOrWhiteSpace(collidableMember.ClassReferenceName)) continue;
                if (!TryLegacy33FindMember(collidableMember.ClassReferenceName, "shape", schemas, out _, out var shapeMember) ||
                    shapeMember.TypeCode != 20 || shapeMember.SubTypeCode != 25) continue;
                int shapePointerOffset = checked(bodyOffset + collidableMember.Offset + shapeMember.Offset);
                Legacy33Pointer shapeTarget = ResolveLegacy33Pointer(maps, dataIndex, shapePointerOffset, true);
                if (shapeTarget == null || shapeTarget.SectionIndex < 0 || shapeTarget.SectionIndex >= packfile.Sections.Count) continue;
                if (!objects.TryGetValue((shapeTarget.SectionIndex, (uint)shapeTarget.Offset), out var shapeObject) ||
                    shapeObject.ClassName != "hkConvexVerticesShape") continue;

                var shapeSection = packfile.Sections[shapeTarget.SectionIndex];
                int shapeOffset = shapeTarget.Offset;
                if (!TryLegacy33ReadConvexVertices(bytes, packfile, shapeSection, shapeOffset, schemas, maps,
                    out var geometry, out string geometryError))
                    throw new InvalidDataException($"Legacy body 0x{bodyOffset:X} has a reflected convex-vertices shape that could not be decoded: {geometryError}");

                string bodyName = null;
                if (TryLegacy33FindMember("hkRigidBody", "name", schemas, out _, out var nameMember))
                {
                    var namePointer = ResolveLegacy33Pointer(maps, dataIndex, bodyOffset + nameMember.Offset, true);
                    bodyName = ReadLegacy33PointerString(bytes, packfile, namePointer);
                }

                int? motionOffset = null;
                string motionClass = null;
                List<double> motionRaw = null;
                if (TryLegacy33FindMember("hkRigidBody", "motion", schemas, out _, out var motionMember))
                {
                    var motionPointer = ResolveLegacy33Pointer(maps, dataIndex, bodyOffset + motionMember.Offset, true);
                    if (motionPointer != null && objects.TryGetValue((motionPointer.SectionIndex, (uint)motionPointer.Offset), out var motionObject))
                    {
                        motionOffset = motionPointer.Offset;
                        motionClass = motionObject.ClassName;
                        if (TryLegacy33ReadMotionTransform(bytes, packfile, motionPointer, motionClass, schemas, out var raw))
                            motionRaw = raw;
                    }
                }

                document.LegacyCollisionBodies.Add(new HkxJsonLegacyCollisionBody
                {
                    BodyObjectOffset = bodyOffset,
                    BodyClassName = bodyObject.ClassName,
                    BodyName = bodyName,
                    ShapeObjectOffset = shapeOffset,
                    ShapeSectionIndex = shapeTarget.SectionIndex,
                    ShapeClassName = shapeObject.ClassName,
                    ShapeLocalGeometry = geometry,
                    MotionObjectOffset = motionOffset,
                    MotionClassName = motionClass,
                    MotionTransformRawFloats = motionRaw,
                    CoordinateSpace = "Shape-local coordinates only. Motion data is retained as raw floats and is not applied."
                });
            }
        }


        private static void PopulateLegacy33CollisionMeshBodies(byte[] bytes, HkxPackfile packfile,
            HkxJsonPackfile packfileJson, HkxCollisionDocument document)
        {
            var maps = BuildLegacy33FixupMaps(packfileJson);
            int dataIndex = packfile.Sections.FindIndex(s => s.Tag == "__data__");
            if (dataIndex < 0) return;
            var schemas = packfileJson.ClassSchemas.Where(s => !string.IsNullOrWhiteSpace(s.Name))
                .GroupBy(s => s.Name, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            var objects = packfileJson.VirtualObjects
                .Where(o => o.ObjectOffset <= int.MaxValue)
                .GroupBy(o => (o.SectionIndex, o.ObjectOffset))
                .ToDictionary(g => g.Key, g => g.First());
            document.LegacyCollisionMeshBodies ??= new List<HkxJsonLegacyCollisionMeshBody>();

            if (!TryLegacy33FindMember("hkRigidBody", "collidable", schemas, out _, out var collidableMember) ||
                string.IsNullOrWhiteSpace(collidableMember.ClassReferenceName) ||
                !TryLegacy33FindMember(collidableMember.ClassReferenceName, "shape", schemas, out _, out var shapeMember) ||
                shapeMember.TypeCode != 20 || shapeMember.SubTypeCode != 25 ||
                !TryLegacy33FindMember("hkMoppBvTreeShape", "shapeCollection", schemas, out _, out var collectionMember) ||
                collectionMember.TypeCode != 20 || collectionMember.SubTypeCode != 25 ||
                !TryLegacy33FindMember("hkMoppBvTreeShape", "code", schemas, out _, out var codeMember) ||
                codeMember.TypeCode != 20 || codeMember.SubTypeCode != 25)
                return;

            var bodies = packfileJson.VirtualObjects
                .Where(o => o.SectionIndex == dataIndex && o.ClassName == "hkRigidBody")
                .OrderBy(o => o.ObjectOffset).ToList();
            foreach (var bodyObject in bodies)
            {
                int bodyOffset = checked((int)bodyObject.ObjectOffset);
                int shapePointerOffset = checked(bodyOffset + collidableMember.Offset + shapeMember.Offset);
                var moppPointer = ResolveLegacy33Pointer(maps, dataIndex, shapePointerOffset, true);
                if (moppPointer == null || moppPointer.SectionIndex < 0 || moppPointer.SectionIndex >= packfile.Sections.Count)
                    continue;
                if (!objects.TryGetValue((moppPointer.SectionIndex, (uint)moppPointer.Offset), out var moppObject) ||
                    !string.Equals(moppObject.ClassName, "hkMoppBvTreeShape", StringComparison.Ordinal))
                    continue;

                int meshPointerOffset = checked(moppPointer.Offset + collectionMember.Offset);
                var meshPointer = ResolveLegacy33Pointer(maps, moppPointer.SectionIndex, meshPointerOffset, true);
                int codePointerOffset = checked(moppPointer.Offset + codeMember.Offset);
                var codePointer = ResolveLegacy33Pointer(maps, moppPointer.SectionIndex, codePointerOffset, true);
                if (meshPointer == null || codePointer == null || meshPointer.SectionIndex < 0 || codePointer.SectionIndex < 0 ||
                    !objects.TryGetValue((meshPointer.SectionIndex, (uint)meshPointer.Offset), out var meshObject) ||
                    !objects.TryGetValue((codePointer.SectionIndex, (uint)codePointer.Offset), out var codeObject) ||
                    !string.Equals(meshObject.ClassName, "hkSimpleMeshShape", StringComparison.Ordinal) ||
                    !string.Equals(codeObject.ClassName, "hkMoppCode", StringComparison.Ordinal))
                    throw new InvalidDataException($"Legacy MOPP body 0x{bodyOffset:X} has unresolved shapeCollection or code fixups.");

                var meshSection = packfile.Sections[meshPointer.SectionIndex];
                if (!TryLegacy33ReadSimpleMesh(bytes, packfile, meshSection, meshPointer.Offset, schemas, maps,
                    out var meshGeometry, out string meshError))
                    throw new InvalidDataException($"Legacy MOPP body 0x{bodyOffset:X} simple mesh could not be decoded: {meshError}");

                var codeSection = packfile.Sections[codePointer.SectionIndex];
                if (!TryLegacy33ReadMoppCode(bytes, packfile, codeSection, codePointer.Offset, schemas, maps,
                    out int codeByteCount, out string codeSha256, out List<double> rawInfo, out string codeError))
                    throw new InvalidDataException($"Legacy MOPP body 0x{bodyOffset:X} code metadata could not be decoded: {codeError}");

                string bodyName = null;
                if (TryLegacy33FindMember("hkRigidBody", "name", schemas, out _, out var nameMember))
                {
                    var namePointer = ResolveLegacy33Pointer(maps, dataIndex, bodyOffset + nameMember.Offset, true);
                    bodyName = ReadLegacy33PointerString(bytes, packfile, namePointer);
                }
                int? motionOffset = null;
                string motionClass = null;
                List<double> motionRaw = null;
                if (TryLegacy33FindMember("hkRigidBody", "motion", schemas, out _, out var motionMember))
                {
                    var motionPointer = ResolveLegacy33Pointer(maps, dataIndex, bodyOffset + motionMember.Offset, true);
                    if (motionPointer != null && objects.TryGetValue((motionPointer.SectionIndex, (uint)motionPointer.Offset), out var motionObject))
                    {
                        motionOffset = motionPointer.Offset;
                        motionClass = motionObject.ClassName;
                        if (TryLegacy33ReadMotionTransform(bytes, packfile, motionPointer, motionClass, schemas, out var raw))
                            motionRaw = raw;
                    }
                }

                document.LegacyCollisionMeshBodies.Add(new HkxJsonLegacyCollisionMeshBody
                {
                    BodyObjectOffset = bodyOffset,
                    BodyClassName = bodyObject.ClassName,
                    BodyName = bodyName,
                    MoppShapeObjectOffset = moppPointer.Offset,
                    MoppShapeSectionIndex = moppPointer.SectionIndex,
                    MeshObjectOffset = meshPointer.Offset,
                    MeshSectionIndex = meshPointer.SectionIndex,
                    MoppCodeObjectOffset = codePointer.Offset,
                    MoppCodeSectionIndex = codePointer.SectionIndex,
                    ShapeCollectionClassName = meshObject.ClassName,
                    MoppCodeClassName = codeObject.ClassName,
                    MeshLocalGeometry = meshGeometry,
                    MoppCodeDataByteCount = codeByteCount,
                    MoppCodeDataSha256 = codeSha256,
                    MoppCodeInfoOffsetRawVector4 = rawInfo,
                    MotionObjectOffset = motionOffset,
                    MotionClassName = motionClass,
                    MotionTransformRawFloats = motionRaw,
                    CoordinateSpace = "Mesh-local/raw data only. MOPP bytecode and CodeInfo offset are retained as opaque/raw values; no transform or world-space semantics are inferred."
                });
            }
        }

        private static bool TryLegacy33ReadSimpleMesh(byte[] bytes, HkxPackfile packfile,
            HkxPackfile.Section section, int meshOffset, Dictionary<string, HkxJsonClassSchema> schemas,
            Dictionary<int, Legacy33FixupMaps> maps, out HkxJsonLegacySimpleMeshGeometry geometry, out string error)
        {
            geometry = null;
            error = null;
            if (!schemas.TryGetValue("hkSimpleMeshShape", out var schema) || schema.ObjectSize != 56)
            {
                error = "hkSimpleMeshShape 56-byte reflection schema is absent";
                return false;
            }
            HkxJsonClassMemberSchema Member(string name) => schema.Members.FirstOrDefault(m => m.Name == name);
            var verticesMember = Member("vertices");
            var trianglesMember = Member("triangles");
            var materialMember = Member("materialIndices");
            var radiusMember = Member("radius");
            if (verticesMember == null || trianglesMember == null || materialMember == null || radiusMember == null ||
                verticesMember.TypeCode != 22 || verticesMember.SubTypeCode != 12 || verticesMember.Offset != 16 ||
                trianglesMember.TypeCode != 22 || trianglesMember.SubTypeCode != 25 || trianglesMember.Offset != 28 ||
                trianglesMember.ClassReferenceName != "hkSimpleMeshShapeTriangle" ||
                materialMember.TypeCode != 22 || materialMember.SubTypeCode != 4 || materialMember.Offset != 40 ||
                radiusMember.TypeCode != 11 || radiusMember.Offset != 52 ||
                !schemas.TryGetValue("hkSimpleMeshShapeTriangle", out var triangleSchema) || triangleSchema.ObjectSize != 12)
            {
                error = "simple-mesh or 12-byte legacy triangle schema differs from observed Home Havok 3.3 layout";
                return false;
            }
            if (!Legacy33RangeFits(section, meshOffset, schema.ObjectSize))
            {
                error = "simple-mesh object exceeds its section payload";
                return false;
            }
            HkxJsonClassMemberSchema TriangleMember(string name) => triangleSchema.Members.FirstOrDefault(m => m.Name == name);
            var aMember = TriangleMember("a");
            var bMember = TriangleMember("b");
            var cMember = TriangleMember("c");
            if (aMember == null || bMember == null || cMember == null ||
                aMember.TypeCode != 7 || aMember.Offset != 0 || bMember.TypeCode != 7 || bMember.Offset != 4 ||
                cMember.TypeCode != 7 || cMember.Offset != 8)
            {
                error = "legacy simple-mesh triangle members are not three INT32 indices";
                return false;
            }
            if (!maps.TryGetValue(packfile.Sections.IndexOf(section), out var sectionMaps))
                sectionMaps = new Legacy33FixupMaps();

            bool ReadArray(HkxJsonClassMemberSchema member, int stride, int maxCount, out Legacy33Pointer pointer,
                out int count, out HkxPackfile.Section targetSection, out string arrayError)
            {
                pointer = null;
                count = 0;
                targetSection = null;
                arrayError = null;
                int header = section.AbsoluteDataStart + meshOffset + member.Offset;
                if (!Legacy33RangeFits(section, meshOffset + member.Offset, 12))
                {
                    arrayError = member.Name + " array header exceeds mesh object";
                    return false;
                }
                uint rawCount = ReadU32(bytes, header + 4, false);
                if (rawCount > maxCount)
                {
                    arrayError = member.Name + " array count exceeds safe bound";
                    return false;
                }
                count = checked((int)rawCount);
                pointer = ResolveLegacy33Pointer(sectionMaps, meshOffset + member.Offset);
                if (count == 0) return true;
                if (pointer == null)
                {
                    arrayError = member.Name + " array has no local/global pointer fixup";
                    return false;
                }
                if (pointer.SectionIndex < 0) pointer.SectionIndex = packfile.Sections.IndexOf(section);
                if (pointer.SectionIndex < 0 || pointer.SectionIndex >= packfile.Sections.Count || pointer.Offset < 0)
                {
                    arrayError = member.Name + " array points to an invalid section or offset";
                    return false;
                }
                targetSection = packfile.Sections[pointer.SectionIndex];
                long byteLength = (long)count * stride;
                if (byteLength > int.MaxValue || !Legacy33RangeFits(targetSection, pointer.Offset, (int)byteLength))
                {
                    arrayError = member.Name + " array exceeds target section payload";
                    return false;
                }
                return true;
            }

            if (!ReadArray(verticesMember, 16, 1000000, out var verticesPointer, out int vertexCount, out var verticesSection, out error) ||
                !ReadArray(trianglesMember, 12, 1000000, out var trianglesPointer, out int triangleCount, out var trianglesSection, out error) ||
                !ReadArray(materialMember, 1, 1000000, out var materialPointer, out int materialCount, out var materialSection, out error))
                return false;

            int meshAbsolute = section.AbsoluteDataStart + meshOffset;
            double radius = ReadF32(bytes, meshAbsolute + radiusMember.Offset, false);
            if (!double.IsFinite(radius) || radius < 0)
            {
                error = "simple-mesh radius is non-finite or negative";
                return false;
            }
            var vertices = new List<List<double>>(vertexCount);
            if (vertexCount > 0)
            {
                int baseAbsolute = verticesSection.AbsoluteDataStart + verticesPointer.Offset;
                for (int i = 0; i < vertexCount; i++)
                {
                    int at = baseAbsolute + i * 16;
                    var vector = new List<double>(4)
                    {
                        ReadF32(bytes, at, false), ReadF32(bytes, at + 4, false),
                        ReadF32(bytes, at + 8, false), ReadF32(bytes, at + 12, false)
                    };
                    if (vector.Any(value => !double.IsFinite(value)))
                    {
                        error = "simple-mesh vertices contain a non-finite VECTOR4 component";
                        return false;
                    }
                    vertices.Add(vector);
                }
            }
            var triangles = new List<HkxJsonLegacySimpleMeshTriangle>(triangleCount);
            if (triangleCount > 0)
            {
                int baseAbsolute = trianglesSection.AbsoluteDataStart + trianglesPointer.Offset;
                for (int i = 0; i < triangleCount; i++)
                {
                    int at = baseAbsolute + i * 12;
                    int a = ReadI32(bytes, at, false);
                    int b = ReadI32(bytes, at + 4, false);
                    int c = ReadI32(bytes, at + 8, false);
                    if (a < 0 || b < 0 || c < 0 || a >= vertexCount || b >= vertexCount || c >= vertexCount)
                    {
                        error = "legacy simple-mesh triangle contains an index outside its vertex array";
                        return false;
                    }
                    triangles.Add(new HkxJsonLegacySimpleMeshTriangle { A = a, B = b, C = c });
                }
            }
            var materialIndices = new List<int>(materialCount);
            if (materialCount > 0)
            {
                int baseAbsolute = materialSection.AbsoluteDataStart + materialPointer.Offset;
                for (int i = 0; i < materialCount; i++) materialIndices.Add(bytes[baseAbsolute + i]);
            }
            geometry = new HkxJsonLegacySimpleMeshGeometry
            {
                GeometryType = "hkSimpleMeshShape",
                CoordinateSpace = "mesh-local/raw; no transforms applied",
                VertexCount = vertexCount,
                TriangleCount = triangleCount,
                MaterialIndexCount = materialCount,
                Radius = radius,
                VerticesVector4 = vertices,
                Triangles = triangles,
                MaterialIndices = materialIndices
            };
            return true;
        }

        private static bool TryLegacy33ReadMoppCode(byte[] bytes, HkxPackfile packfile,
            HkxPackfile.Section section, int codeOffset, Dictionary<string, HkxJsonClassSchema> schemas,
            Dictionary<int, Legacy33FixupMaps> maps, out int byteCount, out string dataSha256,
            out List<double> rawInfo, out string error)
        {
            byteCount = 0;
            dataSha256 = null;
            rawInfo = null;
            error = null;
            if (!schemas.TryGetValue("hkMoppCode", out var schema))
            {
                error = "hkMoppCode reflection schema is absent";
                return false;
            }
            var dataMember = schema.Members.FirstOrDefault(m => m.Name == "data");
            var infoMember = schema.Members.FirstOrDefault(m => m.Name == "info");
            if (dataMember == null || dataMember.TypeCode != 22 || dataMember.SubTypeCode != 4 || dataMember.Offset != 32 ||
                infoMember == null || infoMember.TypeCode != 25 || infoMember.Offset != 16 ||
                !schemas.TryGetValue("hkMoppCodeCodeInfo", out var infoSchema))
            {
                error = "hkMoppCode data/info schema differs from observed Home Havok 3.3 layout";
                return false;
            }
            var offsetMember = infoSchema.Members.FirstOrDefault(m => m.Name == "offset");
            if (offsetMember == null || offsetMember.TypeCode != 12 || offsetMember.Offset != 0 ||
                !Legacy33RangeFits(section, codeOffset, schema.ObjectSize) ||
                !Legacy33RangeFits(section, codeOffset + infoMember.Offset + offsetMember.Offset, 16))
            {
                error = "hkMoppCodeCodeInfo.offset is not the expected inline VECTOR4";
                return false;
            }
            if (!maps.TryGetValue(packfile.Sections.IndexOf(section), out var sectionMaps))
                sectionMaps = new Legacy33FixupMaps();
            int fieldOffset = codeOffset + dataMember.Offset;
            if (!Legacy33RangeFits(section, fieldOffset, 12))
            {
                error = "hkMoppCode.data array header exceeds object payload";
                return false;
            }
            uint rawCount = ReadU32(bytes, section.AbsoluteDataStart + fieldOffset + 4, false);
            if (rawCount == 0 || rawCount > 100000000)
            {
                error = "hkMoppCode.data byte count is empty or exceeds safe bound";
                return false;
            }
            var pointer = ResolveLegacy33Pointer(sectionMaps, fieldOffset);
            if (pointer == null)
            {
                error = "hkMoppCode.data has no local/global fixup";
                return false;
            }
            if (pointer.SectionIndex < 0) pointer.SectionIndex = packfile.Sections.IndexOf(section);
            if (pointer.SectionIndex < 0 || pointer.SectionIndex >= packfile.Sections.Count || pointer.Offset < 0)
            {
                error = "hkMoppCode.data points to an invalid section or offset";
                return false;
            }
            var dataSection = packfile.Sections[pointer.SectionIndex];
            byteCount = checked((int)rawCount);
            if (!Legacy33RangeFits(dataSection, pointer.Offset, byteCount))
            {
                error = "hkMoppCode.data bytecode exceeds target section payload";
                return false;
            }
            byte[] codeBytes = new byte[byteCount];
            Buffer.BlockCopy(bytes, dataSection.AbsoluteDataStart + pointer.Offset, codeBytes, 0, byteCount);
            dataSha256 = Sha256(codeBytes);
            int infoAbsolute = section.AbsoluteDataStart + codeOffset + infoMember.Offset + offsetMember.Offset;
            rawInfo = new List<double>(4);
            for (int i = 0; i < 4; i++)
            {
                double value = ReadF32(bytes, infoAbsolute + i * 4, false);
                if (!double.IsFinite(value))
                {
                    error = "hkMoppCodeCodeInfo.offset contains a non-finite raw float";
                    return false;
                }
                rawInfo.Add(value);
            }
            return true;
        }

        private static bool TryLegacy33FindMember(string className, string memberName,
            Dictionary<string, HkxJsonClassSchema> schemas, out HkxJsonClassSchema declaringSchema,
            out HkxJsonClassMemberSchema member)
        {
            foreach (var schema in GetLegacy33SchemasForObject(className, schemas))
            {
                var found = schema.Members.FirstOrDefault(m => string.Equals(m.Name, memberName, StringComparison.Ordinal));
                if (found != null)
                {
                    declaringSchema = schema;
                    member = found;
                    return true;
                }
            }
            declaringSchema = null;
            member = null;
            return false;
        }

        private static bool TryLegacy33ReadConvexVertices(byte[] bytes, HkxPackfile packfile,
            HkxPackfile.Section section, int shapeOffset, Dictionary<string, HkxJsonClassSchema> schemas,
            Dictionary<int, Legacy33FixupMaps> maps, out HkxJsonLegacyConvexGeometry geometry, out string error)
        {
            geometry = null;
            error = null;
            if (!schemas.TryGetValue("hkConvexVerticesShape", out var shapeSchema))
            {
                error = "hkConvexVerticesShape reflection schema is absent";
                return false;
            }
            HkxJsonClassMemberSchema Member(string name) => shapeSchema.Members.FirstOrDefault(m => m.Name == name);
            var halfMember = Member("aabbHalfExtents");
            var centerMember = Member("aabbCenter");
            var verticesMember = Member("rotatedVertices");
            var countMember = Member("numVertices");
            var planesMember = Member("planeEquations");
            if (halfMember == null || centerMember == null || verticesMember == null || countMember == null || planesMember == null ||
                halfMember.TypeCode != 12 || centerMember.TypeCode != 12 || verticesMember.TypeCode != 22 ||
                verticesMember.SubTypeCode != 25 || countMember.TypeCode != 7 || planesMember.TypeCode != 22 || planesMember.SubTypeCode != 12)
            {
                error = "convex-vertices member names or type codes do not match the observed reflected layout";
                return false;
            }
            if (!Legacy33RangeFits(section, shapeOffset, shapeSchema.ObjectSize))
            {
                error = "shape object exceeds its section payload";
                return false;
            }
            int absolute = section.AbsoluteDataStart + shapeOffset;
            var half = new List<double>(4);
            var center = new List<double>(4);
            for (int i = 0; i < 4; i++)
            {
                half.Add(ReadF32(bytes, absolute + halfMember.Offset + i * 4, false));
                center.Add(ReadF32(bytes, absolute + centerMember.Offset + i * 4, false));
            }
            int vertexCount = ReadI32(bytes, absolute + countMember.Offset, false);
            if (vertexCount < 0 || vertexCount > 100000)
            {
                error = "vertex count is outside the safe bound";
                return false;
            }
            if (!maps.TryGetValue(packfile.Sections.IndexOf(section), out var sectionMaps))
                sectionMaps = new Legacy33FixupMaps();
            int verticesFieldOffset = shapeOffset + verticesMember.Offset;
            var verticesPointer = ResolveLegacy33Pointer(sectionMaps, verticesFieldOffset);
            if (verticesPointer != null && verticesPointer.SectionIndex < 0)
                verticesPointer.SectionIndex = packfile.Sections.IndexOf(section);
            if (vertexCount > 0 && verticesPointer == null)
            {
                error = "rotatedVertices array has no local/global fixup";
                return false;
            }
            int vertexGroupCount = vertexCount == 0 ? 0 : (vertexCount + 3) / 4;
            if (verticesPointer != null)
            {
                uint declaredGroups = ReadU32(bytes, absolute + verticesMember.Offset + 4, false);
                if (declaredGroups != vertexGroupCount)
                {
                    error = $"rotatedVertices group count {declaredGroups} does not equal ceil(numVertices/4) {vertexGroupCount}";
                    return false;
                }
            }
            var vertices = new List<HkxJsonVector3>();
            if (vertexGroupCount > 0)
            {
                if (verticesPointer.SectionIndex < 0 || verticesPointer.SectionIndex >= packfile.Sections.Count || verticesPointer.Offset < 0)
                {
                    error = "rotatedVertices pointer targets an invalid section or offset";
                    return false;
                }
                var arraySection = packfile.Sections[verticesPointer.SectionIndex];
                if (!Legacy33RangeFits(arraySection, verticesPointer.Offset, checked(vertexGroupCount * 48)))
                {
                    error = "rotatedVertices array exceeds its target section payload";
                    return false;
                }
                for (int i = 0; i < vertexCount; i++)
                {
                    int groupOffset = verticesPointer.Offset + (i / 4) * 48;
                    int lane = i % 4;
                    int groupAbsolute = arraySection.AbsoluteDataStart + groupOffset;
                    double x = ReadF32(bytes, groupAbsolute + lane * 4, false);
                    double y = ReadF32(bytes, groupAbsolute + 16 + lane * 4, false);
                    double z = ReadF32(bytes, groupAbsolute + 32 + lane * 4, false);
                    if (!double.IsFinite(x) || !double.IsFinite(y) || !double.IsFinite(z))
                    {
                        error = "rotatedVertices contains a non-finite xyz coordinate";
                        return false;
                    }
                    vertices.Add(new HkxJsonVector3(x, y, z));
                }
            }

            int planesFieldOffset = shapeOffset + planesMember.Offset;
            var planesPointer = ResolveLegacy33Pointer(sectionMaps, planesFieldOffset);
            if (planesPointer != null && planesPointer.SectionIndex < 0)
                planesPointer.SectionIndex = packfile.Sections.IndexOf(section);
            uint planeCount = ReadU32(bytes, absolute + planesMember.Offset + 4, false);
            if (planeCount > 100000 || (planeCount > 0 && planesPointer == null))
            {
                error = "planeEquations count or pointer is invalid";
                return false;
            }
            var planes = new List<List<double>>();
            if (planeCount > 0)
            {
                if (planesPointer.SectionIndex < 0 || planesPointer.SectionIndex >= packfile.Sections.Count || planesPointer.Offset < 0)
                {
                    error = "planeEquations pointer targets an invalid section or offset";
                    return false;
                }
                var planeSection = packfile.Sections[planesPointer.SectionIndex];
                if (!Legacy33RangeFits(planeSection, planesPointer.Offset, checked((int)planeCount * 16)))
                {
                    error = "planeEquations array exceeds its target section payload";
                    return false;
                }
                for (int i = 0; i < (int)planeCount; i++)
                {
                    int at = planeSection.AbsoluteDataStart + planesPointer.Offset + i * 16;
                    var plane = new List<double>
                    {
                        ReadF32(bytes, at, false), ReadF32(bytes, at + 4, false),
                        ReadF32(bytes, at + 8, false), ReadF32(bytes, at + 12, false)
                    };
                    if (plane.Any(value => !double.IsFinite(value)))
                    {
                        error = "planeEquations contains a non-finite value";
                        return false;
                    }
                    planes.Add(plane);
                }
            }

            for (int i = 0; i < 3; i++)
            {
                if (!double.IsFinite(half[i]) || !double.IsFinite(center[i]) || half[i] < 0)
                {
                    error = "shape-local AABB values are non-finite or have negative half-extents";
                    return false;
                }
            }
            const double tolerance = 0.00005;
            foreach (var vertex in vertices)
            {
                if (Math.Abs(vertex.X - center[0]) > half[0] + tolerance ||
                    Math.Abs(vertex.Y - center[1]) > half[1] + tolerance ||
                    Math.Abs(vertex.Z - center[2]) > half[2] + tolerance)
                {
                    error = "a decoded shape-local vertex lies outside the declared local AABB";
                    return false;
                }
            }
            geometry = new HkxJsonLegacyConvexGeometry
            {
                GeometryType = "hkConvexVerticesShape",
                CoordinateSpace = "shape-local",
                AabbHalfExtents = half,
                AabbCenter = center,
                DeclaredVertexCount = vertexCount,
                VertexArrayGroupCount = vertexGroupCount,
                PlaneCount = (int)planeCount,
                Vertices = vertices,
                PlaneEquations = planes
            };
            return true;
        }

        private static bool TryLegacy33ReadMotionTransform(byte[] bytes, HkxPackfile packfile,
            Legacy33Pointer motionPointer, string motionClass,
            Dictionary<string, HkxJsonClassSchema> schemas, out List<double> rawFloats)
        {
            rawFloats = null;
            if (!TryLegacy33FindMember(motionClass, "motionState", schemas, out _, out var stateMember) ||
                stateMember.TypeCode != 25 || string.IsNullOrWhiteSpace(stateMember.ClassReferenceName) ||
                !TryLegacy33FindMember(stateMember.ClassReferenceName, "transform", schemas, out _, out var transformMember) ||
                transformMember.TypeCode != 18) return false;
            if (motionPointer.SectionIndex < 0 || motionPointer.SectionIndex >= packfile.Sections.Count) return false;
            var section = packfile.Sections[motionPointer.SectionIndex];
            int rawOffset = checked(motionPointer.Offset + stateMember.Offset + transformMember.Offset);
            if (!Legacy33RangeFits(section, rawOffset, 16 * 4)) return false;
            int absolute = section.AbsoluteDataStart + rawOffset;
            rawFloats = new List<double>(16);
            for (int i = 0; i < 16; i++) rawFloats.Add(ReadF32(bytes, absolute + i * 4, false));
            return true;
        }

        private static string Legacy33ReflectionHash(HkxCollisionDocument document)
        {
            byte[] data = JsonSerializer.SerializeToUtf8Bytes(new
            {
                document.Packfile.ClassSchemas,
                document.Packfile.EnumSchemas,
                Objects = document.Packfile.VirtualObjects.Select(o => new
                {
                    o.Section, o.SectionIndex, o.ObjectOffset, o.ClassName, o.DecodedFields
                }).ToList()
            }, HashJsonOptions);
            return Sha256(data);
        }

        private static string Legacy33CollisionBodiesHash(HkxCollisionDocument document)
        {
            byte[] data = JsonSerializer.SerializeToUtf8Bytes(
                document.LegacyCollisionBodies ?? new List<HkxJsonLegacyCollisionBody>(), HashJsonOptions);
            return Sha256(data);
        }

        private static string Legacy33CollisionMeshBodiesHash(HkxCollisionDocument document)
        {
            byte[] data = JsonSerializer.SerializeToUtf8Bytes(
                document.LegacyCollisionMeshBodies ?? new List<HkxJsonLegacyCollisionMeshBody>(), HashJsonOptions);
            return Sha256(data);
        }

        private static void ValidateLegacy33ReadOnlyDocument(HkxCollisionDocument document, HkxCollisionDocument baseline)
        {
            if (document.Bodies != null && document.Bodies.Count != 0)
                throw new InvalidDataException("Havok 3.3 legacy collision geometry is exposed only through legacyCollisionBodies and cannot be written through the Havok 5 body editor.");
            if (document.Packfile == null || baseline?.Packfile == null)
                throw new InvalidDataException("The legacy Havok 3.3 reflection baseline is unavailable.");
            string currentStructured = StructuredDataHash(document);
            if (string.IsNullOrWhiteSpace(document.StructuredDataSha256) ||
                !string.Equals(currentStructured, document.StructuredDataSha256, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(baseline.StructuredDataSha256, document.StructuredDataSha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Legacy Havok 3.3 root, scene, environment or physics semantic views were edited. This legacy import path is read-only.");
            string currentGeometry = GeometryHash(document.Bodies);
            if (string.IsNullOrWhiteSpace(document.GeometrySha256) ||
                !string.Equals(currentGeometry, document.GeometrySha256, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(baseline.GeometrySha256, document.GeometrySha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Legacy Havok 3.3 compatibility geometry view was edited. This legacy import path is read-only.");
            string currentReflection = Legacy33ReflectionHash(document);
            if (string.IsNullOrWhiteSpace(document.LegacyReflectionSha256) ||
                !string.Equals(currentReflection, document.LegacyReflectionSha256, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(baseline.LegacyReflectionSha256, document.LegacyReflectionSha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Legacy Havok 3.3 reflection metadata or decoded CHAR* / object fields were edited. This view is read-only.");

            if (document.SchemaVersion >= 13)
            {
                string currentLegacyConvexGeometry = Legacy33CollisionBodiesHash(document);
                if (document.LegacyCollisionBodies == null || string.IsNullOrWhiteSpace(document.LegacyCollisionBodiesSha256) ||
                    !string.Equals(currentLegacyConvexGeometry, document.LegacyCollisionBodiesSha256, StringComparison.OrdinalIgnoreCase) ||
                    !string.Equals(baseline.LegacyCollisionBodiesSha256, document.LegacyCollisionBodiesSha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("legacyCollisionBodies differs from its separately guarded source digest. Havok 3.3 geometry is read-only.");

                // The MOPP/simple-mesh semantic extension was added later within schema 13.
                // Older schema-13 exports omit both optional fields and remain readable.
                if (document.LegacyCollisionMeshBodies != null || document.LegacyCollisionMeshBodiesSha256 != null)
                {
                    string currentMeshGeometry = Legacy33CollisionMeshBodiesHash(document);
                    if (document.LegacyCollisionMeshBodies == null || string.IsNullOrWhiteSpace(document.LegacyCollisionMeshBodiesSha256) ||
                        !string.Equals(currentMeshGeometry, document.LegacyCollisionMeshBodiesSha256, StringComparison.OrdinalIgnoreCase) ||
                        !string.Equals(baseline.LegacyCollisionMeshBodiesSha256, document.LegacyCollisionMeshBodiesSha256, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("legacyCollisionMeshBodies differs from its separately guarded source digest. Havok 3.3 mesh geometry is read-only.");
                }
            }
        }
    }

    public sealed class HkxJsonLegacyCollisionMeshBody
    {
        public int BodyObjectOffset { get; set; }
        public string BodyClassName { get; set; }
        public string BodyName { get; set; }
        public int MoppShapeObjectOffset { get; set; }
        public int MoppShapeSectionIndex { get; set; }
        public int MeshObjectOffset { get; set; }
        public int MeshSectionIndex { get; set; }
        public int MoppCodeObjectOffset { get; set; }
        public int MoppCodeSectionIndex { get; set; }
        public string ShapeCollectionClassName { get; set; }
        public string MoppCodeClassName { get; set; }
        public HkxJsonLegacySimpleMeshGeometry MeshLocalGeometry { get; set; }
        public int MoppCodeDataByteCount { get; set; }
        public string MoppCodeDataSha256 { get; set; }
        public List<double> MoppCodeInfoOffsetRawVector4 { get; set; }
        public int? MotionObjectOffset { get; set; }
        public string MotionClassName { get; set; }
        public List<double> MotionTransformRawFloats { get; set; }
        public string CoordinateSpace { get; set; }
    }

    public sealed class HkxJsonLegacySimpleMeshGeometry
    {
        public string GeometryType { get; set; }
        public string CoordinateSpace { get; set; }
        public int VertexCount { get; set; }
        public int TriangleCount { get; set; }
        public int MaterialIndexCount { get; set; }
        public double Radius { get; set; }
        public List<List<double>> VerticesVector4 { get; set; } = new List<List<double>>();
        public List<HkxJsonLegacySimpleMeshTriangle> Triangles { get; set; } = new List<HkxJsonLegacySimpleMeshTriangle>();
        public List<int> MaterialIndices { get; set; } = new List<int>();
    }

    public sealed class HkxJsonLegacySimpleMeshTriangle
    {
        public int A { get; set; }
        public int B { get; set; }
        public int C { get; set; }
    }

    public sealed class HkxJsonLegacyCollisionBody
    {
        public int BodyObjectOffset { get; set; }
        public string BodyClassName { get; set; }
        public string BodyName { get; set; }
        public int ShapeObjectOffset { get; set; }
        public int ShapeSectionIndex { get; set; }
        public string ShapeClassName { get; set; }
        public HkxJsonLegacyConvexGeometry ShapeLocalGeometry { get; set; }
        public int? MotionObjectOffset { get; set; }
        public string MotionClassName { get; set; }
        public List<double> MotionTransformRawFloats { get; set; }
        public string CoordinateSpace { get; set; }
    }

    public sealed class HkxJsonLegacyConvexGeometry
    {
        public string GeometryType { get; set; }
        public string CoordinateSpace { get; set; }
        public List<double> AabbHalfExtents { get; set; } = new List<double>();
        public List<double> AabbCenter { get; set; } = new List<double>();
        public int DeclaredVertexCount { get; set; }
        public int VertexArrayGroupCount { get; set; }
        public int PlaneCount { get; set; }
        public List<HkxJsonVector3> Vertices { get; set; } = new List<HkxJsonVector3>();
        public List<List<double>> PlaneEquations { get; set; } = new List<List<double>>();
    }
}
