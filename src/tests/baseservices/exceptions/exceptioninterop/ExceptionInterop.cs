// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Xunit;
using static ExceptionInteropNative;

namespace System.Runtime
{
    // crossgen2 matches this attribute by name, so a local copy is enough to keep a method out of the R2R image.
    internal sealed class BypassReadyToRunAttribute : Attribute
    {
    }
}

internal unsafe static class ExceptionInteropNative
{
    [DllImport(nameof(ExceptionInteropNative))]
    public static extern void ThrowException();

    [DllImport(nameof(ExceptionInteropNative))]
    public static extern void NativeFunction();

    [DllImport(nameof(ExceptionInteropNative))]
    public static extern void CallCallback(delegate* unmanaged<void> cb);
}

public unsafe static class ExceptionInterop
{
    private static int s_nativeExceptionFromCatchCount;
    private static int s_managedExceptionFromCatchCount;

    [ConditionalFact(typeof(TestLibrary.PlatformDetection), nameof(TestLibrary.PlatformDetection.IsExceptionInteropSupported))]
    public static void ThrowNativeExceptionAndCatchInFrame()
    {
        bool caughtException = false;
        try
        {
            ThrowException();
        }
        catch
        {
            caughtException = true;
            // Try calling another P/Invoke in the catch block to make sure we have everything set up
            // to recover from the exceptional control flow.
            NativeFunction();
        }
        Assert.True(caughtException);
    }

    [ConditionalFact(typeof(TestLibrary.PlatformDetection), nameof(TestLibrary.PlatformDetection.IsExceptionInteropSupported))]
    public static void ThrowManagedExceptionThroughNativeAndCatchInFrame()
    {
        bool caughtException = false;
        try
        {
            CallCallback(&ThrowManagedException);
        }
        catch
        {
            caughtException = true;
            // Try calling another P/Invoke in the catch block to make sure we have everything set up
            // to recover from the exceptional control flow.
            NativeFunction();
        }
        Assert.True(caughtException);

        [UnmanagedCallersOnly]
        static void ThrowManagedException()
        {
            throw new Exception();
        }
    }

    private static object s_null;
    private static int s_caughtInCallbackCount;

    // The exceptions in these callbacks are raised by the runtime rather than by a throw statement.
    // BypassReadyToRun keeps the callbacks interpreted when the test is R2R compiled for a target with an interpreter.
    [Fact]
    [ActiveIssue("https://github.com/dotnet/runtime/issues/91388", typeof(TestLibrary.PlatformDetection), nameof(TestLibrary.PlatformDetection.PlatformDoesNotSupportNativeTestAssets))]
    public static void RuntimeExceptionCaughtInsideCallback()
    {
        s_caughtInCallbackCount = 0;

        CallCallback(&CatchNullReference);
        Assert.Equal(1, s_caughtInCallbackCount);

        // The inner exception is raised and caught with another managed-to-native transition on the stack.
        CallCallback(&CatchNullReferenceAroundNestedCallback);
        Assert.Equal(3, s_caughtInCallbackCount);
    }

    [UnmanagedCallersOnly]
    [BypassReadyToRun]
    private static void CatchNullReference()
    {
        try
        {
            s_null.GetHashCode();
        }
        catch (NullReferenceException)
        {
            s_caughtInCallbackCount++;
        }
    }

    [UnmanagedCallersOnly]
    [BypassReadyToRun]
    private static void CatchNullReferenceAroundNestedCallback()
    {
        try
        {
            CallCallback(&CatchNullReference);
            s_null.GetHashCode();
        }
        catch (NullReferenceException)
        {
            s_caughtInCallbackCount++;
        }
    }

    [ConditionalFact(typeof(TestLibrary.PlatformDetection), nameof(TestLibrary.PlatformDetection.IsExceptionInteropSupported))]
    public static void ThrowNativeExceptionAndCatchInFrameWithFilter()
    {
        bool caughtException = false;
        try
        {
            ThrowException();
        }
        catch (Exception) when (Filter())
        {
            caughtException = true;
            // Try calling another P/Invoke in the catch block to make sure we have everything set up
            // to recover from the exceptional control flow.
            NativeFunction();
        }
        Assert.True(caughtException);

        // Aggressively inline to make sure the call to NativeFunction is in the filter clause
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        bool Filter()
        {
            NativeFunction();
            return true;
        }
    }

    [ConditionalFact(typeof(TestLibrary.PlatformDetection), nameof(TestLibrary.PlatformDetection.IsExceptionInteropSupported))]
    public static void ThrowNativeExceptionAndCatchInFrameWithFinally()
    {
        bool caughtException = false;
        try
        {
            try
            {
                ThrowException();
            }
            finally
            {
                // Try calling another P/Invoke in the finally block before the catch
                // to make sure we have everything set up
                // to recover from the exceptional control flow.
                NativeFunction();
            }
        }
        catch
        {
            caughtException = true;
        }

        Assert.True(caughtException);
    }

    [ConditionalFact(typeof(TestLibrary.PlatformDetection), nameof(TestLibrary.PlatformDetection.IsExceptionInteropSupported))]
    public static void ThrowNativeExceptionInFrameWithFinallyCatchInOuterFrame()
    {
        bool caughtException = false;
        try
        {
            ThrowInFrameWithFinally();
        }
        catch
        {
            caughtException = true;
        }

        Assert.True(caughtException);

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void ThrowInFrameWithFinally()
        {
            try
            {
                ThrowException();
            }
            finally
            {
                // Try calling another P/Invoke in the finally block before the catch
                // to make sure we have everything set up
                // to recover from the exceptional control flow.
                NativeFunction();
            }
        }
    }

    [DllImport(nameof(ExceptionInteropNative))]
    public static extern void InvokeCallbackCatchCallbackAndRethrow(delegate* unmanaged<void> callBack1, delegate* unmanaged<void> callBack2);

    [UnmanagedCallersOnly]
    static void CallPInvoke()
    {
        ThrowException();
    }

    [UnmanagedCallersOnly]
    static void ThrowAndCatchException()
    {
        try
        {
            throw new Exception("This one is handled");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Caught {ex}");
        }
    }

    [UnmanagedCallersOnly]
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void ThrowNativeExceptionFromCatchInUnmanagedCallersOnly()
    {
        try
        {
            throw new Exception("This one is handled");
        }
        catch
        {
            s_nativeExceptionFromCatchCount++;
            if (s_nativeExceptionFromCatchCount > 1)
            {
                return;
            }

            ThrowException();
        }
    }

    [UnmanagedCallersOnly]
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void ThrowManagedExceptionFromCatchInUnmanagedCallersOnly()
    {
        try
        {
            throw new Exception("This one is handled");
        }
        catch
        {
            s_managedExceptionFromCatchCount++;
            if (s_managedExceptionFromCatchCount > 1)
            {
                return;
            }

            throw new ApplicationException();
        }
    }

    [ConditionalFact(typeof(TestLibrary.PlatformDetection), nameof(TestLibrary.PlatformDetection.IsExceptionInteropSupported))]
    public static void PropagateAndRethrowCppException()
    {
        try
        {
            InvokeCallbackCatchCallbackAndRethrow(&CallPInvoke, &ThrowAndCatchException);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Caught {ex}");
        }
    }
    
    [DllImport(nameof(ExceptionInteropNative))]
    [SupportedOSPlatform("windows")]
    public static extern void InvokeCallbackOnNewThread(delegate*unmanaged<void> callBack);

    [ConditionalFact(typeof(TestLibrary.PlatformDetection), nameof(TestLibrary.PlatformDetection.IsExceptionInteropSupported))]
    public static void PropagateAndCatchCppException()
    {
        bool reportedUnhandledException = false;
        UnhandledExceptionEventHandler handler = (sender, e) =>
        {
            Console.WriteLine($"Exception reported as unhandled: {e.ExceptionObject}");
            reportedUnhandledException = true;
        };

        AppDomain.CurrentDomain.UnhandledException += handler;
        InvokeCallbackOnNewThread(&CallPInvoke);
        AppDomain.CurrentDomain.UnhandledException -= handler;
        Assert.False(reportedUnhandledException, "Exception should not be reported as unhandled");
    }

    [ConditionalFact(typeof(TestLibrary.PlatformDetection), nameof(TestLibrary.PlatformDetection.IsExceptionInteropSupported))]
    public static void ThrowNativeExceptionFromCatchInUnmanagedCallersOnlyCallback()
    {
        s_nativeExceptionFromCatchCount = 0;

        Exception exception = null;
        try
        {
            CallCallback(&ThrowNativeExceptionFromCatchInUnmanagedCallersOnly);
        }
        catch (Exception ex)
        {
            exception = ex;
        }

        Assert.Equal(1, s_nativeExceptionFromCatchCount);
        Assert.IsType<SEHException>(exception);
    }

    [ConditionalFact(typeof(TestLibrary.PlatformDetection), nameof(TestLibrary.PlatformDetection.IsExceptionInteropSupported))]
    public static void ThrowManagedExceptionFromCatchInUnmanagedCallersOnlyCallback()
    {
        s_managedExceptionFromCatchCount = 0;

        Exception exception = null;
        try
        {
            CallCallback(&ThrowManagedExceptionFromCatchInUnmanagedCallersOnly);
        }
        catch (Exception ex)
        {
            exception = ex;
        }

        Assert.Equal(1, s_managedExceptionFromCatchCount);
        Assert.IsType<ApplicationException>(exception);
    }
}
