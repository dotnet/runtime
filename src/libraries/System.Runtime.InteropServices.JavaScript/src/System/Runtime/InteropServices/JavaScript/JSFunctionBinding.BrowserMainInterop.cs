// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#if FEATURE_BROWSER_MAIN_INTEROP
using System.Threading;

namespace System.Runtime.InteropServices.JavaScript;

public sealed partial class JSFunctionBinding
{
    // Keep in sync with the causal frame in main-interop-mailbox.ts.
    private enum CausalWord { Generation, State, Endpoint, Value }
    private enum CausalState { Idle, ImportReady, CallbackReady, CallbackDone, Completed, Failed, Closed }

    private bool _isCausalImport;

    [ThreadStatic]
    private static CausalImportScope? t_causalImport;

    private sealed class CausalImportScope(int address, int generation, Func<int, int> callback)
    {
        internal readonly int Address = address;
        internal readonly int Generation = generation;
        internal readonly Func<int, int> Callback = callback;
    }

    private static JSFunctionBinding BindCausalImport(string functionName, ReadOnlySpan<JSMarshalerType> signatures)
    {
        if (functionName != "invoke" || signatures.Length != 2
            || signatures[0]._signatureType.Kind != MarshalerKind.Int32
            || signatures[1]._signatureType.Kind != MarshalerKind.Int32)
        {
            throw new PlatformNotSupportedException(SR.CausalImportSignature);
        }

        return new JSFunctionBinding { _isCausalImport = true };
    }

    // The test supplies the frame from the export dispatcher, not from the Window import arguments.
    internal static int InvokeCausalImportInScope(int address, int generation, Func<int> invoke, Func<int, int> callback)
    {
        if (t_causalImport is not null)
        {
            throw new InvalidOperationException(SR.CausalImportFrameNotOwned);
        }

        t_causalImport = new CausalImportScope(address, generation, callback);
        try
        {
            return invoke();
        }
        finally
        {
            t_causalImport = null;
        }
    }

    private static void InvokeCausalImport(Span<JSMarshalerArgument> arguments)
    {
        CausalImportScope scope = t_causalImport ?? throw new InvalidOperationException(SR.CausalImportNoFrame);
        if (arguments.Length != 3 || arguments[2].slot.Kind != MarshalerKind.Int32)
        {
            throw new InvalidOperationException(SR.CausalImportSignature);
        }

        arguments[2].ToManaged(out int value);
        arguments[1].ToJS(RunCausalImport(value, scope));
    }

    private static unsafe int RunCausalImport(int value, CausalImportScope scope)
    {
        Span<int> frame = new((void*)(nuint)unchecked((uint)scope.Address), (int)CausalWord.Value + 1);
        ref int state = ref frame[(int)CausalWord.State];
        ref int message = ref frame[(int)CausalWord.Value];
        ref int endpoint = ref frame[(int)CausalWord.Endpoint];
        if (Volatile.Read(ref frame[(int)CausalWord.Generation]) != scope.Generation
            || Volatile.Read(ref state) != (int)CausalState.Idle)
        {
            throw new InvalidOperationException(SR.CausalImportFrameNotOwned);
        }

        Volatile.Write(ref endpoint, Environment.CurrentManagedThreadId);
        Volatile.Write(ref message, value);
        PublishCausalState(ref state, CausalState.Idle, CausalState.ImportReady);
        long start = Environment.TickCount64;
        while (Environment.TickCount64 - start < 10_000)
        {
            switch ((CausalState)Volatile.Read(ref state))
            {
                case CausalState.CallbackReady:
                    if (Volatile.Read(ref frame[(int)CausalWord.Generation]) != scope.Generation
                        || Volatile.Read(ref endpoint) != Environment.CurrentManagedThreadId)
                    {
                        throw new InvalidOperationException(SR.CausalImportFrameNotOwned);
                    }

                    Volatile.Write(ref message, scope.Callback(Volatile.Read(ref message)));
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
