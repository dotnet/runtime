// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Concurrent;
using System.Reflection.Runtime.General;
using System.Reflection.Runtime.MethodInfos;
using System.Reflection.Runtime.MethodInfos.NativeFormat;
using System.Reflection.Runtime.TypeInfos.NativeFormat;
using System.Runtime.InteropServices;

using Internal.Metadata.NativeFormat;
using Internal.Reflection.Core.Execution;
using Internal.Runtime.Augments;

namespace System.Reflection.Runtime.TypeInfos
{
    //
    // TypeInfos that represent types that are not available to reflection (the type is not public, in an assembly annotated with
    // DisablePrivateReflectionAttribute).
    //
    // The name of the type is a placeholder. Everything else that needs the metadata of the type fails with a
    // NotSupportedException. What can be answered from the MethodTable (value type, interface, ...) is still available.
    //
    // The compiler keeps the metadata of some of these types (see DisablePrivateReflectionMetadataBlockingPolicy), only for the use of the runtime:
    // the names and values of enums, and the Invoke method of delegates.
    //
    internal sealed class RuntimeBlockedTypeInfo : RuntimeTypeDefinitionTypeInfo
    {
        private static readonly ConcurrentDictionary<RuntimeTypeHandle, RuntimeBlockedTypeInfo> s_blockedTypes = new();

        private readonly RuntimeTypeHandle _typeHandle;
        private readonly MetadataReader? _reader;
        private readonly TypeDefinitionHandle _typeDefinitionHandle;

        private RuntimeBlockedTypeInfo(RuntimeTypeHandle typeHandle, MetadataReader? reader, TypeDefinitionHandle typeDefinitionHandle)
        {
            _typeHandle = typeHandle;
            _reader = reader;
            _typeDefinitionHandle = typeDefinitionHandle;
        }

        internal static RuntimeBlockedTypeInfo GetRuntimeBlockedTypeInfo(RuntimeTypeHandle typeHandle)
        {
            return s_blockedTypes.GetOrAdd(typeHandle, static handle => new RuntimeBlockedTypeInfo(handle, null, default));
        }

        internal static RuntimeBlockedTypeInfo GetRuntimeBlockedTypeInfo(MetadataReader reader, TypeDefinitionHandle typeDefinitionHandle, RuntimeTypeHandle precomputedTypeHandle)
        {
            RuntimeTypeHandle typeHandle = precomputedTypeHandle;

            // A type that is not available to reflection always has a MethodTable.
            if (typeHandle.IsNull() && !ReflectionCoreExecution.ExecutionEnvironment.TryGetNamedTypeForMetadata(new QTypeDefinition(reader, typeDefinitionHandle), out typeHandle))
                throw new InvalidOperationException();

            return s_blockedTypes.GetOrAdd(typeHandle, static (handle, state) => new RuntimeBlockedTypeInfo(handle, state.Reader, state.Handle), (Reader: reader, Handle: typeDefinitionHandle));
        }

        internal sealed override void GetEnumValuesAndNames(out string[] unsortedNames, out object[] unsortedValues, out bool isFlags)
        {
            NativeFormatRuntimeNamedTypeInfo.GetEnumValuesAndNames(_reader!, _typeDefinitionHandle.GetTypeDefinition(_reader!), out unsortedNames, out unsortedValues, out isFlags);
        }

        // The type that the runtime uses to work with the metadata of a type, which has the members that the compiler kept. It is not the type that
        // reflection returns, which has no members. Null if the type has no metadata.
        internal RuntimeTypeInfo? CreateTypeWithMetadata()
        {
            RuntimeBlockedTypeInfo definition = this;
            RuntimeTypeInfo[]? genericTypeArguments = null;

            if (RuntimeAugments.IsGenericType(_typeHandle))
            {
                RuntimeTypeHandle definitionHandle = RuntimeAugments.GetGenericInstantiation(_typeHandle, out RuntimeTypeHandle[] genericTypeArgumentHandles);
                definition = (RuntimeBlockedTypeInfo)definitionHandle.GetRuntimeTypeInfoForRuntimeTypeHandle();

                genericTypeArguments = new RuntimeTypeInfo[genericTypeArgumentHandles.Length];
                for (int i = 0; i < genericTypeArguments.Length; i++)
                    genericTypeArguments[i] = genericTypeArgumentHandles[i].GetRuntimeTypeInfoForRuntimeTypeHandle();
            }

            if (definition._reader is null)
                return null;

            NativeFormatRuntimeNamedTypeInfo definingTypeInfo = NativeFormatRuntimeNamedTypeInfo.CreateNotUnified(definition._reader, definition._typeDefinitionHandle, definition._typeHandle);

            return genericTypeArguments is null ?
                definingTypeInfo :
                RuntimeConstructedGenericTypeInfo.GetRuntimeConstructedGenericTypeInfo(definingTypeInfo, genericTypeArguments, _typeHandle);
        }

        // Delegates are invoked through their Invoke method
        internal RuntimeMethodInfo GetDelegateInvokeMethod()
        {
            RuntimeTypeInfo contextTypeInfo = CreateTypeWithMetadata() ?? throw new NotSupportedException(SR.Reflection_TypeBlocked);
            NativeFormatRuntimeNamedTypeInfo definingTypeInfo = contextTypeInfo.AnchoringTypeDefinitionForDeclaredMembers.CastToNativeFormatRuntimeNamedTypeInfo();

            foreach (MethodHandle methodHandle in definingTypeInfo.DeclaredMethodAndConstructorHandles)
            {
                if (methodHandle.GetMethod(definingTypeInfo.Reader).Name.StringEquals("Invoke", definingTypeInfo.Reader))
                    return RuntimeNamedMethodInfo<NativeFormatMethodCommon>.GetRuntimeNamedMethodInfo(new NativeFormatMethodCommon(methodHandle, definingTypeInfo, contextTypeInfo), contextTypeInfo);
            }

            throw ReflectionCoreExecution.ExecutionEnvironment.CreateMissingMetadataException(ToType());
        }

        private string PlaceholderName => $"<PrivateType 0x{_typeHandle.GetHashCode():X8}>";

        private static NotSupportedException CreateBlockedException() => new NotSupportedException(SR.Reflection_TypeBlocked);

        public sealed override Assembly Assembly => throw CreateBlockedException();

        // The MethodTable knows the shape of a generic type. A generic type definition has no metadata here, so it has no generic parameters to return.
        public sealed override bool IsTypeDefinition => !IsConstructedGenericType;

        public sealed override bool IsGenericTypeDefinition => RuntimeAugments.IsGenericTypeDefinition(_typeHandle);

        public sealed override bool IsConstructedGenericType => RuntimeAugments.IsGenericType(_typeHandle);

        public sealed override bool ContainsGenericParameters => IsGenericTypeDefinition;

        public sealed override Type GetGenericTypeDefinition()
        {
            if (IsConstructedGenericType)
                return Type.GetTypeFromHandle(RuntimeAugments.GetGenericDefinition(_typeHandle))!;

            return IsGenericTypeDefinition ? ToType() : throw new InvalidOperationException(SR.InvalidOperation_NotGenericType);
        }

        internal sealed override RuntimeTypeInfo[] InternalRuntimeGenericTypeArguments
        {
            get
            {
                if (!IsConstructedGenericType)
                    return [];

                RuntimeAugments.GetGenericInstantiation(_typeHandle, out RuntimeTypeHandle[] argumentHandles);
                RuntimeTypeInfo[] arguments = new RuntimeTypeInfo[argumentHandles.Length];
                for (int i = 0; i < arguments.Length; i++)
                    arguments[i] = argumentHandles[i].GetRuntimeTypeInfoForRuntimeTypeHandle();

                return arguments;
            }
        }

        internal sealed override RuntimeTypeInfo[] RuntimeGenericTypeParameters => IsGenericTypeDefinition ? throw CreateBlockedException() : [];

        public sealed override string FullName => PlaceholderName;

        public sealed override string Name => PlaceholderName;

        public sealed override string Namespace => null!;

        public sealed override string ToString() => PlaceholderName;

        public sealed override Guid GUID => throw CreateBlockedException();

        public sealed override int MetadataToken => throw new InvalidOperationException(SR.NoMetadataTokenAvailable);

        public sealed override bool IsByRefLike => RuntimeAugments.IsByRefLike(_typeHandle);

        public sealed override StructLayoutAttribute StructLayoutAttribute => throw CreateBlockedException();

        // The MethodTable knows what kind of type it is, and (as flags that only the types that are not available to reflection have) if it is abstract or sealed.
        // The rest of the attributes (visibility of a nested type, layout, ...) are not known.
        public sealed override TypeAttributes Attributes
        {
            get
            {
                TypeAttributes attributes = TypeAttributes.NotPublic;
                if (RuntimeAugments.IsInterface(_typeHandle))
                    attributes |= TypeAttributes.Interface | TypeAttributes.Abstract;
                else
                    attributes |= TypeAttributes.Class;
                if (RuntimeAugments.IsValueType(_typeHandle) || RuntimeAugments.IsHiddenSealed(_typeHandle))
                    attributes |= TypeAttributes.Sealed;
                if (RuntimeAugments.IsHiddenAbstract(_typeHandle))
                    attributes |= TypeAttributes.Abstract;
                return attributes;
            }
        }

        public sealed override int GetHashCode() => _typeHandle.GetHashCode();

        internal sealed override RuntimeTypeInfo InternalDeclaringType => null;

        internal sealed override string InternalFullNameOfAssembly => throw CreateBlockedException();

        internal sealed override RuntimeTypeHandle InternalTypeHandleIfAvailable => _typeHandle;
    }
}
