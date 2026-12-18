// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

extern alias crossgen2;

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ILCompiler.Reflection.ReadyToRun;
using Internal.ReadyToRunConstants;
using Internal.Runtime;
using R2RDump;
using Xunit;
using WasmExprKind = crossgen2::ILCompiler.ObjectWriter.WasmInstructions.WasmExprKind;
using WebCilObjectWriter = crossgen2::ILCompiler.ObjectWriter.WebCilObjectWriter;
using WebcilConstants = crossgen2::Microsoft.NET.WebAssembly.Webcil.WebcilConstants;

namespace ILCompiler.ReadyToRun.Tests.TestCasesRunner;

internal static class WasmR2RAssert
{
    public static void AssertPrimaryOnlyAuxiliaryMetadata(ReadyToRunReader reader)
    {
        const int RuntimeFunctionEntrySize = sizeof(uint);

        Assert.True(reader.ReadyToRunHeader.Sections.ContainsKey(ReadyToRunSectionType.AuxiliaryModuleMetadata));
        ReadyToRunSection metadataSection =
            reader.ReadyToRunHeader.Sections[ReadyToRunSectionType.AuxiliaryModuleMetadata];
        Assert.Equal(AuxiliaryModuleMetadataSection.HeaderSize, metadataSection.Size);

        int metadataOffset = reader.GetOffset(metadataSection.RelativeVirtualAddress);
        AuxiliaryModuleMetadataSection metadata =
            new AuxiliaryModuleMetadataSection(reader, metadataOffset, metadataOffset + metadataSection.Size);
        Assert.Equal(0, metadata.EntryPointsFilenameRva);
        Assert.Equal(0u, metadata.EntryPointsModuleActivationStatus);
        Assert.Empty(metadata.Entries);
        Assert.False(File.Exists(Path.ChangeExtension(reader.Filename, ".entrypoints.wasm")));

        Assert.True(reader.ReadyToRunHeader.Sections.ContainsKey(ReadyToRunSectionType.RuntimeFunctions));
        ReadyToRunSection runtimeFunctionsSection =
            reader.ReadyToRunHeader.Sections[ReadyToRunSectionType.RuntimeFunctions];
        Assert.Equal(0, runtimeFunctionsSection.Size % RuntimeFunctionEntrySize);
        Assert.Equal(runtimeFunctionsSection.Size / RuntimeFunctionEntrySize, metadata.PrimaryModuleMethodCount);
    }

    /// <summary>
    /// Validates a composite image whose profile-cold method bodies were moved into a single auxiliary
    /// WebAssembly module, and the auxiliary module's ActivateModule export.
    /// </summary>
    public static void AssertAuxiliaryModule(ReadyToRunReader reader, string expectedAuxiliaryFileName, bool checkSymbolMaps = false)
    {
        const int RuntimeFunctionEntrySize = sizeof(uint);
        const byte GlobalGetOpcode = 0x23;
        const byte EndOpcode = 0x0B;

        ReadyToRunSection metadataSection =
            reader.ReadyToRunHeader.Sections[ReadyToRunSectionType.AuxiliaryModuleMetadata];
        int metadataOffset = reader.GetOffset(metadataSection.RelativeVirtualAddress);
        AuxiliaryModuleMetadataSection metadata =
            new AuxiliaryModuleMetadataSection(reader, metadataOffset, metadataOffset + metadataSection.Size);
        AuxiliaryModuleEntry entry = Assert.Single(metadata.Entries);
        Assert.Equal(0u, metadata.EntryPointsModuleActivationStatus);

        ReadyToRunSection runtimeFunctionsSection =
            reader.ReadyToRunHeader.Sections[ReadyToRunSectionType.RuntimeFunctions];
        int primaryMethodCount = metadata.PrimaryModuleMethodCount;
        Assert.True(primaryMethodCount > 0, "The profiled method should remain in the primary module.");
        Assert.True(entry.MethodCount > 0, "Profile-cold methods should be moved to the auxiliary module.");
        Assert.True(entry.RelativeTableBase >= primaryMethodCount);
        Assert.Equal(runtimeFunctionsSection.Size / RuntimeFunctionEntrySize, primaryMethodCount + entry.MethodCount);
        Assert.Equal(0u, entry.ActivationStatus);

        ReadOnlySpan<byte> r2rImage = reader.Image;
        int sentinelOffset = reader.GetOffset(runtimeFunctionsSection.RelativeVirtualAddress) + runtimeFunctionsSection.Size;
        Assert.Equal(uint.MaxValue, BinaryPrimitives.ReadUInt32LittleEndian(r2rImage[sentinelOffset..]));
        uint firstMethodSlot = BinaryPrimitives.ReadUInt32LittleEndian(r2rImage[(sentinelOffset + sizeof(uint))..]);
        Assert.True(firstMethodSlot > 0, "The primary thunks should precede the compiled method slots.");
        Assert.Equal(firstMethodSlot + (uint)primaryMethodCount, (uint)entry.RelativeTableBase);

        ReadOnlySpan<byte> fileNameBytes = r2rImage[reader.GetOffset(entry.FilenameRva)..];
        string auxiliaryFileName = Encoding.UTF8.GetString(fileNameBytes[..fileNameBytes.IndexOf((byte)0)]);
        Assert.Equal(expectedAuxiliaryFileName, auxiliaryFileName);

        string auxiliaryPath = Path.Combine(Path.GetDirectoryName(reader.Filename)!, expectedAuxiliaryFileName);
        Assert.True(File.Exists(auxiliaryPath), $"Auxiliary module not found: {auxiliaryPath}");

        // The export-only stubs are the first defined functions and do not occupy table slots.
        ReadOnlySpan<byte> primary = File.ReadAllBytes(reader.Filename);
        Assert.True(TryGetWasmSectionBounds(primary, WasmSectionKind.Import, out int importOffset, out int importEnd));
        uint importedFunctions = CountWasmImports(ReadWasmImportSection(primary, ref importOffset, importEnd), WasmImportKind.Function);
        Dictionary<string, WasmExportIndex> primaryExports = ReadWasmExports(primary);
        Assert.Equal(importedFunctions, primaryExports["getWebcilSize"].Index);
        Assert.Equal(importedFunctions + 1, primaryExports["patchWebcilHeader"].Index);

        Assert.True(TryGetWasmSectionBounds(primary, WasmSectionKind.Element, out int offset, out int end));
        Assert.Equal(1u, ReadWasmUleb32(primary, ref offset, end));
        Assert.Equal(0u, ReadWasmUleb32(primary, ref offset, end));
        Assert.Equal(GlobalGetOpcode, ReadWasmByte(primary, ref offset, end));
        Assert.Equal((uint)WebCilObjectWriter.TableBaseGlobalIndex, ReadWasmUleb32(primary, ref offset, end));
        Assert.Equal(EndOpcode, ReadWasmByte(primary, ref offset, end));
        uint count = ReadWasmUleb32(primary, ref offset, end);
        Assert.Equal((uint)entry.RelativeTableBase, count);
        Assert.True(TryGetWasmSectionBounds(primary, WasmSectionKind.Code, out int codeOffset, out int codeEnd));
        uint primaryFunctionCount = ReadWasmUleb32(primary, ref codeOffset, codeEnd);
        for (uint element = 0; element < count; element++)
        {
            Assert.InRange(ReadWasmUleb32(primary, ref offset, end), importedFunctions + 2, importedFunctions + primaryFunctionCount - 1);
        }
        Assert.Equal(end, offset);

        ReadOnlySpan<byte> auxiliary = File.ReadAllBytes(auxiliaryPath);
        AssertProducersAndBuildId(auxiliary);
        Dictionary<string, WasmExportIndex> exports = ReadWasmExports(auxiliary);
        WasmExportIndex activateModule = Assert.Single(exports, export => export.Key == "ActivateModule").Value;
        Assert.Single(exports);
        Assert.Equal(WasmImportKind.Function, activateModule.Kind);

        // A single passive segment holds the auxiliary slots until ActivateModule copies them into the table.
        Assert.True(TryGetWasmSectionBounds(auxiliary, WasmSectionKind.Element, out offset, out end));
        Assert.Equal(1u, ReadWasmUleb32(auxiliary, ref offset, end));
        Assert.Equal(1u, ReadWasmUleb32(auxiliary, ref offset, end));
        Assert.Equal(0, ReadWasmByte(auxiliary, ref offset, end));
        Assert.Equal((uint)entry.MethodCount, ReadWasmUleb32(auxiliary, ref offset, end));

        Assert.True(TryGetWasmSectionBounds(auxiliary, WasmSectionKind.Import, out importOffset, out importEnd));
        uint auxiliaryImportedFunctions = CountWasmImports(ReadWasmImportSection(auxiliary, ref importOffset, importEnd), WasmImportKind.Function);

        Assert.True(TryGetWasmSectionBounds(auxiliary, WasmSectionKind.Code, out offset, out end));
        uint functionCount = ReadWasmUleb32(auxiliary, ref offset, end);
        if (checkSymbolMaps)
        {
            Assert.True(WasmSymbolMapHasExpectedFunctionNames(reader, out string diagnostic), diagnostic);
            Assert.True(WasmSymbolMapHasExpectedFunctionNames(auxiliaryPath, auxiliaryImportedFunctions + functionCount, out diagnostic), diagnostic);
            string[] primaryMap = File.ReadAllLines(Path.ChangeExtension(reader.Filename, ".symbols"));
            string[] auxiliaryMap = File.ReadAllLines(Path.ChangeExtension(auxiliaryPath, ".symbols"));
            AssertSymbolMapMatchesNameSection(primary, primaryMap);
            AssertSymbolMapMatchesNameSection(auxiliary, auxiliaryMap);
            Assert.Equal($"{activateModule.Index.ToString(CultureInfo.InvariantCulture)}:ActivateModule", auxiliaryMap[(int)activateModule.Index]);
        }

        Assert.True(activateModule.Index >= auxiliaryImportedFunctions, "ActivateModule must be defined in the auxiliary module.");
        uint activationBodyIndex = activateModule.Index - auxiliaryImportedFunctions;
        Assert.True(activationBodyIndex < functionCount, "ActivateModule must have a body in the auxiliary module.");
        for (uint i = 0; i < activationBodyIndex; i++)
        {
            uint size = ReadWasmUleb32(auxiliary, ref offset, end);
            Assert.True(size <= end - offset, "Function body extends beyond the Code section.");
            offset += (int)size;
        }
        uint activateSize = ReadWasmUleb32(auxiliary, ref offset, end);
        Assert.True(activateSize <= end - offset, "ActivateModule body extends beyond the Code section.");
        int bodyEnd = offset + (int)activateSize;
        Assert.Equal(0u, ReadWasmUleb32(auxiliary, ref offset, bodyEnd)); // no locals
        uint activationFlagRva = (uint)(metadataSection.RelativeVirtualAddress + AuxiliaryModuleMetadataSection.HeaderSize +
            AuxiliaryModuleMetadataSection.EntrySize - sizeof(uint));
        Assert.Equal(GlobalGetOpcode, ReadWasmByte(auxiliary, ref offset, bodyEnd));
        Assert.Equal((uint)WebCilObjectWriter.ImageBaseGlobalIndex, ReadWasmUleb32(auxiliary, ref offset, bodyEnd));
        Assert.Equal((byte)WasmExprKind.I32Load, ReadWasmByte(auxiliary, ref offset, bodyEnd));
        Assert.Equal(2u, ReadWasmUleb32(auxiliary, ref offset, bodyEnd)); // log2(sizeof(uint))
        Assert.Equal(activationFlagRva, ReadWasmUleb32(auxiliary, ref offset, bodyEnd));
        Assert.Equal((byte)WasmExprKind.I32Eqz, ReadWasmByte(auxiliary, ref offset, bodyEnd));
        Assert.Equal((byte)WasmExprKind.If, ReadWasmByte(auxiliary, ref offset, bodyEnd));
        Assert.Equal(0x40, ReadWasmByte(auxiliary, ref offset, bodyEnd)); // empty block type

        ImmutableArray<byte> instructions = ImmutableArray.Create(auxiliary[offset..bodyEnd]);
        var disassembler = new WasmDisassembler(instructions, 0, instructions.Length);
        string activation = disassembler.Disassemble();
        Assert.Contains("table.init", activation, StringComparison.Ordinal);
        // The auxiliary EntryPoints tables are copied into the primary image by the same activation.
        Assert.Contains("memory.init", activation, StringComparison.Ordinal);

        static void AssertSymbolMapMatchesNameSection(ReadOnlySpan<byte> image, string[] map)
        {
            Assert.True(TryGetWasmFunctionNameSubsection(image, out int offset, out int end));
            uint count = ReadWasmUleb32(image, ref offset, end);
            for (uint i = 0; i < count; i++)
            {
                uint index = ReadWasmUleb32(image, ref offset, end);
                string name = ReadWasmName(image, ref offset, end);
                Assert.Equal($"{index.ToString(CultureInfo.InvariantCulture)}:{name}", map[(int)index]);
            }
        }
    }

    public static void AssertAuxiliaryPerfMaps(ReadyToRunReader reader, string expectedAuxiliaryFileName, string primaryMethod, string auxiliaryMethod)
    {
        string primaryPath = reader.Filename;
        string auxiliaryPath = Path.Combine(Path.GetDirectoryName(primaryPath)!, expectedAuxiliaryFileName);
        AssertPerfMap(primaryPath, primaryMethod, auxiliaryMethod);
        AssertPerfMap(auxiliaryPath, auxiliaryMethod, primaryMethod);

        static void AssertPerfMap(string modulePath, string expectedMethod, string otherModuleMethod)
        {
            string[] entries = File.ReadAllLines(Path.ChangeExtension(modulePath, ".ni.r2rmap"));
            Assert.DoesNotContain(entries, entry => entry.Contains($"::{otherModuleMethod}(", StringComparison.Ordinal));
            string[] method = Assert.Single(entries, entry => entry.Contains($"::{expectedMethod}(", StringComparison.Ordinal)).Split(' ', 3);
            int mapOffset = int.Parse(method[0], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            int mapLength = int.Parse(method[1], NumberStyles.HexNumber, CultureInfo.InvariantCulture);

            byte[] image = File.ReadAllBytes(modulePath);
            Assert.True(TryGetWasmFunctionNameSubsection(image, out int nameOffset, out int nameEnd));
            uint nameCount = ReadWasmUleb32(image, ref nameOffset, nameEnd);
            uint functionIndex = uint.MaxValue;
            for (uint i = 0; i < nameCount; i++)
            {
                uint index = ReadWasmUleb32(image, ref nameOffset, nameEnd);
                if (ReadWasmName(image, ref nameOffset, nameEnd).EndsWith($"__{expectedMethod}", StringComparison.Ordinal))
                {
                    functionIndex = index;
                    break;
                }
            }
            Assert.NotEqual(uint.MaxValue, functionIndex);

            Assert.True(TryGetWasmSectionBounds(image, WasmSectionKind.Import, out int importOffset, out int importEnd));
            uint imports = CountWasmImports(ReadWasmImportSection(image, ref importOffset, importEnd), WasmImportKind.Function);
            Assert.True(TryGetWasmSectionBounds(image, WasmSectionKind.Code, out int offset, out int end));
            uint functionCount = ReadWasmUleb32(image, ref offset, end);
            Assert.InRange(functionIndex, imports, imports + functionCount - 1);
            for (uint i = imports; i < functionIndex; i++)
            {
                uint size = ReadWasmUleb32(image, ref offset, end);
                offset += (int)size;
            }
            int entryStart = offset;
            uint bodySize = ReadWasmUleb32(image, ref offset, end);
            Assert.Equal(entryStart, mapOffset);
            Assert.Equal(offset - entryStart + (int)bodySize, mapLength);
        }
    }

    public static void AssertRuntimeFunctionDump(ReadyToRunReader reader)
    {
        ReadyToRunSection section = reader.ReadyToRunHeader.Sections[ReadyToRunSectionType.RuntimeFunctions];
        string dump = DumpSection(reader, section);
        bool sawSkip = false;
        bool sawFunclet = false;
        for (int ordinal = 0; ordinal < section.Size / sizeof(int); ordinal++)
        {
            if (reader.TryReadWasmRuntimeFunction(ordinal, out int beginAddress, out int unwindRva, out bool isFunclet))
            {
                string funclet = isFunclet ? "  yes  " : "  no   ";
                Assert.Contains($"{ordinal,7} | {beginAddress,10} | {funclet} | {unwindRva:X8}", dump);
                sawFunclet |= isFunclet;
            }
            else
            {
                Assert.Contains($"{ordinal,7} | (skip)", dump);
                sawSkip = true;
            }
        }

        Assert.True(sawSkip);
        Assert.True(sawFunclet);
        Assert.Contains("Sentinel: 0xFFFFFFFF", dump);
        Assert.Contains($"MinFunctionTableIndex: {reader.WasmMinFunctionTableIndex}", dump);

        ReadyToRunSection invalidSection = section;
        invalidSection.Size = -128;
        Assert.Throws<BadImageFormatException>(() => DumpSection(reader, invalidSection));
        invalidSection.Size = sizeof(uint);
        Assert.Throws<BadImageFormatException>(() => DumpSection(reader, invalidSection));
    }

    public static void AssertEmptyRuntimeFunctionDump(ReadyToRunReader reader)
    {
        ReadyToRunSection section = reader.ReadyToRunHeader.Sections[ReadyToRunSectionType.RuntimeFunctions];
        Assert.Equal(0, section.Size);
        string dump = DumpSection(reader, section);
        Assert.Contains("Sentinel: 0xFFFFFFFF", dump);
        Assert.Contains("MinFunctionTableIndex: 0", dump);
        Assert.DoesNotContain("(skip)", dump);
    }

    public static void AssertGCInfoDump(ReadyToRunReader reader)
    {
        ReadyToRunSection section = reader.ReadyToRunHeader.Sections[ReadyToRunSectionType.WasmGCInfo];
        ReadyToRunMethod method = Assert.Single(R2RAssert.GetAllMethods(reader),
            method => method.SignatureString.Contains(".GcLocalAcrossFinally(", StringComparison.Ordinal));
        RuntimeFunction root = method.RuntimeFunctions[0];
        RuntimeFunction funclet = Assert.Single(method.RuntimeFunctions, function => function.WasmIsFunclet);
        Assert.False(root.WasmIsFunclet);
        ILCompiler.Reflection.ReadyToRun.Cdac.CdacGcInfo gcInfo =
            Assert.IsType<ILCompiler.Reflection.ReadyToRun.Cdac.CdacGcInfo>(method.GcInfo);
        Assert.Equal(2u, gcInfo.StackBaseRegister);

        string dump = DumpSection(reader, section);
        string rootDump = FindUnwindDump(root);
        string funcletDump = FindUnwindDump(funclet);
        string? rootUnwind = root.UnwindInfo.ToString();
        string? rootGCInfo = gcInfo.ToString();
        string? funcletUnwind = funclet.UnwindInfo.ToString();
        Assert.NotNull(rootUnwind);
        Assert.NotNull(rootGCInfo);
        Assert.NotNull(funcletUnwind);
        Assert.Contains(rootUnwind, rootDump);
        Assert.Contains(rootGCInfo, rootDump);
        Assert.Contains("StackBaseRegister: 2", rootDump);
        Assert.Contains(funcletUnwind, funcletDump);
        Assert.DoesNotContain("GC info:", funcletDump);

        ReadyToRunSection functions = reader.ReadyToRunHeader.Sections[ReadyToRunSectionType.RuntimeFunctions];
        int groupOffset = reader.CompositeReader.GetOffset(functions.RelativeVirtualAddress) + root.Id / 32 * 128;
        byte[] original = reader.Image.AsSpan(groupOffset, 128).ToArray();
        try
        {
            uint invalidOffset = checked((uint)section.Size);
            Assert.True(invalidOffset < 0xF0000);
            int index = root.Id % 32;
            int shift = index % 2 * 4;
            Span<byte> group = reader.Image.AsSpan(groupOffset, 128);
            group[8 + index / 2] = (byte)(((uint)group[8 + index / 2] & ~(0xFu << shift)) | ((invalidOffset >> 16) << shift));
            group[64 + index] = (byte)(invalidOffset >> 8);
            group[96 + index] = (byte)invalidOffset;
            Assert.Throws<BadImageFormatException>(() => DumpSection(reader, section));
        }
        finally
        {
            original.CopyTo(reader.Image.AsSpan(groupOffset, 128));
        }

        string FindUnwindDump(RuntimeFunction function)
        {
            string marker = $"  Unwind RVA: 0x{function.UnwindRVA:X8}";
            int start = dump.IndexOf(marker, StringComparison.Ordinal);
            Assert.True(start >= 0, $"Missing {marker}");
            Assert.Equal(1, dump.Split(marker, StringSplitOptions.None).Length - 1);
            int end = dump.IndexOf("Runtime function ", start, StringComparison.Ordinal);
            return end < 0 ? dump[start..] : dump[start..end];
        }
    }

    private static string DumpSection(ReadyToRunReader reader, ReadyToRunSection section)
    {
        using StringWriter writer = new(CultureInfo.InvariantCulture);
        TextDumper dumper = new(reader, writer, new DumpModel { SectionContents = true });
        dumper.DumpSection(section);
        return writer.ToString();
    }

    public static void AssertRuntimeFunctionGroups(ReadyToRunReader reader)
    {
        ReadyToRunSection section = reader.ReadyToRunHeader.Sections[ReadyToRunSectionType.RuntimeFunctions];
        ReadyToRunSection gcInfo = reader.ReadyToRunHeader.Sections[ReadyToRunSectionType.WasmGCInfo];
        Assert.Equal(0, section.RelativeVirtualAddress & 127);
        Assert.Equal(0, section.Size & 127);
        ReadOnlySpan<byte> image = reader.Image;
        int tableOffset = reader.CompositeReader.GetOffset(section.RelativeVirtualAddress);
        Dictionary<int, (int Begin, int Unwind, bool IsFunclet)> entries = new();
        uint? previousBegin = null;

        for (int offset = 0; offset < section.Size; offset += 128)
        {
            ReadOnlySpan<byte> group = image.Slice(tableOffset + offset, 128);
            Assert.True(group.Slice(24, 8).SequenceEqual(new byte[8]));
            uint baseIP = BinaryPrimitives.ReadUInt32LittleEndian(group);
            uint funcletBits = BinaryPrimitives.ReadUInt32LittleEndian(group.Slice(4));
            bool seenSkip = false;
            bool previousIsFunclet = false;
            for (int index = 0; index < 32; index++)
            {
                bool isFunclet = (funcletBits & (1u << index)) != 0;
                if (group[32 + index] == byte.MaxValue)
                {
                    Assert.NotEqual(0, index);
                    Assert.Equal(previousIsFunclet, isFunclet);
                    seenSkip = true;
                    continue;
                }

                Assert.False(seenSkip);
                uint begin = checked(baseIP + group[32 + index] + (uint)index * 4);
                if (previousBegin.HasValue)
                {
                    Assert.True(begin >= previousBegin.Value + 4);
                }
                previousBegin = begin;
                previousIsFunclet = isFunclet;
                uint high = (uint)(group[8 + index / 2] >> ((index & 1) * 4)) & 0xF;
                uint unwind = ((uint)group[64 + index] << 8) | group[96 + index];
                if (high == 0xF)
                {
                    Assert.NotEqual(31, index);
                    Assert.Equal(byte.MaxValue, group[32 + 31]);
                    unwind |= ((uint)group[64 + 31] << 24) | ((uint)group[96 + 31] << 16);
                    Assert.True(unwind >= 0xF0000);
                }
                else
                {
                    unwind |= high << 16;
                }
                Assert.InRange(unwind, 0u, checked((uint)gcInfo.Size - 1));
                entries.Add(offset / 4 + index,
                    (checked((int)begin), checked(gcInfo.RelativeVirtualAddress + (int)unwind), isFunclet));
            }
        }

        foreach (ReadyToRunMethod method in R2RAssert.GetAllMethods(reader))
        {
            foreach (RuntimeFunction function in method.RuntimeFunctions)
            {
                Assert.True(entries.TryGetValue(function.Id, out var expected));
                Assert.Equal(expected.Begin, function.StartAddress);
                Assert.Equal(expected.Unwind, function.UnwindRVA);
                Assert.Equal(expected.IsFunclet, function.WasmIsFunclet);
            }
        }

        AssertRuntimeFunctionEncodingBoundaries(reader, tableOffset);
    }

    private static void AssertRuntimeFunctionEncodingBoundaries(ReadyToRunReader reader, int tableOffset)
    {
        byte[] original = reader.Image.AsSpan(tableOffset, 128).ToArray();
        try
        {
            foreach (int index in new[] { 0, 1, 15, 16, 30, 31 })
            {
                foreach (uint unwind in new uint[] { 0, 0xEFFFF, 0xF0000, 0xFFFFF, 0x100000, 0x12345678 })
                {
                    Span<byte> group = reader.Image.AsSpan(tableOffset, 128);
                    group.Clear();
                    BinaryPrimitives.WriteUInt32LittleEndian(group, 0x100);
                    BinaryPrimitives.WriteUInt32LittleEndian(group.Slice(4), 1u << index);
                    bool escaped = unwind >= 0xF0000;
                    uint high = escaped ? 0xF : unwind >> 16;
                    group[8 + index / 2] = (byte)(high << ((index & 1) * 4));
                    group[64 + index] = (byte)(unwind >> 8);
                    group[96 + index] = (byte)unwind;
                    if (escaped && index != 31)
                    {
                        group[32 + 31] = byte.MaxValue;
                        group[64 + 31] = (byte)(unwind >> 24);
                        group[96 + 31] = (byte)(unwind >> 16);
                    }

                    if (escaped && index == 31)
                    {
                        Assert.Throws<BadImageFormatException>(() =>
                            reader.TryReadWasmRuntimeFunction(index, out _, out _, out _));
                        continue;
                    }

                    Assert.True(reader.TryReadWasmRuntimeFunction(index, out int begin, out int unwindRva, out bool isFunclet));
                    Assert.Equal(0x100 + index * 4, begin);
                    Assert.Equal(reader.ReadyToRunHeader.Sections[ReadyToRunSectionType.WasmGCInfo].RelativeVirtualAddress + (int)unwind, unwindRva);
                    Assert.True(isFunclet);
                    if ((index == 0 && unwind == 0x12345678) || (index == 31 && unwind == 0xEFFFF))
                    {
                        string dump = DumpSection(reader, reader.ReadyToRunHeader.Sections[ReadyToRunSectionType.RuntimeFunctions]);
                        Assert.Contains($"{index,7} | {begin,10} |   yes   | {unwindRva:X8}", dump);
                    }
                    group[32 + index] = byte.MaxValue;
                    Assert.False(reader.TryReadWasmRuntimeFunction(index, out _, out _, out _));
                }
            }

            Assert.Throws<BadImageFormatException>(() => reader.TryReadWasmRuntimeFunction(-1, out _, out _, out _));
            int entryCount = reader.ReadyToRunHeader.Sections[ReadyToRunSectionType.RuntimeFunctions].Size / 4;
            Assert.Throws<BadImageFormatException>(() => reader.TryReadWasmRuntimeFunction(entryCount, out _, out _, out _));
        }
        finally
        {
            original.CopyTo(reader.Image.AsSpan(tableOffset, 128));
        }
    }

    public static void AssertAuxiliaryEntryPoints(ReadyToRunReader reader, ReadyToRunReader unsplit, string assemblyPath,
        string? nodePath = null)
    {
        ReadyToRunSection metadataSection = reader.ReadyToRunHeader.Sections[ReadyToRunSectionType.AuxiliaryModuleMetadata];
        int metadataOffset = reader.GetOffset(metadataSection.RelativeVirtualAddress);
        AuxiliaryModuleMetadataSection metadata = new(reader, metadataOffset, metadataOffset + metadataSection.Size);
        AuxiliaryModuleEntry bodyModule = Assert.Single(metadata.Entries);
        Assert.Equal(AuxiliaryModuleMetadataSection.HeaderSize + AuxiliaryModuleMetadataSection.EntrySize, metadata.Size);
        Assert.Equal(0u, metadata.EntryPointsModuleActivationStatus);
        Assert.Equal(0u, bodyModule.ActivationStatus);

        // All deferred data travels in the auxiliary code module and is installed before activation.
        Assert.False(File.Exists(Path.ChangeExtension(reader.Filename, ".entrypoints.wasm")));
        byte[] primary = File.ReadAllBytes(reader.Filename);
        AuxiliaryData data = ReadAuxiliaryData(GetAuxiliaryModulePath(reader, bodyModule));
        byte[] payload = data.EntryPoints;
        Assert.Contains(payload, value => value != 0);

        List<DeferredRange> deferredRanges = AssertDeferredRuntimeFunctionData(reader, primary, metadata.PrimaryModuleMethodCount, data);
        Assert.True(data.RuntimeFunctions.Length > 0, "The fixture must exercise deferred runtime-function groups.");
        Assert.True(data.GCInfo.Length > 0, "The fixture must exercise deferred GC info.");
        ReadyToRunSection runtimeFunctions = reader.ReadyToRunHeader.Sections[ReadyToRunSectionType.RuntimeFunctions];

        ReadyToRunMethod[] primaryMethods = reader.Methods.Where(method => method.EntryPointRuntimeFunctionId >= 0).ToArray();
        Assert.NotEmpty(primaryMethods);
        foreach (ReadyToRunMethod method in primaryMethods)
        {
            Assert.InRange(method.EntryPointRuntimeFunctionId + method.RuntimeFunctionCount, 1, metadata.PrimaryModuleMethodCount);
            Assert.Equal(method.RuntimeFunctionCount, method.RuntimeFunctions.Count);
        }

        Assert.Single(reader.ReadyToRunAssemblyHeaders);
        ReadyToRunSection primaryTable = reader.ReadyToRunAssemblyHeaders[0].Sections[ReadyToRunSectionType.MethodDefEntryPoints];
        ReadyToRunSection auxiliaryTable = reader.ReadyToRunAssemblyHeaders[0].Sections[ReadyToRunSectionType.AuxiliaryMethodDefEntryPoints];
        int primaryTableRva = primaryTable.RelativeVirtualAddress;
        int auxiliaryTableRva = auxiliaryTable.RelativeVirtualAddress;
        int auxiliaryTableSize = auxiliaryTable.Size;
        Assert.True(auxiliaryTableSize > 0);

        (int sectionRva, int sectionOffset, int sectionSize) = FindWebcilSection(primary, auxiliaryTableRva);
        Assert.InRange(payload.Length, 1, sectionSize);
        Assert.All(primary.AsSpan(sectionOffset, sectionSize).ToArray(), value => Assert.Equal((byte)0, value));

        deferredRanges.Add(new DeferredRange(sectionRva, payload));
        SimpleAssemblyResolver resolver = new([assemblyPath, .. Directory.GetFiles(TestPaths.LibrariesDir, "*.dll")]);
        ReadyToRunReader activated = CreateActivatedReader(reader, primary, deferredRanges, resolver);
        foreach (int invalidCount in new[] { -1, ReadyToRunReader.GetWasmRuntimeFunctionCount(runtimeFunctions) + 1 })
        {
            byte[] invalidImage = (byte[])primary.Clone();
            BinaryPrimitives.WriteInt32LittleEndian(
                invalidImage.AsSpan(metadataOffset + 2 * sizeof(uint)), invalidCount);
            ReadyToRunReader invalid = new(resolver, reader.Filename, invalidImage);
            Assert.Throws<BadImageFormatException>(() => invalid.Methods.ToArray());
        }

        int auxiliaryTableOffset = activated.GetOffset(auxiliaryTableRva);
        Assert.InRange(auxiliaryTableOffset, sectionOffset, sectionOffset + sectionSize - auxiliaryTableSize);

        Dictionary<uint, uint> primaryDefinitions = ReadMethodDefEntries(reader, reader.GetOffset(primaryTableRva), primaryTable.Size,
            metadata.PrimaryModuleMethodCount, bodyModule.MethodCount, auxiliary: false, out _);
        Dictionary<uint, uint> auxiliaryDefinitions = ReadMethodDefEntries(activated, auxiliaryTableOffset, auxiliaryTableSize,
            metadata.PrimaryModuleMethodCount, bodyModule.MethodCount, auxiliary: true, out int auxiliaryFixups);
        Assert.NotEmpty(primaryDefinitions);
        Assert.NotEmpty(auxiliaryDefinitions);
        Assert.True(auxiliaryFixups > 0, "The auxiliary table must exercise independently serialized fixup blobs.");
        Assert.DoesNotContain(primaryDefinitions.Keys, auxiliaryDefinitions.ContainsKey);
        ReadyToRunSection controlRuntimeFunctions = unsplit.ReadyToRunHeader.Sections[ReadyToRunSectionType.RuntimeFunctions];
        int controlMethodCount = ReadyToRunReader.GetWasmRuntimeFunctionCount(controlRuntimeFunctions);
        ReadyToRunSection controlTable = unsplit.ReadyToRunAssemblyHeaders[0].Sections[ReadyToRunSectionType.MethodDefEntryPoints];
        Dictionary<uint, uint> controlDefinitions = ReadMethodDefEntries(unsplit, unsplit.GetOffset(controlTable.RelativeVirtualAddress),
            controlTable.Size, controlMethodCount, 0, auxiliary: false, out _);
        Assert.Equal(controlDefinitions.Keys.Order(), primaryDefinitions.Keys.Concat(auxiliaryDefinitions.Keys).Order());

        using (FileStream assembly = File.OpenRead(assemblyPath))
        using (System.Reflection.PortableExecutable.PEReader assemblyReader = new(assembly))
        {
            System.Reflection.Metadata.MetadataReader definitions = assemblyReader.GetMetadataReader();
            foreach (System.Reflection.Metadata.MethodDefinitionHandle handle in definitions.MethodDefinitions)
            {
                string name = definitions.GetString(definitions.GetMethodDefinition(handle).Name);
                uint index = (uint)System.Reflection.Metadata.Ecma335.MetadataTokens.GetRowNumber(handle) - 1;
                if (name == "FixupLeaf")
                {
                    Assert.True(primaryDefinitions.ContainsKey(index));
                    Assert.False(auxiliaryDefinitions.ContainsKey(index));
                }
                else if (name is "AddIntegers" or "ReadGenericTypeToken")
                {
                    // Generic definitions are represented only by their instantiations in the hash table.
                    Assert.False(primaryDefinitions.ContainsKey(index));
                    Assert.Equal(name == "AddIntegers", auxiliaryDefinitions.ContainsKey(index));
                }
            }
        }

        ReadyToRunSection auxiliaryInstances = reader.ReadyToRunHeader.Sections[ReadyToRunSectionType.AuxiliaryInstanceMethodEntryPoints];
        int auxiliaryInstancesRva = auxiliaryInstances.RelativeVirtualAddress;
        int auxiliaryInstancesSize = auxiliaryInstances.Size;
        int auxiliaryInstancesOffset = activated.GetOffset(auxiliaryInstancesRva);
        Assert.InRange(auxiliaryInstancesOffset, sectionOffset, sectionOffset + sectionSize - auxiliaryInstancesSize);
        ReadyToRunSection primaryInstances = reader.ReadyToRunHeader.Sections[ReadyToRunSectionType.InstanceMethodEntryPoints];
        Dictionary<string, (uint Id, byte Hash)> primaryInstanceEntries = ReadInstanceEntries(reader, resolver,
            reader.GetOffset(primaryInstances.RelativeVirtualAddress), primaryInstances.Size,
            metadata.PrimaryModuleMethodCount, bodyModule.MethodCount, auxiliary: false);
        Dictionary<string, (uint Id, byte Hash)> auxiliaryInstanceEntries = ReadInstanceEntries(activated, resolver,
            auxiliaryInstancesOffset, auxiliaryInstancesSize,
            metadata.PrimaryModuleMethodCount, bodyModule.MethodCount, auxiliary: true);
        Assert.DoesNotContain(primaryInstanceEntries.Keys, auxiliaryInstanceEntries.ContainsKey);
        Assert.Contains(primaryInstanceEntries.Keys, name => name.Contains("ReadGenericTypeToken", StringComparison.Ordinal));
        Assert.Contains(auxiliaryInstanceEntries.Keys, name => name.Contains("ReadColdGenericTypeToken", StringComparison.Ordinal));
        ReadyToRunSection controlInstances = unsplit.ReadyToRunHeader.Sections[ReadyToRunSectionType.InstanceMethodEntryPoints];
        Dictionary<string, (uint Id, byte Hash)> controlInstanceEntries = ReadInstanceEntries(unsplit, resolver,
            unsplit.GetOffset(controlInstances.RelativeVirtualAddress), controlInstances.Size, controlMethodCount, 0, auxiliary: false);
        Assert.Equal(controlInstanceEntries.Count, primaryInstanceEntries.Count + auxiliaryInstanceEntries.Count);
        foreach (KeyValuePair<string, (uint Id, byte Hash)> entry in primaryInstanceEntries.Concat(auxiliaryInstanceEntries))
        {
            Assert.True(controlInstanceEntries.TryGetValue(entry.Key, out (uint Id, byte Hash) control), entry.Key);
            Assert.Equal(control.Hash, entry.Value.Hash);
        }

        if (nodePath is not null)
        {
            AssertAuxiliaryActivation(nodePath, reader, deferredRanges, metadataSection.RelativeVirtualAddress, bodyModule);
        }
    }

    public static void AssertAuxiliaryRuntimeFunctionRange(ReadyToRunReader reader, string assemblyPath,
        int expectedPrimaryCount, int expectedAuxiliaryCount, string? nodePath)
    {
        ReadyToRunSection metadataSection = reader.ReadyToRunHeader.Sections[ReadyToRunSectionType.AuxiliaryModuleMetadata];
        int metadataOffset = reader.GetOffset(metadataSection.RelativeVirtualAddress);
        AuxiliaryModuleMetadataSection metadata = new(reader, metadataOffset, metadataOffset + metadataSection.Size);
        AuxiliaryModuleEntry bodyModule = Assert.Single(metadata.Entries);
        Assert.Equal(expectedPrimaryCount, metadata.PrimaryModuleMethodCount);

        // Auxiliary slot counts include the skip padding that completes the last RuntimeFunctions group,
        // so the auxiliary range always extends to the end of the table.
        ReadyToRunSection table = reader.ReadyToRunHeader.Sections[ReadyToRunSectionType.RuntimeFunctions];
        int tableCount = ReadyToRunReader.GetWasmRuntimeFunctionCount(table);
        Assert.InRange(bodyModule.MethodCount, expectedAuxiliaryCount, tableCount);
        Assert.Equal(tableCount, expectedPrimaryCount + bodyModule.MethodCount);

        ReadyToRunMethod[] primaryMethods = reader.Methods.Where(method => method.EntryPointRuntimeFunctionId >= 0).ToArray();
        Assert.Equal(expectedPrimaryCount, primaryMethods.Sum(method => method.RuntimeFunctionCount));
        foreach (ReadyToRunMethod method in primaryMethods)
        {
            Assert.InRange(method.EntryPointRuntimeFunctionId + method.RuntimeFunctionCount, 1, expectedPrimaryCount);
            Assert.Equal(method.RuntimeFunctionCount, method.RuntimeFunctions.Count);
        }

        byte[] primary = File.ReadAllBytes(reader.Filename);
        AuxiliaryData data = ReadAuxiliaryData(GetAuxiliaryModulePath(reader, bodyModule));
        List<DeferredRange> deferredRanges = AssertDeferredRuntimeFunctionData(reader, primary, expectedPrimaryCount, data);
        Assert.Empty(data.RuntimeFunctions);

        ReadyToRunSection auxiliaryTable =
            Assert.Single(reader.ReadyToRunAssemblyHeaders).Sections[ReadyToRunSectionType.AuxiliaryMethodDefEntryPoints];
        (int sectionRva, _, _) = FindWebcilSection(primary, auxiliaryTable.RelativeVirtualAddress);
        deferredRanges.Add(new DeferredRange(sectionRva, data.EntryPoints));
        SimpleAssemblyResolver resolver = new([assemblyPath, .. Directory.GetFiles(TestPaths.LibrariesDir, "*.dll")]);
        CreateActivatedReader(reader, primary, deferredRanges, resolver);

        if (nodePath is not null)
        {
            AssertAuxiliaryActivation(nodePath, reader, deferredRanges, metadataSection.RelativeVirtualAddress, bodyModule);
        }
    }

    /// <summary>
    /// Asserts that the RuntimeFunctions groups and GC info blobs deferred to the auxiliary module are the expected
    /// ranges and are zeroed in the primary module.
    /// </summary>
    /// <returns>The deferred ranges with the RVAs that activation copies them to.</returns>
    private static List<DeferredRange> AssertDeferredRuntimeFunctionData(ReadyToRunReader reader, byte[] primary,
        int primaryMethodCount, AuxiliaryData data)
    {
        const int GroupSize = 128;
        const int GroupEntryCount = 32;
        ReadyToRunSection table = reader.ReadyToRunHeader.Sections[ReadyToRunSectionType.RuntimeFunctions];
        int tableOffset = reader.GetOffset(table.RelativeVirtualAddress);

        // The runtime reads the group of the first auxiliary entry and the last group before activation,
        // so only whole groups strictly between them are deferred.
        int firstAuxiliaryGroup = primaryMethodCount / GroupEntryCount;
        int lastGroup = table.Size / GroupSize - 1;
        int deferredGroupCount = Math.Max(0, lastGroup - firstAuxiliaryGroup - 1);
        Assert.Equal(deferredGroupCount * GroupSize, data.RuntimeFunctions.Length);
        Assert.Contains(primary.AsSpan(tableOffset + firstAuxiliaryGroup * GroupSize, GroupSize).ToArray(), value => value != 0);
        Assert.Contains(primary.AsSpan(tableOffset + lastGroup * GroupSize, GroupSize).ToArray(), value => value != 0);
        int runtimeFunctionsRva = table.RelativeVirtualAddress + (firstAuxiliaryGroup + 1) * GroupSize;
        AssertZeroed(primary, reader.GetOffset(runtimeFunctionsRva), data.RuntimeFunctions.Length);

        // GC info blobs that only auxiliary methods reference are placed at the end of the section.
        ReadyToRunSection gcInfo = reader.ReadyToRunHeader.Sections[ReadyToRunSectionType.WasmGCInfo];
        Assert.InRange(data.GCInfo.Length, 0, gcInfo.Size - 1);
        int gcInfoRva = gcInfo.RelativeVirtualAddress + gcInfo.Size - data.GCInfo.Length;
        AssertZeroed(primary, reader.GetOffset(gcInfoRva), data.GCInfo.Length);

        return [new DeferredRange(runtimeFunctionsRva, data.RuntimeFunctions), new DeferredRange(gcInfoRva, data.GCInfo)];

        static void AssertZeroed(byte[] image, int offset, int length) =>
            Assert.All(image.AsSpan(offset, length).ToArray(), value => Assert.Equal((byte)0, value));
    }

    /// <summary>
    /// Creates a reader over the primary image as the runtime sees it after activation and validates its
    /// runtime functions.
    /// </summary>
    private static ReadyToRunReader CreateActivatedReader(ReadyToRunReader reader, byte[] primary,
        IEnumerable<DeferredRange> deferredRanges, SimpleAssemblyResolver resolver)
    {
        byte[] image = (byte[])primary.Clone();
        foreach (DeferredRange range in deferredRanges)
        {
            range.Payload.CopyTo(image, reader.GetOffset(range.Rva));
        }

        ReadyToRunReader activated = new(resolver, reader.Filename, image);
        AssertRuntimeFunctionGroups(activated);
        return activated;
    }

    private static string GetAuxiliaryModulePath(ReadyToRunReader reader, AuxiliaryModuleEntry entry)
    {
        ReadOnlySpan<byte> fileNameBytes = reader.Image.AsSpan(reader.GetOffset(entry.FilenameRva));
        string fileName = Encoding.UTF8.GetString(fileNameBytes[..fileNameBytes.IndexOf((byte)0)]);
        return Path.Combine(Path.GetDirectoryName(reader.Filename)!, fileName);
    }

    private readonly record struct AuxiliaryData(byte[] RuntimeFunctions, byte[] GCInfo, byte[] EntryPoints);

    private readonly record struct DeferredRange(int Rva, byte[] Payload);

    private static AuxiliaryData ReadAuxiliaryData(string path)
    {
        byte[] auxiliary = File.ReadAllBytes(path);
        Assert.True(TryGetWasmSectionBounds(auxiliary, WasmSectionKind.DataCount, out int offset, out int end));
        Assert.Equal(3u, ReadWasmUleb32(auxiliary, ref offset, end));
        Assert.Equal(end, offset);
        Assert.True(TryGetWasmSectionBounds(auxiliary, WasmSectionKind.Data, out offset, out end));
        Assert.Equal(3u, ReadWasmUleb32(auxiliary, ref offset, end));
        byte[] runtimeFunctions = ReadSegment();
        byte[] gcInfo = ReadSegment();
        byte[] entryPoints = ReadSegment();
        Assert.Equal(end, offset);
        return new AuxiliaryData(runtimeFunctions, gcInfo, entryPoints);

        byte[] ReadSegment()
        {
            Assert.Equal(1u, ReadWasmUleb32(auxiliary, ref offset, end)); // Passive.
            int length = checked((int)ReadWasmUleb32(auxiliary, ref offset, end));
            Assert.InRange(length, 0, end - offset);
            byte[] data = auxiliary.AsSpan(offset, length).ToArray();
            offset += length;
            return data;
        }
    }

    private static Dictionary<uint, uint> ReadMethodDefEntries(ReadyToRunReader reader, int offset, int size,
        int primaryCount, int auxiliaryCount, bool auxiliary, out int fixups)
    {
        NativeArray table = new(reader.ImageReader, (uint)offset);
        Dictionary<uint, uint> entries = new();
        fixups = 0;
        for (uint index = 0; index < table.GetCount(); index++)
        {
            int entryOffset = 0;
            if (table.TryGetAt(index, ref entryOffset))
            {
                entries.Add(index, ReadEntryPoint(reader, entryOffset, offset, size, primaryCount, auxiliaryCount, auxiliary, ref fixups));
            }
        }

        return entries;
    }

    private static Dictionary<string, (uint Id, byte Hash)> ReadInstanceEntries(ReadyToRunReader reader, SimpleAssemblyResolver resolver,
        int offset, int size, int primaryCount, int auxiliaryCount, bool auxiliary)
    {
        using FileStream coreLibrary = File.OpenRead(TestPaths.SystemPrivateCoreLibPath);
        using System.Reflection.PortableExecutable.PEReader coreLibraryReader = new(coreLibrary);
        NativeHashtable table = new(reader.ImageReader, new NativeParser(reader.ImageReader, (uint)offset), (uint)(offset + size));
        NativeHashtable.AllEntriesEnumerator entries = table.EnumerateAllEntries();
        Dictionary<string, (uint Id, byte Hash)> methods = new(StringComparer.Ordinal);
        int fixups = 0;
        for (NativeParser entry = entries.GetNext(); !entry.IsNull(); entry = entries.GetNext())
        {
            Assert.InRange((int)entry.Offset, offset, offset + size - 1);
            MetadataReader metadata = reader.GetGlobalMetadata()?.MetadataReader ?? coreLibraryReader.GetMetadataReader();
            SignatureDecoder decoder = new(resolver, new SignatureFormattingOptions(), metadata, reader, (int)entry.Offset);
            uint flags = decoder.ReadUInt();
            if ((flags & (uint)ReadyToRunMethodSigFlags.READYTORUN_METHOD_SIG_UpdateContext) == 0 &&
                (flags & (uint)ReadyToRunMethodSigFlags.READYTORUN_METHOD_SIG_OwnerType) != 0)
            {
                metadata = decoder.GetMetadataReaderFromModuleOverride()?.MetadataReader ?? metadata;
            }
            decoder = new(resolver, new SignatureFormattingOptions(), metadata, reader, (int)entry.Offset);
            string signature = decoder.ParseMethod();
            Assert.DoesNotContain("$$INVALID", signature, StringComparison.Ordinal);
            Assert.InRange(decoder.Offset, (int)entry.Offset + 1, offset + size - 1);
            uint id = ReadEntryPoint(reader, decoder.Offset, offset, size, primaryCount, auxiliaryCount, auxiliary, ref fixups);
            methods.Add(signature, (id, entry.LowHashcode));
        }

        return methods;
    }

    private static uint ReadEntryPoint(ReadyToRunReader reader, int offset, int tableOffset, int tableSize,
        int primaryCount, int auxiliaryCount, bool auxiliary, ref int fixups)
    {
        Assert.InRange(offset, tableOffset, tableOffset + tableSize - 1);
        uint encoded = 0;
        offset = (int)reader.ImageReader.DecodeUnsigned((uint)offset, ref encoded);
        uint id;
        if ((encoded & 1) != 0)
        {
            if ((encoded & 2) != 0)
            {
                uint distance = 0;
                reader.ImageReader.DecodeUnsigned((uint)offset, ref distance);
                offset -= checked((int)distance);
            }
            Assert.InRange(offset, tableOffset, tableOffset + tableSize - 1);
            int nextNibble = -1;
            uint tableIndex = ReadFixupUInt();
            while (true)
            {
                uint cell = ReadFixupUInt();
                while (true)
                {
                    Assert.InRange((int)tableIndex, 0, reader.ImportSections.Count - 1);
                    Assert.InRange((int)cell, 0, reader.ImportSections[(int)tableIndex].Entries.Count - 1);
                    uint delta = ReadFixupUInt();
                    if (delta == 0)
                        break;

                    cell += delta;
                }
                uint tableDelta = ReadFixupUInt();
                if (tableDelta == 0)
                    break;

                tableIndex += tableDelta;
            }
            fixups++;
            id = encoded >> 2;

            uint ReadFixupUInt()
            {
                uint value = 0;
                int nibble;
                do
                {
                    if (nextNibble < 0)
                    {
                        Assert.InRange(offset, tableOffset, tableOffset + tableSize - 1);
                        int packed = reader.Image[offset++];
                        nibble = packed & 15;
                        nextNibble = packed >> 4;
                    }
                    else
                    {
                        nibble = nextNibble;
                        nextNibble = -1;
                    }
                    value = checked((value << 3) + (uint)(nibble & 7));
                }
                while ((nibble & 8) != 0);

                return value;
            }
        }
        else
        {
            id = encoded >> 1;
        }
        Assert.InRange(id, auxiliary ? (uint)primaryCount : 0u, (uint)(auxiliary ? primaryCount + auxiliaryCount : primaryCount) - 1);

        return id;
    }

    private static (int Rva, int Offset, int Size) FindWebcilSection(byte[] primary, int rva)
    {
        Assert.True(TryGetWasmSectionBounds(primary, WasmSectionKind.Data, out int offset, out int end));
        Assert.Equal(2u, ReadWasmUleb32(primary, ref offset, end));
        Assert.Equal(1u, ReadWasmUleb32(primary, ref offset, end));
        int sizeLength = checked((int)ReadWasmUleb32(primary, ref offset, end));
        offset += sizeLength;
        Assert.Equal(0u, ReadWasmUleb32(primary, ref offset, end));
        AssertGlobalGetOffset(primary, ref offset, end, WebCilObjectWriter.ImageBaseGlobalIndex);
        _ = ReadWasmUleb32(primary, ref offset, end);
        int payloadOffset = offset;
        Assert.Equal(WebcilConstants.WEBCIL_MAGIC, BinaryPrimitives.ReadUInt32LittleEndian(primary.AsSpan(offset)));
        int sectionCount = BinaryPrimitives.ReadUInt16LittleEndian(primary.AsSpan(offset + 8));
        offset += BinaryPrimitives.ReadUInt16LittleEndian(primary.AsSpan(offset + 4)) >= 1 ? 32 : 28;
        for (int i = 0; i < sectionCount; i++, offset += 4 * sizeof(uint))
        {
            int sectionRva = BinaryPrimitives.ReadInt32LittleEndian(primary.AsSpan(offset + sizeof(uint)));
            int sectionSize = BinaryPrimitives.ReadInt32LittleEndian(primary.AsSpan(offset + 2 * sizeof(uint)));
            if (rva >= sectionRva && rva < sectionRva + sectionSize)
            {
                int rawOffset = BinaryPrimitives.ReadInt32LittleEndian(primary.AsSpan(offset + 3 * sizeof(uint)));
                return (sectionRva, payloadOffset + rawOffset, sectionSize);
            }
        }

        throw new BadImageFormatException($"No Webcil section contains RVA 0x{rva:X}.");
    }

    private static void AssertAuxiliaryActivation(string nodePath, ReadyToRunReader reader,
        IEnumerable<DeferredRange> deferredRanges, int metadataRva, AuxiliaryModuleEntry bodyModule)
    {
        const string Script = """
            const fs = require('node:fs');
            const assert = require('node:assert/strict');
            const c = JSON.parse(process.argv[2]);
            const primaryBytes = fs.readFileSync(c.primary);
            const bodyBytes = fs.readFileSync(c.bodies);
            for (const bytes of [primaryBytes, bodyBytes])
                assert.equal(WebAssembly.validate(bytes), true, 'emitted module must validate');
            const ranges = c.ranges.map(r => ({rva: r.rva, payload: Buffer.from(r.payload, 'base64')}));
            const modules = [primaryBytes, bodyBytes].map(b => new WebAssembly.Module(b));
            for (const [imageBase, tableBase] of [[0, 0], [0, 37], [65536, 0], [65536, 37]]) {
                    const memory = new WebAssembly.Memory({initial: Math.ceil((imageBase + primaryBytes.length) / 65536) + 2});
                    const table = new WebAssembly.Table({initial: tableBase + c.tableBase + c.methodCount + 16, element: 'anyfunc'});
                    const imports = {};
                    for (const module of modules) {
                        for (const i of WebAssembly.Module.imports(module)) {
                            const target = imports[i.module] ??= {};
                            if (i.name in target) continue;
                            switch (i.kind) {
                                case 'function': target[i.name] = () => { throw Error('unexpected imported call: ' + i.name); }; break;
                                case 'memory': target[i.name] = memory; break;
                                case 'table': target[i.name] = table; break;
                                case 'tag': target[i.name] = new WebAssembly.Tag({parameters: []}); break;
                                case 'global':
                                    target[i.name] = new WebAssembly.Global({value: 'i32', mutable: ['__stack_pointer', '__async_continuation'].includes(i.name)},
                                        i.name === '__memory_base' ? imageBase : i.name === '__table_base' ? tableBase : 0);
                                    break;
                                default: throw Error('unexpected import kind: ' + i.kind);
                            }
                        }
                    }
                    new WebAssembly.Instance(modules[0], imports);
                    const auxiliary = new WebAssembly.Instance(modules[1], imports);
                    const bytes = new Uint8Array(memory.buffer);
                    const view = new DataView(memory.buffer);
                    const status = imageBase + c.metadataRva + c.headerSize + c.statusOffset;
                    const entryPointsStatus = imageBase + c.metadataRva + c.entryPointsStatusOffset;
                    const contents = r => Buffer.from(bytes.slice(imageBase + r.rva, imageBase + r.rva + r.payload.length));
                    const slots = () => Array.from({length: c.methodCount}, (_, i) => table.get(tableBase + c.tableBase + i));
                    const primarySlots = Array.from({length: c.tableBase}, (_, i) => table.get(tableBase + i));
                    assert.equal(view.getUint32(status, true), 0);
                    assert.equal(view.getUint32(entryPointsStatus, true), 0);
                    for (const r of ranges)
                        assert.ok(contents(r).every(b => b === 0));
                    assert.ok(slots().every(f => f === null));

                    // Any nonzero status is already active, not just the value one.
                    view.setUint32(status, 2, true);
                    const before = Buffer.from(bytes);
                    auxiliary.exports.ActivateModule();
                    assert.deepEqual(Buffer.from(bytes), before);
                    assert.equal(view.getUint32(entryPointsStatus, true), 0);
                    assert.ok(slots().every(f => f === null));

                    view.setUint32(status, 0, true);
                    auxiliary.exports.ActivateModule();
                    assert.equal(view.getUint32(status, true), 1);
                    assert.equal(view.getUint32(entryPointsStatus, true), 1);
                    for (const r of ranges)
                        assert.deepEqual(contents(r), r.payload);
                    assert.ok(slots().every(f => typeof f === 'function'));
                    assert.deepEqual(Array.from({length: c.tableBase}, (_, i) => table.get(tableBase + i)), primarySlots);

                    // A second activation must not overwrite data modified by the host.
                    for (const r of ranges.filter(r => r.payload.length !== 0))
                        bytes[imageBase + r.rva] ^= 0xff;
                    const activated = Buffer.from(bytes);
                    const activatedSlots = slots();
                    for (let repeat = 0; repeat < 2; repeat++)
                        auxiliary.exports.ActivateModule();
                    assert.deepEqual(Buffer.from(bytes), activated);
                    assert.deepEqual(slots(), activatedSlots);
            }
            console.log('validated emitted modules; passed 4 activation base combinations');
            """;
        ProcessStartInfo start = new(nodePath)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        start.ArgumentList.Add("--experimental-wasm-exnref");
        start.ArgumentList.Add("-");
        start.ArgumentList.Add(JsonSerializer.Serialize(new
        {
            primary = reader.Filename,
            bodies = GetAuxiliaryModulePath(reader, bodyModule),
            ranges = deferredRanges.Select(range => new { rva = range.Rva, payload = Convert.ToBase64String(range.Payload) }),
            metadataRva,
            headerSize = AuxiliaryModuleMetadataSection.HeaderSize,
            statusOffset = 3 * sizeof(uint),
            entryPointsStatusOffset = sizeof(uint),
            tableBase = bodyModule.RelativeTableBase,
            methodCount = bodyModule.MethodCount,
        }));
        using Process process = Process.Start(start)!;
        System.Threading.Tasks.Task<string> standardOutput = process.StandardOutput.ReadToEndAsync();
        System.Threading.Tasks.Task<string> standardError = process.StandardError.ReadToEndAsync();
        process.StandardInput.Write(Script);
        process.StandardInput.Close();
        bool exited = process.WaitForExit(60_000);
        if (!exited)
        {
            process.Kill(entireProcessTree: true);
            process.WaitForExit();
        }
        Assert.True(exited, "Node did not finish validating auxiliary module activation within 60 seconds.");
        Assert.True(process.ExitCode == 0, $"Node validation failed:\n{standardOutput.Result}\n{standardError.Result}");
        Assert.Contains("passed 4 activation base combinations", standardOutput.Result, StringComparison.Ordinal);
    }

    public static void AssertFrameIdentityPrologs(WebcilImageReader reader)
    {
        ReadOnlySpan<byte> image = reader.GetEntireImage().AsSpan();
        Assert.True(TryGetWasmFunctionNameSubsection(image, out int nameOffset, out int nameEnd));
        uint nameCount = ReadWasmUleb32(image, ref nameOffset, nameEnd);
        Dictionary<uint, string> names = new();
        for (uint i = 0; i < nameCount; i++)
        {
            uint index = ReadWasmUleb32(image, ref nameOffset, nameEnd);
            names.Add(index, ReadWasmName(image, ref nameOffset, nameEnd));
        }

        uint importedFunctions = 0;
        foreach (WasmImportIndex import in ReadWasmImports(reader).Values)
        {
            if (import.Kind == WasmImportKind.Function)
                importedFunctions++;
        }

        Assert.True(TryGetWasmSectionBounds(image, WasmSectionKind.Code, out int offset, out int end));
        uint functionCount = ReadWasmUleb32(image, ref offset, end);
        int rootCount = 0;
        int funcletCount = 0;
        for (uint i = 0; i < functionCount; i++)
        {
            uint size = ReadWasmUleb32(image, ref offset, end);
            int bodyEnd = checked(offset + (int)size);
            Assert.InRange(bodyEnd, offset, end);
            string name = names[importedFunctions + i];
            ReadOnlySpan<byte> body = image.Slice(offset, (int)size);
            ReadOnlySpan<byte> prolog = body.Slice(0, Math.Min(body.Length, 64));
            if (name.Contains("SumStaticData", StringComparison.Ordinal))
            {
                // The signature is (SP, index, PEP); the identity store must use the PEP.
                Assert.True(prolog.IndexOf(new byte[] { 0x20, 0x02, 0x36, 0x00, 0x00 }) >= 0,
                    $"Expected an incoming PEP identity store in {name}.");
                rootCount++;
            }
            if (name.Contains("SumWithFinally", StringComparison.Ordinal) &&
                prolog.IndexOf(new byte[] { 0x20, 0x01, 0x41, 0x02, 0x6A, 0x36, 0x00, 0x00 }) >= 0)
            {
                funcletCount++;
            }
            offset = bodyEnd;
        }
        Assert.Equal(1, rootCount);
        Assert.Equal(1, funcletCount);
    }

    public static void AssertWebcilSegmentLayout(WebcilImageReader reader, bool isComponentStub)
    {
        Assert.True(reader.IsWasmWrapped);
        Assert.True(WasmIndexSpacesHaveExpectedEntries(reader, out string diagnostic), diagnostic);

        ReadOnlySpan<byte> image = reader.GetEntireImage().AsSpan();
        Assert.True(image.Length >= 8 &&
            image.Slice(0, 8) is [0x00, 0x61, 0x73, 0x6D, 0x01, 0x00, 0x00, 0x00],
            "Expected wasm magic and version at the start of the image");

        uint definedFunctionCount = ReadWasmSectionEntryCount(reader, WasmSectionKind.Function);
        Assert.True(definedFunctionCount > 0, "Expected functions in the Webcil wrapper");
        if (isComponentStub)
        {
            // Component forwarding stubs contain no compiled methods, only the two host-called stubs.
            Assert.Equal(2u, definedFunctionCount);
        }

        Dictionary<string, WasmExportIndex> exports = ReadWasmExports(reader);
        string[] actualFunctionExports = exports
            .Where(export => export.Value.Kind == WasmImportKind.Function)
            .Select(export => export.Key)
            .Order(StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(["getWebcilSize", "patchWebcilHeader"], actualFunctionExports);

        Assert.True(
            TryGetWasmSectionBounds(image, WasmSectionKind.Global, out int offset, out int end),
            "Global section not found in the wasm image");
        Assert.Equal(1u, ReadWasmUleb32(image, ref offset, end)); // webcilVersion
        Assert.Equal((byte)0x7F, ReadWasmByte(image, ref offset, end)); // i32
        Assert.Equal((byte)0x00, ReadWasmByte(image, ref offset, end)); // const
        Assert.Equal((byte)0x41, ReadWasmByte(image, ref offset, end)); // i32.const
        Assert.Equal((uint)WebcilConstants.WASM_WRAPPER_VERSION_SELF_INSTALLING, ReadWasmUleb32(image, ref offset, end));
        Assert.Equal((byte)0x0B, ReadWasmByte(image, ref offset, end));
        Assert.Equal(end, offset);

        Assert.True(
            TryGetWasmSectionBounds(image, WasmSectionKind.Element, out offset, out end),
            "Element section not found in the wasm image");
        Assert.Equal(1u, ReadWasmUleb32(image, ref offset, end));
        Assert.Equal(0u, ReadWasmUleb32(image, ref offset, end)); // active, table 0
        AssertGlobalGetOffset(image, ref offset, end, WebCilObjectWriter.TableBaseGlobalIndex);

        uint elementCount = ReadWasmUleb32(image, ref offset, end);
        if (isComponentStub)
            Assert.Equal(0u, elementCount);
        for (uint slot = 0; slot < elementCount; slot++)
        {
            // There are no imported functions. Multiple table slots may reference one definition.
            uint functionIndex = ReadWasmUleb32(image, ref offset, end);
            Assert.InRange(functionIndex, 0u, definedFunctionCount - 1);
            Assert.NotEqual(exports["getWebcilSize"].Index, functionIndex);
            Assert.NotEqual(exports["patchWebcilHeader"].Index, functionIndex);
        }
        Assert.Equal(end, offset);

        Assert.True(
            TryGetWasmSectionBounds(image, WasmSectionKind.Data, out offset, out end),
            "Data section not found in the wasm image");
        Assert.Equal(2u, ReadWasmUleb32(image, ref offset, end));
        Assert.Equal(1u, ReadWasmUleb32(image, ref offset, end)); // passive size metadata

        uint sizesLength = ReadWasmUleb32(image, ref offset, end);
        Assert.InRange(sizesLength, 8u, (uint)(end - offset));
        uint payloadSize = BinaryPrimitives.ReadUInt32LittleEndian(image.Slice(offset, sizeof(uint)));
        uint tableSize = BinaryPrimitives.ReadUInt32LittleEndian(image.Slice(offset + sizeof(uint), sizeof(uint)));
        Assert.Equal(Math.Max(1u, elementCount), tableSize);
        offset += checked((int)sizesLength);

        Assert.Equal(0u, ReadWasmUleb32(image, ref offset, end)); // active, memory 0
        AssertGlobalGetOffset(image, ref offset, end, WebCilObjectWriter.ImageBaseGlobalIndex);

        uint payloadLength = ReadWasmUleb32(image, ref offset, end);
        Assert.Equal(payloadSize, payloadLength);
        Assert.Equal(0, offset % WebCilObjectWriter.WebcilSectionAlignment);
        Assert.Equal((long)end, offset + (long)payloadLength);
    }

    private static void AssertGlobalGetOffset(
        ReadOnlySpan<byte> image,
        ref int offset,
        int end,
        int expectedGlobalIndex)
    {
        Assert.Equal((byte)0x23, ReadWasmByte(image, ref offset, end));
        Assert.Equal((uint)expectedGlobalIndex, ReadWasmUleb32(image, ref offset, end));
        Assert.Equal((byte)0x0B, ReadWasmByte(image, ref offset, end));
    }

    public static bool HasExpectedAsyncResumeInfoFixups(ReadyToRunReader reader, out string diagnostic)
    {
        if (!reader.ReadyToRunHeader.Sections.TryGetValue(
                ReadyToRunSectionType.WasmAsyncResumeInfo, out ReadyToRunSection section))
        {
            diagnostic = "The Wasm async resume info fixup section was not found.";
            return false;
        }

        ReadOnlySpan<byte> image = reader.CompositeReader.GetEntireImage().AsSpan();
        int offset = reader.CompositeReader.GetOffset(section.RelativeVirtualAddress);
        int end = checked(offset + section.Size);
        uint chunkCount = ReadWasmUleb32(image, ref offset, end);
        if (chunkCount != 2)
        {
            diagnostic = $"Found {chunkCount} async resume info fixup chunks; expected 2.";
            return false;
        }

        const uint ExpectedFixupsPerChunk = 3;
        const uint ExpectedStride = 8;
        uint currentFixupRva = 0;
        uint previousMethodVirtualIP = 0;

        for (uint chunkIndex = 0; chunkIndex < chunkCount; chunkIndex++)
        {
            currentFixupRva += ReadWasmUleb32(image, ref offset, end);
            uint fixupCount = ReadWasmUleb32(image, ref offset, end);
            uint fixupStride = ReadWasmUleb32(image, ref offset, end);
            if (fixupCount != ExpectedFixupsPerChunk || fixupStride != ExpectedStride)
            {
                diagnostic =
                    $"Chunk {chunkIndex} encoded count {fixupCount}, stride {fixupStride}; " +
                    $"expected count {ExpectedFixupsPerChunk}, stride {ExpectedStride}.";
                return false;
            }

            int firstFixupOffset = reader.CompositeReader.GetOffset(checked((int)currentFixupRva));
            uint methodVirtualIP = BinaryPrimitives.ReadUInt32LittleEndian(image.Slice(firstFixupOffset, sizeof(uint)));
            if ((methodVirtualIP & 1) != 0 || (chunkIndex != 0 && methodVirtualIP <= previousMethodVirtualIP))
            {
                diagnostic =
                    $"Chunk {chunkIndex} contains invalid method-relative virtual IP {methodVirtualIP}; " +
                    $"previous value was {previousMethodVirtualIP}.";
                return false;
            }

            for (uint fixupIndex = 1; fixupIndex < fixupCount; fixupIndex++)
            {
                int fixupOffset = reader.CompositeReader.GetOffset(
                    checked((int)(currentFixupRva + fixupIndex * fixupStride)));
                uint actualVirtualIP =
                    BinaryPrimitives.ReadUInt32LittleEndian(image.Slice(fixupOffset, sizeof(uint)));
                if (actualVirtualIP != methodVirtualIP)
                {
                    diagnostic =
                        $"Chunk {chunkIndex}, fixup {fixupIndex} contains virtual IP {actualVirtualIP}; " +
                        $"expected {methodVirtualIP}.";
                    return false;
                }
            }

            previousMethodVirtualIP = methodVirtualIP;
            currentFixupRva += (fixupCount - 1) * fixupStride + sizeof(uint);
        }

        diagnostic = "The Wasm async resume info fixup table has the expected chunks and method-relative virtual IP values.";
        return true;
    }

    /// <summary>
    /// Returns true if any WASM function body in the image contains a <c>global.get</c> of the
    /// given ABI well-known-global index (the <c>global.get</c> opcode <c>0x23</c> followed
    /// by the minimally encoded ULEB128 index).
    /// </summary>
    /// <remarks>
    /// The wasm JIT references only the three ABI well-known globals (0 = stack pointer, 1 = image base,
    /// 2 = table base) through padded relocations. The R2R object writer self-resolves and shrinks those
    /// relocations, so after compilation the instruction contains the fixed index in its minimal form,
    /// e.g. image base -&gt; <c>23 01</c> and table base -&gt; <c>23 02</c>. This is a regression smoke
    /// check for that self-resolution: it scans raw instruction bytes and does not decode wasm
    /// instruction boundaries.
    /// </remarks>
    public static bool WasmImageContainsWellKnownGlobalGet(WebcilImageReader reader, int wellKnownGlobalIndex)
    {
        // The well-known globals are 0/1/2, which all fit in a single ULEB128 byte.
        Debug.Assert((uint)wellKnownGlobalIndex <= 0x7F,
            $"Only single-byte well-known-global indices are supported; got {wellKnownGlobalIndex}.");

        Span<byte> pattern = stackalloc byte[2];
        pattern[0] = 0x23;
        pattern[1] = (byte)wellKnownGlobalIndex;

        for (int functionIndex = 0; ; functionIndex++)
        {
            WebcilImageReader.WasmFunctionInfo? body = reader.GetWasmFunctionBody(functionIndex);
            if (body is null)
                break;

            ReadOnlySpan<byte> instructions = body.Value.Image.AsSpan().Slice(
                body.Value.InstructionOffset, body.Value.InstructionLength);
            if (instructions.IndexOf(pattern) >= 0)
                return true;
        }

        return false;
    }

    public static bool MethodsShareFunctionDefinitionButRetainTableSlots(
        ReadyToRunReader reader,
        string firstMethodName,
        string secondMethodName,
        out string diagnostic) =>
        MethodsHaveExpectedFunctionDefinitionSharing(
            reader,
            firstMethodName,
            secondMethodName,
            shouldShare: true,
            out diagnostic);

    public static bool MethodsRetainDistinctFunctionDefinitionsAndTableSlots(
        ReadyToRunReader reader,
        string firstMethodName,
        string secondMethodName,
        out string diagnostic) =>
        MethodsHaveExpectedFunctionDefinitionSharing(
            reader,
            firstMethodName,
            secondMethodName,
            shouldShare: false,
            out diagnostic);

    private static bool MethodsHaveExpectedFunctionDefinitionSharing(
        ReadyToRunReader reader,
        string firstMethodName,
        string secondMethodName,
        bool shouldShare,
        out string diagnostic)
    {
        List<ReadyToRunMethod> methods = R2RAssert.GetAllMethods(reader);
        ReadyToRunMethod firstMethod = methods.Single(method =>
            method.SignatureString.Contains(firstMethodName, StringComparison.Ordinal));
        ReadyToRunMethod secondMethod = methods.Single(method =>
            method.SignatureString.Contains(secondMethodName, StringComparison.Ordinal));

        int firstSlot = checked((int)reader.WasmMinFunctionTableIndex + firstMethod.EntryPointRuntimeFunctionId);
        int secondSlot = checked((int)reader.WasmMinFunctionTableIndex + secondMethod.EntryPointRuntimeFunctionId);
        if (firstSlot == secondSlot)
        {
            diagnostic = $"Methods unexpectedly share runtime-function/table slot {firstSlot}.";
            return false;
        }

        var webcilReader = (WebcilImageReader)reader.CompositeReader;
        uint[] functionIndices = ReadWasmElementFunctionIndices(webcilReader);
        if ((uint)firstSlot >= (uint)functionIndices.Length || (uint)secondSlot >= (uint)functionIndices.Length)
        {
            diagnostic =
                $"Method slots {firstSlot} and {secondSlot} are outside the {functionIndices.Length}-entry element segment.";
            return false;
        }

        uint firstFunction = functionIndices[firstSlot];
        uint secondFunction = functionIndices[secondSlot];
        if ((firstFunction == secondFunction) != shouldShare)
        {
            diagnostic =
                $"Method slots {firstSlot} and {secondSlot} reference " +
                $"{(firstFunction == secondFunction ? "the same" : "different")} function definitions " +
                $"{firstFunction} and {secondFunction}; expected them to " +
                $"{(shouldShare ? "share" : "remain distinct")}.";
            return false;
        }

        uint functionCount = ReadWasmSectionEntryCount(webcilReader, WasmSectionKind.Function);
        if (shouldShare && functionCount >= functionIndices.Length)
        {
            diagnostic =
                $"Found {functionCount} function definitions for {functionIndices.Length} table slots; " +
                "expected at least one folded definition.";
            return false;
        }

        diagnostic =
            $"Methods retain slots {firstSlot} and {secondSlot}, referencing function definitions " +
            $"{firstFunction} and {secondFunction}; " +
            $"the image has {functionCount} definitions and {functionIndices.Length} slots.";
        return true;
    }

    public static bool StringThunksShareFunctionDefinitionButRetainTableSlots(
        ReadyToRunReader reader,
        string firstLookupString,
        string secondLookupString,
        out string diagnostic)
    {
        Dictionary<string, uint> thunkSlots = ReadStringThunkSlots(reader);
        if (!thunkSlots.TryGetValue(firstLookupString, out uint firstSlot) ||
            !thunkSlots.TryGetValue(secondLookupString, out uint secondSlot))
        {
            diagnostic =
                $"Could not find string thunks '{firstLookupString}' and '{secondLookupString}'. " +
                $"Found: [{string.Join(", ", thunkSlots.Keys)}]";
            return false;
        }

        if (firstSlot == secondSlot)
        {
            diagnostic = $"String thunks unexpectedly share table slot {firstSlot}.";
            return false;
        }

        var webcilReader = (WebcilImageReader)reader.CompositeReader;
        uint[] functionIndices = ReadWasmElementFunctionIndices(webcilReader);
        if (firstSlot >= (uint)functionIndices.Length || secondSlot >= (uint)functionIndices.Length)
        {
            diagnostic =
                $"String thunk slots {firstSlot} and {secondSlot} are outside the " +
                $"{functionIndices.Length}-entry element segment.";
            return false;
        }

        uint firstFunction = functionIndices[firstSlot];
        uint secondFunction = functionIndices[secondSlot];
        if (firstFunction != secondFunction)
        {
            diagnostic =
                $"String thunk slots {firstSlot} and {secondSlot} reference different function definitions " +
                $"{firstFunction} and {secondFunction}.";
            return false;
        }

        diagnostic =
            $"String thunks retain slots {firstSlot} and {secondSlot}, both referencing function definition {firstFunction}.";
        return true;
    }

    public static bool WasmImageHasFunctionNameSection(WebcilImageReader reader) =>
        TryGetWasmFunctionNameSubsection(reader.GetEntireImage().AsSpan(), out _, out _);

    public static bool WasmSymbolMapHasExpectedFunctionNames(ReadyToRunReader reader, out string diagnostic)
    {
        var webcilReader = (WebcilImageReader)reader.CompositeReader;
        Dictionary<(string Module, string Name), WasmImportIndex> imports = ReadWasmImports(webcilReader);
        uint importedFunctionCount = CountWasmImports(imports, WasmImportKind.Function);
        uint definedFunctionCount = ReadWasmSectionEntryCount(webcilReader, WasmSectionKind.Function);
        return WasmSymbolMapHasExpectedFunctionNames(reader.Filename, importedFunctionCount + definedFunctionCount, out diagnostic);
    }

    private static bool WasmSymbolMapHasExpectedFunctionNames(string modulePath, uint expectedCount, out string diagnostic)
    {
        string symbolMapPath = Path.ChangeExtension(modulePath, ".symbols");

        if (!File.Exists(symbolMapPath))
        {
            diagnostic = $"WASM symbol map was not found: {symbolMapPath}";
            return false;
        }

        uint expectedIndex = 0;
        foreach (string line in File.ReadLines(symbolMapPath))
        {
            int separator = line.IndexOf(':');
            if (separator <= 0 ||
                !uint.TryParse(line.AsSpan(0, separator), NumberStyles.None, CultureInfo.InvariantCulture, out uint index) ||
                index != expectedIndex ||
                separator == line.Length - 1)
            {
                diagnostic = $"Invalid WASM symbol map entry {expectedIndex}: '{line}'.";
                return false;
            }

            expectedIndex++;
        }

        if (expectedIndex != expectedCount)
        {
            diagnostic = $"WASM symbol map contains {expectedIndex} functions; expected {expectedCount}.";
            return false;
        }
        diagnostic = $"WASM symbol map contains the expected {expectedCount} indexed function names.";
        diagnostic = $"WASM symbol map contains the expected {expectedCount} indexed function names.";
        return true;
    }

    /// <summary>
    /// Returns true if the default Webcil imports and defined section entries occupy the expected
    /// indices in their respective WASM external-kind index spaces.
    /// </summary>
    public static bool WasmIndexSpacesHaveExpectedEntries(WebcilImageReader reader, out string diagnostic)
    {
        if (!reader.IsWasmWrapped)
        {
            diagnostic = "Expected a WASM-wrapped Webcil image.";
            return false;
        }

        Dictionary<(string Module, string Name), WasmImportIndex> imports = ReadWasmImports(reader);
        (string Name, WasmImportKind Kind, uint Index)[] expectedImports =
        [
            ("__stack_pointer", WasmImportKind.Global, 0),
            ("__memory_base", WasmImportKind.Global, 1),
            ("__table_base", WasmImportKind.Global, 2),
            ("__async_continuation", WasmImportKind.Global, 3),
            ("__indirect_function_table", WasmImportKind.Table, 0),
            ("memory", WasmImportKind.Memory, 0),
            ("__coreclr_wasm_rtlrestorecontext_tag", WasmImportKind.Tag, 0),
        ];

        var failures = new List<string>();
        foreach ((string name, WasmImportKind expectedKind, uint expectedIndex) in expectedImports)
        {
            if (!imports.TryGetValue(("webcil", name), out WasmImportIndex actual))
            {
                failures.Add($"Expected import 'webcil.{name}' was not found.");
            }
            else if (actual.Kind != expectedKind || actual.Index != expectedIndex)
            {
                failures.Add(
                    $"Import 'webcil.{name}' was {actual.Kind} index {actual.Index}; " +
                    $"expected {expectedKind} index {expectedIndex}.");
            }
        }

        uint importedFunctionCount = CountWasmImports(imports, WasmImportKind.Function);
        uint importedTableCount = CountWasmImports(imports, WasmImportKind.Table);
        uint importedMemoryCount = CountWasmImports(imports, WasmImportKind.Memory);
        uint importedGlobalCount = CountWasmImports(imports, WasmImportKind.Global);
        uint importedTagCount = CountWasmImports(imports, WasmImportKind.Tag);

        CheckImportCount(WasmImportKind.Function, importedFunctionCount, 0, failures);
        CheckImportCount(WasmImportKind.Table, importedTableCount, 1, failures);
        CheckImportCount(WasmImportKind.Memory, importedMemoryCount, 1, failures);
        CheckImportCount(WasmImportKind.Global, importedGlobalCount, 4, failures);
        CheckImportCount(WasmImportKind.Tag, importedTagCount, 1, failures);

        uint definedFunctionCount = ReadWasmSectionEntryCount(reader, WasmSectionKind.Function);
        uint definedTableCount = ReadWasmSectionEntryCount(reader, WasmSectionKind.Table);
        uint definedMemoryCount = ReadWasmSectionEntryCount(reader, WasmSectionKind.Memory);
        uint definedGlobalCount = ReadWasmSectionEntryCount(reader, WasmSectionKind.Global);
        uint definedTagCount = ReadWasmSectionEntryCount(reader, WasmSectionKind.Tag);
        Dictionary<string, WasmExportIndex> exports = ReadWasmExports(reader);

        CheckSectionEntryCount(WasmSectionKind.Table, definedTableCount, 0, failures);
        CheckSectionEntryCount(WasmSectionKind.Memory, definedMemoryCount, 0, failures);
        CheckSectionEntryCount(WasmSectionKind.Global, definedGlobalCount, 1, failures);
        CheckSectionEntryCount(WasmSectionKind.Tag, definedTagCount, 0, failures);

        CheckWasmExport(exports, "table", WasmImportKind.Table, 0, failures);
        // webcilVersion is the first global defined in the module (not imported), so it's index should be the count of imported globals
        CheckWasmExport(exports, "webcilVersion", WasmImportKind.Global, importedGlobalCount, failures);
        CheckFunctionExports(exports, importedFunctionCount, definedFunctionCount, failures);
        CheckFunctionNames(reader, importedFunctionCount, definedFunctionCount, failures);

        diagnostic = failures.Count == 0
            ? "WASM imports, definitions, exports, names, and instruction references use the expected per-kind indices."
            : string.Join(Environment.NewLine, failures);
        return failures.Count == 0;
    }

    private static uint CountWasmImports(
        Dictionary<(string Module, string Name), WasmImportIndex> imports,
        WasmImportKind kind)
    {
        uint count = 0;
        foreach (WasmImportIndex import in imports.Values)
        {
            if (import.Kind == kind)
                count++;
        }

        return count;
    }

    private static void CheckImportCount(
        WasmImportKind kind,
        uint actualCount,
        uint expectedCount,
        List<string> failures)
    {
        if (actualCount != expectedCount)
            failures.Add($"Found {actualCount} {kind} imports; expected {expectedCount}.");
    }

    private static void CheckSectionEntryCount(
        WasmSectionKind section,
        uint actualCount,
        uint expectedCount,
        List<string> failures)
    {
        if (actualCount != expectedCount)
            failures.Add($"Found {actualCount} entries in the WASM {section} section; expected {expectedCount}.");
    }

    private static void CheckWasmExport(
        Dictionary<string, WasmExportIndex> exports,
        string name,
        WasmImportKind expectedKind,
        uint expectedIndex,
        List<string> failures)
    {
        if (!exports.TryGetValue(name, out WasmExportIndex actual))
        {
            failures.Add($"Expected WASM export '{name}' was not found.");
        }
        else if (actual.Kind != expectedKind || actual.Index != expectedIndex)
        {
            failures.Add(
                $"WASM export '{name}' was {actual.Kind} index {actual.Index}; " +
                $"expected {expectedKind} index {expectedIndex}.");
        }
    }

    private static void CheckFunctionExports(
        Dictionary<string, WasmExportIndex> exports,
        uint importedFunctionCount,
        uint definedFunctionCount,
        List<string> failures)
    {
        // Only the host-called stubs are exported. Exporting every compiled function counts towards
        // the engine's effective-type-size limit and makes a framework-sized composite unloadable;
        // function names live in the name section instead, which CheckFunctionNames verifies.
        // Every image needs the same two stubs: getWebcilSize, and patchWebcilHeader to record the table base.
        List<string> exportedFunctions = exports
            .Where(export => export.Value.Kind == WasmImportKind.Function)
            .Select(export => export.Key)
            .Order(StringComparer.Ordinal)
            .ToList();

        string[] expectedExports = ["getWebcilSize", "patchWebcilHeader"];
        if (!exportedFunctions.SequenceEqual(expectedExports, StringComparer.Ordinal))
        {
            failures.Add(
                $"Expected exactly the stub function exports [{string.Join(", ", expectedExports)}]; " +
                $"found [{string.Join(", ", exportedFunctions)}].");
            return;
        }

        foreach (string name in exportedFunctions)
        {
            uint index = exports[name].Index;
            if (index < importedFunctionCount || index >= importedFunctionCount + definedFunctionCount)
            {
                failures.Add(
                    $"Function export '{name}' has index {index}, outside the defined-function range " +
                    $"[{importedFunctionCount}, {importedFunctionCount + definedFunctionCount}).");
            }
        }
    }

    /// <summary>
    /// Verifies the <c>name</c> custom section names every defined function, since it is the only
    /// record of function names once they are no longer carried by the export table.
    /// </summary>
    private static void CheckFunctionNames(
        WebcilImageReader reader,
        uint importedFunctionCount,
        uint definedFunctionCount,
        List<string> failures)
    {
        ReadOnlySpan<byte> image = reader.GetEntireImage().AsSpan();
        if (!TryGetWasmFunctionNameSubsection(image, out int offset, out int subsectionEnd))
        {
            failures.Add("WASM image does not contain a 'name' custom section with a function-name subsection.");
            return;
        }

        uint count = ReadWasmUleb32(image, ref offset, subsectionEnd);
        if (count != definedFunctionCount)
        {
            failures.Add($"Name section names {count} functions for {definedFunctionCount} function-section entries.");
            return;
        }

        long previousIndex = -1;
        for (uint i = 0; i < count; i++)
        {
            uint index = ReadWasmUleb32(image, ref offset, subsectionEnd);
            string name = ReadWasmName(image, ref offset, subsectionEnd);

            // Names must cover the defined-function range exactly. Checking only the ordering and
            // the lower bound would accept a uniformly shifted map, which is precisely the
            // off-by-one this section has to be trusted not to have.
            uint expectedIndex = importedFunctionCount + i;
            if (index != expectedIndex)
            {
                failures.Add(
                    $"Name section entry {i} names function index {index}; expected {expectedIndex} " +
                    $"after {importedFunctionCount} function imports.");
                return;
            }

            if (index <= previousIndex)
            {
                failures.Add($"Name section entries are not sorted and unique by index ({index} follows {previousIndex}).");
                return;
            }

            if (name.Length == 0)
            {
                failures.Add($"Name section entry for function index {index} has an empty name.");
                return;
            }

            previousIndex = index;
        }

        if (offset != subsectionEnd)
        {
            failures.Add("WASM name section function subsection contains trailing data.");
        }
    }

    private static bool TryGetWasmFunctionNameSubsection(
        ReadOnlySpan<byte> image,
        out int subsectionOffset,
        out int subsectionEnd)
    {
        subsectionOffset = 0;
        subsectionEnd = 0;

        if (image.Length < 8)
            throw new BadImageFormatException("WASM image is shorter than its magic and version header.");

        int offset = 8;
        while (offset < image.Length)
        {
            byte sectionId = ReadWasmByte(image, ref offset, image.Length);
            uint sectionSize = ReadWasmUleb32(image, ref offset, image.Length);
            if (sectionSize > int.MaxValue || sectionSize > image.Length - offset)
                throw new BadImageFormatException($"WASM section {sectionId} extends beyond the image boundary.");

            int sectionEnd = offset + (int)sectionSize;
            if (sectionId == 0) // custom
            {
                int cursor = offset;
                if (ReadWasmName(image, ref cursor, sectionEnd) == "name")
                {
                    // Subsections are ordered by id; the function-name subsection is id 1.
                    while (cursor < sectionEnd)
                    {
                        byte subsectionId = ReadWasmByte(image, ref cursor, sectionEnd);
                        uint subsectionSize = ReadWasmUleb32(image, ref cursor, sectionEnd);
                        if (subsectionSize > sectionEnd - cursor)
                            throw new BadImageFormatException("WASM name subsection extends beyond its section.");

                        if (subsectionId == 1)
                        {
                            subsectionOffset = cursor;
                            subsectionEnd = cursor + (int)subsectionSize;
                            return true;
                        }

                        cursor += (int)subsectionSize;
                    }
                }
            }

            offset = sectionEnd;
        }

        return false;
    }

    private static void AssertProducersAndBuildId(ReadOnlySpan<byte> image)
    {
        Assert.True(TryGetWasmCustomSection(
            image,
            "producers",
            out int producersStart,
            out int producersEnd,
            out int producersPayload,
            out int producersPayloadEnd));
        string expectedVersion = typeof(WebCilObjectWriter).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()!
            .InformationalVersion;

        int offset = producersPayload;
        Assert.Equal(2u, ReadWasmUleb32(image, ref offset, producersPayloadEnd));
        (string Field, string Name)[] expectedProducers =
        [
            ("processed-by", "WebCIL"),
            ("sdk", ".NET"),
        ];
        foreach ((string field, string name) in expectedProducers)
        {
            Assert.Equal(field, ReadWasmName(image, ref offset, producersPayloadEnd));
            Assert.Equal(1u, ReadWasmUleb32(image, ref offset, producersPayloadEnd));
            Assert.Equal(name, ReadWasmName(image, ref offset, producersPayloadEnd));
            Assert.Equal(expectedVersion, ReadWasmName(image, ref offset, producersPayloadEnd));
        }
        Assert.Equal(producersPayloadEnd, offset);

        Assert.True(TryGetWasmCustomSection(
            image,
            "build_id",
            out int buildIdStart,
            out int buildIdEnd,
            out int buildIdPayload,
            out int buildIdPayloadEnd));
        Assert.Equal(producersEnd, buildIdStart);
        Assert.Equal(image.Length, buildIdEnd);

        offset = buildIdPayload;
        Assert.Equal((uint)SHA256.HashSizeInBytes, ReadWasmUleb32(image, ref offset, buildIdPayloadEnd));
        ReadOnlySpan<byte> buildId = image[offset..buildIdPayloadEnd];
        Span<byte> expectedBuildId = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(image[..producersStart], expectedBuildId);
        Assert.True(buildId.SequenceEqual(expectedBuildId));
    }

    private static bool TryGetWasmCustomSection(
        ReadOnlySpan<byte> image,
        string expectedName,
        out int sectionStart,
        out int sectionEnd,
        out int payloadStart,
        out int payloadEnd)
    {
        sectionStart = 0;
        sectionEnd = 0;
        payloadStart = 0;
        payloadEnd = 0;

        if (image.Length < 8)
            throw new BadImageFormatException("WASM image is shorter than its magic and version header.");

        int offset = 8;
        bool found = false;
        while (offset < image.Length)
        {
            int currentSectionStart = offset;
            byte sectionId = ReadWasmByte(image, ref offset, image.Length);
            uint sectionSize = ReadWasmUleb32(image, ref offset, image.Length);
            if (sectionSize > int.MaxValue || sectionSize > image.Length - offset)
                throw new BadImageFormatException($"WASM section {sectionId} extends beyond the image boundary.");

            int currentSectionEnd = offset + (int)sectionSize;
            if (sectionId == 0) // custom
            {
                int cursor = offset;
                if (ReadWasmName(image, ref cursor, currentSectionEnd) == expectedName)
                {
                    if (found)
                        throw new BadImageFormatException($"WASM image contains multiple '{expectedName}' custom sections.");

                    found = true;
                    sectionStart = currentSectionStart;
                    sectionEnd = currentSectionEnd;
                    payloadStart = cursor;
                    payloadEnd = currentSectionEnd;
                }
            }

            offset = currentSectionEnd;
        }

        return found;
    }

    private static Dictionary<(string Module, string Name), WasmImportIndex> ReadWasmImports(WebcilImageReader reader)
    {
        ReadOnlySpan<byte> image = reader.GetEntireImage().AsSpan();
        if (image.Length < 8)
            throw new BadImageFormatException("WASM image is shorter than its magic and version header.");

        int offset = 8;
        while (offset < image.Length)
        {
            byte sectionId = ReadWasmByte(image, ref offset, image.Length);
            uint sectionSize = ReadWasmUleb32(image, ref offset, image.Length);
            if (sectionSize > int.MaxValue || sectionSize > image.Length - offset)
                throw new BadImageFormatException($"WASM section {sectionId} extends beyond the image boundary.");

            int sectionEnd = offset + (int)sectionSize;
            if (sectionId == (byte)WasmSectionKind.Import)
                return ReadWasmImportSection(image, ref offset, sectionEnd);

            offset = sectionEnd;
        }

        throw new BadImageFormatException("WASM image does not contain an import section.");
    }

    private static uint ReadWasmSectionEntryCount(WebcilImageReader reader, WasmSectionKind section)
    {
        ReadOnlySpan<byte> image = reader.GetEntireImage().AsSpan();
        if (!TryGetWasmSectionBounds(image, section, out int offset, out int sectionEnd))
            return 0;

        return ReadWasmUleb32(image, ref offset, sectionEnd);
    }

    private static uint[] ReadWasmElementFunctionIndices(WebcilImageReader reader)
    {
        ReadOnlySpan<byte> image = reader.GetEntireImage().AsSpan();
        if (!TryGetWasmSectionBounds(image, WasmSectionKind.Element, out int offset, out int sectionEnd))
        {
            throw new BadImageFormatException("WASM image does not contain an element section.");
        }

        uint segmentCount = ReadWasmUleb32(image, ref offset, sectionEnd);
        if (segmentCount != 1)
        {
            throw new BadImageFormatException($"Expected one WASM element segment; found {segmentCount}.");
        }

        uint flags = ReadWasmUleb32(image, ref offset, sectionEnd);
        if (flags != 0)
        {
            throw new BadImageFormatException("Expected an active table-0 WASM element segment.");
        }
        if (ReadWasmByte(image, ref offset, sectionEnd) != 0x23
            || ReadWasmUleb32(image, ref offset, sectionEnd) != (uint)WebCilObjectWriter.TableBaseGlobalIndex
            || ReadWasmByte(image, ref offset, sectionEnd) != 0x0B)
        {
            throw new BadImageFormatException("Expected the WASM element segment at the imported table base.");
        }

        uint elementCount = ReadWasmUleb32(image, ref offset, sectionEnd);
        var functionIndices = new uint[checked((int)elementCount)];
        for (int i = 0; i < functionIndices.Length; i++)
        {
            functionIndices[i] = ReadWasmUleb32(image, ref offset, sectionEnd);
        }

        if (offset != sectionEnd)
        {
            throw new BadImageFormatException("Unexpected trailing data in the WASM element section.");
        }

        return functionIndices;
    }

    private static Dictionary<string, uint> ReadStringThunkSlots(ReadyToRunReader reader)
    {
        ReadyToRunImportSection.ImportSectionEntry entry = reader.ImportSections
            .Where(section => section.Entries is not null)
            .SelectMany(section => section.Entries)
            .Single(entry => entry.Signature?.FixupKind == ReadyToRunFixupKind.InjectStringThunks);

        ReadOnlySpan<byte> image = reader.Image;
        int offset = entry.GetSignatureOffset(reader);
        if (image[offset++] != (byte)ReadyToRunFixupKind.InjectStringThunks)
        {
            throw new BadImageFormatException("Invalid InjectStringThunks signature.");
        }

        var thunkSlots = new Dictionary<string, uint>(StringComparer.Ordinal);
        while (image[offset] != 0)
        {
            int terminator = image[offset..].IndexOf((byte)0);
            if (terminator < 0)
            {
                throw new BadImageFormatException("Unterminated InjectStringThunks key.");
            }

            string lookupString = System.Text.Encoding.UTF8.GetString(image.Slice(offset, terminator));
            offset += terminator + 1;
            uint slot = BinaryPrimitives.ReadUInt32LittleEndian(image.Slice(offset, sizeof(uint)));
            offset += sizeof(uint);
            thunkSlots.Add(lookupString, slot);
        }

        return thunkSlots;
    }

    private static Dictionary<string, WasmExportIndex> ReadWasmExports(WebcilImageReader reader) =>
        ReadWasmExports(reader.GetEntireImage().AsSpan());

    private static Dictionary<string, WasmExportIndex> ReadWasmExports(ReadOnlySpan<byte> image)
    {
        if (!TryGetWasmSectionBounds(image, WasmSectionKind.Export, out int offset, out int sectionEnd))
            throw new BadImageFormatException("WASM image does not contain an export section.");

        uint exportCount = ReadWasmUleb32(image, ref offset, sectionEnd);
        var exports = new Dictionary<string, WasmExportIndex>();
        for (uint i = 0; i < exportCount; i++)
        {
            string name = ReadWasmName(image, ref offset, sectionEnd);
            byte kindValue = ReadWasmByte(image, ref offset, sectionEnd);
            if (kindValue >= (byte)WasmImportKind.Count)
                throw new BadImageFormatException($"Invalid WASM export kind {kindValue}.");

            uint index = ReadWasmUleb32(image, ref offset, sectionEnd);
            if (!exports.TryAdd(name, new WasmExportIndex((WasmImportKind)kindValue, index)))
                throw new BadImageFormatException($"Duplicate WASM export '{name}'.");
        }

        if (offset != sectionEnd)
            throw new BadImageFormatException("WASM export section contains trailing data.");

        return exports;
    }

    private static bool TryGetWasmSectionBounds(
        ReadOnlySpan<byte> image,
        WasmSectionKind expectedSection,
        out int sectionOffset,
        out int sectionEnd)
    {
        if (image.Length < 8)
            throw new BadImageFormatException("WASM image is shorter than its magic and version header.");

        int offset = 8;
        while (offset < image.Length)
        {
            byte sectionId = ReadWasmByte(image, ref offset, image.Length);
            uint sectionSize = ReadWasmUleb32(image, ref offset, image.Length);
            if (sectionSize > int.MaxValue || sectionSize > image.Length - offset)
                throw new BadImageFormatException($"WASM section {sectionId} extends beyond the image boundary.");

            int currentSectionEnd = offset + (int)sectionSize;
            if (sectionId == (byte)expectedSection)
            {
                sectionOffset = offset;
                sectionEnd = currentSectionEnd;
                return true;
            }

            offset = currentSectionEnd;
        }

        sectionOffset = 0;
        sectionEnd = 0;
        return false;
    }

    private static Dictionary<(string Module, string Name), WasmImportIndex> ReadWasmImportSection(
        ReadOnlySpan<byte> image,
        ref int offset,
        int sectionEnd)
    {
        uint importCount = ReadWasmUleb32(image, ref offset, sectionEnd);
        uint[] nextIndices = new uint[(int)WasmImportKind.Count];
        var imports = new Dictionary<(string Module, string Name), WasmImportIndex>();

        for (uint i = 0; i < importCount; i++)
        {
            string module = ReadWasmName(image, ref offset, sectionEnd);
            string name = ReadWasmName(image, ref offset, sectionEnd);
            byte kindValue = ReadWasmByte(image, ref offset, sectionEnd);
            if (kindValue >= (byte)WasmImportKind.Count)
                throw new BadImageFormatException($"Invalid WASM import kind {kindValue}.");

            var kind = (WasmImportKind)kindValue;
            uint index = nextIndices[kindValue]++;

            switch (kind)
            {
                case WasmImportKind.Function:
                    ReadWasmUleb32(image, ref offset, sectionEnd);
                    break;
                case WasmImportKind.Table:
                    SkipWasmRefType(image, ref offset, sectionEnd);
                    SkipWasmLimits(image, ref offset, sectionEnd);
                    break;
                case WasmImportKind.Memory:
                    SkipWasmLimits(image, ref offset, sectionEnd);
                    break;
                case WasmImportKind.Global:
                    SkipWasmValueType(image, ref offset, sectionEnd);
                    ReadWasmByte(image, ref offset, sectionEnd);
                    break;
                case WasmImportKind.Tag:
                    if (ReadWasmByte(image, ref offset, sectionEnd) != 0)
                        throw new BadImageFormatException("WASM exception tag import has a non-zero attribute.");
                    ReadWasmUleb32(image, ref offset, sectionEnd);
                    break;
            }

            if (!imports.TryAdd((module, name), new WasmImportIndex(kind, index)))
                throw new BadImageFormatException($"Duplicate WASM import '{module}.{name}'.");
        }

        if (offset != sectionEnd)
            throw new BadImageFormatException("WASM import section contains trailing data.");

        return imports;
    }

    private static string ReadWasmName(ReadOnlySpan<byte> image, ref int offset, int end)
    {
        uint length = ReadWasmUleb32(image, ref offset, end);
        if (length > int.MaxValue || length > end - offset)
            throw new BadImageFormatException("WASM import name extends beyond the import section.");

        string name = Encoding.UTF8.GetString(image.Slice(offset, (int)length));
        offset += (int)length;
        return name;
    }

    private static byte ReadWasmByte(ReadOnlySpan<byte> image, ref int offset, int end)
    {
        if (offset >= end)
            throw new BadImageFormatException("Unexpected end of WASM data.");

        return image[offset++];
    }

    private static uint ReadWasmUleb32(ReadOnlySpan<byte> image, ref int offset, int end)
    {
        uint result = 0;
        for (int shift = 0; shift < 35; shift += 7)
        {
            byte value = ReadWasmByte(image, ref offset, end);
            if (shift == 28 && (value & 0xF0) != 0)
                throw new BadImageFormatException("Invalid 32-bit WASM ULEB128 value.");

            result |= (uint)(value & 0x7F) << shift;
            if ((value & 0x80) == 0)
                return result;
        }

        throw new BadImageFormatException("Invalid 32-bit WASM ULEB128 value.");
    }

    private static void SkipWasmValueType(ReadOnlySpan<byte> image, ref int offset, int end)
    {
        byte valueType = ReadWasmByte(image, ref offset, end);
        if (valueType >= 0x7B && valueType <= 0x7F)
            return;

        offset--;
        SkipWasmRefType(image, ref offset, end);
    }

    private static void SkipWasmRefType(ReadOnlySpan<byte> image, ref int offset, int end)
    {
        byte refType = ReadWasmByte(image, ref offset, end);
        if (refType >= 0x69 && refType <= 0x74)
            return;

        if (refType is not 0x63 and not 0x64)
            throw new BadImageFormatException($"Invalid WASM reference type 0x{refType:X2}.");

        byte heapType = ReadWasmByte(image, ref offset, end);
        if (heapType >= 0x69 && heapType <= 0x74)
            return;

        offset--;
        if (ReadWasmSleb33(image, ref offset, end) < 0)
            throw new BadImageFormatException("WASM reference type has a negative heap type index.");
    }

    private static long ReadWasmSleb33(ReadOnlySpan<byte> image, ref int offset, int end)
    {
        long result = 0;
        int shift = 0;
        byte value;
        do
        {
            value = ReadWasmByte(image, ref offset, end);
            result |= (long)(value & 0x7F) << shift;
            shift += 7;
            if (shift > 35)
                throw new BadImageFormatException("Invalid 33-bit WASM SLEB128 value.");
        }
        while ((value & 0x80) != 0);

        if ((value & 0x40) != 0 && shift < 64)
            result |= -1L << shift;

        return result;
    }

    private static void SkipWasmLimits(ReadOnlySpan<byte> image, ref int offset, int end)
    {
        uint flags = ReadWasmUleb32(image, ref offset, end);
        ReadWasmUleb32(image, ref offset, end);
        if ((flags & 0x01) != 0)
            ReadWasmUleb32(image, ref offset, end);
    }

    private enum WasmSectionKind : byte
    {
        Type = 1,
        Import = 2,
        Function = 3,
        Table = 4,
        Memory = 5,
        Global = 6,
        Export = 7,
        Element = 9,
        Code = 10,
        Data = 11,
        DataCount = 12,
        Tag = 13,
    }

    private enum WasmImportKind : byte
    {
        Function,
        Table,
        Memory,
        Global,
        Tag,
        Count,
    }

    private readonly struct WasmImportIndex
    {
        public WasmImportIndex(WasmImportKind kind, uint index)
        {
            Kind = kind;
            Index = index;
        }

        public WasmImportKind Kind { get; }
        public uint Index { get; }
    }

    private readonly struct WasmExportIndex
    {
        public WasmExportIndex(WasmImportKind kind, uint index)
        {
            Kind = kind;
            Index = index;
        }

        public WasmImportKind Kind { get; }
        public uint Index { get; }
    }
}
