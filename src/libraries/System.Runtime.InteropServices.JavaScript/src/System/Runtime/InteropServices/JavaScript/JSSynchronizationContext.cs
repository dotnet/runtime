// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if FEATURE_WASM_MANAGED_THREADS

using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using System.Threading;

namespace System.Runtime.InteropServices.JavaScript
{
    /// <summary>
    /// The SynchronizationContext of a managed thread with JS interop: the main managed thread, paired with the UI thread,
    /// or a JSWebWorker thread, paired with its own JS realm pthread. Callbacks run in the message loop of the managed thread,
    /// which also runs JSExports and other calls from its JS realm, see interop_mailbox.c.
    /// </summary>
    internal sealed class JSSynchronizationContext : SynchronizationContext
    {
        internal readonly JSProxyContext ProxyContext;

        // Guards the queue and the lifetime of the thread's mailbox: nothing is posted to it after Dispose.
        private readonly object _lock = new();
        private readonly Queue<WorkItem> _queue = new();
        private bool _pumpScheduled;
        private CancellationTokenRegistration _cancellationTokenRegistration;

        internal SynchronizationContext? previousSynchronizationContext;
        internal volatile bool _isDisposed;
        internal volatile bool _isCancellationRequested;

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

        private static readonly object s_networkingLock = new();
        private static JSProxyContext? s_networkingContext;

        internal static bool IsNetworkingContext(JSProxyContext context) => context == Volatile.Read(ref s_networkingContext);

        // The context of the HTTP and WebSocket calls from threads without own JS realm, see JSProxyContext.SealJSImportCapturing.
        // Its thread only runs the message loop, so that fetch and sockets don't wait for the UI thread.
        internal static JSProxyContext NetworkingContext => Volatile.Read(ref s_networkingContext) ?? StartNetworkingContext();

        private static JSProxyContext StartNetworkingContext()
        {
            lock (s_networkingLock)
            {
                if (s_networkingContext is JSProxyContext existing)
                {
                    return existing;
                }

                JSProxyContext? started = null;
                Exception? error = null;
                // not disposed, the thread could still be in Set() when Wait() returns
                var ready = new ManualResetEventSlim(false);
                var thread = new Thread(() =>
                {
                    try
                    {
                        started = InstallWebWorkerInterop(false, CancellationToken.None).ProxyContext;
                        // no user code runs on this thread
                        Thread.ThrowOnBlockingWaitOnJSInteropThread = false;
                        Thread.WarnOnBlockingWaitOnJSInteropThread = false;
                    }
                    catch (Exception ex)
                    {
                        error = ex;
                    }
                    finally
                    {
                        ready.Set();
                    }
                    if (error == null)
                    {
                        Interop.Runtime.RunDispatcher();
                    }
                });
                thread.IsBackground = true;
                thread.Name = ".NET JS Networking";
                thread.Start();
                ready.Wait();
                if (error != null)
                {
                    ExceptionDispatchInfo.Throw(error);
                }
                Volatile.Write(ref s_networkingContext, started);
                return started!;
            }
        }

        private JSSynchronizationContext(bool isMainThread, nint jsMailbox)
        {
            ProxyContext = new JSProxyContext(isMainThread, this, jsMailbox);
        }

        // Called on the main managed thread before any JSExport, or on a new JSWebWorker thread.
        public static JSSynchronizationContext InstallWebWorkerInterop(bool isMainThread, CancellationToken cancellationToken)
        {
            nint jsMailbox = isMainThread
                ? Interop.Runtime.GetUIMailbox()
                : Interop.Runtime.CreateRealm(Interop.Runtime.GetCurrentMailbox());
            if (jsMailbox == 0)
            {
                throw new InvalidOperationException("Failed to start the JS realm of the JSWebWorker.");
            }

            var ctx = new JSSynchronizationContext(isMainThread, jsMailbox);
            ctx.previousSynchronizationContext = Current;
            SetSynchronizationContext(ctx);

            if (!isMainThread)
            {
                switch (JSProxyContext.ThreadBlockingMode)
                {
                    case JSHostImplementation.JSThreadBlockingMode.ThrowWhenBlockingWait:
                        Thread.ThrowOnBlockingWaitOnJSInteropThread = true;
                        break;
                    case JSHostImplementation.JSThreadBlockingMode.WarnWhenBlockingWait:
                    case JSHostImplementation.JSThreadBlockingMode.PreventSynchronousJSExport:
                        Thread.WarnOnBlockingWaitOnJSInteropThread = true;
                        break;
                }
            }

            var proxyContext = ctx.ProxyContext;
            JSProxyContext.CurrentThreadContext = proxyContext;
            JSProxyContext.ExecutionContext = proxyContext;
            if (isMainThread)
            {
                JSProxyContext.MainThreadContext = proxyContext;
            }

            // The realm stamps this context on the calls into managed code. A new realm handles it after its startup.
            Interop.Runtime.DispatchToRealm(jsMailbox, Interop.Runtime.OpInstallRealm, proxyContext.ContextHandle, 0);

            if (cancellationToken.CanBeCanceled)
            {
                ctx._cancellationTokenRegistration = cancellationToken.Register(static o => ((JSSynchronizationContext)o!).OnCancellationRequested(), ctx);
            }
            return ctx;
        }

        // Called on the JSWebWorker thread. Stops the JS realm, then the message loop of this thread, see JSWebWorker.
        internal void UninstallWebWorkerInterop()
        {
            var proxyContext = ProxyContext;
            if (_isDisposed || proxyContext.IsMainThread)
            {
                return;
            }
            if (!proxyContext.IsCurrentThread())
            {
                Environment.FailFast($"UninstallWebWorkerInterop must be called on the JSWebWorker thread, ManagedThreadId: {Environment.CurrentManagedThreadId}. {Environment.NewLine} {Environment.StackTrace}");
            }
            if (Current == this)
            {
                SetSynchronizationContext(previousSynchronizationContext);
            }

            lock (proxyContext)
            {
                // From now on, releasing a proxy doesn't call the realm, which disposes all its proxies.
                proxyContext._isRealmUninstalled = true;
            }
            // The realm may still call this thread, with the context handle which is valid until Dispose below.
            Interop.Runtime.DispatchToRealm(proxyContext.JSNativeTID, Interop.Runtime.OpUninstallRealm, 0, 0);

            // also disposes this instance
            proxyContext.Dispose();

            JSProxyContext.CurrentThreadContext = null;
            JSProxyContext.ExecutionContext = null;
            Thread.ThrowOnBlockingWaitOnJSInteropThread = false;
            Thread.WarnOnBlockingWaitOnJSInteropThread = false;

            Interop.Runtime.PostToRealm(proxyContext.NativeTID, Interop.Runtime.OpStopDispatcher, 0, 0);
        }

        public override SynchronizationContext CreateCopy() => this;

        public override void Post(SendOrPostCallback d, object? state)
        {
            // Unlike Send, callbacks posted after the JSWebWorker was canceled or stopped are dropped, they can't run anymore.
            // Throwing would crash the process when called by an await continuation, for example after WaitAsync(cancellationToken).
            TryEnqueue(new WorkItem(d, state, null));
        }

        public override void Send(SendOrPostCallback d, object? state)
        {
            if (ProxyContext.IsCurrentThread())
            {
                d(state);
                return;
            }

            ThrowIfStopped();
            Thread.AssureBlockingPossible();

            ExceptionDispatchInfo? error = null;
            bool ran = false;
            using var signal = new ManualResetEventSlim(false);
            if (TryEnqueue(new WorkItem(s =>
            {
                ran = true;
                try
                {
                    d(s);
                }
                catch (Exception ex)
                {
                    error = ExceptionDispatchInfo.Capture(ex);
                }
            }, state, signal)))
            {
                signal.Wait();
            }
            error?.Throw();
            if (!ran)
            {
                // the callback was pending when the JSWebWorker was canceled or stopped
                if (_isCancellationRequested)
                {
                    throw new OperationCanceledException();
                }
                ObjectDisposedException.ThrowIf(true, this);
            }
        }

        private void ThrowIfStopped()
        {
            ObjectDisposedException.ThrowIf(_isDisposed, this);
            if (_isCancellationRequested)
            {
                throw new OperationCanceledException();
            }
        }

        private bool TryEnqueue(WorkItem item)
        {
            lock (_lock)
            {
                if (_isDisposed || _isCancellationRequested)
                {
                    return false;
                }
                _queue.Enqueue(item);
                SchedulePump();
                return true;
            }
        }

        // One pump request in the mailbox at a time. While we could pump right away on the owner thread,
        // a pump request lets the other requests in the mailbox run in between, such as calls from the realm.
        private void SchedulePump()
        {
            if (!_pumpScheduled)
            {
                _pumpScheduled = true;
                Interop.Runtime.PostToRealm(ProxyContext.NativeTID, Interop.Runtime.OpPumpSyncContext, 0, 0);
            }
        }

        // Called on any thread.
        private void OnCancellationRequested()
        {
            lock (_lock)
            {
                if (_isDisposed)
                {
                    return;
                }
                _isCancellationRequested = true;
                // the pump stops the JSWebWorker
                SchedulePump();
            }
        }

        // Called from the message loop of the owner thread, see JavaScriptExports.PumpSynchronizationContext.
        internal void Pump()
        {
            int count;
            lock (_lock)
            {
                _pumpScheduled = false;
                count = _queue.Count;
            }
            if (Current == null && !_isDisposed)
            {
                SetSynchronizationContext(this);
            }
            // Items posted meanwhile schedule another pump, so requests queued in the mailbox
            // are not starved by callbacks which post more callbacks.
            for (; count > 0 && !_isDisposed && !_isCancellationRequested; count--)
            {
                WorkItem item;
                lock (_lock)
                {
                    item = _queue.Dequeue();
                }
                try
                {
                    // Like the thread pool, an unhandled exception in a posted callback terminates the process.
                    item.Callback(item.State);
                }
                finally
                {
                    item.Signal?.Set();
                }
            }
            if (_isCancellationRequested)
            {
                UninstallWebWorkerInterop();
            }
        }

        // Called by JSProxyContext.Dispose on the owner thread.
        internal void Dispose()
        {
            WorkItem[] pending;
            lock (_lock)
            {
                if (_isDisposed)
                {
                    return;
                }
                _isDisposed = true;
                pending = _queue.ToArray();
                _queue.Clear();
            }
            foreach (var item in pending)
            {
                // Send checks the state after the wait
                item.Signal?.Set();
            }
            _cancellationTokenRegistration.Dispose();
            previousSynchronizationContext = null;
        }
    }
}

#endif
