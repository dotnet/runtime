// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace Internal.Metadata.NativeFormat;

// Public surface mirrors a subset of System.Reflection.Metadata.BlobReader.
internal ref struct BlobReader(ReadOnlySpan<byte> blob)
{
    private readonly ReadOnlySpan<byte> _blob = blob;
    private int _offset;

    public readonly int Offset => _offset;
    public readonly int RemainingBytes => _blob.Length - _offset;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private ReadOnlySpan<byte> ReadBytes(int count)
    {
        ReadOnlySpan<byte> result = _blob.Slice(_offset, count);
        _offset += count;
        return result;
    }

    public byte ReadByte() => ReadBytes(sizeof(byte))[0];
    public sbyte ReadSByte() => (sbyte)ReadByte();
    public bool ReadBoolean() => ReadByte() != 0;
    public char ReadChar() => (char)ReadUInt16();
    public ushort ReadUInt16() => BinaryPrimitives.ReadUInt16LittleEndian(ReadBytes(sizeof(ushort)));
    public short ReadInt16() => (short)ReadUInt16();
    public uint ReadUInt32() => BinaryPrimitives.ReadUInt32LittleEndian(ReadBytes(sizeof(uint)));
    public int ReadInt32() => (int)ReadUInt32();
    public ulong ReadUInt64() => BinaryPrimitives.ReadUInt64LittleEndian(ReadBytes(sizeof(ulong)));
    public long ReadInt64() => (long)ReadUInt64();
    public float ReadSingle() => BinaryPrimitives.ReadSingleLittleEndian(ReadBytes(sizeof(float)));
    public double ReadDouble() => BinaryPrimitives.ReadDoubleLittleEndian(ReadBytes(sizeof(double)));

    private uint ReadUnsigned()
    {
        byte first = ReadByte();
        if ((first & 1) == 0)
            return (uint)(first >> 1);

        if ((first & 2) == 0)
            return (uint)(first >> 2) | ((uint)ReadByte() << 6);

        if ((first & 4) == 0)
        {
            uint value = (uint)(first >> 3) | ((uint)ReadByte() << 5);
            return value | ((uint)ReadByte() << 13);
        }

        if ((first & 8) == 0)
        {
            uint value = (uint)(first >> 4) | ((uint)ReadByte() << 4) | ((uint)ReadByte() << 12);
            return value | ((uint)ReadByte() << 20);
        }

        Debug.Assert((first & 16) == 0);
        return ReadUInt32();
    }

    public ConstantStringValueHandle ReadStringHandle() => new ConstantStringValueHandle((int)ReadUnsigned());

    // ECMA-335 II.23.2.
    private int ReadCompressedInteger()
    {
        byte first = ReadByte();
        if ((first & 0x80) == 0)
            return first;
        if ((first & 0x40) == 0)
            return ((first & 0x3f) << 8) | ReadByte();
        if ((first & 0x20) == 0)
            return ((first & 0x1f) << 24) | (ReadByte() << 16) | (ReadByte() << 8) | ReadByte();

        throw new BadImageFormatException();
    }

    public Handle ReadTypeHandle()
    {
        int value = ReadCompressedInteger();
        HandleType type = (TypeDefOrRefOrSpecTag)(value & 3) switch
        {
            TypeDefOrRefOrSpecTag.TypeDefinition => HandleType.TypeDefinition,
            TypeDefOrRefOrSpecTag.TypeReference => HandleType.TypeReference,
            TypeDefOrRefOrSpecTag.TypeSpecification => HandleType.TypeSpecification,
            _ => throw new BadImageFormatException(),
        };
        return new Handle(type, value >> 2);
    }
}
