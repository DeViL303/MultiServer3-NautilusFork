#nullable disable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using Mdl2Hkx;

namespace Nautilus2027.Formats
{
    public static partial class HkxCollisionJson
    {
        private sealed class HkxDataAllocation
        {
            public int PointerSourceOffset;
            public byte[] Bytes;
            public string Description;
            public int? ExpectedTargetOffset;
            public bool AllowCreateLocalFixup;
            public int TargetOffset;
            public HkxJsonDecodedField ResizedArrayField;
            public int ResizedArrayCount;
            public int ResizedArraySectionIndex;
            public uint ResizedArrayCapacityFlags;
            public int? ResizedArrayOwnerObjectOffset;
            public int? ReferenceArrayOriginalTargetOffset;
            public bool ReferenceArrayOriginalWasNull;
            public List<HkxJsonArrayElement> ReferenceArrayOriginalElements;
            public string ReferenceArrayTargetClassName;
            public int ListShapeChildArrayOwnerObjectOffset = -1;
            public int? ListShapeChildArrayOriginalTargetOffset;
            public HkxJsonDecodedField ListShapeChildArrayField;
            public List<HkxJsonArrayElement> ListShapeChildArrayOriginalElements;
        }

        private static string PackfileHashV4(HkxJsonPackfile p)
        {
            // Structural identity hash: decoded semantic field values are deliberately excluded,
            // so supported fixed-size fields and CSTRING values can change without altering source layout metadata.
            var shape = new HkxJsonPackfile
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
            return Sha256(JsonSerializer.SerializeToUtf8Bytes(shape, HashJsonOptions));
        }

        private static string PackfileHashForSchema(int schemaVersion, HkxJsonPackfile packfile)
        {
            switch (schemaVersion)
            {
                case 1: return PackfileHashV1(packfile);
                case 2: return PackfileHashV2(packfile);
                case 3: return PackfileHash(packfile);
                case 4: return PackfileHashV4(packfile);
                case 5: return PackfileHashV4(packfile); // v5 adds semantic mesh metadata; structural hashing remains unchanged
                case 6: return PackfileHashV4(packfile); // v6 adds schema-aware primitive/vector/struct hkArray resizing
                case 7: return PackfileHashV4(packfile); // v7 adds guarded existing-object rigid-body reference-array editing
                case 8: return PackfileHashV4(packfile); // v8 adds guarded hkpPhysicsData.systems reference-array editing
                case 9: return PackfileHashV4(packfile); // v9 generalizes existing-object hkArray pointer-array rebuilding and adds graph validation
                case 10: return PackfileHashV4(packfile); // v10 adds hkSimpleArray/null-source pointer-array allocation
                case 11: return PackfileHashV4(packfile); // v11 adds constrained existing hkpListShape child permutation
                case 12: return PackfileHashV4(packfile); // v12 adds read-only legacy Havok 3.3 reflection metadata
                case 13: return PackfileHashV4(packfile); // v13 adds a separately digested read-only legacy collision view
                default: throw new InvalidDataException("Unsupported HKX JSON structural-hash version.");
            }
        }

        private static string NonBodyDataHash(HkxCollisionDocument document)
        {
            var normalized = CloneDocument(document);
            ClearWritableNonBodyStrings(normalized);
            ClearWritablePhysicsReferenceViews(normalized);
            return Sha256(JsonSerializer.SerializeToUtf8Bytes(new
            {
                normalized.RootContainer, normalized.Environments, normalized.Scenes, normalized.PhysicsData
            }, HashJsonOptions));
        }

        private static void ClearWritablePhysicsReferenceViews(HkxCollisionDocument document)
        {
            // Schema v8 exposes the hkpPhysicsData.systems pointer array as an editable
            // membership list. Normalize this dedicated view out of semantic hashes;
            // PreparePhysicsDataSystemReferenceEdits validates every retained target and
            // the decoded-field writer verifies the corresponding fixup changes.
            foreach (var physics in document?.PhysicsData ?? new List<HkxJsonPhysicsData>())
            {
                physics.SystemArrayOffset = 0;
                physics.SystemCount = 0;
                physics.Systems = new List<HkxJsonPhysicsSystem>();
            }
        }

        private static void PreparePhysicsDataSystemReferenceEdits(HkxCollisionDocument edited, HkxCollisionDocument baseline)
        {
            if (edited?.PhysicsData == null || baseline?.PhysicsData == null ||
                edited.PhysicsData.Count != baseline.PhysicsData.Count)
                throw new InvalidDataException("Physics-data object creation/removal is not supported.");

            int dataIndex = edited.Packfile.Sections.FindIndex(s => s.Tag == "__data__");
            if (dataIndex < 0) throw new InvalidDataException("The HKX has no __data__ section.");

            for (int p = 0; p < baseline.PhysicsData.Count; p++)
            {
                var oldPhysics = baseline.PhysicsData[p];
                var physics = edited.PhysicsData[p];
                if (oldPhysics.ObjectOffset != physics.ObjectOffset ||
                    oldPhysics.SystemArrayOffset != physics.SystemArrayOffset)
                    throw new InvalidDataException("Physics-data object identity and systems-array pointer are writer-managed.");

                var oldSystems = oldPhysics.Systems ?? new List<HkxJsonPhysicsSystem>();
                var systems = physics.Systems ?? new List<HkxJsonPhysicsSystem>();
                if (oldPhysics.SystemCount != (uint)oldSystems.Count || systems.Count > oldSystems.Count)
                    throw new NotSupportedException("Editing hkpPhysicsData.systems requires a fully decoded source array; only existing system references can be retained, reordered or detached.");

                if (physics.SystemCount != oldPhysics.SystemCount && physics.SystemCount != (uint)systems.Count)
                    throw new InvalidDataException("Physics-data systemCount is derived from the systems list and cannot be edited independently.");

                // A genuinely empty source array is valid for unchanged imports, but the current
                // allocator cannot populate a null/empty systems array with new object references.
                if (oldSystems.Count == 0)
                {
                    if (systems.Count != 0 || physics.SystemCount != oldPhysics.SystemCount)
                        throw new NotSupportedException("Populating an originally empty hkpPhysicsData.systems array is not supported; existing system objects can only be detached/reordered when a source reference array exists.");
                    continue;
                }

                var oldSystemsByOffset = oldSystems.ToDictionary(s => s.ObjectOffset);
                var seenSystems = new HashSet<int>();
                foreach (var system in systems)
                {
                    if (system == null || !seenSystems.Add(system.ObjectOffset) ||
                        !oldSystemsByOffset.TryGetValue(system.ObjectOffset, out var oldSystem))
                        throw new InvalidDataException("A physicsData.systems entry must be a unique existing hkpPhysicsSystem from the original array.");
                }

                var oldObject = baseline.Packfile.VirtualObjects.FirstOrDefault(o =>
                    o.SectionIndex == dataIndex && o.ObjectOffset == (uint)oldPhysics.ObjectOffset &&
                    o.ClassName == "hkpPhysicsData");
                var currentObject = edited.Packfile.VirtualObjects.FirstOrDefault(o =>
                    o.SectionIndex == dataIndex && o.ObjectOffset == (uint)physics.ObjectOffset &&
                    o.ClassName == "hkpPhysicsData");
                var oldField = oldObject?.DecodedFields?.FirstOrDefault(f =>
                    f.Name == "systems" && f.DeclaringClass == "hkpPhysicsData" &&
                    f.TypeCode == 22 && f.SubTypeCode == 20);
                var field = currentObject?.DecodedFields?.FirstOrDefault(f =>
                    f.Name == "systems" && f.DeclaringClass == "hkpPhysicsData" &&
                    f.TypeCode == 22 && f.SubTypeCode == 20);
                if (oldField == null || field == null || oldField.Elements == null || field.Elements == null ||
                    oldField.ElementsTruncated || oldField.ElementsDecodedCount != oldField.Elements.Count ||
                    oldField.ElementCount.GetValueOrDefault() != (uint)oldField.Elements.Count ||
                    oldField.Elements.Count != oldSystems.Count || !oldField.TargetOffset.HasValue ||
                    !oldField.CapacityFlags.HasValue || oldField.TargetSectionIndex != dataIndex)
                    throw new NotSupportedException("This stage requires a fully decoded hkpPhysicsData.systems pointer array with an existing same-section target.");
                for (int i = 0; i < oldSystems.Count; i++)
                {
                    var originalElement = oldField.Elements[i];
                    if (originalElement == null || originalElement.TargetOffset != oldSystems[i].ObjectOffset ||
                        originalElement.TargetSectionIndex != dataIndex || originalElement.TargetClassName != "hkpPhysicsSystem")
                        throw new InvalidDataException("The exported physicsData.systems order does not match its original decoded pointer-array fixups.");
                }
                if (oldField.Elements.Any(e => !e.TargetOffset.HasValue) ||
                    oldField.Elements.Select(e => e.TargetOffset.Value).Distinct().Count() != oldField.Elements.Count)
                    throw new NotSupportedException("The original hkpPhysicsData.systems array contains null or duplicate object references, which this stage deliberately rejects.");

                if (field.Name != oldField.Name || field.DeclaringClass != oldField.DeclaringClass ||
                    field.Offset != oldField.Offset || field.TypeCode != oldField.TypeCode ||
                    field.SubTypeCode != oldField.SubTypeCode || field.Type != oldField.Type ||
                    field.SubType != oldField.SubType || field.RawBytesHex != oldField.RawBytesHex ||
                    field.TargetSectionIndex != oldField.TargetSectionIndex || field.TargetOffset != oldField.TargetOffset ||
                    field.TargetClassName != oldField.TargetClassName ||
                    field.CapacityFlags != oldField.CapacityFlags ||
                    field.ElementCount != oldField.ElementCount ||
                    field.ElementsDecodedCount != oldField.ElementsDecodedCount ||
                    field.ElementsTruncated != oldField.ElementsTruncated ||
                    field.Children.Count != 0 || field.NumericValues.Count != 0 ||
                    field.Elements.Count != oldField.Elements.Count)
                    throw new InvalidDataException("Do not edit virtualObjects[].decodedFields[].systems directly. Edit physicsData[].systems; the low-level decoded field is generated from that reference list.");
                for (int i = 0; i < oldField.Elements.Count; i++)
                {
                    if (!PointerArrayElementIdentityEqual(field.Elements[i], oldField.Elements[i]))
                        throw new InvalidDataException("The low-level hkpPhysicsData.systems elements were edited independently of physicsData[].systems.");
                }

                // An unchanged import must not rewrite this decoded field. Previously the code
                // regenerated ValueText using a different diagnostic format even when the
                // dedicated physicsData.systems list was identical. That made HasDecodedFieldEdits
                // treat an untouched hkpPhysicsData object as an unsupported decodedFields edit.
                bool sameSystemOrder = systems.Count == oldSystems.Count;
                if (sameSystemOrder)
                {
                    for (int i = 0; i < systems.Count; i++)
                    {
                        if (systems[i].ObjectOffset != oldSystems[i].ObjectOffset)
                        {
                            sameSystemOrder = false;
                            break;
                        }
                    }
                }
                if (sameSystemOrder)
                {
                    if (physics.SystemCount != oldPhysics.SystemCount)
                        throw new InvalidDataException("An unchanged physicsData.systems list must retain its source systemCount.");
                    continue; // true no-op: preserve decodedFields byte/diagnostic identity
                }

                var originalByTarget = oldField.Elements.ToDictionary(e => e.TargetOffset.GetValueOrDefault());
                var newElements = new List<HkxJsonArrayElement>();
                foreach (var system in systems)
                {
                    if (!originalByTarget.TryGetValue(system.ObjectOffset, out var element) ||
                        element.TargetSectionIndex != dataIndex || element.TargetClassName != "hkpPhysicsSystem")
                        throw new InvalidDataException("A selected physics system does not map to an existing hkpPhysicsData.systems global fixup.");
                    bool targetExists = baseline.Packfile.VirtualObjects.Any(o =>
                        o.SectionIndex == dataIndex && o.ObjectOffset == (uint)system.ObjectOffset &&
                        o.ClassName == "hkpPhysicsSystem");
                    if (!targetExists)
                        throw new InvalidDataException("A selected physics-system reference does not target an existing hkpPhysicsSystem object.");
                    newElements.Add(ClonePointerArrayElement(element));
                }

                uint newCapacityFlags = (oldField.CapacityFlags.Value & 0xC0000000u) | (uint)newElements.Count;
                field.Elements = newElements;
                field.ElementCount = (uint)newElements.Count;
                field.CapacityFlags = newCapacityFlags;
                field.ElementsDecodedCount = newElements.Count;
                field.ElementsTruncated = false;
                field.ValueText = $"count {newElements.Count}, data offset 0x{oldField.TargetOffset.Value:X}, capacity/flags 0x{newCapacityFlags:X8}";
                physics.SystemCount = (uint)newElements.Count;
            }
        }

        private static void PreparePhysicsRigidBodyReferenceEdits(HkxCollisionDocument edited, HkxCollisionDocument baseline,
            bool legacyPrimitiveGeometryOmitted = false)
        {
            var originalSystems = (baseline.PhysicsData ?? new List<HkxJsonPhysicsData>())
                .SelectMany(p => p.Systems ?? new List<HkxJsonPhysicsSystem>()).ToList();
            var currentSystems = (edited.PhysicsData ?? new List<HkxJsonPhysicsData>())
                .SelectMany(p => p.Systems ?? new List<HkxJsonPhysicsSystem>()).ToList();
            if (edited.SchemaVersion < 8 && originalSystems.Count != currentSystems.Count)
                throw new InvalidDataException("Physics-system creation/removal is not supported by this JSON schema.");

            var dataIndex = edited.Packfile.Sections.FindIndex(s => s.Tag == "__data__");
            if (dataIndex < 0) throw new InvalidDataException("The HKX has no __data__ section.");
            if (currentSystems.Select(s => s.ObjectOffset).Distinct().Count() != currentSystems.Count ||
                originalSystems.Select(s => s.ObjectOffset).Distinct().Count() != originalSystems.Count)
                throw new InvalidDataException("Duplicate physics-system object offsets are not supported.");
            var originalSystemByOffset = originalSystems.ToDictionary(s => s.ObjectOffset);
            var currentSystemByOffset = currentSystems.ToDictionary(s => s.ObjectOffset);
            if (currentSystems.Count > originalSystems.Count ||
                currentSystems.Any(s => !originalSystemByOffset.ContainsKey(s.ObjectOffset)))
                throw new InvalidDataException("Physics-data may only retain or reorder existing hkpPhysicsSystem objects.");

            // Removing a system reference detaches its bodies from the physics world as well.
            // Keep a body if another retained system still references it.
            var removedSystemBodyOffsets = originalSystems
                .Where(s => !currentSystemByOffset.ContainsKey(s.ObjectOffset))
                .SelectMany(s => s.RigidBodies ?? new List<HkxJsonPhysicsBodyReference>())
                .Select(r => r.ObjectOffset).Distinct().ToHashSet();
            var retainedBodyOffsets = currentSystems
                .SelectMany(s => s.RigidBodies ?? new List<HkxJsonPhysicsBodyReference>())
                .Select(r => r.ObjectOffset).ToHashSet();
            var detachedBodyOffsets = removedSystemBodyOffsets.Except(retainedBodyOffsets).ToHashSet();
            if (detachedBodyOffsets.Count > 0)
                edited.Bodies = (edited.Bodies ?? new List<HkxJsonBody>())
                    .Where(b => !detachedBodyOffsets.Contains(b.HavokBodyOffset)).ToList();

            var baselineBodiesByIndex = baseline.Bodies.ToDictionary(b => b.Index);
            var currentBodyList = edited.Bodies ?? new List<HkxJsonBody>();
            if (currentBodyList.Select(b => b.Index).Distinct().Count() != currentBodyList.Count)
                throw new InvalidDataException("Duplicate collision-body indices are not supported.");
            var currentBodiesByIndex = currentBodyList.ToDictionary(b => b.Index);

            foreach (var originalSystem in originalSystems)
            {
                if (!currentSystemByOffset.TryGetValue(originalSystem.ObjectOffset, out var currentSystem))
                {
                    if (edited.SchemaVersion < 8)
                        throw new InvalidDataException("A physics-system object was removed or its identity changed.");
                    continue;
                }
                if (currentSystem.BodyArrayOffset != originalSystem.BodyArrayOffset)
                    throw new InvalidDataException("Physics-system bodyArrayOffset is writer-managed; edit only the rigidBodies list.");

                var originalObject = baseline.Packfile.VirtualObjects.FirstOrDefault(o =>
                    o.SectionIndex == dataIndex && o.ObjectOffset == (uint)originalSystem.ObjectOffset && o.ClassName == "hkpPhysicsSystem");
                var currentObject = edited.Packfile.VirtualObjects.FirstOrDefault(o =>
                    o.SectionIndex == dataIndex && o.ObjectOffset == (uint)currentSystem.ObjectOffset && o.ClassName == "hkpPhysicsSystem");
                var originalField = originalObject?.DecodedFields?.FirstOrDefault(f =>
                    f.Name == "rigidBodies" && f.DeclaringClass == "hkpPhysicsSystem" && f.TypeCode == 22 && f.SubTypeCode == 20);
                var currentField = currentObject?.DecodedFields?.FirstOrDefault(f =>
                    f.Name == "rigidBodies" && f.DeclaringClass == "hkpPhysicsSystem" && f.TypeCode == 22 && f.SubTypeCode == 20);
                if (originalField == null || currentField == null || originalField.Elements == null ||
                    currentField.Elements == null || originalField.ElementsTruncated ||
                    originalField.ElementsDecodedCount != originalField.Elements.Count ||
                    originalField.ElementCount.GetValueOrDefault() != (uint)originalField.Elements.Count)
                    throw new NotSupportedException("This stage requires a fully decoded hkpPhysicsSystem.rigidBodies hkArray.");
                // Empty or null source arrays are allowed for unchanged round-trips. The
                // resize path itself still requires a non-empty original array and stable fixups.
                if (originalField.Elements.Count > 0 && (!originalField.TargetOffset.HasValue ||
                    originalField.TargetSectionIndex != dataIndex))
                    throw new NotSupportedException("Editing a rigidBodies array requires an existing same-section array target.");

                if (currentField.Name != originalField.Name || currentField.DeclaringClass != originalField.DeclaringClass ||
                    currentField.Offset != originalField.Offset || currentField.TypeCode != originalField.TypeCode ||
                    currentField.SubTypeCode != originalField.SubTypeCode || currentField.Type != originalField.Type ||
                    currentField.SubType != originalField.SubType || currentField.RawBytesHex != originalField.RawBytesHex ||
                    currentField.TargetSectionIndex != originalField.TargetSectionIndex ||
                    currentField.TargetOffset != originalField.TargetOffset || currentField.TargetClassName != originalField.TargetClassName ||
                    currentField.Children.Count != 0 || currentField.NumericValues.Count != 0 || currentField.ElementsTruncated ||
                    currentField.Elements == null || currentField.Elements.Count != originalField.Elements.Count)
                    throw new InvalidDataException("Do not edit virtualObjects[].decodedFields[].rigidBodies directly. Edit physicsData[].systems[].rigidBodies; the low-level decoded field is generated from that reference list.");
                for (int i = 0; i < originalField.Elements.Count; i++)
                {
                    if (!PointerArrayElementIdentityEqual(currentField.Elements[i], originalField.Elements[i]))
                        throw new InvalidDataException("The low-level rigidBodies pointer-array elements were edited independently of physicsData[].systems[].rigidBodies.");
                }

                var originalReferences = originalSystem.RigidBodies ?? new List<HkxJsonPhysicsBodyReference>();
                var requestedReferences = currentSystem.RigidBodies ?? new List<HkxJsonPhysicsBodyReference>();
                if (requestedReferences.Count > originalReferences.Count)
                    throw new NotSupportedException("Adding new rigid-body object references is not supported yet. This stage can reorder or detach existing rigid bodies only.");
                if (originalReferences.Select(r => r.ObjectOffset).Distinct().Count() != originalReferences.Count)
                    throw new NotSupportedException("The original physics-system array contains duplicate rigid-body references, which this stage deliberately rejects.");
                var originalReferenceByOffset = originalReferences.ToDictionary(r => r.ObjectOffset);
                var seenTargets = new HashSet<int>();
                var requestedOffsets = new List<int>();
                foreach (var reference in requestedReferences)
                {
                    if (reference == null || !seenTargets.Add(reference.ObjectOffset) ||
                        !originalReferenceByOffset.TryGetValue(reference.ObjectOffset, out var oldReference) ||
                        !string.Equals(reference.ClassName, oldReference.ClassName, StringComparison.Ordinal) ||
                        !string.Equals(oldReference.ClassName, "hkpRigidBody", StringComparison.Ordinal))
                        throw new InvalidDataException("A rigidBodies entry must reference one unique hkpRigidBody already present in the original system array.");
                    requestedOffsets.Add(reference.ObjectOffset);
                }

                var oldCapacity = originalSystem.BodyCapacityFlags;
                uint requestedCapacity = (oldCapacity & 0xC0000000u) | (uint)requestedOffsets.Count;
                if (currentSystem.BodyCount != originalSystem.BodyCount && currentSystem.BodyCount != (uint)requestedOffsets.Count)
                    throw new InvalidDataException("Physics-system bodyCount is derived from rigidBodies and cannot be edited independently.");
                if (currentSystem.BodyCapacityFlags != originalSystem.BodyCapacityFlags && currentSystem.BodyCapacityFlags != requestedCapacity)
                    throw new InvalidDataException("Physics-system bodyCapacityFlags are writer-managed and cannot be edited independently.");

                var originalOffsets = originalReferences.Select(r => r.ObjectOffset).ToList();
                bool referenceListChanged = !originalOffsets.SequenceEqual(requestedOffsets);
                if (referenceListChanged && originalSystems.Count != 1)
                    throw new NotSupportedException("Editing rigidBodies references is currently limited to HKX files with exactly one hkpPhysicsSystem. Multi-system reference edits need shared-body membership handling.");
                if (legacyPrimitiveGeometryOmitted && referenceListChanged)
                    throw new NotSupportedException("This JSON predates decoded primitive collision records. Re-export it with the updated reader before editing rigid-body membership.");
                var allBodyOffsets = baseline.Bodies.Select(b => b.HavokBodyOffset).Distinct().ToHashSet();
                // An unchanged reference to an unsupported leaf is safe: its complete object, shape
                // bytes and fixups remain in the source section dump. Membership edits still require
                // every selected body to have a decoded record, so detach/reorder cannot silently
                // operate on a shape the semantic layer cannot identify.
                if (referenceListChanged && requestedOffsets.Any(offset => !allBodyOffsets.Contains(offset)))
                    throw new NotSupportedException("A selected rigid body has no decoded collision-body record. Only currently decoded collision bodies can be reordered or detached in this stage.");

                // The user may leave bodies[] untouched (we prune it here) or pre-filter it to
                // exactly the requested set. Any unrelated deletion/addition is rejected.
                foreach (var body in edited.Bodies)
                {
                    if (!baselineBodiesByIndex.TryGetValue(body.Index, out var oldBody) ||
                        body.HavokBodyOffset != oldBody.HavokBodyOffset || body.HavokShapeOffset != oldBody.HavokShapeOffset ||
                        body.HavokChildShapeOffset != oldBody.HavokChildShapeOffset || body.HavokMoppCodeOffset != oldBody.HavokMoppCodeOffset ||
                        body.Kind != oldBody.Kind || body.ChildPath != oldBody.ChildPath)
                        throw new InvalidDataException("Collision body identity changed. Remove bodies through physicsData[].systems[].rigidBodies instead.");
                }

                var requestedBodyIndices = baseline.Bodies
                    .Where(b => requestedOffsets.Contains(b.HavokBodyOffset))
                    .Select(b => b.Index).ToHashSet();
                bool bodyListIsOriginal = currentBodiesByIndex.Count == baseline.Bodies.Count &&
                    baselineBodiesByIndex.Keys.All(currentBodiesByIndex.ContainsKey);
                bool bodyListIsRequested = currentBodiesByIndex.Count == requestedBodyIndices.Count &&
                    requestedBodyIndices.All(currentBodiesByIndex.ContainsKey);
                var baselineWithoutPrimitiveIndices = baseline.Bodies
                    .Where(b => !IsNewPrimitiveCollisionShape(b.Shape?.Type))
                    .Select(b => b.Index).ToHashSet();
                bool bodyListIsLegacyPrimitiveView = legacyPrimitiveGeometryOmitted && !referenceListChanged &&
                    currentBodiesByIndex.Count == baselineWithoutPrimitiveIndices.Count &&
                    baselineWithoutPrimitiveIndices.All(currentBodiesByIndex.ContainsKey);
                if (!bodyListIsOriginal && !bodyListIsRequested && !bodyListIsLegacyPrimitiveView)
                    throw new InvalidDataException("bodies[] must either remain intact or contain exactly the decoded bodies selected by the physics-system rigidBodies list.");

                if (referenceListChanged)
                {
                    // Select the original element records by target object identity. The old array
                    // element's source offset/index is retained temporarily as provenance; after
                    // allocation it is replaced with the new contiguous array location.
                    var originalElementByTarget = originalField.Elements.ToDictionary(e => e.TargetOffset.GetValueOrDefault());
                    var newElements = new List<HkxJsonArrayElement>();
                    foreach (int bodyOffset in requestedOffsets)
                    {
                        if (!originalElementByTarget.TryGetValue(bodyOffset, out var oldElement) ||
                            oldElement.TargetSectionIndex != dataIndex || oldElement.TargetClassName != "hkpRigidBody")
                            throw new InvalidDataException("A requested rigid body does not map to an existing global fixup in the original pointer array.");
                        newElements.Add(ClonePointerArrayElement(oldElement));
                    }
                    currentField.Elements = newElements;
                    currentField.ElementCount = (uint)newElements.Count;
                    currentField.CapacityFlags = requestedCapacity;
                    currentField.ElementsDecodedCount = newElements.Count;
                    currentField.ElementsTruncated = false;
                    currentField.ValueText = $"count {newElements.Count}, data offset 0x{originalField.TargetOffset.Value:X}, capacity/flags 0x{requestedCapacity:X8}";
                    currentSystem.BodyCount = (uint)requestedOffsets.Count;
                    currentSystem.BodyCapacityFlags = requestedCapacity;

                    var requestedBodyRecords = new List<HkxJsonBody>();
                    var currentBodyNames = currentBodiesByIndex.Values
                        .GroupBy(b => b.HavokBodyOffset)
                        .ToDictionary(g => g.Key, g => g.OrderBy(b => b.Index).ToList());
                    foreach (int bodyOffset in requestedOffsets)
                    {
                        if (!currentBodyNames.TryGetValue(bodyOffset, out var records) || records.Count == 0)
                            throw new InvalidDataException($"bodies[] is missing the selected rigid body at 0x{bodyOffset:X}.");
                        foreach (var record in records) requestedBodyRecords.Add(record);
                    }
                    edited.Bodies = requestedBodyRecords;
                }
                else
                {
                    // No reference-list changes are present. Do not silently accept body removal
                    // or body-array metadata edits through a duplicate view.
                    if (!bodyListIsOriginal || currentSystem.BodyCount != originalSystem.BodyCount ||
                        currentSystem.BodyCapacityFlags != originalSystem.BodyCapacityFlags)
                        throw new InvalidDataException("Body membership/count/capacity changes must be made through physicsData[].systems[].rigidBodies.");
                }

                // Keep reference display names and indices derived from the current body records.
                var namesByOffset = edited.Bodies.GroupBy(b => b.HavokBodyOffset)
                    .ToDictionary(g => g.Key, g => BodyBaseName(g.OrderBy(b => b.Index).First()));
                for (int i = 0; i < requestedReferences.Count; i++)
                {
                    requestedReferences[i].Index = i;
                    if (namesByOffset.TryGetValue(requestedReferences[i].ObjectOffset, out var currentName))
                        requestedReferences[i].Name = currentName;
                }
                currentSystem.RigidBodies = requestedReferences;
            }
        }

        private static bool PointerArrayElementIdentityEqual(HkxJsonArrayElement a, HkxJsonArrayElement b) =>
            a != null && b != null && a.Index == b.Index && a.Offset == b.Offset && a.ClassName == b.ClassName &&
            a.ValueText == b.ValueText && a.EnumName == b.EnumName && a.EnumValueName == b.EnumValueName &&
            a.RawBytesHex == b.RawBytesHex && a.TargetSectionIndex == b.TargetSectionIndex &&
            a.TargetOffset == b.TargetOffset && a.TargetClassName == b.TargetClassName &&
            DoublesEqual(a.NumericValues, b.NumericValues) && a.Fields.Count == 0 && b.Fields.Count == 0;

        private static HkxJsonArrayElement ClonePointerArrayElement(HkxJsonArrayElement source) => new HkxJsonArrayElement
        {
            Index = source.Index,
            Offset = source.Offset,
            ClassName = source.ClassName,
            ValueText = source.ValueText,
            EnumName = source.EnumName,
            EnumValueName = source.EnumValueName,
            RawBytesHex = source.RawBytesHex,
            TargetSectionIndex = source.TargetSectionIndex,
            TargetOffset = source.TargetOffset,
            TargetClassName = source.TargetClassName,
            NumericValues = source.NumericValues?.ToList() ?? new List<double>(),
            Fields = new List<HkxJsonDecodedField>()
        };

        private static string BodyBaseName(HkxJsonBody body)
        {
            string name = body?.Name ?? "";
            string path = body?.ChildPath ?? "";
            if (path.Length == 0) return name;
            string suffix = "/" + path;
            return name.EndsWith(suffix, StringComparison.Ordinal)
                ? name.Substring(0, name.Length - suffix.Length) : name;
        }

        private static string BodyNameWithPath(string baseName, string childPath) =>
            string.IsNullOrEmpty(childPath) ? baseName : baseName + "/" + childPath;

        private static void SynchronizePhysicsBodyReferenceNames(HkxCollisionDocument document)
        {
            var namesByOffset = (document.Bodies ?? new List<HkxJsonBody>())
                .GroupBy(b => b.HavokBodyOffset)
                .ToDictionary(g => g.Key, g => BodyBaseName(g.OrderBy(b => b.Index).First()));
            foreach (var reference in document.PhysicsData?.SelectMany(p => p.Systems ?? new List<HkxJsonPhysicsSystem>())
                .SelectMany(s => s.RigidBodies ?? new List<HkxJsonPhysicsBodyReference>()) ?? Enumerable.Empty<HkxJsonPhysicsBodyReference>())
                if (namesByOffset.TryGetValue(reference.ObjectOffset, out var name)) reference.Name = name;
        }

        private static void SynchronizePhysicsSystemReferenceArrayMetadata(HkxCollisionDocument document,
            IList<HkxDataAllocation> allocations)
        {
            foreach (var allocation in allocations.Where(a => a.ReferenceArrayOriginalTargetOffset.HasValue))
            {
                string declaringClass = allocation.ResizedArrayField?.DeclaringClass;
                if (declaringClass == "hkpPhysicsData")
                {
                    var physics = document.PhysicsData.SingleOrDefault(p =>
                        p.ObjectOffset == allocation.ResizedArrayOwnerObjectOffset);
                    if (physics == null)
                        throw new InvalidDataException("The edited hkpPhysicsData view could not be matched to its systems pointer-array owner.");
                    physics.SystemArrayOffset = allocation.TargetOffset;
                    physics.SystemCount = (uint)allocation.ResizedArrayCount;
                    continue;
                }

                if (declaringClass == "hkpPhysicsSystem")
                {
                    // Only rigidBodies has a duplicate physics-system semantic view. Other
                    // schema-declared pointer arrays (constraints/actions/phantoms, etc.) live
                    // exclusively in decodedFields and must not overwrite rigid-body metadata.
                    if (allocation.ResizedArrayField?.Name != "rigidBodies") continue;
                    var system = document.PhysicsData.SelectMany(p => p.Systems ?? new List<HkxJsonPhysicsSystem>())
                        .SingleOrDefault(s => s.ObjectOffset == allocation.ResizedArrayOwnerObjectOffset);
                    if (system == null)
                        throw new InvalidDataException("The edited physics-system view could not be matched to its rigidBodies pointer-array owner.");
                    system.BodyArrayOffset = allocation.TargetOffset;
                    system.BodyCount = (uint)allocation.ResizedArrayCount;
                    system.BodyCapacityFlags = allocation.ResizedArrayCapacityFlags;
                    var namesByOffset = document.Bodies.GroupBy(b => b.HavokBodyOffset)
                        .ToDictionary(g => g.Key, g => BodyBaseName(g.OrderBy(b => b.Index).First()));
                    system.RigidBodies = allocation.ResizedArrayField.Elements.Select((element, index) => new HkxJsonPhysicsBodyReference
                    {
                        Index = index,
                        ObjectOffset = element.TargetOffset.GetValueOrDefault(),
                        Name = namesByOffset.TryGetValue(element.TargetOffset.GetValueOrDefault(), out var name) ? name : null,
                        ClassName = element.TargetClassName
                    }).ToList();
                    continue;
                }

                // Generic pointer arrays are edited exclusively through decodedFields; unlike
                // physicsData.systems / physicsSystem.rigidBodies they have no duplicate semantic view.
                continue;
            }
        }

        

        private static HkxCollisionDocument CloneDocument(HkxCollisionDocument document) =>
            JsonSerializer.Deserialize<HkxCollisionDocument>(
                JsonSerializer.SerializeToUtf8Bytes(document, HashJsonOptions), HashJsonOptions);

        private static void ClearWritableNonBodyStrings(HkxCollisionDocument document)
        {
            if (document?.RootContainer?.NamedVariants != null)
                foreach (var item in document.RootContainer.NamedVariants) item.Name = null;
            if (document?.Environments != null)
                foreach (var env in document.Environments)
                    foreach (var variable in env.Variables ?? new List<HkxJsonEnvironmentVariable>())
                    { variable.Name = null; variable.Value = null; }
            if (document?.Scenes != null)
                foreach (var scene in document.Scenes)
                    foreach (var reference in scene.StringReferences ?? new List<HkxJsonStringReference>()) reference.Value = null;
            if (document?.PhysicsData != null)
                foreach (var physics in document.PhysicsData)
                    foreach (var system in physics.Systems ?? new List<HkxJsonPhysicsSystem>()) system.Name = null;
        }

        private static byte[] BuildHkxFromDocument(HkxCollisionDocument document)
        {
            if (document == null || document.Source == null || document.Packfile == null || document.Bodies == null)
                throw new InvalidDataException("The JSON is missing source, packfile or collision body data.");
            if (document.SchemaVersion < 1 || document.SchemaVersion > CurrentSchemaVersion ||
                document.Format != FormatName)
                throw new InvalidDataException("Unsupported Nautilus HKX JSON schema.");

            string suppliedStructuralHash = PackfileHashForSchema(document.SchemaVersion, document.Packfile);
            if (!string.Equals(suppliedStructuralHash, document.PackfileDumpSha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The source packfile structure was edited. Header, section, class and fixup metadata must remain unchanged for fixed-layout rebuilding.");

            // This reconstructs the baseline source binary solely from the JSON header and section hex.
            // No Base64/original-binary copy is required.
            byte[] output = RebuildFromStructuralDump(document);
            var baseline = CreateDocument(output, document.Source.FileName, includeOriginalBytes: false,
                documentSchemaVersion: document.SchemaVersion);
            baseline.SchemaVersion = document.SchemaVersion;
            if (string.Equals(baseline.Packfile.ContentsVersion, "Havok-3.3.0-b2", StringComparison.Ordinal) && document.SchemaVersion >= 12)
            {
                ValidateLegacy33ReadOnlyDocument(document, baseline);
                return output;
            }
            // Keep baseline.StructuredDataSha256 exactly as CreateDocument computed it from
            // the unmodified source. The normalized semantic hash below is a separate edit guard;
            // overwriting the stored source hash here would make every existing schema export fail
            // its source-baseline check before write-back begins.
            // Backward compatibility: each schema generation may have decoded a different
            // subset of primitive leaves. Try every non-empty omission set of box/sphere/capsule
            // leaves and accept only the unique view whose geometry AND structured hashes match
            // the stored source hashes. This permits FIX2/FIX3/FIX4 JSON to remain readable as
            // the reader gains additional primitive types, without silently accepting edits.
            var baselineForStoredHashes = baseline;
            var baselineForSemanticEdits = baseline;
            bool legacyPrimitiveGeometryOmitted = false;
            if (document.SchemaVersion >= 3 &&
                !string.Equals(GeometryHash(baseline.Bodies), document.GeometrySha256, StringComparison.OrdinalIgnoreCase))
            {
                string[] primitiveTypes = new[] { "hkpBoxShape", "hkpSphereShape", "hkpCapsuleShape", "hkpTriangleShape", "hkpCylinderShape", "hkpPlaneShape", "hkpMultiSphereShape" }
                    .Where(type => baseline.Bodies.Any(body => string.Equals(body.Shape?.Type, type, StringComparison.Ordinal)))
                    .ToArray();
                int matchedCandidates = 0;
                HkxCollisionDocument matchedBaseline = null;
                for (int mask = 1; mask < (1 << primitiveTypes.Length); mask++)
                {
                    var omittedTypes = new HashSet<string>(primitiveTypes
                        .Where((type, index) => (mask & (1 << index)) != 0), StringComparer.Ordinal);
                    var candidate = CloneDocument(baseline);
                    candidate.Bodies = baseline.Bodies
                        .Where(body => !omittedTypes.Contains(body.Shape?.Type ?? ""))
                        .Select((body, index) =>
                        {
                            body.Index = index;
                            return body;
                        }).ToList();
                    var representedBodyOffsets = candidate.Bodies.Select(body => body.HavokBodyOffset).ToHashSet();
                    var omittedPrimitiveBodyOffsets = baseline.Bodies
                        .Where(body => omittedTypes.Contains(body.Shape?.Type ?? ""))
                        .Select(body => body.HavokBodyOffset).Distinct()
                        .Where(offset => !representedBodyOffsets.Contains(offset)).ToHashSet();
                    // Historical readers could not resolve the physics reference display name
                    // for a rigid body that had no decoded collision leaf.
                    foreach (var reference in candidate.PhysicsData
                        .SelectMany(physics => physics.Systems ?? new List<HkxJsonPhysicsSystem>())
                        .SelectMany(system => system.RigidBodies ?? new List<HkxJsonPhysicsBodyReference>()))
                        if (omittedPrimitiveBodyOffsets.Contains(reference.ObjectOffset)) reference.Name = null;

                    bool hashesMatch =
                        string.Equals(GeometryHash(candidate.Bodies), document.GeometrySha256, StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(StructuredDataHash(candidate), document.StructuredDataSha256, StringComparison.OrdinalIgnoreCase);
                    if (!hashesMatch) continue;
                    matchedCandidates++;
                    matchedBaseline = candidate;
                }
                if (matchedCandidates == 1)
                {
                    baselineForStoredHashes = matchedBaseline;
                    baselineForSemanticEdits = matchedBaseline;
                    legacyPrimitiveGeometryOmitted = true;
                }
                else if (matchedCandidates > 1)
                {
                    throw new InvalidDataException("Legacy primitive-body compatibility is ambiguous: more than one historical shape subset matches the stored source hashes.");
                }
            }

            if (document.SchemaVersion >= 4)
                HydrateLegacyMeshMetadata(document, baselineForSemanticEdits);
            if (document.SchemaVersion >= 8)
                PreparePhysicsDataSystemReferenceEdits(document, baselineForSemanticEdits);
            if (document.SchemaVersion >= 6)
                PreparePhysicsRigidBodyReferenceEdits(document, baselineForSemanticEdits, legacyPrimitiveGeometryOmitted);

            // Stored hashes describe the source as exported, not the user's current edited values.
            if (document.SchemaVersion >= 3)
            {
                if (!string.Equals(GeometryHash(baselineForStoredHashes.Bodies), document.GeometrySha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("The geometry baseline hash does not match the section data.");
                if (!string.Equals(StructuredDataHash(baselineForStoredHashes), document.StructuredDataSha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("The original decoded-object baseline does not match the section data.");
                string baselinePackfileHash = PackfileHashForSchema(document.SchemaVersion, baseline.Packfile);
                if (!string.Equals(baselinePackfileHash, document.PackfileDumpSha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("The original Havok object/fixup structure does not match the exported metadata.");
                string currentStructuredHash = document.SchemaVersion >= 8
                    ? StructuredDataHashIgnoringBodyNames(document)
                    : (document.SchemaVersion >= 4
                        ? StructuredDataHashIgnoringBodyNamesV7(document)
                        : StructuredDataHash(document));
                string baselineStructuredHash = document.SchemaVersion >= 8
                    ? StructuredDataHashIgnoringBodyNames(baselineForStoredHashes)
                    : (document.SchemaVersion >= 4
                        ? StructuredDataHashIgnoringBodyNamesV7(baselineForStoredHashes)
                        : StructuredDataHash(baselineForStoredHashes));
                if (!string.Equals(currentStructuredHash, baselineStructuredHash, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Structured collision/root/environment/scene/physics data was edited outside the supported semantic fields.");
                if (!string.Equals(NonBodyDataHash(document), NonBodyDataHash(baseline), StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Unsupported structured fields or container topology were edited. Only the documented collision-body fields and selected container CSTRING values are writable at this stage.");
            }

            // Preflight represented list-shape body paths before *any* semantic field writer
            // can patch childInfo metadata. Decoded-object fields are written before body geometry
            // below, so placing this gate only inside ApplyBodySemanticEdits would be too late.
            if (document.SchemaVersion >= 3)
            {
                ValidateListShapeBodyBindings(document.Bodies, document.Packfile, output);
                ValidateConvexListShapeBodyBindings(document.Bodies, document.Packfile, output);
            }

            var dataAllocations = new List<HkxDataAllocation>();

            // Schema v4+ CSTRING updates append a replacement string to the __data__ payload and
            // redirect the existing local fixup. The old string bytes remain preserved in place.
            if (document.SchemaVersion >= 4)
            {
                ApplyBodyNameEdits(document, baselineForSemanticEdits, output, dataAllocations);
                if (document.SchemaVersion >= 11)
                    PrepareListShapeChildArrayPermutations(document, baselineForSemanticEdits, dataAllocations);
                SynchronizePhysicsBodyReferenceNames(document);
                ApplyNonBodyCStringEdits(document, baseline, output, dataAllocations);
            }

            // Convert an edited world-space vertex list back to shape-local coordinates when that is
            // the field the user changed. LocalVertices remains the canonical serialized coordinate.
            if (document.SchemaVersion >= 3)
                SynchronizeEditedWorldVertices(document, baselineForSemanticEdits);

            // General scalar/vector/CSTRING field edits are enabled for schema v4+. The packfile
            // structural hash excludes decoded field values, but retains all offsets and fixups.
            if (document.SchemaVersion >= 4)
            {
                ApplyDecodedObjectFieldEdits(document, baseline, output, dataAllocations);
                SynchronizeNonBodySemanticStringsFromAllocations(document, dataAllocations);
            }

            if (document.SchemaVersion >= 3)
                ApplyBodySemanticEdits(document, baselineForSemanticEdits, output, dataAllocations);

            if (dataAllocations.Count > 0)
            {
                output = AppendDataSectionAllocations(output, document.Packfile, dataAllocations);
                SynchronizePhysicsSystemReferenceArrayMetadata(document, dataAllocations);
            }

            if (!HkxPackfile.IsPackfile(output))
                throw new InvalidDataException("The rebuilt output no longer has a valid Havok packfile signature.");

            // Read the result back through the same parser. Reject any write that did not survive
            // serialization at its expected object, shape, coordinate or transform location.
            ValidateRebuiltGeometry(document, baselineForSemanticEdits, output);
            if (document.SchemaVersion >= 4)
                ValidateDecodedObjectFieldReadback(document, output);
            return output;
        }

        private static string StructuredDataHashIgnoringBodyNames(HkxCollisionDocument document)
        {
            // Exclude only documented writable body semantics and CSTRING values from the guard.
            // Object offsets, shape classes, child identities, MOPP bytes and pointer/fixup topology stay hashed.
            var normalized = CloneDocument(document);
            NormalizeWritableBodySemanticFields(normalized);
            ClearWritableNonBodyStrings(normalized);
            ClearWritablePhysicsReferenceViews(normalized);
            // Body membership is validated against the physics-system rigidBodies reference list
            // and every retained body is checked by ApplyBodySemanticEdits. Excluding the list here
            // allows a safe detach/reorder operation without weakening per-body identity checks.
            return Sha256(JsonSerializer.SerializeToUtf8Bytes(new
            {
                normalized.RootContainer,
                normalized.Environments,
                normalized.Scenes,
                normalized.PhysicsData
            }, HashJsonOptions));
        }

        private static string StructuredDataHashIgnoringBodyNamesV7(HkxCollisionDocument document)
        {
            // Compatibility hash used by schema v4-v7 exports, before hkpPhysicsData.systems
            // membership became an explicitly writable reference list in schema v8.
            var normalized = CloneDocument(document);
            NormalizeWritableBodySemanticFields(normalized);
            ClearWritableNonBodyStrings(normalized);
            foreach (var system in normalized?.PhysicsData?.SelectMany(p => p.Systems ?? new List<HkxJsonPhysicsSystem>())
                ?? Enumerable.Empty<HkxJsonPhysicsSystem>())
            {
                system.BodyArrayOffset = 0;
                system.BodyCount = 0;
                system.BodyCapacityFlags = 0;
                system.RigidBodies = new List<HkxJsonPhysicsBodyReference>();
            }
            return Sha256(JsonSerializer.SerializeToUtf8Bytes(new
            {
                normalized.RootContainer,
                normalized.Environments,
                normalized.Scenes,
                normalized.PhysicsData
            }, HashJsonOptions));
        }

        private static void NormalizeWritableBodySemanticFields(HkxCollisionDocument document)
        {
            foreach (var body in document.Bodies ?? new List<HkxJsonBody>())
            {
                // The structure guard protects identity and topology, not semantic values that the
                // writer explicitly supports. Keep offsets, shape classes, child paths, MOPP bytes
                // and wrapper object identities in the hash; clear only writable/derived values.
                body.Name = null;
                body.LocalVertices = new List<HkxJsonVector3>();
                body.Vertices = new List<HkxJsonVector3>();
                body.Triangles = new List<int[]>();
                body.MeshVertexW = new List<double>();
                body.MeshTriangleTrailingData = new List<int>();
                body.MeshMaterialIndices = new List<int>();
                body.LocalPlanes = new List<HkxJsonPlane>();
                body.Planes = new List<HkxJsonPlane>();
                body.Bounds = null;
                body.Transform = null;
                body.RigidBody = null;

                if (body.Shape != null)
                {
                    body.Shape.LocalAabbHalfExtents = null;
                    body.Shape.LocalAabbCenter = null;
                    body.Shape.ConvexRadius = null;
                    body.Shape.VertexBlockCount = 0;
                    body.Shape.VertexCapacityFlags = 0;
                    body.Shape.VertexCount = 0;
                    body.Shape.PlaneCount = 0;
                    body.Shape.PlaneCapacityFlags = 0;
                    body.Shape.MeshVertexCount = 0;
                    body.Shape.MeshTriangleCount = 0;
                    body.Shape.MeshMaterialIndexCount = 0;
                }

                foreach (var node in body.ShapeChain ?? new List<HkxJsonShapeChainNode>())
                {
                    node.CollisionFilterInfo = 0;
                    node.ChildShapeSize = 0;
                    node.NumChildShapes = 0;
                    node.Translation = null;
                    node.TransformComponents = new List<double>();
                }
            }
        }

        private static void HydrateLegacyMeshMetadata(HkxCollisionDocument edited, HkxCollisionDocument baseline)
        {
            var originals = (baseline.Bodies ?? new List<HkxJsonBody>()).ToDictionary(b => b.Index);
            foreach (var body in edited.Bodies ?? new List<HkxJsonBody>())
            {
                if (!originals.TryGetValue(body.Index, out var original)) continue;
                bool materialArrayWasOmitted = body.MeshMaterialIndices == null;
                if (materialArrayWasOmitted)
                    body.MeshMaterialIndices = (original.MeshMaterialIndices ?? new List<int>()).ToList();
                if (body.HavokMeshMaterialIndicesDataOffset == 0 && original.HavokMeshMaterialIndicesDataOffset > 0)
                    body.HavokMeshMaterialIndicesDataOffset = original.HavokMeshMaterialIndicesDataOffset;
                if (materialArrayWasOmitted && body.Shape != null && original.Shape != null &&
                    body.Shape.MeshMaterialIndexCount == 0)
                    body.Shape.MeshMaterialIndexCount = original.Shape.MeshMaterialIndexCount;
            }
        }

        private static void ApplyBodyNameEdits(HkxCollisionDocument edited, HkxCollisionDocument baseline, byte[] output,
            List<HkxDataAllocation> allocations)
        {
            if (edited.Bodies == null || edited.Bodies.Count == 0) return;
            int dataIndex = edited.Packfile.Sections.FindIndex(s => s.Tag == "__data__");
            if (dataIndex < 0) throw new InvalidDataException("The HKX has no __data__ section.");
            var dataSection = edited.Packfile.Sections[dataIndex];
            int dataStart = dataSection.AbsoluteDataStart;
            int dataEnd = checked(dataStart + (dataSection.LocalFixupsOffset > 0 ? dataSection.LocalFixupsOffset : dataSection.EndOffset));
            var originalByIndex = baseline.Bodies.ToDictionary(b => b.Index);

            // Several decoded leaves can share one hkpRigidBody when it owns a list shape.
            // Process each rigid-body object/string target once and synchronize every leaf record.
            foreach (var group in edited.Bodies.GroupBy(b => b.HavokBodyOffset))
            {
                var bodyRecords = group.ToList();
                var originals = bodyRecords.Select(b => originalByIndex.TryGetValue(b.Index, out var old) ? old : null).ToList();
                if (originals.Any(b => b == null))
                    throw new InvalidDataException("A collision body index does not exist in the source HKX.");
                string originalName = BodyBaseName(originals[0]);
                if (originals.Any(b => !string.Equals(BodyBaseName(b), originalName, StringComparison.Ordinal)))
                    throw new InvalidDataException($"Leaves sharing rigid-body offset 0x{group.Key:X} have inconsistent rigid-body base names.");

                var currentObject = edited.Packfile.VirtualObjects.FirstOrDefault(o =>
                    o.SectionIndex == dataIndex && o.ObjectOffset == (uint)group.Key && o.ClassName == "hkpRigidBody");
                var originalObject = baseline.Packfile.VirtualObjects.FirstOrDefault(o =>
                    o.SectionIndex == dataIndex && o.ObjectOffset == (uint)group.Key && o.ClassName == "hkpRigidBody");
                if (currentObject == null || originalObject == null)
                {
                    if (bodyRecords.Any(b => !string.Equals(BodyBaseName(b), originalName, StringComparison.Ordinal)))
                        throw new InvalidDataException($"Body '{originalName}' has no decoded hkpRigidBody object for safe name write-back.");
                    continue;
                }

                var currentField = currentObject.DecodedFields?.FirstOrDefault(f =>
                    f.Name == "name" && f.DeclaringClass == "hkpWorldObject" && f.TypeCode == 29);
                var originalField = originalObject.DecodedFields?.FirstOrDefault(f =>
                    f.Name == "name" && f.DeclaringClass == "hkpWorldObject" && f.TypeCode == 29);
                if (currentField == null || originalField == null || !originalField.TargetOffset.HasValue ||
                    currentField.TargetOffset != originalField.TargetOffset || currentField.RawBytesHex != originalField.RawBytesHex ||
                    currentField.TargetSectionIndex != originalField.TargetSectionIndex)
                {
                    if (bodyRecords.Any(b => !string.Equals(BodyBaseName(b), originalName, StringComparison.Ordinal)))
                        throw new InvalidDataException($"Body '{originalName}' does not expose a stable hkpWorldObject.name CSTRING target.");
                    continue;
                }

                var requestedNames = bodyRecords.Select((b, i) => new
                    {
                        Current = BodyBaseName(b),
                        Original = BodyBaseName(originals[i])
                    })
                    .Where(x => !string.Equals(x.Current, x.Original, StringComparison.Ordinal))
                    .Select(x => x.Current).Distinct(StringComparer.Ordinal).ToList();
                if (requestedNames.Count > 1)
                    throw new InvalidDataException($"Leaves sharing rigid-body offset 0x{group.Key:X} request different names.");

                bool fieldNameChanged = !string.Equals(currentField.ValueText, originalField.ValueText, StringComparison.Ordinal);
                if (requestedNames.Count == 0 && !fieldNameChanged) continue;
                if (edited.Packfile.FileVersion != 5 || edited.Packfile.PointerSize != 4 || edited.Packfile.LittleEndian)
                    throw new NotSupportedException("CSTRING write-back currently supports Havok 5, 32-bit big-endian PlayStation Home packfiles only.");
                string replacement = requestedNames.Count > 0 ? requestedNames[0] : currentField.ValueText;
                if (fieldNameChanged && !string.Equals(replacement, currentField.ValueText, StringComparison.Ordinal))
                    throw new InvalidDataException($"Body '{originalName}' has conflicting edits in bodies[].name and packfile.virtualObjects[].decodedFields[].valueText.");
                if (!string.Equals(originalName, originalField.ValueText, StringComparison.Ordinal))
                    throw new InvalidDataException($"Body '{originalName}' name metadata does not match its original Havok CSTRING; refusing ambiguous rename.");

                int sourceOffset = checked(group.Key + currentField.Offset);
                var localFixups = edited.Packfile.LocalFixups.Where(f =>
                    f.SourceSectionIndex == dataIndex && f.SourceOffset == sourceOffset &&
                    f.TargetSectionIndex == dataIndex && f.TargetOffset == originalField.TargetOffset.Value).ToList();
                if (localFixups.Count != 1)
                    throw new InvalidDataException($"Body '{originalName}' name pointer does not resolve through exactly one matching local fixup.");

                if (string.IsNullOrEmpty(replacement))
                    throw new InvalidDataException("A collision body name cannot be empty.");
                QueueCStringReplacement(output, dataStart, dataEnd, dataIndex, dataIndex, sourceOffset,
                    originalField.TargetOffset.Value, originalName, replacement, $"body '{originalName}'", allocations);
                foreach (var body in bodyRecords) body.Name = BodyNameWithPath(replacement, body.ChildPath);
                currentField.ValueText = replacement;
            }
        }

        private static void ApplyNonBodyCStringEdits(HkxCollisionDocument edited, HkxCollisionDocument baseline,
            byte[] output, List<HkxDataAllocation> allocations)
        {
            if (edited?.Packfile == null || baseline?.Packfile == null) return;
            if (edited.Packfile.FileVersion != 5 || edited.Packfile.PointerSize != 4 || edited.Packfile.LittleEndian)
                throw new NotSupportedException("Root/environment/scene/physics CSTRING write-back currently supports Havok 5, 32-bit big-endian PlayStation Home packfiles only.");

            int dataIndex = edited.Packfile.Sections.FindIndex(s => s.Tag == "__data__");
            if (dataIndex < 0) throw new InvalidDataException("The HKX has no __data__ section.");
            var section = edited.Packfile.Sections[dataIndex];
            int dataStart = section.AbsoluteDataStart;
            int dataEnd = checked(dataStart + (section.LocalFixupsOffset > 0 ? section.LocalFixupsOffset : section.EndOffset));
            var sourceFixups = baseline.Packfile.LocalFixups
                .Where(f => f.SourceSectionIndex == dataIndex && f.TargetSectionIndex == dataIndex)
                .GroupBy(f => (int)f.SourceOffset)
                .ToDictionary(g => g.Key, g => g.ToList());

            void Queue(int pointerSourceOffset, int targetOffset, string oldValue, string newValue, string description)
            {
                if (string.Equals(oldValue, newValue, StringComparison.Ordinal)) return;
                if (oldValue == null || newValue == null)
                    throw new InvalidDataException($"The CSTRING for {description} cannot be changed to or from null.");
                if (!sourceFixups.TryGetValue(pointerSourceOffset, out var matches) || matches.Count != 1 ||
                    matches[0].TargetOffset != (uint)targetOffset)
                    throw new InvalidDataException($"The CSTRING pointer for {description} does not have exactly one stable local fixup to its original target.");
                QueueCStringReplacement(output, dataStart, dataEnd, dataIndex, dataIndex,
                    pointerSourceOffset, targetOffset, oldValue, newValue, description, allocations);
                SynchronizeDecodedCStringValue(edited, dataIndex, pointerSourceOffset, newValue);
            }

            // Root-level variant display names are editable; className and object identity remain fixed.
            var oldRoot = baseline.RootContainer;
            var newRoot = edited.RootContainer;
            if ((oldRoot == null) != (newRoot == null))
                throw new InvalidDataException("Root-container presence cannot be changed.");
            if (oldRoot != null)
            {
                if (oldRoot.ObjectOffset != newRoot.ObjectOffset || oldRoot.NamedVariantArrayOffset != newRoot.NamedVariantArrayOffset ||
                    oldRoot.NamedVariantCount != newRoot.NamedVariantCount || oldRoot.NamedVariants.Count != newRoot.NamedVariants.Count)
                    throw new InvalidDataException("Root-container array topology cannot be changed in this write-back stage.");
                for (int i = 0; i < oldRoot.NamedVariants.Count; i++)
                {
                    var oldItem = oldRoot.NamedVariants[i]; var item = newRoot.NamedVariants[i];
                    if (item.Index != oldItem.Index || item.ClassName != oldItem.ClassName ||
                        item.ObjectOffset != oldItem.ObjectOffset || item.ObjectClassName != oldItem.ObjectClassName)
                        throw new InvalidDataException("Root-container variant class/object identity is immutable; only variant names may be edited.");
                    int source = checked(oldRoot.NamedVariantArrayOffset + i * 16);
                    int target = FindCStringTarget(sourceFixups, source, "root variant name");
                    Queue(source, target, oldItem.Name, item.Name, $"root variant '{oldItem.Name}'");
                }
            }

            // Environment variables are two CSTRING pointers per fixed-size (8-byte) array entry.
            if (baseline.Environments.Count != edited.Environments.Count)
                throw new InvalidDataException("Environment object count cannot be changed.");
            for (int e = 0; e < baseline.Environments.Count; e++)
            {
                var oldEnv = baseline.Environments[e]; var env = edited.Environments[e];
                if (env.ObjectOffset != oldEnv.ObjectOffset || env.VariableArrayOffset != oldEnv.VariableArrayOffset ||
                    env.VariableCount != oldEnv.VariableCount || env.CapacityFlags != oldEnv.CapacityFlags ||
                    env.Variables.Count != oldEnv.Variables.Count)
                    throw new InvalidDataException("Environment variable array topology cannot be changed in this write-back stage.");
                for (int i = 0; i < oldEnv.Variables.Count; i++)
                {
                    var oldVar = oldEnv.Variables[i]; var variable = env.Variables[i];
                    if (variable.Index != oldVar.Index || variable.NameOffset != oldVar.NameOffset || variable.ValueOffset != oldVar.ValueOffset)
                        throw new InvalidDataException("Environment variable pointer identity is immutable; only name/value text may be edited.");
                    int entry = checked(oldEnv.VariableArrayOffset + i * 8);
                    if (oldVar.NameOffset >= 0) Queue(entry, oldVar.NameOffset, oldVar.Name, variable.Name, $"environment variable {i} name");
                    else if (variable.Name != oldVar.Name) throw new InvalidDataException("An unresolved environment name pointer cannot be edited.");
                    if (oldVar.ValueOffset >= 0) Queue(entry + 4, oldVar.ValueOffset, oldVar.Value, variable.Value, $"environment variable {i} value");
                    else if (variable.Value != oldVar.Value) throw new InvalidDataException("An unresolved environment value pointer cannot be edited.");
                }
            }

            // hkxScene stores several direct CSTRING members; the parser exposes their field offsets.
            if (baseline.Scenes.Count != edited.Scenes.Count)
                throw new InvalidDataException("Scene object count cannot be changed.");
            for (int i = 0; i < baseline.Scenes.Count; i++)
            {
                var oldScene = baseline.Scenes[i]; var scene = edited.Scenes[i];
                if (scene.ObjectOffset != oldScene.ObjectOffset || scene.StringReferences.Count != oldScene.StringReferences.Count)
                    throw new InvalidDataException("Scene string-reference topology cannot be changed.");
                for (int j = 0; j < oldScene.StringReferences.Count; j++)
                {
                    var oldRef = oldScene.StringReferences[j]; var reference = scene.StringReferences[j];
                    if (reference.FieldOffset != oldRef.FieldOffset || reference.TargetOffset != oldRef.TargetOffset)
                        throw new InvalidDataException("Scene string pointer identity is immutable; only the referenced text may be edited.");
                    Queue(checked(oldScene.ObjectOffset + oldRef.FieldOffset), oldRef.TargetOffset,
                        oldRef.Value, reference.Value, $"scene 0x{oldScene.ObjectOffset:X} string at +0x{oldRef.FieldOffset:X}");
                }
            }

            // Physics-system names use the name CSTRING member at offset +0x38.
            // Schema v8 also permits detaching/reordering existing hkpPhysicsData.systems entries.
            if (baseline.PhysicsData.Count != edited.PhysicsData.Count)
                throw new InvalidDataException("Physics-data object count cannot be changed.");
            for (int p = 0; p < baseline.PhysicsData.Count; p++)
            {
                var oldPhysics = baseline.PhysicsData[p]; var physics = edited.PhysicsData[p];
                var oldSystems = oldPhysics.Systems ?? new List<HkxJsonPhysicsSystem>();
                var systems = physics.Systems ?? new List<HkxJsonPhysicsSystem>();
                if (physics.ObjectOffset != oldPhysics.ObjectOffset || physics.SystemArrayOffset != oldPhysics.SystemArrayOffset ||
                    (edited.SchemaVersion < 8 &&
                     (physics.SystemCount != oldPhysics.SystemCount || systems.Count != oldSystems.Count ||
                      !systems.Select(s => s.ObjectOffset).SequenceEqual(oldSystems.Select(s => s.ObjectOffset)))) ||
                    (edited.SchemaVersion >= 8 &&
                     (physics.SystemCount != (uint)systems.Count || systems.Count > oldSystems.Count)))
                    throw new InvalidDataException("Physics-data identity or systems-array metadata is invalid.");
                var oldSystemsByOffset = oldSystems.ToDictionary(s => s.ObjectOffset);
                var seenSystems = new HashSet<int>();
                foreach (var system in systems)
                {
                    if (system == null || !seenSystems.Add(system.ObjectOffset) ||
                        !oldSystemsByOffset.TryGetValue(system.ObjectOffset, out var oldSystem))
                        throw new InvalidDataException("A physics-system name edit must target an existing retained system object.");
                    int source = checked(oldSystem.ObjectOffset + 0x38);
                    if (!string.Equals(oldSystem.Name, system.Name, StringComparison.Ordinal))
                    {
                        int target = FindCStringTarget(sourceFixups, source, "physics-system name");
                        Queue(source, target, oldSystem.Name, system.Name, $"physics system '{oldSystem.Name}'");
                    }
                }
            }
        }

        private static void SynchronizeNonBodySemanticStringsFromAllocations(HkxCollisionDocument document,
            IList<HkxDataAllocation> allocations)
        {
            if (document == null || allocations == null) return;
            foreach (var allocation in allocations)
            {
                if (allocation?.Bytes == null || allocation.Bytes.Length == 0 || allocation.Bytes[allocation.Bytes.Length - 1] != 0)
                    continue;
                string value = System.Text.Encoding.ASCII.GetString(allocation.Bytes, 0, allocation.Bytes.Length - 1);
                int source = allocation.PointerSourceOffset;
                if (document.RootContainer != null)
                {
                    for (int i = 0; i < document.RootContainer.NamedVariants.Count; i++)
                        if (document.RootContainer.NamedVariantArrayOffset + i * 16 == source)
                            document.RootContainer.NamedVariants[i].Name = value;
                }
                foreach (var env in document.Environments ?? new List<HkxJsonEnvironment>())
                    for (int i = 0; i < env.Variables.Count; i++)
                    {
                        int entry = env.VariableArrayOffset + i * 8;
                        if (entry == source) env.Variables[i].Name = value;
                        if (entry + 4 == source) env.Variables[i].Value = value;
                    }
                foreach (var scene in document.Scenes ?? new List<HkxJsonScene>())
                    foreach (var reference in scene.StringReferences ?? new List<HkxJsonStringReference>())
                        if (scene.ObjectOffset + reference.FieldOffset == source) reference.Value = value;
                foreach (var physics in document.PhysicsData ?? new List<HkxJsonPhysicsData>())
                    foreach (var system in physics.Systems ?? new List<HkxJsonPhysicsSystem>())
                        if (system.ObjectOffset + 0x38 == source) system.Name = value;
            }
        }

        private static void SynchronizeDecodedCStringValue(HkxCollisionDocument document, int sectionIndex,
            int pointerSourceOffset, string replacement)
        {
            foreach (var obj in document.Packfile.VirtualObjects.Where(o => o.SectionIndex == sectionIndex))
            {
                int objectOffset = checked((int)obj.ObjectOffset);
                SynchronizeDecodedCStringFields(obj.DecodedFields, objectOffset, pointerSourceOffset, replacement);
            }
        }

        private static void SynchronizeDecodedCStringFields(IList<HkxJsonDecodedField> fields, int baseOffset,
            int pointerSourceOffset, string replacement)
        {
            if (fields == null) return;
            foreach (var field in fields)
            {
                int source = checked(baseOffset + field.Offset);
                if (field.TypeCode == 29 && source == pointerSourceOffset)
                    field.ValueText = replacement;

                SynchronizeDecodedCStringFields(field.Children, source, pointerSourceOffset, replacement);
                foreach (var element in field.Elements ?? new List<HkxJsonArrayElement>())
                {
                    if (field.SubTypeCode == 29 && element.Offset == pointerSourceOffset)
                        element.ValueText = replacement;
                    SynchronizeDecodedCStringFields(element.Fields, element.Offset, pointerSourceOffset, replacement);
                }
            }
        }

        private static int FindCStringTarget(Dictionary<int, List<HkxJsonFixupRecord>> fixupsBySource,
            int sourceOffset, string description)
        {
            if (!fixupsBySource.TryGetValue(sourceOffset, out var matches) || matches.Count != 1 || matches[0].TargetOffset > int.MaxValue)
                throw new InvalidDataException($"The {description} does not have exactly one supported local CSTRING fixup.");
            return (int)matches[0].TargetOffset;
        }

        private static void QueueCStringReplacement(byte[] output, int sectionStart, int sectionEnd,
            int sectionIndex, int dataSectionIndex, int pointerSourceOffset, int targetOffset,
            string expectedOriginal, string replacement, string description, List<HkxDataAllocation> allocations)
        {
            if (expectedOriginal == null || replacement == null)
                throw new InvalidDataException($"The CSTRING for {description} cannot be null.");
            if (!IsPrintableAscii(expectedOriginal) || !IsPrintableAscii(replacement))
                throw new InvalidDataException($"The CSTRING for {description} must contain printable ASCII only.");
            if (sectionIndex != dataSectionIndex)
                throw new NotSupportedException($"Length-changing CSTRING write-back for {description} is currently supported only in the __data__ section.");

            byte[] expected = System.Text.Encoding.ASCII.GetBytes(expectedOriginal);
            byte[] updated = System.Text.Encoding.ASCII.GetBytes(replacement);
            int absoluteOffset = checked(sectionStart + targetOffset);
            if (targetOffset < 0 || absoluteOffset < 0 || (long)absoluteOffset + expected.Length >= sectionEnd || sectionEnd > output.Length)
                throw new InvalidDataException($"The CSTRING target for {description} is outside its source section payload.");
            for (int i = 0; i < expected.Length; i++)
                if (output[absoluteOffset + i] != expected[i])
                    throw new InvalidDataException($"The source bytes for the CSTRING target of {description} do not match the decoded baseline.");
            if (output[absoluteOffset + expected.Length] != 0)
                throw new InvalidDataException($"The CSTRING target for {description} is not NUL-terminated at its decoded length.");

            // Some supported strings are exposed through both a compact semantic view and the
            // generic class-schema decoder. Permit the same edit through both views, but reject
            // conflicting replacements for one pointer source.
            var existing = allocations.FirstOrDefault(a => a.PointerSourceOffset == pointerSourceOffset);
            byte[] updatedTerminated = updated.Concat(new byte[] { 0 }).ToArray();
            if (existing != null)
            {
                if (existing.ExpectedTargetOffset == targetOffset && existing.Bytes.SequenceEqual(updatedTerminated))
                    return;
                throw new InvalidDataException($"Conflicting CSTRING replacements target the same pointer source for {description}.");
            }

            // Always allocate a new target rather than overwrite a shared original string. This
            // allows aliases to keep their prior value and supports both shorter and longer edits.
            allocations.Add(new HkxDataAllocation
            {
                PointerSourceOffset = pointerSourceOffset,
                ExpectedTargetOffset = targetOffset,
                Bytes = updatedTerminated,
                Description = description
            });
        }

        private static bool IsPrintableAscii(string value)
        {
            if (value == null) return false;
            foreach (char c in value) if (c < 0x20 || c > 0x7E) return false;
            return true;
        }

        private static void ValidateDocumentSemanticOnly(HkxCollisionDocument document)
        {
            _ = BuildHkxFromDocument(document);
        }

        private static void SynchronizeEditedWorldVertices(HkxCollisionDocument edited, HkxCollisionDocument baseline)
        {
            // Stage 11 may detach existing rigid-body references from a physics system. Only
            // bodies retained by the edited system are present in edited.Bodies; each still maps
            // to a stable baseline body index and object/shape identity below.
            var originalByIndex = baseline.Bodies.ToDictionary(b => b.Index);
            var listShapesNeedingBounds = new HashSet<int>();
            foreach (var body in edited.Bodies)
            {
                if (!originalByIndex.TryGetValue(body.Index, out var original))
                    throw new InvalidDataException($"Collision body index {body.Index} does not exist in the source HKX.");
                EnsureBodyIdentity(body, original, edited.SchemaVersion >= 4, edited.SchemaVersion >= 11);
                if (body.Transform == null || body.RigidBody == null || body.Shape == null)
                    throw new InvalidDataException($"Body '{body.Name}' is missing required transform, rigid-body or shape metadata.");
                SynchronizeRotationViews(body, original);

                bool boxDimensionsChanged = body.Shape?.Type == "hkpBoxShape" &&
                    !VectorEqual(body.Shape.BoxHalfExtents, original.Shape?.BoxHalfExtents);
                if (boxDimensionsChanged)
                {
                    // Box dimensions are the authoritative editable representation. Reject
                    // simultaneous hand-edits to derived corners/planes/triangles so the writer
                    // never has to guess which representation should win.
                    if (!VectorsEqual(body.LocalVertices, original.LocalVertices) ||
                        !VectorsEqual(body.Vertices, original.Vertices) ||
                        !PlanesEqual(body.LocalPlanes, original.LocalPlanes) ||
                        !TrianglesEqual(body.Triangles, original.Triangles))
                        throw new InvalidDataException($"Box body '{body.Name}' has conflicting half-extents and derived geometry edits. Edit shape.boxHalfExtents alone.");
                    body.Shape.BoxHalfExtents = NormalizeBoxHalfExtents(body.Shape.BoxHalfExtents);
                    body.LocalVertices = BuildBoxLocalVertices(body.Shape.BoxHalfExtents);
                    body.LocalPlanes = BuildBoxLocalPlanes(body.Shape.BoxHalfExtents);
                }

                bool sphereRadiusChanged = body.Shape?.Type == "hkpSphereShape" &&
                    !DoubleEqual(body.Shape.SphereRadius ?? 0, original.Shape?.SphereRadius ?? 0);
                if (sphereRadiusChanged)
                {
                    // The radius is authoritative. Preview vertices and triangles are derived; do
                    // not allow simultaneous manual edits to them or to the nonexistent plane set.
                    if (!VectorsEqual(body.LocalVertices, original.LocalVertices) ||
                        !VectorsEqual(body.Vertices, original.Vertices) ||
                        !TrianglesEqual(body.Triangles, original.Triangles) ||
                        !PlanesEqual(body.LocalPlanes, original.LocalPlanes) ||
                        !PlanesEqual(body.Planes, original.Planes))
                        throw new InvalidDataException($"Sphere body '{body.Name}' has conflicting radius and derived preview-geometry edits. Edit shape.sphereRadius alone.");
                    body.Shape.SphereRadius = NormalizeSphereRadius(body.Shape.SphereRadius);
                    var preview = HkxReader.BuildSpherePreviewGeometry(body.Shape.SphereRadius.Value);
                    body.LocalVertices = preview.Vertices.Select(v => new HkxJsonVector3(v.X, v.Y, v.Z)).ToList();
                    body.Triangles = preview.Triangles.Select(t => new[] { t.Item1, t.Item2, t.Item3 }).ToList();
                }

                bool capsuleParametersChanged = body.Shape?.Type == "hkpCapsuleShape" &&
                    (!DoubleEqual(body.Shape.CapsuleRadius ?? 0, original.Shape?.CapsuleRadius ?? 0) ||
                     !VectorEqual(body.Shape.CapsuleVertexA, original.Shape?.CapsuleVertexA) ||
                     !VectorEqual(body.Shape.CapsuleVertexB, original.Shape?.CapsuleVertexB));
                if (capsuleParametersChanged)
                {
                    if (!VectorsEqual(body.LocalVertices, original.LocalVertices) ||
                        !VectorsEqual(body.Vertices, original.Vertices) ||
                        !TrianglesEqual(body.Triangles, original.Triangles) ||
                        !PlanesEqual(body.LocalPlanes, original.LocalPlanes) ||
                        !PlanesEqual(body.Planes, original.Planes))
                        throw new InvalidDataException($"Capsule body '{body.Name}' has conflicting endpoint/radius and derived preview-geometry edits. Edit shape.capsuleRadius/capsuleVertexA/capsuleVertexB only.");
                    body.Shape.CapsuleRadius = NormalizeCapsuleRadius(body.Shape.CapsuleRadius);
                    body.Shape.CapsuleVertexA = NormalizeCapsuleEndpoint(body.Shape.CapsuleVertexA, "vertexA");
                    body.Shape.CapsuleVertexB = NormalizeCapsuleEndpoint(body.Shape.CapsuleVertexB, "vertexB");
                    var preview = HkxReader.BuildCapsulePreviewGeometry(ToVec3(body.Shape.CapsuleVertexA),
                        ToVec3(body.Shape.CapsuleVertexB), body.Shape.CapsuleRadius.Value);
                    body.LocalVertices = preview.Vertices.Select(v => new HkxJsonVector3(v.X, v.Y, v.Z)).ToList();
                    body.Triangles = preview.Triangles.Select(t => new[] { t.Item1, t.Item2, t.Item3 }).ToList();
                }

                bool triangleParametersChanged = body.Shape?.Type == "hkpTriangleShape" &&
                    (!DoubleEqual(body.Shape.TriangleRadius ?? 0, original.Shape?.TriangleRadius ?? 0) ||
                     !VectorEqual(body.Shape.TriangleVertexA, original.Shape?.TriangleVertexA) ||
                     !VectorEqual(body.Shape.TriangleVertexB, original.Shape?.TriangleVertexB) ||
                     !VectorEqual(body.Shape.TriangleVertexC, original.Shape?.TriangleVertexC));
                if (triangleParametersChanged)
                {
                    if (!VectorsEqual(body.LocalVertices, original.LocalVertices) ||
                        !VectorsEqual(body.Vertices, original.Vertices) ||
                        !TrianglesEqual(body.Triangles, original.Triangles) ||
                        !PlanesEqual(body.LocalPlanes, original.LocalPlanes) ||
                        !PlanesEqual(body.Planes, original.Planes))
                        throw new InvalidDataException($"Triangle body '{body.Name}' has conflicting shape-parameter and derived preview-geometry edits. Edit shape.triangleRadius/triangleVertexA/triangleVertexB/triangleVertexC only.");
                    body.Shape.TriangleRadius = NormalizeTriangleRadius(body.Shape.TriangleRadius);
                    body.Shape.TriangleVertexA = NormalizeTriangleVertex(body.Shape.TriangleVertexA, "vertexA");
                    body.Shape.TriangleVertexB = NormalizeTriangleVertex(body.Shape.TriangleVertexB, "vertexB");
                    body.Shape.TriangleVertexC = NormalizeTriangleVertex(body.Shape.TriangleVertexC, "vertexC");
                    var preview = BuildTrianglePreview(body.Shape.TriangleVertexA, body.Shape.TriangleVertexB, body.Shape.TriangleVertexC);
                    body.LocalVertices = preview.Vertices;
                    body.Triangles = preview.Triangles;
                }

                bool localChanged = !VectorsEqual(body.LocalVertices, original.LocalVertices);
                bool worldChanged = !VectorsEqual(body.Vertices, original.Vertices);
                bool transformChanged = !TransformEqual(body.Transform, original.Transform) ||
                    !ShapeChainTransformsEqual(body.ShapeChain, original.ShapeChain);

                if (worldChanged && !localChanged)
                {
                    // MOPP-wrapped simple meshes are now rebuilt after the world-to-local conversion.
                    body.LocalVertices = WorldToLocalVertices(body, body.Vertices);
                    localChanged = true;
                }
                else if (worldChanged && localChanged)
                {
                    var derived = TransformLocalVerticesToWorld(body, body.LocalVertices);
                    if (!VectorsEqual(derived, body.Vertices, 2e-4))
                        throw new InvalidDataException($"Body '{body.Name}' has conflicting edits in both localVertices and vertices. Edit one coordinate representation at a time.");
                }

                // Keep the readable world-space geometry in sync for Preview / OBJ / GLB export.
                // World-space planes must use the same composed rigid-body + wrapper transform as vertices.
                if (localChanged || transformChanged)
                {
                    body.Vertices = TransformLocalVerticesToWorld(body, body.LocalVertices);
                    body.Planes = TransformLocalPlanesToWorld(body, body.LocalPlanes)
                        .Select(p => new HkxJsonPlane
                        {
                            Normal = new HkxJsonVector3(p.n.X, p.n.Y, p.n.Z),
                            Distance = p.d
                        }).ToList();
                    if (body.Vertices.Count > 0)
                    {
                        body.Bounds = new HkxJsonBounds
                        {
                            Min = new HkxJsonVector3(body.Vertices.Min(v => v.X), body.Vertices.Min(v => v.Y), body.Vertices.Min(v => v.Z)),
                            Max = new HkxJsonVector3(body.Vertices.Max(v => v.X), body.Vertices.Max(v => v.Y), body.Vertices.Max(v => v.Z))
                        };
                    }
                }

                // Sphere radius changes regenerate the preview vertices above. Update the
                // broad-phase object radius from that new preview, but never shrink the original
                // stored radius as a conservative safety rule.
                if (sphereRadiusChanged || triangleParametersChanged)
                    EnsureObjectRadius(body, original);

                // Bounds are a derived preview field, not a separately serialized Havok member.
                // Rebuild them even when the actual shape data is unchanged so an edited JSON
                // bounds box cannot be mistaken for writable collision geometry.
                if (body.Vertices != null && body.Vertices.Count > 0)
                {
                    body.Bounds = new HkxJsonBounds
                    {
                        Min = new HkxJsonVector3(body.Vertices.Min(v => v.X), body.Vertices.Min(v => v.Y), body.Vertices.Min(v => v.Z)),
                        Max = new HkxJsonVector3(body.Vertices.Max(v => v.X), body.Vertices.Max(v => v.Y), body.Vertices.Max(v => v.Z))
                    };
                }
            }
        }

        private static void SynchronizeRotationViews(HkxJsonBody current, HkxJsonBody original)
        {
            if (current.Transform == null || original.Transform == null ||
                current.RigidBody == null || original.RigidBody == null)
                return;
            bool matrixChanged = !DoublesEqual(current.Transform.RotationMatrixRowMajor, original.Transform.RotationMatrixRowMajor);
            bool columnsChanged = !DoublesEqual(current.RigidBody.RotationColumn0, original.RigidBody.RotationColumn0) ||
                !DoublesEqual(current.RigidBody.RotationColumn1, original.RigidBody.RotationColumn1) ||
                !DoublesEqual(current.RigidBody.RotationColumn2, original.RigidBody.RotationColumn2);
            if (!matrixChanged && !columnsChanged) return;
            if (current.Transform.RotationMatrixRowMajor == null || current.Transform.RotationMatrixRowMajor.Count != 9)
                throw new InvalidDataException($"Body '{current.Name}' rotation matrix must contain nine values.");

            if (columnsChanged && !matrixChanged)
            {
                if (current.RigidBody.RotationColumn0?.Count != 4 ||
                    current.RigidBody.RotationColumn1?.Count != 4 ||
                    current.RigidBody.RotationColumn2?.Count != 4)
                    throw new InvalidDataException($"Body '{current.Name}' rotation columns must each contain four values.");
                var c0 = current.RigidBody.RotationColumn0;
                var c1 = current.RigidBody.RotationColumn1;
                var c2 = current.RigidBody.RotationColumn2;
                current.Transform.RotationMatrixRowMajor = new List<double>
                {
                    c0[0], c1[0], c2[0],
                    c0[1], c1[1], c2[1],
                    c0[2], c1[2], c2[2]
                };
            }
            else
            {
                for (int col = 0; col < 3; col++)
                    for (int row = 0; row < 3; row++)
                    {
                        double value = current.Transform.RotationMatrixRowMajor[row * 3 + col];
                        List<double> target = col == 0 ? current.RigidBody.RotationColumn0 :
                            col == 1 ? current.RigidBody.RotationColumn1 : current.RigidBody.RotationColumn2;
                        if (target == null || target.Count != 4)
                            throw new InvalidDataException($"Body '{current.Name}' rotation columns must each contain four values.");
                        if (columnsChanged && !DoubleEqual(target[row], value))
                            throw new InvalidDataException($"Body '{current.Name}' has conflicting rotationMatrixRowMajor and rotationColumn edits.");
                        target[row] = value;
                    }
            }
        }

        private static void EnsureBodyIdentity(HkxJsonBody current, HkxJsonBody original,
            bool allowNameChange = false, bool allowListShapeChildReorder = false)
        {
            if (current.HavokBodyOffset != original.HavokBodyOffset ||
                current.HavokShapeOffset != original.HavokShapeOffset ||
                current.HavokChildShapeOffset != original.HavokChildShapeOffset ||
                current.HavokMoppCodeOffset != original.HavokMoppCodeOffset ||
                current.HavokMoppCodeDataOffset != original.HavokMoppCodeDataOffset ||
                current.HavokVerticesDataOffset != original.HavokVerticesDataOffset ||
                current.HavokPlanesDataOffset != original.HavokPlanesDataOffset ||
                current.HavokMeshVerticesDataOffset != original.HavokMeshVerticesDataOffset ||
                current.HavokMeshTrianglesDataOffset != original.HavokMeshTrianglesDataOffset ||
                (current.HavokMeshMaterialIndicesDataOffset != 0 &&
                    current.HavokMeshMaterialIndicesDataOffset != original.HavokMeshMaterialIndicesDataOffset) ||
                current.Kind != original.Kind || (!allowNameChange && current.Name != original.Name) ||
                (!allowListShapeChildReorder &&
                    !string.Equals(current.ChildPath ?? "", original.ChildPath ?? "", StringComparison.Ordinal)))
                throw new InvalidDataException($"Body {current.Index} identity/topology was changed. Only schema-11 permutations of existing list-shape children are supported; adding/removing shapes and changing object references remain unsupported.");

            if ((current.ShapeChain?.Count ?? 0) != (original.ShapeChain?.Count ?? 0))
                throw new InvalidDataException($"Body '{current.Name}' shape-chain length changed. Shape topology cannot be altered in the fixed-layout rebuild stage.");
            for (int i = 0; i < (current.ShapeChain?.Count ?? 0); i++)
            {
                var a = current.ShapeChain[i];
                var b = original.ShapeChain[i];
                if (a.ClassName != b.ClassName || a.ObjectOffset != b.ObjectOffset ||
                    (a.ChildIndex != b.ChildIndex && (!allowListShapeChildReorder || a.ClassName != "hkpListShape")))
                    throw new InvalidDataException($"Body '{current.Name}' shape-chain object references were changed. Only existing hkpListShape child-index remapping is supported by this schema.");
            }
        }

        /// <summary>
        /// Append new aligned arrays or NUL-terminated strings to the __data__ payload and move its fixup
        /// tables behind them. Existing object/payload offsets stay stable; only the relevant local-
        /// fixup destinations and section-table offsets are updated. This supports convex array resizing
        /// and CSTRING replacements without relocating the rest of the Havok object graph.
        /// </summary>
        private static byte[] AppendDataSectionAllocations(byte[] source, HkxJsonPackfile packfile,
            List<HkxDataAllocation> allocations)
        {
            if (source == null || packfile == null || allocations == null || allocations.Count == 0)
                return source;

            var parsed = HkxPackfile.Read(source);
            // The currently supported semantic writer targets the PS3/Home v5, 32-bit big-endian
            // packfile layout. Other packfiles remain structurally exportable/restorable.
            if (parsed.FileVersion != 5 || parsed.PointerSize != 4 || parsed.LittleEndian)
                throw new NotSupportedException("Variable-size data allocation currently supports Havok 5, 32-bit big-endian PlayStation Home packfiles.");

            int dataIndex = parsed.Sections.FindIndex(s => s.Tag == "__data__");
            if (dataIndex < 0) throw new InvalidDataException("The HKX has no __data__ section.");
            var dataSection = parsed.Sections[dataIndex];

            int sectionStart = dataSection.AbsoluteDataStart;
            int localStart = dataSection.LocalFixupsOffset;
            int globalStart = dataSection.GlobalFixupsOffset;
            int virtualStart = dataSection.VirtualFixupsOffset;
            int exportsStart = dataSection.ExportsOffset;
            int importsStart = dataSection.ImportsOffset;
            int sectionEnd = dataSection.EndOffset;
            if (sectionStart < 0 || localStart < 0 || globalStart < localStart ||
                virtualStart < globalStart || exportsStart < virtualStart ||
                importsStart < exportsStart || sectionEnd < importsStart ||
                (long)sectionStart + sectionEnd > source.Length)
                throw new InvalidDataException("The __data__ section has invalid fixup-table boundaries.");

            // Keep the entire original payload and fixup table bytes. Only the matching local-fixup
            // target offsets for newly allocated arrays/strings are changed.
            var payload = new List<byte>(source.Skip(sectionStart).Take(localStart));
            var localTable = source.Skip(sectionStart + localStart).Take(globalStart - localStart).ToArray();
            if ((localTable.Length & 7) != 0)
                throw new InvalidDataException("The original local-fixup table has a partial entry.");
            uint previousFixupSource = 0;
            bool havePreviousFixup = false;
            bool localFixupsSorted = true;
            bool sawFixupTerminator = false;
            for (int p = 0; p < localTable.Length; p += 8)
            {
                uint fixupSource = ReadU32BE(localTable, p);
                uint fixupTarget = ReadU32BE(localTable, p + 4);
                if (fixupSource == uint.MaxValue)
                {
                    if (p != localTable.Length - 8)
                        throw new InvalidDataException("The local-fixup terminator is not the final table entry.");
                    sawFixupTerminator = true;
                    continue;
                }
                if (sawFixupTerminator || fixupSource >= localStart || fixupTarget >= localStart)
                    throw new InvalidDataException("The local-fixup table references outside the __data__ payload or has entries after its terminator.");
                if (havePreviousFixup && fixupSource < previousFixupSource) localFixupsSorted = false;
                previousFixupSource = fixupSource;
                havePreviousFixup = true;
            }
            var globalTable = source.Skip(sectionStart + globalStart).Take(virtualStart - globalStart).ToArray();
            var virtualTable = source.Skip(sectionStart + virtualStart).Take(exportsStart - virtualStart).ToArray();
            var exportsTable = source.Skip(sectionStart + exportsStart).Take(importsStart - exportsStart).ToArray();
            var importsTable = source.Skip(sectionStart + importsStart).Take(sectionEnd - importsStart).ToArray();

            var updatedPointers = new HashSet<int>();
            foreach (var allocation in allocations)
            {
                bool emptyReferenceArray = allocation?.ReferenceArrayOriginalTargetOffset.HasValue == true &&
                    allocation.ResizedArrayCount == 0 && allocation.Bytes != null && allocation.Bytes.Length == 0;
                if (allocation == null || allocation.Bytes == null || (allocation.Bytes.Length == 0 && !emptyReferenceArray))
                    throw new InvalidDataException("A requested Havok data allocation is empty.");
                if (allocation.PointerSourceOffset < 0 || allocation.PointerSourceOffset > localStart - 4 || !updatedPointers.Add(allocation.PointerSourceOffset))
                    throw new InvalidDataException($"Duplicate or invalid local-fixup source 0x{allocation?.PointerSourceOffset:X}.");
                if (allocation.AllowCreateLocalFixup)
                {
                    if (allocation.ExpectedTargetOffset.HasValue || ReadU32BE(source, sectionStart + allocation.PointerSourceOffset) != 0)
                        throw new InvalidDataException($"A new local fixup for {allocation.Description} requires an originally-null pointer slot.");
                }

                if (emptyReferenceArray)
                {
                    // A zero-count reference array keeps its original local pointer/target, but
                    // all global pointer-slot fixups are removed below so no object remains referenced.
                    allocation.TargetOffset = allocation.ReferenceArrayOriginalTargetOffset.Value;
                }
                else
                {
                    while ((payload.Count & 15) != 0) payload.Add(0);
                    allocation.TargetOffset = payload.Count;
                    payload.AddRange(allocation.Bytes);
                }
                if (allocation.ResizedArrayField != null)
                {
                    var arrayField = allocation.ResizedArrayField;
                    arrayField.TargetOffset = allocation.TargetOffset;
                    arrayField.TargetSectionIndex = allocation.ResizedArraySectionIndex;
                    arrayField.ElementCount = (uint)allocation.ResizedArrayCount;
                    arrayField.CapacityFlags = arrayField.TypeCode == 22
                        ? (uint?)allocation.ResizedArrayCapacityFlags
                        : null;
                    arrayField.ElementsDecodedCount = allocation.ResizedArrayCount;
                    arrayField.ElementsTruncated = false;
                    arrayField.ValueText = $"count {allocation.ResizedArrayCount}, data offset 0x{allocation.TargetOffset:X}" +
                        (arrayField.TypeCode == 26 ? "" : $", capacity/flags 0x{allocation.ResizedArrayCapacityFlags:X8}");
                    if ((arrayField.TypeCode == 22 || arrayField.TypeCode == 26) && arrayField.SubTypeCode == 20)
                    {
                        for (int i = 0; i < arrayField.Elements.Count; i++)
                        {
                            var element = arrayField.Elements[i];
                            element.Index = i;
                            element.Offset = checked(allocation.TargetOffset + i * 4);
                            element.RawBytesHex = "00000000";
                            element.ValueText = $"{element.TargetClassName} -> section {element.TargetSectionIndex}, offset 0x{element.TargetOffset.GetValueOrDefault():X}";
                        }
                    }
                }

                if (allocation.ListShapeChildArrayField != null)
                {
                    var childArray = allocation.ListShapeChildArrayField;
                    childArray.TargetOffset = allocation.TargetOffset;
                    childArray.TargetSectionIndex = dataIndex;
                    childArray.ElementCount = (uint)childArray.Elements.Count;
                    childArray.ElementsDecodedCount = childArray.Elements.Count;
                    childArray.ElementsTruncated = false;
                    childArray.ValueText = $"count {childArray.Elements.Count}, data offset 0x{allocation.TargetOffset:X}, capacity/flags 0x{childArray.CapacityFlags.GetValueOrDefault():X8}";
                    var ownerObject = packfile.VirtualObjects.Single(o =>
                        o.SectionIndex == dataIndex &&
                        o.ObjectOffset == (uint)allocation.ListShapeChildArrayOwnerObjectOffset &&
                        o.ClassName == "hkpListShape");
                    var enabledField = ownerObject.DecodedFields.Single(f => f.Name == "enabledChildren");
                    int enabledAbsolute = checked(sectionStart + allocation.ListShapeChildArrayOwnerObjectOffset + 0x50);
                    enabledField.RawBytesHex = Convert.ToHexString(source.Skip(enabledAbsolute).Take(4).ToArray());
                    for (int i = 0; i < childArray.Elements.Count; i++)
                    {
                        var element = childArray.Elements[i];
                        int rowOffset = checked(i * 16);
                        element.Index = i;
                        element.Offset = checked(allocation.TargetOffset + rowOffset);
                        element.RawBytesHex = Convert.ToHexString(allocation.Bytes.Skip(rowOffset).Take(16).ToArray());
                        foreach (var member in element.Fields)
                        {
                            int memberOffset = member.Name == "shape" ? 0 :
                                member.Name == "collisionFilterInfo" ? 4 :
                                member.Name == "shapeSize" ? 8 :
                                member.Name == "numChildShapes" ? 12 : -1;
                            if (memberOffset < 0)
                                throw new InvalidDataException("A rebuilt hkpListShape_ChildInfo row contains an unsupported member.");
                            member.RawBytesHex = Convert.ToHexString(allocation.Bytes.Skip(rowOffset + memberOffset).Take(4).ToArray());
                        }
                    }
                }

                int matches = 0;
                int matchedAt = -1;
                for (int p = 0; p + 8 <= localTable.Length; p += 8)
                {
                    uint sourceOffset = ReadU32BE(localTable, p);
                    if (sourceOffset != (uint)allocation.PointerSourceOffset) continue;
                    uint oldTargetOffset = ReadU32BE(localTable, p + 4);
                    if (!allocation.ExpectedTargetOffset.HasValue || oldTargetOffset != (uint)allocation.ExpectedTargetOffset.Value)
                        throw new InvalidDataException($"The source fixup target for {allocation.Description} changed from the decoded baseline.");
                    if (!emptyReferenceArray)
                        WriteU32BE(localTable, p + 4, (uint)allocation.TargetOffset);
                    matches++;
                    matchedAt = p;
                }

                if (matches == 0 && allocation.AllowCreateLocalFixup && !allocation.ExpectedTargetOffset.HasValue)
                {
                    // A previously-null pointer has no local-fixup record. Add one in source-offset
                    // order so Havok's sequential fixup consumers retain the canonical table layout.
                    int insertAt = localTable.Length;
                    int recordsEnd = localTable.Length;
                    if (recordsEnd >= 8 && ReadU32BE(localTable, recordsEnd - 8) == uint.MaxValue)
                    {
                        recordsEnd -= 8; // preserve the optional terminal 0xFFFFFFFF record
                        insertAt = recordsEnd;
                    }
                    for (int p = 0; p < recordsEnd; p += 8)
                    {
                        uint existingSource = ReadU32BE(localTable, p);
                        if (existingSource == (uint)allocation.PointerSourceOffset)
                            throw new InvalidDataException($"A duplicate local fixup already exists for {allocation.Description}.");
                        if (localFixupsSorted && existingSource > (uint)allocation.PointerSourceOffset)
                        {
                            insertAt = p;
                            break;
                        }
                    }

                    var expandedLocalTable = new byte[checked(localTable.Length + 8)];
                    Buffer.BlockCopy(localTable, 0, expandedLocalTable, 0, insertAt);
                    WriteU32BE(expandedLocalTable, insertAt, (uint)allocation.PointerSourceOffset);
                    WriteU32BE(expandedLocalTable, insertAt + 4, (uint)allocation.TargetOffset);
                    Buffer.BlockCopy(localTable, insertAt, expandedLocalTable, insertAt + 8, localTable.Length - insertAt);
                    localTable = expandedLocalTable;
                    matches = 1;
                }
                else if (matches != 1)
                {
                    throw new InvalidDataException($"Expected one local fixup for {allocation.Description} at 0x{allocation.PointerSourceOffset:X}, found {matches}.");
                }
                else if (allocation.AllowCreateLocalFixup)
                {
                    throw new InvalidDataException($"The requested new local fixup for {allocation.Description} was not null in the source layout (entry at 0x{matchedAt:X}).");
                }
            }

            if (allocations.Any(a => a.ReferenceArrayOriginalTargetOffset.HasValue || a.ReferenceArrayOriginalWasNull ||
                a.ListShapeChildArrayOriginalTargetOffset.HasValue))
                globalTable = RebuildGlobalReferenceFixupTable(globalTable, packfile, allocations, dataIndex);

            // The section fixup tables are stored on aligned boundaries in this layout. A
            // variable-length string may leave the payload unaligned, so pad once more before
            // relocating the tables (all existing object and string targets remain unchanged).
            while ((payload.Count & 15) != 0) payload.Add(0);
            int newLocalStart = payload.Count;
            int newGlobalStart = checked(newLocalStart + localTable.Length);
            int newVirtualStart = checked(newGlobalStart + globalTable.Length);
            int newExportsStart = checked(newVirtualStart + virtualTable.Length);
            int newImportsStart = checked(newExportsStart + exportsTable.Length);
            int newSectionEnd = checked(newImportsStart + importsTable.Length);

            byte[] newDataSection = payload
                .Concat(localTable)
                .Concat(globalTable)
                .Concat(virtualTable)
                .Concat(exportsTable)
                .Concat(importsTable)
                .ToArray();

            // Reassemble every section in its original physical order. This moves subsequent
            // sections (commonly __types__) and updates their absolute starts in the file header.
            int headerLength = parsed.Sections.Min(s => s.AbsoluteDataStart);
            if (headerLength < 0x40 + parsed.Sections.Count * 0x30 || headerLength > source.Length)
                throw new InvalidDataException("The Havok section-header table is outside the file header.");
            byte[] header = source.Take(headerLength).ToArray();
            var ordered = parsed.Sections
                .Select((s, index) => new { Section = s, Index = index })
                .OrderBy(x => x.Section.AbsoluteDataStart)
                .ToList();

            using (var stream = new MemoryStream(source.Length + newDataSection.Length - sectionEnd))
            {
                stream.Write(header, 0, header.Length);
                int expectedOldStart = headerLength;
                for (int sortedIndex = 0; sortedIndex < ordered.Count; sortedIndex++)
                {
                    var item = ordered[sortedIndex];
                    var section = item.Section;
                    int oldLength = section.EndOffset;
                    if (section.AbsoluteDataStart != expectedOldStart || oldLength < 0 ||
                        (long)section.AbsoluteDataStart + oldLength > source.Length)
                        throw new InvalidDataException("The original packfile contains an unexpected gap/overlap between sections; safe semantic array reallocation is refused.");

                    byte[] bytes = item.Index == dataIndex
                        ? newDataSection
                        : source.Skip(section.AbsoluteDataStart).Take(oldLength).ToArray();

                    int newStart = checked((int)stream.Position);
                    int sectionHeader = 0x40 + item.Index * 0x30;
                    WriteU32BE(header, sectionHeader + 0x14, (uint)newStart);
                    if (item.Index == dataIndex)
                    {
                        WriteU32BE(header, sectionHeader + 0x18, (uint)newLocalStart);
                        WriteU32BE(header, sectionHeader + 0x1C, (uint)newGlobalStart);
                        WriteU32BE(header, sectionHeader + 0x20, (uint)newVirtualStart);
                        WriteU32BE(header, sectionHeader + 0x24, (uint)newExportsStart);
                        WriteU32BE(header, sectionHeader + 0x28, (uint)newImportsStart);
                        WriteU32BE(header, sectionHeader + 0x2C, (uint)newSectionEnd);
                    }
                    stream.Write(bytes, 0, bytes.Length);
                    expectedOldStart = checked(section.AbsoluteDataStart + oldLength);
                }

                if (expectedOldStart != source.Length)
                    throw new InvalidDataException("The original packfile has trailing bytes outside its sections; safe semantic array reallocation is refused.");

                // The header was copied into the stream before its section starts were updated.
                // Rewind and overwrite that header after all new offsets have been calculated.
                byte[] result = stream.ToArray();
                Buffer.BlockCopy(header, 0, result, 0, header.Length);
                return result;
            }
        }

        private static byte[] RebuildGlobalReferenceFixupTable(byte[] originalGlobalTable,
            HkxJsonPackfile packfile, IList<HkxDataAllocation> allocations, int dataSectionIndex)
        {
            var records = packfile.GlobalFixups?.Select(f => new HkxJsonFixupRecord
            {
                SourceSection = f.SourceSection,
                SourceSectionIndex = f.SourceSectionIndex,
                SourceOffset = f.SourceOffset,
                TargetSectionIndex = f.TargetSectionIndex,
                TargetOffset = f.TargetOffset,
                TargetClassName = f.TargetClassName
            }).ToList() ?? new List<HkxJsonFixupRecord>();
            if (records.Any(r => r.SourceSectionIndex != dataSectionIndex))
                throw new NotSupportedException("Rebuilding the global fixup table is currently limited to files whose global-fixup records all originate in __data__.");
            int sourceRecordBytes = checked(records.Count * 12);
            if (sourceRecordBytes > originalGlobalTable.Length)
                throw new InvalidDataException("The original global-fixup table is shorter than its decoded records.");
            for (int i = 0; i < records.Count; i++)
            {
                int at = i * 12;
                var record = records[i];
                if (ReadU32BE(originalGlobalTable, at) != record.SourceOffset ||
                    ReadU32BE(originalGlobalTable, at + 4) != unchecked((uint)record.TargetSectionIndex) ||
                    ReadU32BE(originalGlobalTable, at + 8) != record.TargetOffset)
                    throw new InvalidDataException("The decoded global-fixup records do not match the original binary table order.");
            }
            var originalPadding = originalGlobalTable.Skip(sourceRecordBytes).ToArray();
            if (originalPadding.Any(b => b != 0xFF))
                throw new NotSupportedException("The global-fixup table has non-sentinel trailing data; safe reference-array rewriting is refused.");

            var editedRanges = new List<(int Start, int End)>();
            foreach (var allocation in allocations.Where(a =>
                a.ReferenceArrayOriginalTargetOffset.HasValue || a.ReferenceArrayOriginalWasNull))
            {
                bool wasNull = allocation.ReferenceArrayOriginalWasNull;
                int oldStart = wasNull ? allocation.TargetOffset : allocation.ReferenceArrayOriginalTargetOffset.Value;
                int oldCount = wasNull ? 0 : (allocation.ReferenceArrayOriginalElements?.Count ?? -1);
                if (oldStart < 0 || (!wasNull && oldCount <= 0))
                    throw new InvalidDataException("The original pointer-array range is invalid.");
                int oldEnd = checked(oldStart + oldCount * 4);
                if (!wasNull && editedRanges.Any(r => oldStart < r.End && oldEnd > r.Start))
                    throw new InvalidDataException("Two edited object-reference arrays overlap in the original payload.");
                if (!wasNull) editedRanges.Add((oldStart, oldEnd));

                var oldElements = allocation.ReferenceArrayOriginalElements ?? new List<HkxJsonArrayElement>();
                var oldEntries = wasNull
                    ? new List<HkxJsonFixupRecord>()
                    : records.Where(r => r.SourceOffset >= (uint)oldStart && r.SourceOffset < (uint)oldEnd).ToList();
                if (oldEntries.Count != oldCount)
                    throw new InvalidDataException("The original pointer array does not have exactly one global fixup per element.");
                if (!wasNull)
                {
                    for (int i = 0; i < oldCount; i++)
                    {
                        uint expectedSource = checked((uint)(oldStart + i * 4));
                        var oldElement = oldElements[i];
                        var matches = oldEntries.Where(r => r.SourceOffset == expectedSource).ToList();
                        if (matches.Count != 1 || matches[0].TargetSectionIndex != oldElement.TargetSectionIndex ||
                            matches[0].TargetOffset != (uint)oldElement.TargetOffset.GetValueOrDefault())
                            throw new InvalidDataException("An original pointer-array global fixup no longer matches its decoded element target.");
                    }
                    records.RemoveAll(r => r.SourceOffset >= (uint)oldStart && r.SourceOffset < (uint)oldEnd);
                }
                else if (records.Any(r => r.SourceOffset >= (uint)oldStart &&
                    r.SourceOffset < (uint)(oldStart + allocation.ResizedArrayCount * 4)))
                    throw new InvalidDataException("The newly allocated pointer-array source range collides with an existing global fixup.");

                foreach (var element in allocation.ResizedArrayField.Elements)
                {
                    string targetClassName = allocation.ReferenceArrayTargetClassName;
                    if (string.IsNullOrWhiteSpace(targetClassName) || !element.TargetSectionIndex.HasValue ||
                        !element.TargetOffset.HasValue || element.TargetSectionIndex.Value != dataSectionIndex ||
                        element.TargetOffset.Value <= 0 ||
                        !IsPointerArrayTargetClassCompatible(packfile, element.TargetClassName, targetClassName) ||
                        !packfile.VirtualObjects.Any(o => o.SectionIndex == dataSectionIndex &&
                            o.ObjectOffset == (uint)element.TargetOffset.Value &&
                            o.ClassName == element.TargetClassName &&
                            IsPointerArrayTargetClassCompatible(packfile, o.ClassName, targetClassName)))
                        throw new InvalidDataException($"A replacement reference-array entry does not target an existing __data__ {targetClassName ?? "known-class"} object.");
                    records.Add(new HkxJsonFixupRecord
                    {
                        SourceSection = "__data__",
                        SourceSectionIndex = dataSectionIndex,
                        SourceOffset = checked((uint)(allocation.TargetOffset + allocation.ResizedArrayField.Elements.IndexOf(element) * 4)),
                        TargetSectionIndex = element.TargetSectionIndex.Value,
                        TargetOffset = (uint)element.TargetOffset.Value,
                        TargetClassName = element.TargetClassName
                    });
                }
            }


            foreach (var allocation in allocations.Where(a => a.ListShapeChildArrayOriginalTargetOffset.HasValue))
            {
                int oldStart = allocation.ListShapeChildArrayOriginalTargetOffset.Value;
                var oldElements = allocation.ListShapeChildArrayOriginalElements;
                var newElements = allocation.ListShapeChildArrayField?.Elements;
                if (oldStart < 0 || oldElements == null || newElements == null ||
                    oldElements.Count == 0 || oldElements.Count != newElements.Count ||
                    allocation.Bytes == null || allocation.Bytes.Length != checked(newElements.Count * 16))
                    throw new InvalidDataException("A list-shape childInfo allocation has inconsistent original/new row counts or byte length.");

                int oldEnd = checked(oldStart + oldElements.Count * 16);
                if (editedRanges.Any(r => oldStart < r.End && oldEnd > r.Start))
                    throw new InvalidDataException("A list-shape childInfo source range overlaps another edited reference array.");
                editedRanges.Add((oldStart, oldEnd));

                var oldEntries = records.Where(r => r.SourceOffset >= (uint)oldStart &&
                    r.SourceOffset < (uint)oldEnd).ToList();
                if (oldEntries.Count != oldElements.Count)
                    throw new InvalidDataException("The original list-shape childInfo array does not have exactly one global fixup per child row.");

                for (int i = 0; i < oldElements.Count; i++)
                {
                    uint expectedSource = checked((uint)(oldStart + i * 16));
                    var oldPointer = GetChildShapePointerField(oldElements[i]);
                    string oldKey = ListShapeChildKey(oldPointer);
                    var matches = oldEntries.Where(r => r.SourceOffset == expectedSource).ToList();
                    if (matches.Count != 1 || matches[0].TargetSectionIndex != oldPointer.TargetSectionIndex ||
                        matches[0].TargetOffset != (uint)oldPointer.TargetOffset.GetValueOrDefault())
                        throw new InvalidDataException($"Original list-shape childInfo row {i} no longer matches its decoded shape pointer ({oldKey}).");
                }
                records.RemoveAll(r => r.SourceOffset >= (uint)oldStart && r.SourceOffset < (uint)oldEnd);

                var newTargetKeys = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < newElements.Count; i++)
                {
                    var pointer = GetChildShapePointerField(newElements[i]);
                    string key = ListShapeChildKey(pointer);
                    if (!newTargetKeys.Add(key) || !pointer.TargetSectionIndex.HasValue ||
                        !pointer.TargetOffset.HasValue || pointer.TargetSectionIndex.Value != dataSectionIndex ||
                        pointer.TargetOffset.Value <= 0 ||
                        !pointer.TargetClassName.EndsWith("Shape", StringComparison.Ordinal) ||
                        !packfile.VirtualObjects.Any(o => o.SectionIndex == dataSectionIndex &&
                            o.ObjectOffset == (uint)pointer.TargetOffset.Value &&
                            o.ClassName == pointer.TargetClassName))
                        throw new InvalidDataException($"Rebuilt list-shape childInfo row {i} does not target one unique existing __data__ shape object.");

                    records.Add(new HkxJsonFixupRecord
                    {
                        SourceSection = "__data__",
                        SourceSectionIndex = dataSectionIndex,
                        SourceOffset = checked((uint)(allocation.TargetOffset + i * 16)),
                        TargetSectionIndex = pointer.TargetSectionIndex.Value,
                        TargetOffset = (uint)pointer.TargetOffset.Value,
                        TargetClassName = pointer.TargetClassName
                    });
                }
                if (newTargetKeys.Count != oldElements.Count)
                    throw new InvalidDataException("A list-shape permutation changed the number of unique child shape targets.");
            }

            records = records.OrderBy(r => r.SourceOffset).ToList();
            for (int i = 1; i < records.Count; i++)
                if (records[i - 1].SourceOffset == records[i].SourceOffset)
                    throw new InvalidDataException("The rebuilt global-fixup table contains duplicate pointer sources.");
            int recordLength = checked(records.Count * 12);
            int paddingLength = 16 - (recordLength & 15);
            if (paddingLength < 12) paddingLength += 16;
            var rebuilt = new byte[checked(recordLength + paddingLength)];
            for (int i = 0; i < records.Count; i++)
            {
                int at = i * 12;
                WriteU32BE(rebuilt, at, records[i].SourceOffset);
                WriteU32BE(rebuilt, at + 4, unchecked((uint)records[i].TargetSectionIndex));
                WriteU32BE(rebuilt, at + 8, records[i].TargetOffset);
            }
            Array.Fill(rebuilt, (byte)0xFF, recordLength, paddingLength);
            return rebuilt;
        }

        private static void ApplyBodySemanticEdits(HkxCollisionDocument edited, HkxCollisionDocument baseline, byte[] output,
            List<HkxDataAllocation> dataAllocations)
        {
            int dataIndex = edited.Packfile.Sections.FindIndex(s => s.Tag == "__data__");
            if (dataIndex < 0) throw new InvalidDataException("The JSON has no __data__ section.");
            int dataStart = edited.Packfile.Sections[dataIndex].AbsoluteDataStart;

            // Validate every represented list-shape path before any semantic bytes are patched.
            // In particular, do not calculate childInfo entry addresses until the child index,
            // array range and both levels of fixup have been proven against the source graph.
            ValidateListShapeBodyBindings(baseline.Bodies, baseline.Packfile, output);
            ValidateConvexListShapeBodyBindings(baseline.Bodies, baseline.Packfile, output);

            var originalByIndex = baseline.Bodies.ToDictionary(b => b.Index);
            var listShapesNeedingBounds = new HashSet<int>();
            foreach (var body in edited.Bodies)
            {
                var original = originalByIndex[body.Index];
                EnsureBodyIdentity(body, original, edited.SchemaVersion >= 4, edited.SchemaVersion >= 11);
                if (body.Transform == null || body.RigidBody == null || body.Shape == null)
                    throw new InvalidDataException($"Body '{body.Name}' is missing required transform, rigid-body or shape metadata.");

                if (body.LocalVertices == null || original.LocalVertices == null)
                    throw new InvalidDataException($"Body '{body.Name}' is missing local vertex data.");
                if (!ShapeIdentityEqual(body.Shape, original.Shape))
                    throw new InvalidDataException($"Body '{body.Name}' changed its Havok shape class. Changing a shape class or pointer relationship is not supported yet.");
                if (body.MoppCodeBytesHex != original.MoppCodeBytesHex ||
                    !DoublesEqual(body.MoppCodeHeaderValues, original.MoppCodeHeaderValues))
                    throw new InvalidDataException($"Body '{body.Name}' edited MOPP bytecode/header directly. MOPP code is regenerated from mesh geometry and cannot be edited as raw bytes.");
                bool verticesChanged = !VectorsEqual(body.LocalVertices, original.LocalVertices);
                bool worldPlanesChanged = !PlanesEqual(body.LocalPlanes, original.LocalPlanes);
                bool bodyTransformChanged = !TransformEqual(body.Transform, original.Transform);
                bool rigidChanged = !RigidBodyEqual(body.RigidBody, original.RigidBody);
                bool chainChanged = !ShapeChainEqual(body.ShapeChain, original.ShapeChain);
                bool childTransformChanged = !ShapeChainTransformsEqual(body.ShapeChain, original.ShapeChain);
                bool insideConvexList = (body.ShapeChain ?? new List<HkxJsonShapeChainNode>())
                    .Any(n => n?.ClassName == "hkpConvexListShape");
                bool shapeMetadataChanged = !string.Equals(
                    JsonSerializer.Serialize(body.Shape, HashJsonOptions),
                    JsonSerializer.Serialize(original.Shape, HashJsonOptions), StringComparison.Ordinal);
                bool worldVerticesChanged = !VectorsEqual(body.Vertices, original.Vertices);
                bool worldPlanesReallyChanged = !PlanesEqual(body.Planes, original.Planes);
                bool triangleTopologyChangedForConvexList = !TrianglesEqual(body.Triangles, original.Triangles);
                bool localPlanesChangedForConvexList = !PlanesEqual(body.LocalPlanes, original.LocalPlanes);
                if (insideConvexList && (verticesChanged || worldPlanesChanged || worldVerticesChanged ||
                    worldPlanesReallyChanged || localPlanesChangedForConvexList || triangleTopologyChangedForConvexList ||
                    childTransformChanged || chainChanged || shapeMetadataChanged))
                    throw new NotSupportedException($"Collision edits inside hkpConvexListShape for '{body.Name}' are not supported yet. Child geometry, topology, transforms and shape metadata are read-only until cached AABB updates are implemented; rigid-body properties can still be edited.");

                if (verticesChanged || childTransformChanged)
                {
                    foreach (var node in body.ShapeChain.Where(n => n.ClassName == "hkpListShape"))
                        listShapesNeedingBounds.Add(node.ObjectOffset);
                    EnsureObjectRadius(body, original);
                }

                if (body.Kind == "convex" && body.Shape?.Type == "hkpBoxShape")
                {
                    // HkxReader currently exposes the composed body+wrapper transform on Transform
                    // while retaining wrapper-local values in ShapeChain. A safe box resize can use
                    // that composed transform, but editing it and the chain independently would
                    // double-apply wrapper offsets. Keep that operation explicitly unsupported.
                    if (bodyTransformChanged || chainChanged)
                        throw new NotSupportedException($"Transform edits on wrapped box body '{body.Name}' are not supported yet. Box half-extents and non-transform rigid-body properties can be edited safely.");
                    bool triangleTopologyChanged = !TrianglesEqual(body.Triangles, original.Triangles);
                    bool boxDimensionsChanged = !VectorEqual(body.Shape.BoxHalfExtents, original.Shape?.BoxHalfExtents);
                    if (triangleTopologyChanged || ((verticesChanged || worldPlanesChanged) && !boxDimensionsChanged))
                        throw new NotSupportedException($"Box collision geometry for '{body.Name}' can be resized through shape.boxHalfExtents. Arbitrary vertex, plane or triangle edits are not supported.");
                    if (boxDimensionsChanged)
                    {
                        if (!BoxGeometryMatchesHalfExtents(body))
                            throw new InvalidDataException($"Box body '{body.Name}' has derived vertices/planes that do not match shape.boxHalfExtents.");
                        PatchBoxHalfExtents(output, dataStart, body);
                    }
                }
                else if (body.Kind == "sphere" && body.Shape?.Type == "hkpSphereShape")
                {
                    bool sphereRadiusChanged = !DoubleEqual(body.Shape.SphereRadius ?? 0, original.Shape?.SphereRadius ?? 0);
                    bool localVerticesChanged = !VectorsEqual(body.LocalVertices, original.LocalVertices);
                    bool previewTrianglesChanged = !TrianglesEqual(body.Triangles, original.Triangles);
                    bool planesChanged = !PlanesEqual(body.LocalPlanes, original.LocalPlanes) ||
                        !PlanesEqual(body.Planes, original.Planes);
                    if (chainChanged)
                        throw new NotSupportedException($"Wrapper/list topology edits on sphere body '{body.Name}' are not supported. The existing shape chain is preserved.");
                    if (bodyTransformChanged && (body.ShapeChain?.Count ?? 0) > 0)
                        throw new NotSupportedException($"Transform edits on wrapped sphere body '{body.Name}' are not supported yet. Direct rigid-body spheres may be transformed.");
                    if (!sphereRadiusChanged && (localVerticesChanged || previewTrianglesChanged || planesChanged))
                        throw new NotSupportedException($"Sphere collision geometry for '{body.Name}' is derived from shape.sphereRadius. Edit only that scalar; preview vertices/triangles are not writable arrays.");
                    if (sphereRadiusChanged)
                    {
                        if (!SpherePreviewMatchesRadius(body))
                            throw new InvalidDataException($"Sphere body '{body.Name}' has preview geometry that does not match shape.sphereRadius.");
                        PatchSphereRadius(output, dataStart, body);
                    }
                }
                else if (body.Kind == "capsule" && body.Shape?.Type == "hkpCapsuleShape")
                {
                    bool capsuleParametersChanged =
                        !DoubleEqual(body.Shape.CapsuleRadius ?? 0, original.Shape?.CapsuleRadius ?? 0) ||
                        !VectorEqual(body.Shape.CapsuleVertexA, original.Shape?.CapsuleVertexA) ||
                        !VectorEqual(body.Shape.CapsuleVertexB, original.Shape?.CapsuleVertexB);
                    bool previewVerticesChanged = !VectorsEqual(body.LocalVertices, original.LocalVertices);
                    bool previewTrianglesChanged = !TrianglesEqual(body.Triangles, original.Triangles);
                    bool planesChanged = !PlanesEqual(body.LocalPlanes, original.LocalPlanes) ||
                        !PlanesEqual(body.Planes, original.Planes);
                    if (chainChanged)
                        throw new NotSupportedException($"Wrapper/list topology edits on capsule body '{body.Name}' are not supported. The existing shape chain is preserved.");
                    if (capsuleParametersChanged && (body.ShapeChain?.Count ?? 0) > 0)
                        throw new NotSupportedException($"Capsule radius/endpoint edits on wrapped body '{body.Name}' are not supported yet. Direct hkpCapsuleShape bodies can be edited safely.");
                    if (bodyTransformChanged && (body.ShapeChain?.Count ?? 0) > 0)
                        throw new NotSupportedException($"Transform edits on wrapped capsule body '{body.Name}' are not supported yet. Direct rigid-body capsules may be transformed.");
                    if (!capsuleParametersChanged && (previewVerticesChanged || previewTrianglesChanged || planesChanged))
                        throw new NotSupportedException($"Capsule collision geometry for '{body.Name}' is derived from shape.capsuleRadius/capsuleVertexA/capsuleVertexB. Preview vertices/triangles are not writable arrays.");
                    if (capsuleParametersChanged)
                    {
                        if (!CapsulePreviewMatchesParameters(body))
                            throw new InvalidDataException($"Capsule body '{body.Name}' has preview geometry that does not match its radius/endpoints.");
                        PatchCapsuleParameters(output, dataStart, body);
                    }
                }
                else if (body.Kind == "triangle" && body.Shape?.Type == "hkpTriangleShape")
                {
                    bool triangleParametersChanged =
                        !DoubleEqual(body.Shape.TriangleRadius ?? 0, original.Shape?.TriangleRadius ?? 0) ||
                        !VectorEqual(body.Shape.TriangleVertexA, original.Shape?.TriangleVertexA) ||
                        !VectorEqual(body.Shape.TriangleVertexB, original.Shape?.TriangleVertexB) ||
                        !VectorEqual(body.Shape.TriangleVertexC, original.Shape?.TriangleVertexC);
                    bool immutableMetadataChanged =
                        body.Shape.TriangleWeldingInfo != original.Shape?.TriangleWeldingInfo ||
                        body.Shape.TriangleWeldingType != original.Shape?.TriangleWeldingType ||
                        body.Shape.TriangleIsExtruded != original.Shape?.TriangleIsExtruded ||
                        !VectorEqual(body.Shape.TriangleExtrusion, original.Shape?.TriangleExtrusion);
                    bool previewVerticesChanged = !VectorsEqual(body.LocalVertices, original.LocalVertices);
                    bool previewTrianglesChanged = !TrianglesEqual(body.Triangles, original.Triangles);
                    bool previewPlanesChanged = !PlanesEqual(body.LocalPlanes, original.LocalPlanes) ||
                        !PlanesEqual(body.Planes, original.Planes);
                    if (immutableMetadataChanged)
                        throw new NotSupportedException($"Triangle welding/extrusion metadata edits for '{body.Name}' are not supported. These source fields are retained unchanged.");
                    if (chainChanged)
                        throw new NotSupportedException($"Wrapper/list topology edits on triangle body '{body.Name}' are not supported. The existing shape chain is preserved.");
                    if (bodyTransformChanged && (body.ShapeChain?.Count ?? 0) > 0)
                        throw new NotSupportedException($"Transform edits on wrapped triangle body '{body.Name}' are not supported yet. Direct hkpTriangleShape bodies may be transformed.");
                    if (triangleParametersChanged && (body.ShapeChain?.Count ?? 0) > 0)
                        throw new NotSupportedException($"Triangle parameter edits on wrapped body '{body.Name}' are not supported yet. Direct hkpTriangleShape bodies can be edited safely.");
                    if (triangleParametersChanged && (body.Shape.TriangleIsExtruded ?? 0) != 0)
                        throw new NotSupportedException($"Triangle parameter edits on extruded body '{body.Name}' are not supported yet. Extruded triangle preview/write-back needs a dedicated extrusion model.");
                    if (!triangleParametersChanged && (previewVerticesChanged || previewTrianglesChanged || previewPlanesChanged))
                        throw new NotSupportedException($"Triangle geometry for '{body.Name}' is derived from shape.triangleVertexA/B/C. Edit those fields only; preview vertices/triangles/planes are not independent writable arrays.");
                    if (triangleParametersChanged)
                    {
                        if (!TrianglePreviewMatchesParameters(body))
                            throw new InvalidDataException($"Triangle body '{body.Name}' has preview geometry that does not match shape.triangleVertexA/B/C.");
                        PatchTriangleParameters(output, dataStart, body);
                    }
                }
                else if (body.Kind == "cylinder" && body.Shape?.Type == "hkpCylinderShape")
                {
                    bool cylinderParametersChanged =
                        !DoubleEqual(body.Shape.CylinderConvexRadius ?? 0, original.Shape?.CylinderConvexRadius ?? 0) ||
                        !DoubleEqual(body.Shape.CylinderRadius ?? 0, original.Shape?.CylinderRadius ?? 0) ||
                        !DoubleEqual(body.Shape.CylinderBaseRadiusFactorForHeightFieldCollisions ?? 0, original.Shape?.CylinderBaseRadiusFactorForHeightFieldCollisions ?? 0) ||
                        !VectorEqual(body.Shape.CylinderVertexA, original.Shape?.CylinderVertexA) ||
                        !VectorEqual(body.Shape.CylinderVertexB, original.Shape?.CylinderVertexB) ||
                        !VectorEqual(body.Shape.CylinderPerpendicular1, original.Shape?.CylinderPerpendicular1) ||
                        !VectorEqual(body.Shape.CylinderPerpendicular2, original.Shape?.CylinderPerpendicular2);
                    bool previewGeometryChanged = !VectorsEqual(body.LocalVertices, original.LocalVertices) ||
                        !VectorsEqual(body.Vertices, original.Vertices) || !TrianglesEqual(body.Triangles, original.Triangles) ||
                        !PlanesEqual(body.LocalPlanes, original.LocalPlanes) || !PlanesEqual(body.Planes, original.Planes);
                    if (chainChanged || childTransformChanged || (bodyTransformChanged && (body.ShapeChain?.Count ?? 0) > 0))
                        throw new NotSupportedException($"Wrapper/list topology or transform edits on cylinder body '{body.Name}' are not supported. The existing shape chain is preserved.");
                    if (cylinderParametersChanged || previewGeometryChanged)
                        throw new NotSupportedException($"hkpCylinderShape geometry for '{body.Name}' is currently read-only. Its preview geometry is derived from cylinder radius/endpoints; preserve the source parameters until a real Home cylinder fixture validates write-back.");
                }
                else if (body.Kind == "plane" && body.Shape?.Type == "hkpPlaneShape")
                {
                    bool previewGeometryChanged = verticesChanged || worldVerticesChanged ||
                        !TrianglesEqual(body.Triangles, original.Triangles) || worldPlanesChanged || worldPlanesReallyChanged;
                    if (chainChanged || childTransformChanged || (bodyTransformChanged && (body.ShapeChain?.Count ?? 0) > 0))
                        throw new NotSupportedException($"Wrapper/list topology or transform edits on hkpPlaneShape body '{body.Name}' are not supported yet; preserve its original plane/AABB chain.");
                    if (shapeMetadataChanged || previewGeometryChanged)
                        throw new NotSupportedException($"hkpPlaneShape geometry for '{body.Name}' is read-only. Edit of the plane equation, clipping AABB or derived preview is blocked until a real Home plane fixture validates bounds and update semantics.");
                }
                else if (body.Kind == "multiSphere" && body.Shape?.Type == "hkpMultiSphereShape")
                {
                    bool previewGeometryChanged = verticesChanged || worldVerticesChanged ||
                        !TrianglesEqual(body.Triangles, original.Triangles) || worldPlanesChanged || worldPlanesReallyChanged;
                    if (chainChanged || childTransformChanged || (bodyTransformChanged && (body.ShapeChain?.Count ?? 0) > 0))
                        throw new NotSupportedException($"Wrapper/list topology or transform edits on hkpMultiSphereShape body '{body.Name}' are not supported yet; preserve its original sphere-record chain.");
                    if (shapeMetadataChanged || previewGeometryChanged)
                        throw new NotSupportedException($"hkpMultiSphereShape geometry for '{body.Name}' is read-only. Edit of inline center/radius records or derived preview is blocked until a real Home multi-sphere fixture validates its serialization semantics.");
                }
                else if (body.Kind == "convex")
                {
                    bool triangleTopologyChanged = !TrianglesEqual(body.Triangles, original.Triangles);
                    if ((verticesChanged || triangleTopologyChanged) && worldPlanesChanged)
                        throw new InvalidDataException($"Body '{body.Name}' changed vertices/triangles and localPlanes together. Edit vertices/triangles to regenerate planes, or edit localPlanes separately.");

                    if (verticesChanged || triangleTopologyChanged || worldPlanesChanged)
                        PatchConvexVerticesAndPlanes(output, dataStart, body, original, dataAllocations,
                            regeneratePlanes: verticesChanged || triangleTopologyChanged);

                    PatchConvexShapeMetadata(output, dataStart, body, original, verticesChanged);
                }
                else if (body.Kind == "mesh")
                {
                    bool meshGeometryChanged = verticesChanged || !TrianglesEqual(body.Triangles, original.Triangles) ||
                        !DoublesEqual(body.MeshVertexW, original.MeshVertexW) ||
                        !IntsEqual(body.MeshTriangleTrailingData, original.MeshTriangleTrailingData) ||
                        !IntsEqual(body.MeshMaterialIndices, original.MeshMaterialIndices);
                    if (meshGeometryChanged)
                    {
                        if (body.HavokMoppCodeOffset > 0)
                        {
                            if (original.HavokMoppCodeOffset <= 0 ||
                                original.HavokMoppCodeDataOffset <= 0 ||
                                original.HavokMoppCodeByteLength <= 0 ||
                                body.ShapeChain == null || !body.ShapeChain.Any(n => n.ClassName == "hkpMoppBvTreeShape" && n.ObjectOffset == body.HavokShapeOffset))
                                throw new InvalidDataException($"Body '{body.Name}' has incomplete hkpMoppBvTreeShape metadata; MOPP regeneration is refused.");

                            // Generate and internally verify a conservative MOPP BVH for the edited
                            // mesh. The source bytecode is retained in the JSON as the immutable baseline;
                            // the rebuilt bytecode is written to a newly allocated __data__ array.
                            var compiledMopp = HkxMoppCompiler.Compile(body.LocalVertices, body.Triangles);
                            PatchSimpleMeshGeometry(output, dataStart, body, original, dataAllocations, allowMopp: true);
                            PatchMoppCode(output, dataStart, body, original, compiledMopp, dataAllocations);
                        }
                        else
                        {
                            PatchSimpleMeshGeometry(output, dataStart, body, original, dataAllocations);
                        }
                    }
                }
                else if (verticesChanged || worldPlanesChanged)
                {
                    throw new InvalidDataException($"Body '{body.Name}' uses unsupported shape type '{body.Kind}'.");
                }

                if (bodyTransformChanged || rigidChanged || verticesChanged || chainChanged)
                    PatchRigidBody(output, dataStart, body, original);

                if (chainChanged)
                    PatchShapeChain(output, dataStart, dataIndex, edited.Packfile, body, original, dataAllocations);
            }

            foreach (int listShapeOffset in listShapesNeedingBounds)
                RebuildListShapeBounds(output, dataStart, listShapeOffset, edited.Bodies);
        }

        private static bool IsNewPrimitiveCollisionShape(string shapeType) =>
            string.Equals(shapeType, "hkpBoxShape", StringComparison.Ordinal) ||
            string.Equals(shapeType, "hkpSphereShape", StringComparison.Ordinal) ||
            string.Equals(shapeType, "hkpCapsuleShape", StringComparison.Ordinal) ||
            string.Equals(shapeType, "hkpTriangleShape", StringComparison.Ordinal) ||
            string.Equals(shapeType, "hkpCylinderShape", StringComparison.Ordinal) ||
            string.Equals(shapeType, "hkpPlaneShape", StringComparison.Ordinal) ||
            string.Equals(shapeType, "hkpMultiSphereShape", StringComparison.Ordinal);

        private static bool ShapeIdentityEqual(HkxJsonShape a, HkxJsonShape b)
        {
            if (a == null || b == null) return a == b;
            return a.Type == b.Type && a.ChildType == b.ChildType;
        }

        private static void EnsureObjectRadius(HkxJsonBody body, HkxJsonBody original)
        {
            if (body.RigidBody == null || original.RigidBody == null || body.Transform?.Translation == null) return;
            var world = TransformLocalVerticesToWorld(body, body.LocalVertices);
            double radius = 0;
            foreach (var v in world)
            {
                double x = v.X - body.Transform.Translation.X;
                double y = v.Y - body.Transform.Translation.Y;
                double z = v.Z - body.Transform.Translation.Z;
                radius = Math.Max(radius, Math.Sqrt(x * x + y * y + z * z));
            }
            // Never shrink a source broad-phase radius just because a mesh has a looser legacy bound.
            body.RigidBody.ObjectRadius = Math.Max(original.RigidBody.ObjectRadius, radius);
        }

        private static void RebuildListShapeBounds(byte[] output, int dataStart, int listShapeOffset, List<HkxJsonBody> bodies)
        {
            var members = new List<(HkxJsonBody Body, int ChainIndex)>();
            foreach (var body in bodies)
            {
                int index = (body.ShapeChain ?? new List<HkxJsonShapeChainNode>())
                    .FindIndex(n => n.ClassName == "hkpListShape" && n.ObjectOffset == listShapeOffset);
                if (index >= 0) members.Add((body, index));
            }
            if (members.Count == 0) return;

            uint declaredChildCount = ReadU32BE(output, dataStart + listShapeOffset + 0x1C);
            if (declaredChildCount == 0 || declaredChildCount > 10000)
                throw new InvalidDataException($"List shape at 0x{listShapeOffset:X} has an invalid or unreasonable child count.");
            var childIndices = new HashSet<int>();
            var points = new List<HkxJsonVector3>();
            foreach (var entry in members)
            {
                var node = entry.Body.ShapeChain[entry.ChainIndex];
                if (node.ChildIndex < 0 || node.ChildIndex >= declaredChildCount)
                    throw new InvalidDataException($"List-shape child index {node.ChildIndex} is outside the declared child count.");
                childIndices.Add(node.ChildIndex);
                var (rotation, translation) = ShapeSubtreeTransform(entry.Body, entry.ChainIndex + 1);
                foreach (var v in entry.Body.LocalVertices)
                {
                    var p = Multiply(rotation, v);
                    points.Add(new HkxJsonVector3(p[0] + translation[0], p[1] + translation[1], p[2] + translation[2]));
                }
            }

            if (childIndices.Count != declaredChildCount)
                throw new InvalidDataException($"Cannot safely recalculate list-shape bounds at 0x{listShapeOffset:X}: only {childIndices.Count} of {declaredChildCount} children were decoded.");
            if (points.Count == 0)
                throw new InvalidDataException($"Cannot safely recalculate list-shape bounds at 0x{listShapeOffset:X}: the decoded children contain no vertices.");
            if (points.Any(v => !double.IsFinite(v.X) || !double.IsFinite(v.Y) || !double.IsFinite(v.Z)))
                throw new InvalidDataException($"Cannot safely recalculate list-shape bounds at 0x{listShapeOffset:X}: a decoded child vertex is not finite.");

            var min = new[] { points.Min(v => v.X), points.Min(v => v.Y), points.Min(v => v.Z) };
            var max = new[] { points.Max(v => v.X), points.Max(v => v.Y), points.Max(v => v.Z) };
            int shape = dataStart + listShapeOffset;
            for (int i = 0; i < 3; i++)
            {
                WriteF32BE(output, shape + 0x30 + i * 4, (max[i] - min[i]) * .5);
                WriteF32BE(output, shape + 0x40 + i * 4, (max[i] + min[i]) * .5);
            }
        }

        private static (double[] Rotation, double[] Translation) ShapeSubtreeTransform(HkxJsonBody body, int startChainIndex)
        {
            var rotation = new[] { 1d, 0, 0, 0, 1, 0, 0, 0, 1 };
            var translation = new[] { 0d, 0, 0 };
            for (int i = startChainIndex; i < body.ShapeChain.Count; i++)
            {
                var node = body.ShapeChain[i];
                if (node.ClassName == "hkpConvexTranslateShape")
                {
                    var v = node.Translation ?? new HkxJsonVector3();
                    var moved = Multiply(rotation, v);
                    for (int c = 0; c < 3; c++) translation[c] += moved[c];
                }
                else if (node.ClassName == "hkpConvexTransformShape" && node.TransformComponents?.Count == 16)
                {
                    var c = node.TransformComponents;
                    var childR = new[]
                    {
                        c[0], c[4], c[8],
                        c[1], c[5], c[9],
                        c[2], c[6], c[10]
                    };
                    var moved = Multiply(rotation, new HkxJsonVector3(c[12], c[13], c[14]));
                    for (int k = 0; k < 3; k++) translation[k] += moved[k];
                    rotation = Multiply3x3(rotation, childR);
                }
            }
            return (rotation, translation);
        }

        private static uint ReadU32BE(byte[] bytes, int at)
        {
            if (at < 0 || at > bytes.Length - 4) throw new InvalidDataException("A Havok read is outside the output HKX.");
            return (uint)(bytes[at] << 24 | bytes[at + 1] << 16 | bytes[at + 2] << 8 | bytes[at + 3]);
        }

        private static void PatchConvexVerticesAndPlanes(byte[] output, int dataStart, HkxJsonBody body,
            HkxJsonBody original, List<HkxDataAllocation> allocations, bool regeneratePlanes)
        {
            if (body.Shape == null || original.Shape == null)
                throw new InvalidDataException($"Body '{body.Name}' is missing convex shape metadata.");
            if (body.LocalVertices == null || body.LocalVertices.Count < 4)
                throw new InvalidDataException($"Convex body '{body.Name}' must contain at least four local vertices.");
            if (body.Triangles == null || body.Triangles.Count < 4)
                throw new InvalidDataException($"Convex body '{body.Name}' must contain face triangles for plane generation.");

            if (regeneratePlanes)
                body.LocalPlanes = BuildConvexPlanesForEdit(body);
            else
                ValidateConvexPlanes(body.LocalVertices, body.LocalPlanes, body.Name);

            if (body.LocalPlanes == null || body.LocalPlanes.Count < 4)
                throw new InvalidDataException($"Convex body '{body.Name}' must contain at least four valid planes.");

            // Keep the readable geometry view coherent with the values that are actually written.
            // This matters when localVertices regenerate planes or a user edits localPlanes directly.
            body.Planes = TransformLocalPlanesToWorld(body, body.LocalPlanes)
                .Select(p => new HkxJsonPlane
                {
                    Normal = new HkxJsonVector3(p.n.X, p.n.Y, p.n.Z),
                    Distance = p.d
                }).ToList();
            if (body.Vertices != null && body.Vertices.Count > 0)
            {
                body.Bounds = new HkxJsonBounds
                {
                    Min = new HkxJsonVector3(body.Vertices.Min(v => v.X), body.Vertices.Min(v => v.Y), body.Vertices.Min(v => v.Z)),
                    Max = new HkxJsonVector3(body.Vertices.Max(v => v.X), body.Vertices.Max(v => v.Y), body.Vertices.Max(v => v.Z))
                };
            }

            int vertexCount = body.LocalVertices.Count;
            int blockCount = checked((vertexCount + 3) / 4);
            int planeCount = body.LocalPlanes.Count;
            bool vertexLayoutChanged = vertexCount != original.LocalVertices.Count;
            bool planeLayoutChanged = planeCount != original.LocalPlanes.Count;

            byte[] vertexBytes = BuildFourVectorVertexBytes(body.LocalVertices);
            if (vertexLayoutChanged)
            {
                allocations.Add(new HkxDataAllocation
                {
                    PointerSourceOffset = checked(body.HavokShapeOffset + 0x40),
                    ExpectedTargetOffset = original.HavokVerticesDataOffset,
                    Bytes = vertexBytes,
                    Description = $"vertices for {body.Name}"
                });
            }
            else if (!VectorsEqual(body.LocalVertices, original.LocalVertices))
            {
                PatchBytes(output, dataStart + body.HavokVerticesDataOffset, vertexBytes, $"vertices for {body.Name}");
            }

            byte[] planeBytes = BuildPlaneBytes(body.LocalPlanes);
            if (planeLayoutChanged)
            {
                allocations.Add(new HkxDataAllocation
                {
                    PointerSourceOffset = checked(body.HavokShapeOffset + 0x50),
                    ExpectedTargetOffset = original.HavokPlanesDataOffset,
                    Bytes = planeBytes,
                    Description = $"planes for {body.Name}"
                });
            }
            else if (!PlanesEqual(body.LocalPlanes, original.LocalPlanes))
            {
                PatchBytes(output, dataStart + body.HavokPlanesDataOffset, planeBytes, $"planes for {body.Name}");
            }

            // These are derived shape counters/capacities. Keep the original Havok high-bit flags
            // while updating the allocated block and plane counts to the newly emitted arrays.
            uint vertexCapacityFlags = (original.Shape.VertexCapacityFlags & 0xC0000000u) | (uint)blockCount;
            uint planeCapacityFlags = (original.Shape.PlaneCapacityFlags & 0xC0000000u) | (uint)planeCount;
            body.Shape.VertexBlockCount = (uint)blockCount;
            body.Shape.VertexCapacityFlags = vertexCapacityFlags;
            body.Shape.VertexCount = (uint)vertexCount;
            body.Shape.PlaneCount = (uint)planeCount;
            body.Shape.PlaneCapacityFlags = planeCapacityFlags;

            int shape = dataStart + body.HavokShapeOffset;
            WriteU32BE(output, shape + 0x44, (uint)blockCount);
            WriteU32BE(output, shape + 0x48, vertexCapacityFlags);
            WriteU32BE(output, shape + 0x4C, (uint)vertexCount);
            WriteU32BE(output, shape + 0x54, (uint)planeCount);
            WriteU32BE(output, shape + 0x58, planeCapacityFlags);
        }

        private static byte[] BuildFourVectorVertexBytes(IList<HkxJsonVector3> vertices)
        {
            int blocks = checked((vertices.Count + 3) / 4);
            byte[] bytes = new byte[checked(blocks * 48)];
            for (int block = 0; block < blocks; block++)
            {
                for (int k = 0; k < 4; k++)
                {
                    int index = Math.Min(block * 4 + k, vertices.Count - 1);
                    var v = vertices[index];
                    int at = block * 48;
                    WriteF32BE(bytes, at + 4 * k, v.X);
                    WriteF32BE(bytes, at + 16 + 4 * k, v.Y);
                    WriteF32BE(bytes, at + 32 + 4 * k, v.Z);
                }
            }
            return bytes;
        }

        private static byte[] BuildPlaneBytes(IList<HkxJsonPlane> planes)
        {
            byte[] bytes = new byte[checked(planes.Count * 16)];
            for (int i = 0; i < planes.Count; i++)
            {
                var plane = planes[i];
                if (plane?.Normal == null)
                    throw new InvalidDataException("A convex plane is missing its normal.");
                WriteF32BE(bytes, i * 16, plane.Normal.X);
                WriteF32BE(bytes, i * 16 + 4, plane.Normal.Y);
                WriteF32BE(bytes, i * 16 + 8, plane.Normal.Z);
                WriteF32BE(bytes, i * 16 + 12, plane.Distance);
            }
            return bytes;
        }

        private static void PatchBytes(byte[] output, int offset, byte[] bytes, string description)
        {
            if (offset < 0 || bytes == null || (long)offset + bytes.Length > output.Length)
                throw new InvalidDataException($"The {description} array is outside the output HKX.");
            Buffer.BlockCopy(bytes, 0, output, offset, bytes.Length);
        }

        private static void ValidateConvexPlanes(IList<HkxJsonVector3> vertices, IList<HkxJsonPlane> planes, string bodyName)
        {
            if (vertices == null || vertices.Count < 4 || planes == null || planes.Count < 4)
                throw new InvalidDataException($"Convex body '{bodyName}' has insufficient vertices or planes.");
            const double tolerance = 2e-4;
            foreach (var plane in planes)
            {
                if (plane?.Normal == null)
                    throw new InvalidDataException($"Convex body '{bodyName}' contains a plane without a normal.");
                double length = Math.Sqrt(plane.Normal.X * plane.Normal.X + plane.Normal.Y * plane.Normal.Y + plane.Normal.Z * plane.Normal.Z);
                if (length < 1e-8)
                    throw new InvalidDataException($"Convex body '{bodyName}' contains a zero-length plane normal.");
                int coplanar = 0;
                foreach (var vertex in vertices)
                {
                    double distance = plane.Normal.X * vertex.X + plane.Normal.Y * vertex.Y +
                        plane.Normal.Z * vertex.Z + plane.Distance;
                    if (distance > tolerance * length)
                        throw new InvalidDataException($"Convex body '{bodyName}' has a vertex outside one of its planes.");
                    if (Math.Abs(distance) <= tolerance * length) coplanar++;
                }
                if (coplanar < 3)
                    throw new InvalidDataException($"Convex body '{bodyName}' has a plane that does not contain at least three vertices.");
            }
        }

        /// <summary>
        /// Planes for edited convex vertices. The stored face triangulation is tried first, so an edit
        /// that keeps the original topology writes the same planes as before. When it no longer fits
        /// (a vertex was added, removed or moved past a neighbouring face), the convex hull of the
        /// edited vertices is recomputed and its faces replace body.Triangles.
        /// </summary>
        private static List<HkxJsonPlane> BuildConvexPlanesForEdit(HkxJsonBody body)
        {
            var vertices = body.LocalVertices;
            if (vertices == null || vertices.Count < 4)
                throw new InvalidDataException($"Convex body '{body.Name}' must contain at least four local vertices.");
            bool trianglesUsable = body.Triangles != null && body.Triangles.Count >= 4 &&
                body.Triangles.All(t => t != null && t.Length >= 3 && t.Take(3).All(i => i >= 0 && i < vertices.Count));
            if (trianglesUsable)
            {
                try { return BuildConvexPlanes(vertices, body.Triangles, body.Name); }
                catch (InvalidDataException) { /* stale topology: rebuild the hull below */ }
            }
            var hull = ConvexHullTriangles(vertices, body.Name);
            var planes = BuildConvexPlanes(vertices, hull, body.Name);
            body.Triangles = hull;
            return planes;
        }

        /// <summary>Incremental 3D convex hull. Returns outward-facing triangles indexing the input vertices;
        /// interior points are left unreferenced (they remain harmless vertex records).</summary>
        private static List<int[]> ConvexHullTriangles(IList<HkxJsonVector3> v, string bodyName)
        {
            int n = v.Count;
            double X(int i) => v[i].X; double Y(int i) => v[i].Y; double Z(int i) => v[i].Z;
            double minX = v.Min(p => p.X), maxX = v.Max(p => p.X), minY = v.Min(p => p.Y), maxY = v.Max(p => p.Y), minZ = v.Min(p => p.Z), maxZ = v.Max(p => p.Z);
            double diag = Math.Sqrt((maxX - minX) * (maxX - minX) + (maxY - minY) * (maxY - minY) + (maxZ - minZ) * (maxZ - minZ));
            if (!(diag > 1e-9) || double.IsInfinity(diag))
                throw new InvalidDataException($"Convex body '{bodyName}' has no usable spatial extent.");
            double eps = diag * 1e-7;

            double Orient(int a, int b, int c, int d)
            {
                double ux = X(b) - X(a), uy = Y(b) - Y(a), uz = Z(b) - Z(a);
                double wx = X(c) - X(a), wy = Y(c) - Y(a), wz = Z(c) - Z(a);
                double nx = uy * wz - uz * wy, ny = uz * wx - ux * wz, nz = ux * wy - uy * wx;
                double len = Math.Sqrt(nx * nx + ny * ny + nz * nz);
                if (len < 1e-30) return 0;
                return (nx * (X(d) - X(a)) + ny * (Y(d) - Y(a)) + nz * (Z(d) - Z(a))) / len; // signed distance of d
            }

            // Initial tetrahedron from extreme, non-degenerate points.
            int i0 = 0, i1 = -1, i2 = -1, i3 = -1;
            for (int i = 1; i < n; i++) if (X(i) < X(i0)) i0 = i;
            double best = -1;
            for (int i = 0; i < n; i++)
            {
                double dx = X(i) - X(i0), dy = Y(i) - Y(i0), dz = Z(i) - Z(i0), d = dx * dx + dy * dy + dz * dz;
                if (d > best) { best = d; i1 = i; }
            }
            best = -1;
            for (int i = 0; i < n; i++)
            {
                double ux = X(i1) - X(i0), uy = Y(i1) - Y(i0), uz = Z(i1) - Z(i0);
                double wx = X(i) - X(i0), wy = Y(i) - Y(i0), wz = Z(i) - Z(i0);
                double cx = uy * wz - uz * wy, cy = uz * wx - ux * wz, cz = ux * wy - uy * wx, d = cx * cx + cy * cy + cz * cz;
                if (d > best) { best = d; i2 = i; }
            }
            best = -1;
            for (int i = 0; i < n; i++)
            {
                double d = Math.Abs(Orient(i0, i1, i2, i));
                if (d > best) { best = d; i3 = i; }
            }
            if (i1 < 0 || i2 < 0 || i3 < 0 || best <= eps)
                throw new InvalidDataException($"Convex body '{bodyName}' is flat or degenerate; a convex hull needs volume.");

            var faces = new List<int[]>();
            void AddFace(int a, int b, int c, int inside)
            {
                if (Orient(a, b, c, inside) > 0) faces.Add(new[] { a, c, b });
                else faces.Add(new[] { a, b, c });
            }
            AddFace(i0, i1, i2, i3); AddFace(i0, i1, i3, i2); AddFace(i0, i2, i3, i1); AddFace(i1, i2, i3, i0);
            var interior = new[] { (X(i0) + X(i1) + X(i2) + X(i3)) / 4, (Y(i0) + Y(i1) + Y(i2) + Y(i3)) / 4, (Z(i0) + Z(i1) + Z(i2) + Z(i3)) / 4 };

            for (int p = 0; p < n; p++)
            {
                if (p == i0 || p == i1 || p == i2 || p == i3) continue;
                var visible = new List<int>();
                for (int f = 0; f < faces.Count; f++)
                    if (Orient(faces[f][0], faces[f][1], faces[f][2], p) > eps) visible.Add(f);
                if (visible.Count == 0) continue; // inside or on the hull
                var edges = new Dictionary<(int, int), int>();
                foreach (int f in visible)
                    for (int k = 0; k < 3; k++)
                    {
                        var e = (faces[f][k], faces[f][(k + 1) % 3]);
                        edges[e] = edges.TryGetValue(e, out int c) ? c + 1 : 1;
                    }
                var visibleSet = new HashSet<int>(visible);
                var kept = new List<int[]>();
                for (int f = 0; f < faces.Count; f++) if (!visibleSet.Contains(f)) kept.Add(faces[f]);
                foreach (var e in edges.Keys)
                    if (!edges.ContainsKey((e.Item2, e.Item1))) // horizon edge: keeps its winding
                        kept.Add(new[] { e.Item1, e.Item2, p });
                faces = kept;
            }

            // Final orientation check against the interior point (new faces inherit outward winding).
            foreach (var f in faces)
            {
                double ux = X(f[1]) - X(f[0]), uy = Y(f[1]) - Y(f[0]), uz = Z(f[1]) - Z(f[0]);
                double wx = X(f[2]) - X(f[0]), wy = Y(f[2]) - Y(f[0]), wz = Z(f[2]) - Z(f[0]);
                double nx = uy * wz - uz * wy, ny = uz * wx - ux * wz, nz = ux * wy - uy * wx;
                if (nx * (interior[0] - X(f[0])) + ny * (interior[1] - Y(f[0])) + nz * (interior[2] - Z(f[0])) > 0)
                    (f[1], f[2]) = (f[2], f[1]);
            }
            if (faces.Count < 4)
                throw new InvalidDataException($"Convex body '{bodyName}' did not produce a closed convex hull.");
            return faces;
        }

        private static List<HkxJsonPlane> BuildConvexPlanes(List<HkxJsonVector3> vertices, List<int[]> triangles, string bodyName)
        {
            if (vertices == null || vertices.Count < 4 || triangles == null || triangles.Count == 0)
                throw new InvalidDataException("A convex hull requires at least four vertices and a face triangulation.");

            double cx = vertices.Average(v => v.X), cy = vertices.Average(v => v.Y), cz = vertices.Average(v => v.Z);
            var result = new List<HkxJsonPlane>();
            foreach (var tri in triangles)
            {
                if (tri == null || tri.Length < 3 || tri[0] < 0 || tri[1] < 0 || tri[2] < 0 ||
                    tri[0] >= vertices.Count || tri[1] >= vertices.Count || tri[2] >= vertices.Count)
                    throw new InvalidDataException("A convex triangle references an invalid vertex index.");

                var a = vertices[tri[0]]; var b = vertices[tri[1]]; var c = vertices[tri[2]];
                double ux = b.X - a.X, uy = b.Y - a.Y, uz = b.Z - a.Z;
                double vx = c.X - a.X, vy = c.Y - a.Y, vz = c.Z - a.Z;
                double nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx;
                double length = Math.Sqrt(nx * nx + ny * ny + nz * nz);
                if (length < 1e-10) throw new InvalidDataException("A convex face became degenerate after vertex editing.");
                nx /= length; ny /= length; nz /= length;
                double distance = -(nx * a.X + ny * a.Y + nz * a.Z);
                if (nx * cx + ny * cy + nz * cz + distance > 0)
                {
                    nx = -nx; ny = -ny; nz = -nz; distance = -distance;
                }

                bool duplicate = result.Any(p =>
                    Math.Abs(p.Normal.X - nx) < 1e-4 &&
                    Math.Abs(p.Normal.Y - ny) < 1e-4 &&
                    Math.Abs(p.Normal.Z - nz) < 1e-4 &&
                    Math.Abs(p.Distance - distance) < 1e-4);
                if (!duplicate)
                    result.Add(new HkxJsonPlane { Normal = new HkxJsonVector3(nx, ny, nz), Distance = distance });
            }
            ValidateConvexPlanes(vertices, result, bodyName);
            return result;
        }

        private static void PatchPlaneArray(byte[] output, int absoluteOffset, List<HkxJsonPlane> planes)
        {
            if (absoluteOffset < 0 || (long)absoluteOffset + planes.Count * 16L > output.Length)
                throw new InvalidDataException("Convex plane array is outside the output HKX.");
            for (int i = 0; i < planes.Count; i++)
            {
                var p = planes[i];
                WriteF32BE(output, absoluteOffset + i * 16, p.Normal.X);
                WriteF32BE(output, absoluteOffset + i * 16 + 4, p.Normal.Y);
                WriteF32BE(output, absoluteOffset + i * 16 + 8, p.Normal.Z);
                WriteF32BE(output, absoluteOffset + i * 16 + 12, p.Distance);
            }
        }

        private static void PatchConvexShapeMetadata(byte[] output, int dataStart, HkxJsonBody body,
            HkxJsonBody original, bool verticesChanged)
        {
            int shape = dataStart + body.HavokShapeOffset;
            if (body.Shape == null || original.Shape == null) return;

            if (verticesChanged)
            {
                var min = new[] { body.LocalVertices.Min(v => v.X), body.LocalVertices.Min(v => v.Y), body.LocalVertices.Min(v => v.Z) };
                var max = new[] { body.LocalVertices.Max(v => v.X), body.LocalVertices.Max(v => v.Y), body.LocalVertices.Max(v => v.Z) };
                for (int i = 0; i < 3; i++)
                {
                    WriteF32BE(output, shape + 0x20 + i * 4, (max[i] - min[i]) * 0.5);
                    WriteF32BE(output, shape + 0x30 + i * 4, (max[i] + min[i]) * 0.5);
                }
                body.Shape.LocalAabbHalfExtents = new HkxJsonVector3((max[0] - min[0]) * .5, (max[1] - min[1]) * .5, (max[2] - min[2]) * .5);
                body.Shape.LocalAabbCenter = new HkxJsonVector3((max[0] + min[0]) * .5, (max[1] + min[1]) * .5, (max[2] + min[2]) * .5);
            }
            else
            {
                if (!VectorEqual(body.Shape.LocalAabbHalfExtents, original.Shape.LocalAabbHalfExtents))
                    WriteVector3BE(output, shape + 0x20, body.Shape.LocalAabbHalfExtents);
                if (!VectorEqual(body.Shape.LocalAabbCenter, original.Shape.LocalAabbCenter))
                    WriteVector3BE(output, shape + 0x30, body.Shape.LocalAabbCenter);
            }
            if (!NullableDoubleEqual(body.Shape.ConvexRadius, original.Shape.ConvexRadius))
                WriteF32BE(output, shape + 0x2C, body.Shape.ConvexRadius ?? 0);
        }

        private static void PatchSimpleMeshGeometry(byte[] output, int dataStart, HkxJsonBody body,
            HkxJsonBody original, List<HkxDataAllocation> allocations, bool allowMopp = false)
        {
            if (body.Kind != "mesh" || original.Kind != "mesh" ||
                (body.HavokMoppCodeOffset > 0) != allowMopp ||
                (original.HavokMoppCodeOffset > 0) != allowMopp)
                throw new InvalidDataException($"Mesh body '{body.Name}' does not match the requested simple-mesh write-back mode.");
            if (body.LocalVertices == null || original.LocalVertices == null || body.LocalVertices.Count < 3 ||
                body.LocalVertices.Count > 1000000)
                throw new InvalidDataException($"Mesh body '{body.Name}' must contain between 3 and 1,000,000 vertices.");
            if (body.LocalVertices.Any(v => v == null || !IsFiniteFloat32(v.X) ||
                !IsFiniteFloat32(v.Y) || !IsFiniteFloat32(v.Z)))
                throw new InvalidDataException($"Mesh body '{body.Name}' contains vertex coordinates that cannot be serialized as finite float32 values.");
            if (body.Triangles == null || body.Triangles.Count > 2000000)
                throw new InvalidDataException($"Mesh body '{body.Name}' has an invalid triangle array.");
            if (body.Triangles.Count > 0 && body.LocalVertices.Count < 3)
                throw new InvalidDataException($"Mesh body '{body.Name}' has triangles but fewer than three vertices.");
            if (body.MeshVertexW == null || body.MeshVertexW.Count != body.LocalVertices.Count)
                throw new InvalidDataException($"Mesh body '{body.Name}' must provide one meshVertexW value per vertex (use 1.0 when the fourth component is unchanged).");
            if (body.MeshVertexW.Any(value => !IsFiniteFloat32(value)))
                throw new InvalidDataException($"Mesh body '{body.Name}' contains meshVertexW values that cannot be serialized as finite float32 values.");
            if (body.MeshTriangleTrailingData == null || body.MeshTriangleTrailingData.Count != body.Triangles.Count)
                throw new InvalidDataException($"Mesh body '{body.Name}' must provide one meshTriangleTrailingData value per triangle to preserve welding metadata.");
            if (body.MeshMaterialIndices == null)
                throw new InvalidDataException($"Mesh body '{body.Name}' has a null material-index array.");

            if (body.Shape == null || original.Shape == null)
                throw new InvalidDataException($"Mesh body '{body.Name}' is missing simple-mesh shape metadata.");
            int meshOffset = body.HavokChildShapeOffset;
            if (meshOffset <= 0 || meshOffset != original.HavokChildShapeOffset ||
                body.HavokMeshVerticesDataOffset != original.HavokMeshVerticesDataOffset ||
                body.HavokMeshTrianglesDataOffset != original.HavokMeshTrianglesDataOffset ||
                body.HavokMeshMaterialIndicesDataOffset != original.HavokMeshMaterialIndicesDataOffset ||
                original.HavokMeshVerticesDataOffset < 0 || original.HavokMeshTrianglesDataOffset < 0 ||
                original.HavokMeshMaterialIndicesDataOffset < 0)
                throw new InvalidDataException($"Mesh body '{body.Name}' is missing stable simple-mesh array offsets.");

            int oldVertexCount = original.LocalVertices.Count;
            int oldTriangleCount = original.Triangles.Count;
            int oldMaterialCount = original.MeshMaterialIndices?.Count ?? 0;
            // A null pointer is only treated as an empty source array when the decoded descriptor
            // also reports count zero and every parallel semantic array agrees. This prevents a
            // failed/truncated decode from being mistaken for a deliberately empty mesh.
            if (original.Shape.MeshVertexCount != (uint)oldVertexCount ||
                original.Shape.MeshTriangleCount != (uint)oldTriangleCount ||
                (original.MeshVertexW?.Count ?? -1) != oldVertexCount ||
                (original.MeshTriangleTrailingData?.Count ?? -1) != oldTriangleCount ||
                (original.HavokMeshVerticesDataOffset == 0 && oldVertexCount != 0) ||
                (original.HavokMeshTrianglesDataOffset == 0 && oldTriangleCount != 0))
                throw new InvalidDataException($"Mesh body '{body.Name}' has inconsistent source array counts, offsets or parallel metadata; refusing to allocate into an ambiguously decoded mesh.");
            bool createVertexFixup = original.HavokMeshVerticesDataOffset == 0 && oldVertexCount == 0;
            bool createTriangleFixup = original.HavokMeshTrianglesDataOffset == 0 && oldTriangleCount == 0;
            int newVertexCount = body.LocalVertices.Count;
            int newTriangleCount = body.Triangles.Count;
            int newMaterialCount = body.MeshMaterialIndices.Count;

            if (oldMaterialCount > 0 && newMaterialCount != newTriangleCount)
                throw new InvalidDataException($"Mesh body '{body.Name}' has per-triangle material indices; the material-index array must have exactly the edited triangle count.");

            byte[] vertexBytes = BuildSimpleMeshVertexBytes(body);
            byte[] triangleBytes = BuildSimpleMeshTriangleBytes(body);
            byte[] materialBytes = body.MeshMaterialIndices.Select(value =>
            {
                if (value < 0 || value > 255) throw new InvalidDataException($"Mesh body '{body.Name}' material index {value} is outside UINT8 range.");
                return (byte)value;
            }).ToArray();

            PatchSimpleMeshArray(output, dataStart, meshOffset, meshOffset + 0x18,
                original.HavokMeshVerticesDataOffset, oldVertexCount, newVertexCount, vertexBytes,
                0x1C, 0x20, "vertices", body.Name, allocations,
                allowCreateFixup: createVertexFixup);
            PatchSimpleMeshArray(output, dataStart, meshOffset, meshOffset + 0x24,
                original.HavokMeshTrianglesDataOffset, oldTriangleCount, newTriangleCount, triangleBytes,
                0x28, 0x2C, "triangles", body.Name, allocations,
                allowCreateFixup: createTriangleFixup);
            if (oldMaterialCount > 0 || newMaterialCount > 0)
                PatchSimpleMeshArray(output, dataStart, meshOffset, meshOffset + 0x30,
                    original.HavokMeshMaterialIndicesDataOffset, oldMaterialCount, newMaterialCount, materialBytes,
                    0x34, 0x38, "materialIndices", body.Name, allocations,
                    allowCreateFixup: oldMaterialCount == 0 && original.HavokMeshMaterialIndicesDataOffset <= 0);

            body.Shape.MeshVertexCount = (uint)newVertexCount;
            body.Shape.MeshTriangleCount = (uint)newTriangleCount;
            body.Shape.MeshMaterialIndexCount = (uint)newMaterialCount;
        }

        private static void PatchMoppCode(byte[] output, int dataStart, HkxJsonBody body,
            HkxJsonBody original, HkxMoppCompiler.Result compiled, List<HkxDataAllocation> allocations)
        {
            if (compiled?.Code == null || compiled.Code.Length == 0 || compiled.HeaderValues == null ||
                compiled.HeaderValues.Length != 4)
                throw new InvalidDataException($"MOPP compiler returned an incomplete result for '{body.Name}'.");
            if (body.HavokMoppCodeOffset <= 0 || body.HavokMoppCodeOffset != original.HavokMoppCodeOffset ||
                body.HavokMoppCodeDataOffset <= 0 || body.HavokMoppCodeDataOffset != original.HavokMoppCodeDataOffset)
                throw new InvalidDataException($"MOPP code object/pointer identity changed for '{body.Name}'.");
            if (compiled.Code.Length > 0x3FFFFFFF)
                throw new NotSupportedException($"Generated MOPP code is too large for hkArray capacity flags in '{body.Name}'.");

            int codeObject = checked(dataStart + body.HavokMoppCodeOffset);
            int pointerSource = checked(body.HavokMoppCodeOffset + 0x20);
            uint originalLength = ReadU32BE(output, codeObject + 0x24);
            uint originalCapacity = ReadU32BE(output, codeObject + 0x28);
            if (originalLength != (uint)original.HavokMoppCodeByteLength ||
                originalCapacity != original.HavokMoppCodeCapacityFlags)
                throw new InvalidDataException($"MOPP hkArray header no longer matches the original JSON for '{body.Name}'.");

            allocations.Add(new HkxDataAllocation
            {
                PointerSourceOffset = pointerSource,
                ExpectedTargetOffset = original.HavokMoppCodeDataOffset,
                Bytes = compiled.Code,
                Description = $"MOPP bytecode for {body.Name}"
            });

            // hkpMoppCode::CodeInfo is a float4 (origin.xyz, quantisation scale).
            WriteF32BE(output, codeObject + 0x10, compiled.HeaderValues[0]);
            WriteF32BE(output, codeObject + 0x14, compiled.HeaderValues[1]);
            WriteF32BE(output, codeObject + 0x18, compiled.HeaderValues[2]);
            WriteF32BE(output, codeObject + 0x1C, compiled.HeaderValues[3]);
            WriteU32BE(output, codeObject + 0x24, (uint)compiled.Code.Length);
            uint capacityFlags = (original.HavokMoppCodeCapacityFlags & 0xC0000000u) | (uint)compiled.Code.Length;
            WriteU32BE(output, codeObject + 0x28, capacityFlags);

            body.MoppCodeHeaderValues = compiled.HeaderValues.ToList();
            body.MoppCodeBytesHex = Convert.ToHexString(compiled.Code);
            body.HavokMoppCodeByteLength = compiled.Code.Length;
            body.HavokMoppCodeCapacityFlags = capacityFlags;
        }

        private static void PatchSimpleMeshArray(byte[] output, int dataStart, int meshObjectOffset,
            int pointerSourceOffset, int originalTargetOffset, int oldCount, int newCount, byte[] bytes,
            int countFieldOffset, int capacityFieldOffset, string arrayName, string bodyName,
            List<HkxDataAllocation> allocations, bool allowCreateFixup = false)
        {
            if (newCount < 0 || newCount > 2000000)
                throw new InvalidDataException($"Mesh body '{bodyName}' {arrayName} count is outside the supported range.");
            int mesh = checked(dataStart + meshObjectOffset);
            uint originalCapacityFlags = ReadU32BE(output, mesh + capacityFieldOffset);
            if (newCount != oldCount)
            {
                if (newCount > 0)
                {
                    if (originalTargetOffset <= 0 && !allowCreateFixup)
                        throw new NotSupportedException($"Mesh body '{bodyName}' cannot grow {arrayName} from a null Havok array because creating a local fixup is not enabled for this field.");
                    if (bytes == null || bytes.Length == 0)
                        throw new InvalidDataException($"Mesh body '{bodyName}' {arrayName} allocation is empty.");
                    allocations.Add(new HkxDataAllocation
                    {
                        PointerSourceOffset = pointerSourceOffset,
                        ExpectedTargetOffset = originalTargetOffset > 0 ? (int?)originalTargetOffset : null,
                        AllowCreateLocalFixup = allowCreateFixup && originalTargetOffset <= 0,
                        Bytes = bytes,
                        Description = $"simple-mesh {arrayName} for {bodyName}"
                    });
                    uint capacityFlags = (originalCapacityFlags & 0xC0000000u) | (uint)newCount;
                    WriteU32BE(output, mesh + countFieldOffset, (uint)newCount);
                    WriteU32BE(output, mesh + capacityFieldOffset, capacityFlags);
                }
                else
                {
                    // Retain the old pointer and capacity with count zero. This avoids inventing a
                    // null/allocated pointer transition and keeps the original local fixup intact.
                    WriteU32BE(output, mesh + countFieldOffset, 0);
                }
            }
            else if (newCount > 0)
            {
                if (originalTargetOffset <= 0 || bytes == null || bytes.Length == 0)
                    throw new InvalidDataException($"Mesh body '{bodyName}' has no valid original {arrayName} storage.");
                PatchBytes(output, checked(dataStart + originalTargetOffset), bytes,
                    $"simple-mesh {arrayName} for {bodyName}");
            }
        }

        private static bool IsFiniteFloat32(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value)) return false;
            float serialized = (float)value;
            return !float.IsNaN(serialized) && !float.IsInfinity(serialized);
        }

        private static byte[] BuildSimpleMeshVertexBytes(HkxJsonBody body)
        {
            byte[] bytes = new byte[checked(body.LocalVertices.Count * 16)];
            for (int i = 0; i < body.LocalVertices.Count; i++)
            {
                var v = body.LocalVertices[i];
                WriteF32BE(bytes, i * 16, v.X);
                WriteF32BE(bytes, i * 16 + 4, v.Y);
                WriteF32BE(bytes, i * 16 + 8, v.Z);
                WriteF32BE(bytes, i * 16 + 12, body.MeshVertexW[i]);
            }
            return bytes;
        }

        private static byte[] BuildSimpleMeshTriangleBytes(HkxJsonBody body)
        {
            byte[] bytes = new byte[checked(body.Triangles.Count * 16)];
            for (int i = 0; i < body.Triangles.Count; i++)
            {
                var tri = body.Triangles[i];
                if (tri == null || tri.Length < 3 || tri.Take(3).Any(index => index < 0 || index >= body.LocalVertices.Count))
                    throw new InvalidDataException($"Mesh body '{body.Name}' triangle {i} has an invalid vertex index.");
                WriteI32BE(bytes, i * 16, tri[0]);
                WriteI32BE(bytes, i * 16 + 4, tri[1]);
                WriteI32BE(bytes, i * 16 + 8, tri[2]);
                WriteI32BE(bytes, i * 16 + 12, body.MeshTriangleTrailingData[i]);
            }
            return bytes;
        }

        private static void PatchRigidBody(byte[] output, int dataStart, HkxJsonBody body, HkxJsonBody original)
        {
            int at = dataStart + body.HavokBodyOffset;
            var now = body.RigidBody; var old = original.RigidBody;
            if (now == null || old == null) throw new InvalidDataException($"Body '{body.Name}' is missing rigid-body properties.");

            PatchFloatIfChanged(output, at + 0x58, now.AllowedPenetrationDepth, old.AllowedPenetrationDepth);
            if (now.MaterialResponseType != old.MaterialResponseType) output[at + 0x80] = now.MaterialResponseType;
            PatchFloatIfChanged(output, at + 0x84, now.Friction, old.Friction);
            PatchFloatIfChanged(output, at + 0x88, now.Restitution, old.Restitution);
            if (now.CollidableFlags0x28 != old.CollidableFlags0x28) WriteU32BE(output, at + 0x28, now.CollidableFlags0x28);
            if (now.CollidableFlags0x30 != old.CollidableFlags0x30) WriteU32BE(output, at + 0x30, now.CollidableFlags0x30);
            if (now.BroadPhaseHandle != old.BroadPhaseHandle) WriteU32BE(output, at + 0x44, now.BroadPhaseHandle);
            PatchFloatIfChanged(output, at + 0x180, now.ObjectRadius, old.ObjectRadius);
            PatchFloatIfChanged(output, at + 0x188, now.MotionProperty, old.MotionProperty);
            if (now.MotionTypeQualityFlags != old.MotionTypeQualityFlags) WriteU32BE(output, at + 0x18C, now.MotionTypeQualityFlags);

            if (body.Transform != null && original.Transform != null)
            {
                if (!TransformEqual(body.Transform, original.Transform))
                {
                    if (body.Transform.RotationMatrixRowMajor == null || body.Transform.RotationMatrixRowMajor.Count != 9)
                        throw new InvalidDataException($"Body '{body.Name}' rotation must contain exactly nine row-major values.");
                    for (int col = 0; col < 3; col++)
                        for (int row = 0; row < 3; row++)
                            WriteF32BE(output, at + 0xE0 + col * 0x10 + row * 4, body.Transform.RotationMatrixRowMajor[row * 3 + col]);
                    var translation = body.Transform.Translation;
                    if (translation == null) throw new InvalidDataException($"Body '{body.Name}' has no translation vector.");
                    WriteVector3BE(output, at + 0x110, translation);

                    bool rotationChanged = !DoublesEqual(body.Transform.RotationMatrixRowMajor, original.Transform.RotationMatrixRowMajor);
                    bool translationChanged = !VectorEqual(body.Transform.Translation, original.Transform.Translation);
                    if (translationChanged)
                        UpdateSweptCentersWhenStatic(body, original);
                    if (rotationChanged)
                        UpdateSweptRotationsWhenStatic(body, original);
                }
            }
            PatchFloatIfChanged(output, at + 0x11C, now.TranslationW, old.TranslationW);
            PatchFloatArrayIfChanged(output, at + 0xE0, now.RotationColumn0, old.RotationColumn0);
            PatchFloatArrayIfChanged(output, at + 0xF0, now.RotationColumn1, old.RotationColumn1);
            PatchFloatArrayIfChanged(output, at + 0x100, now.RotationColumn2, old.RotationColumn2);
            PatchFloatArrayIfChanged(output, at + 0x120, now.SweptTransformCenter0, old.SweptTransformCenter0);
            PatchFloatArrayIfChanged(output, at + 0x130, now.SweptTransformCenter1, old.SweptTransformCenter1);
            PatchFloatArrayIfChanged(output, at + 0x140, now.SweptTransformRotation0, old.SweptTransformRotation0);
            PatchFloatArrayIfChanged(output, at + 0x150, now.SweptTransformRotation1, old.SweptTransformRotation1);
        }

        private static void UpdateSweptCentersWhenStatic(HkxJsonBody body, HkxJsonBody original)
        {
            if (body.RigidBody?.SweptTransformCenter0?.Count != 4 ||
                body.RigidBody?.SweptTransformCenter1?.Count != 4 ||
                original.RigidBody?.SweptTransformCenter0?.Count != 4 ||
                original.RigidBody?.SweptTransformCenter1?.Count != 4 ||
                original.Transform?.Translation == null || body.Transform?.Translation == null) return;

            var old0 = original.RigidBody.SweptTransformCenter0;
            var old1 = original.RigidBody.SweptTransformCenter1;
            var oldT = original.Transform.Translation;
            bool followsTransform =
                DoubleEqual(old0[0], oldT.X) && DoubleEqual(old0[1], oldT.Y) && DoubleEqual(old0[2], oldT.Z) &&
                DoubleEqual(old1[0], oldT.X) && DoubleEqual(old1[1], oldT.Y) && DoubleEqual(old1[2], oldT.Z) &&
                DoublesEqual(body.RigidBody.SweptTransformCenter0, old0) &&
                DoublesEqual(body.RigidBody.SweptTransformCenter1, old1);
            if (!followsTransform) return;

            body.RigidBody.SweptTransformCenter0[0] = body.Transform.Translation.X;
            body.RigidBody.SweptTransformCenter0[1] = body.Transform.Translation.Y;
            body.RigidBody.SweptTransformCenter0[2] = body.Transform.Translation.Z;
            body.RigidBody.SweptTransformCenter1[0] = body.Transform.Translation.X;
            body.RigidBody.SweptTransformCenter1[1] = body.Transform.Translation.Y;
            body.RigidBody.SweptTransformCenter1[2] = body.Transform.Translation.Z;
        }

        private static void UpdateSweptRotationsWhenStatic(HkxJsonBody body, HkxJsonBody original)
        {
            if (body.RigidBody?.SweptTransformRotation0?.Count != 4 ||
                body.RigidBody?.SweptTransformRotation1?.Count != 4 ||
                original.RigidBody?.SweptTransformRotation0?.Count != 4 ||
                original.RigidBody?.SweptTransformRotation1?.Count != 4 ||
                original.Transform?.RotationMatrixRowMajor?.Count != 9 ||
                body.Transform?.RotationMatrixRowMajor?.Count != 9) return;

            var old0 = original.RigidBody.SweptTransformRotation0;
            var old1 = original.RigidBody.SweptTransformRotation1;
            if (!DoublesEqual(old0, old1) ||
                !DoublesEqual(body.RigidBody.SweptTransformRotation0, old0) ||
                !DoublesEqual(body.RigidBody.SweptTransformRotation1, old1))
                return; // A genuinely swept/dynamic body must supply its own start/end quaternions.

            var originalQuaternion = RotationMatrixToQuaternion(original.Transform.RotationMatrixRowMajor);
            if (!QuaternionEquivalent(old0, originalQuaternion))
                throw new InvalidDataException($"Body '{body.Name}' has a non-static swept rotation. Edit sweptTransformRotation0/1 explicitly when changing its rigid-body rotation.");

            var next = RotationMatrixToQuaternion(body.Transform.RotationMatrixRowMajor);
            double dot = 0;
            for (int i = 0; i < 4; i++) dot += old0[i] * originalQuaternion[i];
            if (dot < 0) for (int i = 0; i < 4; i++) next[i] = -next[i];
            body.RigidBody.SweptTransformRotation0 = next.ToList();
            body.RigidBody.SweptTransformRotation1 = next.ToList();
        }

        private static bool QuaternionEquivalent(IList<double> a, IList<double> b)
        {
            if (a == null || b == null || a.Count != 4 || b.Count != 4) return false;
            double dot = 0;
            for (int i = 0; i < 4; i++) dot += a[i] * b[i];
            return Math.Abs(Math.Abs(dot) - 1.0) < 1e-4;
        }

        private static double[] RotationMatrixToQuaternion(IList<double> m)
        {
            if (m == null || m.Count != 9) throw new InvalidDataException("A rotation matrix must contain nine values.");
            double trace = m[0] + m[4] + m[8];
            double x, y, z, w;
            if (trace > 0)
            {
                double s = Math.Sqrt(trace + 1.0) * 2.0;
                w = 0.25 * s; x = (m[7] - m[5]) / s; y = (m[2] - m[6]) / s; z = (m[3] - m[1]) / s;
            }
            else if (m[0] > m[4] && m[0] > m[8])
            {
                double s = Math.Sqrt(1.0 + m[0] - m[4] - m[8]) * 2.0;
                w = (m[7] - m[5]) / s; x = 0.25 * s; y = (m[1] + m[3]) / s; z = (m[2] + m[6]) / s;
            }
            else if (m[4] > m[8])
            {
                double s = Math.Sqrt(1.0 + m[4] - m[0] - m[8]) * 2.0;
                w = (m[2] - m[6]) / s; x = (m[1] + m[3]) / s; y = 0.25 * s; z = (m[5] + m[7]) / s;
            }
            else
            {
                double s = Math.Sqrt(1.0 + m[8] - m[0] - m[4]) * 2.0;
                w = (m[3] - m[1]) / s; x = (m[2] + m[6]) / s; y = (m[5] + m[7]) / s; z = 0.25 * s;
            }
            double length = Math.Sqrt(x * x + y * y + z * z + w * w);
            if (length < 1e-12) throw new InvalidDataException("Rotation matrix cannot be converted to a quaternion.");
            return new[] { x / length, y / length, z / length, w / length };
        }

        private static void ValidateListShapeBodyBindings(IList<HkxJsonBody> bodies,
            HkxJsonPackfile packfile, byte[] bytes)
        {
            if (bodies == null || packfile?.Sections == null || bytes == null) return;
            // This semantic writer is intentionally scoped to the documented Home Havok 5 ABI.
            if (packfile.FileVersion != 5 || packfile.PointerSize != 4 || packfile.LittleEndian) return;

            int dataSectionIndex = packfile.Sections.FindIndex(s => s.Tag == "__data__");
            if (dataSectionIndex < 0)
                throw new InvalidDataException("A list-shape body path has no __data__ section.");
            var dataSection = packfile.Sections[dataSectionIndex];
            int dataStart = dataSection.AbsoluteDataStart;
            int payloadEnd = dataSection.LocalFixupsOffset > 0
                ? dataSection.LocalFixupsOffset : dataSection.EndOffset;
            if (dataStart < 0 || payloadEnd < 0 || (long)dataStart + payloadEnd > bytes.Length)
                throw new InvalidDataException("The list-shape data payload boundaries are invalid.");

            var listShapeObjects = packfile.VirtualObjects
                .Where(o => o.SectionIndex == dataSectionIndex && o.ClassName == "hkpListShape")
                .GroupBy(o => o.ObjectOffset)
                .ToDictionary(g => g.Key, g => g.Count());
            var globalFixupsBySource = packfile.GlobalFixups
                .Where(f => f.SourceSectionIndex == dataSectionIndex)
                .GroupBy(f => f.SourceOffset)
                .ToDictionary(g => g.Key, g => g.ToList());
            var virtualObjectsByAddress = packfile.VirtualObjects
                .GroupBy(o => (o.SectionIndex, o.ObjectOffset))
                .ToDictionary(g => g.Key, g => g.ToList());
            var validatedChildArrays = new HashSet<uint>();

            foreach (var body in bodies)
            {
                var chain = body?.ShapeChain;
                if (chain == null) continue;
                for (int i = 0; i < chain.Count; i++)
                {
                    var node = chain[i];
                    if (node == null || node.ClassName != "hkpListShape") continue;
                    if (node.ObjectOffset <= 0 || !listShapeObjects.TryGetValue((uint)node.ObjectOffset, out int objectCount) || objectCount != 1)
                        throw new InvalidDataException($"Body '{body.Name}' references a missing or ambiguous hkpListShape object at 0x{node.ObjectOffset:X}.");

                    long objectEnd = (long)node.ObjectOffset + 0x54;
                    if (objectEnd > payloadEnd)
                        throw new InvalidDataException($"List shape at 0x{node.ObjectOffset:X} extends outside the __data__ payload.");
                    uint childCount = ReadU32BE(bytes, dataStart + node.ObjectOffset + 0x1C);
                    if (childCount == 0 || childCount > 10000)
                        throw new InvalidDataException($"List shape at 0x{node.ObjectOffset:X} has an invalid child count {childCount}.");

                    // Check the child index before multiplying it into an address.
                    if (node.ChildIndex < 0 || (uint)node.ChildIndex >= childCount)
                        throw new InvalidDataException($"List-shape child index {node.ChildIndex} is outside the declared child count {childCount} at 0x{node.ObjectOffset:X}.");

                    int pointerSource = checked(node.ObjectOffset + 0x18);
                    var ownerFixups = packfile.LocalFixups.Where(f =>
                        f.SourceSectionIndex == dataSectionIndex && f.SourceOffset == (uint)pointerSource).ToList();
                    if (ownerFixups.Count != 1 || ownerFixups[0].TargetSectionIndex != dataSectionIndex ||
                        ownerFixups[0].TargetOffset > int.MaxValue)
                        throw new InvalidDataException($"List shape at 0x{node.ObjectOffset:X} does not have exactly one same-section childInfo local fixup.");
                    int arrayOffset = (int)ownerFixups[0].TargetOffset;
                    long arrayEnd = (long)arrayOffset + childCount * 16L;
                    if (arrayOffset < 0 || arrayEnd > payloadEnd)
                        throw new InvalidDataException($"List shape at 0x{node.ObjectOffset:X} has a childInfo array outside the __data__ payload.");

                    // Validate every pointer slot in a touched childInfo array, not only the row
                    // selected by the current semantic body. Missing, duplicate, cross-section,
                    // or non-shape targets make the entire list-shape binding unsafe to write.
                    if (validatedChildArrays.Add((uint)node.ObjectOffset))
                    {
                        for (uint childIndex = 0; childIndex < childCount; childIndex++)
                        {
                            int rowSource = checked(arrayOffset + checked((int)childIndex * 16));
                            if (!globalFixupsBySource.TryGetValue((uint)rowSource, out var rowFixups) || rowFixups.Count != 1 ||
                                rowFixups[0].TargetSectionIndex != dataSectionIndex || rowFixups[0].TargetOffset > int.MaxValue)
                                throw new InvalidDataException($"List shape at 0x{node.ObjectOffset:X} childInfo row {childIndex} does not have exactly one same-section global fixup.");
                            var targetKey = (rowFixups[0].TargetSectionIndex, (uint)rowFixups[0].TargetOffset);
                            if (!virtualObjectsByAddress.TryGetValue(targetKey, out var targetObjects) || targetObjects.Count != 1 ||
                                string.IsNullOrWhiteSpace(targetObjects[0].ClassName) ||
                                !targetObjects[0].ClassName.EndsWith("Shape", StringComparison.Ordinal))
                                throw new InvalidDataException($"List shape at 0x{node.ObjectOffset:X} childInfo row {childIndex} does not target exactly one existing shape virtual object.");
                        }
                    }

                    int entryOffset = checked(arrayOffset + node.ChildIndex * 16);
                    if (!globalFixupsBySource.TryGetValue((uint)entryOffset, out var childFixups) || childFixups.Count != 1 ||
                        childFixups[0].TargetSectionIndex != dataSectionIndex || childFixups[0].TargetOffset > int.MaxValue)
                        throw new InvalidDataException($"List-shape child {node.ChildIndex} at 0x{node.ObjectOffset:X} does not have exactly one same-section shape global fixup.");

                    // The next wrapper in the chain is the direct child. If there is no wrapper,
                    // the terminal body shape is the direct target. This keeps the semantic path
                    // and the low-level childInfo.shape pointer in lockstep.
                    int expectedChildOffset = i + 1 < chain.Count
                        ? chain[i + 1].ObjectOffset : body.HavokShapeOffset;
                    string expectedChildClass = i + 1 < chain.Count
                        ? chain[i + 1].ClassName : body.Shape?.Type;
                    if (expectedChildOffset <= 0 || string.IsNullOrWhiteSpace(expectedChildClass) ||
                        childFixups[0].TargetOffset != (uint)expectedChildOffset ||
                        !packfile.VirtualObjects.Any(o => o.SectionIndex == dataSectionIndex &&
                            o.ObjectOffset == (uint)expectedChildOffset && o.ClassName == expectedChildClass))
                        throw new InvalidDataException($"List-shape child {node.ChildIndex} at 0x{node.ObjectOffset:X} disagrees with the body's direct child-shape path.");
                }
            }
        }

        private static void ValidateConvexListShapeBodyBindings(IList<HkxJsonBody> bodies,
            HkxJsonPackfile packfile, byte[] bytes)
        {
            if (bodies == null || packfile?.Sections == null || bytes == null) return;
            if (packfile.FileVersion != 5 || packfile.PointerSize != 4 || packfile.LittleEndian) return;
            int dataSectionIndex = packfile.Sections.FindIndex(s => s.Tag == "__data__");
            if (dataSectionIndex < 0)
                throw new InvalidDataException("A convex-list body path has no __data__ section.");
            var dataSection = packfile.Sections[dataSectionIndex];
            int dataStart = dataSection.AbsoluteDataStart;
            int payloadEnd = dataSection.LocalFixupsOffset > 0 ? dataSection.LocalFixupsOffset : dataSection.EndOffset;
            if (dataStart < 0 || payloadEnd < 0 || (long)dataStart + payloadEnd > bytes.Length)
                throw new InvalidDataException("The convex-list data payload boundaries are invalid.");

            var convexListObjects = packfile.VirtualObjects
                .Where(o => o.SectionIndex == dataSectionIndex && o.ClassName == "hkpConvexListShape")
                .GroupBy(o => o.ObjectOffset).ToDictionary(g => g.Key, g => g.Count());
            var localFixupsBySource = packfile.LocalFixups
                .Where(f => f.SourceSectionIndex == dataSectionIndex)
                .GroupBy(f => f.SourceOffset).ToDictionary(g => g.Key, g => g.ToList());
            var globalFixupsBySource = packfile.GlobalFixups
                .Where(f => f.SourceSectionIndex == dataSectionIndex)
                .GroupBy(f => f.SourceOffset).ToDictionary(g => g.Key, g => g.ToList());
            var virtualObjectsByAddress = packfile.VirtualObjects
                .GroupBy(o => (o.SectionIndex, o.ObjectOffset)).ToDictionary(g => g.Key, g => g.ToList());
            var validatedArrays = new HashSet<uint>();

            foreach (var body in bodies)
            {
                var chain = body?.ShapeChain;
                if (chain == null) continue;
                for (int i = 0; i < chain.Count; i++)
                {
                    var node = chain[i];
                    if (node == null || node.ClassName != "hkpConvexListShape") continue;
                    if (node.ObjectOffset <= 0 || !convexListObjects.TryGetValue((uint)node.ObjectOffset, out int objectCount) || objectCount != 1)
                        throw new InvalidDataException($"Body '{body.Name}' references a missing or ambiguous hkpConvexListShape object at 0x{node.ObjectOffset:X}.");
                    if ((long)node.ObjectOffset + 0x50 > payloadEnd)
                        throw new InvalidDataException($"Convex list shape at 0x{node.ObjectOffset:X} extends outside the __data__ payload.");

                    uint childCount = ReadU32BE(bytes, dataStart + node.ObjectOffset + 0x48);
                    uint capacityFlags = ReadU32BE(bytes, dataStart + node.ObjectOffset + 0x4C);
                    uint capacity = capacityFlags & 0x3FFFFFFFu;
                    if (childCount == 0 || childCount > 10000 || capacity < childCount)
                        throw new InvalidDataException($"Convex list shape at 0x{node.ObjectOffset:X} has invalid child count/capacity {childCount}/{capacity}.");
                    if (node.ChildIndex < 0 || (uint)node.ChildIndex >= childCount)
                        throw new InvalidDataException($"Convex-list child index {node.ChildIndex} is outside the declared child count {childCount} at 0x{node.ObjectOffset:X}.");

                    int pointerSource = checked(node.ObjectOffset + 0x44);
                    if (!localFixupsBySource.TryGetValue((uint)pointerSource, out var ownerFixups) || ownerFixups.Count != 1 ||
                        ownerFixups[0].TargetSectionIndex != dataSectionIndex || ownerFixups[0].TargetOffset > int.MaxValue)
                        throw new InvalidDataException($"Convex list shape at 0x{node.ObjectOffset:X} does not have exactly one same-section childShapes local fixup.");
                    int arrayOffset = (int)ownerFixups[0].TargetOffset;
                    long arrayEnd = (long)arrayOffset + childCount * 4L;
                    if (arrayOffset < 0 || arrayEnd > payloadEnd)
                        throw new InvalidDataException($"Convex list shape at 0x{node.ObjectOffset:X} has a childShapes array outside the __data__ payload.");

                    if (validatedArrays.Add((uint)node.ObjectOffset))
                    {
                        for (uint childIndex = 0; childIndex < childCount; childIndex++)
                        {
                            int slotSource = checked(arrayOffset + checked((int)childIndex * 4));
                            if (!globalFixupsBySource.TryGetValue((uint)slotSource, out var childFixups) || childFixups.Count != 1 ||
                                childFixups[0].TargetSectionIndex != dataSectionIndex || childFixups[0].TargetOffset > int.MaxValue)
                                throw new InvalidDataException($"Convex list shape at 0x{node.ObjectOffset:X} child pointer {childIndex} does not have exactly one same-section global fixup.");
                            var targetKey = (childFixups[0].TargetSectionIndex, (uint)childFixups[0].TargetOffset);
                            if (!virtualObjectsByAddress.TryGetValue(targetKey, out var targetObjects) || targetObjects.Count != 1 ||
                                string.IsNullOrWhiteSpace(targetObjects[0].ClassName) ||
                                !targetObjects[0].ClassName.EndsWith("Shape", StringComparison.Ordinal))
                                throw new InvalidDataException($"Convex list shape at 0x{node.ObjectOffset:X} child pointer {childIndex} does not target exactly one existing shape virtual object.");
                        }
                    }

                    int selectedSource = checked(arrayOffset + node.ChildIndex * 4);
                    if (!globalFixupsBySource.TryGetValue((uint)selectedSource, out var selectedFixups) || selectedFixups.Count != 1 ||
                        selectedFixups[0].TargetSectionIndex != dataSectionIndex || selectedFixups[0].TargetOffset > int.MaxValue)
                        throw new InvalidDataException($"Convex-list child {node.ChildIndex} at 0x{node.ObjectOffset:X} has no unique same-section global fixup.");
                    int expectedChildOffset = i + 1 < chain.Count ? chain[i + 1].ObjectOffset : body.HavokShapeOffset;
                    string expectedChildClass = i + 1 < chain.Count ? chain[i + 1].ClassName : body.Shape?.Type;
                    if (expectedChildOffset <= 0 || string.IsNullOrWhiteSpace(expectedChildClass) ||
                        selectedFixups[0].TargetOffset != (uint)expectedChildOffset ||
                        !packfile.VirtualObjects.Any(o => o.SectionIndex == dataSectionIndex &&
                            o.ObjectOffset == (uint)expectedChildOffset && o.ClassName == expectedChildClass))
                        throw new InvalidDataException($"Convex-list child {node.ChildIndex} at 0x{node.ObjectOffset:X} disagrees with the body's direct child-shape path.");
                }
            }
        }

        private static void PatchShapeChain(byte[] output, int dataStart, int dataSectionIndex,
            HkxJsonPackfile packfile, HkxJsonBody body, HkxJsonBody original,
            IList<HkxDataAllocation> dataAllocations)
        {
            for (int i = 0; i < body.ShapeChain.Count; i++)
            {
                var node = body.ShapeChain[i]; var old = original.ShapeChain[i];
                int at = dataStart + node.ObjectOffset;
                if (node.ClassName == "hkpConvexTranslateShape" && !VectorEqual(node.Translation, old.Translation))
                    WriteVector3BE(output, at + 0x20, node.Translation);
                else if (node.ClassName == "hkpConvexTransformShape")
                {
                    bool valuesChanged = !DoublesEqual(node.TransformComponents, old.TransformComponents);
                    bool translationChanged = !VectorEqual(node.Translation, old.Translation);
                    if (valuesChanged || translationChanged)
                    {
                        var values = (node.TransformComponents ?? new List<double>()).ToList();
                        if (values.Count != 16)
                            throw new InvalidDataException($"Body '{body.Name}' has an invalid 16-component hkTransform.");
                        if (translationChanged && !valuesChanged)
                        {
                            values[12] = node.Translation.X; values[13] = node.Translation.Y; values[14] = node.Translation.Z;
                        }
                        if (translationChanged && valuesChanged &&
                            (!DoubleEqual(values[12], node.Translation.X) || !DoubleEqual(values[13], node.Translation.Y) || !DoubleEqual(values[14], node.Translation.Z)))
                            throw new InvalidDataException($"Body '{body.Name}' has conflicting transformComponents and translation edits.");
                        for (int k = 0; k < 16; k++) WriteF32BE(output, at + 0x20 + k * 4, values[k]);
                    }
                }
                else if (node.ClassName == "hkpListShape")
                {
                    bool childInfoChanged = node.ChildShapeSize != old.ChildShapeSize ||
                        node.NumChildShapes != old.NumChildShapes ||
                        node.CollisionFilterInfo != old.CollisionFilterInfo;
                    bool childArrayReallocated = dataAllocations.Any(a =>
                        a.ListShapeChildArrayOwnerObjectOffset == node.ObjectOffset);
                    if (childInfoChanged && !childArrayReallocated)
                    {
                        // Validate the index before deriving an array-entry address. Keep this
                        // check local to the patch site as well as in the document-wide preflight.
                        uint childCount = ReadU32BE(output, at + 0x1C);
                        if (node.ChildIndex < 0 || (uint)node.ChildIndex >= childCount)
                            throw new InvalidDataException($"List-shape child index {node.ChildIndex} is outside the declared child count {childCount}.");

                        int arrayOffset = FindLocalTarget(packfile, dataSectionIndex, node.ObjectOffset + 0x18);
                        var dataSection = packfile.Sections[dataSectionIndex];
                        int payloadEnd = dataSection.LocalFixupsOffset > 0
                            ? dataSection.LocalFixupsOffset : dataSection.EndOffset;
                        long arrayEnd = (long)arrayOffset + childCount * 16L;
                        long entryRelative = checked((long)arrayOffset + node.ChildIndex * 16L);
                        if (arrayOffset < 0 || arrayEnd > payloadEnd || entryRelative + 16L > arrayEnd)
                            throw new InvalidDataException($"List-shape childInfo entry {node.ChildIndex} lies outside the __data__ payload.");

                        int entry = checked(dataStart + (int)entryRelative);
                        if (node.ChildShapeSize != old.ChildShapeSize)
                            WriteI32BE(output, entry + 8, node.ChildShapeSize);
                        if (node.NumChildShapes != old.NumChildShapes)
                            WriteI32BE(output, entry + 12, node.NumChildShapes);
                        if (node.CollisionFilterInfo != old.CollisionFilterInfo)
                            WriteU32BE(output, entry + 4, node.CollisionFilterInfo);
                    }
                }
            }
        }

        private static int FindLocalTarget(HkxJsonPackfile packfile, int sectionIndex, int sourceOffset)
        {
            var match = packfile.LocalFixups.FirstOrDefault(f =>
                f.SourceSectionIndex == sectionIndex && f.SourceOffset == (uint)sourceOffset);
            if (match == null || match.TargetOffset > int.MaxValue)
                throw new InvalidDataException($"No local fixup found for section {sectionIndex} offset 0x{sourceOffset:X}.");
            return (int)match.TargetOffset;
        }


        private static HkxJsonDecodedField GetChildInfoField(HkxJsonObjectRecord obj) =>
            obj?.DecodedFields?.SingleOrDefault(f => f.Name == "childInfo" && f.TypeCode == 22 && f.SubTypeCode == 25);

        private static HkxJsonDecodedField GetChildShapePointerField(HkxJsonArrayElement element) =>
            element?.Fields?.SingleOrDefault(f => f.Name == "shape" && f.TypeCode == 20 && f.SubTypeCode == 25);

        private static string ListShapeChildKey(HkxJsonDecodedField pointer)
        {
            if (pointer == null || !pointer.TargetSectionIndex.HasValue || !pointer.TargetOffset.HasValue ||
                string.IsNullOrWhiteSpace(pointer.TargetClassName))
                throw new InvalidDataException("A list-shape child row has an unresolved shape pointer.");
            return $"{pointer.TargetSectionIndex.Value}:{pointer.TargetOffset.Value}:{pointer.TargetClassName}";
        }

        private static bool ListShapeChildRowOrderChanged(HkxJsonDecodedField current, HkxJsonDecodedField original)
        {
            if (current?.Elements == null || original?.Elements == null ||
                current.Elements.Count != original.Elements.Count) return false;
            for (int i = 0; i < current.Elements.Count; i++)
            {
                var a = GetChildShapePointerField(current.Elements[i]);
                var b = GetChildShapePointerField(original.Elements[i]);
                if (!string.Equals(ListShapeChildKey(a), ListShapeChildKey(b), StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        private static uint ParseListShapeUInt(HkxJsonDecodedField field, string description)
        {
            if (field == null || !uint.TryParse(field.ValueText, NumberStyles.Integer, CultureInfo.InvariantCulture, out uint value))
                throw new InvalidDataException($"List-shape {description} is not a valid unsigned 32-bit integer.");
            return value;
        }

        private static int ParseListShapeInt(HkxJsonDecodedField field, string description)
        {
            if (field == null || !int.TryParse(field.ValueText, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value))
                throw new InvalidDataException($"List-shape {description} is not a valid signed 32-bit integer.");
            return value;
        }

        private static bool ValidateListShapePermutationFields(HkxJsonDecodedField current,
            HkxJsonDecodedField original, int dataSectionIndex, HkxJsonPackfile packfile,
            out Dictionary<string, int> originalIndexByChild, out uint remappedEnabledChildren)
        {
            originalIndexByChild = new Dictionary<string, int>(StringComparer.Ordinal);
            remappedEnabledChildren = 0;
            if (current == null || original == null ||
                !DecodedFieldStorageIdentityEqual(current, original, compareValueText: true) ||
                current.Elements == null || original.Elements == null ||
                current.ElementsTruncated || original.ElementsTruncated ||
                current.Elements.Count == 0 || current.Elements.Count > 32 ||
                current.Elements.Count != original.Elements.Count ||
                current.ElementCount.GetValueOrDefault() != (uint)current.Elements.Count ||
                original.ElementCount.GetValueOrDefault() != (uint)original.Elements.Count ||
                current.Offset != 0x18 || current.TypeCode != 22 || current.SubTypeCode != 25 ||
                current.DeclaringClass != "hkpListShape")
                return false;

            int count = current.Elements.Count;
            var targetObjects = packfile.VirtualObjects
                .Where(o => o.SectionIndex == dataSectionIndex)
                .GroupBy(o => $"{o.SectionIndex}:{o.ObjectOffset}:{o.ClassName}", StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);

            for (int i = 0; i < original.Elements.Count; i++)
            {
                var oldRow = original.Elements[i];
                var oldPointer = GetChildShapePointerField(oldRow);
                string key;
                try { key = ListShapeChildKey(oldPointer); }
                catch { return false; }
                if (!originalIndexByChild.TryAdd(key, i)) return false;
                if (oldPointer.TargetSectionIndex.Value != dataSectionIndex ||
                    !oldPointer.TargetClassName.EndsWith("Shape", StringComparison.Ordinal) ||
                    !targetObjects.TryGetValue(key, out int objectCount) || objectCount != 1)
                    return false;

                if (oldRow.ClassName != "hkpListShape_ChildInfo" || oldRow.Fields == null ||
                    oldRow.Fields.Count != 4) return false;
                var oldFields = oldRow.Fields.ToDictionary(f => f.Name, StringComparer.Ordinal);
                if (!oldFields.ContainsKey("shape") || !oldFields.ContainsKey("collisionFilterInfo") ||
                    !oldFields.ContainsKey("shapeSize") || !oldFields.ContainsKey("numChildShapes") ||
                    oldFields["shape"].Offset != 0 || oldFields["collisionFilterInfo"].Offset != 4 ||
                    oldFields["shapeSize"].Offset != 8 || oldFields["numChildShapes"].Offset != 12 ||
                    oldFields["shape"].TypeCode != 20 || oldFields["shape"].SubTypeCode != 25 ||
                    oldFields["collisionFilterInfo"].TypeCode != 8 ||
                    oldFields["shapeSize"].TypeCode != 7 || oldFields["numChildShapes"].TypeCode != 7)
                    return false;
            }

            var currentKeys = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < current.Elements.Count; i++)
            {
                var row = current.Elements[i];
                var pointer = GetChildShapePointerField(row);
                string key;
                try { key = ListShapeChildKey(pointer); }
                catch { return false; }
                if (!currentKeys.Add(key) || !originalIndexByChild.ContainsKey(key) ||
                    pointer.TargetSectionIndex.Value != dataSectionIndex ||
                    !pointer.TargetClassName.EndsWith("Shape", StringComparison.Ordinal) ||
                    row.ClassName != "hkpListShape_ChildInfo" || row.Fields == null || row.Fields.Count != 4)
                    return false;

                var currentFields = row.Fields.ToDictionary(f => f.Name, StringComparer.Ordinal);
                var oldRow = original.Elements[originalIndexByChild[key]];
                var oldFields = oldRow.Fields.ToDictionary(f => f.Name, StringComparer.Ordinal);
                foreach (string name in new[] { "shape", "collisionFilterInfo", "shapeSize", "numChildShapes" })
                {
                    if (!currentFields.TryGetValue(name, out var a) || !oldFields.TryGetValue(name, out var b) ||
                        !DecodedFieldStorageIdentityEqual(a, b, compareValueText: name == "shape") ||
                        a.Children.Count != 0 || a.Elements.Count != 0 ||
                        !DoublesEqual(a.NumericValues, b.NumericValues))
                        return false;
                }
                if (currentFields["shape"].TargetSectionIndex != oldFields["shape"].TargetSectionIndex ||
                    currentFields["shape"].TargetOffset != oldFields["shape"].TargetOffset ||
                    currentFields["shape"].TargetClassName != oldFields["shape"].TargetClassName)
                    return false;
            }
            if (currentKeys.Count != originalIndexByChild.Count) return false;

            return true;
        }


        private static bool IsOnlyListShapeChildPermutationEdit(IList<HkxJsonDecodedField> current,
            IList<HkxJsonDecodedField> original, int dataSectionIndex, HkxJsonPackfile packfile)
        {
            if (current == null || original == null || current.Count != original.Count) return false;
            HkxJsonDecodedField currentArray = null;
            HkxJsonDecodedField originalArray = null;
            HkxJsonDecodedField currentEnabled = null;
            HkxJsonDecodedField originalEnabled = null;
            for (int i = 0; i < current.Count; i++)
            {
                var a = current[i];
                var b = original[i];
                if (a.Name != b.Name || a.DeclaringClass != b.DeclaringClass || a.Offset != b.Offset ||
                    a.TypeCode != b.TypeCode || a.SubTypeCode != b.SubTypeCode) return false;
                if (a.Name == "childInfo")
                {
                    currentArray = a;
                    originalArray = b;
                }
                else if (a.Name == "enabledChildren")
                {
                    currentEnabled = a;
                    originalEnabled = b;
                }
                else if (!DecodedFieldValuesEqual(new[] { a }, new[] { b })) return false;
            }
            if (currentArray == null || originalArray == null || currentEnabled == null || originalEnabled == null ||
                !ListShapeChildRowOrderChanged(currentArray, originalArray) ||
                !ValidateListShapePermutationFields(currentArray, originalArray, dataSectionIndex, packfile,
                    out var oldIndexes, out _))
                return false;

            if (!DecodedFieldStorageIdentityEqual(currentEnabled, originalEnabled, compareValueText: false) ||
                currentEnabled.TypeCode != 8 || currentEnabled.Offset != 0x50 ||
                currentEnabled.DeclaringClass != "hkpListShape" || currentEnabled.Children.Count != 0 ||
                currentEnabled.Elements.Count != 0 || !DoublesEqual(currentEnabled.NumericValues, originalEnabled.NumericValues))
                return false;
            uint oldMask;
            uint currentMask;
            try
            {
                oldMask = ParseListShapeUInt(originalEnabled, "enabledChildren");
                currentMask = ParseListShapeUInt(currentEnabled, "enabledChildren");
            }
            catch { return false; }
            int childCount = currentArray.Elements.Count;
            uint activeMask = childCount == 32 ? uint.MaxValue : ((1u << childCount) - 1u);
            uint expectedMask = oldMask & ~activeMask; // preserve reserved/unused high bits verbatim
            for (int newIndex = 0; newIndex < childCount; newIndex++)
            {
                string key;
                try { key = ListShapeChildKey(GetChildShapePointerField(currentArray.Elements[newIndex])); }
                catch { return false; }
                int oldIndex = oldIndexes[key];
                if ((oldMask & (1u << oldIndex)) != 0)
                    expectedMask |= 1u << newIndex;
            }
            return currentMask == expectedMask;
        }

        private static void PrepareListShapeChildArrayPermutations(HkxCollisionDocument edited,
            HkxCollisionDocument baseline, IList<HkxDataAllocation> allocations)
        {
            if (edited.SchemaVersion < 11) return;
            int dataIndex = edited.Packfile.Sections.FindIndex(s => s.Tag == "__data__");
            if (dataIndex < 0) throw new InvalidDataException("A list-shape child permutation requires a __data__ section.");

            var listShapeOffsets = edited.Bodies
                .SelectMany(b => b.ShapeChain ?? new List<HkxJsonShapeChainNode>())
                .Where(n => n.ClassName == "hkpListShape")
                .Select(n => n.ObjectOffset).Distinct().ToList();
            var permutations = new Dictionary<int, Dictionary<string, int>>();
            foreach (int objectOffset in listShapeOffsets)
            {
                var currentObject = edited.Packfile.VirtualObjects.SingleOrDefault(o =>
                    o.SectionIndex == dataIndex && o.ObjectOffset == (uint)objectOffset && o.ClassName == "hkpListShape");
                var originalObject = baseline.Packfile.VirtualObjects.SingleOrDefault(o =>
                    o.SectionIndex == dataIndex && o.ObjectOffset == (uint)objectOffset && o.ClassName == "hkpListShape");
                if (currentObject == null || originalObject == null)
                    throw new InvalidDataException($"List shape at 0x{objectOffset:X} is not a unique existing virtual object.");
                var currentArray = GetChildInfoField(currentObject);
                var originalArray = GetChildInfoField(originalObject);
                if (!ListShapeChildRowOrderChanged(currentArray, originalArray)) continue;
                if (currentObject.DecodedFields == null || originalObject.DecodedFields == null ||
                    currentObject.DecodedFields.Count != originalObject.DecodedFields.Count)
                    throw new InvalidDataException($"List shape at 0x{objectOffset:X} has a modified or incomplete decoded member list.");
                if (!ValidateListShapePermutationFields(currentArray, originalArray, dataIndex, edited.Packfile,
                    out var originalIndexes, out _))
                    throw new InvalidDataException($"List shape at 0x{objectOffset:X} is not a complete, unique, same-count permutation of existing children. Additions, removals, duplicates, cross-section targets and lists over 32 children are not supported.");

                for (int fieldIndex = 0; fieldIndex < currentObject.DecodedFields.Count; fieldIndex++)
                {
                    var currentField = currentObject.DecodedFields[fieldIndex];
                    var originalField = originalObject.DecodedFields[fieldIndex];
                    if (currentField.Name == "childInfo" || currentField.Name == "enabledChildren") continue;
                    if (!DecodedFieldValuesEqual(new[] { currentField }, new[] { originalField }))
                        throw new InvalidDataException($"List shape at 0x{objectOffset:X} contains unsupported edits alongside its child permutation.");
                }

                if (!currentArray.TargetOffset.HasValue || currentArray.TargetSectionIndex != dataIndex ||
                    !originalArray.TargetOffset.HasValue || originalArray.TargetOffset != currentArray.TargetOffset)
                    throw new InvalidDataException($"List shape at 0x{objectOffset:X} childInfo array pointer changed independently of the row permutation.");
                int oldArrayOffset = originalArray.TargetOffset.Value;
                int pointerSource = checked(objectOffset + 0x18);
                var ownerFixups = edited.Packfile.LocalFixups.Where(f =>
                    f.SourceSectionIndex == dataIndex && f.SourceOffset == (uint)pointerSource &&
                    f.TargetSectionIndex == dataIndex && f.TargetOffset == (uint)oldArrayOffset).ToList();
                if (ownerFixups.Count != 1)
                    throw new InvalidDataException($"List shape at 0x{objectOffset:X} childInfo pointer does not have exactly one matching local fixup.");

                var oldEnabled = originalObject.DecodedFields.SingleOrDefault(f => f.Name == "enabledChildren");
                var currentEnabled = currentObject.DecodedFields.SingleOrDefault(f => f.Name == "enabledChildren");
                uint oldMask = ParseListShapeUInt(oldEnabled, "enabledChildren");
                int activeChildCount = currentArray.Elements.Count;
                uint activeMask = activeChildCount == 32 ? uint.MaxValue : ((1u << activeChildCount) - 1u);
                uint expectedMask = oldMask & ~activeMask; // retain unknown/reserved high bits as-is
                for (int newIndex = 0; newIndex < activeChildCount; newIndex++)
                {
                    string key = ListShapeChildKey(GetChildShapePointerField(currentArray.Elements[newIndex]));
                    int oldIndex = originalIndexes[key];
                    if ((oldMask & (1u << oldIndex)) != 0) expectedMask |= 1u << newIndex;
                }
                if (ParseListShapeUInt(currentEnabled, "enabledChildren") != oldMask)
                    throw new InvalidDataException("A list-shape child permutation cannot be combined with a separately edited enabledChildren mask. Edit the permutation first, then edit the mask in a later write.");
                currentEnabled.ValueText = expectedMask.ToString(CultureInfo.InvariantCulture);

                var allocationBytes = new byte[checked(currentArray.Elements.Count * 16)];
                for (int i = 0; i < currentArray.Elements.Count; i++)
                {
                    var fields = currentArray.Elements[i].Fields.ToDictionary(f => f.Name, StringComparer.Ordinal);
                    int rowAt = i * 16;
                    // The four-byte pointer slot is populated by the new global-fixup entry.
                    WriteU32BE(allocationBytes, rowAt, 0);
                    WriteU32BE(allocationBytes, rowAt + 4, ParseListShapeUInt(fields["collisionFilterInfo"], "collisionFilterInfo"));
                    WriteI32BE(allocationBytes, rowAt + 8, ParseListShapeInt(fields["shapeSize"], "shapeSize"));
                    WriteI32BE(allocationBytes, rowAt + 12, ParseListShapeInt(fields["numChildShapes"], "numChildShapes"));
                }

                allocations.Add(new HkxDataAllocation
                {
                    PointerSourceOffset = pointerSource,
                    Bytes = allocationBytes,
                    Description = $"hkpListShape.childInfo permutation at 0x{objectOffset:X}",
                    ExpectedTargetOffset = oldArrayOffset,
                    AllowCreateLocalFixup = false,
                    ListShapeChildArrayOwnerObjectOffset = objectOffset,
                    ListShapeChildArrayOriginalTargetOffset = oldArrayOffset,
                    ListShapeChildArrayField = currentArray,
                    ListShapeChildArrayOriginalElements = originalArray.Elements.ToList()
                });
                permutations[objectOffset] = currentArray.Elements
                    .Select((element, index) => new
                    {
                        Key = ListShapeChildKey(GetChildShapePointerField(element)),
                        Index = index
                    })
                    .ToDictionary(x => x.Key, x => x.Index, StringComparer.Ordinal);
            }

            // Update every semantic leaf path to follow the same existing child object after
            // the list rows move. No child object is created, deleted or redirected.
            foreach (var body in edited.Bodies)
            {
                bool bodyPathChanged = false;
                var chain = body.ShapeChain ?? new List<HkxJsonShapeChainNode>();
                for (int i = 0; i < chain.Count; i++)
                {
                    var node = chain[i];
                    if (node.ClassName != "hkpListShape" || !permutations.TryGetValue(node.ObjectOffset, out var newIndexes))
                        continue;
                    int childOffset = i + 1 < chain.Count ? chain[i + 1].ObjectOffset : body.HavokShapeOffset;
                    string childClass = i + 1 < chain.Count ? chain[i + 1].ClassName : body.Shape?.Type;
                    string key = $"{dataIndex}:{childOffset}:{childClass}";
                    if (!newIndexes.TryGetValue(key, out int newIndex))
                        throw new InvalidDataException($"Body '{body.Name}' child target {key} is not present in the reordered list shape at 0x{node.ObjectOffset:X}.");
                    var childArray = edited.Packfile.VirtualObjects.Single(o =>
                        o.SectionIndex == dataIndex && o.ObjectOffset == (uint)node.ObjectOffset && o.ClassName == "hkpListShape");
                    var element = GetChildInfoField(childArray).Elements[newIndex];
                    var fields = element.Fields.ToDictionary(f => f.Name, StringComparer.Ordinal);
                    node.ChildIndex = newIndex;
                    node.CollisionFilterInfo = ParseListShapeUInt(fields["collisionFilterInfo"], "collisionFilterInfo");
                    node.ChildShapeSize = ParseListShapeInt(fields["shapeSize"], "shapeSize");
                    node.NumChildShapes = ParseListShapeInt(fields["numChildShapes"], "numChildShapes");
                    bodyPathChanged = true;
                }
                if (bodyPathChanged)
                {
                    string baseName = BodyBaseName(body);
                    body.ChildPath = string.Join("/", chain.Where(n => n.ClassName == "hkpListShape")
                        .Select(n => n.ChildIndex.ToString(CultureInfo.InvariantCulture)));
                    body.Name = BodyNameWithPath(baseName, body.ChildPath);
                }
            }
            if (permutations.Count > 0) SynchronizePhysicsBodyReferenceNames(edited);
        }

        private static void ApplyDecodedObjectFieldEdits(HkxCollisionDocument edited, HkxCollisionDocument baseline, byte[] output,
            List<HkxDataAllocation> allocations)
        {
            var baselineObjects = baseline.Packfile.VirtualObjects.ToDictionary(
                o => $"{o.SectionIndex}:{o.ObjectOffset}:{o.ClassName}", StringComparer.Ordinal);
            if (edited.Packfile.VirtualObjects.Count != baseline.Packfile.VirtualObjects.Count)
                throw new InvalidDataException("Havok object/fixup topology changed. Object creation/removal is not supported in this rebuild stage.");

            var bodyOwnedOffsets = new HashSet<(int Section, uint Offset)>();
            var listShapeOffsets = new HashSet<(int Section, uint Offset)>();
            int dataSectionIndex = edited.Packfile.Sections.FindIndex(s => s.Tag == "__data__");
            foreach (var body in edited.Bodies)
            {
                if (body.HavokBodyOffset > 0) bodyOwnedOffsets.Add((dataSectionIndex, (uint)body.HavokBodyOffset));
                if (body.HavokShapeOffset > 0) bodyOwnedOffsets.Add((dataSectionIndex, (uint)body.HavokShapeOffset));
                if (body.HavokChildShapeOffset > 0) bodyOwnedOffsets.Add((dataSectionIndex, (uint)body.HavokChildShapeOffset));
                if (body.HavokMoppCodeOffset > 0) bodyOwnedOffsets.Add((dataSectionIndex, (uint)body.HavokMoppCodeOffset));
                foreach (var node in body.ShapeChain ?? new List<HkxJsonShapeChainNode>())
                {
                    if (node.ObjectOffset > 0) bodyOwnedOffsets.Add((dataSectionIndex, (uint)node.ObjectOffset));
                    if (node.ClassName == "hkpListShape" && node.ObjectOffset > 0)
                        listShapeOffsets.Add((dataSectionIndex, (uint)node.ObjectOffset));
                }
            }

            var containerClasses = new HashSet<string>(new[]
            {
                "hkRootLevelContainer", "hkxEnvironment", "hkxScene", "hkpPhysicsData", "hkpPhysicsSystem"
            }, StringComparer.Ordinal);

            foreach (var currentObject in edited.Packfile.VirtualObjects)
            {
                string key = $"{currentObject.SectionIndex}:{currentObject.ObjectOffset}:{currentObject.ClassName}";
                if (!baselineObjects.TryGetValue(key, out var originalObject))
                    throw new InvalidDataException("A Havok virtual object reference was added or removed. Pointer/fixup topology cannot be edited in this stage.");
                bool hasFieldEdits = HasDecodedFieldEdits(currentObject.DecodedFields, originalObject.DecodedFields);
                bool bodyNameOnlyEdit = bodyOwnedOffsets.Contains((currentObject.SectionIndex, currentObject.ObjectOffset)) &&
                    currentObject.ClassName == "hkpRigidBody" && IsOnlyBodyNameFieldEdit(currentObject.DecodedFields, originalObject.DecodedFields);
                bool allocatedCStringOnlyEdit = hasFieldEdits && containerClasses.Contains(currentObject.ClassName) &&
                    IsOnlyAllocatedCStringEdit(currentObject.DecodedFields, originalObject.DecodedFields,
                        (int)currentObject.ObjectOffset, allocations);
                bool listShapeChildPermutationQueued = allocations.Any(a =>
                    a.ListShapeChildArrayOwnerObjectOffset == (int)currentObject.ObjectOffset);
                bool listShapeMetadataOnlyEdit = hasFieldEdits && currentObject.ClassName == "hkpListShape" &&
                    listShapeOffsets.Contains((currentObject.SectionIndex, currentObject.ObjectOffset)) &&
                    (IsOnlyListShapeMetadataEdit(currentObject.DecodedFields, originalObject.DecodedFields) ||
                     IsOnlyListShapeChildPermutationEdit(currentObject.DecodedFields, originalObject.DecodedFields,
                        dataSectionIndex, edited.Packfile));
                bool physicsSystemIsRetained = edited.PhysicsData
                    .SelectMany(p => p.Systems ?? new List<HkxJsonPhysicsSystem>())
                    .Any(s => s.ObjectOffset == (int)currentObject.ObjectOffset);
                bool physicsRigidBodiesReferenceOnlyEdit = hasFieldEdits && currentObject.ClassName == "hkpPhysicsSystem" &&
                    physicsSystemIsRetained &&
                    IsOnlyPhysicsRigidBodiesReferenceArrayEdit(currentObject.DecodedFields, originalObject.DecodedFields);
                bool physicsDataSystemsReferenceOnlyEdit = hasFieldEdits && currentObject.ClassName == "hkpPhysicsData" &&
                    IsOnlyPhysicsDataSystemsReferenceArrayEdit(currentObject.DecodedFields, originalObject.DecodedFields);
                bool existingObjectReferenceArrayOnlyEdit = hasFieldEdits &&
                    IsOnlyExistingObjectReferenceArrayEdit(currentObject.DecodedFields, originalObject.DecodedFields);
                if (hasFieldEdits && (edited.Packfile.FileVersion != 5 || edited.Packfile.PointerSize != 4 || edited.Packfile.LittleEndian))
                    throw new NotSupportedException("Semantic object-field write-back currently supports Havok 5, 32-bit big-endian PlayStation Home packfiles only.");
                if (hasFieldEdits && bodyNameOnlyEdit)
                    continue; // already handled through the body-name view and its verified local CSTRING fixup
                if (hasFieldEdits && allocatedCStringOnlyEdit)
                    continue; // already queued through a dedicated metadata view or validated CSTRING field
                if (hasFieldEdits && bodyOwnedOffsets.Contains((currentObject.SectionIndex, currentObject.ObjectOffset)) &&
                    !listShapeMetadataOnlyEdit)
                    throw new InvalidDataException($"Edit '{currentObject.ClassName}' through its dedicated collision-body JSON view; only schema-11 permutations of existing hkpListShape children and fixed childInfo/enabledChildren metadata are additionally writable.");
                if (hasFieldEdits && containerClasses.Contains(currentObject.ClassName) &&
                    !physicsRigidBodiesReferenceOnlyEdit && !physicsDataSystemsReferenceOnlyEdit &&
                    !existingObjectReferenceArrayOnlyEdit)
                    throw new InvalidDataException($"Edit '{currentObject.ClassName}' through its dedicated root/environment/scene/physics JSON view rather than the duplicate decodedFields view.");
                var section = edited.Packfile.Sections[currentObject.SectionIndex];
                int sectionStart = section.AbsoluteDataStart;
                var originals = originalObject.DecodedFields.ToDictionary(
                    f => $"{f.DeclaringClass}:{f.Name}:{f.Offset}", StringComparer.Ordinal);
                foreach (var field in currentObject.DecodedFields)
                {
                    if (listShapeChildPermutationQueued && currentObject.ClassName == "hkpListShape" &&
                        field.Name == "childInfo") continue; // serialized by the dedicated struct-array allocator
                    string fieldKey = $"{field.DeclaringClass}:{field.Name}:{field.Offset}";
                    if (!originals.TryGetValue(fieldKey, out var old))
                        throw new InvalidDataException($"The Havok member list for {currentObject.ClassName} was changed.");
                    int sectionEnd = checked(sectionStart + (section.LocalFixupsOffset > 0 ? section.LocalFixupsOffset : section.EndOffset));
                    PatchDecodedField(output, sectionStart, sectionEnd, currentObject.SectionIndex, dataSectionIndex,
                        (int)currentObject.ObjectOffset, field, old, allocations, 0, edited.Packfile.PointerSize, edited.Packfile);
                }
                if (currentObject.DecodedFields.Count != originalObject.DecodedFields.Count)
                    throw new InvalidDataException($"The Havok member list for {currentObject.ClassName} was changed.");
            }
        }

        private static void ValidatePackfileReferenceGraph(HkxCollisionDocument document)
        {
            if (document?.Packfile?.Sections == null)
                throw new InvalidDataException("The rebuilt HKX did not produce a readable section table.");
            var sections = document.Packfile.Sections;
            int PayloadEnd(int sectionIndex)
            {
                if (sectionIndex < 0 || sectionIndex >= sections.Count)
                    throw new InvalidDataException("A rebuilt fixup references a section index outside the packfile.");
                var section = sections[sectionIndex];
                return section.LocalFixupsOffset > 0 ? section.LocalFixupsOffset : section.EndOffset;
            }
            void ValidateFixupSourceAndTarget(HkxJsonFixupRecord fixup, string kind)
            {
                if (fixup.SourceSectionIndex < 0 || fixup.SourceSectionIndex >= sections.Count ||
                    fixup.TargetSectionIndex < 0 || fixup.TargetSectionIndex >= sections.Count)
                    throw new InvalidDataException($"A rebuilt {kind} fixup references an invalid section index.");
                int sourceEnd = PayloadEnd(fixup.SourceSectionIndex);
                int targetEnd = PayloadEnd(fixup.TargetSectionIndex);
                if ((ulong)fixup.SourceOffset + 4UL > (ulong)sourceEnd)
                    throw new InvalidDataException($"A rebuilt {kind} fixup source lies outside its section data payload.");
                if (fixup.TargetOffset >= (uint)Math.Max(0, targetEnd))
                    throw new InvalidDataException($"A rebuilt {kind} fixup target lies outside its section data payload.");
            }

            var localSources = new HashSet<(int Section, uint Offset)>();
            foreach (var fixup in document.Packfile.LocalFixups ?? new List<HkxJsonFixupRecord>())
            {
                ValidateFixupSourceAndTarget(fixup, "local");
                if (!localSources.Add((fixup.SourceSectionIndex, fixup.SourceOffset)))
                    throw new InvalidDataException("The rebuilt local-fixup table contains duplicate pointer sources.");
            }

            var globalSources = new HashSet<(int Section, uint Offset)>();
            foreach (var fixup in document.Packfile.GlobalFixups ?? new List<HkxJsonFixupRecord>())
            {
                ValidateFixupSourceAndTarget(fixup, "global");
                if (!globalSources.Add((fixup.SourceSectionIndex, fixup.SourceOffset)))
                    throw new InvalidDataException("The rebuilt global-fixup table contains duplicate pointer sources.");
            }

            var virtualSources = new HashSet<(int Section, uint Offset)>();
            foreach (var fixup in document.Packfile.VirtualFixups ?? new List<HkxJsonFixupRecord>())
            {
                ValidateFixupSourceAndTarget(fixup, "virtual");
                if (!virtualSources.Add((fixup.SourceSectionIndex, fixup.SourceOffset)))
                    throw new InvalidDataException("The rebuilt virtual-fixup table contains duplicate object sources.");
            }

            var objectSources = new HashSet<(int Section, uint Offset)>();
            foreach (var item in document.Packfile.VirtualObjects ?? new List<HkxJsonObjectRecord>())
            {
                if (item.SectionIndex < 0 || item.SectionIndex >= sections.Count ||
                    item.ObjectOffset >= (uint)Math.Max(0, PayloadEnd(item.SectionIndex)))
                    throw new InvalidDataException("A rebuilt virtual object lies outside its section data payload.");
                if (!objectSources.Add((item.SectionIndex, item.ObjectOffset)))
                    throw new InvalidDataException("The rebuilt virtual-object table contains duplicate object addresses.");
            }
            foreach (var source in virtualSources)
                if (!objectSources.Contains(source))
                    throw new InvalidDataException("A rebuilt virtual fixup does not correspond to a decoded object address.");
        }

        private static void ValidateDecodedObjectFieldReadback(HkxCollisionDocument edited, byte[] output)
        {
            var decoded = CreateDocument(output, edited.Source.FileName, includeOriginalBytes: false);
            ValidatePackfileReferenceGraph(decoded);
            ValidateListShapeBodyBindings(decoded.Bodies, decoded.Packfile, output);
            ValidatePhysicsSystemReferenceArrayReadback(edited, decoded);
            var expectedByKey = edited.Packfile.VirtualObjects.ToDictionary(
                o => $"{o.SectionIndex}:{o.ObjectOffset}:{o.ClassName}", StringComparer.Ordinal);
            var bodyOwnedOffsets = new HashSet<(int Section, uint Offset)>();
            var listShapeOffsets = new HashSet<(int Section, uint Offset)>();
            int dataSectionIndex = edited.Packfile.Sections.FindIndex(s => s.Tag == "__data__");
            foreach (var body in edited.Bodies)
            {
                if (body.HavokBodyOffset > 0) bodyOwnedOffsets.Add((dataSectionIndex, (uint)body.HavokBodyOffset));
                if (body.HavokShapeOffset > 0) bodyOwnedOffsets.Add((dataSectionIndex, (uint)body.HavokShapeOffset));
                if (body.HavokChildShapeOffset > 0) bodyOwnedOffsets.Add((dataSectionIndex, (uint)body.HavokChildShapeOffset));
                if (body.HavokMoppCodeOffset > 0) bodyOwnedOffsets.Add((dataSectionIndex, (uint)body.HavokMoppCodeOffset));
                foreach (var node in body.ShapeChain ?? new List<HkxJsonShapeChainNode>())
                {
                    if (node.ObjectOffset > 0) bodyOwnedOffsets.Add((dataSectionIndex, (uint)node.ObjectOffset));
                    if (node.ClassName == "hkpListShape" && node.ObjectOffset > 0)
                        listShapeOffsets.Add((dataSectionIndex, (uint)node.ObjectOffset));
                }
            }

            var decodedByKey = decoded.Packfile.VirtualObjects.ToDictionary(
                o => $"{o.SectionIndex}:{o.ObjectOffset}:{o.ClassName}", StringComparer.Ordinal);
            foreach (var pair in expectedByKey)
            {
                var expected = pair.Value;
                if (bodyOwnedOffsets.Contains((expected.SectionIndex, expected.ObjectOffset)) &&
                    !(expected.ClassName == "hkpListShape" && listShapeOffsets.Contains((expected.SectionIndex, expected.ObjectOffset))))
                    continue;
                if (!decodedByKey.TryGetValue(pair.Key, out var actual) ||
                    !DecodedFieldValuesEqual(expected.DecodedFields, actual.DecodedFields))
                    throw new InvalidDataException($"Havok decoded member read-back did not match for {expected.ClassName} at 0x{expected.ObjectOffset:X}.");
            }
        }

        private static void ValidatePhysicsSystemReferenceArrayReadback(HkxCollisionDocument expected,
            HkxCollisionDocument actual)
        {
            var expectedPhysics = (expected.PhysicsData ?? new List<HkxJsonPhysicsData>())
                .ToDictionary(p => p.ObjectOffset);
            var actualPhysics = (actual.PhysicsData ?? new List<HkxJsonPhysicsData>())
                .ToDictionary(p => p.ObjectOffset);
            if (expectedPhysics.Count != actualPhysics.Count)
                throw new InvalidDataException("Physics-data read-back changed the object count.");
            foreach (var pair in expectedPhysics)
            {
                if (!actualPhysics.TryGetValue(pair.Key, out var actualData))
                    throw new InvalidDataException("A physics-data object was lost during reference-array rebuilding.");
                var expectedData = pair.Value;
                var expectedSystemsInOrder = (expectedData.Systems ?? new List<HkxJsonPhysicsSystem>())
                    .Select(s => s.ObjectOffset).ToList();
                var actualSystemsInOrder = (actualData.Systems ?? new List<HkxJsonPhysicsSystem>())
                    .Select(s => s.ObjectOffset).ToList();
                if (expectedData.SystemArrayOffset != actualData.SystemArrayOffset ||
                    expectedData.SystemCount != actualData.SystemCount ||
                    !expectedSystemsInOrder.SequenceEqual(actualSystemsInOrder))
                    throw new InvalidDataException($"hkpPhysicsData.systems array failed read-back at object 0x{pair.Key:X}.");
            }

            var expectedSystems = (expected.PhysicsData ?? new List<HkxJsonPhysicsData>())
                .SelectMany(p => p.Systems ?? new List<HkxJsonPhysicsSystem>())
                .ToDictionary(s => s.ObjectOffset);
            var actualSystems = (actual.PhysicsData ?? new List<HkxJsonPhysicsData>())
                .SelectMany(p => p.Systems ?? new List<HkxJsonPhysicsSystem>())
                .ToDictionary(s => s.ObjectOffset);
            if (expectedSystems.Count != actualSystems.Count)
                throw new InvalidDataException("Physics-system read-back changed the system count.");
            foreach (var pair in expectedSystems)
            {
                if (!actualSystems.TryGetValue(pair.Key, out var actualSystem))
                    throw new InvalidDataException("A physics-system object was lost during pointer-array rebuilding.");
                var expectedSystem = pair.Value;
                if (expectedSystem.BodyArrayOffset != actualSystem.BodyArrayOffset ||
                    expectedSystem.BodyCount != actualSystem.BodyCount ||
                    expectedSystem.BodyCapacityFlags != actualSystem.BodyCapacityFlags ||
                    expectedSystem.RigidBodies.Count != actualSystem.RigidBodies.Count)
                    throw new InvalidDataException($"Physics-system rigidBodies array metadata failed read-back at object 0x{pair.Key:X}.");
                for (int i = 0; i < expectedSystem.RigidBodies.Count; i++)
                {
                    var e = expectedSystem.RigidBodies[i];
                    var a = actualSystem.RigidBodies[i];
                    if (e.Index != a.Index || e.ObjectOffset != a.ObjectOffset || e.ClassName != a.ClassName || e.Name != a.Name)
                        throw new InvalidDataException($"Physics-system rigidBodies reference {i} failed read-back at object 0x{pair.Key:X}.");
                }
            }
        }

        

        private static bool IsOnlyAllocatedCStringEdit(IList<HkxJsonDecodedField> current,
            IList<HkxJsonDecodedField> original, int baseOffset, IList<HkxDataAllocation> allocations)
        {
            if (current == null || original == null || current.Count != original.Count) return false;
            for (int i = 0; i < current.Count; i++)
            {
                var a = current[i]; var b = original[i];
                if (a.Name != b.Name || a.DeclaringClass != b.DeclaringClass || a.Offset != b.Offset ||
                    a.TypeCode != b.TypeCode || a.SubTypeCode != b.SubTypeCode || a.Type != b.Type || a.SubType != b.SubType ||
                    a.EnumName != b.EnumName || a.EnumValueName != b.EnumValueName || a.RawBytesHex != b.RawBytesHex ||
                    a.TargetSectionIndex != b.TargetSectionIndex || a.TargetOffset != b.TargetOffset || a.TargetClassName != b.TargetClassName ||
                    a.ElementCount != b.ElementCount || a.CapacityFlags != b.CapacityFlags ||
                    a.ElementsDecodedCount != b.ElementsDecodedCount || a.ElementsTruncated != b.ElementsTruncated ||
                    !DoublesEqual(a.NumericValues, b.NumericValues) || a.Children.Count != b.Children.Count ||
                    a.Elements.Count != b.Elements.Count)
                    return false;

                int source = checked(baseOffset + a.Offset);
                if (a.ValueText != b.ValueText &&
                    (a.TypeCode != 29 || !HasMatchingCStringAllocation(allocations, source, a.ValueText)))
                    return false;
                if (!IsOnlyAllocatedCStringEdit(a.Children, b.Children, source, allocations)) return false;

                for (int k = 0; k < a.Elements.Count; k++)
                {
                    var x = a.Elements[k]; var y = b.Elements[k];
                    if (x.Index != y.Index || x.Offset != y.Offset || x.ClassName != y.ClassName ||
                        x.TargetSectionIndex != y.TargetSectionIndex || x.TargetOffset != y.TargetOffset ||
                        x.TargetClassName != y.TargetClassName || x.EnumName != y.EnumName ||
                        x.EnumValueName != y.EnumValueName || x.RawBytesHex != y.RawBytesHex ||
                        !DoublesEqual(x.NumericValues, y.NumericValues) || x.Fields.Count != y.Fields.Count)
                        return false;
                    if (x.ValueText != y.ValueText &&
                        (a.SubTypeCode != 29 || !HasMatchingCStringAllocation(allocations, x.Offset, x.ValueText)))
                        return false;
                    if (!IsOnlyAllocatedCStringEdit(x.Fields, y.Fields, x.Offset, allocations)) return false;
                }
            }
            return true;
        }

        private static bool HasMatchingCStringAllocation(IList<HkxDataAllocation> allocations,
            int pointerSourceOffset, string value)
        {
            var allocation = allocations?.FirstOrDefault(a => a.PointerSourceOffset == pointerSourceOffset);
            if (allocation?.Bytes == null || allocation.Bytes.Length == 0 || allocation.Bytes[allocation.Bytes.Length - 1] != 0)
                return false;
            string allocated = System.Text.Encoding.ASCII.GetString(allocation.Bytes, 0, allocation.Bytes.Length - 1);
            return string.Equals(allocated, value, StringComparison.Ordinal);
        }

        private static bool IsOnlyBodyNameFieldEdit(IList<HkxJsonDecodedField> current, IList<HkxJsonDecodedField> original)
        {
            if (current == null || original == null || current.Count != original.Count) return false;
            bool foundEdit = false;
            for (int i = 0; i < current.Count; i++)
            {
                var a = current[i]; var b = original[i];
                if (a.Name != b.Name || a.DeclaringClass != b.DeclaringClass || a.Offset != b.Offset ||
                    a.TypeCode != b.TypeCode || a.SubTypeCode != b.SubTypeCode || a.Type != b.Type || a.SubType != b.SubType ||
                    a.RawBytesHex != b.RawBytesHex || a.TargetOffset != b.TargetOffset ||
                    a.TargetSectionIndex != b.TargetSectionIndex || a.TargetClassName != b.TargetClassName ||
                    a.ElementCount != b.ElementCount || a.CapacityFlags != b.CapacityFlags ||
                    a.ElementsDecodedCount != b.ElementsDecodedCount || a.ElementsTruncated != b.ElementsTruncated ||
                    !DoublesEqual(a.NumericValues, b.NumericValues) || a.Children.Count != b.Children.Count ||
                    a.Elements.Count != b.Elements.Count)
                    return false;
                if (a.ValueText == b.ValueText) continue;
                if (a.Name != "name" || a.DeclaringClass != "hkpWorldObject" || a.TypeCode != 29 || !a.TargetOffset.HasValue)
                    return false;
                foundEdit = true;
            }
            return foundEdit;
        }

        private static bool DecodedFieldValuesEqual(IList<HkxJsonDecodedField> a, IList<HkxJsonDecodedField> b)
        {
            if (a == null || b == null || a.Count != b.Count) return a == b;
            for (int i = 0; i < a.Count; i++)
            {
                var x = a[i]; var y = b[i];
                if (x.Name != y.Name || x.DeclaringClass != y.DeclaringClass ||
                    x.Offset != y.Offset || x.TypeCode != y.TypeCode || x.SubTypeCode != y.SubTypeCode ||
                    x.ValueText != y.ValueText || !DoublesEqual(x.NumericValues, y.NumericValues) ||
                    x.Elements.Count != y.Elements.Count || x.Children.Count != y.Children.Count)
                    return false;
                for (int k = 0; k < x.Elements.Count; k++)
                    if (x.Elements[k].ValueText != y.Elements[k].ValueText ||
                        !DoublesEqual(x.Elements[k].NumericValues, y.Elements[k].NumericValues) ||
                        x.Elements[k].ClassName != y.Elements[k].ClassName ||
                        ((x.TypeCode == 22 || x.TypeCode == 26) && x.SubTypeCode == 20 &&
                            (x.Elements[k].TargetSectionIndex != y.Elements[k].TargetSectionIndex ||
                             x.Elements[k].TargetOffset != y.Elements[k].TargetOffset ||
                             x.Elements[k].TargetClassName != y.Elements[k].TargetClassName)) ||
                        !DecodedFieldValuesEqual(x.Elements[k].Fields, y.Elements[k].Fields))
                        return false;
                if (!DecodedFieldValuesEqual(x.Children, y.Children)) return false;
            }
            return true;
        }

        private static bool HasDecodedFieldEdits(IList<HkxJsonDecodedField> current, IList<HkxJsonDecodedField> original)
        {
            if (current == null || original == null || current.Count != original.Count) return true;
            for (int i = 0; i < current.Count; i++)
            {
                var a = current[i]; var b = original[i];
                if (a.ValueText != b.ValueText || !DoublesEqual(a.NumericValues, b.NumericValues) ||
                    a.RawBytesHex != b.RawBytesHex || a.TargetSectionIndex != b.TargetSectionIndex ||
                    a.TargetOffset != b.TargetOffset || a.TargetClassName != b.TargetClassName ||
                    a.ElementCount != b.ElementCount || a.CapacityFlags != b.CapacityFlags ||
                    a.ElementsDecodedCount != b.ElementsDecodedCount || a.ElementsTruncated != b.ElementsTruncated ||
                    a.Elements.Count != b.Elements.Count || a.Children.Count != b.Children.Count)
                    return true;
                for (int k = 0; k < a.Elements.Count; k++)
                {
                    var x = a.Elements[k]; var y = b.Elements[k];
                    if (x.Index != y.Index || x.Offset != y.Offset || x.ClassName != y.ClassName ||
                        x.ValueText != y.ValueText || x.EnumName != y.EnumName || x.EnumValueName != y.EnumValueName ||
                        x.RawBytesHex != y.RawBytesHex || x.TargetSectionIndex != y.TargetSectionIndex ||
                        x.TargetOffset != y.TargetOffset || x.TargetClassName != y.TargetClassName ||
                        !DoublesEqual(x.NumericValues, y.NumericValues) || x.Fields.Count != y.Fields.Count)
                        return true;
                    if (HasDecodedFieldEdits(x.Fields, y.Fields)) return true;
                }
                if (HasDecodedFieldEdits(a.Children, b.Children)) return true;
            }
            return false;
        }

        private static void PatchDecodedField(byte[] output, int sectionStart, int sectionEnd, int sectionIndex,
            int dataSectionIndex, int objectOffset, HkxJsonDecodedField field, HkxJsonDecodedField original,
            List<HkxDataAllocation> allocations, int parentOffset = 0, int pointerSize = 4,
            HkxJsonPackfile packfile = null)
        {
            bool objectReferenceArray = (field.TypeCode == 22 || field.TypeCode == 26) && field.SubTypeCode == 20;
            if (field.Name != original.Name || field.DeclaringClass != original.DeclaringClass ||
                field.Offset != original.Offset || field.TypeCode != original.TypeCode ||
                field.SubTypeCode != original.SubTypeCode || field.Type != original.Type || field.SubType != original.SubType ||
                field.EnumName != original.EnumName || field.EnumValueName != original.EnumValueName ||
                field.RawBytesHex != original.RawBytesHex ||
                field.TargetSectionIndex != original.TargetSectionIndex || field.TargetOffset != original.TargetOffset ||
                field.TargetClassName != original.TargetClassName ||
                (!objectReferenceArray && (field.CapacityFlags != original.CapacityFlags ||
                    field.ElementsDecodedCount != original.ElementsDecodedCount)) ||
                field.ElementsTruncated != original.ElementsTruncated)
                throw new InvalidDataException($"Havok member identity/raw source changed for {field.DeclaringClass}.{field.Name}.");

            if (field.Children == null || original.Children == null ||
                field.Elements == null || original.Elements == null)
                throw new InvalidDataException($"Decoded field {field.DeclaringClass}.{field.Name} has a missing child/element list.");

            int fieldOffset = objectOffset + parentOffset + field.Offset;
            int at = sectionStart + fieldOffset;
            if (field.TypeCode == 12 || field.TypeCode == 13)
            {
                bool vectorChanged = !DoublesEqual(field.NumericValues, original.NumericValues);
                if (!vectorChanged && field.ValueText != original.ValueText)
                    throw new InvalidDataException($"Edit {field.DeclaringClass}.{field.Name} through its four-component vector4 array, not the display string.");
                if (vectorChanged)
                {
                    if (field.NumericValues == null || field.NumericValues.Count != 4)
                        throw new InvalidDataException($"Havok vector member {field.DeclaringClass}.{field.Name} requires four components.");
                    for (int i = 0; i < 4; i++) WriteF32BE(output, at + i * 4, field.NumericValues[i]);
                }
            }
            else
            {
                if (!DoublesEqual(field.NumericValues, original.NumericValues))
                    throw new InvalidDataException($"Member {field.DeclaringClass}.{field.Name} does not expose a VECTOR4 value.");
                if (field.ValueText != original.ValueText)
                {
                    int type = field.TypeCode == 24 ? field.SubTypeCode : field.TypeCode;
                    if (type == 29)
                    {
                        if (!field.TargetOffset.HasValue || !original.TargetOffset.HasValue)
                            throw new InvalidDataException($"CSTRING member {field.DeclaringClass}.{field.Name} has no stable local-fixup target.");
                        QueueCStringReplacement(output, sectionStart, sectionEnd, sectionIndex, dataSectionIndex,
                            fieldOffset, original.TargetOffset.Value, original.ValueText, field.ValueText,
                            $"{field.DeclaringClass}.{field.Name}", allocations);
                    }
                    else PatchPrimitiveText(output, at, type, field.ValueText, pointerSize);
                }
            }

            if (field.Children.Count != original.Children.Count)
                throw new InvalidDataException($"Nested member count changed for {field.DeclaringClass}.{field.Name}.");
            for (int i = 0; i < field.Children.Count; i++)
                PatchDecodedField(output, sectionStart, sectionEnd, sectionIndex, dataSectionIndex, objectOffset,
                    field.Children[i], original.Children[i], allocations, parentOffset + field.Offset, pointerSize, packfile);

            bool arrayCountChanged = field.Elements.Count != original.Elements.Count || field.ElementCount != original.ElementCount;
            bool pointerReferenceArrayChanged = (field.TypeCode == 22 || field.TypeCode == 26) && field.SubTypeCode == 20 &&
                !PointerArrayValuesEqual(field.Elements, original.Elements);
            if (arrayCountChanged || pointerReferenceArrayChanged)
            {
                if ((field.TypeCode == 22 || field.TypeCode == 26) && field.SubTypeCode == 20)
                    PatchResizableExistingObjectReferenceArray(output, at, sectionIndex, dataSectionIndex, fieldOffset,
                        objectOffset + parentOffset, field, original, allocations, packfile, pointerSize);
                else
                    PatchResizablePrimitiveArray(output, at, sectionIndex, dataSectionIndex, fieldOffset,
                        field, original, allocations, packfile, pointerSize);
                return; // supported variable arrays are handled by their schema-specific allocators
            }
            for (int i = 0; i < field.Elements.Count; i++)
            {
                var element = field.Elements[i]; var oldElement = original.Elements[i];
                if (element.Index != oldElement.Index || element.Offset != oldElement.Offset ||
                    element.TargetOffset != oldElement.TargetOffset || element.TargetSectionIndex != oldElement.TargetSectionIndex ||
                    element.TargetClassName != oldElement.TargetClassName || element.ClassName != oldElement.ClassName ||
                    element.EnumName != oldElement.EnumName || element.EnumValueName != oldElement.EnumValueName ||
                    element.RawBytesHex != oldElement.RawBytesHex)
                    throw new InvalidDataException($"Array identity changed for {field.DeclaringClass}.{field.Name}.");
                int subtype = field.SubTypeCode;
                bool elementVectorChanged = !DoublesEqual(element.NumericValues, oldElement.NumericValues);
                bool elementTextChanged = element.ValueText != oldElement.ValueText;
                if (subtype == 12 || subtype == 13)
                {
                    if (elementVectorChanged)
                    {
                        if (element.NumericValues == null || element.NumericValues.Count != 4)
                            throw new InvalidDataException("Havok VECTOR4 array entries require four numericValues.");
                        if (elementTextChanged)
                        {
                            var displayed = ParseVectorText(element.ValueText);
                            if (!DoublesEqual(displayed, element.NumericValues))
                                throw new InvalidDataException("A VECTOR4 array entry has conflicting numericValues and valueText edits.");
                        }
                        for (int k = 0; k < 4; k++)
                            WriteF32BE(output, sectionStart + element.Offset + k * 4, element.NumericValues[k]);
                        element.ValueText = FormatVectorText(element.NumericValues);
                    }
                    else if (elementTextChanged)
                    {
                        throw new InvalidDataException("Edit vector array entries through numericValues, not the display string.");
                    }
                }
                else
                {
                    if (elementVectorChanged)
                        throw new InvalidDataException($"Array element {field.DeclaringClass}.{field.Name} does not expose a VECTOR4 value.");
                    if (elementTextChanged)
                    {
                        if (subtype == 29)
                        {
                            if (!element.TargetOffset.HasValue || !oldElement.TargetOffset.HasValue)
                                throw new InvalidDataException($"CSTRING array member {field.DeclaringClass}.{field.Name} has no stable local-fixup target.");
                            QueueCStringReplacement(output, sectionStart, sectionEnd, sectionIndex, dataSectionIndex,
                                element.Offset, oldElement.TargetOffset.Value, oldElement.ValueText, element.ValueText,
                                $"{field.DeclaringClass}.{field.Name}[{element.Index}]", allocations);
                        }
                        else PatchPrimitiveText(output, sectionStart + element.Offset,
                            subtype == 24 ? 7 : subtype, element.ValueText, pointerSize);
                    }
                }
                if (element.Fields.Count != oldElement.Fields.Count)
                    throw new InvalidDataException($"Nested array structure changed for {field.DeclaringClass}.{field.Name}.");
                for (int k = 0; k < element.Fields.Count; k++)
                    PatchDecodedField(output, sectionStart, sectionEnd, sectionIndex, dataSectionIndex, 0,
                        element.Fields[k], oldElement.Fields[k], allocations, element.Offset, pointerSize, packfile);
            }
        }

        private static bool PointerArrayValuesEqual(IList<HkxJsonArrayElement> current,
            IList<HkxJsonArrayElement> original)
        {
            if (current == null || original == null || current.Count != original.Count) return false;
            for (int i = 0; i < current.Count; i++)
                if (current[i]?.TargetSectionIndex != original[i]?.TargetSectionIndex ||
                    current[i]?.TargetOffset != original[i]?.TargetOffset ||
                    current[i]?.TargetClassName != original[i]?.TargetClassName)
                    return false;
            return true;
        }

        private static bool IsOnlyPhysicsRigidBodiesReferenceArrayEdit(IList<HkxJsonDecodedField> current,
            IList<HkxJsonDecodedField> original) =>
            IsOnlyPhysicsReferenceArrayEdit(current, original, "hkpPhysicsSystem", "rigidBodies");

        private static bool IsOnlyPhysicsDataSystemsReferenceArrayEdit(IList<HkxJsonDecodedField> current,
            IList<HkxJsonDecodedField> original) =>
            IsOnlyPhysicsReferenceArrayEdit(current, original, "hkpPhysicsData", "systems");

        // Generic allow-list for a single ARRAY<POINTER> membership edit on an existing
        // non-body-owned Havok object. The writer below performs the class-schema lookup and
        // validates that every retained/added target is an existing virtual object.
        private static bool IsOnlyExistingObjectReferenceArrayEdit(IList<HkxJsonDecodedField> current,
            IList<HkxJsonDecodedField> original)
        {
            if (current == null || original == null || current.Count != original.Count) return false;
            bool found = false;
            bool changed = false;
            for (int i = 0; i < current.Count; i++)
            {
                var a = current[i]; var b = original[i];
                if (a.Name == b.Name && a.DeclaringClass == b.DeclaringClass &&
                    (a.TypeCode == 22 || a.TypeCode == 26) && a.SubTypeCode == 20)
                {
                    found = true;
                    if (a.Offset != b.Offset || a.Type != b.Type || a.SubType != b.SubType ||
                        a.RawBytesHex != b.RawBytesHex || a.TargetOffset != b.TargetOffset ||
                        a.TargetSectionIndex != b.TargetSectionIndex || a.TargetClassName != b.TargetClassName ||
                        a.ElementsTruncated != b.ElementsTruncated || a.Children.Count != 0 || b.Children.Count != 0 ||
                        b.ElementsTruncated || b.ElementsDecodedCount != b.Elements.Count ||
                        b.ElementCount.GetValueOrDefault() != (uint)b.Elements.Count)
                        return false;
                    changed |= a.Elements.Count != b.Elements.Count || !PointerArrayValuesEqual(a.Elements, b.Elements);
                }
                else if (!DecodedFieldValuesEqual(new[] { a }, new[] { b })) return false;
            }
            return found && changed;
        }

        private static bool IsOnlyPhysicsReferenceArrayEdit(IList<HkxJsonDecodedField> current,
            IList<HkxJsonDecodedField> original, string declaringClass, string fieldName)
        {
            if (current == null || original == null || current.Count != original.Count) return false;
            bool found = false;
            bool changed = false;
            for (int i = 0; i < current.Count; i++)
            {
                var a = current[i]; var b = original[i];
                if (a.Name == fieldName && a.DeclaringClass == declaringClass && a.TypeCode == 22 && a.SubTypeCode == 20)
                {
                    found = true;
                    if (a.Offset != b.Offset || a.RawBytesHex != b.RawBytesHex ||
                        a.TargetOffset != b.TargetOffset || a.TargetSectionIndex != b.TargetSectionIndex ||
                        a.TargetClassName != b.TargetClassName || a.Children.Count != 0 || a.ElementsTruncated)
                        return false;
                    changed |= a.Elements.Count != b.Elements.Count || !PointerArrayValuesEqual(a.Elements, b.Elements);
                }
                else if (!DecodedFieldValuesEqual(new[] { a }, new[] { b })) return false;
            }
            return found && changed;
        }

        

        private static string FindPointerArrayTargetClassName(HkxJsonPackfile packfile,
            HkxJsonDecodedField field, IList<HkxJsonArrayElement> originalElements)
        {
            if (packfile?.ClassSchemas == null || field == null) return null;
            var schemas = packfile.ClassSchemas.Where(s => s != null && s.Name == field.DeclaringClass).ToList();
            if (schemas.Count != 1) return null;
            var members = (schemas[0].Members ?? new List<HkxJsonClassMemberSchema>()).Where(m =>
                m != null && m.Name == field.Name && m.Offset == field.Offset &&
                m.TypeCode == field.TypeCode && m.SubTypeCode == field.SubTypeCode).ToList();
            if (members.Count != 1) return null;
            if (!string.IsNullOrWhiteSpace(members[0].ClassReferenceName))
                return members[0].ClassReferenceName;

            // Some Havok pointer arrays have a VOID/base-pointer registry subtype. Infer a
            // concrete target class only from a non-empty original array whose every element
            // resolves to one homogeneous class in the original virtual-object table.
            if (originalElements == null || originalElements.Count == 0) return null;
            var targetClasses = originalElements.Select(e => e?.TargetClassName)
                .Where(n => !string.IsNullOrWhiteSpace(n)).Distinct(StringComparer.Ordinal).ToList();
            if (targetClasses.Count != 1 || originalElements.Any(e =>
                e == null || !e.TargetSectionIndex.HasValue || !e.TargetOffset.HasValue ||
                e.TargetClassName != targetClasses[0] ||
                !packfile.VirtualObjects.Any(o => o.SectionIndex == e.TargetSectionIndex.Value &&
                    o.ObjectOffset == (uint)e.TargetOffset.Value && o.ClassName == targetClasses[0])))
                return null;
            return targetClasses[0];
        }

        private static bool IsPointerArrayTargetClassCompatible(HkxJsonPackfile packfile,
            string actualClassName, string declaredTargetClassName)
        {
            if (string.IsNullOrWhiteSpace(actualClassName) || string.IsNullOrWhiteSpace(declaredTargetClassName))
                return false;
            if (string.Equals(actualClassName, declaredTargetClassName, StringComparison.Ordinal))
                return true;

            var schemas = (packfile?.ClassSchemas ?? new List<HkxJsonClassSchema>())
                .Where(s => s != null && !string.IsNullOrWhiteSpace(s.Name))
                .GroupBy(s => s.Name, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            var visited = new HashSet<string>(StringComparer.Ordinal);
            bool ReachesDeclaredBase(string className)
            {
                if (string.IsNullOrWhiteSpace(className) || !visited.Add(className)) return false;
                if (string.Equals(className, declaredTargetClassName, StringComparison.Ordinal)) return true;
                if (schemas.TryGetValue(className, out var schema) &&
                    ReachesDeclaredBase(schema.ParentClassName)) return true;
                if (KnownBaseClasses.TryGetValue(className, out var parents))
                    foreach (var parent in parents)
                        if (ReachesDeclaredBase(parent)) return true;
                return false;
            }
            return ReachesDeclaredBase(actualClassName);
        }

        private static void PatchResizableExistingObjectReferenceArray(byte[] output, int absoluteHeaderOffset,
            int sectionIndex, int dataSectionIndex, int pointerSourceOffset, int ownerObjectOffset,
            HkxJsonDecodedField field, HkxJsonDecodedField original,
            List<HkxDataAllocation> allocations, HkxJsonPackfile packfile, int pointerSize)
        {
            string targetClassName = FindPointerArrayTargetClassName(packfile, field, original.Elements);
            if (string.IsNullOrWhiteSpace(targetClassName))
                throw new NotSupportedException($"The Havok class registry/source elements do not establish one pointer target class for {field.DeclaringClass}.{field.Name}.");
            string description = $"{field.DeclaringClass}.{field.Name}";
            bool isHkArray = field.TypeCode == 22;
            bool isSimpleArray = field.TypeCode == 26;

            if ((!isHkArray && !isSimpleArray) || field.SubTypeCode != 20 ||
                sectionIndex != dataSectionIndex || pointerSize != 4 ||
                packfile.FileVersion != 5 || packfile.LittleEndian)
                throw new NotSupportedException("Existing-object reference-array editing requires ARRAY<POINTER> or SIMPLEARRAY<POINTER>, big-endian Havok 5, 32-bit __data__ sections.");
            if (field.Children.Count != 0 || original.Children.Count != 0 ||
                field.ElementsTruncated || original.ElementsTruncated ||
                original.ElementsDecodedCount != original.Elements.Count ||
                original.ElementCount.GetValueOrDefault() != (uint)original.Elements.Count ||
                field.Elements.Count > MaxDecodedArrayElements)
                throw new NotSupportedException($"The {description} array is truncated/nested or exceeds the supported reference-count limit.");

            uint headerCount = ReadU32BE(output, absoluteHeaderOffset + 4);
            uint originalCapacityWord = isHkArray ? ReadU32BE(output, absoluteHeaderOffset + 8) : 0u;
            if (headerCount != (uint)original.Elements.Count ||
                (isHkArray && original.CapacityFlags != originalCapacityWord) ||
                (!isHkArray && field.CapacityFlags != original.CapacityFlags))
                throw new InvalidDataException($"The {description} source header count/capacity does not match the exported JSON baseline.");
            uint newCapacityFlags = isHkArray
                ? ((originalCapacityWord & 0xC0000000u) | (uint)field.Elements.Count)
                : 0u;
            if (field.ElementCount.GetValueOrDefault() != (uint)field.Elements.Count ||
                (isHkArray && field.CapacityFlags != newCapacityFlags) ||
                (!isHkArray && field.CapacityFlags != original.CapacityFlags) ||
                field.ElementsDecodedCount != field.Elements.Count)
                throw new InvalidDataException($"The {description} count/capacity metadata is inconsistent with its edited reference list.");

            bool sourceArrayWasNull = !original.TargetOffset.HasValue || original.TargetOffset.Value == 0;
            if (sourceArrayWasNull)
            {
                // A zero-length pointer array may be materialised only when its pointer word,
                // count/capacity and local-fixup slot are all genuinely null in the source.
                if (original.Elements.Count != 0 || original.ElementCount.GetValueOrDefault() != 0 ||
                    original.ElementsDecodedCount != 0 || original.TargetSectionIndex.HasValue ||
                    (field.TargetOffset.HasValue && field.TargetOffset.Value != 0) ||
                    field.TargetSectionIndex.HasValue || headerCount != 0 ||
                    (isHkArray && (originalCapacityWord & 0x3FFFFFFFu) != 0) ||
                    ReadU32BE(output, absoluteHeaderOffset) != 0 ||
                    packfile.LocalFixups.Any(f => f.SourceSectionIndex == sectionIndex &&
                        f.SourceOffset == (uint)pointerSourceOffset))
                    throw new InvalidDataException($"Null {description} does not have a clean zero-pointer/zero-count baseline.");

                var seenNewTargets = new HashSet<int>();
                for (int newIndex = 0; newIndex < field.Elements.Count; newIndex++)
                {
                    var item = field.Elements[newIndex];
                    if (item == null || item.Index != newIndex || item.Offset != -1 ||
                        item.ClassName != null || item.TargetSectionIndex != dataSectionIndex ||
                        !IsPointerArrayTargetClassCompatible(packfile, item.TargetClassName, targetClassName) ||
                    !item.TargetOffset.HasValue ||
                        item.TargetOffset.Value <= 0 || !seenNewTargets.Add(item.TargetOffset.Value) ||
                        (!string.IsNullOrEmpty(item.RawBytesHex) && item.RawBytesHex != "00000000") ||
                        item.Fields == null || item.Fields.Count != 0 ||
                        item.NumericValues == null || item.NumericValues.Count != 0 ||
                        !string.IsNullOrEmpty(item.EnumName) || !string.IsNullOrEmpty(item.EnumValueName))
                        throw new InvalidDataException($"A new {description} entry must refer to a unique existing {targetClassName} object and contain no object payload.");
                    if (!packfile.VirtualObjects.Any(o => o.SectionIndex == dataSectionIndex &&
                        o.ObjectOffset == (uint)item.TargetOffset.Value &&
                        o.ClassName == item.TargetClassName &&
                        IsPointerArrayTargetClassCompatible(packfile, o.ClassName, targetClassName)))
                        throw new InvalidDataException($"A new {description} entry does not target an existing serialized {targetClassName} object.");
                }

                WriteU32BE(output, absoluteHeaderOffset + 4, (uint)field.Elements.Count);
                if (isHkArray) WriteU32BE(output, absoluteHeaderOffset + 8, newCapacityFlags);
                field.ElementCount = (uint)field.Elements.Count;
                field.CapacityFlags = isHkArray ? (uint?)newCapacityFlags : original.CapacityFlags;
                field.ElementsDecodedCount = field.Elements.Count;
                field.ElementsTruncated = false;
                field.ValueText = $"count {field.Elements.Count}, data offset pending new allocation" +
                    (isHkArray ? $", capacity/flags 0x{newCapacityFlags:X8}" : "");

                if (field.Elements.Count == 0) return;
                allocations.Add(new HkxDataAllocation
                {
                    PointerSourceOffset = pointerSourceOffset,
                    ExpectedTargetOffset = null,
                    AllowCreateLocalFixup = true,
                    Bytes = new byte[checked(field.Elements.Count * pointerSize)],
                    Description = $"generic null {description} reference array at 0x{ownerObjectOffset:X}",
                    ResizedArrayField = field,
                    ResizedArrayCount = field.Elements.Count,
                    ResizedArraySectionIndex = sectionIndex,
                    ResizedArrayCapacityFlags = newCapacityFlags,
                    ResizedArrayOwnerObjectOffset = ownerObjectOffset,
                    ReferenceArrayOriginalWasNull = true,
                    ReferenceArrayOriginalElements = new List<HkxJsonArrayElement>(),
                    ReferenceArrayTargetClassName = targetClassName
                });
                return;
            }

            if (original.TargetOffset.Value <= 0 ||
                original.TargetSectionIndex != dataSectionIndex ||
                field.TargetOffset != original.TargetOffset ||
                field.TargetSectionIndex != original.TargetSectionIndex)
                throw new InvalidDataException($"The source {description} array must have one stable same-section target.");

            var originalBySourceOffset = original.Elements.ToDictionary(e => e.Offset);
            var seenOriginalSlots = new HashSet<int>();
            var seenTargets = new HashSet<int>();
            for (int newIndex = 0; newIndex < field.Elements.Count; newIndex++)
            {
                var item = field.Elements[newIndex];
                if (item == null || item.TargetSectionIndex != dataSectionIndex ||
                    !IsPointerArrayTargetClassCompatible(packfile, item.TargetClassName, targetClassName) ||
                    !item.TargetOffset.HasValue ||
                    item.TargetOffset.Value <= 0 || !seenTargets.Add(item.TargetOffset.Value))
                    throw new InvalidDataException($"A {description} entry must be a unique, non-null reference to an existing {targetClassName} object.");

                bool targetObjectExists = packfile.VirtualObjects.Any(o => o.SectionIndex == dataSectionIndex &&
                    o.ObjectOffset == (uint)item.TargetOffset.Value && o.ClassName == item.TargetClassName &&
                    IsPointerArrayTargetClassCompatible(packfile, o.ClassName, targetClassName));
                if (!targetObjectExists)
                    throw new InvalidDataException($"A {description} entry targets an object not present in the original Havok virtual-object table.");

                if (originalBySourceOffset.TryGetValue(item.Offset, out var oldItem))
                {
                    if (!seenOriginalSlots.Add(item.Offset) || !PointerArrayElementIdentityEqual(item, oldItem))
                        throw new InvalidDataException($"A retained {description} entry changed its original pointer-slot identity.");
                }
                else
                {
                    // New array membership is permitted only for an already serialized object
                    // of the schema-declared/inferred target class. It does NOT create a Havok object.
                    if (item.Offset != -1 || item.Index != newIndex || item.ClassName != null ||
                        (!string.IsNullOrEmpty(item.RawBytesHex) && item.RawBytesHex != "00000000") ||
                        item.Fields == null || item.Fields.Count != 0 ||
                        item.NumericValues == null || item.NumericValues.Count != 0 ||
                        !string.IsNullOrEmpty(item.EnumName) || !string.IsNullOrEmpty(item.EnumValueName))
                        throw new InvalidDataException($"A new {description} membership entry must use offset -1, a zero pointer word, no nested data, and a valid target object.");
                }
            }

            int oldArrayOffset = original.TargetOffset.Value;
            var oldArrayFixups = packfile.GlobalFixups.Where(f => f.SourceSectionIndex == dataSectionIndex &&
                f.SourceOffset >= (uint)oldArrayOffset &&
                f.SourceOffset < (uint)(oldArrayOffset + original.Elements.Count * pointerSize)).ToList();
            if (oldArrayFixups.Count != original.Elements.Count)
                throw new InvalidDataException($"The original {description} array does not have exactly one global fixup per pointer slot.");
            foreach (var oldItem in original.Elements)
            {
                uint expectedSource = checked((uint)(oldArrayOffset + oldItem.Index * pointerSize));
                var matches = oldArrayFixups.Where(f => f.SourceOffset == expectedSource).ToList();
                if (matches.Count != 1 || matches[0].TargetSectionIndex != oldItem.TargetSectionIndex ||
                    matches[0].TargetOffset != (uint)oldItem.TargetOffset.GetValueOrDefault())
                    throw new InvalidDataException($"An original {description} global fixup does not match its decoded target reference.");
            }
            var localFixups = packfile.LocalFixups.Where(f => f.SourceSectionIndex == sectionIndex &&
                f.SourceOffset == (uint)pointerSourceOffset && f.TargetSectionIndex == sectionIndex &&
                f.TargetOffset == (uint)oldArrayOffset).ToList();
            if (localFixups.Count != 1 || packfile.LocalFixups.Count(f => f.SourceSectionIndex == sectionIndex &&
                f.SourceOffset == (uint)pointerSourceOffset) != 1)
                throw new InvalidDataException($"The {description} pointer does not resolve through exactly one matching local fixup.");

            // Pointer slots remain zero placeholders; global fixups define each reference.
            var pointerBytes = new byte[checked(field.Elements.Count * pointerSize)];
            WriteU32BE(output, absoluteHeaderOffset + 4, (uint)field.Elements.Count);
            if (isHkArray) WriteU32BE(output, absoluteHeaderOffset + 8, newCapacityFlags);
            field.ValueText = $"count {field.Elements.Count}, data offset 0x{oldArrayOffset:X}" +
                (isHkArray ? $", capacity/flags 0x{newCapacityFlags:X8}" : "");

            allocations.Add(new HkxDataAllocation
            {
                PointerSourceOffset = pointerSourceOffset,
                ExpectedTargetOffset = oldArrayOffset,
                Bytes = pointerBytes,
                Description = $"{description} reference array at 0x{ownerObjectOffset:X}",
                ResizedArrayField = field,
                ResizedArrayCount = field.Elements.Count,
                ResizedArraySectionIndex = sectionIndex,
                ResizedArrayCapacityFlags = newCapacityFlags,
                ResizedArrayOwnerObjectOffset = ownerObjectOffset,
                ReferenceArrayOriginalTargetOffset = oldArrayOffset,
                ReferenceArrayOriginalElements = original.Elements.Select(ClonePointerArrayElement).ToList(),
                ReferenceArrayTargetClassName = targetClassName
            });
        }

        private static void PatchResizablePrimitiveArray(byte[] output, int absoluteHeaderOffset,
            int sectionIndex, int dataSectionIndex, int pointerSourceOffset,
            HkxJsonDecodedField field, HkxJsonDecodedField original,
            List<HkxDataAllocation> allocations, HkxJsonPackfile packfile, int pointerSize)
        {
            if (packfile == null || sectionIndex != dataSectionIndex ||
                (field.TypeCode != 22 && field.TypeCode != 26))
                throw new NotSupportedException($"Variable-size array '{field.DeclaringClass}.{field.Name}' is not a supported __data__ hkArray/simple-array.");
            if (field.Children.Count != 0 || original.Children.Count != 0 ||
                field.ElementsTruncated || original.ElementsTruncated ||
                original.ElementCount.GetValueOrDefault() != (uint)original.Elements.Count ||
                original.ElementsDecodedCount != original.Elements.Count)
                throw new NotSupportedException($"Array '{field.DeclaringClass}.{field.Name}' is truncated or contains nested structures; it cannot be resized safely.");

            int newCount = field.Elements.Count;
            if (newCount > MaxDecodedArrayElements)
                throw new NotSupportedException($"Array '{field.DeclaringClass}.{field.Name}' exceeds the {MaxDecodedArrayElements}-element semantic preview limit.");
            if (field.ElementCount.HasValue && field.ElementCount.Value != original.ElementCount.GetValueOrDefault() &&
                field.ElementCount.Value != (uint)newCount)
                throw new InvalidDataException($"Array '{field.DeclaringClass}.{field.Name}' has a count field that conflicts with its edited Elements list.");
            if (field.CapacityFlags != original.CapacityFlags)
                throw new InvalidDataException($"Array '{field.DeclaringClass}.{field.Name}' capacity flags are writer-managed and cannot be edited directly.");
            int subtype = field.SubTypeCode;
            string elementClassName = subtype == 25 ? FindArrayElementClassName(packfile, field) : null;
            int stride = subtype == 25
                ? GetPointerFreeStructArrayStride(packfile, elementClassName)
                : (subtype == 24 ? 4 : HavokFieldWidth(subtype, pointerSize));
            bool supportedSubtype = (subtype >= 1 && subtype <= 11) || subtype == 12 || subtype == 13 ||
                subtype == 24 || subtype == 30 || subtype == 31 || (subtype == 25 && stride > 0);
            if (!supportedSubtype || stride <= 0 || stride > 64)
                throw new NotSupportedException($"Array '{field.DeclaringClass}.{field.Name}' subtype {subtype} is not a supported flat primitive/vector or pointer-free fixed-layout struct type.");

            uint originalHeaderCount = ReadU32BE(output, absoluteHeaderOffset + 4);
            uint originalCapacityWord = field.TypeCode == 22 ? ReadU32BE(output, absoluteHeaderOffset + 8) : 0u;
            uint capacityFlags = field.TypeCode == 22
                ? ((originalCapacityWord & 0xC0000000u) | (uint)newCount)
                : 0u;
            int headerSize = field.TypeCode == 26 ? 8 : 12;
            bool targetWasNull = !original.TargetOffset.HasValue || original.TargetOffset.Value == 0;
            if (targetWasNull)
            {
                // A zero-length, fully decoded primitive array can be materialized from a null
                // pointer. This is intentionally limited to a zero pointer slot with no fixup.
                if (original.Elements.Count != 0 || original.ElementCount.GetValueOrDefault() != 0 ||
                    original.ElementsDecodedCount != 0 || original.TargetSectionIndex.HasValue ||
                    field.TargetOffset.HasValue || field.TargetSectionIndex.HasValue || originalHeaderCount != 0 ||
                    (field.TypeCode == 22 && (originalCapacityWord & 0x3FFFFFFFu) != 0) ||
                    ReadU32BE(output, absoluteHeaderOffset) != 0 ||
                    packfile.LocalFixups.Any(f => f.SourceSectionIndex == sectionIndex && f.SourceOffset == (uint)pointerSourceOffset))
                    throw new InvalidDataException($"Null array '{field.DeclaringClass}.{field.Name}' does not have a clean zero-pointer/zero-count baseline.");
                WriteU32BE(output, absoluteHeaderOffset + 4, (uint)newCount);
                if (field.TypeCode == 22) WriteU32BE(output, absoluteHeaderOffset + 8, capacityFlags);
                field.ElementCount = (uint)newCount;
                field.CapacityFlags = field.TypeCode == 22 ? (uint?)capacityFlags : 0u;
                field.ElementsDecodedCount = newCount;
                field.ElementsTruncated = false;
                if (newCount == 0) return;
                var newArrayBytes = BuildArrayReplacementBytes(field, original, subtype, stride,
                    elementClassName, packfile, pointerSize);
                allocations.Add(new HkxDataAllocation
                {
                    PointerSourceOffset = pointerSourceOffset,
                    ExpectedTargetOffset = null,
                    AllowCreateLocalFixup = true,
                    Bytes = newArrayBytes,
                    Description = $"generic null {field.DeclaringClass}.{field.Name} array",
                    ResizedArrayField = field,
                    ResizedArrayCount = newCount,
                    ResizedArraySectionIndex = sectionIndex,
                    ResizedArrayCapacityFlags = capacityFlags
                });
                return;
            }

            if (!field.TargetOffset.HasValue || field.TargetOffset.Value <= 0 ||
                field.TargetSectionIndex != sectionIndex || original.TargetOffset != field.TargetOffset ||
                original.TargetSectionIndex != field.TargetSectionIndex)
                throw new NotSupportedException($"Array '{field.DeclaringClass}.{field.Name}' requires an existing same-section array target.");
            if (originalHeaderCount != (uint)original.Elements.Count)
                throw new InvalidDataException($"Array '{field.DeclaringClass}.{field.Name}' source header count does not match its decoded element count.");

            int existingCount = original.Elements.Count;
            int common = Math.Min(existingCount, newCount);
            for (int i = 0; i < common; i++)
            {
                var a = field.Elements[i]; var b = original.Elements[i];
                if (a.Index != b.Index || a.Offset != b.Offset || a.TargetOffset != b.TargetOffset ||
                    a.TargetSectionIndex != b.TargetSectionIndex || a.TargetClassName != b.TargetClassName ||
                    a.ClassName != b.ClassName || a.EnumName != b.EnumName || a.EnumValueName != b.EnumValueName ||
                    a.RawBytesHex != b.RawBytesHex)
                    throw new InvalidDataException($"Array element identity changed in '{field.DeclaringClass}.{field.Name}' at index {i}.");
                if (subtype == 25)
                {
                    if (a.ClassName != elementClassName || a.Fields.Count != b.Fields.Count ||
                        a.Fields.Count == 0)
                        throw new InvalidDataException($"Struct array element {i} in '{field.DeclaringClass}.{field.Name}' has an incomplete or changed field layout.");
                }
                else if (a.Fields.Count != 0 || b.Fields.Count != 0)
                    throw new InvalidDataException($"Primitive array element {i} in '{field.DeclaringClass}.{field.Name}' unexpectedly contains nested fields.");
            }
            for (int i = existingCount; i < newCount; i++)
            {
                var item = field.Elements[i];
                bool invalidIdentity = item.Index != i || item.Offset != 0 || item.TargetOffset.HasValue ||
                    item.TargetSectionIndex.HasValue || !string.IsNullOrEmpty(item.TargetClassName) ||
                    !string.IsNullOrEmpty(item.EnumName) || !string.IsNullOrEmpty(item.EnumValueName);
                if (subtype == 25)
                {
                    if (invalidIdentity || item.ClassName != elementClassName ||
                        !string.IsNullOrEmpty(item.RawBytesHex) && item.RawBytesHex.Length != stride * 2 ||
                        item.Fields == null || item.Fields.Count == 0)
                        throw new InvalidDataException($"New struct array element {i} in '{field.DeclaringClass}.{field.Name}' must provide the known class and every decoded field, with optional full-size raw bytes.");
                }
                else if (invalidIdentity || !string.IsNullOrEmpty(item.ClassName) ||
                    !string.IsNullOrEmpty(item.RawBytesHex) || item.Fields.Count != 0)
                    throw new InvalidDataException($"New primitive array element {i} in '{field.DeclaringClass}.{field.Name}' contains unsupported identity data.");
            }

            byte[] replacement = BuildArrayReplacementBytes(field, original, subtype, stride,
                elementClassName, packfile, pointerSize);
            WriteU32BE(output, absoluteHeaderOffset + 4, (uint)newCount);
            if (field.TypeCode == 22) WriteU32BE(output, absoluteHeaderOffset + 8, capacityFlags);
            field.ElementCount = (uint)newCount;
            field.CapacityFlags = field.TypeCode == 22 ? (uint?)capacityFlags : 0u;
            field.ElementsDecodedCount = newCount;
            field.ElementsTruncated = false;
            field.ValueText = $"count {newCount}, data offset 0x{field.TargetOffset.Value:X}" +
                (headerSize == 8 ? "" : $", capacity/flags 0x{capacityFlags:X8}");

            if (newCount == 0)
                return; // Keep the original target/fixup allocated but expose an empty array.
            if (replacement.Length == 0)
                throw new InvalidDataException($"Array '{field.DeclaringClass}.{field.Name}' cannot allocate an empty payload for a non-zero count.");

            var fixup = packfile.LocalFixups.FirstOrDefault(f =>
                f.SourceSectionIndex == sectionIndex && f.SourceOffset == (uint)pointerSourceOffset);
            if (fixup == null || fixup.TargetSectionIndex != sectionIndex ||
                fixup.TargetOffset != (uint)original.TargetOffset.Value)
                throw new InvalidDataException($"Array '{field.DeclaringClass}.{field.Name}' does not have exactly the expected existing local fixup.");
            if (packfile.LocalFixups.Count(f => f.SourceSectionIndex == sectionIndex && f.SourceOffset == (uint)pointerSourceOffset) != 1)
                throw new InvalidDataException($"Array '{field.DeclaringClass}.{field.Name}' has duplicate local-fixup sources.");

            allocations.Add(new HkxDataAllocation
            {
                PointerSourceOffset = pointerSourceOffset,
                ExpectedTargetOffset = original.TargetOffset.Value,
                Bytes = replacement,
                Description = $"generic {field.DeclaringClass}.{field.Name} array",
                ResizedArrayField = field,
                ResizedArrayCount = newCount,
                ResizedArraySectionIndex = sectionIndex,
                ResizedArrayCapacityFlags = capacityFlags
            });
        }

        // A deliberately conservative extension of the generic array writer:
        // fixed-layout struct arrays are writable only when every member is a scalar,
        // enum, VECTOR4 or quaternion. Pointer-bearing/nested/variable members remain blocked.
        private static string FindArrayElementClassName(HkxJsonPackfile packfile, HkxJsonDecodedField field)
        {
            if (packfile?.ClassSchemas == null || field == null) return null;
            foreach (var schema in packfile.ClassSchemas)
            {
                if (schema?.Members == null || !string.Equals(schema.Name, field.DeclaringClass, StringComparison.Ordinal)) continue;
                var member = schema.Members.FirstOrDefault(m =>
                    m.Name == field.Name && m.Offset == field.Offset && m.TypeCode == field.TypeCode &&
                    m.SubTypeCode == field.SubTypeCode);
                if (member != null && !string.IsNullOrWhiteSpace(member.ClassReferenceName))
                    return member.ClassReferenceName;
            }
            return field.Elements?.FirstOrDefault(e => !string.IsNullOrWhiteSpace(e.ClassName))?.ClassName;
        }

        private static int GetPointerFreeStructArrayStride(HkxJsonPackfile packfile, string className)
        {
            if (packfile?.ClassSchemas == null || string.IsNullOrWhiteSpace(className)) return 0;
            var schemas = packfile.ClassSchemas
                .Where(s => s != null && !string.IsNullOrWhiteSpace(s.Name))
                .GroupBy(s => s.Name, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            if (!schemas.TryGetValue(className, out var rootSchema)) return 0;
            int stride = GetSchemaSize(rootSchema);
            if (stride <= 0 || stride > 64) return 0;
            var members = GetSchemasForObject(className, schemas).SelectMany(s => s.Members ?? new List<HkxJsonClassMemberSchema>()).ToList();
            if (members.Count == 0) return 0;
            foreach (var member in members)
            {
                if (member == null || member.CArraySize != 0) return 0;
                int valueType = member.TypeCode == 24 ? member.SubTypeCode : member.TypeCode;
                if (!((valueType >= 1 && valueType <= 13))) return 0;
                int width = HavokFieldWidth(valueType, 4);
                if (width <= 0 || member.Offset < 0 || member.Offset + width > stride) return 0;
                if (member.TypeCode == 25 || member.TypeCode == 22 || member.TypeCode == 26 ||
                    member.TypeCode == 29 || member.TypeCode == 20 || member.TypeCode == 21) return 0;
            }
            return stride;
        }

        private static byte[] BuildArrayReplacementBytes(HkxJsonDecodedField field,
            HkxJsonDecodedField original, int subtype, int stride, string elementClassName,
            HkxJsonPackfile packfile, int pointerSize)
        {
            if (subtype != 25) return BuildPrimitiveArrayBytes(field, subtype, stride, pointerSize);
            return BuildPointerFreeStructArrayBytes(field, original, stride, elementClassName, packfile, pointerSize);
        }

        private static byte[] BuildPointerFreeStructArrayBytes(HkxJsonDecodedField field,
            HkxJsonDecodedField original, int stride, string elementClassName,
            HkxJsonPackfile packfile, int pointerSize)
        {
            var schemas = packfile.ClassSchemas
                .Where(s => s != null && !string.IsNullOrWhiteSpace(s.Name))
                .GroupBy(s => s.Name, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
            var layout = GetSchemasForObject(elementClassName, schemas)
                .SelectMany(s => (s.Members ?? new List<HkxJsonClassMemberSchema>())
                    .Select(m => new { Schema = s, Member = m }))
                .ToList();
            if (layout.Count == 0)
                throw new NotSupportedException($"Struct array element class '{elementClassName}' has no usable member layout.");

            var bytes = new byte[checked(field.Elements.Count * stride)];
            for (int i = 0; i < field.Elements.Count; i++)
            {
                var item = field.Elements[i];
                var oldItem = i < original.Elements.Count ? original.Elements[i] : null;
                int itemAt = i * stride;
                if (oldItem != null)
                {
                    if (string.IsNullOrWhiteSpace(oldItem.RawBytesHex) || oldItem.RawBytesHex.Length != stride * 2)
                        throw new NotSupportedException($"Existing '{elementClassName}' element {i} does not expose its complete {stride}-byte raw record.");
                    byte[] raw = Convert.FromHexString(oldItem.RawBytesHex);
                    Buffer.BlockCopy(raw, 0, bytes, itemAt, stride);
                }
                else if (!string.IsNullOrWhiteSpace(item.RawBytesHex))
                {
                    byte[] raw = Convert.FromHexString(item.RawBytesHex);
                    if (raw.Length != stride)
                        throw new InvalidDataException($"New '{elementClassName}' element {i} rawBytesHex must be exactly {stride} bytes.");
                    Buffer.BlockCopy(raw, 0, bytes, itemAt, stride);
                }

                if (item.ClassName != elementClassName || item.Fields == null || item.Fields.Count != layout.Count)
                    throw new InvalidDataException($"Struct array element {i} in '{field.DeclaringClass}.{field.Name}' must contain all {layout.Count} fields of '{elementClassName}'.");

                foreach (var entry in layout)
                {
                    var member = entry.Member;
                    var current = item.Fields.FirstOrDefault(f =>
                        f.Name == member.Name && f.DeclaringClass == entry.Schema.Name && f.Offset == member.Offset);
                    if (current == null)
                        throw new InvalidDataException($"Struct array element {i} is missing {entry.Schema.Name}.{member.Name}.");
                    var previous = oldItem?.Fields.FirstOrDefault(f =>
                        f.Name == member.Name && f.DeclaringClass == entry.Schema.Name && f.Offset == member.Offset);
                    if (oldItem != null)
                    {
                        if (previous == null || current.TypeCode != previous.TypeCode ||
                            current.SubTypeCode != previous.SubTypeCode || current.Type != previous.Type ||
                            current.SubType != previous.SubType || current.RawBytesHex != previous.RawBytesHex ||
                            current.Name != previous.Name || current.DeclaringClass != previous.DeclaringClass)
                            throw new InvalidDataException($"Existing struct array field identity changed for {entry.Schema.Name}.{member.Name}.");
                    }
                    if (current.TypeCode != member.TypeCode || current.SubTypeCode != member.SubTypeCode)
                        throw new InvalidDataException($"Struct array field type does not match the registry for {entry.Schema.Name}.{member.Name}.");

                    int valueType = member.TypeCode == 24 ? member.SubTypeCode : member.TypeCode;
                    int width = HavokFieldWidth(valueType, pointerSize);
                    if (member.Offset < 0 || width <= 0 || member.Offset + width > stride)
                        throw new NotSupportedException($"Struct array member {entry.Schema.Name}.{member.Name} is outside its fixed record.");

                    if (valueType == 12 || valueType == 13)
                    {
                        if (current.NumericValues == null || current.NumericValues.Count != 4)
                            throw new InvalidDataException($"Struct array vector {entry.Schema.Name}.{member.Name} requires four numericValues.");
                        string canonical = FormatVectorText(current.NumericValues);
                        if (!string.IsNullOrEmpty(current.ValueText) && current.ValueText != canonical)
                            throw new InvalidDataException($"Struct array vector {entry.Schema.Name}.{member.Name} has conflicting valueText and numericValues.");
                        for (int k = 0; k < 4; k++)
                            WriteF32BE(bytes, itemAt + member.Offset + k * 4, current.NumericValues[k]);
                        current.ValueText = canonical;
                    }
                    else
                    {
                        if (current.NumericValues != null && current.NumericValues.Count != 0)
                            throw new InvalidDataException($"Scalar struct array field {entry.Schema.Name}.{member.Name} cannot contain numericValues.");
                        PatchPrimitiveText(bytes, itemAt + member.Offset, valueType, current.ValueText, pointerSize);
                    }
                }
            }
            return bytes;
        }

        private static byte[] BuildPrimitiveArrayBytes(HkxJsonDecodedField field, int subtype, int stride, int pointerSize)
        {
            var bytes = new byte[checked(field.Elements.Count * stride)];
            for (int i = 0; i < field.Elements.Count; i++)
            {
                var item = field.Elements[i];
                int at = i * stride;
                if (subtype == 12 || subtype == 13)
                {
                    if (item.NumericValues == null || item.NumericValues.Count != 4)
                        throw new InvalidDataException($"Vector array element {i} in '{field.DeclaringClass}.{field.Name}' must contain four numericValues.");
                    string canonicalText = FormatVectorText(item.NumericValues);
                    if (!string.IsNullOrEmpty(item.ValueText) && item.ValueText != canonicalText)
                        throw new InvalidDataException($"Vector array element {i} in '{field.DeclaringClass}.{field.Name}' has conflicting numericValues and valueText edits.");
                    for (int k = 0; k < 4; k++) WriteF32BE(bytes, at + k * 4, item.NumericValues[k]);
                    item.ValueText = canonicalText;
                }
                else
                {
                    if (item.NumericValues != null && item.NumericValues.Count != 0)
                        throw new InvalidDataException($"Scalar array element {i} in '{field.DeclaringClass}.{field.Name}' cannot contain numericValues.");
                    int primitiveType = subtype == 24 ? 7 : subtype;
                    PatchPrimitiveText(bytes, at, primitiveType, item.ValueText, pointerSize);
                }
            }
            return bytes;
        }

        private static string FormatVectorText(IList<double> values) =>
            "[" + string.Join(", ", values.Select(v => v.ToString("R", CultureInfo.InvariantCulture))) + "]";

        private static bool IsOnlyListShapeMetadataEdit(IList<HkxJsonDecodedField> current,
            IList<HkxJsonDecodedField> original)
        {
            if (current == null || original == null || current.Count != original.Count) return false;
            bool foundChildInfo = false;
            bool changed = false;
            bool enabledChildrenChanged = false;
            int childCount = -1;
            for (int i = 0; i < current.Count; i++)
            {
                var a = current[i]; var b = original[i];
                if (a.Name == "enabledChildren" && a.TypeCode == 8)
                {
                    if (!DecodedFieldStorageIdentityEqual(a, b, compareValueText: false) ||
                        a.Children.Count != 0 || a.Elements.Count != 0 ||
                        !DoublesEqual(a.NumericValues, b.NumericValues)) return false;
                    if (a.ValueText != b.ValueText)
                    {
                        enabledChildrenChanged = true;
                        changed = true;
                    }
                    continue;
                }
                if (a.Name != "childInfo" || a.TypeCode != 22 || a.SubTypeCode != 25)
                {
                    if (!DecodedFieldValuesEqual(new[] { a }, new[] { b })) return false;
                    continue;
                }
                foundChildInfo = true;
                if (a.Elements == null || b.Elements == null ||
                    !DecodedFieldStorageIdentityEqual(a, b, compareValueText: true) ||
                    a.Elements.Count != b.Elements.Count || a.ElementsTruncated || b.ElementsTruncated ||
                    a.ElementCount.GetValueOrDefault() != (uint)a.Elements.Count ||
                    b.ElementCount.GetValueOrDefault() != (uint)b.Elements.Count)
                    return false;
                childCount = a.Elements.Count;
                for (int k = 0; k < a.Elements.Count; k++)
                {
                    var x = a.Elements[k]; var y = b.Elements[k];
                    if (x.Index != y.Index || x.Offset != y.Offset || x.ClassName != y.ClassName ||
                        x.ValueText != y.ValueText || x.EnumName != y.EnumName || x.EnumValueName != y.EnumValueName ||
                        x.RawBytesHex != y.RawBytesHex || x.TargetSectionIndex != y.TargetSectionIndex ||
                        x.TargetOffset != y.TargetOffset || x.TargetClassName != y.TargetClassName ||
                        !DoublesEqual(x.NumericValues, y.NumericValues) || x.Fields.Count != y.Fields.Count)
                        return false;
                    for (int m = 0; m < x.Fields.Count; m++)
                    {
                        var f = x.Fields[m]; var old = y.Fields[m];
                        bool writable = (f.Name == "collisionFilterInfo" || f.Name == "shapeSize" || f.Name == "numChildShapes") &&
                            (f.TypeCode == 7 || f.TypeCode == 8);
                        if (writable)
                        {
                            if (!DecodedFieldStorageIdentityEqual(f, old, compareValueText: false) ||
                                f.Children.Count != 0 || f.Elements.Count != 0 || !DoublesEqual(f.NumericValues, old.NumericValues))
                                return false;
                            if (f.ValueText != old.ValueText) changed = true;
                        }
                        else if (!DecodedFieldValuesEqual(new[] { f }, new[] { old })) return false;
                    }
                }
            }
            // The PS3/Home registry exposes one UINT32 enabledChildren word. Do not treat it
            // as a bitset for lists whose child count exceeds its 32 addressable bits.
            if (enabledChildrenChanged && childCount > 32) return false;
            return foundChildInfo && changed;
        }

        private static bool DecodedFieldStorageIdentityEqual(HkxJsonDecodedField a, HkxJsonDecodedField b,
            bool compareValueText)
        {
            return a != null && b != null && a.Children != null && b.Children != null &&
                a.Elements != null && b.Elements != null &&
                a.Name == b.Name && a.DeclaringClass == b.DeclaringClass &&
                a.Offset == b.Offset && a.TypeCode == b.TypeCode && a.SubTypeCode == b.SubTypeCode &&
                a.Type == b.Type && a.SubType == b.SubType && (!compareValueText || a.ValueText == b.ValueText) &&
                a.EnumName == b.EnumName && a.EnumValueName == b.EnumValueName && a.RawBytesHex == b.RawBytesHex &&
                a.TargetSectionIndex == b.TargetSectionIndex && a.TargetOffset == b.TargetOffset &&
                a.TargetClassName == b.TargetClassName && a.ElementCount == b.ElementCount &&
                a.CapacityFlags == b.CapacityFlags && a.ElementsDecodedCount == b.ElementsDecodedCount &&
                a.ElementsTruncated == b.ElementsTruncated && a.Children.Count == b.Children.Count &&
                a.Elements.Count == b.Elements.Count;
        }

        private static List<double> ParseVectorText(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) throw new InvalidDataException("Vector text is empty.");
            var parts = text.Trim().TrimStart('[').TrimEnd(']').Split(',');
            var values = new List<double>();
            foreach (var part in parts)
            {
                if (!double.TryParse(part.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double value))
                    throw new InvalidDataException("Vector text contains an invalid number.");
                values.Add(value);
            }
            return values;
        }

        private static void PatchPrimitiveText(byte[] output, int at, int typeCode, string text, int pointerSize)
        {
            switch (typeCode)
            {
                case 1:
                    if (bool.TryParse(text, out bool boolean)) output[at] = boolean ? (byte)1 : (byte)0;
                    else throw new InvalidDataException("Boolean Havok field must be true or false.");
                    break;
                case 2:
                case 3:
                    if (!sbyte.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out sbyte sb)) throw new InvalidDataException("Invalid signed 8-bit Havok value.");
                    output[at] = unchecked((byte)sb); break;
                case 4:
                    if (!byte.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out byte ub)) throw new InvalidDataException("Invalid unsigned 8-bit Havok value.");
                    output[at] = ub; break;
                case 5:
                    if (!short.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out short sh)) throw new InvalidDataException("Invalid signed 16-bit Havok value.");
                    WriteU16BE(output, at, unchecked((ushort)sh)); break;
                case 6:
                    if (!ushort.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out ushort ush)) throw new InvalidDataException("Invalid unsigned 16-bit Havok value.");
                    WriteU16BE(output, at, ush); break;
                case 7:
                    if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int si)) throw new InvalidDataException("Invalid signed 32-bit Havok value.");
                    WriteI32BE(output, at, si); break;
                case 8:
                case 31:
                    if (!uint.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out uint ui)) throw new InvalidDataException("Invalid unsigned 32-bit Havok value.");
                    WriteU32BE(output, at, ui); break;
                case 9:
                    if (!long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out long sl)) throw new InvalidDataException("Invalid signed 64-bit Havok value.");
                    WriteU64BE(output, at, unchecked((ulong)sl)); break;
                case 10:
                    if (!ulong.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong ul)) throw new InvalidDataException("Invalid unsigned 64-bit Havok value.");
                    WriteU64BE(output, at, ul); break;
                case 30:
                    if (pointerSize == 8)
                    {
                        if (!ulong.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong native64)) throw new InvalidDataException("Invalid Havok ULONG value.");
                        WriteU64BE(output, at, native64);
                    }
                    else
                    {
                        if (!uint.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out uint native32)) throw new InvalidDataException("Invalid Havok ULONG value.");
                        WriteU32BE(output, at, native32);
                    }
                    break;
                case 11:
                    if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double real)) throw new InvalidDataException("Invalid Havok REAL value.");
                    WriteF32BE(output, at, real); break;
                default:
                    throw new InvalidDataException($"Havok type code {typeCode} is not a fixed-size scalar. Pointer, string, struct and variable-array edits are restricted.");
            }
        }

        private static void ValidateRebuiltGeometry(HkxCollisionDocument edited, HkxCollisionDocument baseline, byte[] output)
        {
            var packfile = HkxPackfile.Read(output);
            if (packfile.LittleEndian) return; // Structural round-trip is still verified; this reader's geometry layer is PS3 big-endian.
            // The low-level collision reader enumerates all virtual hkpRigidBody records,
            // including objects that are no longer members of the edited physics system. Filter
            // its result by the rebuilt hkpPhysicsSystem.rigidBodies references before comparing.
            var representedLeafKeys = (edited.Bodies ?? new List<HkxJsonBody>())
                .Select(b => (b.HavokBodyOffset, b.HavokShapeOffset, ChildPath: b.ChildPath ?? ""))
                .ToHashSet();
            var decoded = HkxReader.Read(output)
                .Where(b => representedLeafKeys.Contains((b.HavokBodyOffset, b.HavokShapeOffset, ChildPath: b.ChildPath ?? "")))
                .ToList();
            if (decoded.Count != edited.Bodies.Count)
                throw new InvalidDataException($"Rebuilt HKX decoded {decoded.Count} retained collision leaves, expected {edited.Bodies.Count}.");
            var expectedByIndex = edited.Bodies.ToDictionary(b => b.Index);
            foreach (var actual in decoded)
            {
                var expected = expectedByIndex.Values.FirstOrDefault(b => b.HavokBodyOffset == actual.HavokBodyOffset &&
                    b.HavokShapeOffset == actual.HavokShapeOffset && b.ChildPath == actual.ChildPath);
                if (expected == null || actual.Kind != expected.Kind || actual.LocalVerts.Length != expected.LocalVertices.Count ||
                    !string.Equals(actual.ShapeType ?? "", expected.Shape?.Type ?? "", StringComparison.Ordinal))
                    throw new InvalidDataException("Rebuilt HKX collision topology did not match the JSON body records.");
                if (!string.Equals(actual.Name ?? "", expected.Name ?? "", StringComparison.Ordinal))
                    throw new InvalidDataException($"Rebuilt HKX body name did not read back for '{expected.Name}'.");
                for (int i = 0; i < actual.LocalVerts.Length; i++)
                    if (!VecEqual(actual.LocalVerts[i].X, actual.LocalVerts[i].Y, actual.LocalVerts[i].Z, expected.LocalVertices[i], 2e-4))
                        throw new InvalidDataException($"Rebuilt HKX vertex read-back mismatch in body '{expected.Name}', vertex {i}.");
                if (expected.Transform?.Translation != null &&
                    !VecEqual(actual.Translation.X, actual.Translation.Y, actual.Translation.Z, expected.Transform.Translation, 2e-4))
                    throw new InvalidDataException($"Rebuilt HKX transform read-back mismatch in body '{expected.Name}'.");
                if (expected.Transform?.RotationMatrixRowMajor != null &&
                    !DoublesEqual(actual.RotationMatrix, expected.Transform.RotationMatrixRowMajor, 2e-4))
                    throw new InvalidDataException($"Rebuilt HKX rotation matrix read-back mismatch in body '{expected.Name}'.");
                if (actual.LocalPlanes.Length != expected.LocalPlanes.Count)
                    throw new InvalidDataException($"Rebuilt HKX plane count mismatch in body '{expected.Name}'.");
                for (int i = 0; i < actual.LocalPlanes.Length; i++)
                {
                    var p = actual.LocalPlanes[i]; var e = expected.LocalPlanes[i];
                    if (!VecEqual(p.n.X, p.n.Y, p.n.Z, e.Normal, 2e-4) || !DoubleEqual(p.d, e.Distance, 2e-4))
                        throw new InvalidDataException($"Rebuilt HKX convex plane mismatch in body '{expected.Name}', plane {i}.");
                }
                var originalBody = baseline.Bodies.FirstOrDefault(b => b.Index == expected.Index);
                bool rigidWasEdited = originalBody != null &&
                    (!RigidBodyEqual(expected.RigidBody, originalBody.RigidBody) ||
                     !TransformEqual(expected.Transform, originalBody.Transform));
                if (rigidWasEdited && !RigidBodyMatches(actual.RigidBody, expected.RigidBody))
                    throw new InvalidDataException($"Rebuilt HKX rigid-body fields did not verify for '{expected.Name}'.");
                if (expected.Kind == "convex" && expected.Shape?.Type == "hkpBoxShape")
                {
                    if (!VecEqual(actual.BoxHalfExtents.X, actual.BoxHalfExtents.Y, actual.BoxHalfExtents.Z,
                            expected.Shape.BoxHalfExtents, 2e-4))
                        throw new InvalidDataException($"Rebuilt HKX box half-extents did not verify for '{expected.Name}'.");
                }
                if (expected.Kind == "sphere" && expected.Shape?.Type == "hkpSphereShape" &&
                    !DoubleEqual(actual.SphereRadius, expected.Shape.SphereRadius ?? 0, 2e-4))
                    throw new InvalidDataException($"Rebuilt HKX sphere radius did not verify for '{expected.Name}'.");
                if (expected.Kind == "plane" && expected.Shape?.Type == "hkpPlaneShape")
                {
                    if (!VecEqual(actual.PlaneNormal.X, actual.PlaneNormal.Y, actual.PlaneNormal.Z, expected.Shape.PlaneNormal, 2e-4) ||
                        !DoubleEqual(actual.PlaneDistance, expected.Shape.PlaneDistance ?? 0, 2e-4) ||
                        !VecEqual(actual.PlaneAabbCenter.X, actual.PlaneAabbCenter.Y, actual.PlaneAabbCenter.Z, expected.Shape.PlaneAabbCenter, 2e-4) ||
                        !VecEqual(actual.PlaneAabbHalfExtents.X, actual.PlaneAabbHalfExtents.Y, actual.PlaneAabbHalfExtents.Z, expected.Shape.PlaneAabbHalfExtents, 2e-4))
                        throw new InvalidDataException($"Rebuilt HKX plane equation/AABB did not verify for '{expected.Name}'.");
                }
                if (expected.Kind == "multiSphere" && expected.Shape?.Type == "hkpMultiSphereShape")
                {
                    var expectedSpheres = expected.Shape.MultiSpheres ?? new List<HkxJsonMultiSphereComponent>();
                    if (actual.MultiSphereComponents.Length != expectedSpheres.Count)
                        throw new InvalidDataException($"Rebuilt HKX multi-sphere count did not verify for '{expected.Name}'.");
                    for (int sphereIndex = 0; sphereIndex < expectedSpheres.Count; sphereIndex++)
                    {
                        var actualSphere = actual.MultiSphereComponents[sphereIndex];
                        var expectedSphere = expectedSpheres[sphereIndex];
                        if (expectedSphere?.Center == null ||
                            !VecEqual(actualSphere.Center.X, actualSphere.Center.Y, actualSphere.Center.Z, expectedSphere.Center, 2e-4) ||
                            !DoubleEqual(actualSphere.Radius, expectedSphere.Radius, 2e-4))
                            throw new InvalidDataException($"Rebuilt HKX multi-sphere record read-back mismatch for '{expected.Name}', sphere {sphereIndex}.");
                    }
                }
                if (expected.Kind == "cylinder" && expected.Shape?.Type == "hkpCylinderShape")
                {
                    if (!DoubleEqual(actual.CylinderConvexRadius, expected.Shape.CylinderConvexRadius ?? 0, 2e-4) ||
                        !DoubleEqual(actual.CylinderRadius, expected.Shape.CylinderRadius ?? 0, 2e-4) ||
                        !DoubleEqual(actual.CylinderBaseRadiusFactorForHeightFieldCollisions, expected.Shape.CylinderBaseRadiusFactorForHeightFieldCollisions ?? 0, 2e-4) ||
                        !VecEqual(actual.CylinderVertexA.X, actual.CylinderVertexA.Y, actual.CylinderVertexA.Z, expected.Shape.CylinderVertexA, 2e-4) ||
                        !VecEqual(actual.CylinderVertexB.X, actual.CylinderVertexB.Y, actual.CylinderVertexB.Z, expected.Shape.CylinderVertexB, 2e-4) ||
                        !VecEqual(actual.CylinderPerpendicular1.X, actual.CylinderPerpendicular1.Y, actual.CylinderPerpendicular1.Z, expected.Shape.CylinderPerpendicular1, 2e-4) ||
                        !VecEqual(actual.CylinderPerpendicular2.X, actual.CylinderPerpendicular2.Y, actual.CylinderPerpendicular2.Z, expected.Shape.CylinderPerpendicular2, 2e-4))
                        throw new InvalidDataException($"Rebuilt HKX cylinder parameters did not verify for '{expected.Name}'.");
                }
                if (expected.Kind == "capsule" && expected.Shape?.Type == "hkpCapsuleShape")
                {
                    if (!DoubleEqual(actual.CapsuleRadius, expected.Shape.CapsuleRadius ?? 0, 2e-4) ||
                        !VecEqual(actual.CapsuleVertexA.X, actual.CapsuleVertexA.Y, actual.CapsuleVertexA.Z, expected.Shape.CapsuleVertexA, 2e-4) ||
                        !VecEqual(actual.CapsuleVertexB.X, actual.CapsuleVertexB.Y, actual.CapsuleVertexB.Z, expected.Shape.CapsuleVertexB, 2e-4))
                        throw new InvalidDataException($"Rebuilt HKX capsule radius/endpoints did not verify for '{expected.Name}'.");
                }
                if (expected.Kind == "triangle" && expected.Shape?.Type == "hkpTriangleShape")
                {
                    if (!DoubleEqual(actual.TriangleRadius, expected.Shape.TriangleRadius ?? 0, 2e-4) ||
                        !VecEqual(actual.TriangleVertexA.X, actual.TriangleVertexA.Y, actual.TriangleVertexA.Z, expected.Shape.TriangleVertexA, 2e-4) ||
                        !VecEqual(actual.TriangleVertexB.X, actual.TriangleVertexB.Y, actual.TriangleVertexB.Z, expected.Shape.TriangleVertexB, 2e-4) ||
                        !VecEqual(actual.TriangleVertexC.X, actual.TriangleVertexC.Y, actual.TriangleVertexC.Z, expected.Shape.TriangleVertexC, 2e-4) ||
                        actual.TriangleWeldingInfo != expected.Shape.TriangleWeldingInfo ||
                        actual.TriangleWeldingType != expected.Shape.TriangleWeldingType ||
                        actual.TriangleIsExtruded != (expected.Shape.TriangleIsExtruded ?? 0) ||
                        !VecEqual(actual.TriangleExtrusion.X, actual.TriangleExtrusion.Y, actual.TriangleExtrusion.Z, expected.Shape.TriangleExtrusion, 2e-4))
                        throw new InvalidDataException($"Rebuilt HKX triangle fields did not verify for '{expected.Name}'.");
                }
                if (expected.Kind == "convex" && expected.Shape != null && expected.Shape.Type != "hkpBoxShape")
                {
                    if (actual.ShapeVertexBlockCount != expected.Shape.VertexBlockCount ||
                        actual.ShapeVertexCapacityFlags != expected.Shape.VertexCapacityFlags ||
                        actual.ShapeVertexCount != expected.Shape.VertexCount ||
                        actual.ShapePlaneCount != expected.Shape.PlaneCount ||
                        actual.ShapePlaneCapacityFlags != expected.Shape.PlaneCapacityFlags)
                        throw new InvalidDataException($"Rebuilt HKX convex array counts/capacities did not verify for '{expected.Name}'.");

                    int dataIndex = packfile.Sections.FindIndex(s => s.Tag == "__data__");
                    if (dataIndex < 0) throw new InvalidDataException("Rebuilt HKX has no __data__ section.");
                    int payloadEnd = packfile.Sections[dataIndex].LocalFixupsOffset;
                    long vertexEnd = (long)actual.HavokVerticesDataOffset + actual.ShapeVertexBlockCount * 48L;
                    long planeEnd = (long)actual.HavokPlanesDataOffset + actual.ShapePlaneCount * 16L;
                    if (actual.HavokVerticesDataOffset < 0 || actual.HavokPlanesDataOffset < 0 ||
                        (actual.HavokVerticesDataOffset & 15) != 0 || (actual.HavokPlanesDataOffset & 15) != 0 ||
                        vertexEnd > payloadEnd || planeEnd > payloadEnd)
                        throw new InvalidDataException($"Rebuilt HKX convex arrays are not aligned or extend beyond the __data__ payload for '{expected.Name}'.");

                    if (!DoubleEqual(actual.ShapeConvexRadius, expected.Shape.ConvexRadius ?? 0, 2e-4) ||
                        !VecEqual(actual.ShapeLocalAabbHalfExtents.X, actual.ShapeLocalAabbHalfExtents.Y, actual.ShapeLocalAabbHalfExtents.Z, expected.Shape.LocalAabbHalfExtents, 2e-4) ||
                        !VecEqual(actual.ShapeLocalAabbCenter.X, actual.ShapeLocalAabbCenter.Y, actual.ShapeLocalAabbCenter.Z, expected.Shape.LocalAabbCenter, 2e-4))
                        throw new InvalidDataException($"Rebuilt HKX convex shape bounds/radius did not verify for '{expected.Name}'.");
                }
                if (expected.Kind == "mesh")
                {
                    if (actual.Tris.Length != expected.Triangles.Count ||
                        actual.MeshVertexCount != (uint)expected.LocalVertices.Count ||
                        actual.MeshTriangleCount != (uint)expected.Triangles.Count ||
                        actual.MeshMaterialIndexCount != (uint)(expected.MeshMaterialIndices?.Count ?? 0))
                        throw new InvalidDataException($"Rebuilt HKX mesh array counts mismatch in body '{expected.Name}'.");
                    if (expected.Shape == null || expected.Shape.MeshVertexCount != (uint)expected.LocalVertices.Count ||
                        expected.Shape.MeshTriangleCount != (uint)expected.Triangles.Count ||
                        expected.Shape.MeshMaterialIndexCount != (uint)(expected.MeshMaterialIndices?.Count ?? 0))
                        throw new InvalidDataException($"Mesh shape count metadata does not match the edited arrays in body '{expected.Name}'.");

                    int dataIndex = packfile.Sections.FindIndex(s => s.Tag == "__data__");
                    if (dataIndex < 0) throw new InvalidDataException("Rebuilt HKX has no __data__ section.");
                    int payloadEnd = packfile.Sections[dataIndex].LocalFixupsOffset;
                    long vertexEnd = (long)actual.HavokMeshVerticesDataOffset + actual.MeshVertexCount * 16L;
                    long triangleEnd = (long)actual.HavokMeshTrianglesDataOffset + actual.MeshTriangleCount * 16L;
                    long materialEnd = (long)actual.HavokMeshMaterialIndicesDataOffset + actual.MeshMaterialIndexCount;
                    if (actual.HavokMeshVerticesDataOffset < 0 || actual.HavokMeshTrianglesDataOffset < 0 ||
                        (actual.HavokMeshVerticesDataOffset & 15) != 0 || (actual.HavokMeshTrianglesDataOffset & 15) != 0 ||
                        vertexEnd > payloadEnd || triangleEnd > payloadEnd ||
                        (actual.MeshMaterialIndexCount > 0 && (actual.HavokMeshMaterialIndicesDataOffset <= 0 ||
                            materialEnd > payloadEnd)))
                        throw new InvalidDataException($"Rebuilt HKX mesh arrays are not aligned or extend beyond the __data__ payload for '{expected.Name}'.");

                    for (int i = 0; i < actual.Tris.Length; i++)
                    {
                        var tri = actual.Tris[i]; var exp = expected.Triangles[i];
                        if (exp == null || exp.Length < 3 || tri.Item1 != exp[0] || tri.Item2 != exp[1] || tri.Item3 != exp[2])
                            throw new InvalidDataException($"Rebuilt HKX triangle mismatch in body '{expected.Name}', triangle {i}.");
                        if (i >= expected.MeshTriangleTrailingData.Count ||
                            actual.MeshTriangleTrailingData[i] != expected.MeshTriangleTrailingData[i])
                            throw new InvalidDataException($"Rebuilt HKX triangle welding metadata mismatch in body '{expected.Name}', triangle {i}.");
                    }
                    if (!DoublesEqual(actual.MeshVertexW, expected.MeshVertexW, 2e-4))
                        throw new InvalidDataException($"Rebuilt HKX mesh vertex W values did not verify for '{expected.Name}'.");
                    if (!actual.MeshMaterialIndices.Select(value => (int)value).SequenceEqual(expected.MeshMaterialIndices ?? new List<int>()))
                        throw new InvalidDataException($"Rebuilt HKX mesh material indices did not verify for '{expected.Name}'.");

                    if (expected.HavokMoppCodeOffset > 0)
                    {
                        byte[] expectedMopp = string.IsNullOrEmpty(expected.MoppCodeBytesHex)
                            ? Array.Empty<byte>() : Convert.FromHexString(expected.MoppCodeBytesHex);
                        long moppEnd = (long)actual.HavokMoppCodeDataOffset + actual.HavokMoppCodeByteLength;
                        if (actual.HavokMoppCodeOffset != expected.HavokMoppCodeOffset ||
                            actual.HavokMoppCodeByteLength != expectedMopp.Length ||
                            actual.MoppCodeBytes == null || !actual.MoppCodeBytes.SequenceEqual(expectedMopp) ||
                            actual.HavokMoppCodeDataOffset <= 0 || (actual.HavokMoppCodeDataOffset & 15) != 0 ||
                            moppEnd > payloadEnd ||
                            !DoublesEqual(actual.MoppCodeHeaderValues, expected.MoppCodeHeaderValues, 2e-4))
                            throw new InvalidDataException($"Rebuilt HKX MOPP code/header/fixup did not verify for '{expected.Name}'.");
                    }
                }
                if (actual.ShapeChain.Count != (expected.ShapeChain?.Count ?? 0))
                    throw new InvalidDataException($"Rebuilt HKX shape-chain length mismatch in body '{expected.Name}'.");
                for (int i = 0; i < actual.ShapeChain.Count; i++)
                {
                    var a = actual.ShapeChain[i]; var e = expected.ShapeChain[i];
                    if (a.ClassName != e.ClassName || a.ObjectOffset != e.ObjectOffset ||
                        a.ChildIndex != e.ChildIndex || !VectorEqual(new HkxJsonVector3(a.Translation.X, a.Translation.Y, a.Translation.Z), e.Translation, 2e-4) ||
                        !DoublesEqual(a.TransformComponents, e.TransformComponents, 2e-4))
                        throw new InvalidDataException($"Rebuilt HKX wrapper transform/list metadata mismatch in body '{expected.Name}'.");
                }
            }
        }

        private static bool RigidBodyMatches(HkxRigidBodyProperties actual, HkxJsonRigidBodyProperties expected)
        {
            if (actual == null || expected == null) return actual == null && expected == null;
            return DoubleEqual(actual.AllowedPenetrationDepth, expected.AllowedPenetrationDepth, 2e-4) &&
                actual.MaterialResponseType == expected.MaterialResponseType &&
                DoubleEqual(actual.Friction, expected.Friction, 2e-4) &&
                DoubleEqual(actual.Restitution, expected.Restitution, 2e-4) &&
                actual.CollidableFlags0x28 == expected.CollidableFlags0x28 &&
                actual.CollidableFlags0x30 == expected.CollidableFlags0x30 &&
                actual.BroadPhaseHandle == expected.BroadPhaseHandle &&
                DoubleEqual(actual.ObjectRadius, expected.ObjectRadius, 2e-4) &&
                DoubleEqual(actual.MotionProperty, expected.MotionProperty, 2e-4) &&
                actual.MotionTypeQualityFlags == expected.MotionTypeQualityFlags &&
                DoubleEqual(actual.TranslationW, expected.TranslationW, 2e-4) &&
                DoublesEqual(actual.RotationColumn0, expected.RotationColumn0, 2e-4) &&
                DoublesEqual(actual.RotationColumn1, expected.RotationColumn1, 2e-4) &&
                DoublesEqual(actual.RotationColumn2, expected.RotationColumn2, 2e-4) &&
                DoublesEqual(actual.SweptTransformCenter0, expected.SweptTransformCenter0, 2e-4) &&
                DoublesEqual(actual.SweptTransformCenter1, expected.SweptTransformCenter1, 2e-4) &&
                DoublesEqual(actual.SweptTransformRotation0, expected.SweptTransformRotation0, 2e-4) &&
                DoublesEqual(actual.SweptTransformRotation1, expected.SweptTransformRotation1, 2e-4);
        }

        private static void WriteVector3BE(byte[] output, int at, HkxJsonVector3 vector)
        {
            if (vector == null) throw new InvalidDataException("A required vector is missing.");
            WriteF32BE(output, at, vector.X); WriteF32BE(output, at + 4, vector.Y); WriteF32BE(output, at + 8, vector.Z);
        }

        private static void WriteFloatIfChanged(byte[] output, int at, double value, double original)
        {
            if (!DoubleEqual(value, original)) WriteF32BE(output, at, value);
        }

        private static void PatchFloatIfChanged(byte[] output, int at, double value, double original)
        {
            if (!DoubleEqual(value, original)) WriteF32BE(output, at, value);
        }

        private static void PatchFloatArrayIfChanged(byte[] output, int at, List<double> value, List<double> original)
        {
            if (DoublesEqual(value, original)) return;
            if (value == null || value.Count != 4) throw new InvalidDataException("Rigid-body float4 fields must contain exactly four values.");
            for (int i = 0; i < 4; i++) WriteF32BE(output, at + i * 4, value[i]);
        }

        private static void WriteF32BE(byte[] output, int at, double value)
        {
            if (output == null || at < 0 || at > output.Length - 4 || double.IsNaN(value) || double.IsInfinity(value) ||
                value > float.MaxValue || value < -float.MaxValue)
                throw new InvalidDataException("A floating-point write is out of range or outside the output HKX.");
            byte[] bytes = BitConverter.GetBytes((float)value);
            if (BitConverter.IsLittleEndian) Array.Reverse(bytes);
            Buffer.BlockCopy(bytes, 0, output, at, 4);
        }

        private static void WriteU16BE(byte[] output, int at, ushort value)
        {
            if (at < 0 || at > output.Length - 2) throw new InvalidDataException("16-bit write is outside the output HKX.");
            output[at] = (byte)(value >> 8); output[at + 1] = (byte)value;
        }

        private static void WriteU32BE(byte[] output, int at, uint value)
        {
            if (at < 0 || at > output.Length - 4) throw new InvalidDataException("32-bit write is outside the output HKX.");
            output[at] = (byte)(value >> 24); output[at + 1] = (byte)(value >> 16);
            output[at + 2] = (byte)(value >> 8); output[at + 3] = (byte)value;
        }

        private static void WriteI32BE(byte[] output, int at, int value) => WriteU32BE(output, at, unchecked((uint)value));
        private static void WriteU64BE(byte[] output, int at, ulong value)
        {
            WriteU32BE(output, at, (uint)(value >> 32)); WriteU32BE(output, at + 4, (uint)value);
        }

        private static bool DoubleEqual(double a, double b, double epsilon = 1e-8) =>
            Math.Abs(a - b) <= epsilon || (double.IsNaN(a) && double.IsNaN(b));
        private static bool DoubleEqualAt(List<double> a, List<double> b, int i) =>
            a != null && b != null && i < a.Count && i < b.Count && DoubleEqual(a[i], b[i]);
        private static bool NullableDoubleEqual(double? a, double? b) =>
            a.HasValue == b.HasValue && (!a.HasValue || DoubleEqual(a.Value, b.Value));
        private static bool DoublesEqual(IList<double> a, IList<double> b, double epsilon = 1e-8) =>
            a == null ? b == null || b.Count == 0 : b != null && a.Count == b.Count && !a.Where((v, i) => !DoubleEqual(v, b[i], epsilon)).Any();
        private static bool IntsEqual(IList<int> a, IList<int> b) =>
            a == null ? b == null || b.Count == 0 : b != null && a.SequenceEqual(b);
        private static bool IntsEqualAt(IList<int> a, IList<int> b, int i) =>
            a != null && b != null && i < a.Count && i < b.Count && a[i] == b[i];
        private static bool VectorsEqual(IList<HkxJsonVector3> a, IList<HkxJsonVector3> b, double epsilon = 1e-8) =>
            a != null && b != null && a.Count == b.Count && !a.Where((v, i) => !VectorEqual(v, b[i], epsilon)).Any();
        private static bool VectorEqual(HkxJsonVector3 a, HkxJsonVector3 b, double epsilon = 1e-8) =>
            a == null ? b == null : b != null && DoubleEqual(a.X, b.X, epsilon) && DoubleEqual(a.Y, b.Y, epsilon) && DoubleEqual(a.Z, b.Z, epsilon);
        private static bool PlanesEqual(IList<HkxJsonPlane> a, IList<HkxJsonPlane> b, double epsilon = 1e-8) =>
            a != null && b != null && a.Count == b.Count &&
            !a.Where((v, i) => !VectorEqual(v.Normal, b[i].Normal, epsilon) || !DoubleEqual(v.Distance, b[i].Distance, epsilon)).Any();
        private static bool TrianglesEqual(IList<int[]> a, IList<int[]> b) =>
            a != null && b != null && a.Count == b.Count && !a.Where((t, i) => t == null || b[i] == null || !t.SequenceEqual(b[i])).Any();
        private static bool RigidBodyEqual(HkxJsonRigidBodyProperties a, HkxJsonRigidBodyProperties b)
        {
            if (a == null || b == null) return a == b;
            return DoubleEqual(a.AllowedPenetrationDepth, b.AllowedPenetrationDepth) &&
                a.MaterialResponseType == b.MaterialResponseType &&
                DoubleEqual(a.Friction, b.Friction) && DoubleEqual(a.Restitution, b.Restitution) &&
                a.CollidableFlags0x28 == b.CollidableFlags0x28 && a.CollidableFlags0x30 == b.CollidableFlags0x30 &&
                a.BroadPhaseHandle == b.BroadPhaseHandle && DoubleEqual(a.ObjectRadius, b.ObjectRadius) &&
                DoubleEqual(a.MotionProperty, b.MotionProperty) && a.MotionTypeQualityFlags == b.MotionTypeQualityFlags &&
                DoubleEqual(a.TranslationW, b.TranslationW) &&
                DoublesEqual(a.RotationColumn0, b.RotationColumn0) && DoublesEqual(a.RotationColumn1, b.RotationColumn1) &&
                DoublesEqual(a.RotationColumn2, b.RotationColumn2) && DoublesEqual(a.SweptTransformCenter0, b.SweptTransformCenter0) &&
                DoublesEqual(a.SweptTransformCenter1, b.SweptTransformCenter1) && DoublesEqual(a.SweptTransformRotation0, b.SweptTransformRotation0) &&
                DoublesEqual(a.SweptTransformRotation1, b.SweptTransformRotation1);
        }
        private static bool TransformEqual(HkxJsonTransform a, HkxJsonTransform b) =>
            a == null ? b == null : b != null &&
            DoublesEqual(a.RotationMatrixRowMajor, b.RotationMatrixRowMajor) && VectorEqual(a.Translation, b.Translation);

        private static bool ShapeChainEqual(IList<HkxJsonShapeChainNode> a, IList<HkxJsonShapeChainNode> b) =>
            a != null && b != null && a.Count == b.Count && !a.Where((n, i) =>
                n.ClassName != b[i].ClassName || n.ObjectOffset != b[i].ObjectOffset || n.ChildIndex != b[i].ChildIndex ||
                n.CollisionFilterInfo != b[i].CollisionFilterInfo || n.ChildShapeSize != b[i].ChildShapeSize ||
                n.NumChildShapes != b[i].NumChildShapes || !VectorEqual(n.Translation, b[i].Translation) ||
                !DoublesEqual(n.TransformComponents, b[i].TransformComponents)).Any();

        private static bool ShapeChainTransformsEqual(IList<HkxJsonShapeChainNode> a, IList<HkxJsonShapeChainNode> b)
        {
            if (a == null || b == null || a.Count != b.Count) return true;
            for (int i = 0; i < a.Count; i++)
                if (!VectorEqual(a[i].Translation, b[i].Translation) || !DoublesEqual(a[i].TransformComponents, b[i].TransformComponents))
                    return false;
            return true;
        }

        private static HkxJsonVector3 NormalizeBoxHalfExtents(HkxJsonVector3 halfExtents)
        {
            if (halfExtents == null)
                throw new InvalidDataException("hkpBoxShape.boxHalfExtents must contain three finite positive values.");
            static double ToPositiveFiniteF32(double value)
            {
                if (!double.IsFinite(value) || value <= 0 || value > float.MaxValue)
                    throw new InvalidDataException("hkpBoxShape.boxHalfExtents must be representable as positive finite big-endian float32 values.");
                float result = (float)value;
                if (float.IsNaN(result) || float.IsInfinity(result) || result <= 0)
                    throw new InvalidDataException("hkpBoxShape.boxHalfExtents underflows or overflows float32 storage.");
                return result;
            }
            return new HkxJsonVector3(ToPositiveFiniteF32(halfExtents.X),
                ToPositiveFiniteF32(halfExtents.Y), ToPositiveFiniteF32(halfExtents.Z));
        }

        private static List<HkxJsonVector3> BuildBoxLocalVertices(HkxJsonVector3 halfExtents)
        {
            halfExtents = NormalizeBoxHalfExtents(halfExtents);
            double x = halfExtents.X, y = halfExtents.Y, z = halfExtents.Z;
            return new List<HkxJsonVector3>
            {
                new HkxJsonVector3(-x, -y, -z), new HkxJsonVector3( x, -y, -z),
                new HkxJsonVector3( x,  y, -z), new HkxJsonVector3(-x,  y, -z),
                new HkxJsonVector3(-x, -y,  z), new HkxJsonVector3( x, -y,  z),
                new HkxJsonVector3( x,  y,  z), new HkxJsonVector3(-x,  y,  z)
            };
        }

        private static List<HkxJsonPlane> BuildBoxLocalPlanes(HkxJsonVector3 halfExtents)
        {
            halfExtents = NormalizeBoxHalfExtents(halfExtents);
            return new List<HkxJsonPlane>
            {
                new HkxJsonPlane { Normal = new HkxJsonVector3( 1, 0, 0), Distance = -halfExtents.X },
                new HkxJsonPlane { Normal = new HkxJsonVector3(-1, 0, 0), Distance = -halfExtents.X },
                new HkxJsonPlane { Normal = new HkxJsonVector3( 0, 1, 0), Distance = -halfExtents.Y },
                new HkxJsonPlane { Normal = new HkxJsonVector3( 0,-1, 0), Distance = -halfExtents.Y },
                new HkxJsonPlane { Normal = new HkxJsonVector3( 0, 0, 1), Distance = -halfExtents.Z },
                new HkxJsonPlane { Normal = new HkxJsonVector3( 0, 0,-1), Distance = -halfExtents.Z }
            };
        }

        private static bool BoxGeometryMatchesHalfExtents(HkxJsonBody body)
        {
            var vertices = BuildBoxLocalVertices(body?.Shape?.BoxHalfExtents);
            var planes = BuildBoxLocalPlanes(body?.Shape?.BoxHalfExtents);
            if (!VectorsEqual(body.LocalVertices, vertices, 2e-4) || body.LocalPlanes == null || body.LocalPlanes.Count != planes.Count)
                return false;
            for (int i = 0; i < planes.Count; i++)
                if (!VectorEqual(body.LocalPlanes[i]?.Normal, planes[i].Normal, 2e-4) ||
                    !DoubleEqual(body.LocalPlanes[i].Distance, planes[i].Distance, 2e-4)) return false;
            return true;
        }

        private static void PatchBoxHalfExtents(byte[] output, int dataStart, HkxJsonBody body)
        {
            if (body?.Shape?.Type != "hkpBoxShape" || body.HavokShapeOffset < 0)
                throw new InvalidDataException("A box half-extents edit does not map to an existing hkpBoxShape object.");
            _ = BuildBoxLocalVertices(body.Shape.BoxHalfExtents); // validates finite positive values
            long absolute = (long)dataStart + body.HavokShapeOffset + 0x20;
            if (absolute < 0 || absolute + 12 > output.Length)
                throw new InvalidDataException("The hkpBoxShape halfExtents vector is outside the rebuilt __data__ payload.");
            WriteF32BE(output, (int)absolute, body.Shape.BoxHalfExtents.X);
            WriteF32BE(output, (int)absolute + 4, body.Shape.BoxHalfExtents.Y);
            WriteF32BE(output, (int)absolute + 8, body.Shape.BoxHalfExtents.Z);
            // Deliberately retain halfExtents.w and all unknown shape bytes exactly as sourced.
        }

        private static double NormalizeSphereRadius(double? radius)
        {
            if (!radius.HasValue || !double.IsFinite(radius.Value) || radius.Value <= 0 || radius.Value > float.MaxValue)
                throw new InvalidDataException("hkpSphereShape.sphereRadius must be a finite positive float32 value.");
            float stored = (float)radius.Value;
            if (!float.IsFinite(stored) || stored <= 0)
                throw new InvalidDataException("hkpSphereShape.sphereRadius underflows or overflows float32 storage.");
            return stored;
        }

        private static bool SpherePreviewMatchesRadius(HkxJsonBody body)
        {
            if (body?.Shape?.Type != "hkpSphereShape") return false;
            var preview = HkxReader.BuildSpherePreviewGeometry(NormalizeSphereRadius(body.Shape.SphereRadius));
            var vertices = preview.Vertices.Select(v => new HkxJsonVector3(v.X, v.Y, v.Z)).ToList();
            var triangles = preview.Triangles.Select(t => new[] { t.Item1, t.Item2, t.Item3 }).ToList();
            return VectorsEqual(body.LocalVertices, vertices, 2e-4) &&
                TrianglesEqual(body.Triangles, triangles) &&
                (body.LocalPlanes?.Count ?? 0) == 0 && (body.Planes?.Count ?? 0) == 0;
        }

        private static void PatchSphereRadius(byte[] output, int dataStart, HkxJsonBody body)
        {
            if (body?.Shape?.Type != "hkpSphereShape" || body.HavokShapeOffset < 0)
                throw new InvalidDataException("A sphere radius edit does not map to an existing hkpSphereShape object.");
            double radius = NormalizeSphereRadius(body.Shape.SphereRadius);
            long absolute = (long)dataStart + body.HavokShapeOffset + 0x10;
            if (absolute < 0 || absolute + 8 > output.Length)
                throw new InvalidDataException("The hkpSphereShape radius/pad16 fields are outside the rebuilt __data__ payload.");
            WriteF32BE(output, (int)absolute, radius);
            // The following pad16 word (+0x14) is an independent inherited-layout field and is
            // deliberately preserved byte-for-byte, as are all other unknown sphere object bytes.
        }

        private static double NormalizeCapsuleRadius(double? radius)
        {
            if (!radius.HasValue || !double.IsFinite(radius.Value) || radius.Value <= 0 || radius.Value > float.MaxValue)
                throw new InvalidDataException("hkpCapsuleShape.radius must be a finite positive float32 value.");
            float stored = (float)radius.Value;
            if (!float.IsFinite(stored) || stored <= 0)
                throw new InvalidDataException("hkpCapsuleShape.radius underflows or overflows float32 storage.");
            return stored;
        }

        private static HkxJsonVector3 NormalizeCapsuleEndpoint(HkxJsonVector3 value, string field)
        {
            if (value == null || !double.IsFinite(value.X) || !double.IsFinite(value.Y) || !double.IsFinite(value.Z) ||
                Math.Abs(value.X) > float.MaxValue || Math.Abs(value.Y) > float.MaxValue || Math.Abs(value.Z) > float.MaxValue)
                throw new InvalidDataException($"hkpCapsuleShape.{field} must contain finite float32 xyz values.");
            var result = new HkxJsonVector3((float)value.X, (float)value.Y, (float)value.Z);
            if (!double.IsFinite(result.X) || !double.IsFinite(result.Y) || !double.IsFinite(result.Z))
                throw new InvalidDataException($"hkpCapsuleShape.{field} cannot be represented as float32 xyz values.");
            return result;
        }

        private static bool CapsulePreviewMatchesParameters(HkxJsonBody body)
        {
            if (body?.Shape?.Type != "hkpCapsuleShape") return false;
            var radius = NormalizeCapsuleRadius(body.Shape.CapsuleRadius);
            var a = NormalizeCapsuleEndpoint(body.Shape.CapsuleVertexA, "vertexA");
            var b = NormalizeCapsuleEndpoint(body.Shape.CapsuleVertexB, "vertexB");
            var preview = HkxReader.BuildCapsulePreviewGeometry(ToVec3(a), ToVec3(b), radius);
            var vertices = preview.Vertices.Select(v => new HkxJsonVector3(v.X, v.Y, v.Z)).ToList();
            var triangles = preview.Triangles.Select(t => new[] { t.Item1, t.Item2, t.Item3 }).ToList();
            return VectorsEqual(body.LocalVertices, vertices, 2e-4) && TrianglesEqual(body.Triangles, triangles) &&
                (body.LocalPlanes?.Count ?? 0) == 0 && (body.Planes?.Count ?? 0) == 0;
        }

        private static void PatchCapsuleParameters(byte[] output, int dataStart, HkxJsonBody body)
        {
            if (body?.Shape?.Type != "hkpCapsuleShape" || body.HavokShapeOffset < 0)
                throw new InvalidDataException("A capsule edit does not map to an existing hkpCapsuleShape object.");
            double radius = NormalizeCapsuleRadius(body.Shape.CapsuleRadius);
            var a = NormalizeCapsuleEndpoint(body.Shape.CapsuleVertexA, "vertexA");
            var b = NormalizeCapsuleEndpoint(body.Shape.CapsuleVertexB, "vertexB");
            long shape = (long)dataStart + body.HavokShapeOffset;
            if (shape < 0 || shape + 0x40 > output.Length)
                throw new InvalidDataException("The hkpCapsuleShape radius/endpoints extend beyond the rebuilt __data__ payload.");
            WriteF32BE(output, checked((int)shape + 0x10), radius);
            WriteF32BE(output, checked((int)shape + 0x20), a.X);
            WriteF32BE(output, checked((int)shape + 0x24), a.Y);
            WriteF32BE(output, checked((int)shape + 0x28), a.Z);
            WriteF32BE(output, checked((int)shape + 0x30), b.X);
            WriteF32BE(output, checked((int)shape + 0x34), b.Y);
            WriteF32BE(output, checked((int)shape + 0x38), b.Z);
            // Preserve vertexA.w, vertexB.w and all intervening inherited/base/padding bytes.
        }

        private static double NormalizeTriangleRadius(double? radius)
        {
            if (!radius.HasValue || !double.IsFinite(radius.Value) || radius.Value < 0 || radius.Value > float.MaxValue)
                throw new InvalidDataException("hkpTriangleShape.triangleRadius must be a finite non-negative float32 value.");
            float stored = (float)radius.Value;
            if (!float.IsFinite(stored) || stored < 0)
                throw new InvalidDataException("hkpTriangleShape.triangleRadius underflows or overflows float32 storage.");
            return stored;
        }

        private static HkxJsonVector3 NormalizeTriangleVertex(HkxJsonVector3 value, string field)
        {
            if (value == null || !double.IsFinite(value.X) || !double.IsFinite(value.Y) || !double.IsFinite(value.Z) ||
                Math.Abs(value.X) > float.MaxValue || Math.Abs(value.Y) > float.MaxValue || Math.Abs(value.Z) > float.MaxValue)
                throw new InvalidDataException($"hkpTriangleShape.{field} must contain finite float32 xyz values.");
            return new HkxJsonVector3((float)value.X, (float)value.Y, (float)value.Z);
        }

        private static (List<HkxJsonVector3> Vertices, List<int[]> Triangles) BuildTrianglePreview(
            HkxJsonVector3 vertexA, HkxJsonVector3 vertexB, HkxJsonVector3 vertexC)
        {
            vertexA = NormalizeTriangleVertex(vertexA, "vertexA");
            vertexB = NormalizeTriangleVertex(vertexB, "vertexB");
            vertexC = NormalizeTriangleVertex(vertexC, "vertexC");
            double abx = vertexB.X - vertexA.X, aby = vertexB.Y - vertexA.Y, abz = vertexB.Z - vertexA.Z;
            double acx = vertexC.X - vertexA.X, acy = vertexC.Y - vertexA.Y, acz = vertexC.Z - vertexA.Z;
            double nx = aby * acz - abz * acy, ny = abz * acx - abx * acz, nz = abx * acy - aby * acx;
            if (!double.IsFinite(nx) || !double.IsFinite(ny) || !double.IsFinite(nz) || Math.Sqrt(nx * nx + ny * ny + nz * nz) < 1e-8)
                throw new InvalidDataException("hkpTriangleShape vertices must form a non-degenerate triangle.");
            return (new List<HkxJsonVector3> { vertexA, vertexB, vertexC }, new List<int[]> { new[] { 0, 1, 2 } });
        }

        private static bool TrianglePreviewMatchesParameters(HkxJsonBody body)
        {
            if (body?.Shape?.Type != "hkpTriangleShape") return false;
            var preview = BuildTrianglePreview(body.Shape.TriangleVertexA, body.Shape.TriangleVertexB, body.Shape.TriangleVertexC);
            return VectorsEqual(body.LocalVertices, preview.Vertices, 2e-4) && TrianglesEqual(body.Triangles, preview.Triangles) &&
                (body.LocalPlanes?.Count ?? 0) == 0 && (body.Planes?.Count ?? 0) == 0;
        }

        private static void PatchTriangleParameters(byte[] output, int dataStart, HkxJsonBody body)
        {
            if (body?.Shape?.Type != "hkpTriangleShape" || body.HavokShapeOffset < 0)
                throw new InvalidDataException("A triangle parameter edit does not map to an existing hkpTriangleShape object.");
            double radius = NormalizeTriangleRadius(body.Shape.TriangleRadius);
            var a = NormalizeTriangleVertex(body.Shape.TriangleVertexA, "vertexA");
            var b = NormalizeTriangleVertex(body.Shape.TriangleVertexB, "vertexB");
            var c = NormalizeTriangleVertex(body.Shape.TriangleVertexC, "vertexC");
            _ = BuildTrianglePreview(a, b, c);
            long shape = (long)dataStart + body.HavokShapeOffset;
            if (shape < 0 || shape + 0x60 > output.Length)
                throw new InvalidDataException("The hkpTriangleShape radius/vertices extend beyond the rebuilt __data__ payload.");
            WriteF32BE(output, checked((int)shape + 0x10), radius);
            WriteF32BE(output, checked((int)shape + 0x20), a.X);
            WriteF32BE(output, checked((int)shape + 0x24), a.Y);
            WriteF32BE(output, checked((int)shape + 0x28), a.Z);
            WriteF32BE(output, checked((int)shape + 0x30), b.X);
            WriteF32BE(output, checked((int)shape + 0x34), b.Y);
            WriteF32BE(output, checked((int)shape + 0x38), b.Z);
            WriteF32BE(output, checked((int)shape + 0x40), c.X);
            WriteF32BE(output, checked((int)shape + 0x44), c.Y);
            WriteF32BE(output, checked((int)shape + 0x48), c.Z);
            // Preserve all VECTOR4 W lanes, welding metadata, extrusion vector and padding.
        }

        private static bool VecEqual(double x, double y, double z, HkxJsonVector3 expected, double epsilon) =>
            expected != null && DoubleEqual(x, expected.X, epsilon) && DoubleEqual(y, expected.Y, epsilon) && DoubleEqual(z, expected.Z, epsilon);

        private static List<HkxJsonVector3> TransformLocalVerticesToWorld(HkxJsonBody body, IList<HkxJsonVector3> local)
        {
            var (rotation, translation) = GeometryTransform(body);
            var result = new List<HkxJsonVector3>(local.Count);
            foreach (var v in local)
            {
                var p = Multiply(rotation, v);
                result.Add(new HkxJsonVector3(p[0] + translation[0], p[1] + translation[1], p[2] + translation[2]));
            }
            return result;
        }

        private static (Vec3 n, double d)[] TransformLocalPlanesToWorld(HkxJsonBody body, IList<HkxJsonPlane> planes)
        {
            var (rotation, translation) = GeometryTransform(body);
            var result = new List<(Vec3 n, double d)>();
            foreach (var plane in planes ?? new List<HkxJsonPlane>())
            {
                if (plane?.Normal == null) continue;
                var n = Multiply(rotation, plane.Normal);
                double d = plane.Distance - (n[0] * translation[0] + n[1] * translation[1] + n[2] * translation[2]);
                result.Add((new Vec3(n[0], n[1], n[2]), d));
            }
            return result.ToArray();
        }

        private static List<HkxJsonVector3> WorldToLocalVertices(HkxJsonBody body, IList<HkxJsonVector3> world)
        {
            var (rotation, translation) = GeometryTransform(body);
            var inverse = Invert3x3(rotation);
            var result = new List<HkxJsonVector3>(world.Count);
            foreach (var v in world)
            {
                var p = Multiply(inverse, new HkxJsonVector3(v.X - translation[0], v.Y - translation[1], v.Z - translation[2]));
                result.Add(new HkxJsonVector3(p[0], p[1], p[2]));
            }
            return result;
        }

        private static (double[] Rotation, double[] Translation) GeometryTransform(HkxJsonBody body)
        {
            // HkxReader's box/sphere/capsule/triangle/cylinder leaf records store the fully composed rigid-body +
            // shape-wrapper transform. Do not add ShapeChain transforms a second time when
            // regenerating preview geometry or calculating an updated broad-phase radius.
            if (body?.Shape?.Type == "hkpBoxShape" || body?.Shape?.Type == "hkpSphereShape" ||
                body?.Shape?.Type == "hkpCapsuleShape" || body?.Shape?.Type == "hkpTriangleShape" ||
                body?.Shape?.Type == "hkpCylinderShape")
            {
                var rotation = body.Transform?.RotationMatrixRowMajor?.Count == 9
                    ? body.Transform.RotationMatrixRowMajor.ToArray()
                    : new[] { 1d, 0, 0, 0, 1, 0, 0, 0, 1 };
                var t = body.Transform?.Translation ?? new HkxJsonVector3(0, 0, 0);
                return (rotation, new[] { t.X, t.Y, t.Z });
            }
            return CompositeTransform(body);
        }

        private static (double[] Rotation, double[] Translation) CompositeTransform(HkxJsonBody body)
        {
            var rotation = body.Transform?.RotationMatrixRowMajor?.Count == 9
                ? body.Transform.RotationMatrixRowMajor.ToArray()
                : new[] { 1d, 0, 0, 0, 1, 0, 0, 0, 1 };
            var t = body.Transform?.Translation ?? new HkxJsonVector3(0, 0, 0);
            var translation = new[] { t.X, t.Y, t.Z };

            foreach (var node in body.ShapeChain ?? new List<HkxJsonShapeChainNode>())
            {
                if (node.ClassName == "hkpConvexTranslateShape")
                {
                    var v = node.Translation ?? new HkxJsonVector3();
                    var moved = Multiply(rotation, v);
                    for (int i = 0; i < 3; i++) translation[i] += moved[i];
                }
                else if (node.ClassName == "hkpConvexTransformShape" && node.TransformComponents?.Count == 16)
                {
                    var c = node.TransformComponents;
                    var childR = new[]
                    {
                        c[0], c[4], c[8],
                        c[1], c[5], c[9],
                        c[2], c[6], c[10]
                    };
                    var childT = new HkxJsonVector3(c[12], c[13], c[14]);
                    var moved = Multiply(rotation, childT);
                    for (int i = 0; i < 3; i++) translation[i] += moved[i];
                    rotation = Multiply3x3(rotation, childR);
                }
            }
            return (rotation, translation);
        }

        private static double[] Multiply(double[] m, HkxJsonVector3 v) => new[]
        {
            m[0] * v.X + m[1] * v.Y + m[2] * v.Z,
            m[3] * v.X + m[4] * v.Y + m[5] * v.Z,
            m[6] * v.X + m[7] * v.Y + m[8] * v.Z
        };

        private static double[] Multiply3x3(double[] a, double[] b)
        {
            var r = new double[9];
            for (int row = 0; row < 3; row++)
                for (int col = 0; col < 3; col++)
                    for (int k = 0; k < 3; k++) r[row * 3 + col] += a[row * 3 + k] * b[k * 3 + col];
            return r;
        }

        private static double[] Invert3x3(double[] m)
        {
            double det = m[0] * (m[4] * m[8] - m[5] * m[7]) - m[1] * (m[3] * m[8] - m[5] * m[6]) + m[2] * (m[3] * m[7] - m[4] * m[6]);
            if (Math.Abs(det) < 1e-12) throw new InvalidDataException("Cannot convert world vertices to local coordinates because the composed shape transform is singular.");
            return new[]
            {
                (m[4] * m[8] - m[5] * m[7]) / det, (m[2] * m[7] - m[1] * m[8]) / det, (m[1] * m[5] - m[2] * m[4]) / det,
                (m[5] * m[6] - m[3] * m[8]) / det, (m[0] * m[8] - m[2] * m[6]) / det, (m[2] * m[3] - m[0] * m[5]) / det,
                (m[3] * m[7] - m[4] * m[6]) / det, (m[1] * m[6] - m[0] * m[7]) / det, (m[0] * m[4] - m[1] * m[3]) / det
            };
        }
    }
}
