// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if FEATURE_BROWSER_MAIN_INTEROP
using System.Threading;

namespace System.Runtime.InteropServices.JavaScript;

public sealed partial class JSFunctionBinding
{
    // Keep in sync with the causal frame in main-interop-mailbox.ts.
    private enum CausalWord { State, Endpoint, Value }
    private enum CausalState { Idle, ImportReady, CallbackReady, CallbackDone, Completed, Failed, Closed }
    private enum CausalLease { Available, Active, Retiring, Retired }

    private bool _isCausalImport;

    private static readonly AsyncLocal<CausalExportScope?> s_causalExport = new();

    [ThreadStatic]
    private static Func<int, int>? t_causalCallback;

    internal sealed class CausalExportScope(int address, int generation)
    {
        internal readonly int Address = address;
        internal readonly int Generation = generation;
    }

    internal static CausalExportScope? CurrentCausalExport
    {
        get => s_causalExport.Value;
        set => s_causalExport.Value = value;
    }

    private static JSFunctionBinding BindCausalImport(string functionName, ReadOnlySpan<JSMarshalerType> signatures)
    {
        if (functionName != "invoke" || signatures.Length != 2
            || signatures[0]._kind != MarshalerKind.Int32
            || signatures[1]._kind != MarshalerKind.Int32)
        {
            throw new PlatformNotSupportedException(SR.CausalImportSignature);
        }

        return new JSFunctionBinding { _isCausalImport = true };
    }

    // The fixture supplies only the typed callback; it never receives the frame.
    internal static int InvokeWithCausalCallback(Func<int> invoke, Func<int, int> callback)
    {
        Func<int, int>? previous = t_causalCallback;
        t_causalCallback = callback;
        try
        {
            return invoke();
        }
        finally
        {
            t_causalCallback = previous;
        }
    }

    private static void InvokeCausalImport(Span<JSMarshalerArgument> arguments)
    {
        CausalExportScope scope = CurrentCausalExport ?? throw new InvalidOperationException(SR.CausalImportNoFrame);
        Func<int, int> callback = t_causalCallback ?? throw new InvalidOperationException(SR.CausalImportNoCallback);
        if (arguments.Length != 3 || arguments[2].slot.Kind != MarshalerKind.Int32)
        {
            throw new InvalidOperationException(SR.CausalImportSignature);
        }

        arguments[2].ToManaged(out int value);
        arguments[1].ToJS(RunCausalImport(value, scope, callback));
    }

    private static unsafe int RunCausalImport(int value, CausalExportScope scope, Func<int, int> callback)
    {
        long* address = (long*)(nuint)unchecked((uint)scope.Address);
        ref long lease = ref new Span<long>(address, 1)[0];
        long generation = (long)scope.Generation << 32;
        long available = generation | (long)CausalLease.Available;
        long active = generation | (long)CausalLease.Active;
        if (Interlocked.CompareExchange(ref lease, active, available) != available)
        {
            throw new InvalidOperationException(SR.CausalImportFrameNotOwned);
        }

        try
        {
            Span<int> frame = new(address + 1, (int)CausalWord.Value + 1);
            return RunOwnedCausalImport(value, frame, callback, ref lease, active);
        }
        finally
        {
            // The dispatcher may be waiting to reuse the frame; no payload access after this store.
            Interlocked.Exchange(ref lease, generation | (long)CausalLease.Retired);
        }
    }

    private static int RunOwnedCausalImport(int value, Span<int> frame, Func<int, int> callback, ref long lease, long active)
    {
        ref int state = ref frame[(int)CausalWord.State];
        ref int message = ref frame[(int)CausalWord.Value];
        ref int endpoint = ref frame[(int)CausalWord.Endpoint];
        if (Volatile.Read(ref state) != (int)CausalState.Idle)
        {
            throw new InvalidOperationException(SR.CausalImportClosed);
        }

        Volatile.Write(ref endpoint, Environment.CurrentManagedThreadId);
        Volatile.Write(ref message, value);
        PublishCausalState(ref state, CausalState.Idle, CausalState.ImportReady);
        long start = Environment.TickCount64;
        while (Environment.TickCount64 - start < 10_000)
        {
            if (Volatile.Read(ref lease) != active)
            {
                throw new InvalidOperationException(SR.CausalImportClosed);
            }

            switch ((CausalState)Volatile.Read(ref state))
            {
                case CausalState.CallbackReady:
                    if (Volatile.Read(ref endpoint) != Environment.CurrentManagedThreadId)
                    {
                        throw new InvalidOperationException(SR.CausalImportFrameNotOwned);
                    }

                    Volatile.Write(ref message, callback(Volatile.Read(ref message)));
                    PublishCausalState(ref state, CausalState.CallbackReady, CausalState.CallbackDone);
                    break;
                case CausalState.Completed:
                    return Volatile.Read(ref message);
                case CausalState.Closed:
                case CausalState.Failed:
                    throw new InvalidOperationException(SR.CausalImportClosed);
                default:
                    Thread.Sleep(1);
                    break;
            }
        }

        throw new TimeoutException(SR.CausalImportTimeout);
    }

    private static void PublishCausalState(ref int state, CausalState from, CausalState to)
    {
        if (Interlocked.CompareExchange(ref state, (int)to, (int)from) != (int)from)
        {
            throw new InvalidOperationException(SR.CausalImportClosed);
        }
    }
}
#endif
