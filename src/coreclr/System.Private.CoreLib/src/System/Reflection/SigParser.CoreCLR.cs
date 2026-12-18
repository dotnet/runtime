// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.CompilerServices;

namespace System.Reflection
{
    internal readonly struct SignatureTypeHandle
    {
        internal readonly nint Value;
        internal readonly bool IsInternal;

        internal SignatureTypeHandle(nint value, bool isInternal) => (Value, IsInternal) = (value, isInternal);
    }

    internal partial struct SigParser
    {
        // ECMA-335 II.23.2.8.
        private int GetToken()
        {
            int encoded = GetData();
            MetadataTokenType tokenType = (encoded & 3) switch
            {
                0 => MetadataTokenType.TypeDef,
                1 => MetadataTokenType.TypeRef,
                2 => MetadataTokenType.TypeSpec,
                _ => ThrowBadImageFormatException<MetadataTokenType>(),
            };
            return (int)tokenType | (encoded >> 2);
        }

        // ECMA-335 II.23.2.7, plus CoreCLR's ELEMENT_TYPE_CMOD_INTERNAL.
        internal bool TryGetCustomModifier(out bool isOptional, out SignatureTypeHandle modifierType)
        {
            CorElementType elementType = (CorElementType)PeekByte();
            if (elementType == CorElementType.ELEMENT_TYPE_CMOD_INTERNAL)
            {
                SkipBytes(1);
                isOptional = GetByte() == 0;
                // SAFETY: To be audited
                unsafe
                {
                    byte* pointer = _ptr;
                    SkipBytes((uint)sizeof(nint));
                    modifierType = new SignatureTypeHandle(Unsafe.ReadUnaligned<nint>(pointer), isInternal: true);
                }
                return true;
            }

            if (elementType is CorElementType.ELEMENT_TYPE_CMOD_REQD or CorElementType.ELEMENT_TYPE_CMOD_OPT)
            {
                SkipBytes(1);
                isOptional = elementType == CorElementType.ELEMENT_TYPE_CMOD_OPT;
                modifierType = new SignatureTypeHandle(GetToken(), isInternal: false);
                return true;
            }

            isOptional = false;
            modifierType = default;
            return false;
        }
    }
}
