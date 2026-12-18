// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Tracing;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace System.Threading
{
    internal sealed partial class PortableThreadPool
    {
        private readonly nint[] _ioPorts = new nint[IOCompletionPortCount];
        private uint _ioPortSelectorForRegister = unchecked((uint)-1);
        private uint _ioPortSelectorForQueue = unchecked((uint)-1);
        private IOCompletionPoller[]? _ioCompletionPollers;

        private static short DetermineIOCompletionPortCount()
        {
            const short DefaultIOPortCount = 1;
            const short MaxIOPortCount = 1 << 10;

            short ioPortCount =
                AppContextConfigHelper.GetInt16Config(
                    "System.Threading.ThreadPool.IOCompletionPortCount",
                    "DOTNET_ThreadPool_IOCompletionPortCount",
                    DefaultIOPortCount,
                    allowNegative: false);
            return ioPortCount == 0 ? DefaultIOPortCount : Math.Min(ioPortCount, MaxIOPortCount);
        }

        private static int DetermineIOCompletionPollerCount()
        {
            // Named for consistency with SocketAsyncEngine.Unix.cs, this environment variable is checked to override the exact
            // number of IO completion poller threads to use. See the comment in SocketAsyncEngine.Unix.cs about its potential
            // uses. For this implementation, the ProcessorsPerIOPollerThread config option below may be preferable as it may be
            // less machine-specific.
            int ioPollerCount;
            if (uint.TryParse(Environment.GetEnvironmentVariable("DOTNET_SYSTEM_NET_SOCKETS_THREAD_COUNT"), out uint count) &&
                count != 0)
            {
                ioPollerCount = (int)Math.Min(count, (uint)MaxPossibleThreadCount);
            }
            else if (UnsafeInlineIOCompletionCallbacks)
            {
                // In this mode, default to ProcessorCount pollers to ensure that all processors can be utilized if more work
                // happens on the poller threads
                ioPollerCount = Environment.ProcessorCount;
            }
            else
            {
                int processorsPerPoller =
                    AppContextConfigHelper.GetInt32Config("System.Threading.ThreadPool.ProcessorsPerIOPollerThread", 12, false);
                ioPollerCount = (Environment.ProcessorCount - 1) / processorsPerPoller + 1;
            }

            if (IOCompletionPortCount == 1)
            {
                return ioPollerCount;
            }

            // Use at least one IO poller per port
            if (ioPollerCount <= IOCompletionPortCount)
            {
                return IOCompletionPortCount;
            }

            // Use the same number of IO pollers per port, align up if necessary to make it even
            int rem = ioPollerCount % IOCompletionPortCount;
            if (rem != 0)
            {
                ioPollerCount += IOCompletionPortCount - rem;
            }

            return ioPollerCount;
        }

        private void InitializeIOOnWindows()
        {
            Debug.Assert(IOCompletionPollerCount % IOCompletionPortCount == 0);
            for (int i = 0; i < IOCompletionPortCount; i++)
            {
                _ioPorts[i] = CreateIOCompletionPort(int.MaxValue);
            }
        }

        private static nint CreateIOCompletionPort(int numConcurrentThreads)
        {
            nint port;
            // SAFETY: To be audited
            unsafe
            {
                port =
                    Interop.Kernel32.CreateIoCompletionPort(new IntPtr(-1), IntPtr.Zero, UIntPtr.Zero, numConcurrentThreads);
            }
            if (port == 0)
            {
                int hr = Marshal.GetHRForLastWin32Error();
                Environment.FailFast($"Failed to create an IO completion port. HR: {hr}");
            }

            return port;
        }

        public void RegisterForIOCompletionNotifications(nint handle)
        {
            Debug.Assert(_ioPorts != null);

            if (_ioCompletionPollers == null)
            {
                EnsureIOCompletionPollers();
            }

            uint selectedPortIndex =
                IOCompletionPortCount == 1
                    ? 0
                    : Interlocked.Increment(ref _ioPortSelectorForRegister) % (uint)IOCompletionPortCount;
            nint selectedPort = _ioPorts[selectedPortIndex];
            Debug.Assert(selectedPort != 0);
            nint port;
            // SAFETY: To be audited
            unsafe
            {
                port = Interop.Kernel32.CreateIoCompletionPort(handle, selectedPort, UIntPtr.Zero, 0);
            }
            if (port == 0)
            {
                ThrowHelper.ThrowApplicationException(Marshal.GetHRForLastWin32Error());
            }

            Debug.Assert(port == selectedPort);
        }

        public unsafe void QueueNativeOverlapped(NativeOverlapped* nativeOverlapped)
        {
            Debug.Assert(nativeOverlapped != null);
            Debug.Assert(_ioPorts != null);

            if (_ioCompletionPollers == null)
            {
                EnsureIOCompletionPollers();
            }

            if (NativeRuntimeEventSource.Log.IsEnabled())
            {
                // SAFETY: To be audited
                unsafe
                {
                    NativeRuntimeEventSource.Log.ThreadPoolIOEnqueue(nativeOverlapped);
                }
            }

            uint selectedPortIndex =
                IOCompletionPortCount == 1
                    ? 0
                    : Interlocked.Increment(ref _ioPortSelectorForQueue) % (uint)IOCompletionPortCount;
            nint selectedPort = _ioPorts[selectedPortIndex];
            Debug.Assert(selectedPort != 0);
            // SAFETY: To be audited
            unsafe
            {
                if (!Interop.Kernel32.PostQueuedCompletionStatus(selectedPort, 0, UIntPtr.Zero, (IntPtr)nativeOverlapped))
                {
                    ThrowHelper.ThrowApplicationException(Marshal.GetHRForLastWin32Error());
                }
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void EnsureIOCompletionPollers()
        {
            _threadAdjustmentLock.Acquire();
            try
            {
                if (_ioCompletionPollers != null)
                {
                    return;
                }

                IOCompletionPoller[] pollers = new IOCompletionPoller[IOCompletionPollerCount];
                for (int i = 0; i < IOCompletionPollerCount; ++i)
                {
                    pollers[i] = new IOCompletionPoller(_ioPorts[i % IOCompletionPortCount]);
                }

                _ioCompletionPollers = pollers;
            }
            catch (Exception ex)
            {
                Environment.FailFast("Failed to initialize IO completion pollers.", ex);
            }
            finally
            {
                _threadAdjustmentLock.Release();
            }
        }

        internal sealed class IOCompletionPoller
        {
            private const int NativeEventCapacity =
#if DEBUG
                32;
#else
                1024;
#endif

            // The events of a batch are packed into balanced binary trees, one work item per tree.
            // A tree is unpacked by the thread that executes its root, so the events of a large tree can
            // end up serialized behind that thread unless other threads steal them, which only happens
            // when they run out of work. Capping the size bounds that delay, at the cost of posting more
            // work items - which is fine, since it only happens for batches that are large to begin with.
            // Anything in the 8 - 64 range performs the same, larger values give up the latency benefit.
            private const int MaxTreeSize = 32;

            private readonly nint _port;
            private readonly unsafe Interop.Kernel32.OVERLAPPED_ENTRY* _nativeEvents;

            // Pool of reusable Event objects to avoid allocating one per completion.
            private readonly ConcurrentQueue<Event>? _eventPool;

            private readonly Thread _thread;

            public IOCompletionPoller(nint port)
            {
                Debug.Assert(port != 0);
                _port = port;

                if (!UnsafeInlineIOCompletionCallbacks)
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        _nativeEvents =
                            (Interop.Kernel32.OVERLAPPED_ENTRY*)
                            NativeMemory.Alloc(NativeEventCapacity, (nuint)sizeof(Interop.Kernel32.OVERLAPPED_ENTRY));
                    }
                    _eventPool = new ConcurrentQueue<Event>();

                    // These threads don't run user code, use a smaller stack size
                    _thread = new Thread(Poll, SmallStackSizeBytes);

                    // Poller threads are typically expected to be few in number and have to compete for time slices with all
                    // other threads that are scheduled to run. They do only a small amount of work and don't run any user code.
                    // In situations where frequently, a large number of threads are scheduled to run, a scheduled poller thread
                    // may be delayed artificially quite a bit. The poller threads are given higher priority than normal to
                    // mitigate that issue. It's unlikely that these threads would starve a system because in such a situation
                    // IO completions would stop occurring. Since the number of IO pollers is configurable, avoid having too
                    // many poller threads at higher priority.
                    if (IOCompletionPollerCount * 4 < Environment.ProcessorCount)
                    {
                        _thread.Priority = ThreadPriority.AboveNormal;
                    }
                }
                else
                {
                    // These threads may run user code, use the default stack size
                    _thread = new Thread(PollAndInlineCallbacks);
                }

                _thread.IsThreadPoolThread = true;
                _thread.IsBackground = true;
                _thread.Name = ".NET TP I/O";

                // Thread pool threads must start in the default execution context without transferring the context, so
                // using UnsafeStart() instead of Start()
                _thread.UnsafeStart();
            }

            private void Poll()
            {
                // SAFETY: To be audited
                unsafe
                {
                    Debug.Assert(_nativeEvents != null);
                }
                Debug.Assert(_eventPool != null);

                // SAFETY: To be audited
                unsafe
                {
                    while (
                        Interop.Kernel32.GetQueuedCompletionStatusEx(
                            _port,
                            _nativeEvents,
                            NativeEventCapacity,
                            out int nativeEventCount,
                            Timeout.Infinite,
                            false))
                    {
                        Debug.Assert(nativeEventCount > 0);
                        Debug.Assert(nativeEventCount <= NativeEventCapacity);

                        // Pack the events into balanced binary trees and post each tree to the thread pool
                        // queue as one item. The trees are built directly from the native events buffer and
                        // are unpacked into the local queues as the items execute.
                        for (int i = 0; i < nativeEventCount; i += MaxTreeSize)
                        {
                            Event? root = BuildTree(_nativeEvents, i, Math.Min(MaxTreeSize, nativeEventCount - i));
                            if (root is not null)
                            {
                                ThreadPool.UnsafeQueueUserWorkItemInternal(root, preferLocal: false);
                            }
                        }
                    }
                }

                ThrowHelper.ThrowApplicationException(Marshal.GetHRForLastWin32Error());
            }

            private Event RentEvent()
            {
                Debug.Assert(_eventPool != null);

                return _eventPool.TryDequeue(out Event? existingEvent) ? existingEvent : new Event(_eventPool);
            }

            // Builds a balanced binary tree out of the native events in [start, start + count), returning its root.
            private unsafe Event? BuildTree(Interop.Kernel32.OVERLAPPED_ENTRY* nativeEvents, int start, int count)
            {
                Debug.Assert(_eventPool != null);

                // Scan for the first non-null entry to use as the root. Entries shouldn't be null since null
                // is not posted, but the completion port is shared and could receive one. Skipping such
                // entries may leave the tree slightly unbalanced, which is fine given how rare this is.
                // SAFETY: To be audited
                unsafe
                {
                    while (count > 0 && nativeEvents[start].lpOverlapped == null)
                    {
                        start++;
                        count--;
                    }
                }

                if (count == 0)
                {
                    return null;
                }

                Event root;
                // SAFETY: To be audited
                unsafe
                {
                    Interop.Kernel32.OVERLAPPED_ENTRY* nativeEvent = &nativeEvents[start];
                    root = RentEvent().With(nativeEvent->lpOverlapped, nativeEvent->dwNumberOfBytesTransferred);
                }

                int restCount = count - 1;
                int restStart = start + 1;

                // Give the left side the extra element when the count is odd.
                int leftCount = (restCount + 1) / 2;

                // SAFETY: To be audited
                unsafe
                {
                    root._left = leftCount > 0 ? BuildTree(nativeEvents, restStart, leftCount) : null;
                    root._right = restCount > leftCount ? BuildTree(nativeEvents, restStart + leftCount, restCount - leftCount) : null;
                }

                return root;
            }

            private void PollAndInlineCallbacks()
            {
                // SAFETY: To be audited
                unsafe
                {
                    Debug.Assert(_nativeEvents == null);
                }
                Debug.Assert(_eventPool == null);

                while (true)
                {
                    uint errorCode = Interop.Errors.ERROR_SUCCESS;
                    uint bytesTransferred;
                    nint nativeOverlappedPtr;
                    // SAFETY: To be audited
                    unsafe
                    {
                        if (!Interop.Kernel32.GetQueuedCompletionStatus(
                                _port,
                                out bytesTransferred,
                                out _,
                                out nativeOverlappedPtr,
                                Timeout.Infinite))
                        {
                            errorCode = (uint)Marshal.GetLastPInvokeError();
                        }
                    }

                    var nativeOverlapped = (NativeOverlapped*)nativeOverlappedPtr;
                    if (nativeOverlapped == null) // shouldn't be null since null is not posted
                    {
                        continue;
                    }

                    if (NativeRuntimeEventSource.Log.IsEnabled())
                    {
                        // SAFETY: To be audited
                        unsafe
                        {
                            NativeRuntimeEventSource.Log.ThreadPoolIODequeue(nativeOverlapped);
                        }
                    }

                    // SAFETY: To be audited
                    unsafe
                    {
                        IOCompletionCallbackHelper.PerformSingleIOCompletionCallback(errorCode, bytesTransferred, nativeOverlapped);
                    }
                }
            }

            internal sealed partial class Event : IThreadPoolWorkItem
            {
                private readonly ConcurrentQueue<Event> _pool;
                public Event? _left;
                public Event? _right;

                public unsafe NativeOverlapped* nativeOverlapped;
                public uint bytesTransferred;

                // Assuming that Event + overhead of a queue slot takes ~ 64 bytes,
                // we will limit the number of events in the pool to 1MB / 64bytes = 16k items
                // to prevent unlimited growth in edge cases.
                // The count of events in flight per poller should normally be much less than this.
                private const int MaxEventPoolCount = 1024 * 1024 / 64;

                public Event(ConcurrentQueue<Event> pool)
                {
                    _pool = pool;
                }

                public unsafe Event With(NativeOverlapped* nativeOverlapped, uint bytesTransferred)
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        this.nativeOverlapped = nativeOverlapped;
                    }
                    this.bytesTransferred = bytesTransferred;
                    return this;
                }

                void IThreadPoolWorkItem.Execute()
                {
                    // Unpack the child subtrees into the local queue. Each of them will in turn
                    // unpack its own children when it executes.
                    Event? left = _left;
                    Event? right = _right;

                    if (left is not null)
                    {
                        ThreadPool.UnsafeQueueUserWorkItemInternal(left, preferLocal: true);
                    }
                    if (right is not null)
                    {
                        ThreadPool.UnsafeQueueUserWorkItemInternal(right, preferLocal: true);
                    }

                    NativeOverlapped* nativeOverlapped;
                    // SAFETY: To be audited
                    unsafe
                    {
                        nativeOverlapped = this.nativeOverlapped;
                    }
                    uint bytesTransferred = this.bytesTransferred;

                    if (_pool.Count < MaxEventPoolCount)
                    {
                        // SAFETY: To be audited
                        unsafe
                        {
                            this.nativeOverlapped = null;
                        }
                        this.bytesTransferred = 0;
                        _left = null;
                        _right = null;
                        _pool.Enqueue(this);
                    }

                    // SAFETY: To be audited
                    unsafe
                    {
                        Invoke(nativeOverlapped, bytesTransferred);
                    }
                }

                private static unsafe void Invoke(NativeOverlapped* nativeOverlapped, uint bytesTransferred)
                {
                    if (NativeRuntimeEventSource.Log.IsEnabled())
                    {
                        // SAFETY: To be audited
                        unsafe
                        {
                            NativeRuntimeEventSource.Log.ThreadPoolIODequeue(nativeOverlapped);
                        }
                    }

                    // The NtStatus code for the operation is in the InternalLow field
                    uint ntStatus;
                    // SAFETY: To be audited
                    unsafe
                    {
                        ntStatus = (uint)(nint)nativeOverlapped->InternalLow;
                    }
                    uint errorCode = Interop.Errors.ERROR_SUCCESS;
                    if (!Interop.StatusOptions.NT_SUCCESS(ntStatus))
                    {
                        errorCode = Interop.NtDll.RtlNtStatusToDosError((int)ntStatus);
                    }

                    // SAFETY: To be audited
                    unsafe
                    {
                        IOCompletionCallbackHelper.PerformSingleIOCompletionCallback(errorCode, bytesTransferred, nativeOverlapped);
                    }
                }
            }
        }
    }
}
