// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if FEATURE_WASM_MANAGED_THREADS

#pragma warning disable CA1416

using System.Threading;
using System.Threading.Tasks;

namespace System.Runtime.InteropServices.JavaScript
{
    /// <summary>
    /// This is draft for possible public API of browser thread (web worker) dedicated to JS interop workloads.
    /// The method names are unique to make it easy to call them via reflection for now. All of them should be just `RunAsync` probably.
    /// </summary>
    public static class JSWebWorker
    {
        // temporary, for easy reflection
        internal static Task RunAsyncVoid(Func<Task> body, CancellationToken cancellationToken) => RunAsync(body, cancellationToken);
        internal static Task<T> RunAsyncGeneric<T>(Func<Task<T>> body, CancellationToken cancellationToken) => RunAsync(body, cancellationToken);

        public static Task<T> RunAsync<T>(Func<Task<T>> body)
        {
            return RunAsync(body, CancellationToken.None);
        }

        public static Task RunAsync(Func<Task> body)
        {
            return RunAsync(body, CancellationToken.None);
        }

        public static Task<T> RunAsync<T>(Func<Task<T>> body, CancellationToken cancellationToken)
        {
            var instance = new JSWebWorkerInstance<T>(body, cancellationToken);
            return instance.Start();
        }

        public static Task RunAsync(Func<Task> body, CancellationToken cancellationToken)
        {
            var instance = new JSWebWorkerInstance<int>(async () =>
            {
                await body().ConfigureAwait(false);
                return 0;
            }, cancellationToken);
            return instance.Start();
        }

        // The managed thread runs the body and its message loop. JS code runs in a JS realm on another pthread,
        // which it pairs with, see JSSynchronizationContext.
        internal sealed class JSWebWorkerInstance<T>
        {
            private readonly TaskCompletionSource<T> _taskCompletionSource;
            private readonly Thread _thread;
            private readonly CancellationToken _cancellationToken;
            private readonly Func<Task<T>> _body;
            private JSSynchronizationContext? _jsSynchronizationContext;

            public JSWebWorkerInstance(Func<Task<T>> body, CancellationToken cancellationToken)
            {
                // Task created from this TCS is consumed by external caller, on outer thread.
                // We don't want the continuations of that task to run on JSWebWorker
                // only the tasks created inside of the callback should run in JSWebWorker
                _taskCompletionSource = new TaskCompletionSource<T>(this, TaskCreationOptions.RunContinuationsAsynchronously);
                _thread = new Thread(ThreadMain);
                _thread.Name = "JSWebWorker";
                _cancellationToken = cancellationToken;
                _body = body;
            }

            public Task<T> Start()
            {
                _thread.Start();
                return _taskCompletionSource.Task;
            }

            private void ThreadMain()
            {
                if (_cancellationToken.IsCancellationRequested)
                {
                    _taskCompletionSource.TrySetCanceled(_cancellationToken);
                    return;
                }

                try
                {
                    // JSSynchronizationContext also registers to _cancellationToken, it stops this thread
                    _jsSynchronizationContext = JSSynchronizationContext.InstallWebWorkerInterop(false, _cancellationToken);
                }
                catch (Exception ex)
                {
                    _taskCompletionSource.TrySetException(ex);
                    return;
                }

                using (_cancellationToken.UnsafeRegister(static (o) =>
                {
                    // this could be executing on any thread
                    var self = (JSWebWorkerInstance<T>)o!;
                    self._taskCompletionSource.TrySetCanceled(self._cancellationToken);
                }, this))
                {
                    try
                    {
                        var childScheduler = TaskScheduler.FromCurrentSynchronizationContext();
                        _body().ContinueWith(static (t, o) => ((JSWebWorkerInstance<T>)o!).Complete(t),
                            this, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, childScheduler);
                    }
                    catch (Exception ex)
                    {
                        Complete(Task.FromException<T>(ex));
                    }

                    // Runs JSExports, callbacks and continuations of this thread until UninstallWebWorkerInterop.
                    Interop.Runtime.RunDispatcher();
                }
                _jsSynchronizationContext = null;
            }

            // Runs on this thread.
            private void Complete(Task<T> result)
            {
                _jsSynchronizationContext!.UninstallWebWorkerInterop();
                _taskCompletionSource.TrySetFromTask(result);
            }
        }
    }
}

#endif
