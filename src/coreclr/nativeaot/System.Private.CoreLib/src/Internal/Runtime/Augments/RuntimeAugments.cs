// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

//Internal.Runtime.Augments
//-------------------------------------------------
//  Why does this exist?:
//    Reflection.Execution cannot physically live in System.Private.CoreLib.dll
//    as it has a dependency on System.Reflection.Metadata. Its inherently
//    low-level nature means, however, it is closely tied to System.Private.CoreLib.dll.
//    This contract provides the two-communication between those two .dll's.
//
//
//  Implemented by:
//    System.Private.CoreLib.dll
//
//  Consumed by:
//    Reflection.Execution.dll

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;

using Internal.Reflection.Core.Execution;
using Internal.Runtime.CompilerHelpers;
using Internal.Runtime.CompilerServices;

using ExceptionStringID = Internal.TypeSystem.ExceptionStringID;
using ReflectionPointer = System.Reflection.Pointer;

namespace Internal.Runtime.Augments
{
    public static class RuntimeAugments
    {
        /// <summary>
        /// Callbacks used for metadata-based stack trace resolution.
        /// </summary>
        private static StackTraceMetadataCallbacks s_stackTraceMetadataCallbacks;

        //==============================================================================================
        // One-time initialization.
        //==============================================================================================
        [CLSCompliant(false)]
        public static void InitializeLookups(TypeLoaderCallbacks callbacks)
        {
            s_typeLoaderCallbacks = callbacks;
        }

        [CLSCompliant(false)]
        public static void InitializeStackTraceMetadataSupport(StackTraceMetadataCallbacks callbacks)
        {
            s_stackTraceMetadataCallbacks = callbacks;
        }

        //==============================================================================================
        // Access to the underlying execution engine's object allocation routines.
        //==============================================================================================

        //
        // Helper API to perform the equivalent of a "newobj" for any MethodTable.
        // This is the raw version that does not special case any MethodTable, and should be used with
        // caution for very specific scenarios.
        //
        public static object RawNewObject(RuntimeTypeHandle typeHandle)
        {
            // SAFETY: To be audited
            unsafe
            {
                return RuntimeImports.RhNewObject(typeHandle.ToMethodTable());
            }
        }

        internal static unsafe void EnsureMethodTableSafeToAllocate(MethodTable* mt)
        {
            // We might be dealing with a "necessary" MethodTable (in the ILCompiler terms).
            // This MethodTable is okay for casting, but must not be allocated on the GC heap.
            // SAFETY: To be audited
            unsafe
            {
                Debug.Assert(MethodTable.Of<object>()->NumVtableSlots > 0);
                if (mt->NumVtableSlots == 0)
                {
                    // This is a type without a vtable or GCDesc. We must not allow creating an instance of it
                    throw ReflectionCoreExecution.ExecutionEnvironment.CreateMissingMetadataException(Type.GetTypeFromMethodTable(mt));
                }
                // Paranoid check: not-meant-for-GC-heap types should be reliably identifiable by empty vtable.
                Debug.Assert(!mt->ContainsGCPointers || RuntimeImports.RhGetGCDescSize(mt) != 0);
            }
        }

        //
        // Perform the equivalent of a "newarr" The resulting array is zero-initialized.
        //
        public static Array NewArray(RuntimeTypeHandle typeHandleForArrayType, int count)
        {
            // Don't make the easy mistake of passing in the element MethodTable rather than the "array of element" MethodTable.
            // SAFETY: To be audited
            unsafe
            {
                Debug.Assert(typeHandleForArrayType.ToMethodTable()->IsSzArray);

                MethodTable* mt = typeHandleForArrayType.ToMethodTable();

                EnsureMethodTableSafeToAllocate(mt);

                return RuntimeImports.RhNewArray(mt, count);
            }
        }

        //
        // Perform the equivalent of a "newarr" The resulting array is zero-initialized.
        //
        // Note that invoking NewMultiDimArray on a rank-1 array type is not the same thing as invoking NewArray().
        //
        // As a concession to the fact that we don't actually support non-zero lower bounds, "lowerBounds" accepts "null"
        // to avoid unnecessary array allocations by the caller.
        //
        [UnconditionalSuppressMessage("AotAnalysis", "IL3050:RequiresDynamicCode",
            Justification = "The compiler ensures that if we have a TypeHandle of a Rank-1 MdArray, we also generated the SzArray.")]
        public static Array NewMultiDimArray(RuntimeTypeHandle typeHandleForArrayType, int[] lengths, int[]? lowerBounds)
        {
            Debug.Assert(lengths != null);
            Debug.Assert(lowerBounds == null || lowerBounds.Length == lengths.Length);

            if (lowerBounds != null)
            {
                foreach (int lowerBound in lowerBounds)
                {
                    if (lowerBound != 0)
                        throw new PlatformNotSupportedException(SR.PlatformNotSupported_NonZeroLowerBound);
                }
            }

            if (lengths.Length == 1)
            {
                // We just checked above that all lower bounds are zero. In that case, we should actually allocate
                // a new SzArray instead.
                Type elementType;
                // SAFETY: To be audited
                unsafe
                {
                    elementType = Type.GetTypeFromHandle(new RuntimeTypeHandle(typeHandleForArrayType.ToMethodTable()->RelatedParameterType))!;
                }
                return NewArray(elementType.MakeArrayType().TypeHandle, lengths[0]);
            }

            // Create a local copy of the lengths that cannot be modified by the caller
            int* pImmutableLengths = stackalloc int[lengths.Length];
            for (int i = 0; i < lengths.Length; i++)
            {
                // SAFETY: To be audited
                unsafe
                {
                    pImmutableLengths[i] = lengths[i];
                }
            }

            // SAFETY: To be audited
            unsafe
            {
                return Array.NewMultiDimArray(typeHandleForArrayType.ToMethodTable(), pImmutableLengths, lengths.Length);
            }
        }

        public static void SetArrayValue(Array array, int[] indices, object value)
        {
            MethodTable* elementMT;
            // SAFETY: To be audited
            unsafe
            {
                elementMT = array.ElementMethodTable;

                if (elementMT->IsPointer || elementMT->IsFunctionPointer)
                {
                    Debug.Assert(value.GetMethodTable()->ValueTypeSize == IntPtr.Size);
                    elementMT = value.GetMethodTable();
                }
            }

            // SAFETY: To be audited
            unsafe
            {
                if (elementMT->IsValueType)
                {
                    Debug.Assert(value.GetMethodTable()->IsValueType && elementMT->ValueTypeSize == value.GetMethodTable()->ValueTypeSize);
                    nint flattenedIndex = array.GetFlattenedIndex(indices);
                    ref byte element = ref Unsafe.AddByteOffset(ref MemoryMarshal.GetArrayDataReference(array), (nuint)flattenedIndex * array.ElementSize);
                    RuntimeImports.RhUnbox(value, ref element, elementMT);
                }
                else
                {
                    RuntimeImports.RhCheckArrayStore(array, value);
                    nint flattenedIndex = array.GetFlattenedIndex(indices);
                    ref object element = ref Unsafe.Add(ref Unsafe.As<byte, object>(ref MemoryMarshal.GetArrayDataReference(array)), flattenedIndex);
                    element = value;
                }
            }
        }

        public static IntPtr GetAllocateObjectHelperForType(RuntimeTypeHandle type)
        {
            // SAFETY: To be audited
            unsafe
            {
                return RuntimeImports.RhGetNewObjectHelper(type.ToMethodTable());
            }
        }

        public static IntPtr GetFallbackDefaultConstructor()
        {
            return Activator.GetFallbackDefaultConstructor();
        }

        //
        // Helper to create a delegate on a runtime-supplied type.
        //
        public static Delegate CreateDelegate(RuntimeTypeHandle typeHandleForDelegate, IntPtr ldftnResult, object thisObject, bool isStatic, bool isOpen)
        {
            // SAFETY: To be audited
            unsafe
            {
                return Delegate.CreateDelegate(typeHandleForDelegate.ToMethodTable(), ldftnResult, thisObject, isStatic: isStatic, isOpen: isOpen);
            }
        }

        //
        // Helper to extract the artifact that identifies a reflectable delegate target in the runtime mapping tables.
        //
        public static IntPtr GetDelegateLdFtnResult(Delegate d, out RuntimeTypeHandle typeOfFirstParameterIfInstanceDelegate, out bool isOpenResolver)
        {
            return d.GetDelegateLdFtnResult(out typeOfFirstParameterIfInstanceDelegate, out isOpenResolver);
        }

        // Low level method that returns the loaded modules as array. ReadOnlySpan returning overload
        // cannot be used early during startup.
        public static int GetLoadedModules(TypeManagerHandle[] resultArray)
        {
            return Internal.Runtime.CompilerHelpers.StartupCodeHelpers.GetLoadedModules(resultArray);
        }

        public static ReadOnlySpan<TypeManagerHandle> GetLoadedModules()
        {
            return Internal.Runtime.CompilerHelpers.StartupCodeHelpers.GetLoadedModules();
        }

        public static IntPtr GetOSModuleFromPointer(IntPtr pointerVal)
        {
            // SAFETY: To be audited
            unsafe
            {
                return RuntimeImports.RhGetOSModuleFromPointer(pointerVal);
            }
        }

        public static bool FindBlob(TypeManagerHandle typeManager, int blobId, IntPtr ppbBlob, IntPtr pcbBlob)
        {
            // SAFETY: To be audited
            unsafe
            {
                return RuntimeImports.RhFindBlob(typeManager, (uint)blobId, (byte**)ppbBlob, (uint*)pcbBlob);
            }
        }

        public static IntPtr GetPointerFromTypeHandle(RuntimeTypeHandle typeHandle)
        {
            // SAFETY: To be audited
            unsafe
            {
                return (IntPtr)typeHandle.ToMethodTable();
            }
        }

        public static TypeManagerHandle GetModuleFromTypeHandle(RuntimeTypeHandle typeHandle)
        {
            // SAFETY: To be audited
            unsafe
            {
                return typeHandle.ToMethodTable()->TypeManager;
            }
        }

        public static RuntimeTypeHandle CreateRuntimeTypeHandle(IntPtr ldTokenResult)
        {
            // SAFETY: To be audited
            unsafe
            {
                return new RuntimeTypeHandle((MethodTable*)ldTokenResult);
            }
        }

        public static void StoreValueTypeField(IntPtr address, object fieldValue, RuntimeTypeHandle fieldType)
        {
            // SAFETY: To be audited
            unsafe
            {
                RuntimeImports.RhUnbox(fieldValue, ref *(byte*)address, fieldType.ToMethodTable());
            }
        }

        public static object LoadValueTypeField(IntPtr address, RuntimeTypeHandle fieldType)
        {
            // SAFETY: To be audited
            unsafe
            {
                return RuntimeExports.RhBox(fieldType.ToMethodTable(), ref *(byte*)address);
            }
        }

        public static object LoadPointerTypeField(IntPtr address, RuntimeTypeHandle fieldType)
        {
            // SAFETY: To be audited
            unsafe
            {
                if (fieldType.ToMethodTable()->IsFunctionPointer)
                    return *(IntPtr*)address;

                return ReflectionPointer.Box(*(void**)address, Type.GetTypeFromHandle(fieldType));
            }
        }

        public static void StoreValueTypeField(object obj, int fieldOffset, object fieldValue, RuntimeTypeHandle fieldType)
        {
            ref byte address = ref Unsafe.AddByteOffset(ref obj.GetRawData(), new IntPtr(fieldOffset - ObjectHeaderSize));
            // SAFETY: To be audited
            unsafe
            {
                RuntimeImports.RhUnbox(fieldValue, ref address, fieldType.ToMethodTable());
            }
        }

        public static object LoadValueTypeField(object obj, int fieldOffset, RuntimeTypeHandle fieldType)
        {
            ref byte address = ref Unsafe.AddByteOffset(ref obj.GetRawData(), new IntPtr(fieldOffset - ObjectHeaderSize));
            // SAFETY: To be audited
            unsafe
            {
                return RuntimeExports.RhBox(fieldType.ToMethodTable(), ref address);
            }
        }

        public static object LoadPointerTypeField(object obj, int fieldOffset, RuntimeTypeHandle fieldType)
        {
            ref byte address = ref Unsafe.AddByteOffset(ref obj.GetRawData(), new IntPtr(fieldOffset - ObjectHeaderSize));

            // SAFETY: To be audited
            unsafe
            {
                if (fieldType.ToMethodTable()->IsFunctionPointer)
                    return RuntimeExports.RhBox(MethodTable.Of<IntPtr>(), ref address);

                return ReflectionPointer.Box((void*)Unsafe.As<byte, IntPtr>(ref address), Type.GetTypeFromHandle(fieldType));
            }
        }

        public static void StoreReferenceTypeField(IntPtr address, object fieldValue)
        {
            // SAFETY: To be audited
            unsafe
            {
                Volatile.Write<object>(ref Unsafe.As<IntPtr, object>(ref *(IntPtr*)address), fieldValue);
            }
        }

        public static object LoadReferenceTypeField(IntPtr address)
        {
            // SAFETY: To be audited
            unsafe
            {
                return Volatile.Read<object>(ref Unsafe.As<IntPtr, object>(ref *(IntPtr*)address));
            }
        }

        public static void StoreReferenceTypeField(object obj, int fieldOffset, object fieldValue)
        {
            ref byte address = ref Unsafe.AddByteOffset(ref obj.GetRawData(), new IntPtr(fieldOffset - ObjectHeaderSize));
            Volatile.Write<object>(ref Unsafe.As<byte, object>(ref address), fieldValue);
        }

        public static object LoadReferenceTypeField(object obj, int fieldOffset)
        {
            ref byte address = ref Unsafe.AddByteOffset(ref obj.GetRawData(), new IntPtr(fieldOffset - ObjectHeaderSize));
            return Unsafe.As<byte, object>(ref address);
        }

        [CLSCompliant(false)]
        public static void StoreValueTypeFieldValueIntoValueType(TypedReference typedReference, int fieldOffset, object fieldValue, RuntimeTypeHandle fieldTypeHandle)
        {
            // SAFETY: To be audited
            unsafe
            {
                Debug.Assert(TypedReference.TargetTypeToken(typedReference).ToMethodTable()->IsValueType);

                RuntimeImports.RhUnbox(fieldValue, ref Unsafe.Add<byte>(ref typedReference.Value, fieldOffset), fieldTypeHandle.ToMethodTable());
            }
        }

        [CLSCompliant(false)]
        public static object LoadValueTypeFieldValueFromValueType(TypedReference typedReference, int fieldOffset, RuntimeTypeHandle fieldTypeHandle)
        {
            // SAFETY: To be audited
            unsafe
            {
                Debug.Assert(TypedReference.TargetTypeToken(typedReference).ToMethodTable()->IsValueType);
                Debug.Assert(fieldTypeHandle.ToMethodTable()->IsValueType);

                return RuntimeExports.RhBox(fieldTypeHandle.ToMethodTable(), ref Unsafe.Add<byte>(ref typedReference.Value, fieldOffset));
            }
        }

        [CLSCompliant(false)]
        public static void StoreReferenceTypeFieldValueIntoValueType(TypedReference typedReference, int fieldOffset, object fieldValue)
        {
            // SAFETY: To be audited
            unsafe
            {
                Debug.Assert(TypedReference.TargetTypeToken(typedReference).ToMethodTable()->IsValueType);
            }

            Unsafe.As<byte, object>(ref Unsafe.Add<byte>(ref typedReference.Value, fieldOffset)) = fieldValue;
        }

        [CLSCompliant(false)]
        public static object LoadReferenceTypeFieldValueFromValueType(TypedReference typedReference, int fieldOffset)
        {
            // SAFETY: To be audited
            unsafe
            {
                Debug.Assert(TypedReference.TargetTypeToken(typedReference).ToMethodTable()->IsValueType);
            }

            return Unsafe.As<byte, object>(ref Unsafe.Add<byte>(ref typedReference.Value, fieldOffset));
        }

        [CLSCompliant(false)]
        public static object LoadPointerTypeFieldValueFromValueType(TypedReference typedReference, int fieldOffset, RuntimeTypeHandle fieldTypeHandle)
        {
            // SAFETY: To be audited
            unsafe
            {
                Debug.Assert(TypedReference.TargetTypeToken(typedReference).ToMethodTable()->IsValueType);
            }
            IntPtr ptrValue = Unsafe.As<byte, IntPtr>(ref Unsafe.Add<byte>(ref typedReference.Value, fieldOffset));

            // SAFETY: To be audited
            unsafe
            {
                if (fieldTypeHandle.ToMethodTable()->IsFunctionPointer)
                    return ptrValue;
            }

            // SAFETY: To be audited
            unsafe
            {
                return ReflectionPointer.Box((void*)ptrValue, Type.GetTypeFromHandle(fieldTypeHandle));
            }
        }

#if FEATURE_MULTITHREADING
        public static object GetThreadStaticBase(IntPtr cookie)
        {
            // SAFETY: To be audited
            unsafe
            {
                return ThreadStatics.GetThreadStaticBaseForType(*(TypeManagerSlot**)cookie, (int)*((IntPtr*)(cookie) + 1));
            }
        }

        public static int GetHighestStaticThreadStaticIndex(TypeManagerHandle typeManager)
        {
            RuntimeImports.RhGetModuleSection(typeManager, ReadyToRunSectionType.ThreadStaticRegion, out int length);
            return length / IntPtr.Size;
        }
#endif

        public static int ObjectHeaderSize => sizeof(ObjHeader);

        public static void EnsureClassConstructorRun(IntPtr staticClassConstructionContext)
        {
            StaticClassConstructionContext* context = (StaticClassConstructionContext*)staticClassConstructionContext;
            // SAFETY: To be audited
            unsafe
            {
                ClassConstructorRunner.EnsureClassConstructorRun(context);
            }
        }

        public static RuntimeTypeHandle GetRelatedParameterTypeHandle(RuntimeTypeHandle parameterTypeHandle)
        {
            // SAFETY: To be audited
            unsafe
            {
                MethodTable* elementType = parameterTypeHandle.ToMethodTable()->RelatedParameterType;
                return new RuntimeTypeHandle(elementType);
            }
        }

        public static int GetArrayRankOrMinusOneForSzArray(RuntimeTypeHandle arrayHandle)
        {
            Debug.Assert(IsArrayType(arrayHandle));
            // SAFETY: To be audited
            unsafe
            {
                return arrayHandle.ToMethodTable()->IsSzArray ? -1 : arrayHandle.ToMethodTable()->ArrayRank;
            }
        }

        public static bool IsValueType(RuntimeTypeHandle type)
        {
            // SAFETY: To be audited
            unsafe
            {
                return type.ToMethodTable()->IsValueType;
            }
        }

        public static bool IsInterface(RuntimeTypeHandle type)
        {
            // SAFETY: To be audited
            unsafe
            {
                return type.ToMethodTable()->IsInterface;
            }
        }

        public static object Box(RuntimeTypeHandle type, IntPtr address)
        {
            // SAFETY: To be audited
            unsafe
            {
                return RuntimeExports.RhBox(type.ToMethodTable(), ref *(byte*)address);
            }
        }

        //==============================================================================================
        // Execution engine policies.
        //==============================================================================================
        //
        // This returns a generic type with one generic parameter (representing the array element type)
        // whose base type and interface list determines what TypeInfo.BaseType and TypeInfo.ImplementedInterfaces
        // return for types that return true for IsArray.
        //
        public static RuntimeTypeHandle ProjectionTypeForArrays
        {
            get
            {
                return typeof(Array<>).TypeHandle;
            }
        }

        //
        // This implements the "IsAssignableFrom()" api for runtime-created types. By policy, we let the underlying runtime decide assignability.
        //
        public static bool IsAssignableFrom(RuntimeTypeHandle dstType, RuntimeTypeHandle srcType)
        {
            // SAFETY: To be audited
            unsafe
            {
                MethodTable* dstEEType = dstType.ToMethodTable();
                MethodTable* srcEEType = srcType.ToMethodTable();

                return RuntimeImports.AreTypesAssignable(srcEEType, dstEEType);
            }
        }

        //
        // Return a type's base type using the runtime type system. If the underlying runtime type system does not support
        // this operation, return false and TypeInfo.BaseType will fall back to metadata.
        //
        // Note that "default(RuntimeTypeHandle)" is a valid result that will map to a null result. (For example, System.Object has a "null" base type.)
        //
        public static bool TryGetBaseType(RuntimeTypeHandle typeHandle, out RuntimeTypeHandle baseTypeHandle)
        {
            MethodTable* eeType;
            // SAFETY: To be audited
            unsafe
            {
                eeType = typeHandle.ToMethodTable();
            }
            // SAFETY: To be audited
            unsafe
            {
                if (eeType->IsGenericTypeDefinition || eeType->IsPointer || eeType->IsByRef || eeType->IsFunctionPointer)
                {
                    baseTypeHandle = default(RuntimeTypeHandle);
                    return false;
                }
            }
            // SAFETY: To be audited
            unsafe
            {
                baseTypeHandle = new RuntimeTypeHandle(eeType->BaseType);
            }
            return true;
        }

        public static int GetGCDescSize(RuntimeTypeHandle typeHandle)
        {
            // SAFETY: To be audited
            unsafe
            {
                return RuntimeImports.RhGetGCDescSize(typeHandle.ToMethodTable());
            }
        }

        public static int GetInterfaceCount(RuntimeTypeHandle typeHandle)
        {
            // SAFETY: To be audited
            unsafe
            {
                return typeHandle.ToMethodTable()->NumInterfaces;
            }
        }

        public static RuntimeTypeHandle GetInterface(RuntimeTypeHandle typeHandle, int index)
        {
            // SAFETY: To be audited
            unsafe
            {
                return new RuntimeTypeHandle(typeHandle.ToMethodTable()->InterfaceMap[index]);
            }
        }

        [Intrinsic]
        public static RuntimeTypeHandle GetCanonType()
        {
            // Compiler needs to expand this. This is not expressible in IL.
            throw new NotSupportedException();
        }

        public static RuntimeTypeHandle GetGenericDefinition(RuntimeTypeHandle typeHandle)
        {
            // SAFETY: To be audited
            unsafe
            {
                MethodTable* eeType = typeHandle.ToMethodTable();
                Debug.Assert(eeType->IsGeneric);
                return new RuntimeTypeHandle(eeType->GenericDefinition);
            }
        }

        public static RuntimeTypeHandle GetGenericArgument(RuntimeTypeHandle typeHandle, int argumentIndex)
        {
            // SAFETY: To be audited
            unsafe
            {
                MethodTable* eeType = typeHandle.ToMethodTable();
                Debug.Assert(eeType->IsGeneric);
                return new RuntimeTypeHandle(eeType->GenericArguments[argumentIndex]);
            }
        }

        public static RuntimeTypeHandle GetGenericInstantiation(RuntimeTypeHandle typeHandle, out RuntimeTypeHandle[] genericTypeArgumentHandles)
        {
            // SAFETY: To be audited
            unsafe
            {
                MethodTable* eeType = typeHandle.ToMethodTable();

                Debug.Assert(eeType->IsGeneric);

                MethodTableList instantiation = eeType->GenericArguments;
                genericTypeArgumentHandles = new RuntimeTypeHandle[eeType->GenericArity];
                for (int i = 0; i < genericTypeArgumentHandles.Length; i++)
                {
                    genericTypeArgumentHandles[i] = new RuntimeTypeHandle(instantiation[i]);
                }

                return new RuntimeTypeHandle(eeType->GenericDefinition);
            }
        }

        public static bool IsGenericType(RuntimeTypeHandle typeHandle)
        {
            // SAFETY: To be audited
            unsafe
            {
                return typeHandle.ToMethodTable()->IsGeneric;
            }
        }

        public static bool IsArrayType(RuntimeTypeHandle typeHandle)
        {
            // SAFETY: To be audited
            unsafe
            {
                return typeHandle.ToMethodTable()->IsArray;
            }
        }

        public static bool IsByRefLike(RuntimeTypeHandle typeHandle)
        {
            // SAFETY: To be audited
            unsafe
            {
                return typeHandle.ToMethodTable()->IsByRefLike;
            }
        }

        public static bool IsDynamicType(RuntimeTypeHandle typeHandle)
        {
            // SAFETY: To be audited
            unsafe
            {
                return typeHandle.ToMethodTable()->IsDynamicType;
            }
        }

        public static IntPtr ResolveStaticDispatchOnType(RuntimeTypeHandle instanceType, RuntimeTypeHandle interfaceType, int slot, out RuntimeTypeHandle genericContext)
        {
            MethodTable* genericContextPtr = default;
            IntPtr result;
            // SAFETY: To be audited
            unsafe
            {
                result = RuntimeImports.RhResolveStaticDispatchOnType(instanceType.ToMethodTable(), interfaceType.ToMethodTable(), checked((ushort)slot), &genericContextPtr);
            }
            if (result != IntPtr.Zero)
            {
                // SAFETY: To be audited
                unsafe
                {
                    genericContext = new RuntimeTypeHandle(genericContextPtr);
                }
            }
            else
                genericContext = default;
            return result;
        }

        public static IntPtr ResolveDispatchOnType(RuntimeTypeHandle instanceType, RuntimeTypeHandle interfaceType, int slot)
        {
            // SAFETY: To be audited
            unsafe
            {
                return RuntimeImports.RhResolveDispatchOnType(instanceType.ToMethodTable(), interfaceType.ToMethodTable(), checked((ushort)slot));
            }
        }

        public static bool IsUnmanagedPointerType(RuntimeTypeHandle typeHandle)
        {
            // SAFETY: To be audited
            unsafe
            {
                return typeHandle.ToMethodTable()->IsPointer;
            }
        }

        public static bool IsFunctionPointerType(RuntimeTypeHandle typeHandle)
        {
            // SAFETY: To be audited
            unsafe
            {
                return typeHandle.ToMethodTable()->IsFunctionPointer;
            }
        }

        public static RuntimeTypeHandle GetFunctionPointerReturnType(RuntimeTypeHandle typeHandle)
        {
            // SAFETY: To be audited
            unsafe
            {
                return new RuntimeTypeHandle(typeHandle.ToMethodTable()->FunctionPointerReturnType);
            }
        }

        public static int GetFunctionPointerParameterCount(RuntimeTypeHandle typeHandle)
        {
            // SAFETY: To be audited
            unsafe
            {
                return (int)typeHandle.ToMethodTable()->NumFunctionPointerParameters;
            }
        }

        public static RuntimeTypeHandle GetFunctionPointerParameterType(RuntimeTypeHandle typeHandle, int argumentIndex)
        {
            Debug.Assert(argumentIndex < GetFunctionPointerParameterCount(typeHandle));
            // SAFETY: To be audited
            unsafe
            {
                return new RuntimeTypeHandle(typeHandle.ToMethodTable()->FunctionPointerParameters[argumentIndex]);
            }
        }

        public static RuntimeTypeHandle[] GetFunctionPointerParameterTypes(RuntimeTypeHandle typeHandle)
        {
            int paramCount = GetFunctionPointerParameterCount(typeHandle);
            if (paramCount == 0)
                return Array.Empty<RuntimeTypeHandle>();

            RuntimeTypeHandle[] result = new RuntimeTypeHandle[paramCount];
            MethodTableList parameters;
            // SAFETY: To be audited
            unsafe
            {
                parameters = typeHandle.ToMethodTable()->FunctionPointerParameters;
            }
            for (int i = 0; i < result.Length; i++)
            {
                // SAFETY: To be audited
                unsafe
                {
                    result[i] = new RuntimeTypeHandle(parameters[i]);
                }
            }

            return result;
        }

        public static bool IsUnmanagedFunctionPointerType(RuntimeTypeHandle typeHandle)
        {
            // SAFETY: To be audited
            unsafe
            {
                return typeHandle.ToMethodTable()->IsUnmanagedFunctionPointer;
            }
        }

        public static bool IsByRefType(RuntimeTypeHandle typeHandle)
        {
            // SAFETY: To be audited
            unsafe
            {
                return typeHandle.ToMethodTable()->IsByRef;
            }
        }

        public static bool IsGenericTypeDefinition(RuntimeTypeHandle typeHandle)
        {
            // SAFETY: To be audited
            unsafe
            {
                return typeHandle.ToMethodTable()->IsGenericTypeDefinition;
            }
        }

        public static object CheckArgument(object srcObject, RuntimeTypeHandle dstType, BinderBundle? binderBundle)
        {
            // SAFETY: To be audited
            unsafe
            {
                return InvokeUtils.CheckArgument(srcObject, dstType.ToMethodTable(), InvokeUtils.CheckArgumentSemantics.DynamicInvoke, binderBundle);
            }
        }

        public static object CheckArgument(object srcObject, RuntimeTypeHandle dstType, BinderBundle? binderBundle, out bool copyBack)
        {
            // SAFETY: To be audited
            unsafe
            {
                return InvokeUtils.CheckArgument(srcObject, dstType.ToMethodTable(), InvokeUtils.CheckArgumentSemantics.DynamicInvoke, binderBundle, out copyBack);
            }
        }

        // FieldInfo.SetValueDirect() has a completely different set of rules on how to coerce the argument from
        // the other Reflection api.
        public static object CheckArgumentForDirectFieldAccess(object srcObject, RuntimeTypeHandle dstType)
        {
            // SAFETY: To be audited
            unsafe
            {
                return InvokeUtils.CheckArgument(srcObject, dstType.ToMethodTable(), InvokeUtils.CheckArgumentSemantics.SetFieldDirect, binderBundle: null);
            }
        }

        public static bool IsAssignable(object srcObject, RuntimeTypeHandle dstType)
        {
            // SAFETY: To be audited
            unsafe
            {
                MethodTable* srcEEType = srcObject.GetMethodTable();
                return RuntimeImports.AreTypesAssignable(srcEEType, dstType.ToMethodTable());
            }
        }

        //==============================================================================================
        // Nullable<> support
        //==============================================================================================
        public static bool IsNullable(RuntimeTypeHandle declaringTypeHandle)
        {
            // SAFETY: To be audited
            unsafe
            {
                return declaringTypeHandle.ToMethodTable()->IsNullable;
            }
        }

        public static RuntimeTypeHandle GetNullableType(RuntimeTypeHandle nullableType)
        {
            // SAFETY: To be audited
            unsafe
            {
                MethodTable* theT = nullableType.ToMethodTable()->NullableType;
                return new RuntimeTypeHandle(theT);
            }
        }

        /// <summary>
        /// Locate the file path for a given native application module.
        /// </summary>
        /// <param name="ip">Address inside the module</param>
        /// <param name="moduleBase">Module base address</param>
        public static unsafe string TryGetFullPathToApplicationModule(IntPtr ip, out IntPtr moduleBase)
        {
            // SAFETY: To be audited
            unsafe
            {
                moduleBase = RuntimeImports.RhGetOSModuleFromPointer(ip);
            }
            if (moduleBase == IntPtr.Zero)
                return null;
#if TARGET_WINDOWS
            char* pModuleName;
            string modulePath;
            // SAFETY: To be audited
            unsafe
            {
                int numChars = RuntimeImports.RhGetModuleFileName(moduleBase, out pModuleName);
                modulePath = new string(pModuleName, 0, numChars);
            }
#else
            // RhGetModuleFileName on Unix calls dladdr that accepts any ip. Avoid the redundant lookup
            // and pass the ip into RhGetModuleFileName directly. Also, older versions of Musl have a bug
            // that leads to crash with the redundant lookup.
            byte* pModuleNameUtf8;
            string modulePath;
            // SAFETY: To be audited
            unsafe
            {
                int numUtf8Chars = RuntimeImports.RhGetModuleFileName(ip, out pModuleNameUtf8);
                modulePath = System.Text.Encoding.UTF8.GetString(pModuleNameUtf8, numUtf8Chars);
            }
#endif
            return modulePath;
        }

        // Resolve wrapper stubs, optionally including unboxing stubs that supply an instantiation argument.
        // Return the original pointer if no matching wrapper is found.
        public static IntPtr GetTargetOfWrapperStub(IntPtr functionPointer, bool includeInstantiatingStubs)
            => GetTargetOfWrapperStub(functionPointer, includeInstantiatingStubs, out _);

        public static IntPtr GetTargetOfWrapperStub(IntPtr functionPointer, bool includeInstantiatingStubs, out bool isInstantiatingStub)
        {
#if TARGET_WASMARCH
            return UnboxingStubMap.GetTarget(functionPointer, includeInstantiatingStubs, out isInstantiatingStub);
#else
            isInstantiatingStub = false;
            IntPtr target;
            // SAFETY: To be audited
            unsafe
            {
                target = RuntimeImports.RhGetCodeTarget(functionPointer);
                if (target != functionPointer || !includeInstantiatingStubs)
                    return target;

                target = RuntimeImports.RhGetTargetOfUnboxingAndInstantiatingStub(functionPointer);
            }
            isInstantiatingStub = target != IntPtr.Zero;
            return isInstantiatingStub ? target : functionPointer;
#endif
        }

        //==============================================================================================
        // Internals
        //==============================================================================================

        internal static TypeLoaderCallbacks TypeLoaderCallbacks
        {
            get
            {
                TypeLoaderCallbacks callbacks = s_typeLoaderCallbacks;
                Debug.Assert(callbacks != null);
                return callbacks;
            }
        }

        internal static StackTraceMetadataCallbacks StackTraceCallbacksIfAvailable
        {
            get
            {
                return s_stackTraceMetadataCallbacks;
            }
        }

        private static TypeLoaderCallbacks s_typeLoaderCallbacks;

        public static object CreateThunksHeap()
        {
            return ThunksHeap.CreateThunksHeap();
        }

        public static IntPtr AllocateThunk(object thunksHeap)
        {
            return ((ThunksHeap)thunksHeap).AllocateThunk();
        }

        public static void FreeThunk(object thunksHeap, IntPtr thunkAddress)
        {
            ((ThunksHeap)thunksHeap).FreeThunk(thunkAddress);
        }

        public static void SetThunkData(object thunksHeap, IntPtr thunkAddress, IntPtr context, IntPtr target)
        {
            ((ThunksHeap)thunksHeap).SetThunkData(thunkAddress, context, target);
        }

        public static bool TryGetThunkData(object thunksHeap, IntPtr thunkAddress, out IntPtr context, out IntPtr target)
        {
            return ((ThunksHeap)thunksHeap).TryGetThunkData(thunkAddress, out context, out target);
        }

        public static IntPtr RhHandleAlloc(object value, GCHandleType type)
        {
            return GCHandle.AllocHandle(value, type);
        }

        public static void RhHandleFree(IntPtr handle)
        {
            // SAFETY: To be audited
            unsafe
            {
                GCHandle.FreeHandle(handle);
            }
        }

        public static void ThrowTypeLoadExceptionWithArgument(ExceptionStringID id, string className, string typeName, string messageArg)
        {
            throw TypeLoaderExceptionHelper.CreateTypeLoadException(id, className, typeName, messageArg);
        }

        public static void ThrowTypeLoadException(ExceptionStringID id, string className, string typeName)
        {
            throw TypeLoaderExceptionHelper.CreateTypeLoadException(id, className, typeName);
        }

        public static void ThrowMissingMethodException(ExceptionStringID id, string methodName)
        {
            throw TypeLoaderExceptionHelper.CreateMissingMethodException(id, methodName);
        }

        public static void ThrowMissingFieldException(ExceptionStringID id, string fieldName)
        {
            throw TypeLoaderExceptionHelper.CreateMissingFieldException(id, fieldName);
        }

        public static void ThrowFileNotFoundException(ExceptionStringID id, string fileName)
        {
            throw TypeLoaderExceptionHelper.CreateFileNotFoundException(id, fileName);
        }

        public static void ThrowInvalidProgramException(ExceptionStringID id)
        {
            throw TypeLoaderExceptionHelper.CreateInvalidProgramException(id);
        }

        public static void ThrowInvalidProgramExceptionWithArgument(ExceptionStringID id, string methodName)
        {
            throw TypeLoaderExceptionHelper.CreateInvalidProgramException(id, methodName);
        }

        public static void ThrowBadImageFormatException(ExceptionStringID id)
        {
            throw TypeLoaderExceptionHelper.CreateBadImageFormatException(id);
        }
    }
}
