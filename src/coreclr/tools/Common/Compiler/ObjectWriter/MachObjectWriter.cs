// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text;
using ILCompiler.DependencyAnalysis;
using ILCompiler.DependencyAnalysisFramework;
using Internal.Text;
using Internal.TypeSystem;
using static ILCompiler.DependencyAnalysis.RelocType;
using static ILCompiler.ObjectWriter.MachNative;

namespace ILCompiler.ObjectWriter
{
    /// <summary>
    /// Mach-O object file format writer for Apple macOS and iOS-like targets.
    /// </summary>
    /// <remarks>
    /// Old version of the Mach-O file format specification is mirrored at
    /// https://github.com/aidansteele/osx-abi-macho-file-format-reference.
    ///
    /// There are some notable differences when compared to ELF or COFF:
    /// - The maximum number of sections in object file is limited to 255.
    /// - Sections are subdivided by their symbols and treated by the
    ///   linker as subsections (often referred to as atoms by the linker).
    ///
    /// The consequences of these design decisions is the COMDAT sections are
    /// modeled in entirely different way. Dead code elimination works on the
    /// atom level, so relative relocations within the same section have to be
    /// preserved.
    ///
    /// Debug information uses the standard DWARF format. It is, however, not
    /// linked into the intermediate executable files. Instead the linker creates
    /// a map between the final executable and the object files. Debuggers like
    /// lldb then use this map to read the debug information from the object
    /// file directly. As a consequence the DWARF information is not generated
    /// with relocations for the DWARF sections themselves since it's never
    /// needed.
    ///
    /// While Mach-O uses the DWARF exception handling information for unwind
    /// tables it also supports a compact representation for common prolog types.
    /// Unofficial reference of the format can be found at
    /// https://faultlore.com/blah/compact-unwinding/. It's necessary to emit
    /// at least the stub entries pointing to the DWARF information but due
    /// to limits in the linked file format it's advisable to use the compact
    /// encoding whenever possible.
    ///
    /// The Apple linker is extremely picky in which relocation types are allowed
    /// inside the DWARF sections, both for debugging and exception handling.
    /// </remarks>
    internal sealed partial class MachObjectWriter : UnixObjectWriter
    {
        private readonly TargetOS _targetOS;
        private readonly uint _cpuType;
        private readonly uint _cpuSubType;
        private readonly List<MachSection> _sections = new();

        // Symbol table
        private readonly Dictionary<Utf8String, uint> _symbolNameToIndex = new();
        private readonly List<MachSymbol> _symbolTable = new();
        private readonly MachDynamicLinkEditSymbolTable _dySymbolTable = new();
        private readonly Dictionary<Utf8String, (Utf8String StartNode, Utf8String EndNode, int Size)> _rangeSymbols = new();

        /// <summary>
        /// Base symbol to use for <see cref="RelocType.IMAGE_REL_BASED_ADDR32NB"/> relocations.
        /// </summary>
        private readonly Utf8String? _baseSymbolName;

        public MachObjectWriter(NodeFactory factory, ObjectWritingOptions options, OutputInfoBuilder outputInfoBuilder = null)
            : base(factory, options, outputInfoBuilder)
        {
            switch (factory.Target.Architecture)
            {
                case TargetArchitecture.ARM64:
                    _cpuType = CPU_TYPE_ARM64;
                    _cpuSubType = CPU_SUBTYPE_ARM64_ALL;
#if !READYTORUN
                    _compactUnwindDwarfCode = 0x3_00_00_00u;
#endif
                    break;
                case TargetArchitecture.X64:
                    _cpuType = CPU_TYPE_X86_64;
                    _cpuSubType = CPU_SUBTYPE_X86_64_ALL;
#if !READYTORUN
                    _compactUnwindDwarfCode = 0x4_00_00_00u;
#endif
                    break;
                default:
                    throw new NotSupportedException("Unsupported architecture");
            }

            _targetOS = factory.Target.OperatingSystem;
        }

        public MachObjectWriter(NodeFactory factory, ObjectWritingOptions options, OutputInfoBuilder outputInfoBuilder, string baseSymbolName)
            : this(factory, options, outputInfoBuilder)
        {
            _baseSymbolName = baseSymbolName is not null ? new Utf8String(baseSymbolName) : null;
        }

        private protected override bool UsesSubsectionsViaSymbols => true;

        private protected override void EmitSectionsAndLayout()
        {
            // Layout sections. At this point we don't really care if the file offsets are correct
            // but we need to compute the virtual addresses to populate the symbol table.
            uint fileOffset = 0;
            LayoutSections(recordFinalLayout: false, ref fileOffset, out _, out _, out _);

            // Generate section base symbols. The section symbols are used for PC relative relocations
            // to subtract the base of the section, and in DWARF to emit section relative relocations.
            byte sectionIndex = 0;
            foreach (MachSection section in _sections)
            {
                var machSymbol = new MachSymbol
                {
                    Name = new Utf8StringBuilder().Append("lsection"u8).Append(sectionIndex).ToUtf8String(),
                    Section = section,
                    Value = section.VirtualAddress,
                    Descriptor = N_NO_DEAD_STRIP,
                    Type = N_SECT,
                };
                _symbolTable.Add(machSymbol);
                _symbolNameToIndex[machSymbol.Name] = sectionIndex;
                sectionIndex++;
            }
        }

        private void LayoutSections(bool recordFinalLayout, ref uint fileOffset, out uint segmentFileOffset, out uint segmentFileSize, out ulong segmentSize)
        {
            ulong virtualAddress = 0;
            byte sectionIndex = 1;

            segmentFileOffset = 0;
            segmentFileSize = 0;
            segmentSize = 0;
            foreach (MachSection section in _sections)
            {
                uint alignment = 1u << (int)section.Log2Alignment;

                fileOffset = (fileOffset + alignment - 1) & ~(alignment - 1);
                virtualAddress = (virtualAddress + alignment - 1) & ~(alignment - 1);

                if (section.IsInFile)
                {
                    // Initialize the segment file offset to the first aligned section offset in the file.
                    segmentFileOffset = segmentFileSize == 0 ? fileOffset : segmentFileOffset;
                    section.FileOffset = fileOffset;
                    fileOffset += (uint)section.Size;
                    segmentFileSize = Math.Max(segmentFileSize, fileOffset - segmentFileOffset);
                }
                else
                {
                    // The offset is unused for virtual sections.
                    section.FileOffset = 0;
                }

                section.VirtualAddress = virtualAddress;
                virtualAddress += section.Size;

                section.SectionIndex = sectionIndex;
                sectionIndex++;

                segmentSize = Math.Max(segmentSize, virtualAddress);

                if (recordFinalLayout)
                {
                    _outputSectionLayout.Add(new OutputSection($"{section.SectionName}{section.SegmentName}", section.VirtualAddress, section.FileOffset, (ulong)section.Stream.Length));
                }
            }

            // ...and the relocation tables
            foreach (MachSection section in _sections)
            {
                section.RelocationOffset = fileOffset;
                fileOffset += section.NumberOfRelocationEntries * 8;
            }
        }

        private protected override void EmitObjectFile(Stream outputFileStream)
        {
#if !READYTORUN
            _sections.Add(_compactUnwindSection);
#endif

            // Segment + sections
            uint loadCommandsCount = 1;
            uint loadCommandsSize = (uint)(MachSegment64Header.HeaderSize + _sections.Count * MachSection.HeaderSize);
            // Symbol table
            loadCommandsCount += 2;
            loadCommandsSize += (uint)(MachSymbolTableCommandHeader.HeaderSize + MachDynamicLinkEditSymbolTable.HeaderSize);
            // Build version
            loadCommandsCount++;
            loadCommandsSize += (uint)MachBuildVersionCommandHeader.HeaderSize;

            // We added the compact unwinding section, debug sections, and relocations,
            // so re-run the layout and this time calculate with the correct file offsets.
            uint fileOffset = (uint)MachHeader64.HeaderSize + loadCommandsSize;
            LayoutSections(
                recordFinalLayout: true,
                ref fileOffset,
                out uint segmentFileOffset,
                out uint segmentFileSize,
                out ulong segmentSize);

            MachHeader64 machHeader = new MachHeader64
            {
                CpuType = _cpuType,
                CpuSubType = _cpuSubType,
                FileType = MH_OBJECT,
                NumberOfCommands = loadCommandsCount,
                SizeOfCommands = loadCommandsSize,
                Flags = MH_SUBSECTIONS_VIA_SYMBOLS,
                Reserved = 0,
            };
            machHeader.Write(outputFileStream);

            MachSegment64Header machSegment64Header = new MachSegment64Header
            {
                Name = "",
                InitialProtection = VM_PROT_READ | VM_PROT_WRITE | VM_PROT_EXECUTE,
                MaximumProtection = VM_PROT_READ | VM_PROT_WRITE | VM_PROT_EXECUTE,
                Address = 0,
                Size = segmentSize,
                FileOffset = segmentFileOffset,
                FileSize = segmentFileSize,
                NumberOfSections = (uint)_sections.Count,
            };
            machSegment64Header.Write(outputFileStream);

            foreach (MachSection section in _sections)
            {
                section.WriteHeader(outputFileStream);
            }

            MachStringTable stringTable = new();
            foreach (MachSymbol symbol in _symbolTable)
            {
                stringTable.ReserveString(symbol.Name);
            }

            uint symbolTableOffset = fileOffset;
            uint stringTableOffset = symbolTableOffset + ((uint)_symbolTable.Count * 16u);
            MachSymbolTableCommandHeader symbolTableHeader = new MachSymbolTableCommandHeader
            {
                SymbolTableOffset = symbolTableOffset,
                NumberOfSymbols = (uint)_symbolTable.Count,
                StringTableOffset = stringTableOffset,
                StringTableSize = stringTable.Size,
            };
            symbolTableHeader.Write(outputFileStream);
            _dySymbolTable.Write(outputFileStream);

            // Build version
            MachBuildVersionCommandHeader buildVersion = new MachBuildVersionCommandHeader
            {
                SdkVersion = 0x10_00_00u, // 16.0.0
            };
            switch (_targetOS)
            {
                case TargetOS.OSX:
                    buildVersion.Platform = PLATFORM_MACOS;
                    buildVersion.MinimumPlatformVersion = 0x0E_00_00; // 14.0.0
                    break;

                case TargetOS.MacCatalyst:
                    buildVersion.Platform = PLATFORM_MACCATALYST;
                    buildVersion.MinimumPlatformVersion = 0x11_00_00; // 17.0.0
                    break;

                case TargetOS.iOS:
                case TargetOS.iOSSimulator:
                case TargetOS.tvOS:
                case TargetOS.tvOSSimulator:
                    buildVersion.Platform = _targetOS switch
                    {
                        TargetOS.iOS => PLATFORM_IOS,
                        TargetOS.iOSSimulator => PLATFORM_IOSSIMULATOR,
                        TargetOS.tvOS => PLATFORM_TVOS,
                        TargetOS.tvOSSimulator => PLATFORM_TVOSSIMULATOR,
                        _ => 0,
                    };
                    buildVersion.MinimumPlatformVersion = 0x0F_00_00; // 15.0.0
                    break;
            }
            buildVersion.Write(outputFileStream);

            // Write section contents
            foreach (MachSection section in _sections)
            {
                if (section.IsInFile)
                {
                    outputFileStream.Position = (long)section.FileOffset;
                    section.WriteData(outputFileStream);
                }
            }

            // Write relocations
            foreach (MachSection section in _sections)
            {
                if (section.NumberOfRelocationEntries > 0)
                {
                    foreach (MachRelocation relocation in section.Relocations)
                    {
                        relocation.Write(outputFileStream);
                    }
                }
            }

            // Write string and symbol table
            outputFileStream.Position = symbolTableOffset;
            foreach (MachSymbol symbol in _symbolTable)
            {
                symbol.Write(outputFileStream, stringTable);
            }
            stringTable.Write(outputFileStream);
        }

        private protected override void CreateSection(ObjectNodeSection section, Utf8String comdatName, Utf8String symbolName, int sectionIndex, Stream sectionStream)
        {
            string segmentName = section.Name switch
            {
                "rdata" => "__TEXT",
                ".eh_frame" => "__TEXT",
                _ => section.Type switch
                {
                    SectionType.Executable => "__TEXT",
                    SectionType.Debug => "__DWARF",
                    _ => "__DATA"
                }
            };

            string sectionName = section.Name switch
            {
                "text" => "__text",
                "data" => "__data",
                "rdata" => "__const",
                "bss" => "__bss",
                ".eh_frame" => "__eh_frame",
                ".debug_addr" => "__debug_addr",
                ".debug_info" => "__debug_info",
                ".debug_abbrev" => "__debug_abbrev",
                ".debug_ranges" => "__debug_ranges",
                ".debug_rnglists" => "__debug_rnglists",
                ".debug_aranges" => "__debug_aranges",
                ".debug_str" => "__debug_str",
                ".debug_line" => "__debug_line",
                ".debug_loc" => "__debug_loc",
                ".debug_loclists" => "__debug_loclists",
                _ => section.Name
            };

            uint flags = section.Name switch
            {
                "bss" => S_ZEROFILL,
                ".eh_frame" => S_COALESCED,
                _ => section.Type == SectionType.Uninitialized ? S_ZEROFILL : S_REGULAR
            };

            flags |= section.Name switch
            {
                ".dotnet_eh_table" => S_ATTR_DEBUG,
                ".eh_frame" => S_ATTR_LIVE_SUPPORT | S_ATTR_STRIP_STATIC_SYMS | S_ATTR_NO_TOC,
                _ => section.Type switch
                {
                    SectionType.Executable => S_ATTR_SOME_INSTRUCTIONS | S_ATTR_PURE_INSTRUCTIONS,
                    SectionType.Debug => S_ATTR_DEBUG,
                    _ => 0
                }
            };

            MachSection machSection = new MachSection(segmentName, sectionName, sectionStream)
            {
                Log2Alignment = 1,
                Flags = flags,
            };

            _sections.Add(machSection);

            base.CreateSection(section, comdatName, symbolName.IsNull ? new Utf8StringBuilder().Append("lsection"u8).Append(sectionIndex).ToUtf8String() : symbolName, sectionIndex, sectionStream);
        }

        protected internal override void UpdateSectionAlignment(int sectionIndex, int alignment)
        {
            MachSection machSection = _sections[sectionIndex];
            Debug.Assert(BitOperations.IsPow2(alignment));
            machSection.Log2Alignment = Math.Max(machSection.Log2Alignment, (uint)BitOperations.Log2((uint)alignment));
        }

        private protected override void EmitSymbolRangeDefinition(Utf8String rangeNodeName, Utf8String startSymbolName, Utf8String endSymbolName, SymbolDefinition endSymbol)
        {
            // Mach has a few characteristics that make range symbols more difficult to emit:
            // - Emitting two symbols in the same location is not well supported by the Apple linker.
            // - Mach-O makes it more difficult to preserve symbol layout in the way we like.
            // However, it also has one thing that makes it easier:
            // - Mach-O natively supports a relocation type that can represents the distance between two symbols.
            _rangeSymbols.Add(rangeNodeName, (startSymbolName, endSymbolName, endSymbol.Size));
        }

        protected internal override unsafe void EmitRelocation(
            int sectionIndex,
            long offset,
            Span<byte> data,
            RelocType relocType,
            Utf8String symbolName,
            long addend)
        {
            MachSection section = _sections[sectionIndex];

            // We don't emit the range node name into the image as it overlaps with another symbol.
            // For relocs to it, instead target the start symbol.
            // For the "symbol size" reloc, we'll handle it later when we emit relocations in the Mach format.
            if (_rangeSymbols.TryGetValue(symbolName, out (Utf8String StartNode, Utf8String, int Size) range))
            {
                if (relocType == RelocType.IMAGE_REL_SYMBOL_SIZE)
                {
                    // In this case, we will later emit the reloc as a pair of SUBTRACTOR + UNSIGNED relocs.
                    // However, we need to adjust for the size of the end symbol here.
                    BinaryPrimitives.WriteUInt32LittleEndian(data, (uint)addend + (uint)range.Size);
                }
                else
                {
                    // Otherwise, point relocs to the range as a reloc to the start symbol (as these locations are identical).
                    symbolName = range.StartNode;
                }
            }

            // Mach-O doesn't use relocations between DWARF sections, so embed the offsets directly
            if (relocType is IMAGE_REL_BASED_DIR64 or IMAGE_REL_BASED_HIGHLOW &&
                section.IsDwarfSection)
            {
                // DWARF section to DWARF section relocation
                if (symbolName.AsSpan().StartsWith((byte)'.'))
                {
                    switch (relocType)
                    {
                        case IMAGE_REL_BASED_DIR64:
                            BinaryPrimitives.WriteInt64LittleEndian(data, addend);
                            break;
                        case IMAGE_REL_BASED_HIGHLOW:
                            BinaryPrimitives.WriteUInt32LittleEndian(data, (uint)addend);
                            break;
                        default:
                            throw new NotSupportedException("Unsupported relocation in debug section");
                    }
                    return;
                }
                // DWARF section to code/data section relocation
                else
                {
                    Debug.Assert(IsSectionSymbolName(symbolName));
                    Debug.Assert(relocType == IMAGE_REL_BASED_DIR64);
                    int targetSectionIndex = (int)_symbolNameToIndex[symbolName];
                    BinaryPrimitives.WriteUInt64LittleEndian(data, _sections[targetSectionIndex].VirtualAddress + (ulong)addend);
                    base.EmitRelocation(sectionIndex, offset, data, relocType, symbolName, addend);
                }

                return;
            }

            switch (relocType)
            {
                case IMAGE_REL_BASED_ARM64_BRANCH26:
                case IMAGE_REL_BASED_ARM64_PAGEBASE_REL21:
                case IMAGE_REL_BASED_ARM64_PAGEOFFSET_12A:
                case IMAGE_REL_BASED_ARM64_PAGEOFFSET_12L:
                    // Addend is handled through ARM64_RELOC_ADDEND
                    fixed (byte* pData = data)
                    {
                        addend += Relocation.ReadValue(relocType, pData);
                        Relocation.WriteValue(relocType, pData, 0);
                    }
                    break;

                case IMAGE_REL_BASED_RELPTR32:
                    if (_cpuType == CPU_TYPE_ARM64 || IsEhFrameSection(sectionIndex))
                    {
                        // Additional symbols split functions into multiple atoms in ld-classic,
                        // which corrupts function-start and unwind information.
                        Debug.Assert(!section.IsExecutable, "Executable sections cannot contain RELPTR32 relocations on Mach-O.");

                        // Zerofill sections have no file-backed relocation field in which to
                        // store the adjusted addend.
                        Debug.Assert(!section.IsZeroFill, "Uninitialized sections cannot contain RELPTR32 relocations on Mach-O.");

                        // On ARM64 we need to represent PC relative relocations as
                        // subtraction and the PC offset is baked into the addend.
                        // On x64, ld64 requires X86_64_RELOC_SUBTRACTOR + X86_64_RELOC_UNSIGNED
                        // for DWARF .eh_frame section.

                        // Combine both sources of the addend before selecting an anchor. Do the
                        // arithmetic in 64 bits so malformed input fails instead of wrapping.
                        long inlineAddend = checked((long)BinaryPrimitives.ReadInt32LittleEndian(data) + addend);
                        // The source atom is known once EmitSymbolTable receives all symbol definitions.
                        (section.RelativePointers ??= new()).Add((offset, inlineAddend));
                    }
                    else
                    {
                        addend += 4;
                        if (addend != 0)
                        {
                            BinaryPrimitives.WriteInt32LittleEndian(
                                data,
                                BinaryPrimitives.ReadInt32LittleEndian(data) +
                                (int)addend);
                        }
                    }
                    addend = 0;
                    break;

                default:
                    if (addend != 0)
                    {
                        fixed (byte *pData = data)
                        {
                            long inlineValue = Relocation.ReadValue(relocType, (void*)pData);
                            Relocation.WriteValue(relocType, (void*)pData, inlineValue + addend);
                            addend = 0;
                        }
                    }
                    break;
            }

            base.EmitRelocation(sectionIndex, offset, data, relocType, symbolName, addend);
        }

        private protected override void EmitSymbolTable(
            IDictionary<Utf8String, SymbolDefinition> definedSymbols,
            SortedSet<Utf8String> undefinedSymbols)
        {
            // With MH_SUBSECTIONS_VIA_SYMBOLS the linker can move each named atom independently.
            // Collect the source atoms before choosing the base for each relative pointer.
            var sourceSymbols = definedSymbols
                .Where(pair => _sections[pair.Value.SectionIndex] is { RelativePointers: not null, IsDwarfSection: false })
                .ToLookup(pair => _sections[pair.Value.SectionIndex], pair => (Offset: pair.Value.Value, Name: pair.Key));

            // Emit synthetic anchors after the section symbols created by EmitSectionsAndLayout
            // and before the remaining local symbols so all later symbol indexes account for them.
            uint symbolIndex = (uint)_symbolTable.Count;
            Utf8StringBuilder relocAnchorNameBuilder = new Utf8StringBuilder();
            int anchorOrdinal = 0;
            foreach (MachSection section in _sections)
            {
                if (section.RelativePointers is not { } pointers)
                    continue;

                // Merge symbols and fixups in offset order so named and synthetic anchors are only appended.
                // For aliases at the same offset, use the lexicographically last UTF-8 name.
                using var symbols = sourceSymbols[section].OrderBy(s => s.Offset).ThenBy(s => s.Name).GetEnumerator();
                bool hasSymbol = symbols.MoveNext();
                pointers.Sort((a, b) => a.Offset.CompareTo(b.Offset));
                for (int i = 0; i < pointers.Count; i++)
                {
                    (long offset, long inlineAddend) = pointers[i];
                    while (hasSymbol && symbols.Current.Offset <= offset)
                    {
                        var (symbolOffset, name) = symbols.Current;
                        section.RelocAnchors[symbolOffset] = new RelocAnchor(name);
                        hasSymbol = symbols.MoveNext();
                    }
                    pointers[i] = (offset, checked((int)PrepareRelptr32Addend(section, offset, inlineAddend)));
                }

                for (int i = 0; i < section.RelocAnchors.Count; i++)
                {
                    if (!section.RelocAnchors.GetValueAtIndex(i).Name.IsNull)
                        continue;

                    relocAnchorNameBuilder.Clear();
                    _symbolTable.Add(new MachSymbol
                    {
                        // Lowercase names avoid Mach-O's temporary-symbol naming convention;
                        // omitting N_EXT from Type keeps the anchors local to this object.
                        Name = relocAnchorNameBuilder.Append("lreloc_anchor"u8).Append(anchorOrdinal++).ToUtf8String(),
                        Section = section,
                        Value = section.VirtualAddress + (ulong)section.RelocAnchors.GetKeyAtIndex(i),
                        // ld-classic starts an atom at every symbol. A boundary at the first byte
                        // of the relocation cannot split the fixup, and N_NO_DEAD_STRIP preserves
                        // the newly split tail. Do not use N_ALT_ENTRY: ld-classic still creates an
                        // atom for it and has additional bugs when processing alternate entries.
                        Descriptor = N_NO_DEAD_STRIP,
                        Type = N_SECT,
                    });
                    // Relocation emission uses this recorded index instead of relying on the
                    // anchors occupying a contiguous range in the symbol table.
                    section.RelocAnchors.SetValueAtIndex(i, new RelocAnchor(default, symbolIndex++));
                }
            }
            _dySymbolTable.LocalSymbolsIndex = 0;
            _dySymbolTable.LocalSymbolsCount = symbolIndex;

            // Sort and insert all defined symbols
            var sortedDefinedSymbols = new List<MachSymbol>(definedSymbols.Count);
            foreach ((Utf8String name, SymbolDefinition definition) in definedSymbols)
            {
                MachSection section = _sections[definition.SectionIndex];
                // Sections in our object file should not be altered during native linking as the runtime
                // depends on the layout generated during compilation. For this reason we mark all symbols
                // with N_NO_DEAD_STRIP to prevent breaking up sections into subsections during linking.
                sortedDefinedSymbols.Add(new MachSymbol
                {
                    Name = name,
                    Section = section,
                    Value = section.VirtualAddress + (ulong)definition.Value,
                    Descriptor = N_NO_DEAD_STRIP,
                    Type = (byte)(N_SECT | N_EXT | (definition.Global ? 0 : N_PEXT)),
                });
            }
            sortedDefinedSymbols.Sort((symA, symB) => Comparer<Utf8String>.Default.Compare(symA.Name, symB.Name));
            foreach (MachSymbol definedSymbol in sortedDefinedSymbols)
            {
                _symbolTable.Add(definedSymbol);
                _symbolNameToIndex[definedSymbol.Name] = symbolIndex;
                symbolIndex++;
            }

            _dySymbolTable.ExternalSymbolsIndex = _dySymbolTable.LocalSymbolsCount;
            _dySymbolTable.ExternalSymbolsCount = (uint)definedSymbols.Count;

            uint savedSymbolIndex = symbolIndex;

            // Add the base symbol as an undefined symbol.
            if (_baseSymbolName is not null)
            {
                undefinedSymbols.Add(_baseSymbolName.Value);
            }

            foreach (Utf8String externSymbol in undefinedSymbols)
            {
                if (!_symbolNameToIndex.ContainsKey(externSymbol))
                {
                    var machSymbol = new MachSymbol
                    {
                        Name = externSymbol,
                        Section = null,
                        Value = 0,
                        Descriptor = 0,
                        Type = N_UNDF | N_EXT,
                    };
                    _symbolTable.Add(machSymbol);
                    _symbolNameToIndex[externSymbol] = symbolIndex;
                    symbolIndex++;
                }
            }

            _dySymbolTable.UndefinedSymbolsIndex = _dySymbolTable.LocalSymbolsCount + _dySymbolTable.ExternalSymbolsCount;
            _dySymbolTable.UndefinedSymbolsCount = symbolIndex - savedSymbolIndex;

            EmitCompactUnwindTable(definedSymbols);
        }

        private protected override void EmitRelocations(int sectionIndex, List<SymbolicRelocation> relocationList)
        {
            if (_cpuType == CPU_TYPE_ARM64)
            {
                EmitRelocationsArm64(sectionIndex, relocationList);
            }
            else
            {
                EmitRelocationsX64(sectionIndex, relocationList);
            }
        }

#if READYTORUN
        private bool IsEhFrameSection(int sectionIndex) => false;
#endif

        // Apple ld-prime stores the addend of SUBTRACTOR/UNSIGNED relocations in a
        // packed signed 20-bit field; values that don't fit go into a side table
        // that itself has a hard cap ("too many large addends", see issue #119380).
        // Sparse anchors at relocation sources keep every emitted addend inline
        // without placing symbols at arbitrary offsets.
        private const long MinimumRelptr32Addend = -(1L << 19);
        private const long MaximumRelptr32Addend = (1L << 19) - 1;

        // ld-prime only keeps values in this range in the relocation's packed addend field.
        private static bool FitsInSigned20Bits(long value) =>
            value >= MinimumRelptr32Addend && value <= MaximumRelptr32Addend;

        // For relocation source P and anchor A, store inlineAddend - (P - A), preserving the
        // original PC-relative value when the linker subtracts A. Create A at P when the nearest
        // preceding anchor cannot encode that value in ld-prime's signed 20-bit field.
        private static long PrepareRelptr32Addend(MachSection section, long offset, long inlineAddend)
        {
            // The final anchor is the nearest one at or before this relocation.
            int count = section.RelocAnchors.Count;
            long anchorOffset = count == 0 ? 0 : section.RelocAnchors.GetKeyAtIndex(count - 1);
            long storedAddend = checked(inlineAddend - (offset - anchorOffset));

            // Reuse the nearest preceding anchor while its adjusted addend remains encodable.
            if (FitsInSigned20Bits(storedAddend))
            {
                return storedAddend;
            }

            // An anchor at offset removes the distance term completely. If inlineAddend itself is
            // out of range, no source-position anchor can make this relocation encodable. We don't
            // expect this to happen in practice since inline addends are usually small offsets, so
            // just check with assert.
            Debug.Assert(FitsInSigned20Bits(inlineAddend), "The RELPTR32 addend cannot fit in ld-prime's signed 20-bit inline encoding.");

            if (anchorOffset != offset)
                section.RelocAnchors.Add(offset, default);
            return inlineAddend;
        }

        private uint GetRelocAnchorSymbolIndex(int sectionIndex, long offset)
        {
            MachSection section = _sections[sectionIndex];
            int index = section.FindRelocAnchor(offset);
            if (index < 0)
                return (uint)sectionIndex;

            RelocAnchor anchor = section.RelocAnchors.GetValueAtIndex(index);
            return anchor.Name.IsNull ? anchor.SymbolIndex : _symbolNameToIndex[anchor.Name];
        }

        private void EmitRelocationsX64(int sectionIndex, List<SymbolicRelocation> relocationList)
        {
            ICollection<MachRelocation> sectionRelocations = _sections[sectionIndex].Relocations;

            relocationList.Reverse();
            foreach (SymbolicRelocation symbolicRelocation in relocationList)
            {
                if (symbolicRelocation.Type == RelocType.IMAGE_REL_SYMBOL_SIZE
                    && _rangeSymbols.TryGetValue(symbolicRelocation.SymbolName, out (Utf8String, Utf8String, int) range))
                {
                    // Represent as X86_64_RELOC_SUBTRACTOR + X86_64_RELOC_UNSIGNED.
                    (Utf8String StartNode, Utf8String EndNode, int Size) = range;
                    uint startSymbolIndex = _symbolNameToIndex[StartNode];
                    uint endSymbolIndex = _symbolNameToIndex[EndNode];
                    sectionRelocations.Add(
                        new MachRelocation
                        {
                            Address = (int)symbolicRelocation.Offset,
                            SymbolOrSectionIndex = startSymbolIndex,
                            Length = 4,
                            RelocationType = X86_64_RELOC_SUBTRACTOR,
                            IsExternal = true,
                            IsPCRelative = false,
                        });
                    sectionRelocations.Add(
                        new MachRelocation
                        {
                            Address = (int)symbolicRelocation.Offset,
                            SymbolOrSectionIndex = endSymbolIndex,
                            Length = 4,
                            RelocationType = X86_64_RELOC_UNSIGNED,
                            IsExternal = true,
                            IsPCRelative = false,
                        });
                    continue;
                }

                uint symbolIndex = _symbolNameToIndex[symbolicRelocation.SymbolName];

                if (symbolicRelocation.Type == IMAGE_REL_BASED_DIR64)
                {
                    bool isExternal = !IsSectionSymbolName(symbolicRelocation.SymbolName);
                    sectionRelocations.Add(
                        new MachRelocation
                        {
                            Address = (int)symbolicRelocation.Offset,
                            SymbolOrSectionIndex = isExternal ? symbolIndex : symbolIndex + 1,
                            Length = 8,
                            RelocationType = X86_64_RELOC_UNSIGNED,
                            IsExternal = isExternal,
                            IsPCRelative = false,
                        });
                }
                else if (symbolicRelocation.Type == IMAGE_REL_BASED_RELPTR32 && IsEhFrameSection(sectionIndex))
                {
                    uint baseSymbolIndex = GetRelocAnchorSymbolIndex(sectionIndex, symbolicRelocation.Offset);

                    sectionRelocations.Add(
                        new MachRelocation
                        {
                            Address = (int)symbolicRelocation.Offset,
                            SymbolOrSectionIndex = baseSymbolIndex,
                            Length = 4,
                            RelocationType = X86_64_RELOC_SUBTRACTOR,
                            IsExternal = true,
                            IsPCRelative = false,
                        });
                    sectionRelocations.Add(
                        new MachRelocation
                        {
                            Address = (int)symbolicRelocation.Offset,
                            SymbolOrSectionIndex = symbolIndex,
                            Length = 4,
                            RelocationType = X86_64_RELOC_UNSIGNED,
                            IsExternal = true,
                            IsPCRelative = false,
                        });
                }
                else if (symbolicRelocation.Type is IMAGE_REL_BASED_RELPTR32 or IMAGE_REL_BASED_REL32)
                {
                    sectionRelocations.Add(
                        new MachRelocation
                        {
                            Address = (int)symbolicRelocation.Offset,
                            SymbolOrSectionIndex = symbolIndex,
                            Length = 4,
                            // RELPTR32 describes a data field even when its target is a method.
                            RelocationType = symbolicRelocation.Type == IMAGE_REL_BASED_RELPTR32
                                ? X86_64_RELOC_SIGNED
                                : X86_64_RELOC_BRANCH,
                            IsExternal = true,
                            IsPCRelative = true,
                        });
                }
                else if (symbolicRelocation.Type == IMAGE_REL_BASED_ADDR32NB)
                {
                    if (_baseSymbolName is null)
                    {
                        throw new NotSupportedException("A base symbol name must be provided for IMAGE_REL_BASED_ADDR32NB relocations.");
                    }

                    Debug.Assert(_symbolNameToIndex.ContainsKey(_baseSymbolName.Value));

                    // Represent as X86_64_RELOC_SUBTRACTOR + X86_64_RELOC_UNSIGNED against the base symbol.
                    sectionRelocations.Add(
                        new MachRelocation
                        {
                            Address = (int)symbolicRelocation.Offset,
                            SymbolOrSectionIndex = _symbolNameToIndex[_baseSymbolName.Value],
                            Length = 4,
                            RelocationType = X86_64_RELOC_SUBTRACTOR,
                            IsExternal = true,
                            IsPCRelative = false,
                        });
                    sectionRelocations.Add(
                        new MachRelocation
                        {
                            Address = (int)symbolicRelocation.Offset,
                            SymbolOrSectionIndex = (uint)symbolIndex,
                            Length = 4,
                            RelocationType = X86_64_RELOC_UNSIGNED,
                            IsExternal = true,
                            IsPCRelative = false,
                        });
                }
                else
                {
                    throw new NotSupportedException("Unknown relocation type: " + symbolicRelocation.Type);
                }
            }
        }

        private void EmitRelocationsArm64(int sectionIndex, List<SymbolicRelocation> relocationList)
        {
            ICollection<MachRelocation> sectionRelocations = _sections[sectionIndex].Relocations;

            relocationList.Reverse();
            foreach (SymbolicRelocation symbolicRelocation in relocationList)
            {
                if (symbolicRelocation.Type == RelocType.IMAGE_REL_SYMBOL_SIZE
                    && _rangeSymbols.TryGetValue(symbolicRelocation.SymbolName, out (Utf8String, Utf8String, int) range))
                {
                    // Represent as ARM64_RELOC_SUBTRACTOR + ARM64_RELOC_UNSIGNED.
                    (Utf8String StartNode, Utf8String EndNode, _) = range;
                    uint startSymbolIndex = _symbolNameToIndex[StartNode];
                    uint endSymbolIndex = _symbolNameToIndex[EndNode];
                    sectionRelocations.Add(
                        new MachRelocation
                        {
                            Address = (int)symbolicRelocation.Offset,
                            SymbolOrSectionIndex = startSymbolIndex,
                            Length = 4,
                            RelocationType = ARM64_RELOC_SUBTRACTOR,
                            IsExternal = true,
                            IsPCRelative = false,
                        });
                    sectionRelocations.Add(
                        new MachRelocation
                        {
                            Address = (int)symbolicRelocation.Offset,
                            SymbolOrSectionIndex = endSymbolIndex,
                            Length = 4,
                            RelocationType = ARM64_RELOC_UNSIGNED,
                            IsExternal = true,
                            IsPCRelative = false,
                        });
                    continue;
                }

                uint symbolIndex = _symbolNameToIndex[symbolicRelocation.SymbolName];

                if (symbolicRelocation.Type is IMAGE_REL_BASED_ARM64_BRANCH26 or IMAGE_REL_BASED_ARM64_PAGEBASE_REL21 or IMAGE_REL_BASED_ARM64_PAGEOFFSET_12A or IMAGE_REL_BASED_ARM64_PAGEOFFSET_12L)
                {
                    if (symbolicRelocation.Addend != 0)
                    {
                        sectionRelocations.Add(
                            new MachRelocation
                            {
                                Address = (int)symbolicRelocation.Offset,
                                SymbolOrSectionIndex = (uint)symbolicRelocation.Addend,
                                Length = 4,
                                RelocationType = ARM64_RELOC_ADDEND,
                                IsExternal = false,
                                IsPCRelative = false,
                            });
                    }

                    byte type = symbolicRelocation.Type switch
                    {
                        IMAGE_REL_BASED_ARM64_BRANCH26 => ARM64_RELOC_BRANCH26,
                        IMAGE_REL_BASED_ARM64_PAGEBASE_REL21 => ARM64_RELOC_PAGE21,
                        IMAGE_REL_BASED_ARM64_PAGEOFFSET_12A => ARM64_RELOC_PAGEOFF12,
                        IMAGE_REL_BASED_ARM64_PAGEOFFSET_12L => ARM64_RELOC_PAGEOFF12,
                        _ => 0
                    };

                    sectionRelocations.Add(
                        new MachRelocation
                        {
                            Address = (int)symbolicRelocation.Offset,
                            SymbolOrSectionIndex = symbolIndex,
                            Length = 4,
                            RelocationType = type,
                            IsExternal = true,
                            IsPCRelative = symbolicRelocation.Type is IMAGE_REL_BASED_ARM64_BRANCH26 or IMAGE_REL_BASED_ARM64_PAGEBASE_REL21,
                        });
                }
                else if (symbolicRelocation.Type == IMAGE_REL_BASED_DIR64)
                {
                    bool isExternal = !IsSectionSymbolName(symbolicRelocation.SymbolName);
                    sectionRelocations.Add(
                        new MachRelocation
                        {
                            Address = (int)symbolicRelocation.Offset,
                            SymbolOrSectionIndex = isExternal ? symbolIndex : symbolIndex + 1,
                            Length = 8,
                            RelocationType = ARM64_RELOC_UNSIGNED,
                            IsExternal = isExternal,
                            IsPCRelative = false,
                        });
                }
                else if (symbolicRelocation.Type == IMAGE_REL_BASED_RELPTR32)
                {
                    uint baseSymbolIndex = GetRelocAnchorSymbolIndex(sectionIndex, symbolicRelocation.Offset);

                    // This one is tough... needs to be represented by ARM64_RELOC_SUBTRACTOR + ARM64_RELOC_UNSIGNED.
                    sectionRelocations.Add(
                        new MachRelocation
                        {
                            Address = (int)symbolicRelocation.Offset,
                            SymbolOrSectionIndex = baseSymbolIndex,
                            Length = 4,
                            RelocationType = ARM64_RELOC_SUBTRACTOR,
                            IsExternal = true,
                            IsPCRelative = false,
                        });
                    sectionRelocations.Add(
                        new MachRelocation
                        {
                            Address = (int)symbolicRelocation.Offset,
                            SymbolOrSectionIndex = symbolIndex,
                            Length = 4,
                            RelocationType = ARM64_RELOC_UNSIGNED,
                            IsExternal = true,
                            IsPCRelative = false,
                        });
                }
                else if (symbolicRelocation.Type == IMAGE_REL_BASED_ADDR32NB)
                {
                    if (_baseSymbolName is null)
                    {
                        throw new NotSupportedException("A base symbol name must be provided for IMAGE_REL_BASED_ADDR32NB relocations.");
                    }

                    Debug.Assert(_symbolNameToIndex.ContainsKey(_baseSymbolName.Value));

                    // Represent as ARM64_RELOC_SUBTRACTOR + ARM64_RELOC_UNSIGNED against the base symbol.
                    sectionRelocations.Add(
                        new MachRelocation
                        {
                            Address = (int)symbolicRelocation.Offset,
                            SymbolOrSectionIndex = _symbolNameToIndex[_baseSymbolName.Value],
                            Length = 4,
                            RelocationType = ARM64_RELOC_SUBTRACTOR,
                            IsExternal = true,
                            IsPCRelative = false,
                        });
                    sectionRelocations.Add(
                        new MachRelocation
                        {
                            Address = (int)symbolicRelocation.Offset,
                            SymbolOrSectionIndex = (uint)symbolIndex,
                            Length = 4,
                            RelocationType = ARM64_RELOC_UNSIGNED,
                            IsExternal = true,
                            IsPCRelative = false,
                        });
                }
                else
                {
                    throw new NotSupportedException("Unknown relocation type: " + symbolicRelocation.Type);
                }
            }
        }

        partial void EmitCompactUnwindTable(IDictionary<Utf8String, SymbolDefinition> definedSymbols);

        private protected override Utf8String ExternCName(Utf8String name) => Utf8String.Concat("_"u8, name.AsSpan());

        private static bool IsSectionSymbolName(Utf8String symbolName) => symbolName.AsSpan().StartsWith((byte)'l');

        private struct MachHeader64
        {
            public uint CpuType { get; set; }
            public uint CpuSubType { get; set; }
            public uint FileType { get; set; }
            public uint NumberOfCommands { get; set; }
            public uint SizeOfCommands { get; set; }
            public uint Flags { get; set; }
            public uint Reserved { get; set; }

            public static int HeaderSize => 32;

            public void Write(Stream stream)
            {
                Span<byte> buffer = stackalloc byte[HeaderSize];

                BinaryPrimitives.WriteUInt32LittleEndian(buffer.Slice(0, 4), MH_MAGIC_64);
                BinaryPrimitives.WriteUInt32LittleEndian(buffer.Slice(4, 4), (uint)CpuType);
                BinaryPrimitives.WriteUInt32LittleEndian(buffer.Slice(8, 4), CpuSubType);
                BinaryPrimitives.WriteUInt32LittleEndian(buffer.Slice(12, 4), FileType);
                BinaryPrimitives.WriteUInt32LittleEndian(buffer.Slice(16, 4), NumberOfCommands);
                BinaryPrimitives.WriteUInt32LittleEndian(buffer.Slice(20, 4), SizeOfCommands);
                BinaryPrimitives.WriteUInt32LittleEndian(buffer.Slice(24, 4), Flags);
                BinaryPrimitives.WriteUInt32LittleEndian(buffer.Slice(28, 4), Reserved);

                stream.Write(buffer);
            }
        }

        public struct MachSegment64Header
        {
            public string Name { get; set; }
            public ulong Address { get; set; }
            public ulong Size { get; set; }
            public ulong FileOffset { get; set; }
            public ulong FileSize { get; set; }
            public uint MaximumProtection { get; set; }
            public uint InitialProtection { get; set; }
            public uint NumberOfSections { get; set; }
            public uint Flags { get; set; }

            public static int HeaderSize => 72;

            public void Write(Stream stream)
            {
                Span<byte> buffer = stackalloc byte[HeaderSize];

                BinaryPrimitives.WriteUInt32LittleEndian(buffer.Slice(0, 4), LC_SEGMENT_64);
                BinaryPrimitives.WriteUInt32LittleEndian(buffer.Slice(4, 4), (uint)(HeaderSize + NumberOfSections * MachSection.HeaderSize));
                bool encoded = Encoding.UTF8.TryGetBytes(Name, buffer.Slice(8, 16), out _);
                Debug.Assert(encoded);
                BinaryPrimitives.WriteUInt64LittleEndian(buffer.Slice(24, 8), Address);
                BinaryPrimitives.WriteUInt64LittleEndian(buffer.Slice(32, 8), Size);
                BinaryPrimitives.WriteUInt64LittleEndian(buffer.Slice(40, 8), FileOffset);
                BinaryPrimitives.WriteUInt64LittleEndian(buffer.Slice(48, 8), FileSize);
                BinaryPrimitives.WriteUInt32LittleEndian(buffer.Slice(56, 4), MaximumProtection);
                BinaryPrimitives.WriteUInt32LittleEndian(buffer.Slice(60, 4), InitialProtection);
                BinaryPrimitives.WriteUInt32LittleEndian(buffer.Slice(64, 4), NumberOfSections);
                BinaryPrimitives.WriteUInt32LittleEndian(buffer.Slice(68, 4), Flags);

                stream.Write(buffer);
            }
        }

        // A named anchor is resolved through the symbol table. A synthetic anchor gets its index during emission.
        private readonly record struct RelocAnchor(Utf8String Name, uint SymbolIndex = 0);

        private sealed class MachSection
        {
            private Stream dataStream;
            private List<MachRelocation> relocationCollection;

            public string SectionName { get; private init; }
            public string SegmentName { get; private init; }
            public ulong VirtualAddress { get; set; }
            public ulong Size => (ulong)dataStream.Length;
            public uint FileOffset { get; set; }
            public uint Log2Alignment { get; set; }
            public uint RelocationOffset { get; set; }
            public uint NumberOfRelocationEntries => relocationCollection is null ? 0u : (uint)relocationCollection.Count;
            public uint Flags { get; set; }

            public uint Type => Flags & 0xFF;

            // These classifications determine whether an anchor has file-backed storage and can
            // safely introduce an atom boundary.
            public bool IsZeroFill => Type is S_ZEROFILL or S_GB_ZEROFILL or S_THREAD_LOCAL_ZEROFILL;
            public bool IsInFile => Size > 0 && !IsZeroFill;
            public bool IsExecutable => (Flags & (S_ATTR_SOME_INSTRUCTIONS | S_ATTR_PURE_INSTRUCTIONS)) != 0;

            public bool IsDwarfSection { get; }

            public IList<MachRelocation> Relocations => relocationCollection ??= new List<MachRelocation>();

            public List<(long Offset, long Addend)> RelativePointers;
            public SortedList<long, RelocAnchor> RelocAnchors { get; } = new();

            public int FindRelocAnchor(long offset)
            {
                int lower = 0;
                int upper = RelocAnchors.Count;
                while (lower < upper)
                {
                    int middle = lower + (upper - lower) / 2;
                    if (RelocAnchors.GetKeyAtIndex(middle) <= offset)
                        lower = middle + 1;
                    else
                        upper = middle;
                }
                return lower - 1;
            }

            public Stream Stream => dataStream;
            public byte SectionIndex { get; set; }

            public static int HeaderSize => 80; // 64-bit section

            public MachSection(string segmentName, string sectionName, Stream stream)
            {
                ArgumentNullException.ThrowIfNull(segmentName);
                ArgumentNullException.ThrowIfNull(sectionName);

                this.SegmentName = segmentName;
                this.SectionName = sectionName;
                this.IsDwarfSection = segmentName == "__DWARF";
                this.dataStream = stream;
                this.relocationCollection = null;
            }

            public void WriteData(Stream output)
            {
                dataStream.Position = 0;
                if (RelativePointers is { Count: > 0 } pointers)
                {
                    // Apply the sorted fixups as we copy, keeping room for a field that straddles a buffer boundary.
                    long length = dataStream.Length;
                    long lastOffset = pointers[^1].Offset;
                    if (lastOffset > length - sizeof(int))
                        throw new EndOfStreamException($"RELPTR32 at offset 0x{lastOffset:X} extends past {SegmentName},{SectionName} (size 0x{length:X}).");

                    Span<byte> buffer = stackalloc byte[4096];
                    int index = 0;
                    while (index < pointers.Count)
                    {
                        long start = dataStream.Position;
                        int count = (int)Math.Min(length - start, buffer.Length - (sizeof(int) - 1));
                        dataStream.ReadExactly(buffer[..count]);

                        while (index < pointers.Count && pointers[index].Offset < start + count)
                        {
                            (long offset, long addend) = pointers[index++];
                            int field = (int)(offset - start);
                            if (field + sizeof(int) > count)
                            {
                                dataStream.ReadExactly(buffer[count..(field + sizeof(int))]);
                                count = field + sizeof(int);
                            }
                            BinaryPrimitives.WriteInt32LittleEndian(buffer[field..], (int)addend);
                        }

                        output.Write(buffer[..count]);
                    }
                }
                dataStream.CopyTo(output);
            }

            public void WriteHeader(Stream stream)
            {
                Span<byte> buffer = stackalloc byte[HeaderSize];

                buffer.Clear();
                bool encoded = Encoding.UTF8.TryGetBytes(SectionName, buffer.Slice(0, 16), out _);
                Debug.Assert(encoded);
                encoded = Encoding.UTF8.TryGetBytes(SegmentName, buffer.Slice(16, 16), out _);
                Debug.Assert(encoded);
                BinaryPrimitives.WriteUInt64LittleEndian(buffer.Slice(32, 8), VirtualAddress);
                BinaryPrimitives.WriteUInt64LittleEndian(buffer.Slice(40, 8), Size);
                BinaryPrimitives.WriteUInt32LittleEndian(buffer.Slice(48, 4), FileOffset);
                BinaryPrimitives.WriteUInt32LittleEndian(buffer.Slice(52, 4), Log2Alignment);
                BinaryPrimitives.WriteUInt32LittleEndian(buffer.Slice(56, 4), RelocationOffset);
                BinaryPrimitives.WriteUInt32LittleEndian(buffer.Slice(60, 4), NumberOfRelocationEntries);
                BinaryPrimitives.WriteUInt32LittleEndian(buffer.Slice(64, 4), Flags);

                stream.Write(buffer);
            }
        }

        private sealed class MachRelocation
        {
            public int Address { get; init; }
            public uint SymbolOrSectionIndex { get; init; }
            public bool IsPCRelative { get; init; }
            public bool IsExternal { get; init; }
            public byte Length { get; init; }
            public byte RelocationType { get; init; }

            public void Write(Stream stream)
            {
                Span<byte> relocationBuffer = stackalloc byte[8];
                uint info = SymbolOrSectionIndex;
                info |= IsPCRelative ? 0x1_00_00_00u : 0u;
                info |= Length switch { 1 => 0u << 25, 2 => 1u << 25, 4 => 2u << 25, _ => 3u << 25 };
                info |= IsExternal ? 0x8_00_00_00u : 0u;
                info |= (uint)RelocationType << 28;
                BinaryPrimitives.WriteInt32LittleEndian(relocationBuffer, Address);
                BinaryPrimitives.WriteUInt32LittleEndian(relocationBuffer.Slice(4), info);
                stream.Write(relocationBuffer);
            }
        }

        private sealed class MachSymbol
        {
            public Utf8String Name { get; init; }
            public byte Type { get; init; }
            public MachSection Section { get; init; }
            public ushort Descriptor { get; init; }
            public ulong Value { get; init; }

            public void Write(Stream stream, MachStringTable stringTable)
            {
                Span<byte> buffer = stackalloc byte[16];
                uint nameIndex = stringTable.GetStringOffset(Name);

                BinaryPrimitives.WriteUInt32LittleEndian(buffer.Slice(0, 4), nameIndex);
                buffer[4] = Type;
                buffer[5] = (byte)(Section?.SectionIndex ?? 0);
                BinaryPrimitives.WriteUInt16LittleEndian(buffer.Slice(6, 2), Descriptor);
                BinaryPrimitives.WriteUInt64LittleEndian(buffer.Slice(8), Value);

                stream.Write(buffer);
            }
        }

        private sealed class MachSymbolTableCommandHeader
        {
            public uint SymbolTableOffset { get; set; }
            public uint NumberOfSymbols { get; set; }
            public uint StringTableOffset { get; set; }
            public uint StringTableSize { get; set; }

            public static int HeaderSize => 24;

            public void Write(Stream stream)
            {
                Span<byte> buffer = stackalloc byte[HeaderSize];

                BinaryPrimitives.WriteUInt32LittleEndian(buffer.Slice(0, 4), LC_SYMTAB);
                BinaryPrimitives.WriteUInt32LittleEndian(buffer.Slice(4, 4), (uint)HeaderSize);
                BinaryPrimitives.WriteUInt32LittleEndian(buffer.Slice(8, 4), SymbolTableOffset);
                BinaryPrimitives.WriteUInt32LittleEndian(buffer.Slice(12, 4), NumberOfSymbols);
                BinaryPrimitives.WriteUInt32LittleEndian(buffer.Slice(16, 4), StringTableOffset);
                BinaryPrimitives.WriteUInt32LittleEndian(buffer.Slice(20, 4), StringTableSize);

                stream.Write(buffer);
            }
        }

        private sealed class MachDynamicLinkEditSymbolTable
        {
            public uint LocalSymbolsIndex { get; set; }
            public uint LocalSymbolsCount { get; set; }
            public uint ExternalSymbolsIndex { get; set; }
            public uint ExternalSymbolsCount { get; set; }
            public uint UndefinedSymbolsIndex { get; set; }
            public uint UndefinedSymbolsCount { get; set; }
            public uint TableOfContentsOffset { get; set; }
            public uint TableOfContentsCount { get; set; }
            public uint ModuleTableOffset { get; set; }
            public uint ModuleTableCount { get; set; }
            public uint ExternalReferenceTableOffset { get; set; }
            public uint ExternalReferenceTableCount { get; set; }
            public uint IndirectSymbolTableOffset { get; set; }
            public uint IndirectSymbolTableCount { get; set; }
            public uint ExternalRelocationTableOffset { get; set; }
            public uint ExternalRelocationTableCount { get; set; }
            public uint LocalRelocationTableOffset { get; set; }
            public uint LocalRelocationTableCount { get; set; }

            public static int HeaderSize => 80;

            public void Write(Stream stream)
            {
                Span<byte> buffer = stackalloc byte[HeaderSize];

                BinaryPrimitives.WriteUInt32LittleEndian(buffer.Slice(0, 4), LC_DYSYMTAB);
                BinaryPrimitives.WriteUInt32LittleEndian(buffer.Slice(4, 4), (uint)HeaderSize);
                BinaryPrimitives.WriteUInt32LittleEndian(buffer.Slice(8, 4), LocalSymbolsIndex);
                BinaryPrimitives.WriteUInt32LittleEndian(buffer.Slice(12, 4), LocalSymbolsCount);
                BinaryPrimitives.WriteUInt32LittleEndian(buffer.Slice(16, 4), ExternalSymbolsIndex);
                BinaryPrimitives.WriteUInt32LittleEndian(buffer.Slice(20, 4), ExternalSymbolsCount);
                BinaryPrimitives.WriteUInt32LittleEndian(buffer.Slice(24, 4), UndefinedSymbolsIndex);
                BinaryPrimitives.WriteUInt32LittleEndian(buffer.Slice(28, 4), UndefinedSymbolsCount);
                BinaryPrimitives.WriteUInt32LittleEndian(buffer.Slice(32, 4), TableOfContentsOffset);
                BinaryPrimitives.WriteUInt32LittleEndian(buffer.Slice(36, 4), TableOfContentsCount);
                BinaryPrimitives.WriteUInt32LittleEndian(buffer.Slice(40, 4), ModuleTableOffset);
                BinaryPrimitives.WriteUInt32LittleEndian(buffer.Slice(44, 4), ModuleTableCount);
                BinaryPrimitives.WriteUInt32LittleEndian(buffer.Slice(48, 4), ExternalReferenceTableOffset);
                BinaryPrimitives.WriteUInt32LittleEndian(buffer.Slice(52, 4), ExternalReferenceTableCount);
                BinaryPrimitives.WriteUInt32LittleEndian(buffer.Slice(56, 4), IndirectSymbolTableOffset);
                BinaryPrimitives.WriteUInt32LittleEndian(buffer.Slice(60, 4), IndirectSymbolTableCount);
                BinaryPrimitives.WriteUInt32LittleEndian(buffer.Slice(64, 4), ExternalRelocationTableOffset);
                BinaryPrimitives.WriteUInt32LittleEndian(buffer.Slice(68, 4), ExternalRelocationTableCount);
                BinaryPrimitives.WriteUInt32LittleEndian(buffer.Slice(72, 4), LocalRelocationTableOffset);
                BinaryPrimitives.WriteUInt32LittleEndian(buffer.Slice(76, 4), LocalRelocationTableCount);

                stream.Write(buffer);
            }
        }

        private struct MachBuildVersionCommandHeader
        {
            public uint Platform;
            public uint MinimumPlatformVersion { get; set; }
            public uint SdkVersion { get; set; }

            public static int HeaderSize => 24;

            public void Write(Stream stream)
            {
                Span<byte> buffer = stackalloc byte[HeaderSize];

                BinaryPrimitives.WriteUInt32LittleEndian(buffer.Slice(0, 4), LC_BUILD_VERSION);
                BinaryPrimitives.WriteUInt32LittleEndian(buffer.Slice(4, 4), (uint)HeaderSize);
                BinaryPrimitives.WriteUInt32LittleEndian(buffer.Slice(8, 4), Platform);
                BinaryPrimitives.WriteUInt32LittleEndian(buffer.Slice(12, 4), MinimumPlatformVersion);
                BinaryPrimitives.WriteUInt32LittleEndian(buffer.Slice(16, 4), SdkVersion);
                BinaryPrimitives.WriteUInt32LittleEndian(buffer.Slice(20, 4), 0); // No tools

                stream.Write(buffer);
            }
        }

        private sealed class MachStringTable : StringTableBuilder
        {
            public MachStringTable()
            {
                // Always start the table with empty string
                GetStringOffset(Utf8String.Empty);
            }
        }
    }
}
