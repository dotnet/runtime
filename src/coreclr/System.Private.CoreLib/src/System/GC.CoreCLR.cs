// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

/*============================================================
** Purpose: Exposes features of the Garbage Collector through
** the class libraries.  This is a class which cannot be
** instantiated.
===========================================================*/

using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Runtime.Versioning;
using System.Threading;

namespace System
{
    /// <summary>Specifies the behavior for a forced garbage collection.</summary>
    public enum GCCollectionMode
    {
        /// <summary>The default setting for this enumeration, which is currently <see cref="Forced" />.</summary>
        Default = 0,

        /// <summary>Forces the garbage collection to occur immediately.</summary>
        Forced = 1,

        /// <summary>Allows the garbage collector to determine whether the current time is optimal to reclaim objects.</summary>
        Optimized = 2,

        /// <summary>Requests that the garbage collector decommit as much memory as possible.</summary>
        Aggressive = 3,
    }

    // !!!!!!!!!!!!!!!!!!!!!!!
    // make sure you change the def in gc\gcinterface.h
    // if you change this!
    internal enum InternalGCCollectionMode
    {
        NonBlocking = 0x00000001,
        Blocking = 0x00000002,
        Optimized = 0x00000004,
        Compacting = 0x00000008,
        Aggressive = 0x00000010,
    }

    // !!!!!!!!!!!!!!!!!!!!!!!
    // make sure you change the def in gc\gcinterface.h
    // if you change this!
    public enum GCNotificationStatus
    {
        Succeeded = 0,
        Failed = 1,
        Canceled = 2,
        Timeout = 3,
        NotApplicable = 4
    }

    public static partial class GC
    {
        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern unsafe void GetMemoryInfo(GCMemoryInfoData data, int kind);

        /// <summary>Gets garbage collection memory information.</summary>
        /// <returns>An object that contains information about the garbage collector's memory usage.</returns>
        public static GCMemoryInfo GetGCMemoryInfo() => GetGCMemoryInfo(GCKind.Any);

        /// <summary>Gets garbage collection memory information.</summary>
        /// <param name="kind">The kind of collection for which to retrieve memory information.</param>
        /// <returns>An object that contains information about the garbage collector's memory usage.</returns>
        public static GCMemoryInfo GetGCMemoryInfo(GCKind kind)
        {
            if ((kind < GCKind.Any) || (kind > GCKind.Background))
            {
                throw new ArgumentOutOfRangeException(nameof(kind),
                                      SR.Format(
                                          SR.ArgumentOutOfRange_Bounds_Lower_Upper,
                                          GCKind.Any,
                                          GCKind.Background));
            }

            var data = new GCMemoryInfoData();
            // SAFETY: To be audited
            unsafe
            {
                GetMemoryInfo(data, (int)kind);
            }
            return new GCMemoryInfo(data);
        }

        /// <safety>The runtime only asserts that the sizes are in range and then subtracts them as unsigned values, so
        /// the caller must pass a positive <paramref name="totalSize"/> and a <paramref name="lohSize"/> that does not
        /// exceed it. <see cref="StartNoGCRegionWorker(long, bool, long, bool)"/> is the audited entry point that
        /// validates both.</safety>
        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "GC_StartNoGCRegion")]
        internal static unsafe partial int StartNoGCRegion(long totalSize, [MarshalAs(UnmanagedType.Bool)] bool lohSizeKnown, long lohSize, [MarshalAs(UnmanagedType.Bool)] bool disallowFullBlockingGC);

        // SAFETY: Ends the no-GC region only if one is in progress.
        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "GC_EndNoGCRegion")]
        internal static safe partial int EndNoGCRegionInternal();

        // keep in sync with GC_ALLOC_FLAGS in gcinterface.h
        internal enum GC_ALLOC_FLAGS
        {
            GC_ALLOC_NO_FLAGS = 0,
            GC_ALLOC_ZEROING_OPTIONAL = 16,
            GC_ALLOC_PINNED_OBJECT_HEAP = 64,
        };

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "GC_AllocateNewArray")]
        private static unsafe partial void AllocateNewArray(IntPtr typeHandlePtr, int length, GC_ALLOC_FLAGS flags, ObjectHandleOnStack ret);

        // SAFETY: Reads GC statistics.
        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "GC_GetTotalMemory")]
        private static safe partial long GetTotalMemory();

        /// <safety>The runtime only asserts that <paramref name="generation"/> is at least -1 before handing it to the
        /// GC, so the caller must not pass a smaller value. <see cref="Collect(int, GCCollectionMode, bool, bool, bool)"/>
        /// is the audited entry point that validates it.</safety>
        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "GC_Collect")]
        private static unsafe partial void CollectCore(int generation, int mode, [MarshalAs(UnmanagedType.U1)] bool lowMemoryPressure);

        // SAFETY: Reads configuration set during runtime initialization.
        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern safe int GetMaxGeneration();

        /// <safety>The GC indexes its per-generation tables with <paramref name="generation"/> and the runtime only
        /// asserts that it is non-negative, so the caller must not pass a negative value.
        /// <see cref="CollectionCount(int)"/> is the audited entry point that validates it.</safety>
        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern unsafe int _CollectionCount(int generation, int getSpecialGCCount);

        // SAFETY: Reads configuration set during runtime initialization.
        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern safe ulong GetSegmentSize();

        // SAFETY: Reads GC statistics.
        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern safe int GetLastGCPercentTimeInGC();

        /// <safety>The GC indexes its generation-size table with <paramref name="gen"/> without bounds-checking it, so
        /// the caller must pass an existing generation number.</safety>
        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern unsafe ulong GetGenerationSize(int gen);

        // SAFETY: Reads GC statistics.
        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern safe long GetCurrentObjSize();

        // SAFETY: Reads a clock.
        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern safe long GetGCNow();

        // SAFETY: Reads GC statistics.
        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern safe long GetLastGCStartTime();

        // SAFETY: Reads GC statistics.
        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern safe long GetLastGCDuration();

        // Returns the generation that obj is currently in.
        //
        public static int GetGeneration(object obj)
        {
            ArgumentNullException.ThrowIfNull(obj);
            // SAFETY: To be audited
            unsafe
            {
                return GetObjectGeneration(obj);
            }
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern unsafe int GetObjectGeneration(object obj);

        // Forces a collection of all generations from 0 through Generation.
        //
        public static void Collect(int generation)
        {
            Collect(generation, GCCollectionMode.Default);
        }

        // Garbage Collect all generations.
        //
        public static void Collect()
        {
            // -1 says to GC all generations.
            // SAFETY: To be audited
            unsafe
            {
                CollectCore(-1, (int)InternalGCCollectionMode.Blocking, lowMemoryPressure: false);
            }
        }

        public static void Collect(int generation, GCCollectionMode mode)
        {
            Collect(generation, mode, true);
        }

        public static void Collect(int generation, GCCollectionMode mode, bool blocking)
        {
            bool aggressive = generation == MaxGeneration && mode == GCCollectionMode.Aggressive;
            Collect(generation, mode, blocking, compacting: aggressive);
        }

        public static void Collect(int generation, GCCollectionMode mode, bool blocking, bool compacting)
        {
            Collect(generation, mode, blocking, compacting, lowMemoryPressure: false);
        }

        internal static void Collect(int generation, GCCollectionMode mode, bool blocking, bool compacting, bool lowMemoryPressure)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(generation);

            if ((mode < GCCollectionMode.Default) || (mode > GCCollectionMode.Aggressive))
            {
                throw new ArgumentOutOfRangeException(nameof(mode), SR.ArgumentOutOfRange_Enum);
            }

            int iInternalModes = 0;

            if (mode == GCCollectionMode.Optimized)
            {
                iInternalModes |= (int)InternalGCCollectionMode.Optimized;
            }
            else if (mode == GCCollectionMode.Aggressive)
            {
                iInternalModes |= (int)InternalGCCollectionMode.Aggressive;
                if (generation != MaxGeneration)
                {
                    throw new ArgumentException(SR.Argument_AggressiveGCRequiresMaxGeneration, nameof(generation));
                }
                if (!blocking)
                {
                    throw new ArgumentException(SR.Argument_AggressiveGCRequiresBlocking, nameof(blocking));
                }
                if (!compacting)
                {
                    throw new ArgumentException(SR.Argument_AggressiveGCRequiresCompacting, nameof(compacting));
                }
            }

            if (compacting)
            {
                iInternalModes |= (int)InternalGCCollectionMode.Compacting;
            }

            if (blocking)
            {
                iInternalModes |= (int)InternalGCCollectionMode.Blocking;
            }
            else if (!compacting)
            {
                iInternalModes |= (int)InternalGCCollectionMode.NonBlocking;
            }

            // SAFETY: To be audited
            unsafe
            {
                CollectCore(generation, (int)iInternalModes, lowMemoryPressure);
            }
        }

        public static int CollectionCount(int generation)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(generation);
            // SAFETY: To be audited
            unsafe
            {
                return _CollectionCount(generation, 0);
            }
        }

        // This method DOES NOT DO ANYTHING in and of itself.  It's used to
        // prevent a finalizable object from losing any outstanding references
        // a touch too early.  The JIT is very aggressive about keeping an
        // object's lifetime to as small a window as possible, to the point
        // where a 'this' pointer isn't considered live in an instance method
        // unless you read a value from the instance.  So for finalizable
        // objects that store a handle or pointer and provide a finalizer that
        // cleans them up, this can cause subtle race conditions with the finalizer
        // thread.  This isn't just about handles - it can happen with just
        // about any finalizable resource.
        //
        // Users should insert a call to this method right after the last line
        // of their code where their code still needs the object to be kept alive.
        // The object which reference is passed into this method will not
        // be eligible for collection until the call to this method happens.
        // Once the call to this method has happened the object may immediately
        // become eligible for collection. Here is an example:
        //
        // "...all you really need is one object with a Finalize method, and a
        // second object with a Close/Dispose/Done method.  Such as the following
        // contrived example:
        //
        // class Foo {
        //    Stream stream = ...;
        //    protected void Finalize() { stream.Close(); }
        //    void Problem() { stream.MethodThatSpansGCs(); }
        //    static void Main() { new Foo().Problem(); }
        // }
        //
        //
        // In this code, Foo will be finalized in the middle of
        // stream.MethodThatSpansGCs, thus closing a stream still in use."
        //
        // If we insert a call to GC.KeepAlive(this) at the end of Problem(), then
        // Foo doesn't get finalized and the stream stays open.
        [MethodImpl(MethodImplOptions.NoInlining)] // disable optimizations
        [Intrinsic]
        public static void KeepAlive(object? obj)
        {
        }

        // Returns the generation in which wo currently resides.
        //
        public static int GetGeneration(WeakReference wo)
        {
            // Note - This throws an NRE if given a null weak reference.
            object? obj = GCHandle.GetTarget(wo.WeakHandle);
            KeepAlive(wo);

            ArgumentNullException.ThrowIfNull(obj, nameof(wo));

            return GetGeneration(obj);
        }

        // Returns the maximum GC generation.  Currently assumes only 1 heap.
        //
        public static int MaxGeneration => GetMaxGeneration();

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "GC_GetNextFinalizableObject")]
        private static unsafe partial void* GetNextFinalizeableObject(ObjectHandleOnStack target);

        [UnmanagedCallersOnly]
        private static uint RunFinalizers()
        {
            Thread currentThread = Thread.CurrentThread;

            uint count = 0;
            while (true)
            {
                object? target = null;
                void* fptr;
                // SAFETY: To be audited
                unsafe
                {
                    fptr = GetNextFinalizeableObject(ObjectHandleOnStack.Create(ref target));
                }
                if (fptr == null)
                    break;

                try
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        ((delegate*<object, void>)fptr)(target!);
                    }
                }
                catch (Exception ex) when (ExceptionHandling.IsHandledByGlobalHandler(ex))
                {
                    // the handler returned "true" means the exception is now "handled" and we should continue.
                }

                currentThread.ResetFinalizerThread();
                count++;
            }

            return count;
        }

        // SAFETY: Blocks until pending finalizers have run.
        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "GC_WaitForPendingFinalizers")]
        private static safe partial void WaitForPendingFinalizersInternal();

        public static void WaitForPendingFinalizers()
        {
            // QCalls can not be exposed directly, need to wrap it.
            WaitForPendingFinalizersInternal();
        }

        // Indicates that the system should not call the Finalize() method on
        // an object that would normally require this call.
        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern unsafe void SuppressFinalizeInternal(object o);

        public static void SuppressFinalize(object obj)
        {
            ArgumentNullException.ThrowIfNull(obj);

            // SAFETY: To be audited
            unsafe
            {
                MethodTable* pMT = RuntimeHelpers.GetMethodTable(obj);
                if (pMT->HasFinalizer)
                {
                    SuppressFinalizeInternal(obj);
                }
            }
        }

        // Indicates that the system should call the Finalize() method on an object
        // for which SuppressFinalize has already been called. The other situation
        // where calling ReRegisterForFinalize is useful is inside a finalizer that
        // needs to resurrect itself or an object that it references.
        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "GC_ReRegisterForFinalize")]
        private static unsafe partial void ReRegisterForFinalize(ObjectHandleOnStack o);

        public static void ReRegisterForFinalize(object obj)
        {
            ArgumentNullException.ThrowIfNull(obj);

            // SAFETY: To be audited
            unsafe
            {
                MethodTable* pMT = RuntimeHelpers.GetMethodTable(obj);
                if (pMT->HasFinalizer)
                {
                    ReRegisterForFinalize(ObjectHandleOnStack.Create(ref obj));
                }
            }

            // GC.KeepAlive(obj) not required. pMT kept alive via ObjectHandleOnStack
        }

        // Returns the total number of bytes currently in use by live objects in
        // the GC heap.  This does not return the total size of the GC heap, but
        // only the live objects in the GC heap.
        //
        public static long GetTotalMemory(bool forceFullCollection)
        {
            long size = GetTotalMemory();
            if (!forceFullCollection)
                return size;
            // If we force a full collection, we will run the finalizers on all
            // existing objects and do a collection until the value stabilizes.
            // The value is "stable" when either the value is within 5% of the
            // previous call to GetTotalMemory, or if we have been sitting
            // here for more than x times (we don't want to loop forever here).
            int reps = 20;  // Number of iterations
            long newSize = size;
            float diff;
            do
            {
                WaitForPendingFinalizers();
                Collect();
                size = newSize;
                newSize = GetTotalMemory();
                diff = ((float)(newSize - size)) / size;
            } while (reps-- > 0 && !(-.05 < diff && diff < .05));
            return newSize;
        }

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "GC_RegisterFrozenSegment")]
        private static unsafe partial IntPtr _RegisterFrozenSegment(IntPtr sectionAddress, nint sectionSize);

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "GC_UnregisterFrozenSegment")]
        private static unsafe partial void _UnregisterFrozenSegment(IntPtr segmentHandle);

        // SAFETY: Reads GC statistics.
        [MethodImpl(MethodImplOptions.InternalCall)]
        public static extern safe long GetAllocatedBytesForCurrentThread();


        /// <summary>
        /// Get a count of the bytes allocated over the lifetime of the process.
        /// </summary>
        /// <param name="precise">If true, gather a precise number, otherwise gather a fairly count. Gathering a precise value triggers at a significant performance penalty.</param>
        public static long GetTotalAllocatedBytes(bool precise = false) => precise ? GetTotalAllocatedBytesPrecise() : GetTotalAllocatedBytesApproximate();

        // SAFETY: Reads GC statistics.
        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern safe long GetTotalAllocatedBytesApproximate();

        // SAFETY: Reads GC statistics.
        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "GC_GetTotalAllocatedBytesPrecise")]
        private static safe partial long GetTotalAllocatedBytesPrecise();

        // SAFETY: Only updates GC notification state.
        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern safe bool TryRegisterForFullGCNotification(int maxGenerationPercentage, int largeObjectHeapPercentage);

        // SAFETY: Only updates GC notification state.
        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern safe bool TryCancelFullGCNotification();

        // SAFETY: Blocks on a GC event.
        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "GC_WaitForFullGCApproach")]
        private static safe partial int WaitForFullGCApproachInternal(int millisecondsTimeout);

        // SAFETY: Blocks on a GC event.
        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "GC_WaitForFullGCComplete")]
        private static safe partial int WaitForFullGCCompleteInternal(int millisecondsTimeout);

        public static void RegisterForFullGCNotification(int maxGenerationThreshold, int largeObjectHeapThreshold)
        {
            if ((maxGenerationThreshold <= 0) || (maxGenerationThreshold >= 100))
            {
                throw new ArgumentOutOfRangeException(nameof(maxGenerationThreshold),
                                                      SR.Format(
                                                          SR.ArgumentOutOfRange_Bounds_Lower_Upper,
                                                          1,
                                                          99));
            }

            if ((largeObjectHeapThreshold <= 0) || (largeObjectHeapThreshold >= 100))
            {
                throw new ArgumentOutOfRangeException(nameof(largeObjectHeapThreshold),
                                                      SR.Format(
                                                          SR.ArgumentOutOfRange_Bounds_Lower_Upper,
                                                          1,
                                                          99));
            }

            if (!TryRegisterForFullGCNotification(maxGenerationThreshold, largeObjectHeapThreshold))
            {
                throw new InvalidOperationException(SR.InvalidOperation_NotWithConcurrentGC);
            }
        }

        public static void CancelFullGCNotification()
        {
            if (!TryCancelFullGCNotification())
            {
                throw new InvalidOperationException(SR.InvalidOperation_NotWithConcurrentGC);
            }
        }

        public static GCNotificationStatus WaitForFullGCApproach()
        {
            return (GCNotificationStatus)WaitForFullGCApproachInternal(-1);
        }

        public static GCNotificationStatus WaitForFullGCApproach(int millisecondsTimeout)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(millisecondsTimeout, -1);

            return (GCNotificationStatus)WaitForFullGCApproachInternal(millisecondsTimeout);
        }

        public static GCNotificationStatus WaitForFullGCComplete()
        {
            return (GCNotificationStatus)WaitForFullGCCompleteInternal(-1);
        }

        public static GCNotificationStatus WaitForFullGCComplete(int millisecondsTimeout)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(millisecondsTimeout, -1);
            return (GCNotificationStatus)WaitForFullGCCompleteInternal(millisecondsTimeout);
        }

        private enum StartNoGCRegionStatus
        {
            Succeeded = 0,
            NotEnoughMemory = 1,
            AmountTooLarge = 2,
            AlreadyInProgress = 3
        }

        private enum EndNoGCRegionStatus
        {
            Succeeded = 0,
            NotInProgress = 1,
            GCInduced = 2,
            AllocationExceeded = 3
        }

        private static bool StartNoGCRegionWorker(long totalSize, bool hasLohSize, long lohSize, bool disallowFullBlockingGC)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(totalSize);

            if (hasLohSize)
            {
                ArgumentOutOfRangeException.ThrowIfNegativeOrZero(lohSize);

                ArgumentOutOfRangeException.ThrowIfGreaterThan(lohSize, totalSize);
            }

            StartNoGCRegionStatus status;
            // SAFETY: To be audited
            unsafe
            {
                status = (StartNoGCRegionStatus)StartNoGCRegion(totalSize, hasLohSize, lohSize, disallowFullBlockingGC);
            }
            switch (status)
            {
                case StartNoGCRegionStatus.NotEnoughMemory:
                    return false;
                case StartNoGCRegionStatus.AlreadyInProgress:
                    throw new InvalidOperationException(SR.InvalidOperationException_AlreadyInNoGCRegion);
                case StartNoGCRegionStatus.AmountTooLarge:
                    throw new ArgumentOutOfRangeException(nameof(totalSize), SR.ArgumentOutOfRangeException_NoGCRegionSizeTooLarge);
            }

            Debug.Assert(status == StartNoGCRegionStatus.Succeeded);
            return true;
        }

        public static bool TryStartNoGCRegion(long totalSize)
        {
            return StartNoGCRegionWorker(totalSize, false, 0, false);
        }

        public static bool TryStartNoGCRegion(long totalSize, long lohSize)
        {
            return StartNoGCRegionWorker(totalSize, true, lohSize, false);
        }

        public static bool TryStartNoGCRegion(long totalSize, bool disallowFullBlockingGC)
        {
            return StartNoGCRegionWorker(totalSize, false, 0, disallowFullBlockingGC);
        }

        public static bool TryStartNoGCRegion(long totalSize, long lohSize, bool disallowFullBlockingGC)
        {
            return StartNoGCRegionWorker(totalSize, true, lohSize, disallowFullBlockingGC);
        }

        public static void EndNoGCRegion()
        {
            EndNoGCRegionStatus status = (EndNoGCRegionStatus)EndNoGCRegionInternal();
            if (status == EndNoGCRegionStatus.NotInProgress)
                throw new InvalidOperationException(SR.InvalidOperationException_NoGCRegionNotInProgress);
            else if (status == EndNoGCRegionStatus.GCInduced)
                throw new InvalidOperationException(SR.InvalidOperationException_NoGCRegionInduced);
            else if (status == EndNoGCRegionStatus.AllocationExceeded)
                throw new InvalidOperationException(SR.InvalidOperationException_NoGCRegionAllocationExceeded);
        }

        private struct NoGCRegionCallbackFinalizerWorkItem
        {
            // FinalizerWorkItem
            public unsafe NoGCRegionCallbackFinalizerWorkItem* next;
            public unsafe delegate* unmanaged<NoGCRegionCallbackFinalizerWorkItem*, void> callback;

            public bool scheduled;
            public bool abandoned;

            public GCHandle<Action> action;
        }

        internal enum EnableNoGCRegionCallbackStatus
        {
            Success,
            NotStarted,
            InsufficientBudget,
            AlreadyRegistered,
        }

        /// <summary>
        /// Registers a callback to be invoked when a certain amount of memory is allocated in the no GC region.
        /// </summary>
        /// <param name="totalSize">The total size of the no GC region.</param>
        /// <param name="callback">The callback to be executed.</param>
        /// <exception cref="ArgumentOutOfRangeException">
        ///   <paramref name="totalSize"/> is less than or equal to 0.</exception>
        /// <exception cref="ArgumentNullException">The <paramref name="callback"/> argument is null.</exception>
        /// <exception cref="InvalidOperationException"><para>The GC is not currently under a no GC region.</para>
        /// <para>-or-</para>
        /// <para>Another callback is already registered.</para>
        /// <para>-or-</para>
        /// <para><paramref name="totalSize"/> exceeds the size of the no GC region.</para>
        /// <para>-or-</para>
        /// <para>The operation to withold memory for the callback failed.</para>
        /// </exception>
        public static void RegisterNoGCRegionCallback(long totalSize, Action callback)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(totalSize);
            ArgumentNullException.ThrowIfNull(callback);

            NoGCRegionCallbackFinalizerWorkItem* pWorkItem = null;
            try
            {

                EnableNoGCRegionCallbackStatus status;
                // SAFETY: To be audited
                unsafe
                {
                    pWorkItem = (NoGCRegionCallbackFinalizerWorkItem*)NativeMemory.AllocZeroed((nuint)sizeof(NoGCRegionCallbackFinalizerWorkItem));
                    pWorkItem->action = new GCHandle<Action>(callback);
                    pWorkItem->callback = &Callback;
                    status = (EnableNoGCRegionCallbackStatus)EnableNoGCRegionCallback(pWorkItem, totalSize);
                }
                if (status != EnableNoGCRegionCallbackStatus.Success)
                {
                    switch (status)
                    {
                        case EnableNoGCRegionCallbackStatus.NotStarted:
                            throw new InvalidOperationException(SR.InvalidOperationException_NoGCRegionNotInProgress);
                        case EnableNoGCRegionCallbackStatus.InsufficientBudget:
                            throw new InvalidOperationException(SR.InvalidOperationException_NoGCRegionAllocationExceeded);
                        case EnableNoGCRegionCallbackStatus.AlreadyRegistered:
                            throw new InvalidOperationException(SR.InvalidOperationException_NoGCRegionCallbackAlreadyRegistered);
                    }
                    Debug.Assert(false);
                }
                pWorkItem = null; // Ownership transferred
            }
            finally
            {
                if (pWorkItem != null)
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        Free(pWorkItem);
                    }
                }
            }

            [UnmanagedCallersOnly]
            static unsafe void Callback(NoGCRegionCallbackFinalizerWorkItem* pWorkItem)
            {
                // SAFETY: To be audited
                unsafe
                {
                    Debug.Assert(pWorkItem->scheduled);
                    if (!pWorkItem->abandoned)
                        pWorkItem->action.Target();
                    Free(pWorkItem);
                }
            }

            static unsafe void Free(NoGCRegionCallbackFinalizerWorkItem* pWorkItem)
            {
                // SAFETY: To be audited
                unsafe
                {
                    pWorkItem->action.Dispose();
                    NativeMemory.Free(pWorkItem);
                }
            }
        }

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "GC_EnableNoGCRegionCallback")]
        private static unsafe partial EnableNoGCRegionCallbackStatus EnableNoGCRegionCallback(NoGCRegionCallbackFinalizerWorkItem* callback, long totalSize);

        /// <safety>The GC indexes its per-generation dynamic data with <paramref name="generation"/> without
        /// bounds-checking it, so the caller must pass an existing generation number.</safety>
        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "GC_GetGenerationBudget")]
        internal static unsafe partial long GetGenerationBudget(int generation);

        /// <summary>
        /// Allocate an array while skipping zero-initialization if possible.
        /// </summary>
        /// <typeparam name="T">Specifies the type of the array element.</typeparam>
        /// <param name="length">Specifies the length of the array.</param>
        /// <param name="pinned">Specifies whether the allocated array must be pinned.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)] // forced to ensure no perf drop for small memory buffers (hot path)
        public static T[] AllocateUninitializedArray<T>(int length, bool pinned = false) // T[] rather than T?[] to match `new T[length]` behavior
        {
            if (!pinned)
            {
                if (RuntimeHelpers.IsReferenceOrContainsReferences<T>())
                {
                    return new T[length];
                }

                // for debug builds we always want to call AllocateNewArray to detect AllocateNewArray bugs
#if !DEBUG
                // small arrays are allocated using `new[]` as that is generally faster.
                if (length < 2048 / sizeof(T))
                {
                    return new T[length];
                }
#endif
            }

            return AllocateNewArrayWorker(length, pinned);

            [MethodImpl(MethodImplOptions.NoInlining)]
            static T[] AllocateNewArrayWorker(int length, bool pinned)
            {
                // Runtime overrides GC_ALLOC_ZEROING_OPTIONAL if the type contains references, so we don't need to worry about that.
                GC_ALLOC_FLAGS flags = GC_ALLOC_FLAGS.GC_ALLOC_ZEROING_OPTIONAL;
                if (pinned)
                {
                    flags |= GC_ALLOC_FLAGS.GC_ALLOC_PINNED_OBJECT_HEAP;
                }

                T[]? result = null;
                // SAFETY: To be audited
                unsafe
                {
                    AllocateNewArray(RuntimeTypeHandle.ToIntPtr(typeof(T[]).TypeHandle), length, flags, ObjectHandleOnStack.Create(ref result));
                }
                return result!;
            }
        }

        /// <summary>
        /// Allocate an array.
        /// </summary>
        /// <typeparam name="T">Specifies the type of the array element.</typeparam>
        /// <param name="length">Specifies the length of the array.</param>
        /// <param name="pinned">Specifies whether the allocated array must be pinned.</param>
        public static T[] AllocateArray<T>(int length, bool pinned = false) // T[] rather than T?[] to match `new T[length]` behavior
        {
            GC_ALLOC_FLAGS flags = GC_ALLOC_FLAGS.GC_ALLOC_NO_FLAGS;

            if (pinned)
            {
                flags = GC_ALLOC_FLAGS.GC_ALLOC_PINNED_OBJECT_HEAP;
            }

            T[]? result = null;
            // SAFETY: To be audited
            unsafe
            {
                AllocateNewArray(RuntimeTypeHandle.ToIntPtr(typeof(T[]).TypeHandle), length, flags, ObjectHandleOnStack.Create(ref result));
            }
            return result!;
        }

        // SAFETY: Reads GC statistics.
        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern safe long GetTotalPauseDurationTicks();

        /// <summary>
        /// Gets the total amount of time paused in GC since the beginning of the process.
        /// </summary>
        /// <returns> The total amount of time paused in GC since the beginning of the process.</returns>
        public static TimeSpan GetTotalPauseDuration()
        {
            return new TimeSpan(GetTotalPauseDurationTicks());
        }

        internal struct GCConfigurationContext
        {
            internal Dictionary<string, object> Configurations;
        }

        [UnmanagedCallersOnly]
        private static unsafe void ConfigCallback(void* configurationContext, byte* name, byte* publicKey, GCConfigurationType type, long data)
        {
            // If the public key is null, it means that the corresponding configuration isn't publicly available
            // and therefore, we shouldn't add it to the configuration dictionary to return to the user.
            if (publicKey == null)
            {
                return;
            }

            Debug.Assert(name != null);
            Debug.Assert(configurationContext != null);

            Dictionary<string, object> configurationDictionary;
            // SAFETY: To be audited
            unsafe
            {
                ref GCConfigurationContext context = ref Unsafe.As<byte, GCConfigurationContext>(ref *(byte*)configurationContext);
                Debug.Assert(context.Configurations != null);
                configurationDictionary = context.Configurations;
            }

            string nameAsString;
            // SAFETY: To be audited
            unsafe
            {
                nameAsString = Utf8StringMarshaller.ConvertToManaged(name)!;
            }
            switch (type)
            {
                case GCConfigurationType.Int64:
                    configurationDictionary[nameAsString] = data;
                    break;

                case GCConfigurationType.StringUtf8:
                    {
                        string? dataAsString;
                    // SAFETY: To be audited
                    unsafe
                        {
                            dataAsString = Utf8StringMarshaller.ConvertToManaged((byte*)data);
                        }
                        configurationDictionary[nameAsString] = dataAsString ?? string.Empty;
                        break;
                    }

                case GCConfigurationType.Boolean:
                    configurationDictionary[nameAsString] = data != 0;
                    break;
            }
        }

        /// <summary>
        /// Gets the Configurations used by the Garbage Collector. The value of these configurations used don't necessarily have to be the same as the ones that are passed by the user.
        /// For example for the "GCHeapCount" configuration, if the user supplies a value higher than the number of CPUs, the configuration that will be used is that of the number of CPUs.
        /// </summary>
        /// <returns> A Read Only Dictionary with configuration names and values of the configuration as the keys and values of the dictionary, respectively.</returns>
        public static IReadOnlyDictionary<string, object> GetConfigurationVariables()
        {
            GCConfigurationContext context = new GCConfigurationContext
            {
                Configurations = new Dictionary<string, object>()
            };

            // SAFETY: To be audited
            unsafe
            {
                EnumerateConfigurationValues(&context, &ConfigCallback);
            }
            return context.Configurations!;
        }

        // Corresponding Enum for the managed side of things in gcinterface.h that indicates the type of the configuration.
        internal enum GCConfigurationType
        {
            Int64,
            StringUtf8,
            Boolean
        }

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "GC_EnumerateConfigurationValues")]
        internal static unsafe partial void EnumerateConfigurationValues(void* configurationDictionary, delegate* unmanaged<void*, byte*, byte*, GCConfigurationType, long, void> callback);

        internal enum RefreshMemoryStatus
        {
            Succeeded = 0,
            HardLimitTooLow = 1,
            HardLimitInvalid = 2,
        }

        /// <summary>
        ///
        /// Instructs the Garbage Collector to reconfigure itself by detecting the various memory limits on the system.
        ///
        /// In addition to actual physical memory limit and container limit settings, these configuration settings can be overwritten:
        ///
        /// - GCHeapHardLimit
        /// - GCHeapHardLimitPercent
        /// - GCHeapHardLimitSOH
        /// - GCHeapHardLimitLOH
        /// - GCHeapHardLimitPOH
        /// - GCHeapHardLimitSOHPercent
        /// - GCHeapHardLimitLOHPercent
        /// - GCHeapHardLimitPOHPercent
        ///
        /// Instead of updating the environment variable (which will not be read), these are overridden setting a ulong value in the AppContext.
        ///
        /// For example, you can use AppContext.SetData("GCHeapHardLimit", (ulong) 100 * 1024 * 1024) to override the GCHeapHardLimit to a 100M.
        ///
        /// This API will only handle configs that could be handled when the runtime is loaded, for example, for configs that don't have any effects on 32-bit systems (like the GCHeapHardLimit* ones), this API will not handle it.
        ///
        /// <exception cref="InvalidOperationException">If the hard limit is too low. This can happen if the heap hard limit that the refresh will set, either because of new AppData settings or implied by the container memory limit changes, is lower than what is already committed.</exception>
        /// <exception cref="InvalidOperationException">If the hard limit is invalid. This can happen, for example, with negative heap hard limit percentages.</exception>
        ///
        /// </summary>
        public static void RefreshMemoryLimit()
        {
            ulong heapHardLimit = (AppContext.GetData("GCHeapHardLimit") as ulong?) ?? ulong.MaxValue;
            ulong heapHardLimitPercent = (AppContext.GetData("GCHeapHardLimitPercent") as ulong?) ?? ulong.MaxValue;
            ulong heapHardLimitSOH = (AppContext.GetData("GCHeapHardLimitSOH") as ulong?) ?? ulong.MaxValue;
            ulong heapHardLimitLOH = (AppContext.GetData("GCHeapHardLimitLOH") as ulong?) ?? ulong.MaxValue;
            ulong heapHardLimitPOH = (AppContext.GetData("GCHeapHardLimitPOH") as ulong?) ?? ulong.MaxValue;
            ulong heapHardLimitSOHPercent = (AppContext.GetData("GCHeapHardLimitSOHPercent") as ulong?) ?? ulong.MaxValue;
            ulong heapHardLimitLOHPercent = (AppContext.GetData("GCHeapHardLimitLOHPercent") as ulong?) ?? ulong.MaxValue;
            ulong heapHardLimitPOHPercent = (AppContext.GetData("GCHeapHardLimitPOHPercent") as ulong?) ?? ulong.MaxValue;
            GCHeapHardLimitInfo heapHardLimitInfo = new GCHeapHardLimitInfo
            {
                HeapHardLimit = heapHardLimit,
                HeapHardLimitPercent = heapHardLimitPercent,
                HeapHardLimitSOH = heapHardLimitSOH,
                HeapHardLimitLOH = heapHardLimitLOH,
                HeapHardLimitPOH = heapHardLimitPOH,
                HeapHardLimitSOHPercent = heapHardLimitSOHPercent,
                HeapHardLimitLOHPercent = heapHardLimitLOHPercent,
                HeapHardLimitPOHPercent = heapHardLimitPOHPercent,
            };
            RefreshMemoryStatus status;
            // SAFETY: To be audited
            unsafe
            {
                status = (RefreshMemoryStatus)_RefreshMemoryLimit(heapHardLimitInfo);
            }
            switch (status)
            {
                case RefreshMemoryStatus.HardLimitTooLow:
                    throw new InvalidOperationException(SR.InvalidOperationException_HardLimitTooLow);
                case RefreshMemoryStatus.HardLimitInvalid:
                    throw new InvalidOperationException(SR.InvalidOperationException_HardLimitInvalid);
            }
            Debug.Assert(status == RefreshMemoryStatus.Succeeded);
        }

        [ErrorHandler(typeof(QCallExceptionStatusMarshaller), ErrorLocation.HiddenLastParameter)]
        [LibraryImport(RuntimeHelpers.QCall, EntryPoint = "GC_RefreshMemoryLimit")]
        internal static unsafe partial int _RefreshMemoryLimit(GCHeapHardLimitInfo heapHardLimitInfo);

        internal struct GCHeapHardLimitInfo
        {
            internal ulong HeapHardLimit;
            internal ulong HeapHardLimitPercent;
            internal ulong HeapHardLimitSOH;
            internal ulong HeapHardLimitLOH;
            internal ulong HeapHardLimitPOH;
            internal ulong HeapHardLimitSOHPercent;
            internal ulong HeapHardLimitLOHPercent;
            internal ulong HeapHardLimitPOHPercent;
        }
    }
}
