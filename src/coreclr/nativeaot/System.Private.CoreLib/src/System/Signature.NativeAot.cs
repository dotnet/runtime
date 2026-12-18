// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Reflection;
using System.Reflection.Runtime.General;

using Internal.Metadata.NativeFormat;

namespace System
{
    internal sealed partial class Signature
    {
        private readonly RuntimeType[]? _arguments;
        private readonly RuntimeType _returnTypeORfieldType;
        private readonly unsafe void* _sig;
        private readonly int _csig;
        private readonly MetadataReader _reader;
        private readonly TypeContext _typeContext;

        internal Signature(MetadataReader reader, ByteCollection blob, TypeContext typeContext)
        {
            SigPointer sig = blob.GetSigPointer();
            // SAFETY: To be audited
            unsafe
            {
                _sig = sig._ptr;
            }
            _csig = (int)sig._len;
            _reader = reader;
            _typeContext = typeContext;

            // Resolve the types eagerly, like Signature_Init in src/coreclr/vm/runtimehandles.cpp.
            SigParser sp = GetParser(0);
            if (sp.GetCallingConvInfo() == MdSigCallingConvention.Field)
            {
                _returnTypeORfieldType = ResolveType(ref sp);
            }
            else
            {
                sp = GetParser(0);
                sp.SkipMethodHeaderSignature(out int argCount, skipReturnType: false);
                _returnTypeORfieldType = ResolveType(ref sp);

                RuntimeType[] arguments = argCount == 0 ? [] : new RuntimeType[argCount];
                for (int i = 0; i < arguments.Length; i++)
                    arguments[i] = ResolveType(ref sp);
                _arguments = arguments;
            }
        }

        private RuntimeType ResolveType(ref SigParser sp) => TypeResolver.Resolve(ref sp, _reader, _typeContext).ToType();

        private RuntimeType ResolveCustomModifier(Handle modifierType) => modifierType.Resolve(_reader, _typeContext).ToType();
    }
}
