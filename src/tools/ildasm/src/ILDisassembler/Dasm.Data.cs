// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text;
using Internal.TypeSystem;
using static Microsoft.DotNet.ILDisassembler.MetadataHelpers;
using static System.Globalization.CultureInfo;

namespace Microsoft.DotNet.ILDisassembler;

/// <summary>
/// .data: the data referenced through field RVAs and vtable fixups, labeled where it is referenced and dumped at the end.
/// </summary>
internal sealed partial class Dasm
{
    /// <summary>The referenced data: its RVA and the size the reference implies (UnknownSize when not known).</summary>
    private readonly List<(uint Rva, uint Size)> _ptrTags = new();

    private static string DataLabelPrefix(SectionHeader sh) => CSectionName(sh) switch
    {
        ".tls" => "T_",
        ".text" => "I_",
        _ => "D_",
    };

    /// <summary>DumpDataPtr: the label of data at rva, registering it for the .data dump at the end.</summary>
    private void DumpDataPtr(StringBuilder sb, uint ptr, uint size)
    {
        SectionHeader? sh = SectionOf(ptr);
        if (sh is not null)
        {
            // The data cannot extend past its section.
            ulong sectionEnd = (ulong)(uint)sh.Value.VirtualAddress + (uint)sh.Value.VirtualSize;
            if (size != UnknownSize && ptr + (ulong)size > sectionEnd)
            {
                size = (uint)(sectionEnd - ptr);
            }

            int i = _ptrTags.FindIndex(t => t.Rva == ptr);
            if (i < 0)
            {
                _ptrTags.Add((ptr, size));
            }
            else if (_ptrTags[i].Size < size)
            {
                _ptrTags[i] = (ptr, size);
            }

            sb.Append($"{DataLabelPrefix(sh.Value)}{ptr:X8}");
        }
        else if (_objectFile && ptr == 0)
        {
            // The linker adds the data (such as the unmanaged entry points of methods).
            sb.Append($"0x{ptr:X8} /* the data is not in the object file */");
        }
        else
        {
            sb.Append(ERRORMSG($"0x{ptr:X8} /* WARNING: rogue pointer! (size 0x{size:X8}) */"));
        }
    }

    /// <summary>The size of data whose size is not known: it then extends to the next label.</summary>
    private const uint UnknownSize = 0xFFFFFFFF;

    /// <summary>
    /// The size of the data of an RVA field, as IL rewriters determine it: the size of a primitive type or a pointer, or
    /// the class size of a value type of this module with a ClassLayout row; otherwise unknown.
    /// </summary>
    private uint SizeOfField(FieldDefinitionHandle field)
    {
        try
        {
            BlobReader r = _md.GetBlobReader(_md.GetFieldDefinition(field).Signature);
            if (r.ReadSignatureHeader().Kind != SignatureKind.Field)
            {
                return UnknownSize;
            }

            while (true)
            {
                // Not ReadSignatureTypeCode, which does not tell value types from classes.
                switch ((SignatureTypeCode)r.ReadByte())
                {
                    case SignatureTypeCode.Boolean:
                    case SignatureTypeCode.SByte:
                    case SignatureTypeCode.Byte:
                        return 1;
                    case SignatureTypeCode.Char:
                    case SignatureTypeCode.Int16:
                    case SignatureTypeCode.UInt16:
                        return 2;
                    case SignatureTypeCode.Int32:
                    case SignatureTypeCode.UInt32:
                    case SignatureTypeCode.Single:
                        return 4;
                    case SignatureTypeCode.Int64:
                    case SignatureTypeCode.UInt64:
                    case SignatureTypeCode.Double:
                        return 8;
                    case SignatureTypeCode.Pointer:
                    case SignatureTypeCode.FunctionPointer:
                    case SignatureTypeCode.IntPtr:
                    case SignatureTypeCode.UIntPtr:
                        return IsPE32 ? 4u : 8u;
                    case SignatureTypeCode.OptionalModifier:
                    case SignatureTypeCode.RequiredModifier:
                        r.ReadTypeHandle();
                        continue;
                    case var typeCode when typeCode == SignatureTypeCode.ValueType:
                        EntityHandle h = r.ReadTypeHandle();
                        if (h.Kind == HandleKind.TypeDefinition && IsValid(h) && HasClassLayoutRow((TypeDefinitionHandle)h))
                        {
                            int size = _md.GetTypeDefinition((TypeDefinitionHandle)h).GetLayout().Size;
                            if (size > 0)
                            {
                                return (uint)size;
                            }
                        }

                        return UnknownSize;
                    default:
                        return UnknownSize;
                }
            }
        }
        catch (BadImageFormatException)
        {
            return UnknownSize;
        }
    }

    /// <summary>.data sections for everything referenced via DumpDataPtr.</summary>
    private void DumpDataSections()
    {
        if (_ptrTags.Count == 0)
        {
            return;
        }

        // Sorted by RVA (the RVAs are distinct), in place: each label ends at the next one.
        _ptrTags.Sort((a, b) => a.Rva.CompareTo(b.Rva));
        List<(uint Rva, uint Size)> tags = _ptrTags;
        for (int i = 0; i < tags.Count; i++)
        {
            uint fromPtr = tags[i].Rva;
            SectionHeader? shn = SectionOf(fromPtr);
            if (shn is null)
            {
                PrintLine($"ERROR: One of used pointers references undefined data (D_{fromPtr:X8})");
                break;
            }

            SectionHeader sh = shn.Value;
            uint secEnd = (uint)sh.VirtualAddress + (uint)sh.VirtualSize;
            string prefix = DataLabelPrefix(sh);
            uint toPtr = i == tags.Count - 1 ? secEnd : Math.Min(tags[i + 1].Rva, secEnd);
            if (toPtr - fromPtr > tags[i].Size)
            {
                toPtr = fromPtr + tags[i].Size;
            }

            uint limPtr = Math.Min(toPtr, (uint)sh.VirtualAddress + (uint)sh.SizeOfRawData);
            while (true)
            {
                StringBuilder sb = new();
                sb.Append($"{Indent}{KEYWORD(".data")} ");
                if (prefix == "T_")
                {
                    sb.Append(KEYWORD("tls "));
                }
                else if (prefix == "I_")
                {
                    sb.Append(KEYWORD("cil "));
                }

                if (fromPtr >= limPtr)
                {
                    sb.Append(InvariantCulture, $"{prefix}{fromPtr:X8} = {KEYWORD("int8")}[{((int)(toPtr - fromPtr))}]");
                    PrintLine(sb);
                }
                else
                {
                    sb.Append($"{prefix}{fromPtr:X8} = {KEYWORD("bytearray")} (");
                    PrintLine(sb);
                    DumpHexbytes(RawSectionBytes(sh, fromPtr, limPtr - fromPtr), fromPtr, toPtr, limPtr);
                }

                if (limPtr == toPtr && i < tags.Count - 1 && toPtr < tags[i + 1].Rva)
                {
                    // The gap up to the next label is dumped as a separate .data up to the alignment of the next label
                    // (its lowest set bit), which ilasm then reproduces.
                    uint stptr = tags[i + 1].Rva;
                    uint align = 1;
                    while ((align & stptr) == 0)
                    {
                        align <<= 1;
                    }

                    if ((toPtr & (align - 1)) != 0)
                    {
                        fromPtr = toPtr;
                        toPtr = (uint)((long)toPtr).AlignUp(align);
                        continue;
                    }
                }

                break;
            }
        }
    }

    private void DumpHexbytes(ReadOnlySpan<byte> data, uint fromPtr, uint toPtr, uint limPtr)
    {
        StringBuilder sb = new();
        sb.Append($"{Indent}                ");
        StringBuilder sz = new();
        int k = 0;
        bool printsz = false;
        for (uint curPtr = fromPtr; curPtr < toPtr; curPtr++, k++)
        {
            if (k == 16)
            {
                if (printsz)
                {
                    sb.Append(COMMENT(sz.ToString(), CommentFormat.SingleLine, "  "));
                }

                PrintLine(sb);
                sb.Clear();
                sb.Append($"{Indent}                ");
                k = 0;
                sz.Clear();
                printsz = false;
            }

            byte b = curPtr >= limPtr ? (byte)0 : data[(int)(curPtr - fromPtr)];
            sb.Append($" {b:X2}");
            if (IsPrint(b))
            {
                _formatter.AppendDataCommentChar(sz, (char)b);
                printsz = true;
            }
            else
            {
                sz.Append('.');
            }
        }

        sb.Append(") ");
        if (printsz)
        {
            for (int i = k; i < 16; i++)
            {
                sb.Append("   ");
            }

            sb.Append(COMMENT(sz.ToString(), CommentFormat.SingleLine));
        }

        PrintLine(sb);
    }
}
