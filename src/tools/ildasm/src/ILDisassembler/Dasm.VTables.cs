// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text;
using static Microsoft.DotNet.ILDisassembler.MetadataHelpers;

namespace Microsoft.DotNet.ILDisassembler;

/// <summary>
/// The image settings of the manifest, the vtable fixups and the exports.
/// </summary>
internal sealed partial class Dasm
{
    private struct VTableRef
    {
        public EntityHandle Method;
        public int Entry;
        public int Slot;
    }

    private struct EATableRef
    {
        public EntityHandle Method;
        public string? Name;
    }

    private readonly List<VTableRef> _vtableRefs = new();
    private readonly List<EATableRef> _eatRefs = new();
    private int _eatBase;

    /// <summary>The COR_VTABLE_* flags of a vtable fixup (IMAGE_COR_VTABLEFIXUP.Type); SRM does not define them.</summary>
    [Flags]
    private enum VTableFixupFlags : ushort
    {
        Int32 = 0x01,
        Int64 = 0x02,
        FromUnmanaged = 0x04,
        FromUnmanagedRetainAppDomain = 0x08,
        CallMostDerived = 0x10,
    }

    /// <summary>IMAGE_COR_VTABLEFIXUP: RVA (4), Count (2), Type (2).</summary>
    private const int VTableFixupSize = 8;
    private const int VTableFixupCountOffset = 4;
    private const int VTableFixupTypeOffset = 6;

    /// <summary>IMAGE_EXPORT_DIRECTORY, of which the fields from the ordinal base on are used.</summary>
    private const int ExportDirectorySize = 40;
    private const int ExportOrdinalBaseOffset = 16;
    private const int ExportNumberOfFunctionsOffset = 20;
    private const int ExportNumberOfNamesOffset = 24;
    private const int ExportAddressOfFunctionsOffset = 28;
    private const int ExportAddressOfNamesOffset = 32;
    private const int ExportAddressOfNameOrdinalsOffset = 36;

    /// <summary>The export stub: a 2-byte jump instruction followed by the address of the vtable fixup slot.</summary>
    private const int ExportStubSlotAddressOffset = 2;
    private const int ExportStubSize = 10;

    /// <summary>The vtable fixups for /HEADERS (and for the header comment when no header disassembler runs).</summary>
    internal void DumpVTables()
    {
        CorHeader cor = _pe.PEHeaders.CorHeader!;
        DirectoryEntry dir = cor.VtableFixupsDirectory;
        if (dir.RelativeVirtualAddress == 0)
        {
            return;
        }

        PrintLine("// VTableFixup Directory:");
        int count = dir.Size / VTableFixupSize;
        if (!TryGetBytesAtRva((uint)dir.RelativeVirtualAddress, dir.Size, out ReadOnlySpan<byte> fixups) || fixups.Length < dir.Size)
        {
            PrintLine("// Failed to get vtable fix-up table.");
            PrintLine("");
            return;
        }

        for (int i = 0; i < count; i++)
        {
            ReadOnlySpan<byte> fixup = fixups.Slice(i * VTableFixupSize);
            uint rva = ReadUInt32(fixup, 0);
            ushort n = ReadUInt16(fixup, VTableFixupCountOffset);
            VTableFixupFlags type = (VTableFixupFlags)ReadUInt16(fixup, VTableFixupTypeOffset);
            PrintLine($"//   IMAGE_COR_VTABLEFIXUP[{i}]:");
            PrintLine($"//       RVA:               0x{rva:x8}");
            PrintLine($"//       Count:             0x{n:x4}");
            PrintLine($"//       Type:              0x{(ushort)type:x4}");
            ReadOnlySpan<byte> slots = BytesAtRva(rva);
            if (slots.IsEmpty)
            {
                PrintLine("// Bogus RVA for entry.");
                continue;
            }

            int p = 0;
            for (int s = 0; s < n; s++)
            {
                if ((type & VTableFixupFlags.Int32) != 0)
                {
                    uint tok = ReadUInt32(slots, p);
                    PrintLine($"//         [0x{s:x4}]            (0x{tok:x8})");
                    p += sizeof(uint);
                    if (!TryGetHandle((int)tok, out Handle h))
                    {
                        PrintError($"error :  invalid token ({tok:x8})");
                    }
                    else if (h.Kind != HandleKind.MethodDefinition)
                    {
                        PrintError($"error : unexpected token type, expected {(int)HandleKind.MethodDefinition:x2}, got {(int)h.Kind:x2}");
                    }
                }
                else
                {
                    ulong v = ReadUInt64(slots, p);
                    PrintLine($"//         [0x{s:x4}]            (0x{v,16:x})");
                    p += sizeof(ulong);
                    if (!TryGetHandle((int)(uint)v, out Handle _))
                    {
                        PrintError($"error :  invalid token ({(uint)v:x8})");
                    }
                }
            }
        }

        PrintLine("");
    }

    /// <summary>The image settings (.imagebase, .subsystem, .corflags...), exports and vtable fixups of the manifest.</summary>
    private void DumpVtable()
    {
        PEHeader pe = _pe.PEHeaders.PEHeader!;
        CorHeader cor = _pe.PEHeaders.CorHeader!;
        if (IsPE32)
        {
            PrintLine($"{Indent}{KEYWORD(".imagebase")} 0x{pe.ImageBase:x8}");
            PrintLine($"{Indent}{KEYWORD(".file alignment")} 0x{pe.FileAlignment:x8}");
            PrintLine($"{Indent}{KEYWORD(".stackreserve")} 0x{pe.SizeOfStackReserve:x8}");
        }
        else
        {
            PrintLine($"{Indent}{KEYWORD(".imagebase")} 0x{pe.ImageBase:x16}");
            PrintLine($"{Indent}{KEYWORD(".file alignment")} 0x{pe.FileAlignment:x8}");
            PrintLine($"{Indent}{KEYWORD(".stackreserve")} 0x{pe.SizeOfStackReserve:x16}");
        }

        string subsystem = pe.Subsystem switch
        {
            Subsystem.Unknown => "UNKNOWN",
            Subsystem.Native => "NATIVE",
            Subsystem.WindowsGui => "WINDOWS_GUI",
            Subsystem.WindowsCui => "WINDOWS_CUI",
            Subsystem.OS2Cui => "OS2_CUI",
            Subsystem.PosixCui => "POSIX_CUI",
            Subsystem.NativeWindows => "NATIVE_WINDOWS",
            Subsystem.WindowsCEGui => "WINDOWS_CE_GUI",
            Subsystem.EfiApplication => "EFI_APPLICATION",
            Subsystem.EfiBootServiceDriver => "EFI_BOOT_SERVICE_DRIVER",
            Subsystem.EfiRuntimeDriver => "EFI_RUNTIME_DRIVER",
            Subsystem.EfiRom => "EFI_ROM",
            Subsystem.Xbox => "XBOX",
            _ => "<illegal value>",
        };
        PrintLine($"{Indent}{KEYWORD(".subsystem")} 0x{(int)pe.Subsystem:x4}       {COMMENT(subsystem, CommentFormat.SingleLine)}");

        CorFlags flags = cor.Flags;
        StringBuilder builder = new();
        builder.Append($"{Indent}{KEYWORD(".corflags")} 0x{(uint)flags:x8}");
        if (flags != 0)
        {
            StringBuilder c = new("    // ");
            if ((flags & CorFlags.ILOnly) != 0) c.Append(" ILONLY");
            if ((flags & CorFlags.Requires32Bit) != 0 && (flags & CorFlags.Prefers32Bit) == 0) c.Append(" 32BITREQUIRED");
            if ((flags & CorFlags.Requires32Bit) != 0 && (flags & CorFlags.Prefers32Bit) != 0) c.Append(" 32BITPREFERRED");
            if ((flags & CorFlags.ILLibrary) != 0) c.Append(" IL_LIBRARY");
            if ((flags & CorFlags.TrackDebugData) != 0) c.Append(" TRACKDEBUGDATA");
            builder.Append(COMMENT(c.ToString()));
        }

        PrintLine(builder);

        DumpEATEntries();

        _vtableRefs.Clear();
        DirectoryEntry vt = cor.VtableFixupsDirectory;
        if (vt.Size != 0)
        {
            SectionHeader? shn = SectionOf((uint)vt.RelativeVirtualAddress);
            if (shn is null)
            {
                return;
            }

            ReadOnlySpan<byte> entries = RawSectionBytes(shn.Value, (uint)vt.RelativeVirtualAddress, (uint)vt.Size);
            int k = 0;
            for (int j = vt.Size; j > 0; j -= VTableFixupSize, k++)
            {
                int off = k * VTableFixupSize;
                if (off + VTableFixupSize > entries.Length)
                {
                    break;
                }

                uint addr = ReadUInt32(entries, off);
                ushort count = ReadUInt16(entries, off + VTableFixupCountOffset);
                VTableFixupFlags type = (VTableFixupFlags)ReadUInt16(entries, off + VTableFixupTypeOffset);
                builder.Clear();
                builder.Append($"{Indent}{KEYWORD(".vtfixup")} [{count}] ");
                uint size = (uint)count * sizeof(uint);
                if ((type & VTableFixupFlags.Int32) != 0)
                {
                    builder.Append(KEYWORD("int32 "));
                }
                else if ((type & VTableFixupFlags.Int64) != 0)
                {
                    builder.Append(KEYWORD("int64 "));
                    size = (uint)count * sizeof(ulong);
                }

                if ((type & VTableFixupFlags.FromUnmanaged) != 0) builder.Append(KEYWORD("fromunmanaged "));
                if ((type & VTableFixupFlags.CallMostDerived) != 0) builder.Append(KEYWORD("callmostderived "));
                if ((type & VTableFixupFlags.FromUnmanagedRetainAppDomain) != 0) builder.Append(KEYWORD("retainappdomain "));
                builder.Append(KEYWORD("at "));
                DumpDataPtr(builder, addr, size);
                ReadOnlySpan<byte> slots = BytesAtRva(addr);
                if (!slots.IsEmpty)
                {
                    StringBuilder c = new(" //");
                    int p = 0;
                    for (int s = 0; s < count; s++)
                    {
                        uint tok = ReadUInt32(slots, p);
                        if ((type & VTableFixupFlags.Int32) != 0)
                        {
                            c.Append($" {tok:X8}");
                            p += sizeof(uint);
                        }
                        else
                        {
                            c.Append($" {ReadUInt64(slots, p):X16}");
                            p += sizeof(ulong);
                        }

                        _vtableRefs.Add(new VTableRef { Method = TryGetHandle((int)tok, out EntityHandle m) ? m : default, Entry = k, Slot = s });
                    }

                    builder.Append(COMMENT(c.ToString()));
                }
                else
                {
                    builder.Append($" {ERRORMSG("// Bogus RVA for entry.")}");
                }

                PrintLine(builder);
            }
        }
    }

    /// <summary>
    /// The export directory (IMAGE_EXPORT_DIRECTORY), which SRM does not read: exported methods are reached through
    /// stubs that hold the address of their vtable fixup slot.
    /// </summary>
    private void DumpEATEntries()
    {
        try
        {
            PEHeader pe = _pe.PEHeaders.PEHeader!;
            DirectoryEntry exportDir = pe.ExportTableDirectory;
            if (pe.NumberOfRvaAndSizes == 0 || exportDir.Size == 0)
            {
                return;
            }

            if (!TryGetBytesAtRva((uint)exportDir.RelativeVirtualAddress, ExportDirectorySize, out ReadOnlySpan<byte> table) || table.Length < ExportDirectorySize)
            {
                return;
            }

            uint ordinalBase = ReadUInt32(table, ExportOrdinalBaseOffset);
            uint numAT = ReadUInt32(table, ExportNumberOfFunctionsOffset);
            uint numNames = ReadUInt32(table, ExportNumberOfNamesOffset);
            uint addrTable = ReadUInt32(table, ExportAddressOfFunctionsOffset);
            uint namePtr = ReadUInt32(table, ExportAddressOfNamesOffset);
            uint ordTable = ReadUInt32(table, ExportAddressOfNameOrdinalsOffset);
            if (numAT != 0 && addrTable != 0)
            {
                TryGetBytesAtRva(addrTable, (int)numAT * sizeof(uint), out ReadOnlySpan<byte> addrs);
                _eatRefs.Clear();
                for (int j = 0; j < numAT; j++)
                {
                    EATableRef r = new();
                    uint entryRva = ReadUInt32(addrs, j * sizeof(uint));
                    if (TryGetBytesAtRva(entryRva, ExportStubSize, out ReadOnlySpan<byte> cont))
                    {
                        uint tokRva = IsPE32
                            ? ReadUInt32(cont, ExportStubSlotAddressOffset) - (uint)pe.ImageBase
                            : (uint)(ReadUInt64(cont, ExportStubSlotAddressOffset) - (uint)pe.ImageBase);
                        if (TryGetBytesAtRva(tokRva, sizeof(uint), out ReadOnlySpan<byte> tok) && TryGetHandle((int)ReadUInt32(tok, 0), out EntityHandle m))
                        {
                            r.Method = m;
                        }
                    }

                    _eatRefs.Add(r);
                }
            }

            if (numNames != 0 && namePtr != 0 && ordTable != 0)
            {
                // The name and name-ordinal arrays have one entry per named export; exports without a name
                // (NONAME) only have an address.
                TryGetBytesAtRva(namePtr, (int)numNames * sizeof(uint), out ReadOnlySpan<byte> names);
                TryGetBytesAtRva(ordTable, (int)numNames * sizeof(ushort), out ReadOnlySpan<byte> ords);
                for (int j = 0; j < numNames; j++)
                {
                    uint nameRva = ReadUInt32(names, j * sizeof(uint));
                    int ord = ReadUInt16(ords, j * sizeof(ushort));
                    ReadOnlySpan<byte> nameBytes = BytesAtRva(nameRva);
                    string? name = nameBytes.IsEmpty ? null : CString(nameBytes);
                    if (ord < _eatRefs.Count)
                    {
                        _eatRefs[ord] = new EATableRef { Method = _eatRefs[ord].Method, Name = name };
                    }
                }
            }

            _eatBase = (int)ordinalBase;
        }
        catch (Exception e) when (e is IndexOutOfRangeException or ArgumentException)
        {
            PrintError("// ERROR READING EXPORT ADDRESS TABLE");
            _eatRefs.Clear();
        }
    }
}
