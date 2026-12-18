// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Runtime.Serialization;
using System.Runtime.Versioning;
using System.Threading;

namespace System
{
    [NonVersionable]
    public partial struct RuntimeTypeHandle : IEquatable<RuntimeTypeHandle>, ISerializable
    {
        // Returns handle for interop with EE. The handle is guaranteed to be non-null.
        internal RuntimeTypeHandle GetNativeHandle() =>
            new RuntimeTypeHandle(GetRuntimeTypeChecked());

        // Returns type for interop with EE. The type is guaranteed to be non-null.
        internal RuntimeType GetRuntimeTypeChecked() =>
            m_type ?? throw new ArgumentNullException(null, SR.Arg_InvalidHandle);

        /// <summary>
        /// Returns a new <see cref="RuntimeTypeHandle"/> object created from a handle to a RuntimeType.
        /// </summary>
        /// <param name="value">An IntPtr handle to a RuntimeType to create a <see cref="RuntimeTypeHandle"/> object from.</param>
        /// <returns>A new <see cref="RuntimeTypeHandle"/> object that corresponds to the value parameter.</returns>
        public static RuntimeTypeHandle FromIntPtr(IntPtr value) =>
            new RuntimeTypeHandle(value != IntPtr.Zero ? GetRuntimeTypeFromHandle(value) : null);

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "RuntimeTypeHandle_GetRuntimeTypeFromHandleSlow")]
        private static unsafe partial void GetRuntimeTypeFromHandleSlow(
            IntPtr handle,
            ObjectHandleOnStack typeObject);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static RuntimeType GetRuntimeTypeFromHandleSlow(IntPtr handle)
        {
            RuntimeType? typeObject = null;
            // SAFETY: To be audited
            unsafe
            {
                GetRuntimeTypeFromHandleSlow(handle, ObjectHandleOnStack.Create(ref typeObject));
            }
            return typeObject!;
        }

        // implementation of CORINFO_HELP_GETSYNCFROMCLASSHANDLE, CORINFO_HELP_TYPEHANDLE_TO_RUNTIMETYPE, CORINFO_HELP_TYPEHANDLE_TO_RUNTIMETYPEHANDLE
        internal static RuntimeType GetRuntimeTypeFromHandle(IntPtr handle)
        {
            // SAFETY: To be audited
            unsafe
            {
                TypeHandle h = new((void*)handle);
                return (h.IsTypeDesc
                    ? h.AsTypeDesc()->ExposedClassObject
                    : h.AsMethodTable()->AuxiliaryData->ExposedClassObject) ?? GetRuntimeTypeFromHandleSlow(handle);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static unsafe RuntimeType GetRuntimeType(MethodTable* pMT)
        {
            // SAFETY: To be audited
            unsafe
            {
                return pMT->AuxiliaryData->ExposedClassObject ?? GetRuntimeTypeFromHandleSlow((IntPtr)pMT);
            }
        }

        /// <summary>
        /// Returns the internal pointer representation of a <see cref="RuntimeTypeHandle"/> object.
        /// </summary>
        /// <param name="value">A <see cref="RuntimeTypeHandle"/> object to retrieve an internal pointer representation from.</param>
        /// <returns>An <see cref="IntPtr"/> object that represents a <see cref="RuntimeTypeHandle"/> object.</returns>
        [Intrinsic]
        public static IntPtr ToIntPtr(RuntimeTypeHandle value) => value.Value;

        public static bool operator ==(RuntimeTypeHandle left, object? right) => left.Equals(right);

        public static bool operator ==(object? left, RuntimeTypeHandle right) => right.Equals(left);

        public static bool operator !=(RuntimeTypeHandle left, object? right) => !left.Equals(right);

        public static bool operator !=(object? left, RuntimeTypeHandle right) => !right.Equals(left);

        // This is the RuntimeType for the type
        internal RuntimeType? m_type;

        public override int GetHashCode()
            => m_type?.GetHashCode() ?? 0;

        public override bool Equals(object? obj)
            => (obj is RuntimeTypeHandle handle) && ReferenceEquals(handle.m_type, m_type);

        public bool Equals(RuntimeTypeHandle handle)
            => ReferenceEquals(handle.m_type, m_type);

        public IntPtr Value => m_type?.m_handle ?? 0;

        internal RuntimeTypeHandle(RuntimeType? type)
        {
            m_type = type;
        }

        internal bool IsNullHandle()
        {
            return m_type == null;
        }

        internal static bool IsTypeDefinition(RuntimeType type)
        {
            CorElementType corElemType = type.GetCorElementType();
            if (!((corElemType >= CorElementType.ELEMENT_TYPE_VOID && corElemType < CorElementType.ELEMENT_TYPE_PTR) ||
                    corElemType == CorElementType.ELEMENT_TYPE_VALUETYPE ||
                    corElemType == CorElementType.ELEMENT_TYPE_CLASS ||
                    corElemType == CorElementType.ELEMENT_TYPE_TYPEDBYREF ||
                    corElemType == CorElementType.ELEMENT_TYPE_I ||
                    corElemType == CorElementType.ELEMENT_TYPE_U ||
                    corElemType == CorElementType.ELEMENT_TYPE_OBJECT))
                return false;

            if (type.IsConstructedGenericType)
                return false;

            return true;
        }

        internal static bool IsPrimitive(RuntimeType type)
        {
            return RuntimeHelpers.IsPrimitiveType(type.GetCorElementType());
        }

        internal static bool IsByRef(RuntimeType type)
        {
            CorElementType corElemType = type.GetCorElementType();
            return corElemType == CorElementType.ELEMENT_TYPE_BYREF;
        }

        internal static bool IsPointer(RuntimeType type)
        {
            CorElementType corElemType = type.GetCorElementType();
            return corElemType == CorElementType.ELEMENT_TYPE_PTR;
        }

        internal static bool IsArray(RuntimeType type)
        {
            CorElementType corElemType = type.GetCorElementType();
            return corElemType == CorElementType.ELEMENT_TYPE_ARRAY || corElemType == CorElementType.ELEMENT_TYPE_SZARRAY;
        }

        internal static bool IsSZArray(RuntimeType type)
        {
            CorElementType corElemType = type.GetCorElementType();
            return corElemType == CorElementType.ELEMENT_TYPE_SZARRAY;
        }

        internal static bool IsFunctionPointer(RuntimeType type)
        {
            CorElementType corElemType = type.GetCorElementType();
            return corElemType == CorElementType.ELEMENT_TYPE_FNPTR;
        }

        internal static bool HasElementType(RuntimeType type)
        {
            CorElementType corElemType = type.GetCorElementType();

            return corElemType == CorElementType.ELEMENT_TYPE_ARRAY || corElemType == CorElementType.ELEMENT_TYPE_SZARRAY // IsArray
                   || (corElemType == CorElementType.ELEMENT_TYPE_PTR)                                          // IsPointer
                   || (corElemType == CorElementType.ELEMENT_TYPE_BYREF);                                      // IsByRef
        }

        // ** WARNING **
        // Caller bears responsibility for ensuring that the provided Types remain
        // GC-reachable while the unmanaged handles are being manipulated. The caller
        // may need to make a defensive copy of the input array to ensure it's not
        // mutated by another thread, and this defensive copy should be passed to
        // a KeepAlive routine.
        internal static ReadOnlySpan<IntPtr> CopyRuntimeTypeHandles(RuntimeTypeHandle[]? inHandles, Span<IntPtr> stackScratch)
        {
            if (inHandles == null || inHandles.Length == 0)
            {
                return default;
            }

            Span<IntPtr> outHandles = inHandles.Length <= stackScratch.Length ?
                stackScratch.Slice(0, inHandles.Length) :
                new IntPtr[inHandles.Length];
            for (int i = 0; i < inHandles.Length; i++)
            {
                outHandles[i] = inHandles[i].Value;
            }
            return outHandles;
        }

        // ** WARNING **
        // Caller bears responsibility for ensuring that the provided Types remain
        // GC-reachable while the unmanaged handles are being manipulated. The caller
        // may need to make a defensive copy of the input array to ensure it's not
        // mutated by another thread, and this defensive copy should be passed to
        // a KeepAlive routine.
        internal static IntPtr[]? CopyRuntimeTypeHandles(Type[]? inHandles, out int length)
        {
            if (inHandles == null || inHandles.Length == 0)
            {
                length = 0;
                return null;
            }

            IntPtr[] outHandles = new IntPtr[inHandles.Length];
            for (int i = 0; i < inHandles.Length; i++)
            {
                outHandles[i] = inHandles[i].TypeHandle.Value;
            }
            length = outHandles.Length;
            return outHandles;
        }

        [UnconditionalSuppressMessage("ReflectionAnalysis", "IL2067:ParameterDoesntMeetParameterRequirements",
            Justification = "The parameter 'type' is passed by ref to QCallTypeHandle which only instantiates" +
                            "the type using the public parameterless constructor and doesn't modify it")]
        internal static object CreateInstanceForAnotherGenericParameter(
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)] RuntimeType type,
            RuntimeType genericParameter)
        {
            Debug.Assert(type.GetConstructor(Type.EmptyTypes) is ConstructorInfo c && c.IsPublic,
                $"CreateInstanceForAnotherGenericParameter requires {nameof(type)} to have a public parameterless constructor so it can be annotated for trimming without preserving private constructors.");

            object? instantiatedObject = null;

            IntPtr typeHandle = genericParameter.TypeHandle.Value;
            // SAFETY: To be audited
            unsafe
            {
                CreateInstanceForAnotherGenericParameter(
                    new QCallTypeHandle(ref type),
                    &typeHandle,
                    1,
                    ObjectHandleOnStack.Create(ref instantiatedObject));
            }

            GC.KeepAlive(genericParameter);
            return instantiatedObject!;
        }

        [UnconditionalSuppressMessage("ReflectionAnalysis", "IL2067:ParameterDoesntMeetParameterRequirements",
            Justification = "The parameter 'type' is passed by ref to QCallTypeHandle which only instantiates" +
                            "the type using the public parameterless constructor and doesn't modify it")]
        internal static object CreateInstanceForAnotherGenericParameter(
            [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)] RuntimeType type,
            RuntimeType genericParameter1,
            RuntimeType genericParameter2)
        {
            Debug.Assert(type.GetConstructor(Type.EmptyTypes) is ConstructorInfo c && c.IsPublic,
                $"CreateInstanceForAnotherGenericParameter requires {nameof(type)} to have a public parameterless constructor so it can be annotated for trimming without preserving private constructors.");

            object? instantiatedObject = null;

            IntPtr* pTypeHandles = stackalloc IntPtr[]
            {
                genericParameter1.TypeHandle.Value,
                genericParameter2.TypeHandle.Value
            };

            // SAFETY: To be audited
            unsafe
            {
                CreateInstanceForAnotherGenericParameter(
                    new QCallTypeHandle(ref type),
                    pTypeHandles,
                    2,
                    ObjectHandleOnStack.Create(ref instantiatedObject));
            }

            GC.KeepAlive(genericParameter1);
            GC.KeepAlive(genericParameter2);

            return instantiatedObject!;
        }

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "RuntimeTypeHandle_CreateInstanceForAnotherGenericParameter")]
        private static unsafe partial void CreateInstanceForAnotherGenericParameter(
            QCallTypeHandle baseType,
            IntPtr* pTypeHandles,
            int cTypeHandles,
            ObjectHandleOnStack instantiatedObject);

        internal static unsafe object Alloc(MethodTable* pMT)
        {
            object? result = null;
            // SAFETY: To be audited
            unsafe
            {
                Alloc(pMT, ObjectHandleOnStack.Create(ref result));
            }
            return result!;
        }

        internal static object Alloc(RuntimeType type)
        {
            Debug.Assert(!type.GetNativeTypeHandle().IsTypeDesc);
            object result;
            // SAFETY: To be audited
            unsafe
            {
                result = Alloc(type.GetNativeTypeHandle().AsMethodTable());
            }
            GC.KeepAlive(type);
            return result;
        }

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "RuntimeTypeHandle_Alloc")]
        private static unsafe partial void Alloc(MethodTable* pMT, ObjectHandleOnStack result);


        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static unsafe object AllocNoChecks(MethodTable* pMT)
        {
            // SAFETY: To be audited
            unsafe
            {
                return AllocNoChecks_FastPath(pMT) ?? AllocNoChecksWorker(pMT);
            }

            [MethodImpl(MethodImplOptions.NoInlining)]
            static unsafe object AllocNoChecksWorker(MethodTable* pMT)
            {
                object? result = null;
                // SAFETY: To be audited
                unsafe
                {
                    AllocNoChecks(pMT, ObjectHandleOnStack.Create(ref result));
                }
                return result!;
            }
        }

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "RuntimeTypeHandle_AllocNoChecks")]
        private static unsafe partial void AllocNoChecks(MethodTable* pMT, ObjectHandleOnStack result);

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static unsafe extern object? AllocNoChecks_FastPath(MethodTable* pMT);

        /// <summary>
        /// Given a RuntimeType, returns information about how to activate it via calli
        /// semantics. This method will ensure the type object is fully initialized within
        /// the VM, but it will not call any static ctors on the type.
        /// </summary>
        internal static unsafe void GetActivationInfo(
            RuntimeType rt,
            out delegate*<void*, object> pfnAllocator,
            out void* vAllocatorFirstArg,
            out delegate*<object, void> pfnRefCtor,
            out delegate*<ref byte, void> pfnValueCtor,
            out bool ctorIsPublic)
        {
            Debug.Assert(rt != null);

            delegate*<void*, object> pfnAllocatorTemp = default;
            void* vAllocatorFirstArgTemp = default;
            delegate*<object, void> pfnRefCtorTemp = default;
            delegate*<ref byte, void> pfnValueCtorTemp = default;
            Interop.BOOL fCtorIsPublicTemp = default;

            // SAFETY: To be audited
            unsafe
            {
                GetActivationInfo(
                    ObjectHandleOnStack.Create(ref rt),
                    &pfnAllocatorTemp, &vAllocatorFirstArgTemp,
                    &pfnRefCtorTemp, &pfnValueCtorTemp, &fCtorIsPublicTemp);
            }

            pfnAllocator = pfnAllocatorTemp;
            vAllocatorFirstArg = vAllocatorFirstArgTemp;
            pfnRefCtor = pfnRefCtorTemp;
            pfnValueCtor = pfnValueCtorTemp;
            ctorIsPublic = fCtorIsPublicTemp != Interop.BOOL.FALSE;
        }

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "RuntimeTypeHandle_GetActivationInfo")]
        private static unsafe partial void GetActivationInfo(
            ObjectHandleOnStack pRuntimeType,
            delegate*<void*, object>* ppfnAllocator,
            void** pvAllocatorFirstArg,
            delegate*<object, void>* ppfnRefCtor,
            delegate*<ref byte, void>* ppfnValueCtor,
            Interop.BOOL* pfCtorIsPublic);

#if FEATURE_COMINTEROP
        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "RuntimeTypeHandle_AllocateComObject")]
        private static unsafe partial void AllocateComObject(void* pClassFactory, ObjectHandleOnStack result);

        // Referenced by unmanaged layer (see GetActivationInfo).
        // First parameter is ComClassFactory*.
        private static unsafe object AllocateComObject(void* pClassFactory)
        {
            object? result = null;
            // SAFETY: To be audited
            unsafe
            {
                AllocateComObject(pClassFactory, ObjectHandleOnStack.Create(ref result));
            }
            return result!;
        }
#endif // FEATURE_COMINTEROP

        internal RuntimeType GetRuntimeType()
        {
            return m_type!;
        }

        internal static RuntimeAssembly GetAssembly(RuntimeType type)
        {
            // SAFETY: To be audited
            unsafe
            {
                return GetAssemblyIfExists(type) ?? GetAssemblyWorker(type);
            }

            [MethodImpl(MethodImplOptions.NoInlining)]
            static RuntimeAssembly GetAssemblyWorker(RuntimeType type)
            {
                RuntimeAssembly? assembly = null;
                // SAFETY: To be audited
                unsafe
                {
                    GetAssemblySlow(ObjectHandleOnStack.Create(ref type), ObjectHandleOnStack.Create(ref assembly));
                }
                return assembly!;
            }
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern unsafe RuntimeAssembly? GetAssemblyIfExists(RuntimeType type);

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "RuntimeTypeHandle_GetAssemblySlow")]
        private static unsafe partial void GetAssemblySlow(ObjectHandleOnStack type, ObjectHandleOnStack assembly);

        internal static RuntimeModule GetModule(RuntimeType type)
        {
            // SAFETY: To be audited
            unsafe
            {
                return GetModuleIfExists(type) ?? GetModuleWorker(type);
            }

            [MethodImpl(MethodImplOptions.NoInlining)]
            static RuntimeModule GetModuleWorker(RuntimeType type)
            {
                RuntimeModule? module = null;
                // SAFETY: To be audited
                unsafe
                {
                    GetModuleSlow(ObjectHandleOnStack.Create(ref type), ObjectHandleOnStack.Create(ref module));
                }
                return module!;
            }
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern unsafe RuntimeModule? GetModuleIfExists(RuntimeType type);

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "RuntimeTypeHandle_GetModuleSlow")]
        private static unsafe partial void GetModuleSlow(ObjectHandleOnStack type, ObjectHandleOnStack module);

        public ModuleHandle GetModuleHandle()
        {
            if (m_type is null)
            {
                throw new ArgumentNullException(SR.Arg_InvalidHandle);
            }

            return new ModuleHandle(GetModule(m_type));
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern unsafe TypeAttributes GetAttributes(RuntimeType type);

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern unsafe IntPtr GetElementTypeHandle(IntPtr handle);

        internal static RuntimeType? GetElementType(RuntimeType type)
        {
            IntPtr handle;
            // SAFETY: To be audited
            unsafe
            {
                handle = GetElementTypeHandle(type.GetUnderlyingNativeHandle());
            }
            if (handle == IntPtr.Zero)
            {
                return null;
            }

            RuntimeType result = GetRuntimeTypeFromHandle(handle);
            GC.KeepAlive(type);
            return result;
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern unsafe bool CompareCanonicalHandles(RuntimeType left, RuntimeType right);

        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern unsafe int GetArrayRank(RuntimeType type);

        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern unsafe int GetToken(RuntimeType type);

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "RuntimeTypeHandle_GetMethodAt")]
        private static unsafe partial IntPtr GetMethodAt(MethodTable* pMT, int slot);

        internal static RuntimeMethodHandleInternal GetMethodAt(RuntimeType type, int slot)
        {
            TypeHandle typeHandle = type.GetNativeTypeHandle();
            if (typeHandle.IsTypeDesc)
            {
                throw new ArgumentException(SR.Arg_InvalidHandle);
            }

            if (slot < 0)
            {
                throw new ArgumentException(SR.Arg_ArgumentOutOfRangeException);
            }

            // SAFETY: To be audited
            unsafe
            {
                return new RuntimeMethodHandleInternal(GetMethodAt(typeHandle.AsMethodTable(), slot));
            }
        }

        internal static Type[] GetArgumentTypesFromFunctionPointer(RuntimeType type)
        {
            Debug.Assert(type.IsFunctionPointer);
            Type[]? argTypes = null;
            // SAFETY: To be audited
            unsafe
            {
                GetArgumentTypesFromFunctionPointer(new QCallTypeHandle(ref type), ObjectHandleOnStack.Create(ref argTypes));
            }
            return argTypes!;
        }

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "RuntimeTypeHandle_GetArgumentTypesFromFunctionPointer")]
        private static unsafe partial void GetArgumentTypesFromFunctionPointer(QCallTypeHandle type, ObjectHandleOnStack argTypes);

        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern unsafe bool IsUnmanagedFunctionPointer(RuntimeType type);

        // This is managed wrapper for MethodTable::IntroducedMethodIterator
        internal struct IntroducedMethodEnumerator
        {
            private bool _firstCall;
            private RuntimeMethodHandleInternal _handle;

            internal IntroducedMethodEnumerator(RuntimeType type)
            {
                // SAFETY: To be audited
                unsafe
                {
                    _handle = GetFirstIntroducedMethod(type);
                }
                _firstCall = true;
            }

            public bool MoveNext()
            {
                if (_firstCall)
                {
                    _firstCall = false;
                }
                else if (_handle.Value != IntPtr.Zero)
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        GetNextIntroducedMethod(ref _handle);
                    }
                }
                return !(_handle.Value == IntPtr.Zero);
            }

            public RuntimeMethodHandleInternal Current => _handle;

            // Glue to make this work nicely with C# foreach statement
            public IntroducedMethodEnumerator GetEnumerator()
            {
                return this;
            }
        }

        internal static IntroducedMethodEnumerator GetIntroducedMethods(RuntimeType type)
        {
            return new IntroducedMethodEnumerator(type);
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern unsafe RuntimeMethodHandleInternal GetFirstIntroducedMethod(RuntimeType type);

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern unsafe void GetNextIntroducedMethod(ref RuntimeMethodHandleInternal method);

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "RuntimeTypeHandle_GetFields")]
        private static unsafe partial Interop.BOOL GetFields(MethodTable* pMT, Span<IntPtr> data, ref int usedCount);

        internal static bool GetFields(RuntimeType type, Span<IntPtr> buffer, out int count)
        {
            // SAFETY: To be audited
            unsafe
            {
                Debug.Assert(!IsGenericVariable(type));
            }

            TypeHandle typeHandle = type.GetNativeTypeHandle();
            if (typeHandle.IsTypeDesc)
            {
                count = 0;
                return true;
            }

            int countLocal = buffer.Length;
            bool success;
            // SAFETY: To be audited
            unsafe
            {
                success = GetFields(typeHandle.AsMethodTable(), buffer, ref countLocal) != Interop.BOOL.FALSE;
            }
            GC.KeepAlive(type);
            count = countLocal;
            return success;
        }

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "RuntimeTypeHandle_GetInterfaces")]
        private static unsafe partial void GetInterfaces(MethodTable* pMT, ObjectHandleOnStack result);

        internal static Type[] GetInterfaces(RuntimeType type)
        {
            // SAFETY: To be audited
            unsafe
            {
                Debug.Assert(!IsGenericVariable(type));
            }

            TypeHandle typeHandle = type.GetNativeTypeHandle();
            if (typeHandle.IsTypeDesc)
            {
                return [];
            }

            Type[] result = [];
            // SAFETY: To be audited
            unsafe
            {
                GetInterfaces(typeHandle.AsMethodTable(), ObjectHandleOnStack.Create(ref result));
            }
            GC.KeepAlive(type);
            return result;
        }

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "RuntimeTypeHandle_GetConstraints")]
        private static unsafe partial void GetConstraints(QCallTypeHandle handle, ObjectHandleOnStack types);

        internal Type[]? GetConstraints()
        {
            Type[]? types = null;
            RuntimeTypeHandle nativeHandle = GetNativeHandle();

            // SAFETY: To be audited
            unsafe
            {
                GetConstraints(new QCallTypeHandle(ref nativeHandle), ObjectHandleOnStack.Create(ref types));
            }

            return types;
        }

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "QCall_GetGCHandleForTypeHandle")]
        private static unsafe partial IntPtr GetGCHandle(QCallTypeHandle handle, GCHandleType type);

        internal IntPtr GetGCHandle(GCHandleType type)
        {
            RuntimeTypeHandle nativeHandle = GetNativeHandle();
            // SAFETY: To be audited
            unsafe
            {
                return GetGCHandle(new QCallTypeHandle(ref nativeHandle), type);
            }
        }

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "QCall_FreeGCHandleForTypeHandle")]
        private static unsafe partial void FreeGCHandle(QCallTypeHandle typeHandle, IntPtr objHandle);

        internal void FreeGCHandle(IntPtr objHandle)
        {
            RuntimeTypeHandle nativeHandle = GetNativeHandle();
            // SAFETY: To be audited
            unsafe
            {
                FreeGCHandle(new QCallTypeHandle(ref nativeHandle), objHandle);
            }
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern unsafe int GetNumVirtuals(RuntimeType type);

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "RuntimeTypeHandle_GetNumVirtualsAndStaticVirtuals")]
        private static unsafe partial int GetNumVirtualsAndStaticVirtuals(QCallTypeHandle type);

        internal static int GetNumVirtualsAndStaticVirtuals(RuntimeType type)
        {
            Debug.Assert(type != null);
            // SAFETY: To be audited
            unsafe
            {
                return GetNumVirtualsAndStaticVirtuals(new QCallTypeHandle(ref type));
            }
        }

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "RuntimeTypeHandle_VerifyInterfaceIsImplemented")]
        private static unsafe partial void VerifyInterfaceIsImplemented(QCallTypeHandle handle, QCallTypeHandle interfaceHandle);

        internal void VerifyInterfaceIsImplemented(RuntimeTypeHandle interfaceHandle)
        {
            RuntimeTypeHandle nativeHandle = GetNativeHandle();
            RuntimeTypeHandle nativeInterfaceHandle = interfaceHandle.GetNativeHandle();
            // SAFETY: To be audited
            unsafe
            {
                VerifyInterfaceIsImplemented(new QCallTypeHandle(ref nativeHandle), new QCallTypeHandle(ref nativeInterfaceHandle));
            }
        }

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "RuntimeTypeHandle_GetInterfaceMethodImplementation")]
        private static unsafe partial RuntimeMethodHandleInternal GetInterfaceMethodImplementation(QCallTypeHandle handle, QCallTypeHandle interfaceHandle, RuntimeMethodHandleInternal interfaceMethodHandle);

        internal RuntimeMethodHandleInternal GetInterfaceMethodImplementation(RuntimeTypeHandle interfaceHandle, RuntimeMethodHandleInternal interfaceMethodHandle)
        {
            RuntimeTypeHandle nativeHandle = GetNativeHandle();
            RuntimeTypeHandle nativeInterfaceHandle = interfaceHandle.GetNativeHandle();
            // SAFETY: To be audited
            unsafe
            {
                return GetInterfaceMethodImplementation(new QCallTypeHandle(ref nativeHandle), new QCallTypeHandle(ref nativeInterfaceHandle), interfaceMethodHandle);
            }
        }

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "RuntimeTypeHandle_IsVisible")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static unsafe partial bool IsVisible(QCallTypeHandle typeHandle);

        internal static bool IsVisible(RuntimeType type)
        {
            // SAFETY: To be audited
            unsafe
            {
                return IsVisible(new QCallTypeHandle(ref type));
            }
        }

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "RuntimeTypeHandle_ConstructName")]
        private static unsafe partial void ConstructName(QCallTypeHandle handle, TypeNameFormatFlags formatFlags, StringHandleOnStack retString);

        internal string ConstructName(TypeNameFormatFlags formatFlags)
        {
            string? name = null;
            RuntimeTypeHandle nativeHandle = GetNativeHandle();
            // SAFETY: To be audited
            unsafe
            {
                ConstructName(new QCallTypeHandle(ref nativeHandle), formatFlags, new StringHandleOnStack(ref name));
            }
            return name!;
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern unsafe void* GetUtf8NameInternal(MethodTable* pMT);

        // Since the returned string is a pointer into metadata, the caller should
        // ensure the passed in type is alive for at least as long as returned result is
        // needed.
        internal static MdUtf8String GetUtf8Name(RuntimeType type)
        {
            TypeHandle th = type.GetNativeTypeHandle();
            // SAFETY: To be audited
            unsafe
            {
                if (th.IsTypeDesc || th.AsMethodTable()->IsArray)
                {
                    throw new ArgumentException(SR.Arg_InvalidHandle);
                }
            }

            // SAFETY: To be audited
            unsafe
            {
                void* name = GetUtf8NameInternal(th.AsMethodTable());
                if (name is null)
                {
                    throw new BadImageFormatException();
                }
                return new MdUtf8String(name);
            }
        }

        internal static bool CanCastTo(RuntimeType type, RuntimeType target)
        {
            bool ret = TypeHandle.CanCastToForReflection(type.GetNativeTypeHandle(), target.GetNativeTypeHandle());
            GC.KeepAlive(type);
            GC.KeepAlive(target);
            return ret;
        }

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "RuntimeTypeHandle_GetDeclaringTypeHandleForGenericVariable")]
        private static unsafe partial IntPtr GetDeclaringTypeHandleForGenericVariable(IntPtr typeHandle);

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "RuntimeTypeHandle_GetDeclaringTypeHandle")]
        private static unsafe partial IntPtr GetDeclaringTypeHandle(IntPtr typeHandle);

        internal static RuntimeType? GetDeclaringType(RuntimeType type)
        {
            IntPtr retTypeHandle = IntPtr.Zero;
            TypeHandle typeHandle = type.GetNativeTypeHandle();
            if (typeHandle.IsTypeDesc)
            {
                CorElementType elementType = (CorElementType)typeHandle.GetCorElementType();
                if (elementType is CorElementType.ELEMENT_TYPE_VAR or CorElementType.ELEMENT_TYPE_MVAR)
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        retTypeHandle = GetDeclaringTypeHandleForGenericVariable(type.GetUnderlyingNativeHandle());
                    }
                }
            }
            else
            {
                // SAFETY: To be audited
                unsafe
                {
                    retTypeHandle = GetDeclaringTypeHandle(type.GetUnderlyingNativeHandle());
                }
            }

            if (retTypeHandle == IntPtr.Zero)
            {
                return null;
            }

            RuntimeType result = GetRuntimeTypeFromHandle(retTypeHandle);
            GC.KeepAlive(type);
            return result;
        }

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "RuntimeTypeHandle_GetDeclaringMethodForGenericParameter")]
        private static unsafe partial void GetDeclaringMethodForGenericParameter(QCallTypeHandle typeHandle, ObjectHandleOnStack result);

        internal static IRuntimeMethodInfo? GetDeclaringMethodForGenericParameter(RuntimeType type)
        {
            // SAFETY: To be audited
            unsafe
            {
                Debug.Assert(IsGenericVariable(type));
            }

            IRuntimeMethodInfo? method = null;
            // SAFETY: To be audited
            unsafe
            {
                GetDeclaringMethodForGenericParameter(new QCallTypeHandle(ref type), ObjectHandleOnStack.Create(ref method));
            }
            return method;
        }

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "RuntimeTypeHandle_GetInstantiation")]
        internal static unsafe partial void GetInstantiation(QCallTypeHandle type, ObjectHandleOnStack types, Interop.BOOL fAsRuntimeTypeArray);

        internal RuntimeType[] GetInstantiationInternal()
        {
            RuntimeType[]? types = null;
            RuntimeTypeHandle nativeHandle = GetNativeHandle();
            // SAFETY: To be audited
            unsafe
            {
                GetInstantiation(new QCallTypeHandle(ref nativeHandle), ObjectHandleOnStack.Create(ref types), Interop.BOOL.TRUE);
            }
            return types!;
        }

        internal Type[]? GetInstantiationPublic()
        {
            Type[]? types = null;
            RuntimeTypeHandle nativeHandle = GetNativeHandle();
            // SAFETY: To be audited
            unsafe
            {
                GetInstantiation(new QCallTypeHandle(ref nativeHandle), ObjectHandleOnStack.Create(ref types), Interop.BOOL.FALSE);
            }
            return types;
        }

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "RuntimeTypeHandle_Instantiate")]
        private static unsafe partial void Instantiate(QCallTypeHandle handle, IntPtr* pInst, int numGenericArgs, ObjectHandleOnStack type);

        internal RuntimeType Instantiate(RuntimeType inst)
        {
            IntPtr ptr = inst.TypeHandle.Value;

            RuntimeType? type = null;
            RuntimeTypeHandle nativeHandle = GetNativeHandle();
            // SAFETY: To be audited
            unsafe
            {
                Instantiate(new QCallTypeHandle(ref nativeHandle), &ptr, 1, ObjectHandleOnStack.Create(ref type));
            }
            GC.KeepAlive(inst);
            return type!;
        }

        internal RuntimeType Instantiate(Type[]? inst)
        {
            IntPtr[]? instHandles = CopyRuntimeTypeHandles(inst, out int instCount);

            fixed (IntPtr* pInst = instHandles)
            {
                RuntimeType? type = null;
                RuntimeTypeHandle nativeHandle = GetNativeHandle();
                // SAFETY: To be audited
                unsafe
                {
                    Instantiate(new QCallTypeHandle(ref nativeHandle), pInst, instCount, ObjectHandleOnStack.Create(ref type));
                }
                GC.KeepAlive(inst);
                return type!;
            }
        }

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "RuntimeTypeHandle_MakeArray")]
        private static unsafe partial void MakeArray(QCallTypeHandle handle, int rank, ObjectHandleOnStack type);

        internal RuntimeType MakeArray(int rank)
        {
            RuntimeType? type = null;
            RuntimeTypeHandle nativeHandle = GetNativeHandle();
            // SAFETY: To be audited
            unsafe
            {
                MakeArray(new QCallTypeHandle(ref nativeHandle), rank, ObjectHandleOnStack.Create(ref type));
            }
            return type!;
        }

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "RuntimeTypeHandle_MakeSZArray")]
        private static unsafe partial void MakeSZArray(QCallTypeHandle handle, ObjectHandleOnStack type);

        internal RuntimeType MakeSZArray()
        {
            RuntimeType? type = null;
            RuntimeTypeHandle nativeHandle = GetNativeHandle();
            // SAFETY: To be audited
            unsafe
            {
                MakeSZArray(new QCallTypeHandle(ref nativeHandle), ObjectHandleOnStack.Create(ref type));
            }
            return type!;
        }

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "RuntimeTypeHandle_MakeByRef")]
        private static unsafe partial void MakeByRef(QCallTypeHandle handle, ObjectHandleOnStack type);

        internal RuntimeType MakeByRef()
        {
            RuntimeType? type = null;
            RuntimeTypeHandle nativeHandle = GetNativeHandle();
            // SAFETY: To be audited
            unsafe
            {
                MakeByRef(new QCallTypeHandle(ref nativeHandle), ObjectHandleOnStack.Create(ref type));
            }
            return type!;
        }

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "RuntimeTypeHandle_MakeFunctionPointer")]
        private static unsafe partial void MakeFunctionPointer(nint* retAndParamTypes, int numArgs, [MarshalAs(UnmanagedType.Bool)] bool isUnmanaged, ObjectHandleOnStack type);

        internal RuntimeType MakeFunctionPointer(Type[] parameterTypes, bool isUnmanaged)
        {
            int count = 1 + parameterTypes.Length;
            nint[] retAndParamTypeHandles = new nint[count];

            retAndParamTypeHandles[0] = GetNativeHandle().Value;
            for (int i = 0; i < parameterTypes.Length; i++)
                retAndParamTypeHandles[i + 1] = parameterTypes[i].TypeHandle.Value;

            RuntimeType? type = null;
            fixed (nint* pRetAndParamTypeHandles = retAndParamTypeHandles)
            {
                // SAFETY: To be audited
                unsafe
                {
                    MakeFunctionPointer(pRetAndParamTypeHandles, parameterTypes.Length, isUnmanaged, ObjectHandleOnStack.Create(ref type));
                }
            }

            GC.KeepAlive(m_type);
            GC.KeepAlive(parameterTypes);
            return type!;
        }

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "RuntimeTypeHandle_MakePointer")]
        private static unsafe partial void MakePointer(QCallTypeHandle handle, ObjectHandleOnStack type);

        internal RuntimeType MakePointer()
        {
            RuntimeType? type = null;
            RuntimeTypeHandle nativeHandle = GetNativeHandle();
            // SAFETY: To be audited
            unsafe
            {
                MakePointer(new QCallTypeHandle(ref nativeHandle), ObjectHandleOnStack.Create(ref type));
            }
            return type!;
        }

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "RuntimeTypeHandle_GetGenericTypeDefinition")]
        internal static unsafe partial void GetGenericTypeDefinition(QCallTypeHandle type, ObjectHandleOnStack retType);

        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern unsafe bool IsGenericVariable(RuntimeType type);

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern unsafe int GetGenericVariableIndex(RuntimeType type);

        internal int GetGenericVariableIndex()
        {
            RuntimeType type = GetRuntimeTypeChecked();

            // SAFETY: To be audited
            unsafe
            {
                if (!IsGenericVariable(type))
                    throw new InvalidOperationException(SR.Arg_NotGenericParameter);
            }

            // SAFETY: To be audited
            unsafe
            {
                return GetGenericVariableIndex(type);
            }
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern unsafe bool ContainsGenericVariables(RuntimeType handle);

        internal bool ContainsGenericVariables()
        {
            // SAFETY: To be audited
            unsafe
            {
                return ContainsGenericVariables(GetRuntimeTypeChecked());
            }
        }

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "RuntimeTypeHandle_SatisfiesConstraints")]
        private static unsafe partial Interop.BOOL SatisfiesConstraints(QCallTypeHandle paramType, QCallTypeHandle pTypeContext, RuntimeMethodHandleInternal pMethodContext, QCallTypeHandle toType);

        internal static bool SatisfiesConstraints(RuntimeType paramType, RuntimeType? typeContext, RuntimeMethodInfo? methodContext, RuntimeType toType)
        {
            RuntimeMethodHandleInternal methodContextRaw = (methodContext == null) ? RuntimeMethodHandleInternal.EmptyHandle : IRuntimeMethodInfo.GetValue(methodContext);
            bool result;
            // SAFETY: To be audited
            unsafe
            {
                result = SatisfiesConstraints(new QCallTypeHandle(ref paramType), new QCallTypeHandle(ref typeContext!), methodContextRaw, new QCallTypeHandle(ref toType)) != Interop.BOOL.FALSE;
            }
            GC.KeepAlive(methodContext);
            return result;
        }

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "RuntimeTypeHandle_RegisterCollectibleTypeDependency")]
        private static unsafe partial void RegisterCollectibleTypeDependency(QCallTypeHandle type, QCallAssembly assembly);

        internal static void RegisterCollectibleTypeDependency(RuntimeType type, RuntimeAssembly? assembly)
        {
            // SAFETY: To be audited
            unsafe
            {
                RegisterCollectibleTypeDependency(new QCallTypeHandle(ref type), new QCallAssembly(ref assembly!));
            }
        }

        [Obsolete(Obsoletions.LegacyFormatterImplMessage, DiagnosticId = Obsoletions.LegacyFormatterImplDiagId, UrlFormat = Obsoletions.SharedUrlFormat)]
        [EditorBrowsable(EditorBrowsableState.Never)]
        public void GetObjectData(SerializationInfo info, StreamingContext context)
        {
            throw new PlatformNotSupportedException();
        }

#if FEATURE_TYPEEQUIVALENCE
        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "RuntimeTypeHandle_IsEquivalentTo")]
        private static unsafe partial Interop.BOOL IsEquivalentTo(QCallTypeHandle rtType1, QCallTypeHandle rtType2);

        internal static bool IsEquivalentTo(RuntimeType rtType1, RuntimeType rtType2)
        {
            // SAFETY: To be audited
            unsafe
            {
                return IsEquivalentTo(new QCallTypeHandle(ref rtType1), new QCallTypeHandle(ref rtType2)) == Interop.BOOL.TRUE;
            }
        }
#endif // FEATURE_TYPEEQUIVALENCE
    }

    // This type is used to remove the expense of having a managed reference object that is dynamically
    // created when we can prove that we don't need that object. Use of this type requires code to ensure
    // that the underlying native resource is not freed.
    // Cases in which this may be used:
    //  1. When native code calls managed code passing one of these as a parameter
    //  2. When managed code acquires one of these from an IRuntimeMethodInfo, and ensure that the IRuntimeMethodInfo is preserved
    //     across the lifetime of the RuntimeMethodHandleInternal instance
    //  3. When another object is used to keep the RuntimeMethodHandleInternal alive. See delegates, CreateInstance cache, Signature structure
    // When in doubt, do not use.
    internal struct RuntimeMethodHandleInternal
    {
        internal static RuntimeMethodHandleInternal EmptyHandle => default;

        internal bool IsNullHandle()
        {
            return m_handle == IntPtr.Zero;
        }

        internal IntPtr Value => m_handle;

        internal RuntimeMethodHandleInternal(IntPtr value)
        {
            m_handle = value;
        }

        private IntPtr m_handle;
    }

    internal sealed class RuntimeMethodInfoStub : IRuntimeMethodInfo
    {
        public RuntimeMethodInfoStub(RuntimeMethodHandleInternal methodHandleValue, object keepalive)
        {
            m_keepalive = keepalive;
            m_value = methodHandleValue.Value;
        }

        private readonly object m_keepalive;

        // These unused variables are used to ensure that m_value has same offset as RuntimeMethodInfo.m_handle
#pragma warning disable CA1823, 414, 169, IDE0044
        private object? m_a;
        private object? m_b;
        private object? m_c;
        private object? m_d;
        private object? m_e;
        private object? m_f;
        private object? m_g;
        private object? m_h;
#pragma warning restore CA1823, 414, 169, IDE0044

        internal IntPtr m_value;

        // implementation of CORINFO_HELP_METHODDESC_TO_STUBRUNTIMEMETHOD
        [StackTraceHidden]
        [DebuggerStepThrough]
        [DebuggerHidden]
        internal static object FromPtr(IntPtr pMD)
        {
            RuntimeMethodHandleInternal handle = new(pMD);
            return new RuntimeMethodInfoStub(handle, RuntimeMethodHandle.GetLoaderAllocator(handle));
        }
    }

    internal interface IRuntimeMethodInfo
    {
        internal static RuntimeMethodHandleInternal GetValue(IRuntimeMethodInfo method)
        {
            // All implementations of IRuntimeMethodInfo are required to have a m_value field at the same offset as RuntimeMethodInfoStub.m_value.
            return new RuntimeMethodHandleInternal(Unsafe.As<RuntimeMethodInfoStub>(method).m_value);
        }
    }

    [NonVersionable]
    public partial struct RuntimeMethodHandle : IEquatable<RuntimeMethodHandle>, ISerializable
    {
        // Returns handle for interop with EE. The handle is guaranteed to be non-null.
        internal static IRuntimeMethodInfo EnsureNonNullMethodInfo(IRuntimeMethodInfo method)
        {
            if (method == null)
                throw new ArgumentNullException(null, SR.Arg_InvalidHandle);
            return method;
        }

        private readonly IRuntimeMethodInfo m_value;

        internal RuntimeMethodHandle(IRuntimeMethodInfo method)
        {
            m_value = method;
        }

        internal IRuntimeMethodInfo GetMethodInfo()
        {
            return m_value;
        }

        // ISerializable interface
        [Obsolete(Obsoletions.LegacyFormatterImplMessage, DiagnosticId = Obsoletions.LegacyFormatterImplDiagId, UrlFormat = Obsoletions.SharedUrlFormat)]
        [EditorBrowsable(EditorBrowsableState.Never)]
        public void GetObjectData(SerializationInfo info, StreamingContext context)
        {
            throw new PlatformNotSupportedException();
        }

        public IntPtr Value => m_value != null ? IRuntimeMethodInfo.GetValue(m_value).Value : IntPtr.Zero;

        public override int GetHashCode()
        {
            return HashCode.Combine(Value);
        }

        public override bool Equals(object? obj)
        {
            if (obj is not RuntimeMethodHandle)
                return false;

            RuntimeMethodHandle handle = (RuntimeMethodHandle)obj;

            return handle.Value == Value;
        }

        /// <summary>
        /// Returns a new <see cref="RuntimeMethodHandle"/> object created from a handle to a RuntimeMethodInfo.
        /// </summary>
        /// <param name="value">An IntPtr handle to a RuntimeMethodInfo to create a <see cref="RuntimeMethodHandle"/> object from.</param>
        /// <returns>A new <see cref="RuntimeMethodHandle"/> object that corresponds to the value parameter.</returns>
        public static RuntimeMethodHandle FromIntPtr(IntPtr value)
        {
            var handle = new RuntimeMethodHandleInternal(value);
            var methodInfo = new RuntimeMethodInfoStub(handle, GetLoaderAllocator(handle));
            return new RuntimeMethodHandle(methodInfo);
        }

        /// <summary>
        /// Returns the internal pointer representation of a <see cref="RuntimeMethodHandle"/> object.
        /// </summary>
        /// <param name="value">A <see cref="RuntimeMethodHandle"/> object to retrieve an internal pointer representation from.</param>
        /// <returns>An <see cref="IntPtr"/> object that represents a <see cref="RuntimeMethodHandle"/> object.</returns>
        public static IntPtr ToIntPtr(RuntimeMethodHandle value) => value.Value;

        public static bool operator ==(RuntimeMethodHandle left, RuntimeMethodHandle right) => left.Equals(right);

        public static bool operator !=(RuntimeMethodHandle left, RuntimeMethodHandle right) => !left.Equals(right);

        public bool Equals(RuntimeMethodHandle handle)
        {
            return handle.Value == Value;
        }

        internal bool IsNullHandle()
        {
            return m_value == null;
        }

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "RuntimeMethodHandle_GetFunctionPointer")]
        internal static unsafe partial IntPtr GetFunctionPointer(RuntimeMethodHandleInternal handle);

        public IntPtr GetFunctionPointer()
        {
            IntPtr ptr;
            // SAFETY: To be audited
            unsafe
            {
                ptr = GetFunctionPointer(IRuntimeMethodInfo.GetValue(EnsureNonNullMethodInfo(m_value)));
            }
            GC.KeepAlive(m_value);
            return ptr;
        }

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "RuntimeMethodHandle_GetVirtualFunctionPointer")]
        private static unsafe partial IntPtr GetVirtualFunctionPointer(RuntimeMethodHandleInternal method, QCallTypeHandle declaringType, ObjectHandleOnStack target);

        internal static IntPtr GetVirtualFunctionPointer(RuntimeMethodInfo method, RuntimeType declaringType, object target)
        {
            // SAFETY: To be audited
            unsafe
            {
                return GetVirtualFunctionPointer(IRuntimeMethodInfo.GetValue(method), new QCallTypeHandle(ref declaringType),
                    ObjectHandleOnStack.Create(ref target));
            }
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern unsafe bool IsCollectible(RuntimeMethodHandleInternal method);

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "RuntimeMethodHandle_IsCAVisibleFromDecoratedType")]
        internal static unsafe partial Interop.BOOL IsCAVisibleFromDecoratedType(
            QCallTypeHandle attrTypeHandle,
            RuntimeMethodHandleInternal attrCtor,
            QCallTypeHandle sourceTypeHandle,
            QCallModule sourceModule);

        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern unsafe MethodAttributes GetAttributes(RuntimeMethodHandleInternal method);

        internal static MethodAttributes GetAttributes(IRuntimeMethodInfo method)
        {
            MethodAttributes retVal;
            // SAFETY: To be audited
            unsafe
            {
                retVal = GetAttributes(IRuntimeMethodInfo.GetValue(method));
            }
            GC.KeepAlive(method);
            return retVal;
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern unsafe MethodImplAttributes GetImplAttributes(IRuntimeMethodInfo method);

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "RuntimeMethodHandle_ConstructInstantiation")]
        private static unsafe partial void ConstructInstantiation(RuntimeMethodHandleInternal method, TypeNameFormatFlags format, StringHandleOnStack retString);

        internal static string ConstructInstantiation(IRuntimeMethodInfo method, TypeNameFormatFlags format)
        {
            string? name = null;
            IRuntimeMethodInfo methodInfo = EnsureNonNullMethodInfo(method);
            // SAFETY: To be audited
            unsafe
            {
                ConstructInstantiation(IRuntimeMethodInfo.GetValue(methodInfo), format, new StringHandleOnStack(ref name));
            }
            GC.KeepAlive(methodInfo);
            return name!;
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern unsafe MethodTable* GetMethodTable(RuntimeMethodHandleInternal method);

        internal static RuntimeType GetDeclaringType(RuntimeMethodHandleInternal method)
        {
            Debug.Assert(!method.IsNullHandle());
            // SAFETY: To be audited
            unsafe
            {
                MethodTable* pMT = GetMethodTable(method);
                return RuntimeTypeHandle.GetRuntimeType(pMT);
            }
        }

        internal static RuntimeType GetDeclaringType(IRuntimeMethodInfo method)
        {
            RuntimeType type = GetDeclaringType(IRuntimeMethodInfo.GetValue(method));
            GC.KeepAlive(method);
            return type;
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern unsafe int GetSlot(RuntimeMethodHandleInternal method);

        internal static int GetSlot(IRuntimeMethodInfo method)
        {
            Debug.Assert(method != null);

            int slot;
            // SAFETY: To be audited
            unsafe
            {
                slot = GetSlot(IRuntimeMethodInfo.GetValue(method));
            }
            GC.KeepAlive(method);
            return slot;
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern unsafe int GetMethodDef(RuntimeMethodHandleInternal method);

        internal static int GetMethodDef(IRuntimeMethodInfo method)
        {
            Debug.Assert(method != null);

            int token;
            // SAFETY: To be audited
            unsafe
            {
                token = GetMethodDef(IRuntimeMethodInfo.GetValue(method));
            }
            GC.KeepAlive(method);
            return token;
        }

        internal static string GetName(RuntimeMethodHandleInternal method)
            => GetUtf8Name(method).ToString();

        internal static string GetName(IRuntimeMethodInfo method)
        {
            string name = GetName(IRuntimeMethodInfo.GetValue(method));
            GC.KeepAlive(method);
            return name;
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static unsafe extern void* GetUtf8NameInternal(RuntimeMethodHandleInternal method);

        // Since the returned string is a pointer into metadata, the caller should
        // ensure the passed in type is alive for at least as long as returned result is
        // needed.
        internal static MdUtf8String GetUtf8Name(RuntimeMethodHandleInternal method)
        {
            // SAFETY: To be audited
            unsafe
            {
                void* name = GetUtf8NameInternal(method);
                if (name is null)
                {
                    throw new BadImageFormatException();
                }
                return new MdUtf8String(name);
            }
        }

        /// <summary>
        /// For a true boxed Nullable{T}, re-box to a boxed {T} or null, otherwise just return the input.
        /// </summary>
        internal static object? ReboxFromNullable(object? src)
        {
            // If src is null or not NullableOfT, just return that state.
            if (src is null)
            {
                return null;
            }

            MethodTable* pMT;
            // SAFETY: To be audited
            unsafe
            {
                pMT = RuntimeHelpers.GetMethodTable(src);
            }
            // SAFETY: To be audited
            unsafe
            {
                if (!pMT->IsNullable)
                {
                    return src;
                }
            }

            // SAFETY: To be audited
            unsafe
            {
                return CastHelpers.ReboxFromNullable(pMT, src);
            }
        }

        /// <summary>
        /// Convert a boxed value of {T} (which is either {T} or null) to a true boxed Nullable{T}.
        /// </summary>
        internal static object ReboxToNullable(object? src, RuntimeType destNullableType)
        {
            Debug.Assert(destNullableType.IsNullableOfT);
            object obj;
            // SAFETY: To be audited
            unsafe
            {
                MethodTable* pMT = destNullableType.GetNativeTypeHandle().AsMethodTable();
                obj = RuntimeTypeHandle.Alloc(pMT);
                GC.KeepAlive(destNullableType); // The obj instance will keep the type alive.

                CastHelpers.Unbox_Nullable(
                    ref obj.GetRawData(),
                    pMT,
                    src);
            }
            return obj;
        }

        /// <summary>
        /// Copy an unboxed Nullable{T} value to a true boxed Nullable{T}.
        /// </summary>
        internal static object BoxToNullable(ref byte src, RuntimeType destNullableType)
        {
            Debug.Assert(destNullableType.IsNullableOfT);
            MethodTable* pMT;
            object obj;

            uint size;
            // SAFETY: To be audited
            unsafe
            {
                pMT = destNullableType.GetNativeTypeHandle().AsMethodTable();
                obj = RuntimeTypeHandle.Alloc(pMT);
                GC.KeepAlive(destNullableType); // The obj instance will keep the type alive.
                size = pMT->GetNullableNumInstanceFieldBytes();
            }
            // SAFETY: To be audited
            unsafe
            {
                if (pMT->ContainsGCPointers)
                {
                    Buffer.BulkMoveWithWriteBarrier(ref obj.GetRawData(), ref src, size);
                }
                else
                {
                    SpanHelpers.Memmove(ref obj.GetRawData(), ref src, size);
                }
            }
            return obj;
        }

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "RuntimeMethodHandle_GetMethodInstantiation")]
        private static unsafe partial void GetMethodInstantiation(RuntimeMethodHandleInternal method, ObjectHandleOnStack types, Interop.BOOL fAsRuntimeTypeArray);

        internal static RuntimeType[] GetMethodInstantiationInternal(IRuntimeMethodInfo method)
        {
            RuntimeType[]? types = null;
            // SAFETY: To be audited
            unsafe
            {
                GetMethodInstantiation(IRuntimeMethodInfo.GetValue(EnsureNonNullMethodInfo(method)), ObjectHandleOnStack.Create(ref types), Interop.BOOL.TRUE);
            }
            GC.KeepAlive(method);
            return types!;
        }

        internal static RuntimeType[] GetMethodInstantiationInternal(RuntimeMethodHandleInternal method)
        {
            RuntimeType[]? types = null;
            // SAFETY: To be audited
            unsafe
            {
                GetMethodInstantiation(method, ObjectHandleOnStack.Create(ref types), Interop.BOOL.TRUE);
            }
            return types!;
        }

        internal static Type[]? GetMethodInstantiationPublic(IRuntimeMethodInfo method)
        {
            Type[]? types = null;
            // SAFETY: To be audited
            unsafe
            {
                GetMethodInstantiation(IRuntimeMethodInfo.GetValue(EnsureNonNullMethodInfo(method)), ObjectHandleOnStack.Create(ref types), Interop.BOOL.FALSE);
            }
            GC.KeepAlive(method);
            return types;
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern unsafe bool HasMethodInstantiation(RuntimeMethodHandleInternal method);

        internal static bool HasMethodInstantiation(IRuntimeMethodInfo method)
        {
            bool fRet;
            // SAFETY: To be audited
            unsafe
            {
                fRet = HasMethodInstantiation(IRuntimeMethodInfo.GetValue(method));
            }
            GC.KeepAlive(method);
            return fRet;
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern unsafe RuntimeMethodHandleInternal GetStubIfNeededInternal(RuntimeMethodHandleInternal method, RuntimeType declaringType);

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "RuntimeMethodHandle_GetStubIfNeededSlow")]
        private static unsafe partial RuntimeMethodHandleInternal GetStubIfNeededSlow(RuntimeMethodHandleInternal method, QCallTypeHandle declaringTypeHandle, ObjectHandleOnStack methodInstantiation);

        internal static RuntimeMethodHandleInternal GetStubIfNeeded(RuntimeMethodHandleInternal method, RuntimeType declaringType, RuntimeType[]? methodInstantiation)
        {
            if (methodInstantiation is null)
            {
                RuntimeMethodHandleInternal handle;
                // SAFETY: To be audited
                unsafe
                {
                    handle = GetStubIfNeededInternal(method, declaringType);
                }
                if (!handle.IsNullHandle())
                    return handle;
            }

            return GetStubIfNeededWorker(method, declaringType, methodInstantiation);

            [MethodImpl(MethodImplOptions.NoInlining)]
            static RuntimeMethodHandleInternal GetStubIfNeededWorker(RuntimeMethodHandleInternal method, RuntimeType declaringType, RuntimeType[]? methodInstantiation)
            {
                // SAFETY: To be audited
                unsafe
                {
                    return GetStubIfNeededSlow(method, new QCallTypeHandle(ref declaringType), ObjectHandleOnStack.Create(ref methodInstantiation));
                }
            }
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern unsafe RuntimeMethodHandleInternal GetMethodFromCanonical(RuntimeMethodHandleInternal method, RuntimeType declaringType);

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "RuntimeMethodHandle_GetDiagnosticCodeStart")]
        private static unsafe partial IntPtr GetDiagnosticCodeStart(RuntimeMethodHandleInternal method);

        // Returns the code start address that diagnostic tools use to identify the method.
        // This value is only meaningful for diagnostic reporting; it is not guaranteed to be callable.
        internal static IntPtr GetDiagnosticCodeStart(IRuntimeMethodInfo method)
        {
            IntPtr value;
            // SAFETY: To be audited
            unsafe
            {
                value = GetDiagnosticCodeStart(IRuntimeMethodInfo.GetValue(method));
            }
            GC.KeepAlive(method);
            return value;
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern unsafe bool IsGenericMethodDefinition(RuntimeMethodHandleInternal method);

        internal static bool IsGenericMethodDefinition(IRuntimeMethodInfo method)
        {
            bool fRet;
            // SAFETY: To be audited
            unsafe
            {
                fRet = IsGenericMethodDefinition(IRuntimeMethodInfo.GetValue(method));
            }
            GC.KeepAlive(method);
            return fRet;
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern unsafe bool IsTypicalMethodDefinition(IRuntimeMethodInfo method);

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "RuntimeMethodHandle_GetTypicalMethodDefinition")]
        private static unsafe partial void GetTypicalMethodDefinition(RuntimeMethodHandleInternal method, ObjectHandleOnStack outMethod);

        internal static IRuntimeMethodInfo GetTypicalMethodDefinition(IRuntimeMethodInfo method)
        {
            // SAFETY: To be audited
            unsafe
            {
                if (!IsTypicalMethodDefinition(method))
                {
                    GetTypicalMethodDefinition(IRuntimeMethodInfo.GetValue(method), ObjectHandleOnStack.Create(ref method));
                    GC.KeepAlive(method);
                }
            }

            return method;
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern unsafe int GetGenericParameterCount(RuntimeMethodHandleInternal method);

        internal static int GetGenericParameterCount(IRuntimeMethodInfo method)
        {
            // SAFETY: To be audited
            unsafe
            {
                return GetGenericParameterCount(IRuntimeMethodInfo.GetValue(method));
            }
        }

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "RuntimeMethodHandle_StripMethodInstantiation")]
        private static unsafe partial void StripMethodInstantiation(RuntimeMethodHandleInternal method, ObjectHandleOnStack outMethod);

        internal static IRuntimeMethodInfo StripMethodInstantiation(IRuntimeMethodInfo method)
        {
            IRuntimeMethodInfo strippedMethod = method;

            // SAFETY: To be audited
            unsafe
            {
                StripMethodInstantiation(IRuntimeMethodInfo.GetValue(method), ObjectHandleOnStack.Create(ref strippedMethod));
            }
            GC.KeepAlive(method);

            return strippedMethod;
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern unsafe bool IsDynamicMethod(RuntimeMethodHandleInternal method);

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "RuntimeMethodHandle_Destroy")]
        internal static unsafe partial void Destroy(RuntimeMethodHandleInternal method);

        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern unsafe Resolver GetResolver(RuntimeMethodHandleInternal method);

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "RuntimeMethodHandle_GetMethodBody")]
        private static unsafe partial void GetMethodBody(RuntimeMethodHandleInternal method, QCallTypeHandle declaringType, ObjectHandleOnStack result);

        internal static RuntimeMethodBody? GetMethodBody(IRuntimeMethodInfo method, RuntimeType declaringType)
        {
            RuntimeMethodBody? result = null;
            // SAFETY: To be audited
            unsafe
            {
                GetMethodBody(IRuntimeMethodInfo.GetValue(method), new QCallTypeHandle(ref declaringType), ObjectHandleOnStack.Create(ref result));
            }
            GC.KeepAlive(method);
            return result;
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern unsafe bool IsConstructor(RuntimeMethodHandleInternal method);

        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern unsafe bool IsAsyncMethod(RuntimeMethodHandleInternal method);

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern unsafe LoaderAllocator GetLoaderAllocatorInternal(RuntimeMethodHandleInternal method);

        internal static LoaderAllocator GetLoaderAllocator(RuntimeMethodHandleInternal method)
        {
            if (method.IsNullHandle())
            {
                throw new ArgumentNullException(SR.Arg_InvalidHandle);
            }

            // SAFETY: To be audited
            unsafe
            {
                return GetLoaderAllocatorInternal(method);
            }
        }
    }

    // This type is used to remove the expense of having a managed reference object that is dynamically
    // created when we can prove that we don't need that object. Use of this type requires code to ensure
    // that the underlying native resource is not freed.
    // Cases in which this may be used:
    //  1. When native code calls managed code passing one of these as a parameter
    //  2. When managed code acquires one of these from an RtFieldInfo, and ensure that the RtFieldInfo is preserved
    //     across the lifetime of the RuntimeFieldHandleInternal instance
    //  3. When another object is used to keep the RuntimeFieldHandleInternal alive.
    // When in doubt, do not use.
    internal struct RuntimeFieldHandleInternal
    {
        internal bool IsNullHandle()
        {
            return m_handle == IntPtr.Zero;
        }

        internal IntPtr Value => m_handle;

        internal RuntimeFieldHandleInternal(IntPtr value)
        {
            m_handle = value;
        }

        internal IntPtr m_handle;
    }

    internal interface IRuntimeFieldInfo
    {
        RuntimeFieldHandleInternal Value
        {
            get;
        }
    }

    internal sealed class RuntimeFieldInfoStub : IRuntimeFieldInfo
    {
        public RuntimeFieldInfoStub(RuntimeFieldHandleInternal fieldHandle, object keepalive)
        {
            m_keepalive = keepalive;
            m_fieldHandle = fieldHandle.Value;
        }

        private readonly object m_keepalive;

        // These unused variables are used to ensure that m_fieldHandle has same offset as RtFieldInfo.m_fieldHandle
#pragma warning disable CA1823, 414, 169, IDE0044
        private IntPtr m_b;
        private object? m_c;
        private object? m_d;
        private object? m_e;
        private object? m_f;
#pragma warning restore CA1823, 414, 169, IDE0044

        private IntPtr m_fieldHandle;

        RuntimeFieldHandleInternal IRuntimeFieldInfo.Value => new RuntimeFieldHandleInternal(m_fieldHandle);

        // implementation of CORINFO_HELP_FIELDDESC_TO_STUBRUNTIMEFIELD
        [StackTraceHidden]
        [DebuggerStepThrough]
        [DebuggerHidden]
        internal static object FromPtr(IntPtr pFD)
        {
            RuntimeFieldHandleInternal handle = new(pFD);
            return new RuntimeFieldInfoStub(handle, RuntimeFieldHandle.GetLoaderAllocator(handle));
        }
    }

    [NonVersionable]
    public partial struct RuntimeFieldHandle : IEquatable<RuntimeFieldHandle>, ISerializable
    {
        // Returns handle for interop with EE. The handle is guaranteed to be non-null.
        internal RuntimeFieldHandle GetNativeHandle() =>
            new RuntimeFieldHandle(m_ptr ?? throw new ArgumentNullException(null, SR.Arg_InvalidHandle));

        private readonly IRuntimeFieldInfo m_ptr;

        internal RuntimeFieldHandle(IRuntimeFieldInfo fieldInfo)
        {
            m_ptr = fieldInfo;
        }

        internal IRuntimeFieldInfo GetRuntimeFieldInfo()
        {
            return m_ptr;
        }

        public IntPtr Value => m_ptr != null ? m_ptr.Value.Value : IntPtr.Zero;

        internal bool IsNullHandle()
        {
            return m_ptr == null;
        }

        public override int GetHashCode()
        {
            return HashCode.Combine(Value);
        }

        public override bool Equals(object? obj)
        {
            if (obj is not RuntimeFieldHandle)
                return false;

            RuntimeFieldHandle handle = (RuntimeFieldHandle)obj;

            return handle.Value == Value;
        }

        public bool Equals(RuntimeFieldHandle handle)
        {
            return handle.Value == Value;
        }

        /// <summary>
        /// Returns a new <see cref="RuntimeFieldHandle"/> object created from a handle to a RuntimeFieldInfo.
        /// </summary>
        /// <param name="value">An IntPtr handle to a RuntimeFieldInfo to create a <see cref="RuntimeFieldHandle"/> object from.</param>
        /// <returns>A new <see cref="RuntimeFieldHandle"/> object that corresponds to the value parameter.</returns>
        public static RuntimeFieldHandle FromIntPtr(IntPtr value)
        {
            var handle = new RuntimeFieldHandleInternal(value);
            var fieldInfo = new RuntimeFieldInfoStub(handle, GetLoaderAllocator(handle));
            return new RuntimeFieldHandle(fieldInfo);
        }

        /// <summary>
        /// Returns the internal pointer representation of a <see cref="RuntimeFieldHandle"/> object.
        /// </summary>
        /// <param name="value">A <see cref="RuntimeFieldHandle"/> object to retrieve an internal pointer representation from.</param>
        /// <returns>An <see cref="IntPtr"/> object that represents a <see cref="RuntimeFieldHandle"/> object.</returns>
        public static IntPtr ToIntPtr(RuntimeFieldHandle value) => value.Value;

        public static bool operator ==(RuntimeFieldHandle left, RuntimeFieldHandle right) => left.Equals(right);

        public static bool operator !=(RuntimeFieldHandle left, RuntimeFieldHandle right) => !left.Equals(right);

        internal static string GetName(IRuntimeFieldInfo field)
        {
            string name = GetUtf8Name(field.Value).ToString();
            GC.KeepAlive(field);
            return name;
       }

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static unsafe extern void* GetUtf8NameInternal(RuntimeFieldHandleInternal field);

        // Since the returned string is a pointer into metadata, the caller should
        // ensure the passed in type is alive for at least as long as returned result is
        // needed.
        internal static MdUtf8String GetUtf8Name(RuntimeFieldHandleInternal field)
        {
            // SAFETY: To be audited
            unsafe
            {
                void* name = GetUtf8NameInternal(field);
                if (name is null)
                {
                    throw new BadImageFormatException();
                }
                return new MdUtf8String(name);
            }
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern unsafe FieldAttributes GetAttributes(RuntimeFieldHandleInternal field);

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static unsafe extern MethodTable* GetApproxDeclaringMethodTable(RuntimeFieldHandleInternal field);

        internal static RuntimeType GetApproxDeclaringType(RuntimeFieldHandleInternal field)
        {
            Debug.Assert(!field.IsNullHandle());
            // SAFETY: To be audited
            unsafe
            {
                MethodTable* pMT = GetApproxDeclaringMethodTable(field);
                Debug.Assert(pMT != null);

                return RuntimeTypeHandle.GetRuntimeType(pMT);
            }
        }

        internal static RuntimeType GetApproxDeclaringType(IRuntimeFieldInfo field)
        {
            RuntimeType type = GetApproxDeclaringType(field.Value);
            GC.KeepAlive(field);
            return type;
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern unsafe bool IsFastPathSupported(RtFieldInfo field);

        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern unsafe int GetInstanceFieldOffset(RtFieldInfo field);

        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern unsafe IntPtr GetStaticFieldAddress(RtFieldInfo field);

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "RuntimeFieldHandle_GetRVAFieldInfo")]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static unsafe partial bool GetRVAFieldInfo(RuntimeFieldHandleInternal field, out void* address, out uint size);

        internal static ref byte GetFieldDataReference(object target, RuntimeFieldInfo field)
        {
            ByteRef fieldDataRef = default;
            // SAFETY: To be audited
            unsafe
            {
                GetFieldDataReference(((RtFieldInfo)field).GetFieldDesc(), ObjectHandleOnStack.Create(ref target), ByteRefOnStack.Create(ref fieldDataRef));
            }
            Debug.Assert(!Unsafe.IsNullRef(ref fieldDataRef.Value));
            GC.KeepAlive(field);
            return ref fieldDataRef.Value;
        }

        internal static ref byte GetFieldDataReference(ref byte target, RuntimeFieldInfo field)
        {
            Debug.Assert(!Unsafe.IsNullRef(ref target));
            int offset;
            // SAFETY: To be audited
            unsafe
            {
                offset = GetInstanceFieldOffset((RtFieldInfo)field);
            }
            return ref Unsafe.AddByteOffset(ref target, offset);
        }

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "RuntimeFieldHandle_GetFieldDataReference")]
        private static unsafe partial void GetFieldDataReference(IntPtr fieldDesc, ObjectHandleOnStack target, ByteRefOnStack fieldDataRef);

        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern unsafe int GetToken(IntPtr fieldDesc);

        internal static int GetToken(RtFieldInfo field)
        {
            int tk;
            // SAFETY: To be audited
            unsafe
            {
                tk = GetToken(field.GetFieldDesc());
            }
            GC.KeepAlive(field);
            return tk;
        }

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "RuntimeFieldHandle_GetValue")]
        private static unsafe partial void GetValue(
            IntPtr fieldDesc,
            ObjectHandleOnStack instance,
            QCallTypeHandle fieldType,
            QCallTypeHandle declaringType,
            [MarshalAs(UnmanagedType.Bool)] ref bool isClassInitialized,
            ObjectHandleOnStack result);

        internal static object? GetValue(RtFieldInfo field, object? instance, RuntimeType fieldType, RuntimeType? declaringType, ref bool isClassInitialized)
        {
            if (field is null || fieldType is null)
            {
                throw new ArgumentNullException(SR.Arg_InvalidHandle);
            }

            object? result = null;
            // SAFETY: To be audited
            unsafe
            {
                GetValue(field.GetFieldDesc(), ObjectHandleOnStack.Create(ref instance), new QCallTypeHandle(ref fieldType), new QCallTypeHandle(ref declaringType!), ref isClassInitialized, ObjectHandleOnStack.Create(ref result));
            }
            GC.KeepAlive(field);
            return result;
        }

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "RuntimeFieldHandle_GetValueDirect")]
        private static unsafe partial void GetValueDirect(
            IntPtr fieldDesc,
            void* pTypedRef,
            QCallTypeHandle fieldType,
            QCallTypeHandle declaringType,
            ObjectHandleOnStack result);

        internal static object? GetValueDirect(RtFieldInfo field, RuntimeType fieldType, TypedReference typedRef, RuntimeType? contextType)
        {
            if (field is null || fieldType is null)
            {
                throw new ArgumentNullException(SR.Arg_InvalidHandle);
            }

            object? result = null;
            // SAFETY: To be audited
            unsafe
            {
                GetValueDirect(field.GetFieldDesc(), &typedRef, new QCallTypeHandle(ref fieldType), new QCallTypeHandle(ref contextType!), ObjectHandleOnStack.Create(ref result));
            }
            GC.KeepAlive(field);
            return result;
        }

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "RuntimeFieldHandle_SetValue")]
        private static unsafe partial void SetValue(
            IntPtr fieldDesc,
            ObjectHandleOnStack instance,
            ObjectHandleOnStack value,
            QCallTypeHandle fieldType,
            QCallTypeHandle declaringType,
            [MarshalAs(UnmanagedType.Bool)] ref bool isClassInitialized);

        internal static void SetValue(RtFieldInfo field, object? obj, object? value, RuntimeType fieldType, RuntimeType? declaringType, ref bool isClassInitialized)
        {
            if (field is null || fieldType is null)
            {
                throw new ArgumentNullException(SR.Arg_InvalidHandle);
            }

            // SAFETY: To be audited
            unsafe
            {
                SetValue(field.GetFieldDesc(), ObjectHandleOnStack.Create(ref obj), ObjectHandleOnStack.Create(ref value), new QCallTypeHandle(ref fieldType), new QCallTypeHandle(ref declaringType!), ref isClassInitialized);
            }
            GC.KeepAlive(field);
        }

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "RuntimeFieldHandle_SetValueDirect")]
        private static unsafe partial void SetValueDirect(
            IntPtr fieldDesc,
            void* pTypedRef,
            ObjectHandleOnStack value,
            QCallTypeHandle fieldType,
            QCallTypeHandle declaringType);

        internal static void SetValueDirect(RtFieldInfo field, RuntimeType fieldType, TypedReference typedRef, object? value, RuntimeType? contextType)
        {
            if (field is null || fieldType is null)
            {
                throw new ArgumentNullException(SR.Arg_InvalidHandle);
            }

            // SAFETY: To be audited
            unsafe
            {
                SetValueDirect(field.GetFieldDesc(), &typedRef, ObjectHandleOnStack.Create(ref value), new QCallTypeHandle(ref fieldType), new QCallTypeHandle(ref contextType!));
            }
            GC.KeepAlive(field);
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern unsafe RuntimeFieldHandleInternal GetStaticFieldForGenericType(RuntimeFieldHandleInternal field, MethodTable* pMT);

        internal static RuntimeFieldHandleInternal GetStaticFieldForGenericType(RuntimeFieldHandleInternal field, RuntimeType declaringType)
        {
            TypeHandle th = declaringType.GetNativeTypeHandle();
            Debug.Assert(!th.IsTypeDesc);
            // SAFETY: To be audited
            unsafe
            {
                return GetStaticFieldForGenericType(field, th.AsMethodTable());
            }
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern unsafe bool AcquiresContextFromThis(RuntimeFieldHandleInternal field);

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern unsafe LoaderAllocator GetLoaderAllocatorInternal(RuntimeFieldHandleInternal field);

        internal static LoaderAllocator GetLoaderAllocator(RuntimeFieldHandleInternal field)
        {
            if (field.IsNullHandle())
            {
                throw new ArgumentNullException(SR.Arg_InvalidHandle);
            }

            // SAFETY: To be audited
            unsafe
            {
                return GetLoaderAllocatorInternal(field);
            }
        }

        // ISerializable interface
        [Obsolete(Obsoletions.LegacyFormatterImplMessage, DiagnosticId = Obsoletions.LegacyFormatterImplDiagId, UrlFormat = Obsoletions.SharedUrlFormat)]
        [EditorBrowsable(EditorBrowsableState.Never)]
        public void GetObjectData(SerializationInfo info, StreamingContext context)
        {
            throw new PlatformNotSupportedException();
        }

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "RuntimeFieldHandle_GetEnCFieldAddr")]
        private static unsafe partial void* GetEnCFieldAddr(ObjectHandleOnStack tgt, void* pFD);

        // implementation of CORINFO_HELP_GETFIELDADDR
        [StackTraceHidden]
        [DebuggerStepThrough]
        [DebuggerHidden]
        internal static unsafe void* GetFieldAddr(object tgt, void* pFD)
        {
            void* addr;
            // SAFETY: To be audited
            unsafe
            {
                addr = GetEnCFieldAddr(ObjectHandleOnStack.Create(ref tgt), pFD);
            }
            if (addr == null)
                throw new NullReferenceException();
            return addr;
        }

        // implementation of CORINFO_HELP_GETSTATICFIELDADDR
        [StackTraceHidden]
        [DebuggerStepThrough]
        [DebuggerHidden]
        internal static unsafe void* GetStaticFieldAddr(void* pFD)
        {
            object? nullTarget = null;
            void* addr;
            // SAFETY: To be audited
            unsafe
            {
                addr = GetEnCFieldAddr(ObjectHandleOnStack.Create(ref nullTarget), pFD);
            }
            if (addr == null)
                throw new NullReferenceException();
            return addr;
        }
    }

    public partial struct ModuleHandle : IEquatable<ModuleHandle>
    {
        #region Public Static Members
        public static readonly ModuleHandle EmptyHandle;
        #endregion

        #region Private Data Members
        private readonly RuntimeModule m_ptr;
        #endregion

        #region Constructor
        internal ModuleHandle(RuntimeModule module)
        {
            m_ptr = module;
        }
        #endregion

        internal RuntimeModule GetRuntimeModule()
        {
            return m_ptr;
        }

        public override int GetHashCode()
        {
            return m_ptr != null ? m_ptr.GetHashCode() : 0;
        }

        public override bool Equals([NotNullWhen(true)] object? obj)
        {
            if (obj is not ModuleHandle)
                return false;

            ModuleHandle handle = (ModuleHandle)obj;

            return handle.m_ptr == m_ptr;
        }

        public bool Equals(ModuleHandle handle)
        {
            return handle.m_ptr == m_ptr;
        }

        public static bool operator ==(ModuleHandle left, ModuleHandle right) => left.Equals(right);

        public static bool operator !=(ModuleHandle left, ModuleHandle right) => !left.Equals(right);

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "ModuleHandle_GetDynamicMethod", StringMarshalling = StringMarshalling.Utf8)]
        private static unsafe partial void GetDynamicMethod(
            QCallModule module,
            string name,
            byte[] sig,
            int sigLen,
            ObjectHandleOnStack resolver,
            [MarshalAs(UnmanagedType.Bool)] bool isDiagnosticsHidden,
            ObjectHandleOnStack result);

        internal static IRuntimeMethodInfo GetDynamicMethod(RuntimeModule module, string name, byte[] sig,
            Resolver resolver, bool isDiagnosticsHidden)
        {
            IRuntimeMethodInfo? methodInfo = null;
            // SAFETY: To be audited
            unsafe
            {
                GetDynamicMethod(
                    new QCallModule(ref module),
                    name,
                    sig,
                    sig.Length,
                    ObjectHandleOnStack.Create(ref resolver),
                    isDiagnosticsHidden,
                    ObjectHandleOnStack.Create(ref methodInfo));
            }
            return methodInfo!;
        }

        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "ModuleHandle_GetToken")]
        [SuppressGCTransition]
        private static unsafe partial int GetToken(QCallModule module);

        internal static int GetToken(RuntimeModule module)
        {
            // SAFETY: To be audited
            unsafe
            {
                return GetToken(new QCallModule(ref module));
            }
        }

        private static void ValidateModulePointer(RuntimeModule module)
        {
            // Make sure we have a valid Module to resolve against.
            if (module is null)
            {
                // Local function to allow inlining of simple null check.
                ThrowInvalidOperationException();
            }

            [StackTraceHidden]
            [DoesNotReturn]
            static void ThrowInvalidOperationException() => throw new InvalidOperationException(SR.InvalidOperation_NullModuleHandle);
        }

        // SQL-CLR LKG9 Compiler dependency
        [RequiresUnreferencedCode("Trimming changes metadata tokens")]
        public RuntimeTypeHandle GetRuntimeTypeHandleFromMetadataToken(int typeToken) { return ResolveTypeHandle(typeToken); }
        [RequiresUnreferencedCode("Trimming changes metadata tokens")]
        public RuntimeTypeHandle ResolveTypeHandle(int typeToken) => ResolveTypeHandle(typeToken, null, null);
        [RequiresUnreferencedCode("Trimming changes metadata tokens")]
        public RuntimeTypeHandle ResolveTypeHandle(int typeToken, RuntimeTypeHandle[]? typeInstantiationContext, RuntimeTypeHandle[]? methodInstantiationContext)
        {
            RuntimeModule module = GetRuntimeModule();
            ValidateModulePointer(module);

            scoped ReadOnlySpan<IntPtr> typeInstantiationContextHandles = default;
            scoped ReadOnlySpan<IntPtr> methodInstantiationContextHandles = default;

            // defensive copy of user-provided array, per CopyRuntimeTypeHandles contract
            if (typeInstantiationContext?.Length > 0)
            {
                typeInstantiationContext = (RuntimeTypeHandle[]?)typeInstantiationContext.Clone();
                typeInstantiationContextHandles = RuntimeTypeHandle.CopyRuntimeTypeHandles(typeInstantiationContext, stackScratch: stackalloc IntPtr[8]);
            }
            if (methodInstantiationContext?.Length > 0)
            {
                methodInstantiationContext = (RuntimeTypeHandle[]?)methodInstantiationContext.Clone();
                methodInstantiationContextHandles = RuntimeTypeHandle.CopyRuntimeTypeHandles(methodInstantiationContext, stackScratch: stackalloc IntPtr[8]);
            }

            fixed (IntPtr* typeInstArgs = typeInstantiationContextHandles, methodInstArgs = methodInstantiationContextHandles)
            {
                try
                {
                    RuntimeType? type = null;
                    // SAFETY: To be audited
                    unsafe
                    {
                        ResolveType(new QCallModule(ref module), typeToken, typeInstArgs, typeInstantiationContextHandles.Length, methodInstArgs, methodInstantiationContextHandles.Length, ObjectHandleOnStack.Create(ref type));
                    }
                    GC.KeepAlive(typeInstantiationContext);
                    GC.KeepAlive(methodInstantiationContext);
                    return new RuntimeTypeHandle(type!);
                }
                catch (Exception)
                {
                    if (!module.MetadataImport.IsValidToken(typeToken))
                        throw new ArgumentOutOfRangeException(nameof(typeToken),
                            SR.Format(SR.Argument_InvalidToken, typeToken, new ModuleHandle(module)));
                    throw;
                }
            }
        }

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "ModuleHandle_ResolveType")]
        private static unsafe partial void ResolveType(QCallModule module,
                                                            int typeToken,
                                                            IntPtr* typeInstArgs,
                                                            int typeInstCount,
                                                            IntPtr* methodInstArgs,
                                                            int methodInstCount,
                                                            ObjectHandleOnStack type);

        // SQL-CLR LKG9 Compiler dependency
        [RequiresUnreferencedCode("Trimming changes metadata tokens")]
        public RuntimeMethodHandle GetRuntimeMethodHandleFromMetadataToken(int methodToken) { return ResolveMethodHandle(methodToken); }
        [RequiresUnreferencedCode("Trimming changes metadata tokens")]
        public RuntimeMethodHandle ResolveMethodHandle(int methodToken) => ResolveMethodHandle(methodToken, null, null);
        [RequiresUnreferencedCode("Trimming changes metadata tokens")]
        public RuntimeMethodHandle ResolveMethodHandle(int methodToken, RuntimeTypeHandle[]? typeInstantiationContext, RuntimeTypeHandle[]? methodInstantiationContext)
        {
            RuntimeModule module = GetRuntimeModule();
            // defensive copy of user-provided array, per CopyRuntimeTypeHandles contract
            typeInstantiationContext = (RuntimeTypeHandle[]?)typeInstantiationContext?.Clone();
            methodInstantiationContext = (RuntimeTypeHandle[]?)methodInstantiationContext?.Clone();

            ReadOnlySpan<IntPtr> typeInstantiationContextHandles = RuntimeTypeHandle.CopyRuntimeTypeHandles(typeInstantiationContext, stackScratch: stackalloc IntPtr[8]);
            ReadOnlySpan<IntPtr> methodInstantiationContextHandles = RuntimeTypeHandle.CopyRuntimeTypeHandles(methodInstantiationContext, stackScratch: stackalloc IntPtr[8]);

            RuntimeMethodHandleInternal handle = ResolveMethodHandleInternal(module, methodToken, typeInstantiationContextHandles, methodInstantiationContextHandles);
            IRuntimeMethodInfo retVal = new RuntimeMethodInfoStub(handle, RuntimeMethodHandle.GetLoaderAllocator(handle));
            GC.KeepAlive(typeInstantiationContext);
            GC.KeepAlive(methodInstantiationContext);
            return new RuntimeMethodHandle(retVal);
        }

        internal static RuntimeMethodHandleInternal ResolveMethodHandleInternal(RuntimeModule module, int methodToken, ReadOnlySpan<IntPtr> typeInstantiationContext, ReadOnlySpan<IntPtr> methodInstantiationContext)
        {
            ValidateModulePointer(module);

            try
            {
                fixed (IntPtr* typeInstArgs = typeInstantiationContext, methodInstArgs = methodInstantiationContext)
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        return ResolveMethod(new QCallModule(ref module), methodToken, typeInstArgs, typeInstantiationContext.Length, methodInstArgs, methodInstantiationContext.Length);
                    }
                }
            }
            catch (Exception)
            {
                if (!module.MetadataImport.IsValidToken(methodToken))
                    throw new ArgumentOutOfRangeException(nameof(methodToken),
                        SR.Format(SR.Argument_InvalidToken, methodToken, new ModuleHandle(module)));
                throw;
            }
        }

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "ModuleHandle_ResolveMethod")]
        private static unsafe partial RuntimeMethodHandleInternal ResolveMethod(QCallModule module,
                                                        int methodToken,
                                                        IntPtr* typeInstArgs,
                                                        int typeInstCount,
                                                        IntPtr* methodInstArgs,
                                                        int methodInstCount);

        // SQL-CLR LKG9 Compiler dependency
        [RequiresUnreferencedCode("Trimming changes metadata tokens")]
        public RuntimeFieldHandle GetRuntimeFieldHandleFromMetadataToken(int fieldToken) { return ResolveFieldHandle(fieldToken); }
        [RequiresUnreferencedCode("Trimming changes metadata tokens")]
        public RuntimeFieldHandle ResolveFieldHandle(int fieldToken) => ResolveFieldHandle(fieldToken, null, null);
        [RequiresUnreferencedCode("Trimming changes metadata tokens")]
        public RuntimeFieldHandle ResolveFieldHandle(int fieldToken, RuntimeTypeHandle[]? typeInstantiationContext, RuntimeTypeHandle[]? methodInstantiationContext)
        {
            RuntimeModule module = GetRuntimeModule();
            ValidateModulePointer(module);

            scoped ReadOnlySpan<IntPtr> typeInstantiationContextHandles = default;
            scoped ReadOnlySpan<IntPtr> methodInstantiationContextHandles = default;

            // defensive copy of user-provided array, per CopyRuntimeTypeHandles contract
            if (typeInstantiationContext?.Length > 0)
            {
                typeInstantiationContext = (RuntimeTypeHandle[]?)typeInstantiationContext.Clone();
                typeInstantiationContextHandles = RuntimeTypeHandle.CopyRuntimeTypeHandles(typeInstantiationContext, stackScratch: stackalloc IntPtr[8]);
            }
            if (methodInstantiationContext?.Length > 0)
            {
                methodInstantiationContext = (RuntimeTypeHandle[]?)methodInstantiationContext.Clone();
                methodInstantiationContextHandles = RuntimeTypeHandle.CopyRuntimeTypeHandles(methodInstantiationContext, stackScratch: stackalloc IntPtr[8]);
            }

            fixed (IntPtr* typeInstArgs = typeInstantiationContextHandles, methodInstArgs = methodInstantiationContextHandles)
            {
                try
                {
                    IRuntimeFieldInfo? field = null;
                    // SAFETY: To be audited
                    unsafe
                    {
                        ResolveField(new QCallModule(ref module), fieldToken, typeInstArgs, typeInstantiationContextHandles.Length, methodInstArgs, methodInstantiationContextHandles.Length, ObjectHandleOnStack.Create(ref field));
                    }
                    GC.KeepAlive(typeInstantiationContext);
                    GC.KeepAlive(methodInstantiationContext);
                    return new RuntimeFieldHandle(field!);
                }
                catch (Exception)
                {
                    if (!module.MetadataImport.IsValidToken(fieldToken))
                        throw new ArgumentOutOfRangeException(nameof(fieldToken),
                            SR.Format(SR.Argument_InvalidToken, fieldToken, new ModuleHandle(module)));
                    throw;
                }
            }
        }

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "ModuleHandle_ResolveField")]
        private static unsafe partial void ResolveField(QCallModule module,
                                                      int fieldToken,
                                                      IntPtr* typeInstArgs,
                                                      int typeInstCount,
                                                      IntPtr* methodInstArgs,
                                                      int methodInstCount,
                                                      ObjectHandleOnStack retField);

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "ModuleHandle_GetModuleType")]
        internal static unsafe partial void GetModuleType(QCallModule handle, ObjectHandleOnStack type);

        internal static RuntimeType GetModuleType(RuntimeModule module)
        {
            RuntimeType? type = null;
            // SAFETY: To be audited
            unsafe
            {
                GetModuleType(new QCallModule(ref module), ObjectHandleOnStack.Create(ref type));
            }
            return type!;
        }

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "ModuleHandle_GetPEKind")]
        private static unsafe partial void GetPEKind(QCallModule handle, int* peKind, int* machine);

        // making this internal, used by Module.GetPEKind
        internal static void GetPEKind(RuntimeModule module, out PortableExecutableKinds peKind, out ImageFileMachine machine)
        {
            int lKind, lMachine;
            // SAFETY: To be audited
            unsafe
            {
                GetPEKind(new QCallModule(ref module), &lKind, &lMachine);
            }
            peKind = (PortableExecutableKinds)lKind;
            machine = (ImageFileMachine)lMachine;
        }

        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "ModuleHandle_GetMDStreamVersion")]
        [SuppressGCTransition]
        private static unsafe partial int GetMDStreamVersion(QCallModule module);

        internal static int GetMDStreamVersion(RuntimeModule module)
        {
            // SAFETY: To be audited
            unsafe
            {
                return GetMDStreamVersion(new QCallModule(ref module));
            }
        }

        public int MDStreamVersion => GetMDStreamVersion(GetRuntimeModule());
    }

    internal abstract class Resolver
    {
        internal struct CORINFO_EH_CLAUSE
        {
            internal int Flags;
            internal int TryOffset;
            internal int TryLength;
            internal int HandlerOffset;
            internal int HandlerLength;
            internal int ClassTokenOrFilterOffset;
        }

        // ILHeader info
        internal abstract RuntimeType? GetJitContext(out int securityControlFlags);
        internal abstract byte[] GetCodeInfo(out int stackSize, out int initLocals, out int EHCount);
        internal abstract byte[] GetLocalsSignature();
        internal abstract unsafe void GetEHInfo(int EHNumber, void* exception);
        internal abstract byte[]? GetRawEHInfo();
        // token resolution
        internal abstract string? GetStringLiteral(int token);
        internal abstract void ResolveToken(int token, out IntPtr typeHandle, out IntPtr methodHandle, out IntPtr fieldHandle);
        internal abstract byte[]? ResolveSignature(int token, int fromMethod);
        //
        internal abstract MethodInfo GetDynamicMethod();

        [UnmanagedCallersOnly]
        internal static unsafe void GetJitContext(Resolver* pResolver, int* pSecurityControlFlags, RuntimeType* ppResult, Exception* pException)
        {
            try
            {
                // SAFETY: To be audited
                unsafe
                {
                    *ppResult = pResolver->GetJitContext(out *pSecurityControlFlags);
                }
            }
            catch (Exception ex)
            {
                // SAFETY: To be audited
                unsafe
                {
                    *pException = ex;
                }
            }
        }

        [UnmanagedCallersOnly]
        internal static unsafe void GetCodeInfo(Resolver* pResolver, int* pStackSize, int* pInitLocals, int* pEHCount, byte[]* ppResult, Exception* pException)
        {
            try
            {
                // SAFETY: To be audited
                unsafe
                {
                    *ppResult = pResolver->GetCodeInfo(out *pStackSize, out *pInitLocals, out *pEHCount);
                }
            }
            catch (Exception ex)
            {
                // SAFETY: To be audited
                unsafe
                {
                    *pException = ex;
                }
            }
        }

        [UnmanagedCallersOnly]
        internal static unsafe void GetLocalsSignature(Resolver* pResolver, byte[]* ppResult, Exception* pException)
        {
            try
            {
                // SAFETY: To be audited
                unsafe
                {
                    *ppResult = pResolver->GetLocalsSignature();
                }
            }
            catch (Exception ex)
            {
                // SAFETY: To be audited
                unsafe
                {
                    *pException = ex;
                }
            }
        }

        [UnmanagedCallersOnly]
        internal static unsafe void GetStringLiteral(Resolver* pResolver, int token, string* ppResult, Exception* pException)
        {
            try
            {
                // SAFETY: To be audited
                unsafe
                {
                    *ppResult = pResolver->GetStringLiteral(token);
                }
            }
            catch (Exception ex)
            {
                // SAFETY: To be audited
                unsafe
                {
                    *pException = ex;
                }
            }
        }

        [UnmanagedCallersOnly]
        internal static unsafe void ResolveToken(Resolver* pResolver, int token, IntPtr* pTypeHandle, IntPtr* pMethodHandle, IntPtr* pFieldHandle, Exception* pException)
        {
            try
            {
                // SAFETY: To be audited
                unsafe
                {
                    pResolver->ResolveToken(token, out *pTypeHandle, out *pMethodHandle, out *pFieldHandle);
                }
            }
            catch (Exception ex)
            {
                // SAFETY: To be audited
                unsafe
                {
                    *pException = ex;
                }
            }
        }

        [UnmanagedCallersOnly]
        internal static unsafe void ResolveSignature(Resolver* pResolver, int token, int fromMethod, byte[]* ppResult, Exception* pException)
        {
            try
            {
                // SAFETY: To be audited
                unsafe
                {
                    *ppResult = pResolver->ResolveSignature(token, fromMethod);
                }
            }
            catch (Exception ex)
            {
                // SAFETY: To be audited
                unsafe
                {
                    *pException = ex;
                }
            }
        }

        [UnmanagedCallersOnly]
        internal static unsafe void GetEHInfo(Resolver* pResolver, int EHNumber, byte[]* ppRawEHInfo, void* parsedEHInfo, Exception* pException)
        {
            try
            {
                byte[]? rawEHInfo;
                // SAFETY: To be audited
                unsafe
                {
                    rawEHInfo = pResolver->GetRawEHInfo();
                }
                if (rawEHInfo != null)
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        *ppRawEHInfo = rawEHInfo;
                    }
                }
                else
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        *ppRawEHInfo = null;
                        pResolver->GetEHInfo(EHNumber, parsedEHInfo);
                    }
                }
            }
            catch (Exception ex)
            {
                // SAFETY: To be audited
                unsafe
                {
                    *pException = ex;
                }
            }
        }
    }
}
