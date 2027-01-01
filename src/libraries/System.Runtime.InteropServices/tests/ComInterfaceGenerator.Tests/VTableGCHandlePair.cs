// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace ComInterfaceGenerator.Tests
{
    public class VTableGCHandlePair<TUnmanagedInterface> : IUnmanagedObjectUnwrapper
        where TUnmanagedInterface : IUnmanagedInterfaceType
    {
        public static unsafe void* Allocate(TUnmanagedInterface obj)
        {
            void** unmanaged = (void**)NativeMemory.Alloc((nuint)sizeof(void*) * 2);
            // SAFETY: To be audited
            unsafe
            {
                unmanaged[0] = TUnmanagedInterface.VirtualMethodTableManagedImplementation;
                unmanaged[1] = (void*)GCHandle.ToIntPtr(GCHandle.Alloc(obj));
            }
            return unmanaged;
        }

        public static unsafe void Free(void* pair)
        {
            // SAFETY: To be audited
            unsafe
            {
                GCHandle.FromIntPtr((nint)((void**)pair)[1]).Free();
            }
            NativeMemory.Free(pair);
        }

        public static unsafe TUnmanagedInterface GetObject(void* pair)
        {
            // SAFETY: To be audited
            unsafe
            {
                return (TUnmanagedInterface)GCHandle.FromIntPtr((nint)((void**)pair)[1]).Target;
            }
        }

        static unsafe object IUnmanagedObjectUnwrapper.GetObjectForUnmanagedWrapper(void* ptr)
        {
            // SAFETY: To be audited
            unsafe
            {
                return (TUnmanagedInterface)GCHandle.FromIntPtr((nint)((void**)ptr)[1]).Target;
            }
        }
    }
}
