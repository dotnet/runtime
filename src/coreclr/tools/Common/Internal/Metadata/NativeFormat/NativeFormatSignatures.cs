// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Internal.NativeFormat;

using CorElementType = System.Reflection.CorElementType;
using MdSigCallingConvention = System.Reflection.MdSigCallingConvention;

namespace Internal.Metadata.NativeFormat;

internal enum TypeDefOrRefOrSpecTag : byte
{
    TypeDefinition = 0,
    TypeReference = 1,
    TypeSpecification = 2,
}

// Signature blobs follow ECMA-335 II.23.2, except that TypeDefOrRefOrSpecEncoded tokens contain
// NativeFormat offsets and use NativeFormat integer encoding. ECMA-335 compressed integers would be
// more consistent with the rest of the signature, but they take up more space for these tokens.
// The SigParser partial supplies token decoding to the shared ECMA-335 signature cursor.

// A position within a signature blob. Unlike CoreCLR's SigPointer, which is a SigParser with type loading helpers,
// this only records the position; use SigParser to read from it.
#if SYSTEM_PRIVATE_CORELIB
[CLSCompliant(false)]
#endif
public readonly unsafe struct SigPointer
{
    internal readonly byte* _ptr;
    internal readonly uint _len;

    internal SigPointer(byte* ptr, uint len)
    {
        _ptr = ptr;
        _len = len;
    }
}

public unsafe partial struct SigParser
{
    public SigParser(SigPointer sig)
        : this(sig._ptr, sig._len)
    {
    }

    public readonly SigPointer GetSigPointer() => new SigPointer(_ptr, _len);

    // ECMA-335 II.23.2.7.
    public bool TryGetCustomModifier(out bool isOptional, out Handle modifierType)
    {
        CorElementType elementType = (CorElementType)PeekByte();
        if (elementType is CorElementType.ELEMENT_TYPE_CMOD_REQD or CorElementType.ELEMENT_TYPE_CMOD_OPT)
        {
            SkipBytes(1);
            isOptional = elementType == CorElementType.ELEMENT_TYPE_CMOD_OPT;
            modifierType = GetToken();
            return true;
        }

        isOptional = false;
        modifierType = default;
        return false;
    }

    // ECMA-335 II.23.2.8, with NativeFormat offsets and integer encoding.
    public Handle GetToken()
    {
        byte* ptr = _ptr;
        uint rawValue = NativePrimitiveDecoder.DecodeUnsigned(ref ptr, _ptr + _len);
        SkipBytes((uint)(ptr - _ptr));
        HandleType type = (TypeDefOrRefOrSpecTag)(rawValue & 3) switch
        {
            TypeDefOrRefOrSpecTag.TypeDefinition => HandleType.TypeDefinition,
            TypeDefOrRefOrSpecTag.TypeReference => HandleType.TypeReference,
            TypeDefOrRefOrSpecTag.TypeSpecification => HandleType.TypeSpecification,
            _ => ThrowBadImageFormatException<HandleType>(),
        };
        return new Handle(type, (int)(rawValue >> 2));
    }
}

#if SYSTEM_PRIVATE_CORELIB
[CLSCompliant(false)]
#endif
public readonly struct SigPointerCollection
{
    private readonly SigPointer _first;
    public int Count { get; }

    internal SigPointerCollection(SigPointer first, int count) => (_first, Count) = (first, count);

    public Enumerator GetEnumerator() => new Enumerator(_first, Count);

    public struct Enumerator
    {
        private SigPointer _next;
        private int _remaining;
        public SigPointer Current { get; private set; }

        internal Enumerator(SigPointer first, int count)
        {
            _next = first;
            _remaining = count;
            Current = default;
        }

        public bool MoveNext()
        {
            if (_remaining == 0)
                return false;
            Current = _next;
            SigParser parser = new SigParser(_next);
            parser.SkipExactlyOne();
            _next = parser.GetSigPointer();
            _remaining--;
            return true;
        }
    }
}

internal readonly struct MethodSignatureInfo
{
    public MdSigCallingConvention CallingConvention { get; }
    public int GenericParameterCount { get; }
    public int ParameterCount { get; }
    public SigPointer ReturnType { get; }

    public SigPointerCollection Parameters
    {
        get
        {
            SigParser parser = new SigParser(ReturnType);
            parser.SkipExactlyOne();
            return new SigPointerCollection(parser.GetSigPointer(), ParameterCount);
        }
    }

    public MethodSignatureInfo(SigParser parser)
    {
        CallingConvention = parser.GetMethodHeaderSignature(out int genericParameterCount, out int parameterCount);
        GenericParameterCount = genericParameterCount;
        ParameterCount = parameterCount;
        ReturnType = parser.GetSigPointer();
    }
}

public readonly partial struct MethodSignature
{
    internal MethodSignatureInfo Info => new MethodSignatureInfo(new SigParser(Blob.GetSigPointer()));
    internal MdSigCallingConvention CallingConvention => Info.CallingConvention;
    public int GenericParameterCount => Info.GenericParameterCount;
    public int ParameterCount => Info.ParameterCount;
    public SigPointer ReturnType => Info.ReturnType;
    public SigPointerCollection Parameters => Info.Parameters;
}

public readonly partial struct FieldSignature
{
    public SigPointer Type
    {
        get
        {
            SigParser parser = new SigParser(Blob.GetSigPointer());
            if (parser.GetCallingConvInfo() != MdSigCallingConvention.Field)
                SigParser.ThrowBadImageFormatException();
            return parser.GetSigPointer();
        }
    }
}

public readonly partial struct PropertySignature
{
    private MethodSignatureInfo Info
    {
        get
        {
            MethodSignatureInfo info = new MethodSignatureInfo(new SigParser(Blob.GetSigPointer()));
            if ((info.CallingConvention & MdSigCallingConvention.CallConvMask) != MdSigCallingConvention.Property)
                SigParser.ThrowBadImageFormatException();
            return info;
        }
    }

    public SigPointer Type => Info.ReturnType;
    public SigPointerCollection Parameters => Info.Parameters;
}

public readonly partial struct TypeSpecification
{
    public SigPointer Signature => Blob.GetSigPointer();
}

public readonly partial struct ByteCollection
{
    // NativeFormat metadata is always backed by unmanaged memory that doesn't move, so a blob can be addressed
    // directly, like CoreCLR's PCCOR_SIGNATURE.
    internal unsafe SigPointer GetSigPointer()
    {
        ReadOnlySpan<byte> bytes = AsSpan();
        return new SigPointer((byte*)Unsafe.AsPointer(ref MemoryMarshal.GetReference(bytes)), (uint)bytes.Length);
    }
}
