// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace System
{
    internal static class GC
    {
        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern int GetMaxGeneration();

        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern int _CollectionCount(int generation, bool getSpecialGCCount);

        [DllImport(RuntimeImports.RuntimeLibrary, EntryPoint = "GC_Collect")]
        internal static extern void CollectCore(int generation, InternalGCCollectionMode mode, Interop.BOOL lowMemoryP = Interop.BOOL.FALSE);

        [DllImport(RuntimeImports.RuntimeLibrary, EntryPoint = "GC_RegisterFrozenSegment")]
        internal static extern unsafe IntPtr RegisterFrozenSegment(void* pSegmentStart, nuint allocSize, nuint commitSize, nuint reservedSize);

        // Fetch next object which needs finalization or return null if we've reached the end of the list.
        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern object GetNextFinalizableObject();

        // Block the current thread until at least one object needs to be finalized (returns true) or
        // memory is low (returns false and the finalizer thread should initiate a garbage collection).
        [DllImport(RuntimeImports.RuntimeLibrary, EntryPoint = "GC_WaitForFinalizerRequest")]
        internal static extern uint WaitForFinalizerRequest();

        // Indicate that the current round of finalizations is complete.
        [DllImport(RuntimeImports.RuntimeLibrary, EntryPoint = "GC_SignalFinalizationComplete")]
        internal static extern void SignalFinalizationComplete(uint fCount, int observedFullGcCount);
    }
}
