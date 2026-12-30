// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using TestLibrary;
using Xunit;

// ControlledExecution.Run is the API that aborts a thread
#pragma warning disable SYSLIB0046

public class Runtime_139414
{
    private static volatile bool s_readyForCancellation;
    private static volatile int s_counter;
    private static string s_trace;

    // The abort lands inside the try, after the ready flag is set
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void AbortInsideOfTry()
    {
        try
        {
            s_readyForCancellation = true;
            while (true)
            {
                if ((++s_counter & 0xfffff) == 0)
                {
                    Thread.Sleep(0);
                }
            }
        }
        finally
        {
            s_trace += "finally ";
        }
    }

    // The empty loop's safepoint is the first instruction of the try, so the abort lands on the start of the try.
    // The ready flag is set before the try to keep it that way.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void AbortAtStartOfTry()
    {
        s_readyForCancellation = true;
        try
        {
            while (true)
            {
            }
        }
        finally
        {
            s_trace += "finally ";
        }
    }

    private static void CancelWhenReady(CancellationTokenSource cts)
    {
        while (!s_readyForCancellation)
        {
            Thread.Sleep(10);
        }

        cts.Cancel();
    }

    // Runs the action, aborts it once it is ready and checks which of its blocks ran
    private static void RunAndAbort(string name, Action action, string expectedTrace)
    {
        Console.WriteLine(name);
        s_trace = "";
        s_readyForCancellation = false;

        var cts = new CancellationTokenSource();
        Task.Run(() => CancelWhenReady(cts));

        Exception exception = null;
        try
        {
            ControlledExecution.Run(action, cts.Token);
        }
        catch (Exception e)
        {
            exception = e;
        }

        Assert.IsType<OperationCanceledException>(exception);
        Assert.Equal(expectedTrace, s_trace);
    }

    // ControlledExecution is supported on CoreCLR only
    [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsCoreCLR), nameof(PlatformDetection.IsMultithreadingSupported))]
    public static void TestEntryPoint()
    {
        RunAndAbort(nameof(AbortInsideOfTry), AbortInsideOfTry, "finally ");
    }

    public static bool IsJitted => !Utilities.IsInterpreter;

    // Jitted code skips this finally too: https://github.com/dotnet/runtime/issues/139414
    [ActiveIssue("https://github.com/dotnet/runtime/issues/139414", typeof(Runtime_139414), nameof(IsJitted))]
    [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.IsCoreCLR), nameof(PlatformDetection.IsMultithreadingSupported))]
    public static void TestStartOfTry()
    {
        RunAndAbort(nameof(AbortAtStartOfTry), AbortAtStartOfTry, "finally ");
    }
}
