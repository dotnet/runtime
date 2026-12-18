// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
#if NATIVEAOT
using Internal.Metadata.NativeFormat;
using SignatureTypeHandle = Internal.Metadata.NativeFormat.Handle;
#endif

namespace System
{
    internal sealed partial class Signature
    {
        internal RuntimeType[] Arguments
        {
            get
            {
                Debug.Assert(_arguments is not null);
                return _arguments;
            }
        }

        internal RuntimeType ReturnType => _returnTypeORfieldType;
        internal RuntimeType FieldType => _returnTypeORfieldType;

        // Offsets are relative to the ECMA-335 II.23.2 signature blob. -1 means no signature is available.
        internal int GetParameterOffset(int parameterIndex)
        {
            SigParser sp = GetParser(0);
            MdSigCallingConvention callConv = sp.GetCallingConvInfo();
            if ((callConv & MdSigCallingConvention.CallConvMask) != MdSigCallingConvention.Field)
            {
                if ((callConv & MdSigCallingConvention.Generic) != 0)
                    sp.GetData();

                int numArgs = sp.GetData();
                Debug.Assert((uint)parameterIndex <= (uint)numArgs);
                for (int i = 0; i < parameterIndex; i++)
                    sp.SkipExactlyOne();
            }
            else
            {
                Debug.Assert(parameterIndex == 0);
            }

            GC.KeepAlive(this);
            return GetOffset(sp);
        }

        internal int GetTypeParameterOffset(int offset, int index)
        {
            if (offset < 0)
            {
                Debug.Assert(offset == -1);
                return offset;
            }

            SigParser sp = GetParser(offset);
            int result = TrySkipToTypeParameter(ref sp, index) ? GetOffset(sp) : -1;
            GC.KeepAlive(this);
            return result;
        }

        private static bool TrySkipToTypeParameter(ref SigParser sp, int index)
        {
            int argCount;
            switch (sp.GetElemType())
            {
                case CorElementType.ELEMENT_TYPE_FNPTR:
                    sp.SkipMethodHeaderSignature(out argCount, skipReturnType: false);
                    Debug.Assert((uint)index <= (uint)argCount);
                    break;
                case CorElementType.ELEMENT_TYPE_GENERICINST:
                    sp.SkipExactlyOne();
                    argCount = sp.GetData();
                    Debug.Assert((uint)index < (uint)argCount);
                    break;
                case CorElementType.ELEMENT_TYPE_ARRAY:
                case CorElementType.ELEMENT_TYPE_SZARRAY:
                case CorElementType.ELEMENT_TYPE_BYREF:
                case CorElementType.ELEMENT_TYPE_PTR:
                    Debug.Assert(index == 0);
                    break;
                case CorElementType.ELEMENT_TYPE_VAR:
                case CorElementType.ELEMENT_TYPE_MVAR:
                    // A substituted generic variable has no signature for its components.
                    return false;
                default:
                    Debug.Fail("Unexpected element type");
                    return false;
            }

            for (int i = 0; i < index; i++)
                sp.SkipExactlyOne();

            return true;
        }

        internal SignatureCallingConvention GetCallingConventionFromFunctionPointerAtOffset(int offset)
        {
            if (offset < 0)
            {
                Debug.Assert(offset == -1);
                return SignatureCallingConvention.Default;
            }

            SigParser sp = GetParser(offset);
            CorElementType elementType = sp.GetElemType();
            Debug.Assert(elementType == CorElementType.ELEMENT_TYPE_FNPTR);
            SignatureCallingConvention callConv = (SignatureCallingConvention)sp.GetCallingConv();
            GC.KeepAlive(this);
            return callConv;
        }

        internal Type[] GetCustomModifiers(int parameterIndex, bool isOptional) =>
            GetCustomModifiersAtOffset(GetParameterOffset(parameterIndex), isOptional);

        internal Type[] GetCustomModifiersAtOffset(int offset, bool isOptional)
        {
            ArrayBuilder<Type> customModifiers = default;
            SigParser sp = GetParser(offset);
            sp.SkipAnyVASentinel();
            while (sp.TryGetCustomModifier(out bool modifierIsOptional, out SignatureTypeHandle modifierType))
            {
                if (isOptional == modifierIsOptional)
                    customModifiers.Add(ResolveCustomModifier(modifierType));
            }

            GC.KeepAlive(this);

            // Reflection returns custom modifiers in reverse signature order.
            Type[] result = customModifiers.ToArray();
            Array.Reverse(result);
            return result;
        }

        // The signature can reside in a collectible module, so callers must keep this
        // instance alive until they are done reading through the returned parser.
        private SigParser GetParser(int offset)
        {
            Debug.Assert((uint)offset < (uint)_csig);
            // SAFETY: To be audited
            unsafe
            {
                return new SigParser((byte*)_sig + offset, (uint)(_csig - offset));
            }
        }

        private int GetOffset(SigParser sp)
        {
            // SAFETY: To be audited
            unsafe
            {
                return (int)(sp.GetPtr() - (byte*)_sig);
            }
        }
    }
}
