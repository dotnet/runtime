// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Threading;
using System.Runtime.CompilerServices;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;

namespace System.Runtime.InteropServices
{
    /// <summary>
    /// Class for managing wrappers of COM IUnknown types.
    /// </summary>
    public abstract partial class ComWrappers
    {
        /// <summary>
        /// Get the runtime provided IUnknown implementation.
        /// </summary>
        /// <param name="fpQueryInterface">Function pointer to QueryInterface.</param>
        /// <param name="fpAddRef">Function pointer to AddRef.</param>
        /// <param name="fpRelease">Function pointer to Release.</param>
        public static void GetIUnknownImpl(out IntPtr fpQueryInterface, out IntPtr fpAddRef, out IntPtr fpRelease)
        {
            // SAFETY: To be audited
            unsafe
            {
                GetIUnknownImplInternal(out fpQueryInterface, out fpAddRef, out fpRelease);
            }
        }

        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "ComWrappers_GetIUnknownImpl")]
        [SuppressGCTransition]
        private static unsafe partial void GetIUnknownImplInternal(out IntPtr fpQueryInterface, out IntPtr fpAddRef, out IntPtr fpRelease);

        internal static unsafe void GetUntrackedIUnknownImpl(out delegate* unmanaged[MemberFunction]<IntPtr, uint> fpAddRef, out delegate* unmanaged[MemberFunction]<IntPtr, uint> fpRelease)
        {
            // SAFETY: To be audited
            unsafe
            {
                fpAddRef = fpRelease = GetUntrackedAddRefRelease();
            }
        }

        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "ComWrappers_GetUntrackedAddRefRelease")]
        [SuppressGCTransition]
        private static unsafe partial delegate* unmanaged[MemberFunction]<IntPtr, uint> GetUntrackedAddRefRelease();

        internal static IntPtr DefaultIUnknownVftblPtr { get; } = CreateDefaultIUnknownVftbl();
        internal static IntPtr TaggedImplVftblPtr { get; } = CreateTaggedImplVftbl();
        internal static IntPtr DefaultIReferenceTrackerTargetVftblPtr { get; } = CreateDefaultIReferenceTrackerTargetVftbl();

        private static IntPtr CreateDefaultIUnknownVftbl()
        {
            IntPtr* vftbl = (IntPtr*)RuntimeHelpers.AllocateTypeAssociatedMemory(typeof(ComWrappers), 3 * sizeof(IntPtr));
            // SAFETY: To be audited
            unsafe
            {
                GetIUnknownImpl(out vftbl[0], out vftbl[1], out vftbl[2]);
            }
            return (IntPtr)vftbl;
        }

        private static IntPtr CreateTaggedImplVftbl()
        {
            IntPtr* vftbl = (IntPtr*)RuntimeHelpers.AllocateTypeAssociatedMemory(typeof(ComWrappers), 4 * sizeof(IntPtr));
            // SAFETY: To be audited
            unsafe
            {
                GetIUnknownImpl(out vftbl[0], out vftbl[1], out vftbl[2]);
                vftbl[3] = GetTaggedImplCurrentVersion();
            }
            return (IntPtr)vftbl;
        }

        internal static int CallICustomQueryInterface(ManagedObjectWrapperHolder holder, ref Guid iid, out IntPtr ppObject)
        {
            if (holder.WrappedObject is ICustomQueryInterface customQueryInterface)
            {
                return (int)customQueryInterface.GetInterface(ref iid, out ppObject);
            }

            ppObject = IntPtr.Zero;
            return -1; // See TryInvokeICustomQueryInterfaceResult
        }

        [UnmanagedCallersOnly]
        private static unsafe int CallICustomQueryInterface(ManagedObjectWrapperHolder* pHolder, Guid* pIid, IntPtr* ppObject, Exception* pException)
        {
            try
            {
                // SAFETY: To be audited
                unsafe
                {
                    return CallICustomQueryInterface(*pHolder, ref *pIid, out *ppObject);
                }
            }
            catch (Exception ex)
            {
                // SAFETY: To be audited
                unsafe
                {
                    *pException = ex;
                }
                return -1; // See TryInvokeICustomQueryInterfaceResult.FailedToInvoke
            }
        }

        internal static IntPtr GetOrCreateComInterfaceForObjectWithGlobalMarshallingInstance(object obj)
        {
            if (s_globalInstanceForMarshalling == null)
            {
                return IntPtr.Zero;
            }

            try
            {
                return ComInterfaceForObject(obj);
            }
            catch (ArgumentException)
            {
                // We've failed to create a COM interface for the object.
                // Fallback to built-in COM.
                return IntPtr.Zero;
            }
        }

        [UnmanagedCallersOnly]
        private static unsafe void GetOrCreateComInterfaceForObjectWithGlobalMarshallingInstance(object* pObj, IntPtr* pResult, Exception* pException)
        {
            try
            {
                // SAFETY: To be audited
                unsafe
                {
                    *pResult = GetOrCreateComInterfaceForObjectWithGlobalMarshallingInstance(*pObj);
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

        internal static object? GetOrCreateObjectForComInstanceWithGlobalMarshallingInstance(IntPtr comObject, CreateObjectFlags flags)
        {
            if (s_globalInstanceForMarshalling == null)
            {
                return null;
            }

            try
            {
                return ComObjectForInterface(comObject, flags);
            }
            catch (ArgumentNullException)
            {
                // We've failed to create a managed object for the COM instance.
                // Fallback to built-in COM.
                return null;
            }
        }

        [UnmanagedCallersOnly]
        private static unsafe void GetOrCreateObjectForComInstanceWithGlobalMarshallingInstance(IntPtr comObject, int flags, object* pResult, Exception* pException)
        {
            try
            {
                // SAFETY: To be audited
                unsafe
                {
                    *pResult = GetOrCreateObjectForComInstanceWithGlobalMarshallingInstance(comObject, (CreateObjectFlags)flags);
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

        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "ComWrappers_GetIReferenceTrackerTargetVftbl")]
        [SuppressGCTransition]
        private static unsafe partial IntPtr GetDefaultIReferenceTrackerTargetVftbl();

        private static IntPtr CreateDefaultIReferenceTrackerTargetVftbl()
        {
            // SAFETY: To be audited
            unsafe
            {
                return GetDefaultIReferenceTrackerTargetVftbl();
            }
        }

        private static IntPtr GetTaggedImplCurrentVersion()
        {
            // SAFETY: To be audited
            unsafe
            {
                return GetTaggedImpl();
            }
        }

        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "ComWrappers_GetTaggedImpl")]
        [SuppressGCTransition]
        private static unsafe partial IntPtr GetTaggedImpl();

        internal sealed partial class ManagedObjectWrapperHolder
        {
            [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
            [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "ComWrappers_RegisterIsRootedCallback")]
            private static unsafe partial void RegisterIsRootedCallback();
        }
    }
}
