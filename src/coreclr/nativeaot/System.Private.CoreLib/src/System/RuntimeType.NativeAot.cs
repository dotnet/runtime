// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Reflection;
using System.Reflection.Runtime.TypeInfos;
using System.Runtime;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;

using Internal.Metadata.NativeFormat;
using Internal.Reflection.Augments;
using Internal.Reflection.Core.Execution;
using Internal.Runtime;

using Debug = System.Diagnostics.Debug;

namespace System
{
    internal sealed partial class RuntimeType : TypeInfo, ICloneable
    {
        private unsafe MethodTable* _pUnderlyingEEType;
        private IntPtr _runtimeTypeInfoHandle;

        internal unsafe RuntimeType(MethodTable* pEEType)
        {
            // SAFETY: To be audited
            unsafe
            {
                _pUnderlyingEEType = pEEType;
            }
        }

        internal RuntimeType(RuntimeTypeInfo runtimeTypeInfo)
        {
            // This needs to be a strong handle to prevent the type from being collected and re-created that would end up leaking the handle.
            _runtimeTypeInfoHandle = GCHandle.AllocHandle(runtimeTypeInfo, GCHandleType.Normal);
        }

        internal unsafe void DangerousSetUnderlyingEEType(MethodTable* pEEType)
        {
            // SAFETY: To be audited
            unsafe
            {
                Debug.Assert(_pUnderlyingEEType == null);
                _pUnderlyingEEType = pEEType;
            }
        }

        internal void Free()
        {
            // SAFETY: To be audited
            unsafe
            {
                GCHandle.FreeHandle(_runtimeTypeInfoHandle);
            }
        }

        internal unsafe MethodTable* ToMethodTableMayBeNull()
        {
            // SAFETY: To be audited
            unsafe
            {
                return _pUnderlyingEEType;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal RuntimeTypeInfo GetRuntimeTypeInfo()
        {
            IntPtr handle = _runtimeTypeInfoHandle;
            if (handle != default)
            {
                object? runtimeTypeInfo;
                // SAFETY: To be audited
                unsafe
                {
                    runtimeTypeInfo = GCHandle.GetTarget(handle);
                }
                if (runtimeTypeInfo != null)
                {
                    return Unsafe.As<RuntimeTypeInfo>(runtimeTypeInfo);
                }
            }
            return InitializeRuntimeTypeInfoHandle();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private RuntimeTypeInfo InitializeRuntimeTypeInfoHandle()
        {
            RuntimeTypeInfo runtimeTypeInfo;
            // SAFETY: To be audited
            unsafe
            {
                runtimeTypeInfo = ExecutionDomain.GetRuntimeTypeInfo(_pUnderlyingEEType);
            }

            // We assume that the RuntimeTypeInfo unifiers pick a winner when multiple threads
            // race to create RuntimeTypeInfo.

            IntPtr handle = _runtimeTypeInfoHandle;
            if (handle == default)
            {
                IntPtr tempHandle = GCHandle.AllocHandle(runtimeTypeInfo, GCHandleType.Weak);
                if (Interlocked.CompareExchange(ref _runtimeTypeInfoHandle, tempHandle, default) != default)
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        GCHandle.FreeHandle(tempHandle);
                    }
                }
            }
            else
            {
                // SAFETY: To be audited
                unsafe
                {
                    GCHandle.SetTarget(handle, runtimeTypeInfo);
                }
            }

            return runtimeTypeInfo;
        }

        public override string? GetEnumName(object value)
        {
            ArgumentNullException.ThrowIfNull(value);

            ulong rawValue;
            if (!Enum.TryGetUnboxedValueOfEnumOrInteger(value, out rawValue))
                throw new ArgumentException(SR.Arg_MustBeEnumBaseTypeOrEnum, nameof(value));

            // For desktop compatibility, do not bounce an incoming integer that's the wrong size.
            // Do a value-preserving cast of both it and the enum values and do a 64-bit compare.

            if (!IsActualEnum)
                throw new ArgumentException(SR.Arg_MustBeEnum, "enumType");

            return Enum.GetName(this, rawValue);
        }

        public override string[] GetEnumNames()
        {
            if (!IsActualEnum)
                throw new ArgumentException(SR.Arg_MustBeEnum, "enumType");

            string[] ret = Enum.GetNamesNoCopy(this);

            // Make a copy since we can't hand out the same array since users can modify them
            return new ReadOnlySpan<string>(ret).ToArray();
        }

        public override Type GetEnumUnderlyingType()
        {
            if (!IsActualEnum)
                throw new ArgumentException(SR.Arg_MustBeEnum, "enumType");

            return Enum.InternalGetUnderlyingType(this);
        }

        public override Type? GetNullableUnderlyingType()
        {
            MethodTable* pEEType;
            // SAFETY: To be audited
            unsafe
            {
                pEEType = _pUnderlyingEEType;
            }
            if (pEEType != null)
            {
                // SAFETY: To be audited
                unsafe
                {
                    if (!pEEType->IsNullable)
                        return null;
                }
                // SAFETY: To be audited
                unsafe
                {
                    if (!pEEType->IsGenericTypeDefinition)
                        return GetTypeFromMethodTable(pEEType->NullableType);
                }
            }
            return GetRuntimeTypeInfo().GetNullableUnderlyingType();
        }

        public override bool IsEnumDefined(object value)
        {
            ArgumentNullException.ThrowIfNull(value);

            if (!IsActualEnum)
                throw new ArgumentException(SR.Arg_MustBeEnum, "enumType");

            if (value is string valueAsString)
            {
                EnumInfo enumInfo = Enum.GetEnumInfo(this);
                foreach (string name in enumInfo.Names)
                {
                    if (valueAsString == name)
                        return true;
                }
                return false;
            }
            else
            {
                ulong rawValue;
                if (!Enum.TryGetUnboxedValueOfEnumOrInteger(value, out rawValue))
                {
                    if (Type.IsIntegerType(value.GetType()))
                        throw new ArgumentException(SR.Format(SR.Arg_EnumUnderlyingTypeAndObjectMustBeSameType, value.GetType(), Enum.InternalGetUnderlyingType(this)));
                    else
                        throw new InvalidOperationException(SR.InvalidOperation_UnknownEnumType);
                }

                if (value is Enum)
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        if (value.GetMethodTable() != this.ToMethodTableMayBeNull())
                            throw new ArgumentException(SR.Format(SR.Arg_EnumAndObjectMustBeSameType, value.GetType(), this));
                    }
                }
                else
                {
                    Type underlyingType = Enum.InternalGetUnderlyingType(this);
                    // SAFETY: To be audited
                    unsafe
                    {
                        if (!(underlyingType.TypeHandle.ToMethodTable() == value.GetMethodTable()))
                            throw new ArgumentException(SR.Format(SR.Arg_EnumUnderlyingTypeAndObjectMustBeSameType, value.GetType(), underlyingType));
                    }
                }

                return Enum.GetName(this, rawValue) != null;
            }
        }

        [RequiresDynamicCode("It might not be possible to create an array of the enum type at runtime. Use the GetValues<TEnum> overload instead.")]
        public override Array GetEnumValues()
        {
            if (!IsActualEnum)
                throw new ArgumentException(SR.Arg_MustBeEnum, "enumType");

            Array values = Enum.GetValuesAsUnderlyingTypeNoCopy(this);
            int count = values.Length;

            // Without universal shared generics, chances are slim that we'll have the appropriate
            // array type available. Offer an escape hatch that avoids a missing metadata exception
            // at the cost of a small appcompat risk.
            Array result = AppContext.TryGetSwitch("Switch.System.Enum.RelaxedGetValues", out bool isRelaxed) && isRelaxed ?
                Array.CreateInstance(Enum.InternalGetUnderlyingType(this), count) :
                Array.CreateInstance(this, count);

            Array.Copy(values, result, values.Length);
            return result;
        }

        public override Array GetEnumValuesAsUnderlyingType()
        {
            if (!IsActualEnum)
                throw new ArgumentException(SR.Arg_MustBeEnum, "enumType");

            return Enum.GetValuesAsUnderlyingType(this);
        }

        public override int GetHashCode()
        {
            MethodTable* pEEType;
            // SAFETY: To be audited
            unsafe
            {
                pEEType = _pUnderlyingEEType;
            }
            if (pEEType != null)
            {
                // Fibonacci hashing moves the entropy in aligned handles into the high bits.
#if TARGET_64BIT
                return (int)(((ulong)(nuint)pEEType * 0x9E3779B97F4A7C15UL) >> 32);
#else
                uint hash = (uint)(nuint)pEEType * 0x9E3779B9U;
                return (int)(hash ^ (hash >> 16));
#endif
            }
            return RuntimeHelpers.GetHashCode(this);
        }

        public override RuntimeTypeHandle TypeHandle
        {
            get
            {
                MethodTable* pEEType;
                // SAFETY: To be audited
                unsafe
                {
                    pEEType = _pUnderlyingEEType;
                }
                if (pEEType != null)
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        return new RuntimeTypeHandle(pEEType);
                    }
                }
                return GetRuntimeTypeInfo().TypeHandle;
            }
        }

        internal bool IsActualInterface
        {
            get
            {
                MethodTable* pEEType;
                // SAFETY: To be audited
                unsafe
                {
                    pEEType = _pUnderlyingEEType;
                }
                if (pEEType != null)
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        return pEEType->IsInterface;
                    }
                }
                return GetRuntimeTypeInfo().IsInterface;
            }
        }

        protected override bool IsValueTypeImpl()
        {
            MethodTable* pEEType;
            // SAFETY: To be audited
            unsafe
            {
                pEEType = _pUnderlyingEEType;
            }
            if (pEEType != null)
            {
                // SAFETY: To be audited
                unsafe
                {
                    return pEEType->IsValueType;
                }
            }
            return GetRuntimeTypeInfo().IsValueType;
        }

        internal bool IsActualValueType
        {
            get
            {
                MethodTable* pEEType;
                // SAFETY: To be audited
                unsafe
                {
                    pEEType = _pUnderlyingEEType;
                }
                if (pEEType != null)
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        return pEEType->IsValueType;
                    }
                }
                return GetRuntimeTypeInfo().IsActualValueType;
            }
        }

        public override bool IsEnum
        {
            get
            {
                MethodTable* pEEType;
                // SAFETY: To be audited
                unsafe
                {
                    pEEType = _pUnderlyingEEType;
                }
                if (pEEType != null)
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        return pEEType->IsEnum;
                    }
                }
                return GetRuntimeTypeInfo().IsEnum;
            }
        }

        internal bool IsActualEnum
        {
            get
            {
                MethodTable* pEEType;
                // SAFETY: To be audited
                unsafe
                {
                    pEEType = _pUnderlyingEEType;
                }
                if (pEEType != null)
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        return pEEType->IsEnum;
                    }
                }
                return GetRuntimeTypeInfo().IsActualEnum;
            }
        }

        protected override bool IsArrayImpl()
        {
            MethodTable* pEEType;
            // SAFETY: To be audited
            unsafe
            {
                pEEType = _pUnderlyingEEType;
            }
            if (pEEType != null)
            {
                // SAFETY: To be audited
                unsafe
                {
                    return pEEType->IsArray;
                }
            }
            return GetRuntimeTypeInfo().IsArray;
        }

        protected override bool IsByRefImpl()
        {
            MethodTable* pEEType;
            // SAFETY: To be audited
            unsafe
            {
                pEEType = _pUnderlyingEEType;
            }
            if (pEEType != null)
            {
                // SAFETY: To be audited
                unsafe
                {
                    return pEEType->IsByRef;
                }
            }
            return GetRuntimeTypeInfo().IsByRef;
        }

        protected override bool IsPointerImpl()
        {
            MethodTable* pEEType;
            // SAFETY: To be audited
            unsafe
            {
                pEEType = _pUnderlyingEEType;
            }
            if (pEEType != null)
            {
                // SAFETY: To be audited
                unsafe
                {
                    return pEEType->IsPointer;
                }
            }
            return GetRuntimeTypeInfo().IsPointer;
        }

        protected override bool HasElementTypeImpl()
        {
            MethodTable* pEEType;
            // SAFETY: To be audited
            unsafe
            {
                pEEType = _pUnderlyingEEType;
            }
            if (pEEType != null)
            {
                // SAFETY: To be audited
                unsafe
                {
                    return pEEType->IsParameterizedType;
                }
            }
            return GetRuntimeTypeInfo().HasElementType;
        }

        public override Type? GetElementType()
        {
            MethodTable* pEEType;
            // SAFETY: To be audited
            unsafe
            {
                pEEType = _pUnderlyingEEType;
            }
            if (pEEType != null)
            {
                // SAFETY: To be audited
                unsafe
                {
                    return pEEType->IsParameterizedType ? GetTypeFromMethodTable(pEEType->RelatedParameterType) : null;
                }
            }
            return GetRuntimeTypeInfo().GetElementType();
        }

        public override int GetArrayRank()
        {
            MethodTable* pEEType;
            // SAFETY: To be audited
            unsafe
            {
                pEEType = _pUnderlyingEEType;
            }
            if (pEEType != null)
            {
                // SAFETY: To be audited
                unsafe
                {
                    return pEEType->IsArray ? pEEType->ArrayRank : throw new ArgumentException(SR.Argument_HasToBeArrayClass);
                }
            }
            return GetRuntimeTypeInfo().GetArrayRank();
        }

        public override Type? BaseType
        {
            get
            {
                MethodTable* pEEType;
                // SAFETY: To be audited
                unsafe
                {
                    pEEType = _pUnderlyingEEType;
                }
                if (pEEType != null)
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        if (pEEType->IsCanonical)
                        {
                            MethodTable* pBaseType = pEEType->NonArrayBaseType;
                            return (pBaseType != null) ? GetTypeFromMethodTable(pBaseType) : null;
                        }
                    }

                    // SAFETY: To be audited
                    unsafe
                    {
                        if (pEEType->IsArray)
                        {
                            return typeof(Array);
                        }
                    }

                    // SAFETY: To be audited
                    unsafe
                    {
                        if (!pEEType->IsGenericTypeDefinition)
                        {
                            return null;
                        }
                    }
                }

                return GetRuntimeTypeInfo().BaseType;
            }
        }

        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.Interfaces)]
        public override Type[] GetInterfaces()
        {
            MethodTable* pEEType;
            // SAFETY: To be audited
            unsafe
            {
                pEEType = _pUnderlyingEEType;
            }
            // SAFETY: To be audited
            unsafe
            {
                if (pEEType != null && !pEEType->IsGenericTypeDefinition)
                {
                    int count = pEEType->NumInterfaces;
                    if (count == 0)
                        return [];

                    Type[] result = new Type[count];
                    for (int i = 0; i < result.Length; i++)
                    {
                        result[i] = GetTypeFromMethodTable(pEEType->InterfaceMap[i]);
                    }
                    return result;
                }
            }

            return GetRuntimeTypeInfo().GetInterfaces();
        }

        public override Type[] GetInterfacesWithSameMetadataDefinitionAs(Type interfaceType)
        {
            ArgumentNullException.ThrowIfNull(interfaceType);

            // The interfaces of a runtime type are runtime types, so an interfaceType that isn't a RuntimeType never matches.
            if (interfaceType is not RuntimeType runtimeInterfaceType)
            {
                return EmptyTypes;
            }

            MethodTable* pEEType;
            MethodTable* pInterfaceEEType;
            // SAFETY: To be audited
            unsafe
            {
                pEEType = _pUnderlyingEEType;
                pInterfaceEEType = runtimeInterfaceType._pUnderlyingEEType;
            }
            // SAFETY: To be audited
            unsafe
            {
                if (pEEType == null || pEEType->IsGenericTypeDefinition || pInterfaceEEType == null)
                {
                    return base.GetInterfacesWithSameMetadataDefinitionAs(interfaceType);
                }
            }

            // Any instantiation of a generic interface matches the same interfaces as its generic type definition.
            // SAFETY: To be audited
            unsafe
            {
                if (pInterfaceEEType->IsGeneric)
                {
                    pInterfaceEEType = pInterfaceEEType->GenericDefinition;
                }
            }

            // Compare MethodTables directly and only create Type objects for the matches.
            // Usually a single interface matches, which ListBuilder handles without allocating backing storage.
            ListBuilder<Type> matches = default;
            int count;
            // SAFETY: To be audited
            unsafe
            {
                count = pEEType->NumInterfaces;
            }
            for (int i = 0; i < count; i++)
            {
                // SAFETY: To be audited
                unsafe
                {
                    MethodTable* pImplementedInterface = pEEType->InterfaceMap[i];
                    if ((pImplementedInterface->IsGeneric ? pImplementedInterface->GenericDefinition : pImplementedInterface) == pInterfaceEEType)
                    {
                        matches.Add(GetTypeFromMethodTable(pImplementedInterface));
                    }
                }
            }

            return matches.ToArray();
        }

        public override bool IsTypeDefinition
        {
            get
            {
                MethodTable* pEEType;
                // SAFETY: To be audited
                unsafe
                {
                    pEEType = _pUnderlyingEEType;
                }
                if (pEEType != null)
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        return (pEEType->IsCanonical && !pEEType->IsGeneric) || pEEType->IsGenericTypeDefinition;
                    }
                }
                return GetRuntimeTypeInfo().IsTypeDefinition;
            }
        }

        public override bool IsGenericType
        {
            get
            {
                MethodTable* pEEType;
                // SAFETY: To be audited
                unsafe
                {
                    pEEType = _pUnderlyingEEType;
                }
                if (pEEType != null)
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        return pEEType->IsGeneric || pEEType->IsGenericTypeDefinition;
                    }
                }
                return GetRuntimeTypeInfo().IsGenericType;
            }
        }

        public override bool IsGenericTypeDefinition
        {
            get
            {
                MethodTable* pEEType;
                // SAFETY: To be audited
                unsafe
                {
                    pEEType = _pUnderlyingEEType;
                }
                if (pEEType != null)
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        return pEEType->IsGenericTypeDefinition;
                    }
                }
                return GetRuntimeTypeInfo().IsGenericTypeDefinition;
            }
        }

        public override bool IsConstructedGenericType
        {
            get
            {
                MethodTable* pEEType;
                // SAFETY: To be audited
                unsafe
                {
                    pEEType = _pUnderlyingEEType;
                }
                if (pEEType != null)
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        return pEEType->IsGeneric;
                    }
                }
                return GetRuntimeTypeInfo().IsConstructedGenericType;
            }
        }

        public override Type GetGenericTypeDefinition()
        {
            MethodTable* pEEType;
            // SAFETY: To be audited
            unsafe
            {
                pEEType = _pUnderlyingEEType;
            }
            if (pEEType != null)
            {
                // SAFETY: To be audited
                unsafe
                {
                    return pEEType->IsGeneric ? GetTypeFromMethodTable(pEEType->GenericDefinition) :
                        pEEType->IsGenericTypeDefinition ? this :
                            throw new InvalidOperationException(SR.InvalidOperation_NotGenericType);
                }
            }
            return GetRuntimeTypeInfo().GetGenericTypeDefinition();
        }

        public override Type[] GenericTypeArguments
        {
            get
            {
                MethodTable* pEEType;
                // SAFETY: To be audited
                unsafe
                {
                    pEEType = _pUnderlyingEEType;
                }
                if (pEEType != null)
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        if (!pEEType->IsGeneric)
                            return [];
                    }

                    MethodTableList genericArguments;

                    Type[] result;
                    // SAFETY: To be audited
                    unsafe
                    {
                        genericArguments = pEEType->GenericArguments;
                        result = new Type[pEEType->GenericArity];
                    }
                    for (int i = 0; i < result.Length; i++)
                    {
                        // SAFETY: To be audited
                        unsafe
                        {
                            result[i] = GetTypeFromMethodTable(genericArguments[i]);
                        }
                    }
                    return result;
                }

                return GetRuntimeTypeInfo().GenericTypeArguments;
            }
        }

        public override Type[] GetGenericArguments()
        {
            if (IsConstructedGenericType)
                return GenericTypeArguments;
            if (IsGenericTypeDefinition)
                return GenericTypeParameters;
            return [];
        }

        public override bool IsGenericParameter
        {
            get
            {
                // SAFETY: To be audited
                unsafe
                {
                    if (_pUnderlyingEEType != null)
                        return false;
                }
                return GetRuntimeTypeInfo().IsGenericParameter;
            }
        }

        public override bool IsGenericTypeParameter
        {
            get
            {
                // SAFETY: To be audited
                unsafe
                {
                    if (_pUnderlyingEEType != null)
                        return false;
                }
                return GetRuntimeTypeInfo().IsGenericTypeParameter;
            }
        }

        public override bool IsGenericMethodParameter
        {
            get
            {
                // SAFETY: To be audited
                unsafe
                {
                    if (_pUnderlyingEEType != null)
                        return false;
                }
                return GetRuntimeTypeInfo().IsGenericMethodParameter;
            }
        }

        public override bool ContainsGenericParameters
        {
            get
            {
                MethodTable* pEEType;
                // SAFETY: To be audited
                unsafe
                {
                    pEEType = _pUnderlyingEEType;
                }
                if (pEEType != null)
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        return pEEType->IsGenericTypeDefinition;
                    }
                }
                return GetRuntimeTypeInfo().ContainsGenericParameters;
            }
        }

        protected override bool IsPrimitiveImpl()
        {
            MethodTable* pEEType;
            // SAFETY: To be audited
            unsafe
            {
                pEEType = _pUnderlyingEEType;
            }
            if (pEEType != null)
            {
                // SAFETY: To be audited
                unsafe
                {
                    return pEEType->IsActualPrimitive;
                }
            }
            return GetRuntimeTypeInfo().IsPrimitive;
        }

        public override bool IsSZArray
        {
            get
            {
                MethodTable* pEEType;
                // SAFETY: To be audited
                unsafe
                {
                    pEEType = _pUnderlyingEEType;
                }
                if (pEEType != null)
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        return pEEType->ElementType == EETypeElementType.SzArray;
                    }
                }
                return GetRuntimeTypeInfo().IsSZArray;
            }
        }

        public override bool IsVariableBoundArray
        {
            get
            {
                MethodTable* pEEType;
                // SAFETY: To be audited
                unsafe
                {
                    pEEType = _pUnderlyingEEType;
                }
                if (pEEType != null)
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        return pEEType->ElementType == EETypeElementType.Array;
                    }
                }
                return GetRuntimeTypeInfo().IsVariableBoundArray;
            }
        }

        public override bool IsByRefLike
        {
            get
            {
                MethodTable* pEEType;
                // SAFETY: To be audited
                unsafe
                {
                    pEEType = _pUnderlyingEEType;
                }
                if (pEEType != null)
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        return pEEType->IsByRefLike;
                    }
                }
                return GetRuntimeTypeInfo().IsByRefLike;
            }
        }

        public override bool IsFunctionPointer
        {
            get
            {
                MethodTable* pEEType;
                // SAFETY: To be audited
                unsafe
                {
                    pEEType = _pUnderlyingEEType;
                }
                if (pEEType != null)
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        return pEEType->IsFunctionPointer;
                    }
                }
                return GetRuntimeTypeInfo().IsFunctionPointer;
            }
        }

        public override bool IsUnmanagedFunctionPointer
        {
            get
            {
                MethodTable* pEEType;
                // SAFETY: To be audited
                unsafe
                {
                    pEEType = _pUnderlyingEEType;
                }
                if (pEEType != null)
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        return pEEType->IsFunctionPointer && pEEType->IsUnmanagedFunctionPointer;
                    }
                }
                return GetRuntimeTypeInfo().IsUnmanagedFunctionPointer;
            }
        }

        public override Type[] GetFunctionPointerParameterTypes()
        {
            MethodTable* pEEType;
            // SAFETY: To be audited
            unsafe
            {
                pEEType = _pUnderlyingEEType;
            }
            if (pEEType != null)
            {
                // SAFETY: To be audited
                unsafe
                {
                    if (!pEEType->IsFunctionPointer)
                        throw new InvalidOperationException(SR.InvalidOperation_NotFunctionPointer);
                }

                uint count;

                MethodTableList parameterTypes;
                // SAFETY: To be audited
                unsafe
                {
                    count = pEEType->NumFunctionPointerParameters;
                    if (count == 0)
                        return [];
                    parameterTypes = pEEType->FunctionPointerParameters;
                }

                Type[] result = new Type[count];
                for (int i = 0; i < result.Length; i++)
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        result[i] = GetTypeFromMethodTable(parameterTypes[i]);
                    }
                }
                return result;
            }

            return GetRuntimeTypeInfo().GetFunctionPointerParameterTypes();
        }

        public override Type GetFunctionPointerReturnType()
        {
            MethodTable* pEEType;
            // SAFETY: To be audited
            unsafe
            {
                pEEType = _pUnderlyingEEType;
            }
            if (pEEType != null)
            {
                // SAFETY: To be audited
                unsafe
                {
                    if (!pEEType->IsFunctionPointer)
                        throw new InvalidOperationException(SR.InvalidOperation_NotFunctionPointer);
                }

                // SAFETY: To be audited
                unsafe
                {
                    return GetTypeFromMethodTable(pEEType->FunctionPointerReturnType);
                }
            }

            return GetRuntimeTypeInfo().GetFunctionPointerReturnType();
        }

        public override bool IsAssignableFrom([NotNullWhen(true)] Type? c)
        {
            if (c == null)
                return false;

            if (object.ReferenceEquals(c, this))
                return true;

            if (c.UnderlyingSystemType is not RuntimeType fromRuntimeType)
                return false;  // Desktop compat: If typeInfo is null, or implemented by a different Reflection implementation, return "false."

            // SAFETY: To be audited
            unsafe
            {
                if (fromRuntimeType._pUnderlyingEEType != null && _pUnderlyingEEType != null)
                {
                    // If both types have type handles, let MRT handle this. It's not dependent on metadata.
                    if (RuntimeImports.AreTypesAssignable(fromRuntimeType._pUnderlyingEEType, _pUnderlyingEEType))
                        return true;

                    // Runtime IsAssignableFrom does not handle casts from generic type definitions: always returns false. For those, we fall through to the
                    // managed implementation. For everyone else, return "false".
                    //
                    // Runtime IsAssignableFrom does not handle pointer -> UIntPtr cast.
                    if (!fromRuntimeType._pUnderlyingEEType->IsGenericTypeDefinition || fromRuntimeType._pUnderlyingEEType->IsPointer)
                        return false;
                }
            }

            // If we got here, the types are open, or reduced away, or otherwise lacking in type handles. Perform the IsAssignability check using metadata.
            return GetRuntimeTypeInfo().IsAssignableFrom(fromRuntimeType);
        }

        public override bool IsInstanceOfType([NotNullWhen(true)] object? o)
        {
            MethodTable* pEEType;
            // SAFETY: To be audited
            unsafe
            {
                pEEType = _pUnderlyingEEType;
            }
            // SAFETY: To be audited
            unsafe
            {
                if (pEEType == null || pEEType->IsGenericTypeDefinition)
                    return false;
            }
            // SAFETY: To be audited
            unsafe
            {
                if (pEEType->IsNullable)
                    pEEType = pEEType->NullableType;
                return TypeCast.IsInstanceOfAny(pEEType, o) != null;
            }
        }

        //
        // Methods that do not directly depend on _pUnderlyingEEType
        //

        public override string ToString()
        {
            return GetRuntimeTypeInfo().ToString();
        }

        public override bool Equals(object? obj) => ReferenceEquals(obj, this);

        object ICloneable.Clone() => this;

        public override bool IsAssignableFrom([NotNullWhen(true)] TypeInfo? typeInfo)
            => typeInfo != null && IsAssignableFrom(typeInfo.AsType());

        public override bool IsSecurityCritical => true;
        public override bool IsSecuritySafeCritical => false;
        public override bool IsSecurityTransparent => false;

        public override Type UnderlyingSystemType => this;

        public override bool IsCollectible => false;

        public override MemberTypes MemberType => GetRuntimeTypeInfo().MemberType;

        public override int MetadataToken => GetRuntimeTypeInfo().MetadataToken;

        public override Type? DeclaringType => GetRuntimeTypeInfo().DeclaringType;
        public override Type? ReflectedType => DeclaringType;

        public override MethodBase? DeclaringMethod => GetRuntimeTypeInfo().DeclaringMethod;

        public override StructLayoutAttribute StructLayoutAttribute => GetRuntimeTypeInfo().StructLayoutAttribute;

        protected override bool IsCOMObjectImpl() => false;

        protected override TypeCode GetTypeCodeImpl() => ReflectionAugments.GetRuntimeTypeCode(this);

        protected override TypeAttributes GetAttributeFlagsImpl() => GetRuntimeTypeInfo().Attributes;

        public override Type[] GenericTypeParameters
            => GetRuntimeTypeInfo().GenericTypeParameters;

        public override int GenericParameterPosition
            => GetRuntimeTypeInfo().GenericParameterPosition;
        public override GenericParameterAttributes GenericParameterAttributes
            => GetRuntimeTypeInfo().GenericParameterAttributes;
        public override Type[] GetGenericParameterConstraints()
            => GetRuntimeTypeInfo().GetGenericParameterConstraints();

        public override Type[] GetFunctionPointerCallingConventions()
        {
            if (!IsFunctionPointer)
                throw new InvalidOperationException(SR.InvalidOperation_NotFunctionPointer);

            // Requires a modified type to return the modifiers.
            return [];
        }

        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.NonPublicConstructors)]
        protected override ConstructorInfo? GetConstructorImpl(BindingFlags bindingAttr, Binder? binder, CallingConventions callConvention, Type[] types, ParameterModifier[]? modifiers)
            => GetRuntimeTypeInfo().GetConstructorImpl(bindingAttr, binder, callConvention, types, modifiers);

        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors | DynamicallyAccessedMemberTypes.NonPublicConstructors)]
        public override ConstructorInfo[] GetConstructors(BindingFlags bindingAttr)
            => GetRuntimeTypeInfo().GetConstructors(bindingAttr);

        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicEvents | DynamicallyAccessedMemberTypes.NonPublicEvents)]
        public override EventInfo? GetEvent(string name, BindingFlags bindingAttr)
            => GetRuntimeTypeInfo().GetEvent(name, bindingAttr);

        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicEvents | DynamicallyAccessedMemberTypes.NonPublicEvents)]
        public override EventInfo[] GetEvents(BindingFlags bindingAttr)
            => GetRuntimeTypeInfo().GetEvents(bindingAttr);

        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicFields | DynamicallyAccessedMemberTypes.NonPublicFields)]
        public override FieldInfo? GetField(string name, BindingFlags bindingAttr)
            => GetRuntimeTypeInfo().GetField(name, bindingAttr);

        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicFields | DynamicallyAccessedMemberTypes.NonPublicFields)]
        public override FieldInfo[] GetFields(BindingFlags bindingAttr)
            => GetRuntimeTypeInfo().GetFields(bindingAttr);

        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicMethods | DynamicallyAccessedMemberTypes.NonPublicMethods)]
        protected override MethodInfo? GetMethodImpl(string name, BindingFlags bindingAttr, Binder? binder, CallingConventions callConvention, Type[]? types, ParameterModifier[]? modifiers)
            => GetRuntimeTypeInfo().GetMethodImpl(name, RuntimeTypeInfo.GenericParameterCountAny, bindingAttr, binder, callConvention, types, modifiers);

        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicMethods | DynamicallyAccessedMemberTypes.NonPublicMethods)]
        protected override MethodInfo? GetMethodImpl(string name, int genericParameterCount, BindingFlags bindingAttr, Binder? binder, CallingConventions callConvention, Type[]? types, ParameterModifier[]? modifiers)
            => GetRuntimeTypeInfo().GetMethodImpl(name, genericParameterCount, bindingAttr, binder, callConvention, types, modifiers);

        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicMethods | DynamicallyAccessedMemberTypes.NonPublicMethods)]
        public override MethodInfo[] GetMethods(BindingFlags bindingAttr)
            => GetRuntimeTypeInfo().GetMethods(bindingAttr);

        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicNestedTypes | DynamicallyAccessedMemberTypes.NonPublicNestedTypes)]
        public override Type? GetNestedType(string name, BindingFlags bindingAttr)
            => GetRuntimeTypeInfo().GetNestedType(name, bindingAttr);

        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicNestedTypes | DynamicallyAccessedMemberTypes.NonPublicNestedTypes)]
        public override Type[] GetNestedTypes(BindingFlags bindingAttr)
            => GetRuntimeTypeInfo().GetNestedTypes(bindingAttr);

        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.NonPublicProperties)]
        protected override PropertyInfo? GetPropertyImpl(string name, BindingFlags bindingAttr, Binder? binder, Type? returnType, Type[]? types, ParameterModifier[]? modifiers)
            => GetRuntimeTypeInfo().GetPropertyImpl(name, bindingAttr, binder, returnType, types, modifiers);

        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.NonPublicProperties)]
        public override PropertyInfo[] GetProperties(BindingFlags bindingAttr)
            => GetRuntimeTypeInfo().GetProperties(bindingAttr);

        [DynamicallyAccessedMembers(GetAllMembers)]
        public override MemberInfo[] GetMember(string name, BindingFlags bindingAttr)
            => GetRuntimeTypeInfo().GetMember(name, bindingAttr);

        [DynamicallyAccessedMembers(GetAllMembers)]
        public override MemberInfo[] GetMember(string name, MemberTypes type, BindingFlags bindingAttr)
            => GetRuntimeTypeInfo().GetMember(name, type, bindingAttr);

        [DynamicallyAccessedMembers(GetAllMembers)]
        public override MemberInfo[] GetMembers(BindingFlags bindingAttr)
            => GetRuntimeTypeInfo().GetMembers(bindingAttr);

        public override MemberInfo GetMemberWithSameMetadataDefinitionAs(MemberInfo member)
            => GetRuntimeTypeInfo().GetMemberWithSameMetadataDefinitionAs(member);

        [DynamicallyAccessedMembers(InvokeMemberMembers)]
        public override object? InvokeMember(string name, BindingFlags invokeAttr, Binder? binder, object? target, object?[]? args, ParameterModifier[]? modifiers, CultureInfo? culture, string[]? namedParameters)
            => GetRuntimeTypeInfo().InvokeMember(name, invokeAttr, binder, target, args, modifiers, culture, namedParameters);

        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.Interfaces)]
        [return: DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.Interfaces)]
        public override Type? GetInterface(string name, bool ignoreCase)
            => GetRuntimeTypeInfo().GetInterface(name, ignoreCase);

        public override InterfaceMapping GetInterfaceMap([DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicMethods | DynamicallyAccessedMemberTypes.NonPublicMethods)] Type interfaceType)
            => GetRuntimeTypeInfo().GetInterfaceMap(interfaceType);

        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicFields
            | DynamicallyAccessedMemberTypes.PublicMethods
            | DynamicallyAccessedMemberTypes.PublicEvents
            | DynamicallyAccessedMemberTypes.PublicProperties
            | DynamicallyAccessedMemberTypes.PublicConstructors
            | DynamicallyAccessedMemberTypes.PublicNestedTypes)]
        public override MemberInfo[] GetDefaultMembers()
            => GetRuntimeTypeInfo().GetDefaultMembers();

        public override bool IsDefined(Type attributeType, bool inherit)
        {
            ArgumentNullException.ThrowIfNull(attributeType);

            if (attributeType.UnderlyingSystemType is not RuntimeType attributeRuntimeType)
                throw new ArgumentException(SR.Arg_MustBeType, nameof(attributeType));

            return RuntimeCustomAttribute.IsDefined(this, attributeRuntimeType, inherit);
        }

        public override object[] GetCustomAttributes(bool inherit)
        {
            return RuntimeCustomAttribute.GetCustomAttributes(this, (RuntimeType)typeof(object), inherit);
        }

        public override object[] GetCustomAttributes(Type attributeType, bool inherit)
        {
            ArgumentNullException.ThrowIfNull(attributeType);

            if (attributeType.UnderlyingSystemType is not RuntimeType attributeRuntimeType)
                throw new ArgumentException(SR.Arg_MustBeType, nameof(attributeType));

            return RuntimeCustomAttribute.GetCustomAttributes(this, attributeRuntimeType, inherit);
        }

        public override IList<CustomAttributeData> GetCustomAttributesData()
        {
            return RuntimeCustomAttributeData.GetCustomAttributesInternal(this);
        }

        internal MetadataReader? GetMetadataReader() => GetRuntimeTypeInfo().GetMetadataReader();

        internal CustomAttributeHandleCollection GetCustomAttributeHandles() => GetRuntimeTypeInfo().GetCustomAttributeHandles();

        public override string Name
        {
            get
            {
                return GetRuntimeTypeInfo().Name;
            }
        }

        public override string? Namespace
        {
            get
            {
                return GetRuntimeTypeInfo().Namespace;
            }
        }

        public override string? AssemblyQualifiedName => GetRuntimeTypeInfo().AssemblyQualifiedName;

        public override string? FullName => GetRuntimeTypeInfo().FullName;

        public override Assembly Assembly
        {
            get
            {
                return GetRuntimeTypeInfo().Assembly;
            }
        }

        public override Module Module => GetRuntimeTypeInfo().Module;

        public override Guid GUID => GetRuntimeTypeInfo().GUID;

        public override bool HasSameMetadataDefinitionAs(MemberInfo other) => GetRuntimeTypeInfo().HasSameMetadataDefinitionAs(other);

        public override Type MakePointerType()
            => GetRuntimeTypeInfo().MakePointerType();

        public override Type MakeByRefType()
            => GetRuntimeTypeInfo().MakeByRefType();

        [RequiresDynamicCode("The code for an array of the specified type might not be available.")]
        public override Type MakeArrayType()
            => GetRuntimeTypeInfo().MakeArrayType();

        [RequiresDynamicCode("The code for an array of the specified type might not be available.")]
        public override Type MakeArrayType(int rank)
            => GetRuntimeTypeInfo().MakeArrayType(rank);

        public override Type MakeFunctionPointerType(Type[]? parameterTypes, bool isUnmanaged = false)
            => GetRuntimeTypeInfo().MakeFunctionPointerType(parameterTypes, isUnmanaged);

        [RequiresDynamicCode("The native code for this instantiation might not be available at runtime.")]
        [RequiresUnreferencedCode("If some of the generic arguments are annotated (either with DynamicallyAccessedMembersAttribute, or generic constraints), trimming can't validate that the requirements of those annotations are met.")]
        public override Type MakeGenericType(params Type[] instantiation)
            => GetRuntimeTypeInfo().MakeGenericType(instantiation);
    }
}
