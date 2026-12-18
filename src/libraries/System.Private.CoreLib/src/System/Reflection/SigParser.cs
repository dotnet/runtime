// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics.CodeAnalysis;

namespace System.Reflection
{
#if NATIVEAOT || !SYSTEM_PRIVATE_CORELIB
    public
#else
    internal
#endif
    partial struct SigParser
    {
        private unsafe byte* _ptr;
        private uint _len;

        internal unsafe SigParser(byte* ptr, uint len)
        {
            // SAFETY: To be audited
            unsafe
            {
                _ptr = ptr;
            }
            _len = len;
        }

        internal readonly unsafe byte* GetPtr()
        {
            // SAFETY: To be audited
            unsafe
            {
                return _ptr;
            }
        }

        // Like SigParser::PeekElemType in src/coreclr/inc/sigparser.h, STRING and OBJECT are reported as CLASS.
        public readonly CorElementType PeekElemType()
        {
            SigParser parser = this;
            CorElementType elementType = parser.GetElemType();
            return elementType is CorElementType.ELEMENT_TYPE_STRING or CorElementType.ELEMENT_TYPE_OBJECT
                ? CorElementType.ELEMENT_TYPE_CLASS
                : elementType;
        }

        public CorElementType GetElemType()
        {
            SkipCustomModifiers();
            return (CorElementType)GetByte();
        }

        // ECMA-335 II.23.2.2.
        public void SkipAnyVASentinel()
        {
            if (PeekByte() == (byte)CorElementType.ELEMENT_TYPE_SENTINEL)
                SkipBytes(1);
        }

        public void SkipCustomModifiers()
        {
            SkipAnyVASentinel();
            while (TryGetCustomModifier(out _, out _))
            {
            }
        }

        // ECMA-335 II.23.2.
        public int GetData()
        {
            byte first = GetByte();
            if ((first & 0x80) == 0)
                return first;
            if ((first & 0x40) == 0)
                return ((first & 0x3f) << 8) | GetByte();
            if ((first & 0x20) == 0)
                return ((first & 0x1f) << 24) | (GetByte() << 16) | (GetByte() << 8) | GetByte();

            ThrowBadImageFormatException();
            return 0;
        }

        public void SkipExactlyOne()
        {
            switch (GetElemType())
            {
                case CorElementType.ELEMENT_TYPE_VOID:
                case CorElementType.ELEMENT_TYPE_BOOLEAN:
                case CorElementType.ELEMENT_TYPE_CHAR:
                case CorElementType.ELEMENT_TYPE_I1:
                case CorElementType.ELEMENT_TYPE_U1:
                case CorElementType.ELEMENT_TYPE_I2:
                case CorElementType.ELEMENT_TYPE_U2:
                case CorElementType.ELEMENT_TYPE_I4:
                case CorElementType.ELEMENT_TYPE_U4:
                case CorElementType.ELEMENT_TYPE_I8:
                case CorElementType.ELEMENT_TYPE_U8:
                case CorElementType.ELEMENT_TYPE_R4:
                case CorElementType.ELEMENT_TYPE_R8:
                case CorElementType.ELEMENT_TYPE_STRING:
                case CorElementType.ELEMENT_TYPE_TYPEDBYREF:
                case CorElementType.ELEMENT_TYPE_I:
                case CorElementType.ELEMENT_TYPE_U:
                case CorElementType.ELEMENT_TYPE_OBJECT:
                    break;
                case CorElementType.ELEMENT_TYPE_CLASS:
                case CorElementType.ELEMENT_TYPE_VALUETYPE:
                    GetToken();
                    break;
                case CorElementType.ELEMENT_TYPE_PTR:
                case CorElementType.ELEMENT_TYPE_BYREF:
                case CorElementType.ELEMENT_TYPE_SZARRAY:
                    SkipExactlyOne();
                    break;
                case CorElementType.ELEMENT_TYPE_VAR:
                case CorElementType.ELEMENT_TYPE_MVAR:
                    GetData();
                    break;
                case CorElementType.ELEMENT_TYPE_GENERICINST:
                    SkipExactlyOne();
                    int arguments = GetData();
                    for (int i = 0; i < arguments; i++)
                        SkipExactlyOne();
                    break;
                case CorElementType.ELEMENT_TYPE_ARRAY:
                    SkipExactlyOne();
                    GetArrayShape();
                    break;
                case CorElementType.ELEMENT_TYPE_FNPTR:
                    SkipSignature();
                    break;
#if SYSTEM_PRIVATE_CORELIB && !NATIVEAOT
                case CorElementType.ELEMENT_TYPE_INTERNAL:
                    SkipBytes((uint)sizeof(nint));
                    break;
                case CorElementType.ELEMENT_TYPE_PINNED:
                case CorElementType.ELEMENT_TYPE_NATIVE_VALUETYPE_ZAPSIG:
                    SkipExactlyOne();
                    break;
                case CorElementType.ELEMENT_TYPE_VAR_ZAPSIG:
                    GetData();
                    break;
                case CorElementType.ELEMENT_TYPE_CANON_ZAPSIG:
                    break;
                case CorElementType.ELEMENT_TYPE_MODULE_ZAPSIG:
                    GetData();
                    SkipExactlyOne();
                    break;
#endif
                default:
                    ThrowBadImageFormatException();
                    break;
            }
        }

        internal void SkipSignature()
        {
            SkipMethodHeaderSignature(out int argCount);
            for (int i = 0; i < argCount; i++)
                SkipExactlyOne();
        }

        // ECMA-335 II.23.2.1-3.
        internal void SkipMethodHeaderSignature(out int argCount, bool skipReturnType = true)
        {
            GetMethodHeaderSignature(out _, out argCount);

            if (skipReturnType)
                SkipExactlyOne();
        }

        internal MdSigCallingConvention GetMethodHeaderSignature(out int genericParameterCount, out int argCount)
        {
            MdSigCallingConvention callConv = GetCallingConvInfo();
            if (callConv is MdSigCallingConvention.Field or MdSigCallingConvention.LocalSig)
                ThrowBadImageFormatException();

            genericParameterCount = (callConv & MdSigCallingConvention.Generic) != 0 ? GetData() : 0;
            argCount = GetData();
            return callConv;
        }

        // ECMA-335 II.23.2.13. Signed lower bounds use the same length encoding as unsigned integers.
        public int GetArrayShape()
        {
            int rank = GetData();
            if (rank != 0)
            {
                int sizes = GetData();
                for (int i = 0; i < sizes; i++)
                    GetData();

                int lowerBounds = GetData();
                for (int i = 0; i < lowerBounds; i++)
                    GetData();
            }
            return rank;
        }

        internal MdSigCallingConvention GetCallingConvInfo() => (MdSigCallingConvention)GetByte();

        internal MdSigCallingConvention GetCallingConv() => GetCallingConvInfo() & MdSigCallingConvention.CallConvMask;

        private readonly byte PeekByte()
        {
            if (_len == 0)
                ThrowBadImageFormatException();
            // SAFETY: To be audited
            unsafe
            {
                return *_ptr;
            }
        }

        private byte GetByte()
        {
            byte value = PeekByte();
            // SAFETY: To be audited
            unsafe
            {
                _ptr++;
            }
            _len--;
            return value;
        }

        private void SkipBytes(uint count)
        {
            if (count > _len)
                ThrowBadImageFormatException();
            // SAFETY: To be audited
            unsafe
            {
                _ptr += count;
            }
            _len -= count;
        }

        [DoesNotReturn]
        internal static void ThrowBadImageFormatException() => throw new BadImageFormatException();

        [DoesNotReturn]
        internal static T ThrowBadImageFormatException<T>() => throw new BadImageFormatException();
    }
}
