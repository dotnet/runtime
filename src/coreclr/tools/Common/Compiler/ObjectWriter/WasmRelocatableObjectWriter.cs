// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using ILCompiler.DependencyAnalysis;
using Internal.JitInterface;
using Internal.Text;
#if !READYTORUN
using Internal.TypeSystem.TypesDebugInfo;
#endif
using ILCompiler.DependencyAnalysis.Wasm;
using System.Linq;

namespace ILCompiler.ObjectWriter
{
    // https://github.com/WebAssembly/tool-conventions/blob/main/Linking.md
    internal enum WasmSymbolKind : byte
    {
        Function = 0, // SYMTAB_FUNCTION
        Data = 1, // SYMTAB_DATA
        Global = 2, // SYMTAB_GLOBAL
        Section = 3, // SYMTAB_SECTION
        Tag = 4, // SYMTAB_EVENT
        Table = 5, // SYMTAB_TABLE
    }

    [Flags]
    internal enum WasmSymbolFlags : uint
    {
        None = 0,
        BindingLocal = 0x2, // WASM_SYM_BINDING_LOCAL
        Undefined = 0x10, // WASM_SYM_UNDEFINED
        Exported = 0x20, // WASM_SYM_EXPORTED
        ExplicitName = 0x40, // WASM_SYM_EXPLICIT_NAME
    }

    internal enum WasmLinkingSubsection : byte
    {
        SegmentInfo = 5, // WASM_SEGMENT_INFO
        SymbolTable = 8, // WASM_SYMBOL_TABLE
    }

    internal enum WasmRelocationType : byte
    {
        FunctionIndexLeb = 0, // R_WASM_FUNCTION_INDEX_LEB
        TableIndexSleb = 1, // R_WASM_TABLE_INDEX_SLEB
        TableIndexI32 = 2, // R_WASM_TABLE_INDEX_I32
        MemoryAddrLeb = 3, // R_WASM_MEMORY_ADDR_LEB
        MemoryAddrSleb = 4, // R_WASM_MEMORY_ADDR_SLEB
        MemoryAddrI32 = 5, // R_WASM_MEMORY_ADDR_I32
        TypeIndexLeb = 6, // R_WASM_TYPE_INDEX_LEB
        GlobalIndexLeb = 7, // R_WASM_GLOBAL_INDEX_LEB
        FunctionOffsetI32 = 8, // R_WASM_FUNCTION_OFFSET_I32
        SectionOffsetI32 = 9, // R_WASM_SECTION_OFFSET_I32
        TagIndexLeb = 10, // R_WASM_TAG_INDEX_LEB
        MemoryAddrRelSleb = 11, // R_WASM_MEMORY_ADDR_REL_SLEB
        TableIndexRelSleb = 12, // R_WASM_TABLE_INDEX_REL_SLEB
        GlobalIndexI32 = 13, // R_WASM_GLOBAL_INDEX_I32
        MemoryAddrLeb64 = 14, // R_WASM_MEMORY_ADDR_LEB64
        MemoryAddrSleb64 = 15, // R_WASM_MEMORY_ADDR_SLEB64
        MemoryAddrI64 = 16, // R_WASM_MEMORY_ADDR_I64
        MemoryAddrRelSleb64 = 17, // R_WASM_MEMORY_ADDR_REL_SLEB64
        TableIndexSleb64 = 18, // R_WASM_TABLE_INDEX_SLEB64
        TableIndexI64 = 19, // R_WASM_TABLE_INDEX_I64
        TableNumberLeb = 20, // R_WASM_TABLE_NUMBER_LEB
        MemoryAddrTlsSleb = 21, // R_WASM_MEMORY_ADDR_TLS_SLEB
        FunctionOffsetI64 = 22, // R_WASM_FUNCTION_OFFSET_I64
        MemoryAddrLocrelI32 = 23, // R_WASM_MEMORY_ADDR_LOCREL_I32
        TableIndexRelSleb64 = 24, // R_WASM_TABLE_INDEX_REL_SLEB64
        MemoryAddrTlsSleb64 = 25, // R_WASM_MEMORY_ADDR_TLS_SLEB64
        FunctionIndexI32 = 26, // R_WASM_FUNCTION_INDEX_I32
    }

    internal static class WasmRelocationTypeExtensions
    {
        /// <summary>Gets a value that indicates whether a relocation of this type is followed by an addend.</summary>
        public static bool HasAddend(this WasmRelocationType type) => type is
            WasmRelocationType.MemoryAddrLeb or WasmRelocationType.MemoryAddrSleb or WasmRelocationType.MemoryAddrI32 or
            WasmRelocationType.FunctionOffsetI32 or WasmRelocationType.SectionOffsetI32 or WasmRelocationType.MemoryAddrRelSleb or
            WasmRelocationType.MemoryAddrLeb64 or WasmRelocationType.MemoryAddrSleb64 or WasmRelocationType.MemoryAddrI64 or
            WasmRelocationType.MemoryAddrRelSleb64 or WasmRelocationType.MemoryAddrTlsSleb or WasmRelocationType.FunctionOffsetI64 or
            WasmRelocationType.MemoryAddrLocrelI32 or WasmRelocationType.MemoryAddrTlsSleb64;
    }

    internal sealed partial class WasmRelocatableObjectWriter : WasmObjectWriter
    {
#if READYTORUN
        private protected override string WasmProducerName => "Crossgen2";
#else
        private protected override string WasmProducerName => "ILCompiler";
#endif

        private readonly InstructionSetSupport _instructionSetSupport;
        private readonly bool _is64Bit;
        private readonly bool _dataOnly;
        private WasmDataSection _dataSection;
#if !READYTORUN
        private DwarfBuilder _dwarfBuilder;
        private SectionWriter _pdataSectionWriter;
        private SectionWriter _xdataSectionWriter;
        private uint _nextVirtualIP = 1; // Zero marks an invalid stack frame.
        private readonly Dictionary<Utf8String, uint> _methodStartVirtualIPs = new();
        private static readonly Utf8String RestoreContextTagName = new("__nativeaot_wasm_restore_context_tag");
        private static readonly ObjectNodeSection HydrationTargetSection = new(".bss.hydrated", SectionType.Uninitialized);
#endif

        private const uint LinkingVersion = 2;

        private readonly Dictionary<Utf8String, int> _linkingSymbolIndices = new();
        private readonly Dictionary<int, List<SymbolicRelocation>> _relocations = new();
        private readonly Dictionary<int, long> _functionOffsets = new();

        public WasmRelocatableObjectWriter(NodeFactory factory, ObjectWritingOptions options, InstructionSetSupport instructionSetSupport, OutputInfoBuilder outputInfoBuilder = null) : base(factory, options, outputInfoBuilder)
        {
            _instructionSetSupport = instructionSetSupport;
            _is64Bit = factory.Target.PointerSize == 8;
        }

        private WasmRelocatableObjectWriter(bool is64Bit)
        {
            _is64Bit = is64Bit;
            _dataOnly = true;
        }

        public static void EmitDataObject(Stream output, string symbol, byte[] contents, bool is64Bit)
        {
            var writer = new WasmRelocatableObjectWriter(is64Bit);
            SectionWriter section = writer.GetOrCreateSection(ObjectNodeSection.ReadOnlyDataSection);
            section.EmitAlignment(sizeof(int));
            section.EmitSymbolDefinition(new Utf8String(symbol), size: contents.Length, global: true);
            section.EmitData(contents);
            writer.EmitSectionsAndLayout();
            writer.EmitSymbolTable();
            writer.EmitObjectFile(output);
        }

        private protected override ObjectNodeSection GetEmitSection(ObjectNodeSection section)
        {
#if !READYTORUN
            if (section == ObjectNodeSection.HydrationTargetSection)
            {
                // wasm-ld omits zero-initialized segments whose names start with ".bss".
                return HydrationTargetSection;
            }
#endif

            if (section == ObjectNodeSection.TextSection ||
                section == ObjectNodeSection.ManagedCodeUnixContentSection ||
                section == ObjectNodeSection.ManagedCodeWindowsContentSection)
            {
                return ObjectNodeSection.WasmCodeSection;
            }

            return section;
        }

        private protected override void EmitSectionsAndLayout()
        {
#if !READYTORUN
            if (_options.HasFlag(ObjectWritingOptions.GenerateUnwindInfo))
            {
                _pdataSectionWriter.WriteLittleEndian<uint>(_nextVirtualIP);
                _pdataSectionWriter.WriteLittleEndian<uint>(0);
                _pdataSectionWriter.EmitSymbolDefinition(new Utf8String("__pdata_end"), global: true);
            }
#endif

            List<IWasmDataSegment> dataSegments = new();
            foreach (SectionDataEmitter section in _sections.Sections)
            {
                if (section is WasmDataSegmentEmitter dataSegment)
                {
                    dataSegments.Add(dataSegment);
                }
            }

            if (dataSegments.Count == 0)
            {
                return;
            }

            SectionWriter writer = GetOrCreateSection(WasmObjectNodeSection.DataCountSection);
            writer.WriteULEB128((ulong)dataSegments.Count);
            _dataSection = new WasmDataSection(dataSegments, new Utf8String("data"));
        }

        private protected override void EmitObjectFile(Stream outputFileStream)
        {
            Debug.Assert(outputFileStream.CanSeek, $"EmitObjectFile requires seekable output stream");

            FinalizeSectionEntryCounts();
            _dataSection?.AssignSegmentLayout();

            List<IWasmSection> sections = new();
            foreach (int index in SectionEmitOrder)
            {
                if (_sections[index] is IWasmSection section)
                {
                    sections.Add(section);
                }
            }

            int dataSectionIndex = sections.Count;
            if (_dataSection is not null)
            {
                sections.Add(_dataSection);
            }

            foreach (SectionDataEmitter section in _sections.Sections)
            {
                if (section is WasmCustomSection customSection)
                {
                    sections.Add(customSection);
                }
            }

            Dictionary<int, int> fileSectionIndices = new();
            for (int i = 0; i < sections.Count; i++)
            {
                if (sections[i] is SectionDataEmitter section)
                {
                    fileSectionIndices.Add(section.SectionIndex, i);
                }
            }

            using MemoryStream linking = CreateLinkingSection(fileSectionIndices);
            sections.Add(new WasmCustomSection(linking, new Utf8String("linking"), sections.Count));
            using MemoryStream producers = CreateProducersSectionPayload();
            // Metadata custom sections are not linkable sections. Emit them after the mandatory
            // linking section without adding it to the linking symbol table or relocation bookkeeping.
            sections.Add(new WasmCustomSection(producers, new Utf8String("producers"), sections.Count));
            using MemoryStream targetFeatures = CreateTargetFeaturesSectionPayload();
            sections.Add(new WasmCustomSection(targetFeatures, new Utf8String("target_features"), sections.Count));
            Dictionary<int, (string Name, MemoryStream Entries, int Count)> relocationSections = new();
            try
            {
                foreach ((int sectionIndex, List<SymbolicRelocation> relocations) in _relocations)
                {
                    SectionDataEmitter section = _sections[sectionIndex];
                    (int contentOffset, int targetSectionIndex, string name) = section switch
                    {
                        WasmCustomSection customSection => (
                            0,
                            fileSectionIndices[sectionIndex],
                            $"reloc.{customSection.SectionName}"),
                        WasmSection wasmSection => (
                            wasmSection.ContentPrefixSize,
                            fileSectionIndices[sectionIndex],
                            "reloc.CODE"),
                        WasmDataSegmentEmitter segment => (
                            _dataSection.GetSegmentContentOffset(segment),
                            dataSectionIndex,
                            "reloc.DATA"),
                        _ => throw new UnreachableException(),
                    };
                    if (!relocationSections.TryGetValue(targetSectionIndex, out var relocationSection))
                    {
                        relocationSection = (name, new MemoryStream(), 0);
                        relocationSections.Add(targetSectionIndex, relocationSection);
                    }
                    int relocationCount = WriteRelocationEntries(section, contentOffset, relocations, relocationSection.Entries);
                    relocationSections[targetSectionIndex] = (relocationSection.Name, relocationSection.Entries, relocationSection.Count + relocationCount);
                }

                foreach ((int targetSectionIndex, var relocationSection) in relocationSections)
                {
                    if (relocationSection.Count == 0)
                    {
                        continue;
                    }

                    sections.Add(new WasmRelocationSection(
                        relocationSection.Entries,
                        new Utf8String(relocationSection.Name),
                        sections.Count,
                        targetSectionIndex,
                        relocationSection.Count));
                }

                EmitWasmHeader(outputFileStream);
                foreach (IWasmSection section in sections)
                {
                    section.EmitToStream(outputFileStream);
                }
            }
            finally
            {
                foreach (var relocationSection in relocationSections.Values)
                {
                    relocationSection.Entries.Dispose();
                }
            }
        }

        private bool Is64Bit => _is64Bit;

        private MemoryStream CreateTargetFeaturesSectionPayload()
        {
            // https://github.com/WebAssembly/tool-conventions/blob/main/Linking.md#target-features-section
            // These features are used by the JIT, stubs, and object format. SIMD128 is also used by
            // the v128 ABI even when SIMD instruction selection is disabled.
            List<string> features = _dataOnly ? [] :
            [
                "bulk-memory",
                "exception-handling",
                "mutable-globals",
                "nontrapping-fptoint",
                "reference-types",
                "sign-ext",
                "simd128",
                "tail-call",
            ];
            if (!_dataOnly && (_instructionSetSupport.IsInstructionSetOptimisticallySupported(InstructionSet.Wasm32_RelaxedSimd)
                || _instructionSetSupport.IsInstructionSetOptimisticallySupported(InstructionSet.Wasm64_RelaxedSimd)))
            {
                features.Add("relaxed-simd");
            }
            if (Is64Bit)
            {
                features.Add("memory64");
            }

            MemoryStream payload = new();
            WriteULEB128(payload, (ulong)features.Count);
            foreach (string feature in features)
            {
                payload.WriteByte((byte)'+');
                WriteName(payload, new Utf8String(feature));
            }
            payload.Position = 0;
            return payload;
        }

        private MemoryStream CreateLinkingSection(Dictionary<int, int> fileSectionIndices)
        {
            MemoryStream linking = new();
            WriteULEB128(linking, LinkingVersion); // version: the version of linking metadata contained in this section.
            using MemoryStream symbols = new();
            using MemoryStream entries = new();

            foreach (WasmIndexSpace indexSpace in new[] { WasmIndexSpace.Function, WasmIndexSpace.Global, WasmIndexSpace.Table, WasmIndexSpace.Tag })
            {
                foreach (WasmSymbol symbol in _wasmSymbolManager.GetDefinitions(indexSpace))
                {
                    WriteIndexedSymbol(entries, symbol);
                }
            }

            foreach ((Utf8String name, SymbolDefinition definition) in _definedSymbols)
            {
                if (_wasmSymbolManager.TryGetSymbol(name, out WasmSymbol symbol) && symbol.IndexSpace == WasmIndexSpace.Function)
                {
                    if (!_linkingSymbolIndices.ContainsKey(name))
                    {
                        WriteIndexedSymbol(entries, symbol);
                    }
                    continue;
                }

                if (_sections[definition.SectionIndex] is not WasmDataSegmentEmitter segment)
                {
                    continue;
                }

                AddSymbolIndex(name);
                entries.WriteByte((byte)WasmSymbolKind.Data); // kind: the symbol type (SYMTAB_DATA).
                WriteULEB128(entries, (ulong)WasmSymbolFlags.None); // flags: a bitfield containing flags for this symbol.
                WriteName(entries, name); // name_len/name_data: the UTF-8 symbol name.
                WriteULEB128(entries, (ulong)_dataSection.GetSegmentIndex(segment)); // index: the index of the data segment.
                WriteULEB128(entries, checked((ulong)definition.Value)); // offset: the offset within the segment.
                WriteULEB128(entries, (ulong)definition.Size); // size: the size of the symbol.
            }

            foreach (Utf8String name in GetUndefinedSymbols())
            {
                if (_linkingSymbolIndices.ContainsKey(name))
                {
                    continue;
                }

                AddSymbolIndex(name);
                entries.WriteByte((byte)WasmSymbolKind.Data); // kind: the symbol type (SYMTAB_DATA).
                WriteULEB128(entries, (ulong)WasmSymbolFlags.Undefined); // flags: a bitfield containing flags for this symbol.
                WriteName(entries, name); // name_len/name_data: the UTF-8 symbol name.
            }

            foreach (SectionDataEmitter section in _sections.Sections)
            {
                if (section is WasmCustomSection)
                {
                    AddSymbolIndex(section.SectionName);
                    entries.WriteByte((byte)WasmSymbolKind.Section);
                    WriteULEB128(entries, (ulong)WasmSymbolFlags.BindingLocal);
                    WriteULEB128(entries, (ulong)fileSectionIndices[section.SectionIndex]);
                }
            }

            WriteULEB128(symbols, (ulong)_linkingSymbolIndices.Count); // count: number of syminfo entries in infos.
            entries.Position = 0;
            entries.CopyTo(symbols); // infos: sequence of syminfo entries.
            WriteSubsection(linking, WasmLinkingSubsection.SymbolTable, symbols);

            if (_dataSection is not null)
            {
                using MemoryStream segments = new();
                WriteULEB128(segments, (ulong)_dataSection.SegmentCount); // count: number of segment entries in segments.
                foreach (WasmDataSegmentEmitter segment in _dataSection.Segments)
                {
                    WriteName(segments, segment.SectionName); // name_len/name_data: the UTF-8 segment name.
                    WriteULEB128(segments, (ulong)BitOperations.Log2((uint)segment.MemoryAlignment)); // alignment: required segment alignment, encoded as a power of 2.
                    WriteULEB128(segments, 0); // flags: a bitfield containing flags for this segment.
                }
                WriteSubsection(linking, WasmLinkingSubsection.SegmentInfo, segments);
            }

            return linking;
        }

        private void AddSymbolIndex(Utf8String name) =>
            _linkingSymbolIndices.Add(name, _linkingSymbolIndices.Count);

        private void WriteIndexedSymbol(MemoryStream entries, WasmSymbol symbol)
        {
            AddSymbolIndex(symbol.Name);
            WasmSymbolKind kind = symbol.IndexSpace switch
            {
                WasmIndexSpace.Function => WasmSymbolKind.Function,
                WasmIndexSpace.Global => WasmSymbolKind.Global,
                WasmIndexSpace.Table => WasmSymbolKind.Table,
                WasmIndexSpace.Tag => WasmSymbolKind.Tag,
                _ => throw new UnreachableException(),
            };
            WasmSymbolFlags flags = symbol.IsImport ? WasmSymbolFlags.Undefined : WasmSymbolFlags.None;
            if (symbol.HasExplicitName)
            {
                flags |= WasmSymbolFlags.ExplicitName;
            }
            if (!symbol.IsImport && _definedSymbols.TryGetValue(symbol.Name, out SymbolDefinition definition) && definition.Global)
            {
                flags |= WasmSymbolFlags.Exported;
            }
            entries.WriteByte((byte)kind); // kind: the symbol type.
            WriteULEB128(entries, (ulong)flags); // flags: a bitfield containing flags for this symbol.
            WriteULEB128(entries, (ulong)symbol.Index); // index: the index of the Wasm object corresponding to the symbol.
            if (!symbol.IsImport || symbol.HasExplicitName)
            {
                WriteName(entries, symbol.Name); // name_len/name_data: the UTF-8 symbol name, omitted for imports without an explicit name.
            }
        }

        private static void WriteSLEB128(MemoryStream stream, long value)
        {
            Span<byte> buffer = stackalloc byte[10];
            int size = DwarfHelper.WriteSLEB128(buffer, value);
            stream.Write(buffer.Slice(0, size));
        }

        private static void WriteSubsection(MemoryStream stream, WasmLinkingSubsection kind, MemoryStream payload)
        {
            stream.WriteByte((byte)kind); // type: code identifying the type of subsection.
            WriteULEB128(stream, (ulong)payload.Length); // payload_len: size of this subsection in bytes.
            payload.Position = 0;
            payload.CopyTo(stream); // payload_data: content of this subsection, of length payload_len.
        }

        private protected override void EmitRelocations(int sectionIndex, List<SymbolicRelocation> relocationList)
        {
            if (relocationList.Count > 0)
            {
                _relocations.Add(sectionIndex, relocationList);
            }
        }

        private unsafe int WriteRelocationEntries(SectionDataEmitter section, int contentOffset, List<SymbolicRelocation> relocs, MemoryStream payload)
        {
            using Stream originalStream = section.ContentReadStream;
            MemoryStream sectionStream = new((int)originalStream.Length);
            originalStream.Position = 0;
            originalStream.CopyTo(sectionStream);
            byte[] relocScratchBuffer = new byte[Relocation.MaxSize];
            int relocationCount = 0;
            WasmSection codeSection = _sections.GetSection<WasmSection>(ObjectNodeSection.WasmCodeSection.Name);
            int codeSectionPrefixSize = codeSection.ContentPrefixSize;

            foreach (SymbolicRelocation reloc in relocs)
            {
                int size = Relocation.GetSize(reloc.Type);

                sectionStream.Position = reloc.Offset;
                sectionStream.ReadExactly(relocScratchBuffer.AsSpan(0, size));
                fixed (byte* pData = relocScratchBuffer)
                {
                    long addend = reloc.Addend + Relocation.ReadValue(reloc.Type, pData);
#if READYTORUN
                    if (reloc.Type is RelocType.WASM_METHOD_RELATIVE_VIRTUAL_IP_I32 or RelocType.WASM_METHOD_FRAME_IDENTITY_SLEB)
                    {
                        // ReadyToRun encodes virtual IPs and frame identities using runtime-function-table offsets.
                        Relocation.WriteValue(reloc.Type, pData, addend);
                        sectionStream.Position = reloc.Offset;
                        sectionStream.Write(relocScratchBuffer.AsSpan(0, size));
                        continue;
                    }
#else
                    if (reloc.Type is RelocType.WASM_METHOD_RELATIVE_VIRTUAL_IP_I32)
                    {
                        Relocation.WriteValue(reloc.Type, pData, checked(_methodStartVirtualIPs[reloc.SymbolName] + addend));
                        sectionStream.Position = reloc.Offset;
                        sectionStream.Write(relocScratchBuffer.AsSpan(0, size));
                        continue;
                    }
                    if (reloc.Type is RelocType.WASM_METHOD_FRAME_IDENTITY_SLEB)
                    {
                        Debug.Assert(addend == 0);
                        // Check that the method start fits alongside the frame-identity tag, then encode its i32 bits.
                        addend = unchecked((int)checked(_methodStartVirtualIPs[reloc.SymbolName] * 2 + 1));
                        Relocation.WriteValue(reloc.Type, pData, addend);
                        sectionStream.Position = reloc.Offset;
                        sectionStream.Write(relocScratchBuffer.AsSpan(0, size));
                        continue;
                    }
#endif

                    bool isFunction = _wasmSymbolManager.TryGetSymbol(reloc.SymbolName, out WasmSymbol symbol) &&
                        symbol.IndexSpace == WasmIndexSpace.Function;
                    bool isSection = _definedSymbols.TryGetValue(reloc.SymbolName, out SymbolDefinition definition) &&
                        _sections[definition.SectionIndex] is WasmCustomSection;
                    WasmRelocationType type = reloc.Type switch
                    {
                        RelocType.WASM_FUNCTION_INDEX_LEB => WasmRelocationType.FunctionIndexLeb,
                        RelocType.WASM_TYPE_INDEX_LEB => WasmRelocationType.TypeIndexLeb,
                        RelocType.WASM_GLOBAL_INDEX_LEB => WasmRelocationType.GlobalIndexLeb,
#if !READYTORUN
                        RelocType.WASM_CLR_RESTORE_CONTEXT_EXCEPTION_TAG_LEB => WasmRelocationType.TagIndexLeb,
#endif
                        RelocType.WASM_TABLE_INDEX_SLEB => WasmRelocationType.TableIndexSleb,
                        RelocType.WASM_TABLE_INDEX_I32 => WasmRelocationType.TableIndexI32,
                        RelocType.WASM_TABLE_INDEX_I64 => WasmRelocationType.TableIndexI64,
                        RelocType.WASM_MEMORY_ADDR_LEB => WasmRelocationType.MemoryAddrLeb,
                        RelocType.WASM_MEMORY_ADDR_SLEB when isFunction => WasmRelocationType.TableIndexSleb,
                        RelocType.WASM_MEMORY_ADDR_SLEB => WasmRelocationType.MemoryAddrSleb,
                        RelocType.WASM_MEMORY_ADDR_REL_SLEB when isFunction => WasmRelocationType.TableIndexSleb,
                        RelocType.WASM_MEMORY_ADDR_REL_SLEB => WasmRelocationType.MemoryAddrRelSleb,
                        RelocType.WASM_MEMORY_ADDR_SLEB64 => WasmRelocationType.MemoryAddrSleb64,
                        RelocType.WASM_TABLE_INDEX_SLEB64 => WasmRelocationType.TableIndexSleb64,
                        RelocType.IMAGE_REL_BASED_HIGHLOW when isFunction && section is WasmCustomSection => WasmRelocationType.FunctionOffsetI32,
                        RelocType.IMAGE_REL_BASED_HIGHLOW when isSection => WasmRelocationType.SectionOffsetI32,
                        RelocType.IMAGE_REL_BASED_HIGHLOW when isFunction => WasmRelocationType.TableIndexI32,
                        RelocType.IMAGE_REL_BASED_HIGHLOW => WasmRelocationType.MemoryAddrI32,
                        RelocType.IMAGE_REL_BASED_DIR64 when isFunction => WasmRelocationType.TableIndexI64,
                        RelocType.IMAGE_REL_BASED_DIR64 => WasmRelocationType.MemoryAddrI64,
                        RelocType.IMAGE_REL_BASED_RELPTR32 => WasmRelocationType.MemoryAddrLocrelI32,
                        _ => throw new NotSupportedException($"Relocation type {reloc.Type} for symbol '{reloc.SymbolName}' in section {section.SectionName} not yet implemented"),
                    };
                    Utf8String symbolName = reloc.SymbolName;
#if !READYTORUN
                    if (reloc.Type == RelocType.WASM_CLR_RESTORE_CONTEXT_EXCEPTION_TAG_LEB)
                    {
                        symbolName = RestoreContextTagName;
                        symbol = _wasmSymbolManager.GetSymbol(symbolName);
                    }
#endif
                    if (isFunction && type != WasmRelocationType.FunctionOffsetI32 && addend != 0)
                    {
                        // The JIT encodes funclet references as parent + ordinal, but the linker can reorder table entries.
                        Utf8String funcletName = GetFuncletName(symbolName, checked((int)addend - 1));
                        symbol = _wasmSymbolManager.GetSymbol(funcletName);
                        Debug.Assert(symbol.IndexSpace == WasmIndexSpace.Function);
                        symbolName = funcletName;
                        addend = 0;
                    }
                    bool hasAddend = type.HasAddend();
                    if (!hasAddend && addend != 0)
                    {
                        throw new NotSupportedException($"Nonzero addend for {reloc.Type} relocation to '{reloc.SymbolName}'");
                    }

                    relocationCount++;
                    payload.WriteByte((byte)type); // type: the relocation type.
                    WriteULEB128(payload, checked((ulong)(contentOffset + reloc.Offset))); // offset: offset of the value to rewrite, relative to the section's contents.
                    // index: the symbol index, or the type index for R_WASM_TYPE_INDEX_LEB.
                    WriteULEB128(payload, (ulong)(type == WasmRelocationType.TypeIndexLeb
                        ? symbol.Index : _linkingSymbolIndices[symbolName]));
                    if (hasAddend)
                    {
                        WriteSLEB128(payload, addend); // addend: addend to add to the address.
                    }

                    long value = type switch
                    {
                        WasmRelocationType.FunctionIndexLeb or WasmRelocationType.TypeIndexLeb or WasmRelocationType.GlobalIndexLeb or WasmRelocationType.TagIndexLeb => symbol.Index,
                        WasmRelocationType.FunctionOffsetI32 => codeSectionPrefixSize + _functionOffsets[symbol.Index] + addend,
                        WasmRelocationType.SectionOffsetI32 => addend,
                        _ => 0,
                    };
                    Relocation.WriteValue(reloc.Type, pData, value);
                    sectionStream.Position = reloc.Offset;
                    sectionStream.Write(relocScratchBuffer.AsSpan(0, size));
                }
            }

            section.ContentReadStream = sectionStream;
            return relocationCount;
        }

        // COMDAT groups are not supported yet.
        private protected override bool UsesSubsectionsViaSymbols => true;

        private protected override SectionDataEmitter CreateDataSection(
            ObjectNodeSection section,
            int sectionIndex,
            Stream sectionStream)
        {
            return new WasmDataSegmentEmitter(
                sectionStream,
                new Utf8String(section.Name),
                sectionIndex,
                Is64Bit);
        }

        protected internal override void UpdateSectionAlignment(int sectionIndex, int alignment)
        {
            if (_sections[sectionIndex] is WasmDataSegmentEmitter dataSegment)
            {
                dataSegment.UpdateAlignment(alignment);
            }
        }
        private protected override void WriteGlobalSection()
        {
        }

        private protected override void WriteImports()
        {
            if (_dataOnly)
            {
                WriteMemoryImport();
                return;
            }

            WasmValueType pointerType = Is64Bit ? WasmValueType.I64 : WasmValueType.I32;
            WasmLimitType limitType = Is64Bit ? WasmLimitType.HasMin64 : WasmLimitType.HasMin;
            WriteImport(new WasmImport("env", WasmWellKnownGlobalSymbolNode.StackPointerName, import: new WasmGlobalImportType(pointerType, WasmMutabilityType.Mut)));
            WriteImport(new WasmImport("env", WasmWellKnownGlobalSymbolNode.AsyncContinuationName, import: new WasmGlobalImportType(pointerType, WasmMutabilityType.Mut)));
            WriteImport(new WasmImport("env", "__indirect_function_table", new WasmTableImportType(limitType)));
            WriteMemoryImport();
#if !READYTORUN
            int tagType = RegisterSignature(new WasmFuncType(new([]), new([])));
            WriteImport(new WasmImport("env", RestoreContextTagName.ToString(), new WasmTagImportType(tagType)));
#endif
        }

        private void WriteMemoryImport()
            => WriteImport(new WasmImport("env", "memory", new WasmMemoryImportType(Is64Bit ? WasmLimitType.HasMin64 : WasmLimitType.HasMin, 0)));

        private protected override void WriteExports()
        {
            if (_dataOnly)
                return;

            WasmSection codeSection = GetOrCreateSection<WasmSection>(ObjectNodeSection.WasmCodeSection, out _);
            int codeSectionIndex = codeSection.SectionIndex;
            foreach (var symbol in _definedSymbols)
            {
                // We only export methods for now
                if (!symbol.Value.Global || symbol.Value.SectionIndex != codeSectionIndex)
                    continue;

                WasmSymbol methodEntry = _wasmSymbolManager.GetSymbol(symbol.Key);
                Debug.Assert(methodEntry.IndexSpace == WasmIndexSpace.Function);
                WriteFunctionExport(symbol.Key.ToString(), methodEntry.Index);
            }
        }

        private protected override void WriteElements()
        {
        }

#if !READYTORUN
        private protected override ITypesDebugInfoWriter CreateDebugInfoBuilder()
        {
            return _dwarfBuilder = new DwarfBuilder(
                _nodeFactory.NameMangler,
                _nodeFactory.Target,
                _options.HasFlag(ObjectWritingOptions.UseDwarf5));
        }

        private protected override void EmitDebugFunctionInfo(
            uint methodTypeIndex,
            Utf8String methodDisplayName,
            Utf8String methodName,
            SymbolDefinition methodSymbol,
            INodeWithDebugInfo debugNode)
        {
            EmitDebugMethodInfo(methodTypeIndex, methodName, methodSymbol, debugNode);
        }

        private protected override void EmitDebugThunkInfo(
            Utf8String methodName,
            SymbolDefinition methodSymbol,
            INodeWithDebugInfo debugNode)
        {
            EmitDebugMethodInfo(0, methodName, methodSymbol, debugNode);
        }

        private void EmitDebugMethodInfo(
            uint methodTypeIndex,
            Utf8String methodName,
            SymbolDefinition methodSymbol,
            INodeWithDebugInfo debugNode)
        {
            // RyuJIT includes a five-byte padded body-size field in each function's frame extent.
            const int FunctionBodySizePrefixSize = 5;
            FrameInfo[] frameInfos = ((INodeWithCodeInfo)debugNode).FrameInfos;
            List<NativeSequencePoint> sequencePoints = new(debugNode.GetNativeSequencePoints());
            int sequencePointIndex = 0;
            for (int functionOrdinal = 0; functionOrdinal < frameInfos.Length; functionOrdinal++)
            {
                FrameInfo frameInfo = frameInfos[functionOrdinal];
                int bodyStart = checked(frameInfo.StartOffset + FunctionBodySizePrefixSize);
                int bodyEnd = frameInfo.EndOffset;
                int bodySize = bodyEnd - bodyStart;
                Debug.Assert(bodySize > 0);
                Utf8String functionName = functionOrdinal == 0 ? methodName : GetFuncletName(methodName, functionOrdinal - 1);
                int functionIndex = _wasmSymbolManager.GetSymbol(functionName).Index;
                // Folded methods share the same function index and body offset.
                _functionOffsets[functionIndex] = checked(methodSymbol.Value + bodyStart);
                _dwarfBuilder.EmitSectionInfo(functionName, (ulong)bodySize);
                // Wasm variable locations are not described yet.
                _dwarfBuilder.EmitSubprogramInfo(methodName, functionName, 0, bodySize, methodTypeIndex, [], [], []);

                List<NativeSequencePoint> functionPoints = new();
                while (sequencePointIndex < sequencePoints.Count && sequencePoints[sequencePointIndex].NativeOffset < bodyEnd)
                {
                    NativeSequencePoint point = sequencePoints[sequencePointIndex++];
                    Debug.Assert(point.NativeOffset >= frameInfo.StartOffset);
                    // JIT offsets include the body length; DWARF function offsets start at the locals vector.
                    functionPoints.Add(new NativeSequencePoint(
                        Math.Max(0, point.NativeOffset - bodyStart),
                        point.FileName,
                        point.LineNumber,
                        point.ColNumber));
                }
                if (functionPoints.Count > 0)
                {
                    _dwarfBuilder.EmitLineInfo(
                        functionIndex,
                        functionName,
                        0,
                        functionPoints,
                        bodySize);
                }
            }
        }

        private protected override void EmitDebugSections(IDictionary<Utf8String, SymbolDefinition> definedSymbols)
        {
            bool useDwarf5 = _dwarfBuilder.UseDwarf5;
            SectionWriter info = GetOrCreateSection(new ObjectNodeSection(".debug_info", SectionType.Debug));
            SectionWriter strings = GetOrCreateSection(new ObjectNodeSection(".debug_str", SectionType.Debug));
            SectionWriter abbrev = GetOrCreateSection(new ObjectNodeSection(".debug_abbrev", SectionType.Debug));
            SectionWriter loc = GetOrCreateSection(new ObjectNodeSection(useDwarf5 ? ".debug_loclists" : ".debug_loc", SectionType.Debug));
            SectionWriter ranges = GetOrCreateSection(new ObjectNodeSection(useDwarf5 ? ".debug_rnglists" : ".debug_ranges", SectionType.Debug));
            SectionWriter lines = GetOrCreateSection(new ObjectNodeSection(".debug_line", SectionType.Debug));
            SectionWriter aranges = GetOrCreateSection(new ObjectNodeSection(".debug_aranges", SectionType.Debug));
            if (useDwarf5)
            {
                _dwarfBuilder.WriteAddressTable(GetOrCreateSection(new ObjectNodeSection(".debug_addr", SectionType.Debug)));
            }
            _dwarfBuilder.Write(info, strings, abbrev, loc, ranges, lines, aranges, _ => (default, 0));
        }

        private protected override void EmitUnwindInfo(
            SectionWriter sectionWriter,
            INodeWithCodeInfo nodeWithCodeInfo,
            Utf8String currentSymbolName)
        {
            if (nodeWithCodeInfo.FrameInfos is not FrameInfo[] frames || frames.Length == 0)
            {
                return;
            }

            // Bit 31 is reserved by the managed stack-trace resolver for StackTraceHidden.
            _methodStartVirtualIPs.Add(currentSymbolName, checked((uint)(int)_nextVirtualIP));
            Span<byte> indexBuffer = stackalloc byte[16];
            for (int i = 0; i < frames.Length; i++)
            {
                FrameInfo frame = frames[i];
                uint frameSize = checked((uint)DwarfHelper.ReadULEB128(frame.BlobData, out int bytesRead));
                Debug.Assert(frameSize % _nodeFactory.Target.PointerSize == 0);
                uint virtualSize = checked((uint)DwarfHelper.ReadULEB128(frame.BlobData.AsSpan(bytesRead)));
                Debug.Assert(virtualSize != 0);
                uint virtualStart = _nextVirtualIP;
                _nextVirtualIP = checked(virtualStart + virtualSize);

                _utf8StringBuilder.Clear()
                    .Append("_unwind"u8)
                    .Append(FormatUtf8Int(indexBuffer, i))
                    .Append(currentSymbolName);
                Utf8String unwindSymbolName = _utf8StringBuilder.ToUtf8String();
                _xdataSectionWriter.EmitSymbolDefinition(unwindSymbolName);
                _xdataSectionWriter.WriteUnsigned(frameSize / (uint)_nodeFactory.Target.PointerSize);
                FrameInfoFlags flags = frame.Flags;
                if (i == 0 && nodeWithCodeInfo.EHInfo is not null)
                    flags |= FrameInfoFlags.HasEHInfo;
                _xdataSectionWriter.WriteByte((byte)flags);

                if (i == 0)
                {
                    if (nodeWithCodeInfo.EHInfo is not null)
                    {
                        _xdataSectionWriter.EmitSymbolReference(RelocType.IMAGE_REL_BASED_HIGHLOW, GetMangledName(nodeWithCodeInfo.EHInfo));
                    }
                    _xdataSectionWriter.Write(nodeWithCodeInfo.GCInfo);
                }
                else
                {
                    _xdataSectionWriter.EmitSymbolReference(RelocType.IMAGE_REL_BASED_HIGHLOW, GetFuncletName(currentSymbolName, i - 1));
                }

                // Keep in sync with WasmRuntimeFunction in the NativeAOT code manager.
                _pdataSectionWriter.WriteLittleEndian<uint>(virtualStart);
                _pdataSectionWriter.EmitSymbolReference(RelocType.IMAGE_REL_BASED_HIGHLOW, unwindSymbolName);
            }
        }

        private protected override void CreateEhSections()
        {
            _pdataSectionWriter = GetOrCreateSection(new ObjectNodeSection(".pdata", SectionType.ReadOnly));
            _pdataSectionWriter.EmitAlignment(sizeof(uint));
            _pdataSectionWriter.EmitSymbolDefinition(new Utf8String("__pdata_start"), global: true);
            _xdataSectionWriter = GetOrCreateSection(new ObjectNodeSection(".xdata", SectionType.ReadOnly));
        }
#endif
    }
}
