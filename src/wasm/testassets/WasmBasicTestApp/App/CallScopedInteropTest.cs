// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#nullable enable

using System;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices.JavaScript;
using System.Threading;
using System.Threading.Tasks;

public static partial class CallScopedInteropTest
{
    private static TaskCompletionSource? s_releaseDetached;
    private static Task<int>? s_detachedImport;
    private static TaskCompletionSource<int>? s_finishActive;
    private static Task<int>? s_activeImport;

    [JSImport("invoke", "dotnet:main-interop")]
    private static partial int Invoke(int value);

    [UnsafeAccessor(UnsafeAccessorKind.StaticMethod, Name = "InvokeWithCallScopedCallback")]
    private static extern int InvokeWithCallback(JSFunctionBinding? binding, Func<int> invoke, Func<int, int> callback);

    [JSExport]
    public static int OnMainSync(int value)
    {
        MainThreadExportTest.AssertMain();
        return Import(value);
    }

    [JSExport]
    public static int WaitInCallback(int value) => InvokeWithCallback(null, () => Invoke(value), WaitSync);

    [JSExport]
    [UnconditionalSuppressMessage("Interoperability", "CA1416", Justification = "The test calls this export only with the opt-in threaded Browser runtime.")]
    public static int WaitSync(int value)
    {
        using var signal = new ManualResetEventSlim();
        using var deadline = new CancellationTokenSource(30);
        try
        {
            signal.Wait(deadline.Token);
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested)
        {
            return value;
        }

        throw new InvalidOperationException("The unsignaled gate completed unexpectedly.");
    }

    [JSExport]
    [return: JSMarshalAs<JSType.Promise<JSType.Number>>]
    public static Task<int> WaitAsyncDispatch(int value) => Task.FromResult(WaitSync(value));

    [JSExport]
    public static int DelaySync(int milliseconds)
    {
        Thread.Sleep(milliseconds);
        return milliseconds;
    }

    [JSExport]
    [return: JSMarshalAs<JSType.Promise<JSType.Number>>]
    public static Task<int> Unscoped(int value)
    {
        using (ExecutionContext.SuppressFlow())
        {
            return RunOnPthread(() => Import(value));
        }
    }

    [JSExport]
    [return: JSMarshalAs<JSType.Promise<JSType.Number>>]
    public static Task<int> OnMain(int value)
    {
        MainThreadExportTest.AssertMain();
        return Task.FromResult(Import(value));
    }

    [JSExport]
    [return: JSMarshalAs<JSType.Promise<JSType.Number>>]
    public static Task<int> OnPthread(int value)
    {
        MainThreadExportTest.AssertMain();
        return RunOnPthread(() => Import(value));
    }

    [JSExport]
    [return: JSMarshalAs<JSType.Promise<JSType.Number>>]
    public static Task<int> OnPthreadAfterDelay(int milliseconds) => RunOnPthread(() =>
    {
        Thread.Sleep(milliseconds);
        try
        {
            return Import(7);
        }
        catch (TimeoutException)
        {
            Console.WriteLine("Managed reverse import deadline expired");
            throw;
        }
    });

    [JSExport]
    [return: JSMarshalAs<JSType.Promise<JSType.Number>>]
    public static Task<int> CaptureDetached(int value)
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        s_releaseDetached = release;
        s_detachedImport = ImportAfterRelease();
        return Task.FromResult(value);

        async Task<int> ImportAfterRelease()
        {
            await release.Task.ConfigureAwait(false);
            return Import(value);
        }
    }

    [JSExport]
    [return: JSMarshalAs<JSType.Promise<JSType.Number>>]
    public static Task<int> ReleaseDetached(int _)
    {
        TaskCompletionSource release = s_releaseDetached ?? throw new InvalidOperationException("No detached import to release.");
        Task<int> result = s_detachedImport!;
        s_releaseDetached = null;
        s_detachedImport = null;
        release.SetResult();
        return result;
    }

    [JSExport]
    [return: JSMarshalAs<JSType.Promise<JSType.Number>>]
    public static Task<int> CaptureActive(int value)
    {
        var finish = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        s_finishActive = finish;
        s_activeImport = RunOnPthread(() => Import(value));
        return finish.Task;
    }

    [JSExport]
    [return: JSMarshalAs<JSType.Promise<JSType.Number>>]
    public static Task<int> FinishActive(int value)
    {
        TaskCompletionSource<int> finish = s_finishActive ?? throw new InvalidOperationException("No active import to finish.");
        Task<int> result = s_activeImport!;
        s_finishActive = null;
        s_activeImport = null;
        finish.SetResult(value);
        return result;
    }

    [UnconditionalSuppressMessage("Interoperability", "CA1416", Justification = "The test calls this export only with the opt-in threaded Browser runtime.")]
    private static Task<int> RunOnPthread(Func<int> invoke)
    {
        int mainThread = Environment.CurrentManagedThreadId;
        var result = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        new Thread(() =>
        {
            try
            {
                int endpoint = Environment.CurrentManagedThreadId;
                if (endpoint == mainThread)
                    throw new InvalidOperationException("The import did not originate on a non-Main pthread.");
                result.SetResult(invoke());
            }
            catch (Exception error)
            {
                result.SetException(error);
            }
        }) { IsBackground = true }.Start();
        return result.Task;
    }

    private static int Import(int value)
    {
        int endpoint = Environment.CurrentManagedThreadId;
        return InvokeWithCallback(null, () => Invoke(value), argument =>
        {
            if (Environment.CurrentManagedThreadId != endpoint)
                throw new InvalidOperationException("The callback did not return to the initiating pthread.");
            return checked(argument * 3);
        });
    }
}
