// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#nullable enable

using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

namespace System.Runtime.InteropServices.JavaScript.CausalPrototype;

public static partial class CausalInteropTest
{
    [JSImport("invoke", "dotnet:main-interop")]
    private static partial int Invoke(int value);

    [UnsafeAccessor(UnsafeAccessorKind.StaticMethod, Name = "InvokeCausalImportInScope")]
    private static extern int InvokeInScope(JSFunctionBinding? binding, int address, int generation, Func<int> invoke, Func<int, int> callback);

    [JSExport]
    [return: JSMarshalAs<JSType.Promise<JSType.Number>>]
    public static Task<int> Unscoped(int value) => Task.FromResult(Invoke(value));

    [JSExport]
    [return: JSMarshalAs<JSType.Promise<JSType.Number>>]
    public static Task<int> OnMain(int value, int address, int generation)
    {
        MainThreadExportTest.AssertMain();
        return Task.FromResult(Import(value, address, generation));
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
                result.SetResult(Import(value, address, generation));
            }
            catch (Exception error)
            {
                result.SetException(error);
            }
        }) { IsBackground = true }.Start();
        return result.Task;
    }

    private static int Import(int value, int address, int generation)
    {
        int endpoint = Environment.CurrentManagedThreadId;
        return InvokeInScope(null, address, generation, () => Invoke(value), argument =>
        {
            if (Environment.CurrentManagedThreadId != endpoint)
                throw new InvalidOperationException("The callback did not return to the initiating pthread.");
            return checked(argument * 3);
        });
    }
}
