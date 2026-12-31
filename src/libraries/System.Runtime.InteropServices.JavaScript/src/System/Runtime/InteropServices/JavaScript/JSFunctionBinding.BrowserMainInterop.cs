// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if FEATURE_BROWSER_MAIN_INTEROP
using System.Runtime.CompilerServices;
using System.Threading;

namespace System.Runtime.InteropServices.JavaScript;

public sealed partial class JSFunctionBinding
{
    // Keep in sync with the call-scoped frame in main-interop-mailbox.ts.
    private enum CallScopedWord { State, Endpoint, Value }
    private enum CallScopedState { Idle, ImportReady, CallbackReady, CallbackDone, Completed, Failed, Closed, TimedOut }
    private enum CallScopedLease { Available, Active, Retiring, Retired }

    private bool _isCallScopedImport;
    private Thread? _importThread;

    private static readonly AsyncLocal<CallScopedExportScope?> s_callScopedExport = new();

    [ThreadStatic]
    private static Func<int, int>? t_callScopedCallback;

    internal sealed class CallScopedExportScope(int address, int generation, JSHostImplementation.JSThreadBlockingMode waitMode)
    {
        internal readonly int Address = address;
        internal readonly int Generation = generation;
        internal readonly JSHostImplementation.JSThreadBlockingMode WaitMode = waitMode;
    }

    internal readonly ref struct BlockingWaitScope
    {
        private readonly (bool Throw, bool Warn) _previous;
        private readonly bool _restore;

        internal BlockingWaitScope(JSHostImplementation.JSThreadBlockingMode mode)
        {
            _restore = mode != JSHostImplementation.JSThreadBlockingMode.PreventSynchronousJSExport;
            if (_restore)
            {
                _previous = SetBlockingWait(null,
                    mode == JSHostImplementation.JSThreadBlockingMode.ThrowWhenBlockingWait,
                    mode == JSHostImplementation.JSThreadBlockingMode.WarnWhenBlockingWait);
            }
        }

        public void Dispose()
        {
            if (_restore)
            {
                SetBlockingWait(null, _previous.Throw, _previous.Warn);
            }
        }

        [UnsafeAccessor(UnsafeAccessorKind.StaticMethod, Name = "SetJSInteropBlockingWait")]
        private static safe extern (bool Throw, bool Warn) SetBlockingWait(Thread? thread, bool throwOnBlockingWait, bool warnOnBlockingWait);
    }

    internal static CallScopedExportScope? CurrentCallScopedExport
    {
        get => s_callScopedExport.Value;
        set => s_callScopedExport.Value = value;
    }

    private static JSFunctionBinding BindCallScopedImport(string functionName, ReadOnlySpan<JSMarshalerType> signatures)
    {
        if (functionName != "invoke" || signatures.Length != 2
            || signatures[0]._kind != MarshalerKind.Int32
            || signatures[1]._kind != MarshalerKind.Int32)
        {
            throw new PlatformNotSupportedException(SR.CallScopedImportSignature);
        }

        return new JSFunctionBinding { _isCallScopedImport = true };
    }

    // The fixture supplies only the typed callback; it never receives the frame.
    internal static int InvokeWithCallScopedCallback(Func<int> invoke, Func<int, int> callback)
    {
        Func<int, int>? previous = t_callScopedCallback;
        t_callScopedCallback = callback;
        try
        {
            return invoke();
        }
        finally
        {
            t_callScopedCallback = previous;
        }
    }

    private static void InvokeCallScopedImport(Span<JSMarshalerArgument> arguments)
    {
        CallScopedExportScope scope = CurrentCallScopedExport ?? throw new InvalidOperationException(SR.CallScopedImportNoFrame);
        Func<int, int> callback = t_callScopedCallback ?? throw new InvalidOperationException(SR.CallScopedImportNoCallback);
        if (arguments.Length != 3 || arguments[2].slot.Kind != MarshalerKind.Int32)
        {
            throw new InvalidOperationException(SR.CallScopedImportSignature);
        }

        arguments[2].ToManaged(out int value);
        unsafe
        {
            arguments[1].ToJS(RunCallScopedImport(value, scope, callback));
        }
    }

    private static unsafe int RunCallScopedImport(int value, CallScopedExportScope scope, Func<int, int> callback)
    {
        long* address = (long*)(nuint)unchecked((uint)scope.Address);
        Span<long> metadata;
        unsafe
        {
            metadata = new(address, 2);
        }
        ref long lease = ref metadata[0];
        long generation = (long)scope.Generation << 32;
        long available = generation | (long)CallScopedLease.Available;
        long active = generation | (long)CallScopedLease.Active;
        if (Interlocked.CompareExchange(ref lease, active, available) != available)
        {
            throw new InvalidOperationException(SR.CallScopedImportFrameNotOwned);
        }

        try
        {
            Span<int> frame;
            unsafe
            {
                frame = new(address + metadata.Length, (int)CallScopedWord.Value + 1);
            }
            return RunOwnedCallScopedImport(value, frame, callback, ref lease, active, Volatile.Read(ref metadata[1]), scope.WaitMode);
        }
        finally
        {
            // The dispatcher may be waiting to reuse the frame; no payload access after this store.
            Interlocked.Exchange(ref lease, generation | (long)CallScopedLease.Retired);
        }
    }

    private static int RunOwnedCallScopedImport(int value, Span<int> frame, Func<int, int> callback, ref long lease, long active, long deadline,
        JSHostImplementation.JSThreadBlockingMode waitMode)
    {
        ref int state = ref frame[(int)CallScopedWord.State];
        ref int message = ref frame[(int)CallScopedWord.Value];
        ref int endpoint = ref frame[(int)CallScopedWord.Endpoint];
        ThrowIfCallScopedImportExpired(deadline);
        CallScopedState initialState = (CallScopedState)Volatile.Read(ref state);
        if (initialState != CallScopedState.Idle)
        {
            throw CallScopedImportEnded(initialState);
        }

        Volatile.Write(ref endpoint, Environment.CurrentManagedThreadId);
        Volatile.Write(ref message, value);
        PublishCallScopedState(ref state, CallScopedState.Idle, CallScopedState.ImportReady);
        while (true)
        {
            ThrowIfCallScopedImportExpired(deadline);
            if (Volatile.Read(ref lease) != active)
            {
                throw new InvalidOperationException(SR.CallScopedImportClosed);
            }

            CallScopedState currentState = (CallScopedState)Volatile.Read(ref state);
            switch (currentState)
            {
                case CallScopedState.CallbackReady:
                    if (Volatile.Read(ref endpoint) != Environment.CurrentManagedThreadId)
                    {
                        throw new InvalidOperationException(SR.CallScopedImportFrameNotOwned);
                    }

                    int result;
                    using (new BlockingWaitScope(waitMode))
                    {
                        result = callback(Volatile.Read(ref message));
                    }
                    ThrowIfCallScopedImportExpired(deadline);
                    Volatile.Write(ref message, result);
                    PublishCallScopedState(ref state, CallScopedState.CallbackReady, CallScopedState.CallbackDone);
                    break;
                case CallScopedState.Completed:
                    return Volatile.Read(ref message);
                case CallScopedState.Closed:
                case CallScopedState.Failed:
                case CallScopedState.TimedOut:
                    throw CallScopedImportEnded(currentState);
                default:
                    Thread.Sleep(1);
                    break;
            }
        }
    }

    private static void ThrowIfCallScopedImportExpired(long deadline)
    {
        if (Environment.TickCount64 >= deadline)
        {
            throw new TimeoutException(SR.CallScopedImportTimeout);
        }
    }

    private static void PublishCallScopedState(ref int state, CallScopedState from, CallScopedState to)
    {
        CallScopedState previous = (CallScopedState)Interlocked.CompareExchange(ref state, (int)to, (int)from);
        if (previous != from)
        {
            throw CallScopedImportEnded(previous);
        }
    }

    private static Exception CallScopedImportEnded(CallScopedState state) => state == CallScopedState.TimedOut
        ? new TimeoutException(SR.CallScopedImportTimeout)
        : new InvalidOperationException(SR.CallScopedImportClosed);
}
#endif
