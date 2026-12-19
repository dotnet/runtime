// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace Microsoft.DotNet.ILDisassembler;

/// <summary>
/// Access to the sections of the PE image.
/// </summary>
internal sealed partial class Dasm
{
    /// <summary>
    /// The bytes from <paramref name="rva"/> to the end of its section (at most <paramref name="length"/> of them, the
    /// whole section for a negative length), without copying them; false when <paramref name="rva"/> is not in a section.
    /// </summary>
    internal bool TryGetBytesAtRva(uint rva, int length, out ReadOnlySpan<byte> bytes)
    {
        bytes = BytesAtRva(rva);
        if (bytes.IsEmpty)
        {
            return false;
        }

        if ((uint)length < (uint)bytes.Length)
        {
            bytes = bytes.Slice(0, length);
        }

        return true;
    }

    /// <summary>
    /// The bytes from <paramref name="rva"/> to the end of its section, without copying them; empty when
    /// <paramref name="rva"/> is not in a section.
    /// </summary>
    internal unsafe ReadOnlySpan<byte> BytesAtRva(uint rva)
    {
        if (rva == 0)
        {
            return default;
        }

        try
        {
            PEMemoryBlock block = _pe.GetSectionData((int)rva);
            return block.Length == 0 ? default : new ReadOnlySpan<byte>(block.Pointer, block.Length);
        }
        catch (Exception e) when (e is ArgumentOutOfRangeException or BadImageFormatException)
        {
            return default;
        }
    }

    private bool IsPE32 => _pe.PEHeaders.PEHeader!.Magic == PEMagic.PE32;

    private SectionHeader? SectionOf(uint rva)
    {
        foreach (SectionHeader sh in _pe.PEHeaders.SectionHeaders)
        {
            if (rva >= (uint)sh.VirtualAddress && rva < (uint)sh.VirtualAddress + (uint)sh.VirtualSize)
            {
                return sh;
            }
        }

        return null;
    }

    /// <summary>The raw bytes of a section, read from the file: what is past the end of the file reads as zeros.</summary>
    private ReadOnlySpan<byte> RawSectionBytes(SectionHeader sh, uint rva, uint count)
    {
        long fileOffset = sh.PointerToRawData + (rva - (uint)sh.VirtualAddress);
        ReadOnlySpan<byte> image = Image.AsSpan();
        if (fileOffset + count <= image.Length)
        {
            return image.Slice((int)fileOffset, (int)count);
        }

        byte[] result = new byte[count];
        if (fileOffset < image.Length)
        {
            image.Slice((int)fileOffset).CopyTo(result);
        }

        return result;
    }

    /// <summary>The name of a section compared as a C string: ilasm pads them with garbage after the terminating NUL.</summary>
    internal static string CSectionName(SectionHeader sh)
    {
        int z = sh.Name.IndexOf('\0');
        return z < 0 ? sh.Name : sh.Name.Substring(0, z);
    }
}
