// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;

namespace System.Runtime.InteropServices.JavaScript.CausalPrototype;

public static partial class CausalInteropTest
{
    private enum Word { Generation, State, Endpoint, Value }
    private enum State { Idle, ImportReady, CallbackReady, CallbackDone, Completed, Failed, Closed }

    [JSExport]
    [return: JSMarshalAs<JSType.Promise<JSType.Number>>]
    public static Task<int> OnMain(int value, int address, int generation)
    {
        MainThreadExportTest.AssertMain();
        return Task.FromResult(Import(value, address, generation, Environment.CurrentManagedThreadId));
    }

    [JSExport]
    [return: JSMarshalAs<JSType.Promise<JSType.Number>>]
    [UnconditionalSuppressMessage("Interoperability", "CA1416", Justification = "The test calls this export only with the opt-in threaded Browser runtime.")]
    public static Task<int> OnPthread(int value, int address, int generation)
    {
        MainThreadExportTest.AssertMain();
        int mainThread = Environment.CurrentManagedThreadId;
        var result = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        new Thread(() =>
        {
            try
            {
                int endpoint = Environment.CurrentManagedThreadId;
                if (endpoint == mainThread)
                    throw new InvalidOperationException("The import did not originate on a non-Main pthread.");
                result.SetResult(Import(value, address, generation, endpoint));
            }
            catch (Exception error)
            {
                result.SetException(error);
            }
        }) { IsBackground = true }.Start();
        return result.Task;
    }

    // The test endpoint owns its half of the frame until the reverse import returns.
    // The runtime supplies this address; an arbitrary JS argument is never used as a pointer.
    private static unsafe int Import(int value, int address, int generation, int endpoint)
    {
        int* frame = (int*)(nuint)unchecked((uint)address);
        ref int state = ref frame[(int)Word.State];
        ref int message = ref frame[(int)Word.Value];
        if (Volatile.Read(ref frame[(int)Word.Generation]) != generation || Volatile.Read(ref state) != (int)State.Idle)
            throw new InvalidOperationException("The reverse import does not own this frame.");

        Volatile.Write(ref frame[(int)Word.Endpoint], endpoint);
        Volatile.Write(ref message, value);
        Publish(State.Idle, State.ImportReady);
        long start = Environment.TickCount64;
        while (Environment.TickCount64 - start < 10_000)
        {
            switch ((State)Volatile.Read(ref state))
            {
                case State.CallbackReady:
                    if (Volatile.Read(ref frame[(int)Word.Generation]) != generation
                        || Volatile.Read(ref frame[(int)Word.Endpoint]) != Environment.CurrentManagedThreadId)
                        throw new InvalidOperationException("The callback did not return to the initiating pthread.");
                    Volatile.Write(ref message, checked(Volatile.Read(ref message) * 3));
                    Publish(State.CallbackReady, State.CallbackDone);
                    break;
                case State.Completed:
                    return Volatile.Read(ref message);
                case State.Closed:
                case State.Failed:
                    throw new InvalidOperationException("The reverse import failed.");
                default:
                    Thread.Sleep(1);
                    break;
            }
        }
        throw new TimeoutException("The reverse import did not complete.");

        void Publish(State from, State to)
        {
            if (Interlocked.CompareExchange(ref frame[(int)Word.State], (int)to, (int)from) != (int)from)
                throw new InvalidOperationException("The reverse import closed while publishing.");
        }
    }
}
