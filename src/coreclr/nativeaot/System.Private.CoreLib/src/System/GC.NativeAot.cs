// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

//
// Exposes features of the Garbage Collector to managed code.
//

using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Threading;

using Internal.Runtime;
using Internal.Runtime.CompilerServices;

namespace System
{
    // !!!!!!!!!!!!!!!!!!!!!!!
    // Make sure you change the def in rtu\gc.h if you change this!
    public enum GCCollectionMode
    {
        Default = 0,
        Forced = 1,
        Optimized = 2,
        Aggressive = 3,
    }

    public enum GCNotificationStatus
    {
        Succeeded     = 0,
        Failed        = 1,
        Canceled      = 2,
        Timeout       = 3,
        NotApplicable = 4
    }

    internal enum InternalGCCollectionMode
    {
        NonBlocking = 0x00000001,
        Blocking = 0x00000002,
        Optimized = 0x00000004,
        Compacting = 0x00000008,
        Aggressive = 0x00000010
    }

    internal enum StartNoGCRegionStatus
    {
        Succeeded = 0,
        NotEnoughMemory = 1,
        AmountTooLarge = 2,
        AlreadyInProgress = 3
    }

    internal enum EndNoGCRegionStatus
    {
        Succeeded = 0,
        NotInProgress = 1,
        GCInduced = 2,
        AllocationExceeded = 3
    }

    internal enum RefreshMemoryStatus
    {
        Succeeded = 0,
        HardLimitTooLow = 1,
        HardLimitInvalid = 2,
    }

    internal enum EnableNoGCRegionCallbackStatus
    {
        Success,
        NotStarted,
        InsufficientBudget,
        AlreadyRegistered,
    }

    public static partial class GC
    {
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

        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern unsafe ulong GetGenerationSize(int gen);

        // SAFETY: Reads GC statistics.
        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern safe int GetLastGCPercentTimeInGC();

        /// <summary>
        /// Returns the current generation number of the target
        /// of a specified <see cref="System.WeakReference"/>.
        /// </summary>
        /// <param name="wo">The WeakReference whose target is the object
        /// whose generation will be returned</param>
        /// <returns>The generation of the target of the WeakReference</returns>
        /// <exception cref="ArgumentNullException">The target of the weak reference
        /// has already been garbage collected.</exception>
        public static int GetGeneration(WeakReference wo)
        {
            // note - this throws an NRE if given a null weak reference. This isn't
            // documented, but it's the behavior of Desktop and CoreCLR.
            // SAFETY: To be audited
            unsafe
            {
                object? obj = GCHandle.GetTarget(wo.WeakHandle);
                KeepAlive(wo);

                ArgumentNullException.ThrowIfNull(obj, nameof(wo));

                return GetObjectGeneration(obj);
            }
        }

        // Forces a collection of all generations from 0 through Generation.
        public static void Collect(int generation)
        {
            Collect(generation, GCCollectionMode.Default);
        }

        // Garbage collect all generations.
        public static void Collect()
        {
            //-1 says to GC all generations.
            // SAFETY: To be audited
            unsafe
            {
                CollectCore(-1, InternalGCCollectionMode.Blocking);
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
                CollectCore(generation, (InternalGCCollectionMode)iInternalModes, lowMemoryPressure ? Interop.BOOL.TRUE : Interop.BOOL.FALSE);
            }
        }

        [LibraryImport(RuntimeImports.RuntimeLibrary, EntryPoint = "GC_Collect")]
        internal static unsafe partial void CollectCore(int generation, InternalGCCollectionMode mode, Interop.BOOL lowMemoryP = Interop.BOOL.FALSE);

        // Fetch next object which needs finalization or return null if we've reached the end of the list.
        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern unsafe object GetNextFinalizableObject();

        // Block the current thread until at least one object needs to be finalized (returns true) or
        // memory is low (returns false and the finalizer thread should initiate a garbage collection).
        [LibraryImport(RuntimeImports.RuntimeLibrary, EntryPoint = "GC_WaitForFinalizerRequest")]
        internal static unsafe partial uint WaitForFinalizerRequest();

        // Indicate that the current round of finalizations is complete.
        [LibraryImport(RuntimeImports.RuntimeLibrary, EntryPoint = "GC_SignalFinalizationComplete")]
        internal static unsafe partial void SignalFinalizationComplete(uint fCount, int observedFullGcCount);

        /// <summary>
        /// Specifies that a garbage collection notification should be raised when conditions are favorable
        /// for a full garbage collection and when the collection has been completed.
        /// </summary>
        /// <param name="maxGenerationThreshold">A number between 1 and 99 that specifies when the notification
        /// should be raised based on the objects allocated in Gen 2.</param>
        /// <param name="largeObjectHeapThreshold">A number between 1 and 99 that specifies when the notification
        /// should be raised based on the objects allocated in the large object heap.</param>
        /// <exception cref="ArgumentOutOfRangeException">If either of the two arguments are not between 1 and 99</exception>
        /// <exception cref="InvalidOperationException">If Concurrent GC is enabled</exception>"
        public static void RegisterForFullGCNotification(int maxGenerationThreshold, int largeObjectHeapThreshold)
        {
            if (maxGenerationThreshold < 1 || maxGenerationThreshold > 99)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(maxGenerationThreshold),
                    SR.Format(SR.ArgumentOutOfRange_Bounds_Lower_Upper, 1, 99));
            }

            if (largeObjectHeapThreshold < 1 || largeObjectHeapThreshold > 99)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(largeObjectHeapThreshold),
                    SR.Format(SR.ArgumentOutOfRange_Bounds_Lower_Upper, 1, 99));
            }

            // This is not documented on MSDN, but CoreCLR throws when the GC's
            // RegisterForFullGCNotification returns false
            // SAFETY: To be audited
            unsafe
            {
                if (!TryRegisterForFullGCNotification(maxGenerationThreshold, largeObjectHeapThreshold))
                {
                    throw new InvalidOperationException(SR.InvalidOperation_NotWithConcurrentGC);
                }
            }
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern unsafe bool TryRegisterForFullGCNotification(int maxGenerationThreshold, int largeObjectHeapThreshold);

        /// <summary>
        /// Returns the status of a registered notification about whether a blocking garbage collection
        /// is imminent. May wait indefinitely for a full collection.
        /// </summary>
        /// <returns>The status of a registered full GC notification</returns>
        public static GCNotificationStatus WaitForFullGCApproach()
        {
            // SAFETY: To be audited
            unsafe
            {
                return (GCNotificationStatus)WaitForFullGCApproachInternal(-1);
            }
        }

        /// <summary>
        /// Returns the status of a registered notification about whether a blocking garbage collection
        /// is imminent. May wait up to a given timeout for a full collection.
        /// </summary>
        /// <param name="millisecondsTimeout">The timeout on waiting for a full collection</param>
        /// <returns>The status of a registered full GC notification</returns>
        public static GCNotificationStatus WaitForFullGCApproach(int millisecondsTimeout)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(millisecondsTimeout, -1);

            // SAFETY: To be audited
            unsafe
            {
                return (GCNotificationStatus)WaitForFullGCApproachInternal(millisecondsTimeout);
            }
        }

        /// <summary>
        /// Returns the status of a registered notification about whether a blocking garbage collection
        /// has completed. May wait indefinitely for a full collection.
        /// </summary>
        /// <returns>The status of a registered full GC notification</returns>
        public static GCNotificationStatus WaitForFullGCComplete()
        {
            // SAFETY: To be audited
            unsafe
            {
                return (GCNotificationStatus)WaitForFullGCCompleteInternal(-1);
            }
        }

        /// <summary>
        /// Returns the status of a registered notification about whether a blocking garbage collection
        /// has completed. May wait up to a specified timeout for a full collection.
        /// </summary>
        /// <param name="millisecondsTimeout">The timeout on waiting for a full collection</param>
        /// <returns></returns>
        public static GCNotificationStatus WaitForFullGCComplete(int millisecondsTimeout)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(millisecondsTimeout, -1);

            // SAFETY: To be audited
            unsafe
            {
                return (GCNotificationStatus)WaitForFullGCCompleteInternal(millisecondsTimeout);
            }
        }

        [LibraryImport(RuntimeImports.RuntimeLibrary, EntryPoint = "GC_WaitForFullGCApproach")]
        private static unsafe partial int WaitForFullGCApproachInternal(int millisecondsTimeout);

        [LibraryImport(RuntimeImports.RuntimeLibrary, EntryPoint = "GC_WaitForFullGCComplete")]
        private static unsafe partial int WaitForFullGCCompleteInternal(int millisecondsTimeout);

        /// <summary>
        /// Cancels an outstanding full GC notification.
        /// </summary>
        /// <exception cref="InvalidOperationException">Raised if called
        /// with concurrent GC enabled</exception>
        public static void CancelFullGCNotification()
        {
            if (!TryCancelFullGCNotification())
            {
                throw new InvalidOperationException(SR.InvalidOperation_NotWithConcurrentGC);
            }
        }

        // SAFETY: Only updates GC notification state.
        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern safe bool TryCancelFullGCNotification();

        /// <summary>
        /// Attempts to disallow garbage collection during execution of a critical path.
        /// </summary>
        /// <param name="totalSize">Disallows garbage collection if a specified amount of
        /// of memory is available.</param>
        /// <returns>True if the disallowing of garbage collection was successful, False otherwise</returns>
        /// <exception cref="ArgumentOutOfRangeException">If the amount of memory requested
        /// is too large for the GC to accommodate</exception>
        /// <exception cref="InvalidOperationException">If the GC is already in a NoGCRegion</exception>
        public static bool TryStartNoGCRegion(long totalSize)
        {
            return StartNoGCRegionWorker(totalSize, false, 0, false);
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

        [LibraryImport(RuntimeImports.RuntimeLibrary, EntryPoint = "GC_EnableNoGCRegionCallback")]
        private static unsafe partial int EnableNoGCRegionCallback(NoGCRegionCallbackFinalizerWorkItem* callback, long totalSize);

        /// <summary>
        /// Attempts to disallow garbage collection during execution of a critical path.
        /// </summary>
        /// <param name="totalSize">Disallows garbage collection if a specified amount of
        /// of memory is available.</param>
        /// <param name="lohSize">Disallows garbagte collection if a specified amount of
        /// large object heap space is available.</param>
        /// <returns>True if the disallowing of garbage collection was successful, False otherwise</returns>
        /// <exception cref="ArgumentOutOfRangeException">If the amount of memory requested
        /// is too large for the GC to accommodate</exception>
        /// <exception cref="InvalidOperationException">If the GC is already in a NoGCRegion</exception>
        public static bool TryStartNoGCRegion(long totalSize, long lohSize)
        {
            return StartNoGCRegionWorker(totalSize, true, lohSize, false);
        }

        /// <summary>
        /// Attempts to disallow garbage collection during execution of a critical path.
        /// </summary>
        /// <param name="totalSize">Disallows garbage collection if a specified amount of
        /// of memory is available.</param>
        /// <param name="disallowFullBlockingGC">Controls whether or not a full blocking GC
        /// is performed if the requested amount of memory is not available</param>
        /// <returns>True if the disallowing of garbage collection was successful, False otherwise</returns>
        /// <exception cref="ArgumentOutOfRangeException">If the amount of memory requested
        /// is too large for the GC to accommodate</exception>
        /// <exception cref="InvalidOperationException">If the GC is already in a NoGCRegion</exception>
        public static bool TryStartNoGCRegion(long totalSize, bool disallowFullBlockingGC)
        {
            return StartNoGCRegionWorker(totalSize, false, 0, disallowFullBlockingGC);
        }

        /// <summary>
        /// Attempts to disallow garbage collection during execution of a critical path.
        /// </summary>
        /// <param name="totalSize">Disallows garbage collection if a specified amount of
        /// of memory is available.</param>
        /// <param name="lohSize">Disallows garbagte collection if a specified amount of
        /// large object heap space is available.</param>
        /// <param name="disallowFullBlockingGC">Controls whether or not a full blocking GC
        /// is performed if the requested amount of memory is not available</param>
        /// <returns>True if the disallowing of garbage collection was successful, False otherwise</returns>
        /// <exception cref="ArgumentOutOfRangeException">If the amount of memory requested
        /// is too large for the GC to accommodate</exception>
        /// <exception cref="InvalidOperationException">If the GC is already in a NoGCRegion</exception>
        public static bool TryStartNoGCRegion(long totalSize, long lohSize, bool disallowFullBlockingGC)
        {
            return StartNoGCRegionWorker(totalSize, true, lohSize, disallowFullBlockingGC);
        }

        private static bool StartNoGCRegionWorker(long totalSize, bool hasLohSize, long lohSize, bool disallowFullBlockingGC)
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(totalSize);
            if (hasLohSize)
            {
                ArgumentOutOfRangeException.ThrowIfNegativeOrZero(lohSize);
                if (lohSize > totalSize)
                {
                    throw new ArgumentOutOfRangeException(nameof(lohSize), SR.ArgumentOutOfRange_NoGCLohSizeGreaterTotalSize);
                }
            }

            StartNoGCRegionStatus status;
            // SAFETY: To be audited
            unsafe
            {
                status =
                    (StartNoGCRegionStatus)StartNoGCRegion(
                        totalSize,
                        hasLohSize ? Interop.BOOL.TRUE : Interop.BOOL.FALSE,
                        lohSize,
                        disallowFullBlockingGC ? Interop.BOOL.TRUE : Interop.BOOL.FALSE);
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

        // Enters a no GC region, possibly doing a blocking GC if there
        // is not enough memory available to satisfy the caller's request.
        [LibraryImport(RuntimeImports.RuntimeLibrary, EntryPoint = "GC_StartNoGCRegion")]
        private static unsafe partial int StartNoGCRegion(long totalSize, Interop.BOOL hasLohSize, long lohSize, Interop.BOOL disallowFullBlockingGC);

        /// <summary>
        /// Exits the current no GC region.
        /// </summary>
        /// <exception cref="InvalidOperationException">If the GC is not in a no GC region</exception>
        /// <exception cref="InvalidOperationException">If the no GC region was exited due to an induced GC</exception>
        /// <exception cref="InvalidOperationException">If the no GC region was exited due to memory allocations
        /// exceeding the amount given to <see cref="TryStartNoGCRegion(long)"/></exception>
        public static void EndNoGCRegion()
        {
            EndNoGCRegionStatus status = (EndNoGCRegionStatus)EndNoGCRegionInternal();
            if (status == EndNoGCRegionStatus.NotInProgress)
            {
                throw new InvalidOperationException(
                    SR.InvalidOperationException_NoGCRegionNotInProgress);
            }
            else if (status == EndNoGCRegionStatus.GCInduced)
            {
                throw new InvalidOperationException(
                    SR.InvalidOperationException_NoGCRegionInduced);
            }
            else if (status == EndNoGCRegionStatus.AllocationExceeded)
            {
                throw new InvalidOperationException(
                    SR.InvalidOperationException_NoGCRegionAllocationExceeded);
            }
        }

        // Exits a no GC region, possibly doing a GC to clean up the garbage that the caller allocated.
        // SAFETY: Ends the no-GC region only if one is in progress.
        [LibraryImport(RuntimeImports.RuntimeLibrary, EntryPoint = "GC_EndNoGCRegion")]
        private static safe partial int EndNoGCRegionInternal();

        // Block until the next finalization pass is complete.
        public static void WaitForPendingFinalizers()
        {
            // SAFETY: To be audited
            unsafe
            {
                WaitForPendingFinalizersInternal(Thread.ReentrantWaitsEnabled);
            }
        }

        // Wait for all pending finalizers. This must be a p/invoke to avoid starving the GC.
        [LibraryImport(RuntimeImports.RuntimeLibrary, EntryPoint = "GC_WaitForPendingFinalizers")]
        private static unsafe partial void WaitForPendingFinalizersInternal([MarshalAs(UnmanagedType.Bool)] bool allowReentrantWait);

        public static void SuppressFinalize(object obj)
        {
            ArgumentNullException.ThrowIfNull(obj);

            // SAFETY: To be audited
            unsafe
            {
                SuppressFinalizeInternal(obj);
            }
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern unsafe void SuppressFinalizeInternal(object obj);

        public static void ReRegisterForFinalize(object obj)
        {
            ArgumentNullException.ThrowIfNull(obj);

            // SAFETY: To be audited
            unsafe
            {
                if (!TryReRegisterForFinalize(obj))
                    throw new OutOfMemoryException();
            }
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern unsafe bool TryReRegisterForFinalize(object obj);

        [Intrinsic]
        [MethodImplAttribute(MethodImplOptions.NoInlining)] // disable optimizations
        public static void KeepAlive(object? obj)
        {
        }

        // Returns the maximum GC generation.  Currently assumes only 1 heap.
        //
        public static int MaxGeneration
        {
            get { return GetMaxGeneration(); }
        }

        // SAFETY: Reads configuration set during runtime initialization.
        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern safe int GetMaxGeneration();

        public static int CollectionCount(int generation)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(generation);

            // SAFETY: To be audited
            unsafe
            {
                return _CollectionCount(generation, false);
            }
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern unsafe int _CollectionCount(int generation, bool getSpecialGCCount);

        // SAFETY: Reads GC statistics.
        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern safe long GetCurrentObjSize();

        // SAFETY: Reads a clock.
        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern safe long GetGCNow();

        private static long GetLastGCStartTime()
        {
            // SAFETY: To be audited
            unsafe
            {
                return GetLastGCStartTime(2);
            }
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern unsafe long GetLastGCStartTime(int generation);

        private static long GetLastGCDuration()
        {
            // SAFETY: To be audited
            unsafe
            {
                return GetLastGCDuration(2);
            }
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern unsafe long GetLastGCDuration(int generation);

        private enum GCConfigurationType
        {
            Int64,
            StringUtf8,
            Boolean
        }

        [LibraryImport(RuntimeImports.RuntimeLibrary, EntryPoint = "GC_EnumerateConfigurationValues")]
        private static unsafe partial void EnumerateConfigurationValues(void* configurationContext, delegate* unmanaged<void*, byte*, byte*, GCConfigurationType, long, void> callback);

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
                configurationDictionary = context.Configurations!;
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
                    configurationDictionary![nameAsString] = data != 0;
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

        public static long GetTotalMemory(bool forceFullCollection)
        {
            long size = GetTotalMemory();

            if (forceFullCollection)
            {
                // If we force a full collection, we will run the finalizers on all
                // existing objects and do a collection until the value stabilizes.
                // The value is "stable" when either the value is within 5% of the
                // previous call to GetTotalMemory, or if we have been sitting
                // here for more than x times (we don't want to loop forever here).
                int reps = 20;  // Number of iterations

                long diff;

                do
                {
                    GC.WaitForPendingFinalizers();
                    GC.Collect();

                    long newSize = GetTotalMemory();
                    diff = (newSize - size) * 100 / size;
                    size = newSize;
                }
                while (reps-- > 0 && !(-5 < diff && diff < 5));
            }

            return size;
        }

        // SAFETY: Reads GC statistics.
        [LibraryImport(RuntimeImports.RuntimeLibrary, EntryPoint = "GC_GetTotalMemory")]
        private static safe partial long GetTotalMemory();

        [LibraryImport(RuntimeImports.RuntimeLibrary, EntryPoint = "GC_RegisterFrozenSegment")]
        internal static unsafe partial IntPtr RegisterFrozenSegment(void* pSegmentStart, nuint allocSize, nuint commitSize, nuint reservedSize);

        private static IntPtr _RegisterFrozenSegment(IntPtr sectionAddress, IntPtr sectionSize)
        {
            // SAFETY: To be audited
            unsafe
            {
                return RegisterFrozenSegment((void*)sectionAddress, (nuint)sectionSize, (nuint)sectionSize, (nuint)sectionSize);
            }
        }

        [LibraryImport(RuntimeImports.RuntimeLibrary, EntryPoint = "GC_UpdateFrozenSegment")]
        internal static unsafe partial void UpdateFrozenSegment(IntPtr seg, void* allocated, void* committed);

        [LibraryImport(RuntimeImports.RuntimeLibrary, EntryPoint = "GC_UnregisterFrozenSegment")]
        internal static unsafe partial void UnregisterFrozenSegment(IntPtr segmentHandle);

        private static void _UnregisterFrozenSegment(IntPtr segmentHandle)
        {
            // SAFETY: To be audited
            unsafe
            {
                UnregisterFrozenSegment(segmentHandle);
            }
        }

        // SAFETY: Reads GC statistics.
        [MethodImpl(MethodImplOptions.InternalCall)]
        public static extern safe long GetAllocatedBytesForCurrentThread();

        public static long GetTotalAllocatedBytes(bool precise = false)
        {
            return precise ? GetTotalAllocatedBytesPrecise() : GetTotalAllocatedBytesApproximate();
        }

        // SAFETY: Reads GC statistics.
        [LibraryImport(RuntimeImports.RuntimeLibrary, EntryPoint = "GC_GetTotalAllocatedBytesPrecise")]
        private static safe partial long GetTotalAllocatedBytesPrecise();

        // SAFETY: Reads GC statistics.
        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern safe long GetTotalAllocatedBytesApproximate();

        /// <summary>Gets garbage collection memory information.</summary>
        /// <returns>An object that contains information about the garbage collector's memory usage.</returns>
        public static GCMemoryInfo GetGCMemoryInfo() => GetGCMemoryInfoUnchecked(GCKind.Any);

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

            return GetGCMemoryInfoUnchecked(kind);
        }

        private static GCMemoryInfo GetGCMemoryInfoUnchecked(GCKind kind)
        {
            var data = new GCMemoryInfoData();
            // SAFETY: To be audited
            unsafe
            {
                GetMemoryInfo(ref data.GetRawData(), kind);
            }
            return new GCMemoryInfo(data);
        }

        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern unsafe void GetMemoryInfo(ref byte info, GCKind kind);

        // SAFETY: Reads configuration set during runtime initialization.
        [MethodImpl(MethodImplOptions.InternalCall)]
        internal static extern safe ulong GetSegmentSize();

        /// <summary>
        /// Allocate an array while skipping zero-initialization if possible.
        /// </summary>
        /// <typeparam name="T">Specifies the type of the array element.</typeparam>
        /// <param name="length">Specifies the length of the array.</param>
        /// <param name="pinned">Specifies whether the allocated array must be pinned.</param>
        [MethodImpl(MethodImplOptions.AggressiveInlining)] // forced to ensure no perf drop for small memory buffers (hot path)
        public static T[] AllocateUninitializedArray<T>(int length, bool pinned = false)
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

            // kept outside of the small arrays hot path to have inlining without big size growth
            return AllocateNewUninitializedArray(length, pinned);

            static T[] AllocateNewUninitializedArray(int length, bool pinned)
            {
                GC_ALLOC_FLAGS flags = GC_ALLOC_FLAGS.GC_ALLOC_ZEROING_OPTIONAL;
                if (pinned)
                    flags |= GC_ALLOC_FLAGS.GC_ALLOC_PINNED_OBJECT_HEAP;

                if (length < 0)
                    throw new OverflowException();

                T[]? array = null;
                // SAFETY: To be audited
                unsafe
                {
                    RuntimeImports.RhAllocateNewArray(MethodTable.Of<T[]>(), (uint)length, (uint)flags, &array);
                }
                if (array == null)
                    throw new OutOfMemoryException();

                return array;
            }
        }

        /// <summary>
        /// Allocate an array.
        /// </summary>
        /// <typeparam name="T">Specifies the type of the array element.</typeparam>
        /// <param name="length">Specifies the length of the array.</param>
        /// <param name="pinned">Specifies whether the allocated array must be pinned.</param>
        public static T[] AllocateArray<T>(int length, bool pinned = false)
        {
            GC_ALLOC_FLAGS flags = GC_ALLOC_FLAGS.GC_ALLOC_NO_FLAGS;

            if (pinned)
            {
                flags = GC_ALLOC_FLAGS.GC_ALLOC_PINNED_OBJECT_HEAP;
            }

            if (length < 0)
                throw new OverflowException();

            T[]? array = null;
            // SAFETY: To be audited
            unsafe
            {
                RuntimeImports.RhAllocateNewArray(MethodTable.Of<T[]>(), (uint)length, (uint)flags, &array);
            }
            if (array == null)
                throw new OutOfMemoryException();

            return array;
        }

        public static TimeSpan GetTotalPauseDuration()
        {
            return new TimeSpan(GetTotalPauseDurationTicks());
        }

        // SAFETY: Reads GC statistics.
        [MethodImpl(MethodImplOptions.InternalCall)]
        private static extern safe long GetTotalPauseDurationTicks();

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

        private struct GCHeapHardLimitInfo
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

        [LibraryImport(RuntimeImports.RuntimeLibrary, EntryPoint = "GC_RefreshMemoryLimit")]
        private static unsafe partial int _RefreshMemoryLimit(GCHeapHardLimitInfo heapHardLimitInfo);

        [LibraryImport(RuntimeImports.RuntimeLibrary, EntryPoint = "GC_GetGenerationBudget")]
        internal static unsafe partial long GetGenerationBudget(int generation);
    }
}
