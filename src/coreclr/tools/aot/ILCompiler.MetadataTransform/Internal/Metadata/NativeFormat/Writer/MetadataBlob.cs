// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Internal.NativeFormat;

using Ecma = System.Reflection.Metadata;
using MdSigCallingConvention = System.Reflection.MdSigCallingConvention;

namespace Internal.Metadata.NativeFormat.Writer;

public sealed class MetadataBlob : IEquatable<MetadataBlob>
{
    private readonly List<byte> _bytes = new List<byte>();
    private readonly List<HandleReference> _references = new List<HandleReference>();
    private bool _isReadOnly;

    private readonly struct HandleReference(int offset, MetadataRecord record, bool isTyped)
    {
        public readonly int Offset = offset;
        public readonly MetadataRecord Record = record;
        public readonly bool IsTyped = isTyped;

        public uint EncodedValue => Record is null ? 0 :
            IsTyped ? (uint)Record.HandleOffset : ((uint)Record.HandleOffset << 2) | Record.HandleType switch
            {
                HandleType.TypeDefinition => (uint)TypeDefOrRefOrSpecTag.TypeDefinition,
                HandleType.TypeReference => (uint)TypeDefOrRefOrSpecTag.TypeReference,
                HandleType.TypeSpecification => (uint)TypeDefOrRefOrSpecTag.TypeSpecification,
                _ => throw new InvalidOperationException(),
            };

        public int EncodedSize => IsTyped ? NativePrimitiveEncoder.GetUnsignedEncodingSize(EncodedValue) :
            EncodedValue <= 0x7f ? 1 : EncodedValue <= 0x3fff ? 2 : 4;

        public void Save(NativeWriter writer)
        {
            uint value = EncodedValue;
            if (IsTyped)
            {
                writer.WriteUnsigned(value);
            }
            else if (value <= 0x7f)
            {
                writer.WriteByte((byte)value);
            }
            else if (value <= 0x3fff)
            {
                writer.WriteByte((byte)((value >> 8) | 0x80));
                writer.WriteByte((byte)value);
            }
            else
            {
                Debug.Assert(value <= 0x1fffffff);
                writer.WriteByte((byte)((value >> 24) | 0xc0));
                writer.WriteByte((byte)(value >> 16));
                writer.WriteByte((byte)(value >> 8));
                writer.WriteByte((byte)value);
            }
        }
    }

    public void WriteByte(byte value)
    {
        Debug.Assert(!_isReadOnly);
        _bytes.Add(value);
    }

    public void WriteBytes(ReadOnlySpan<byte> bytes)
    {
        Debug.Assert(!_isReadOnly);
        foreach (byte value in bytes)
            _bytes.Add(value);
    }

    // ECMA-335 II.23.2.
    public void WriteCompressedInteger(int value)
    {
        Debug.Assert((uint)value <= 0x1fffffff);
        if (value <= 0x7f)
        {
            WriteByte((byte)value);
        }
        else if (value <= 0x3fff)
        {
            WriteByte((byte)((value >> 8) | 0x80));
            WriteByte((byte)value);
        }
        else
        {
            WriteByte((byte)((value >> 24) | 0xc0));
            WriteByte((byte)(value >> 16));
            WriteByte((byte)(value >> 8));
            WriteByte((byte)value);
        }
    }

    public void WriteString(ConstantStringValue value)
    {
        Debug.Assert(!_isReadOnly);
        Debug.Assert(value is null || value.Value is not null);
        _references.Add(new HandleReference(_bytes.Count, value, isTyped: true));
    }

    public void WriteType(MetadataRecord value)
    {
        Debug.Assert(!_isReadOnly);
        Debug.Assert(value is null || value.HandleType is
            HandleType.TypeDefinition or HandleType.TypeReference or HandleType.TypeSpecification);
        _references.Add(new HandleReference(_bytes.Count, value, isTyped: false));
    }

    internal void Visit(MetadataRecord owner, IRecordVisitor visitor)
    {
        _isReadOnly = true;
        for (int i = 0; i < _references.Count; i++)
        {
            HandleReference reference = _references[i];
            _references[i] = new HandleReference(
                reference.Offset, visitor.Visit(owner, reference.Record), reference.IsTyped);
        }
    }

    public bool Equals(MetadataBlob other)
    {
        if (ReferenceEquals(this, other))
            return true;

        if (other is null || _bytes.Count != other._bytes.Count || _references.Count != other._references.Count)
            return false;

        for (int i = 0; i < _bytes.Count; i++)
        {
            if (_bytes[i] != other._bytes[i])
                return false;
        }

        for (int i = 0; i < _references.Count; i++)
        {
            HandleReference left = _references[i];
            HandleReference right = other._references[i];
            if (left.Offset != right.Offset || left.IsTyped != right.IsTyped || !Equals(left.Record, right.Record))
                return false;
        }

        return true;
    }

    public override bool Equals(object obj) => obj is MetadataBlob other && Equals(other);

    public override string ToString()
    {
        StringBuilder builder = new StringBuilder();
        int offset = 0;
        foreach (HandleReference reference in _references)
        {
            while (offset < reference.Offset)
                builder.Append(_bytes[offset++].ToString("X2"));
            builder.Append('[').Append(reference.Record?.ToString(false)).Append(']');
        }
        while (offset < _bytes.Count)
            builder.Append(_bytes[offset++].ToString("X2"));

        return builder.ToString();
    }

    internal unsafe string FormatSignature(bool isTypeSignature, string name = "")
    {
        fixed (byte* bytes = CollectionsMarshal.AsSpan(_bytes))
        {
            Ecma.BlobReader reader = new Ecma.BlobReader(bytes, _bytes.Count);
            int referenceIndex = 0;
            return isTypeSignature
                ? FormatType(ref reader, ref referenceIndex)
                : FormatMethod(ref reader, ref referenceIndex, name);
        }
    }

    private string FormatMethod(ref Ecma.BlobReader reader, ref int referenceIndex, string name)
    {
        Ecma.SignatureHeader header = reader.ReadSignatureHeader();
        if (header.Kind == Ecma.SignatureKind.Field)
            return FormatType(ref reader, ref referenceIndex);

        int arity = header.IsGeneric ? reader.ReadCompressedInteger() : 0;
        int count = reader.ReadCompressedInteger();
        MdSigCallingConvention convention = (MdSigCallingConvention)header.RawValue & ~MdSigCallingConvention.Generic;
        StringBuilder builder = new StringBuilder();
        if (convention != MdSigCallingConvention.Default)
            builder.Append('[').Append(convention).Append("] ");
        builder.Append(FormatType(ref reader, ref referenceIndex));
        if (name.Length != 0)
            builder.Append(' ').Append(name);
        if (arity != 0)
            builder.Append('`').Append(arity);
        builder.Append('(');
        for (int i = 0; i < count; i++)
        {
            if (i != 0)
                builder.Append(", ");
            builder.Append(FormatType(ref reader, ref referenceIndex));
        }
        return builder.Append(')').ToString();
    }

    private string FormatType(ref Ecma.BlobReader reader, ref int referenceIndex)
    {
        Ecma.SignatureTypeCode code = reader.ReadSignatureTypeCode();
        switch (code)
        {
            case Ecma.SignatureTypeCode.TypeHandle:
                return FormatTypeReference(reader.Offset, ref referenceIndex);
            case Ecma.SignatureTypeCode.OptionalModifier:
            case Ecma.SignatureTypeCode.RequiredModifier:
                string modifier = FormatTypeReference(reader.Offset, ref referenceIndex);
                return "[" + (code == Ecma.SignatureTypeCode.OptionalModifier ? "opt : " : "req : ") + modifier + "] " +
                    FormatType(ref reader, ref referenceIndex);
            case Ecma.SignatureTypeCode.ByReference:
                return "ref " + FormatType(ref reader, ref referenceIndex);
            case Ecma.SignatureTypeCode.Pointer:
                return FormatType(ref reader, ref referenceIndex) + "*";
            case Ecma.SignatureTypeCode.SZArray:
                return FormatType(ref reader, ref referenceIndex) + "[]";
            case Ecma.SignatureTypeCode.Array:
                string element = FormatType(ref reader, ref referenceIndex);
                int rank = reader.ReadCompressedInteger();
                if (rank != 0)
                {
                    int sizes = reader.ReadCompressedInteger();
                    for (int i = 0; i < sizes; i++)
                        reader.ReadCompressedInteger();
                    int bounds = reader.ReadCompressedInteger();
                    for (int i = 0; i < bounds; i++)
                        reader.ReadCompressedSignedInteger();
                }
                return element + "[" + (rank > 1 ? new string(',', rank - 1) : "*") + "]";
            case Ecma.SignatureTypeCode.GenericTypeParameter:
                return "!" + reader.ReadCompressedInteger();
            case Ecma.SignatureTypeCode.GenericMethodParameter:
                return "!!" + reader.ReadCompressedInteger();
            case Ecma.SignatureTypeCode.GenericTypeInstance:
                StringBuilder builder = new StringBuilder(FormatType(ref reader, ref referenceIndex));
                int count = reader.ReadCompressedInteger();
                builder.Append('<');
                for (int i = 0; i < count; i++)
                {
                    if (i != 0)
                        builder.Append(", ");
                    builder.Append(FormatType(ref reader, ref referenceIndex));
                }
                return builder.Append('>').ToString();
            case Ecma.SignatureTypeCode.FunctionPointer:
                return "method " + FormatMethod(ref reader, ref referenceIndex, "") + "*";
            case Ecma.SignatureTypeCode.Sentinel:
                return "..., " + FormatType(ref reader, ref referenceIndex);
            default:
                Debug.Assert(code is >= Ecma.SignatureTypeCode.Void and <= Ecma.SignatureTypeCode.Object);
                return code.ToString();
        }
    }

    private string FormatTypeReference(int offset, ref int referenceIndex)
    {
        // Type handles are relocations, not bytes in the unlinked signature.
        HandleReference reference = _references[referenceIndex++];
        Debug.Assert(reference.Offset == offset && !reference.IsTyped);
        return reference.Record.ToString(false);
    }

    public override int GetHashCode()
    {
        _isReadOnly = true;
        int hash = 17;
        foreach (byte value in _bytes)
            hash = unchecked(hash * 31 + value);

        foreach (HandleReference reference in _references)
        {
            hash = unchecked(hash * 31 + reference.Offset);
            hash = unchecked(hash * 31 + (reference.IsTyped ? 1 : 0));
            hash = unchecked(hash * 31 + (reference.Record?.GetHashCode() ?? 0));
        }

        return hash;
    }

    internal void Save(NativeWriter writer)
    {
        uint length = (uint)_bytes.Count;
        foreach (HandleReference reference in _references)
            length = checked(length + (uint)reference.EncodedSize);

        writer.WriteUnsigned(length);
        int offset = 0;
        foreach (HandleReference reference in _references)
        {
            while (offset < reference.Offset)
                writer.WriteByte(_bytes[offset++]);

            reference.Save(writer);
        }

        while (offset < _bytes.Count)
            writer.WriteByte(_bytes[offset++]);
    }
}
