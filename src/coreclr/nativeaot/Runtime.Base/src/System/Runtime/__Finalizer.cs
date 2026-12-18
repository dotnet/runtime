// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;

//
// Runs finalizers on a dedicated thread, or through a current-thread callback without multithreading.
//

namespace System.Runtime
{
    // We choose this name to avoid clashing with any future public class with the name Finalizer.
    internal static class __Finalizer
    {
        [UnmanagedCallersOnly(EntryPoint = "ProcessFinalizers")]
        public static void ProcessFinalizers()
        {
            while (true)
            {
                ProcessFinalizersWorkerIteration();
            }
        }

#if !FEATURE_MULTITHREADING
        [UnmanagedCallersOnly(EntryPoint = "ProcessFinalizersWorkerIteration")]
        public static void RunFinalizerIteration()
        {
            ProcessFinalizersWorkerIteration();
        }
#endif

        private static void ProcessFinalizersWorkerIteration()
        {
            // Wait until there's some work to be done. If true is returned we should finalize objects,
            // otherwise memory is low and we should initiate a collection.
            // SAFETY: To be audited
            unsafe
            {
                if (GC.WaitForFinalizerRequest() != 0)
                {
                    int observedFullGcCount = GC._CollectionCount(GC.GetMaxGeneration(), false);
                    uint finalizerCount = DrainQueue();

                    // Anyone waiting to drain the Q can now wake up.  Note that there is a
                    // race in that another thread starting a drain, as we leave a drain, may
                    // consider itself satisfied by the drain that just completed.
                    // Thus we include the Full GC count that we have certainly observed.
                    GC.SignalFinalizationComplete(finalizerCount, observedFullGcCount);
                }
                else
                {
                    // GC.WaitForFinalizerRequest() returned false and indicated that memory is low. We help
                    // out by initiating a garbage collection and then go back to waiting for another request.
                    GC.CollectCore(0, InternalGCCollectionMode.Blocking, lowMemoryP: Interop.BOOL.TRUE);
                }
            }
        }

        // Do not inline this method -- we do not want to accidentally have any temps in ProcessFinalizers which contain
        // objects that came off of the finalizer queue.  If such temps were reported across the duration of the
        // finalizer thread wait operation, it could cause unpredictable behavior with weak handles.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static uint DrainQueue()
        {
            uint finalizerCount = 0;
            // Drain the queue of finalizable objects.
            while (true)
            {
                object target;
                // SAFETY: To be audited
                unsafe
                {
                    target = GC.GetNextFinalizableObject();
                }
                if (target is null)
                    return finalizerCount;

                finalizerCount++;

                try
                {
                    // Call the finalizer on the current target object.
                    // SAFETY: To be audited
                    unsafe
                    {
                        ((delegate*<object, void>)target.GetMethodTable()->FinalizerCode)(target);
                    }
                }
                catch (Exception ex) when (ExceptionHandling.IsHandledByGlobalHandler(ex))
                {
                    // the handler returned "true" means the exception is now "handled" and we should continue.
                }
            }
        }
    }
}
