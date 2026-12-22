// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

internal static class WasiSharedLibrary
{
    private static bool s_collected;

    [UnmanagedCallersOnly(EntryPoint = "verify")]
    public static void Verify(int count)
    {
        CheckSimpleExceptionHandling();
        CheckSimpleGCCollect(count);
    }

    private static void CheckSimpleExceptionHandling()
    {
        int result = 10;

        try
        {
            throw new InvalidOperationException("Exercise the exception filter.");
        }
        catch (InvalidOperationException) when (result == 10)
        {
            result += 20;
        }
        finally
        {
            result += 70;
        }

        if (result != 100)
        {
            throw new InvalidOperationException($"Expected 100 after the catch and finally blocks, got {result}.");
        }
    }

    private static void CheckSimpleGCCollect(int count)
    {
        s_collected = false;
        string actual = new('x', count);
        MakeGarbage();

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        if (!s_collected)
        {
            throw new InvalidOperationException("The finalizer did not run.");
        }

        if (actual != "xxxxxxx")
        {
            throw new InvalidOperationException($"Unexpected string: '{actual}'");
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void MakeGarbage()
    {
        object[] garbage = new object[1024 * 1024];
        for (int i = 0; i < garbage.Length; i++)
        {
            garbage[i] = new object();
        }

        new FinalizableObject();
    }

    private sealed class FinalizableObject
    {
        ~FinalizableObject() => s_collected = true;
    }
}
