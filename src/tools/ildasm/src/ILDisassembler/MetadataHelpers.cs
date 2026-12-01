// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Runtime.InteropServices;
using System.Text;

namespace ILDisassembler;

/// <summary>
/// Decoding helpers shared by the disassemblers: little-endian reads, the compressed integers and tokens of signatures
/// (ECMA-335 II.23.2), metadata tokens read from the image, and the metadata table rows that System.Reflection.Metadata
/// does not expose.
/// </summary>
internal static class MetadataHelpers
{
    /// <summary>Reads a little-endian <see cref="ushort"/> at <paramref name="offset"/>.</summary>
    public static ushort ReadUInt16(ReadOnlySpan<byte> data, int offset) => BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(offset));

    /// <summary>Reads a little-endian <see cref="uint"/> at <paramref name="offset"/>.</summary>
    public static uint ReadUInt32(ReadOnlySpan<byte> data, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(offset));

    /// <summary>Reads a little-endian <see cref="ulong"/> at <paramref name="offset"/>.</summary>
    public static ulong ReadUInt64(ReadOnlySpan<byte> data, int offset) => BinaryPrimitives.ReadUInt64LittleEndian(data.Slice(offset));

    /// <summary>Decodes a NUL-terminated UTF-8 string; the whole span when it has no terminator.</summary>
    public static string CString(ReadOnlySpan<byte> data)
    {
        int z = data.IndexOf((byte)0);
        return Encoding.UTF8.GetString(z < 0 ? data : data.Slice(0, z));
    }

    /// <summary>
    /// Decodes a compressed unsigned integer (ECMA-335 II.23.2): 1, 2 or 4 big-endian bytes whose high bits give the
    /// size.
    /// </summary>
    /// <returns>The number of bytes read; 0, with <see cref="uint.MaxValue"/>, on an invalid encoding.</returns>
    public static int DecodeCompressedInteger(ReadOnlySpan<byte> data, out uint value)
    {
        byte first = data[0];
        if ((first & 0x80) == 0)
        {
            value = first;
            return 1;
        }

        if ((first & 0xC0) == 0x80)
        {
            value = BinaryPrimitives.ReadUInt16BigEndian(data) & 0x3FFFu;
            return 2;
        }

        if ((first & 0xE0) == 0xC0)
        {
            value = BinaryPrimitives.ReadUInt32BigEndian(data) & 0x1FFFFFFFu;
            return 4;
        }

        value = uint.MaxValue;
        return 0;
    }

    /// <summary>
    /// CorSigUncompressData: reads a compressed unsigned integer at <paramref name="offset"/> and advances past it. An
    /// invalid encoding reads as <see cref="uint.MaxValue"/> and consumes one byte.
    /// </summary>
    public static uint UncompressData(ReadOnlySpan<byte> sig, ref int offset)
    {
        int length = DecodeCompressedInteger(sig.Slice(offset), out uint value);
        offset += Math.Max(length, 1);
        return value;
    }

    /// <summary>The token type of an invalid (fourth) TypeDefOrRefOrSpecEncoded tag (mdtBaseType).</summary>
    public const int InvalidTypeDefOrRefTokenType = 0x72000000;

    /// <summary>The token types of the TypeDefOrRefOrSpecEncoded tags (ECMA-335 II.23.2.8).</summary>
    private static ReadOnlySpan<int> TypeDefOrRefTokenTypes =>
    [
        0x02000000, // TypeDef
        0x01000000, // TypeRef
        0x1B000000, // TypeSpec
        InvalidTypeDefOrRefTokenType,
    ];

    /// <summary>
    /// CorSigUncompressToken: reads a TypeDefOrRefOrSpecEncoded value and advances past it. The raw token may not refer
    /// to an existing row; the invalid fourth tag keeps the row number for error messages.
    /// </summary>
    public static int UncompressToken(ReadOnlySpan<byte> sig, ref int offset) => TypeDefOrRefOrSpecToken(UncompressData(sig, ref offset));

    /// <summary>
    /// The raw token of a decoded TypeDefOrRefOrSpecEncoded value: the tag in the low 2 bits selects the token type, the
    /// row number is not checked.
    /// </summary>
    public static int TypeDefOrRefOrSpecToken(uint value) => TypeDefOrRefTokenTypes[(int)(value & 3)] | (int)(value >> 2);

    /// <summary>
    /// CorSigUncompressSignedInt: reads a compressed signed integer (the sign bit rotated into the lowest bit) and
    /// advances past it.
    /// </summary>
    public static int UncompressSignedInt(ReadOnlySpan<byte> sig, ref int offset)
    {
        int start = offset;
        uint value = UncompressData(sig, ref offset);
        return DecodeCompressedSignedInteger(value, offset - start);
    }

    /// <summary>
    /// The signed integer of a compressed value read in <paramref name="length"/> bytes: the sign bit is rotated into the
    /// lowest bit, and the value is sign-extended from the number of value bits of the encoding (6, 13 or 28).
    /// </summary>
    public static int DecodeCompressedSignedInteger(uint value, int length)
    {
        bool negative = (value & 1) != 0;
        value >>= 1;
        if (negative)
        {
            value |= length switch
            {
                1 => 0xFFFFFFC0,
                2 => 0xFFFFE000,
                _ => 0xF0000000,
            };
        }

        return (int)value;
    }

    /// <summary>The row id bits of a metadata token.</summary>
    public const int RowIdMask = 0x00FFFFFF;

    /// <summary>The token type bits of a metadata token.</summary>
    private const uint TokenTypeMask = 0xFF000000;

    /// <summary>The token type of user strings (mdtString); the tokens below it are the tokens of the tables.</summary>
    private const uint UserStringTokenType = 0x70000000;

    /// <summary>The row id (or heap offset) of a metadata token.</summary>
    public static int RowId(int token) => token & RowIdMask;

    /// <summary>Whether a token read from the image has the token type of a metadata table.</summary>
    public static bool IsEntityToken(int token) => (uint)token < UserStringTokenType;

    /// <summary>Whether a token read from the image is a user string token.</summary>
    public static bool IsUserStringToken(int token) => ((uint)token & TokenTypeMask) == UserStringTokenType;

    /// <summary>Whether a token read from the image has the token type of the table of <paramref name="kind"/>.</summary>
    public static bool HasTokenKind(int token, HandleKind kind) => IsEntityToken(token) && MetadataTokens.EntityHandle(token).Kind == kind;

    /// <summary>A ClassLayout row (ECMA-335 II.22.8).</summary>
    public readonly record struct ClassLayoutRow(ushort PackingSize, uint ClassSize, TypeDefinitionHandle Parent);

    /// <summary>An ImplMap row (ECMA-335 II.22.22): the member is a field or a method.</summary>
    public readonly record struct ImplMapRow(MethodImportAttributes Flags, EntityHandle MemberForwarded, StringHandle ImportName, ModuleReferenceHandle ImportScope);

    /// <summary>A MethodSemantics row (ECMA-335 II.22.28): the association is an event or a property.</summary>
    public readonly record struct MethodSemanticsRow(MethodSemanticsAttributes Semantics, MethodDefinitionHandle Method, EntityHandle Association);

    /// <summary>
    /// The ClassLayout rows in table order. <see cref="TypeDefinition.GetLayout"/> returns the same (default) layout for a
    /// row with zero packing and size and for no row, and needs a sorted table.
    /// </summary>
    public static IEnumerable<ClassLayoutRow> GetClassLayoutRows(this MetadataReader md)
    {
        BlobReader r = TableReader(md);
        int rows = md.GetTableRowCount(TableIndex.ClassLayout);
        int rowSize = md.GetTableRowSize(TableIndex.ClassLayout);
        int baseOffset = md.GetTableMetadataOffset(TableIndex.ClassLayout);
        int typeDefSize = TableIndexSize(md, TableIndex.TypeDef);
        for (int i = 0; i < rows; i++)
        {
            r.Offset = baseOffset + i * rowSize;
            ushort packingSize = r.ReadUInt16();
            uint classSize = r.ReadUInt32();
            int parent = ReadIndex(ref r, typeDefSize);
            yield return new ClassLayoutRow(packingSize, classSize, (TypeDefinitionHandle)RowHandle(TableIndex.TypeDef, parent));
        }
    }

    /// <summary>The ImplMap rows in table order, which include the rows of fields that <see cref="MethodDefinition.GetImport"/> cannot reach.</summary>
    public static IEnumerable<ImplMapRow> GetImplMapRows(this MetadataReader md)
    {
        BlobReader r = TableReader(md);
        int rows = md.GetTableRowCount(TableIndex.ImplMap);
        int rowSize = md.GetTableRowSize(TableIndex.ImplMap);
        int baseOffset = md.GetTableMetadataOffset(TableIndex.ImplMap);
        int memberForwardedSize = CodedIndexSize(md, 1, TableIndex.Field, TableIndex.MethodDef);
        int stringSize = HeapIndexSize(md, HeapIndex.String);
        int moduleRefSize = TableIndexSize(md, TableIndex.ModuleRef);
        for (int i = 0; i < rows; i++)
        {
            r.Offset = baseOffset + i * rowSize;
            ushort flags = r.ReadUInt16();
            int member = ReadIndex(ref r, memberForwardedSize);
            int name = ReadIndex(ref r, stringSize);
            int scope = ReadIndex(ref r, moduleRefSize);
            // MemberForwarded: the tag is 0 for a field, 1 for a method.
            EntityHandle memberForwarded = RowHandle((member & 1) == 0 ? TableIndex.Field : TableIndex.MethodDef, (int)((uint)member >> 1));
            yield return new ImplMapRow((MethodImportAttributes)flags, memberForwarded, MetadataTokens.StringHandle(name),
                (ModuleReferenceHandle)RowHandle(TableIndex.ModuleRef, scope));
        }
    }

    /// <summary>
    /// The MethodSemantics rows in table order. <see cref="EventDefinition.GetAccessors"/> and
    /// <see cref="PropertyDefinition.GetAccessors"/> group the accessors by kind, keep only the last getter, setter,
    /// adder, remover or raiser, drop other semantics, and need a sorted table.
    /// </summary>
    public static IEnumerable<MethodSemanticsRow> GetMethodSemanticsRows(this MetadataReader md)
    {
        BlobReader r = TableReader(md);
        int rows = md.GetTableRowCount(TableIndex.MethodSemantics);
        int rowSize = md.GetTableRowSize(TableIndex.MethodSemantics);
        int baseOffset = md.GetTableMetadataOffset(TableIndex.MethodSemantics);
        int methodSize = TableIndexSize(md, TableIndex.MethodDef);
        int associationSize = CodedIndexSize(md, 1, TableIndex.Event, TableIndex.Property);
        for (int i = 0; i < rows; i++)
        {
            r.Offset = baseOffset + i * rowSize;
            ushort semantics = r.ReadUInt16();
            int method = ReadIndex(ref r, methodSize);
            int association = ReadIndex(ref r, associationSize);
            // HasSemantics: the tag is 0 for an event, 1 for a property.
            EntityHandle associationHandle = RowHandle((association & 1) == 0 ? TableIndex.Event : TableIndex.Property, (int)((uint)association >> 1));
            yield return new MethodSemanticsRow((MethodSemanticsAttributes)semantics, (MethodDefinitionHandle)RowHandle(TableIndex.MethodDef, method), associationHandle);
        }
    }

    private static unsafe BlobReader TableReader(MetadataReader md) => new(md.MetadataPointer, md.MetadataLength);

    private static int ReadIndex(ref BlobReader r, int size) => size == 2 ? r.ReadUInt16() : r.ReadInt32();

    /// <summary>The handle of a row; nil for a row number no token can hold, which then matches no existing row.</summary>
    private static EntityHandle RowHandle(TableIndex table, int row)
        => (uint)row <= RowIdMask ? MetadataTokens.EntityHandle(table, row) : MetadataTokens.EntityHandle(table, 0);

    /// <summary>The size of an index into a table.</summary>
    public static int TableIndexSize(MetadataReader md, TableIndex table) => md.GetTableRowCount(table) > ushort.MaxValue ? 4 : 2;

    /// <summary>The size of an index into a heap.</summary>
    public static int HeapIndexSize(MetadataReader md, HeapIndex heap) => md.GetHeapSize(heap) > ushort.MaxValue ? 4 : 2;

    /// <summary>The size of a coded index (ECMA-335 II.24.2.6) into the given tables with the given number of tag bits.</summary>
    public static int CodedIndexSize(MetadataReader md, int tagBits, params ReadOnlySpan<TableIndex> tables)
    {
        int max = 0;
        foreach (TableIndex t in tables)
        {
            max = Math.Max(max, md.GetTableRowCount(t));
        }

        return max < (1 << (16 - tagBits)) ? 2 : 4;
    }

    /// <summary>ELEMENT_TYPE_CLASS, which <see cref="SignatureTypeCode"/> only defines as <see cref="SignatureTypeKind.Class"/>.</summary>
    public const SignatureTypeCode ClassTypeCode = (SignatureTypeCode)SignatureTypeKind.Class;

    /// <summary>ELEMENT_TYPE_VALUETYPE, which <see cref="SignatureTypeCode"/> only defines as <see cref="SignatureTypeKind.ValueType"/>.</summary>
    public const SignatureTypeCode ValueTypeTypeCode = (SignatureTypeCode)SignatureTypeKind.ValueType;

    /// <summary>tdForwarder: the exported type is a type forwarder. <see cref="TypeAttributes"/> does not define it.</summary>
    public const TypeAttributes TypeAttributeForwarder = (TypeAttributes)0x00200000;

    /// <summary>dclRequest: a CorDeclSecurity action that <see cref="DeclarativeSecurityAction"/> does not define.</summary>
    public const DeclarativeSecurityAction SecurityActionRequest = (DeclarativeSecurityAction)1;

    /// <summary>dclPrejitGrant: a CorDeclSecurity action that <see cref="DeclarativeSecurityAction"/> does not define.</summary>
    public const DeclarativeSecurityAction SecurityActionPrejitGrant = (DeclarativeSecurityAction)11;

    /// <summary>dclPrejitDenied: a CorDeclSecurity action that <see cref="DeclarativeSecurityAction"/> does not define.</summary>
    public const DeclarativeSecurityAction SecurityActionPrejitDeny = (DeclarativeSecurityAction)12;

    /// <summary>dclNonCasDemand: a CorDeclSecurity action that <see cref="DeclarativeSecurityAction"/> does not define.</summary>
    public const DeclarativeSecurityAction SecurityActionNonCasDemand = (DeclarativeSecurityAction)13;

    /// <summary>dclNonCasLinkDemand: a CorDeclSecurity action that <see cref="DeclarativeSecurityAction"/> does not define.</summary>
    public const DeclarativeSecurityAction SecurityActionNonCasLinkDemand = (DeclarativeSecurityAction)14;

    /// <summary>dclNonCasInheritance: a CorDeclSecurity action that <see cref="DeclarativeSecurityAction"/> does not define.</summary>
    public const DeclarativeSecurityAction SecurityActionNonCasInheritance = (DeclarativeSecurityAction)15;

    /// <summary>The element types (CorElementType) that <see cref="SignatureTypeCode"/> does not define: the modifier bit and the native image (ZapSig) values.</summary>
    extension(SignatureTypeCode)
    {
        /// <summary>ELEMENT_TYPE_MODIFIER: the bit of the modifier element types (sentinel, pinned).</summary>
        public static SignatureTypeCode Modifier => (SignatureTypeCode)0x40;

        /// <summary>ELEMENT_TYPE_NATIVE_VALUETYPE_ZAPSIG: a native value type, in native image signatures.</summary>
        public static SignatureTypeCode NativeValueTypeZapSig => (SignatureTypeCode)0x3d;

        /// <summary>ELEMENT_TYPE_CANON_ZAPSIG: System.__Canon, in native image signatures.</summary>
        public static SignatureTypeCode CanonZapSig => (SignatureTypeCode)0x3e;

        /// <summary>ELEMENT_TYPE_MODULE_ZAPSIG: a type of another module, in native image signatures.</summary>
        public static SignatureTypeCode ModuleZapSig => (SignatureTypeCode)0x3f;
    }

    /// <summary>The native types of marshaling descriptors (CorNativeType) that <see cref="UnmanagedType"/> does not define.</summary>
    extension(UnmanagedType)
    {
        /// <summary>NATIVE_TYPE_END</summary>
        public static UnmanagedType End => 0;

        /// <summary>NATIVE_TYPE_VOID</summary>
        public static UnmanagedType Void => (UnmanagedType)0x01;

        /// <summary>NATIVE_TYPE_SYSCHAR</summary>
        public static UnmanagedType SysChar => (UnmanagedType)0x0d;

        /// <summary>NATIVE_TYPE_VARIANT</summary>
        public static UnmanagedType Variant => (UnmanagedType)0x0e;

        /// <summary>NATIVE_TYPE_PTR</summary>
        public static UnmanagedType Ptr => (UnmanagedType)0x10;

        /// <summary>NATIVE_TYPE_DECIMAL</summary>
        public static UnmanagedType Decimal => (UnmanagedType)0x11;

        /// <summary>NATIVE_TYPE_DATE</summary>
        public static UnmanagedType Date => (UnmanagedType)0x12;

        /// <summary>NATIVE_TYPE_OBJECTREF</summary>
        public static UnmanagedType ObjectRef => (UnmanagedType)0x18;

        /// <summary>NATIVE_TYPE_NESTEDSTRUCT</summary>
        public static UnmanagedType NestedStruct => (UnmanagedType)0x21;

        /// <summary>NATIVE_TYPE_MAX: the end of the native types, also used as a terminator.</summary>
        public static UnmanagedType Max => (UnmanagedType)0x50;
    }
}
