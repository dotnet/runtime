// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace System.Reflection
{
    [Flags]
    internal enum PInvokeAttributes
    {
        NoMangle = 0x0001,

        CharSetMask = 0x0006,
        CharSetNotSpec = 0x0000,
        CharSetAnsi = 0x0002,
        CharSetUnicode = 0x0004,
        CharSetAuto = 0x0006,

        BestFitUseAssem = 0x0000,
        BestFitEnabled = 0x0010,
        BestFitDisabled = 0x0020,
        BestFitMask = 0x0030,

        ThrowOnUnmappableCharUseAssem = 0x0000,
        ThrowOnUnmappableCharEnabled = 0x1000,
        ThrowOnUnmappableCharDisabled = 0x2000,
        ThrowOnUnmappableCharMask = 0x3000,

        SupportsLastError = 0x0040,

        CallConvMask = 0x0700,
        CallConvWinapi = 0x0100,
        CallConvCdecl = 0x0200,
        CallConvStdcall = 0x0300,
        CallConvThiscall = 0x0400,
        CallConvFastcall = 0x0500,

        MaxValue = 0xFFFF,
    }

    [Flags]
    internal enum MethodSemanticsAttributes
    {
        Setter = 0x0001,
        Getter = 0x0002,
        Other = 0x0004,
        AddOn = 0x0008,
        RemoveOn = 0x0010,
        Fire = 0x0020,
    }

    internal enum MetadataTokenType
    {
        Module = 0x00000000,
        TypeRef = 0x01000000,
        TypeDef = 0x02000000,
        FieldDef = 0x04000000,
        MethodDef = 0x06000000,
        ParamDef = 0x08000000,
        InterfaceImpl = 0x09000000,
        MemberRef = 0x0a000000,
        CustomAttribute = 0x0c000000,
        Permission = 0x0e000000,
        Signature = 0x11000000,
        Event = 0x14000000,
        Property = 0x17000000,
        ModuleRef = 0x1a000000,
        TypeSpec = 0x1b000000,
        Assembly = 0x20000000,
        AssemblyRef = 0x23000000,
        File = 0x26000000,
        ExportedType = 0x27000000,
        ManifestResource = 0x28000000,
        GenericPar = 0x2a000000,
        MethodSpec = 0x2b000000,
        String = 0x70000000,
        Name = 0x71000000,
        BaseType = 0x72000000,
        Invalid = 0x7FFFFFFF,
    }

    internal readonly struct ConstArray
    {
        // Keep the definition in sync with vm\ManagedMdImport.hpp
        internal readonly int m_length;
        internal readonly IntPtr m_constArray;

        public IntPtr Signature => m_constArray;
        public int Length => m_length;

        public byte this[int index]
        {
            get
            {
                if (index < 0 || index >= m_length)
                    throw new IndexOutOfRangeException();

                // SAFETY: To be audited
                unsafe
                {
                    return ((byte*)m_constArray.ToPointer())[index];
                }
            }
        }
    }

    internal struct MetadataToken
    {
        public int Value;

        public static implicit operator int(MetadataToken token) => token.Value;
        public static implicit operator MetadataToken(int token) => new MetadataToken(token);

        public static bool IsTokenOfType(int token, params MetadataTokenType[] types)
        {
            for (int i = 0; i < types.Length; i++)
            {
                if ((int)(token & 0xFF000000) == (int)types[i])
                    return true;
            }

            return false;
        }

        public static bool IsNullToken(int token) => (token & 0x00FFFFFF) == 0;

        public MetadataToken(int token) { Value = token; }

        public bool IsGlobalTypeDefToken => Value == 0x02000001;
        public MetadataTokenType TokenType => (MetadataTokenType)(Value & 0xFF000000);
        public bool IsTypeRef => TokenType == MetadataTokenType.TypeRef;
        public bool IsTypeDef => TokenType == MetadataTokenType.TypeDef;
        public bool IsFieldDef => TokenType == MetadataTokenType.FieldDef;
        public bool IsMethodDef => TokenType == MetadataTokenType.MethodDef;
        public bool IsMemberRef => TokenType == MetadataTokenType.MemberRef;
        public bool IsEvent => TokenType == MetadataTokenType.Event;
        public bool IsProperty => TokenType == MetadataTokenType.Property;
        public bool IsParamDef => TokenType == MetadataTokenType.ParamDef;
        public bool IsTypeSpec => TokenType == MetadataTokenType.TypeSpec;
        public bool IsMethodSpec => TokenType == MetadataTokenType.MethodSpec;
        public bool IsString => TokenType == MetadataTokenType.String;
        public bool IsSignature => TokenType == MetadataTokenType.Signature;
        public bool IsModule => TokenType == MetadataTokenType.Module;
        public bool IsAssembly => TokenType == MetadataTokenType.Assembly;
        public bool IsGenericPar => TokenType == MetadataTokenType.GenericPar;

        public override string ToString() => string.Create(CultureInfo.InvariantCulture, stackalloc char[64], $"0x{Value:x8}");
    }

    internal ref struct MetadataEnumResult
    {
        internal int _length;

        internal const int SmallIntArrayLength = 16;

        [InlineArray(SmallIntArrayLength)]
        internal struct SmallIntArray
        {
            public int e;
        }
        internal SmallIntArray _smallResult;
        internal int[]? _largeResult;

        public int Length => _length;

        public int this[int index]
        {
            get
            {
                Debug.Assert(0 <= index && index < Length);
                if (_largeResult != null)
                    return _largeResult[index];

                return _smallResult[index];
            }
        }
    }

#pragma warning disable CA1066 // IEquatable<MetadataImport> interface implementation isn't used
    internal readonly partial struct MetadataImport
#pragma warning restore CA1067
    {
        private readonly IntPtr m_metadataImport2;

        #region Override methods from Object
        public override int GetHashCode()
        {
            return HashCode.Combine(m_metadataImport2);
        }

        public override bool Equals(object? obj)
        {
            if (obj is not MetadataImport)
                return false;
            return Equals((MetadataImport)obj);
        }

        private bool Equals(MetadataImport import)
        {
            return import.m_metadataImport2 == m_metadataImport2;
        }

        #endregion

        #region Static Members
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "MetadataImport_GetMarshalAs")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static unsafe partial bool GetMarshalAs(
            IntPtr pNativeType,
            int cNativeType,
            out int unmanagedType,
            out int safeArraySubType,
            out byte* safeArrayUserDefinedSubType,
            out int safeArrayUserDefinedSubTypeLength,
            out int arraySubType,
            out int sizeParamIndex,
            out int sizeConst,
            out byte* marshalType,
            out int marshalTypeLength,
            out byte* marshalCookie,
            out int marshalCookieLength,
            out int iidParamIndex);

        internal static MarshalAsAttribute GetMarshalAs(ConstArray nativeType, RuntimeModule scope)
        {
            int unmanagedTypeRaw;
            int safeArraySubTypeRaw;
            byte* safeArrayUserDefinedSubTypeRaw;
            int safeArrayUserDefinedSubTypeLength;
            int arraySubTypeRaw;
            int sizeParamIndex;
            int sizeConst;
            byte* marshalTypeRaw;
            int marshalTypeLength;
            byte* marshalCookieRaw;
            int marshalCookieLength;
            int iidParamIndex;
            // SAFETY: To be audited
            unsafe
            {
                if (!GetMarshalAs(
                        nativeType.Signature,
                        nativeType.Length,
                        out unmanagedTypeRaw,
                        out safeArraySubTypeRaw,
                        out safeArrayUserDefinedSubTypeRaw,
                        out safeArrayUserDefinedSubTypeLength,
                        out arraySubTypeRaw,
                        out sizeParamIndex,
                        out sizeConst,
                        out marshalTypeRaw,
                        out marshalTypeLength,
                        out marshalCookieRaw,
                        out marshalCookieLength,
                        out iidParamIndex))
                {
                    throw new BadImageFormatException();
                }
            }

            string? safeArrayUserDefinedTypeName;
            string? marshalTypeName;
            string? marshalCookie;
            // SAFETY: To be audited
            unsafe
            {
                safeArrayUserDefinedTypeName = safeArrayUserDefinedSubTypeRaw == null
                    ? null
                    : Text.Encoding.UTF8.GetString(new ReadOnlySpan<byte>(safeArrayUserDefinedSubTypeRaw, safeArrayUserDefinedSubTypeLength));
                marshalTypeName = marshalTypeRaw == null
                    ? null
                    : Text.Encoding.UTF8.GetString(new ReadOnlySpan<byte>(marshalTypeRaw, marshalTypeLength));
                marshalCookie = marshalCookieRaw == null
                    ? null
                    : Text.Encoding.UTF8.GetString(new ReadOnlySpan<byte>(marshalCookieRaw, marshalCookieLength));
            }

            RuntimeType? safeArrayUserDefinedType = null;

            try
            {
                safeArrayUserDefinedType = string.IsNullOrEmpty(safeArrayUserDefinedTypeName) ? null :
                    TypeNameResolver.GetTypeReferencedByCustomAttribute(safeArrayUserDefinedTypeName, scope);
            }
            catch (TypeLoadException)
            {
                // The user may have supplied a bad type name string causing this TypeLoadException
                Debug.Assert(safeArrayUserDefinedTypeName is not null);
            }

            RuntimeType? marshalTypeRef = null;

            try
            {
                marshalTypeRef = string.IsNullOrEmpty(marshalTypeName) ? null : TypeNameResolver.GetTypeReferencedByCustomAttribute(marshalTypeName, scope);
            }
            catch (TypeLoadException)
            {
                // The user may have supplied a bad type name string causing this TypeLoadException
                // Regardless, we return the bad type name
                Debug.Assert(marshalTypeName is not null);
            }

            MarshalAsAttribute attribute = new MarshalAsAttribute((UnmanagedType)unmanagedTypeRaw);

            attribute.SafeArraySubType = (VarEnum)safeArraySubTypeRaw;
            attribute.SafeArrayUserDefinedSubType = safeArrayUserDefinedType;
            attribute.IidParameterIndex = iidParamIndex;
            attribute.ArraySubType = (UnmanagedType)arraySubTypeRaw;
            attribute.SizeParamIndex = (short)sizeParamIndex;
            attribute.SizeConst = sizeConst;
            attribute.MarshalType = marshalTypeName;
            attribute.MarshalTypeRef = marshalTypeRef;
            attribute.MarshalCookie = marshalCookie;

            return attribute;
        }
        #endregion

        #region Constructor
        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern unsafe IntPtr GetMetadataImport(RuntimeModule module);

        internal MetadataImport(RuntimeModule module)
        {
            ArgumentNullException.ThrowIfNull(module);

            // The MetadataImport instance needs to be acquired in this manner
            // since the instance can be replaced during HotReload and EnC scenarios.
            // SAFETY: To be audited
            unsafe
            {
                m_metadataImport2 = GetMetadataImport(module);
            }
        }
        #endregion

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "MetadataImport_Enum")]
        private static unsafe partial void Enum(IntPtr scope, int type, int parent, ref int length, int* shortResult, ObjectHandleOnStack longResult);

        public void Enum(MetadataTokenType type, int parent, out MetadataEnumResult result)
        {
            result = default;
            int length = MetadataEnumResult.SmallIntArrayLength;
            fixed (int* p = &result._smallResult.e)
            {
                // SAFETY: To be audited
                unsafe
                {
                    Enum(m_metadataImport2, (int)type, parent, ref length, p, ObjectHandleOnStack.Create(ref result._largeResult));
                }
            }
            result._length = length;
        }

        public void EnumNestedTypes(int mdTypeDef, out MetadataEnumResult result)
        {
            Enum(MetadataTokenType.TypeDef, mdTypeDef, out result);
        }

        public void EnumCustomAttributes(int mdToken, out MetadataEnumResult result)
        {
            Enum(MetadataTokenType.CustomAttribute, mdToken, out result);
        }

        public void EnumParams(int mdMethodDef, out MetadataEnumResult result)
        {
            Enum(MetadataTokenType.ParamDef, mdMethodDef, out result);
        }

        public void EnumFields(int mdTypeDef, out MetadataEnumResult result)
        {
            Enum(MetadataTokenType.FieldDef, mdTypeDef, out result);
        }

        public void EnumProperties(int mdTypeDef, out MetadataEnumResult result)
        {
            Enum(MetadataTokenType.Property, mdTypeDef, out result);
        }

        public void EnumEvents(int mdTypeDef, out MetadataEnumResult result)
        {
            Enum(MetadataTokenType.Event, mdTypeDef, out result);
        }

        private static unsafe string? ConvertMetadataStringPermitInvalidContent(char* stringMetadataEncoding, int length)
        {
            Debug.Assert(stringMetadataEncoding != null);
            // Metadata encoding is always UTF-16LE, but user strings can be leveraged to encode invalid surrogates.
            // This means we rely on the string's constructor rather than the stricter Encoding.Unicode API.
            // SAFETY: To be audited
            unsafe
            {
                return new string(stringMetadataEncoding, 0, length);
            }
        }

        #region FCalls
        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern unsafe int GetDefaultValue(
            IntPtr scope,
            int mdToken,
            out long value,
            out char* stringMetadataEncoding,
            out int length,
            out int corElementType);

        public string? GetDefaultValue(int mdToken, out long value, out int length, out CorElementType corElementType)
        {
            char* stringMetadataEncoding;
            int corElementTypeRaw;
            // SAFETY: To be audited
            unsafe
            {
                ThrowBadImageExceptionForHR(GetDefaultValue(m_metadataImport2, mdToken, out value, out stringMetadataEncoding, out length, out corElementTypeRaw));
            }

            corElementType = (CorElementType)corElementTypeRaw;

            if (corElementType is CorElementType.ELEMENT_TYPE_STRING
                && stringMetadataEncoding != null)
            {
                // SAFETY: To be audited
                unsafe
                {
                    return ConvertMetadataStringPermitInvalidContent(stringMetadataEncoding, length);
                }
            }

            return null;
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern unsafe int GetUserString(IntPtr scope, int mdToken, out char* stringMetadataEncoding, out int length);

        public string? GetUserString(int mdToken)
        {
            // SAFETY: To be audited
            unsafe
            {
                ThrowBadImageExceptionForHR(GetUserString(m_metadataImport2, mdToken, out char* stringMetadataEncoding, out int length));

                return stringMetadataEncoding != null ?
                    ConvertMetadataStringPermitInvalidContent(stringMetadataEncoding, length) :
                    null;
            }
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern unsafe int GetName(IntPtr scope, int mdToken, out byte* name);

        public MdUtf8String GetName(int mdToken)
        {
            // SAFETY: To be audited
            unsafe
            {
                ThrowBadImageExceptionForHR(GetName(m_metadataImport2, mdToken, out byte* name));
                return new MdUtf8String(name);
            }
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern unsafe int GetNamespace(IntPtr scope, int mdToken, out byte* namesp);

        public MdUtf8String GetNamespace(int mdToken)
        {
            // SAFETY: To be audited
            unsafe
            {
                ThrowBadImageExceptionForHR(GetNamespace(m_metadataImport2, mdToken, out byte* namesp));
                return new MdUtf8String(namesp);
            }
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern unsafe int GetEventProps(IntPtr scope, int mdToken, out void* name, out int eventAttributes);

        public unsafe void GetEventProps(int mdToken, out void* name, out EventAttributes eventAttributes)
        {
            int eventAttributesRaw;
            // SAFETY: To be audited
            unsafe
            {
                ThrowBadImageExceptionForHR(GetEventProps(m_metadataImport2, mdToken, out name, out eventAttributesRaw));
            }
            eventAttributes = (EventAttributes)eventAttributesRaw;
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern unsafe int GetFieldDefProps(IntPtr scope, int mdToken, out int fieldAttributes);

        public void GetFieldDefProps(int mdToken, out FieldAttributes fieldAttributes)
        {
            int fieldAttributesRaw;
            // SAFETY: To be audited
            unsafe
            {
                ThrowBadImageExceptionForHR(GetFieldDefProps(m_metadataImport2, mdToken, out fieldAttributesRaw));
            }
            fieldAttributes = (FieldAttributes)fieldAttributesRaw;
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern unsafe int GetPropertyProps(IntPtr scope, int mdToken, out void* name, out int propertyAttributes, out ConstArray signature);

        public unsafe void GetPropertyProps(int mdToken, out void* name, out PropertyAttributes propertyAttributes, out ConstArray signature)
        {
            int propertyAttributesRaw;
            // SAFETY: To be audited
            unsafe
            {
                ThrowBadImageExceptionForHR(GetPropertyProps(m_metadataImport2, mdToken, out name, out propertyAttributesRaw, out signature));
            }
            propertyAttributes = (PropertyAttributes)propertyAttributesRaw;
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern unsafe int GetParentToken(IntPtr scope, int mdToken, out int tkParent);

        public int GetParentToken(int tkToken)
        {
            int tkParent;
            // SAFETY: To be audited
            unsafe
            {
                ThrowBadImageExceptionForHR(GetParentToken(m_metadataImport2, tkToken, out tkParent));
            }
            return tkParent;
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern unsafe int GetParamDefProps(IntPtr scope, int parameterToken, out int sequence, out int attributes);

        public void GetParamDefProps(int parameterToken, out int sequence, out ParameterAttributes attributes)
        {
            int attributesRaw;
            // SAFETY: To be audited
            unsafe
            {
                ThrowBadImageExceptionForHR(GetParamDefProps(m_metadataImport2, parameterToken, out sequence, out attributesRaw));
            }
            attributes = (ParameterAttributes)attributesRaw;
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern unsafe int GetGenericParamProps(IntPtr scope, int genericParameter, out int flags);

        public void GetGenericParamProps(
            int genericParameter,
            out GenericParameterAttributes attributes)
        {
            int attributesRaw;
            // SAFETY: To be audited
            unsafe
            {
                ThrowBadImageExceptionForHR(GetGenericParamProps(m_metadataImport2, genericParameter, out attributesRaw));
            }
            attributes = (GenericParameterAttributes)attributesRaw;
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern unsafe int GetScopeProps(IntPtr scope, out Guid mvid);

        public void GetScopeProps(out Guid mvid)
        {
            // SAFETY: To be audited
            unsafe
            {
                ThrowBadImageExceptionForHR(GetScopeProps(m_metadataImport2, out mvid));
            }
        }

        public ConstArray GetMethodSignature(MetadataToken token)
        {
            if (token.IsMemberRef)
                return GetMemberRefProps(token);

            return GetSigOfMethodDef(token);
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern unsafe int GetSigOfMethodDef(IntPtr scope, int methodToken, ref ConstArray signature);

        public ConstArray GetSigOfMethodDef(int methodToken)
        {
            ConstArray signature = default;
            // SAFETY: To be audited
            unsafe
            {
                ThrowBadImageExceptionForHR(GetSigOfMethodDef(m_metadataImport2, methodToken, ref signature));
            }
            return signature;
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern unsafe int GetSignatureFromToken(IntPtr scope, int methodToken, ref ConstArray signature);

        public ConstArray GetSignatureFromToken(int token)
        {
            ConstArray signature = default;
            // SAFETY: To be audited
            unsafe
            {
                ThrowBadImageExceptionForHR(GetSignatureFromToken(m_metadataImport2, token, ref signature));
            }
            return signature;
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern unsafe int GetMemberRefProps(IntPtr scope, int memberTokenRef, out ConstArray signature);

        public ConstArray GetMemberRefProps(int memberTokenRef)
        {
            ConstArray signature;
            // SAFETY: To be audited
            unsafe
            {
                ThrowBadImageExceptionForHR(GetMemberRefProps(m_metadataImport2, memberTokenRef, out signature));
            }
            return signature;
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern unsafe int GetCustomAttributeProps(IntPtr scope,
            int customAttributeToken,
            out int constructorToken,
            out ConstArray signature);

        public void GetCustomAttributeProps(
            int customAttributeToken,
            out int constructorToken,
            out ConstArray signature)
        {
            // SAFETY: To be audited
            unsafe
            {
                ThrowBadImageExceptionForHR(GetCustomAttributeProps(m_metadataImport2, customAttributeToken, out constructorToken, out signature));
            }
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern unsafe int GetClassLayout(IntPtr scope, int typeTokenDef, out int packSize, out int classSize);

        public void GetClassLayout(
            int typeTokenDef,
            out int packSize,
            out int classSize)
        {
            // SAFETY: To be audited
            unsafe
            {
                ThrowBadImageExceptionForHR(GetClassLayout(m_metadataImport2, typeTokenDef, out packSize, out classSize));
            }
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern unsafe int GetFieldOffset(IntPtr scope, int typeTokenDef, int fieldTokenDef, out int offset, out bool found);

        public bool GetFieldOffset(
            int typeTokenDef,
            int fieldTokenDef,
            out int offset)
        {
            bool found;
            int hr;
            // SAFETY: To be audited
            unsafe
            {
                hr = GetFieldOffset(m_metadataImport2, typeTokenDef, fieldTokenDef, out offset, out found);
            }
            if (!found && hr < 0)
            {
                throw new BadImageFormatException();
            }
            return found;
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern unsafe int GetSigOfFieldDef(IntPtr scope, int fieldToken, ref ConstArray fieldMarshal);

        public ConstArray GetSigOfFieldDef(int fieldToken)
        {
            ConstArray sig = default;
            // SAFETY: To be audited
            unsafe
            {
                ThrowBadImageExceptionForHR(GetSigOfFieldDef(m_metadataImport2, fieldToken, ref sig));
            }
            return sig;
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern unsafe int GetFieldMarshal(IntPtr scope, int fieldToken, ref ConstArray fieldMarshal);

        public ConstArray GetFieldMarshal(int fieldToken)
        {
            ConstArray fieldMarshal = default;
            // SAFETY: To be audited
            unsafe
            {
                ThrowBadImageExceptionForHR(GetFieldMarshal(m_metadataImport2, fieldToken, ref fieldMarshal));
            }
            return fieldMarshal;
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern unsafe int GetPInvokeMap(IntPtr scope,
            int token,
            out int attributes,
            out byte* importName,
            out byte* importDll);

        public void GetPInvokeMap(
            int token,
            out PInvokeAttributes attributes,
            out string importName,
            out string importDll)
        {
            int attributesRaw;
            // SAFETY: To be audited
            unsafe
            {
                ThrowBadImageExceptionForHR(GetPInvokeMap(m_metadataImport2, token, out attributesRaw, out byte* importNameRaw, out byte* importDllRaw));

                importName = Text.Encoding.UTF8.GetString(MemoryMarshal.CreateReadOnlySpanFromNullTerminated(importNameRaw));
                importDll = Text.Encoding.UTF8.GetString(MemoryMarshal.CreateReadOnlySpanFromNullTerminated(importDllRaw));
            }
            attributes = (PInvokeAttributes)attributesRaw;
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern unsafe bool IsValidToken(IntPtr scope, int token);

        public bool IsValidToken(int token)
        {
            // SAFETY: To be audited
            unsafe
            {
                return IsValidToken(m_metadataImport2, token);
            }
        }
        #endregion

        private static void ThrowBadImageExceptionForHR(int hr)
        {
            if (hr < 0)
            {
                throw new BadImageFormatException();
            }
        }
    }
}
