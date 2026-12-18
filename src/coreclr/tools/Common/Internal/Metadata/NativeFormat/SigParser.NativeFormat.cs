// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Internal.Metadata.NativeFormat;
using Internal.NativeFormat;

namespace System.Reflection
{
#if SYSTEM_PRIVATE_CORELIB
    [CLSCompliant(false)]
#endif
    public partial struct SigParser
    {
        public SigParser(SigPointer sig)
        {
            // SAFETY: To be audited
            unsafe
            {
                this = new SigParser(sig._ptr, sig._len);
            }
        }

        public readonly SigPointer GetSigPointer()
        {
            // SAFETY: To be audited
            unsafe
            {
                return new SigPointer(_ptr, _len);
            }
        }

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
            uint rawValue;
            // SAFETY: To be audited
            unsafe
            {
                byte* ptr = _ptr;
                rawValue = NativePrimitiveDecoder.DecodeUnsigned(ref ptr, _ptr + _len);
                SkipBytes((uint)(ptr - _ptr));
            }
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
}
