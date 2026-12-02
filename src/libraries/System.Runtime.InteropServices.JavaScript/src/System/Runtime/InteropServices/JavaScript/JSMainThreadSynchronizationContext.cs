// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Concurrent;
using System.Runtime.ExceptionServices;
using System.Threading;

namespace System.Runtime.InteropServices.JavaScript
{
    /// <summary>
    /// The SynchronizationContext of the main managed thread in the multithreaded CoreCLR browser runtime.
    /// Callbacks run in the main thread's message loop, which also runs JSExports and other calls from the UI,
    /// see interop_mailbox.c. Async Main and async JSExport continuations therefore resume on the main thread.
    /// </summary>
    internal sealed class JSMainThreadSynchronizationContext : SynchronizationContext
    {
        private static JSMainThreadSynchronizationContext? s_instance;

        private readonly ConcurrentQueue<WorkItem> _queue = new();
        private readonly int _managedThreadId = Environment.CurrentManagedThreadId;
        private int _pumpScheduled;

        private readonly struct WorkItem
        {
            public readonly SendOrPostCallback Callback;
            public readonly object? State;
            public readonly ManualResetEventSlim? Signal;

            public WorkItem(SendOrPostCallback callback, object? state, ManualResetEventSlim? signal)
            {
                Callback = callback;
                State = state;
                Signal = signal;
            }
        }

        private JSMainThreadSynchronizationContext()
        {
        }

        // Called on the main managed thread before Main.
        internal static void Install()
        {
            s_instance = new JSMainThreadSynchronizationContext();
            SetSynchronizationContext(s_instance);
        }

        public override SynchronizationContext CreateCopy() => this;

        public override void Post(SendOrPostCallback d, object? state)
        {
            Enqueue(new WorkItem(d, state, null));
        }

        public override void Send(SendOrPostCallback d, object? state)
        {
            if (Environment.CurrentManagedThreadId == _managedThreadId)
            {
                d(state);
                return;
            }

            ExceptionDispatchInfo? error = null;
            using var signal = new ManualResetEventSlim(false);
            Enqueue(new WorkItem(s =>
            {
                try
                {
                    d(s);
                }
                catch (Exception ex)
                {
                    error = ExceptionDispatchInfo.Capture(ex);
                }
            }, state, signal));
            signal.Wait();
            error?.Throw();
        }

        private void Enqueue(WorkItem item)
        {
            _queue.Enqueue(item);
            // One pump request in the mailbox at a time.
            if (Interlocked.Exchange(ref _pumpScheduled, 1) == 0)
            {
                Interop.Runtime.ScheduleMainThreadPump();
            }
        }

        // Called from the main thread's message loop.
        internal static void Pump()
        {
            s_instance!.PumpCore();
        }

        private void PumpCore()
        {
            // Items posted after this point schedule another pump, so mailbox requests queued meanwhile
            // (such as JSExport calls from the UI) are not starved by callbacks that post more callbacks.
            Volatile.Write(ref _pumpScheduled, 0);
            for (int count = _queue.Count; count > 0 && _queue.TryDequeue(out WorkItem item); count--)
            {
                try
                {
                    item.Callback(item.State);
                }
                finally
                {
                    item.Signal?.Set();
                }
            }
        }
    }
}
