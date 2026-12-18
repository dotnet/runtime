// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Xunit;

public class HandlerEntryDefs
{
    private static int s_observed;

    [Fact]
    public static int TestEntryPoint()
    {
        if (FinallyCheckedConversion(false) != 5 || FinallyCheckedConversion(true) != -1)
            return 6;

        foreach (int value in new[] { -17, 0, 23 })
        {
            if (CatchShadowsCopySource(value) != 1)
                return 1;

            if (AsyncFinally(value, false).GetAwaiter().GetResult() != value + 8 ||
                AsyncFinally(value, true).GetAwaiter().GetResult() != value + 3)
                return 5;

            for (int flags = 0; flags < 4; flags++)
            {
                bool write = (flags & 1) != 0;
                bool fail = (flags & 2) != 0;
                if (FinallyObservesAssignment(value, write, fail) != (write ? value + 1 : value))
                    return 2;

                if (FilterBeforeFinally(value, write, fail) != (fail ? value + 7 : value))
                    return 3;

                if (FinallyBeforeReset(value, fail) != (fail ? value : 5))
                    return 4;
            }
        }

        return 100;
    }

    // The handler's definition of x must hide its pre-try definition from
    // copy propagation. In particular, y cannot be replaced with that old x.
    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static int CatchShadowsCopySource(int value)
    {
        int x = value;
        int y = x;
        try
        {
            x = value + 1;
            ThrowIf(true);
        }
        catch
        {
            return x - y;
        }

        return -1;
    }

    // A normal callfinally argument does not describe the exceptional path
    // before the assignment, or a different value written inside the try.
    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static int FinallyObservesAssignment(int value, bool write, bool fail)
    {
        int x = value;
        try
        {
            try
            {
                if (write)
                    x = value + 1;
                ThrowIf(fail);
            }
            finally
            {
                s_observed = x;
            }
        }
        catch
        {
        }

        return s_observed;
    }

    // The try's only assignment is 5, but an exception before that assignment
    // exposes the incoming value. Agreement among assignments alone is insufficient.
    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static int FinallyBeforeReset(int value, bool fail)
    {
        int x = value;
        try
        {
            try
            {
                ThrowIf(fail);
                x = 5;
            }
            finally
            {
                s_observed = x;
            }
        }
        catch
        {
        }

        return s_observed;
    }

    // The normal entry has a small value, but the exceptional input need not fit
    // in a byte. A proof using only the normal phi arguments is insufficient.
    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static int FinallyCheckedConversion(bool fail)
    {
        int x = 300;
        try
        {
            try
            {
                ThrowIf(fail);
                x = 5;
            }
            finally
            {
                s_observed = checked((byte)x);
            }
        }
        catch (OverflowException)
        {
            return -1;
        }
        catch (InvalidOperationException)
        {
            return -2;
        }

        return s_observed;
    }

    // Both sibling filters run before unwinding when the first rejects the
    // exception. Their writes must be visible to the enclosed finally.
    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static int FilterBeforeFinally(int value, bool firstAccepts, bool fail)
    {
        int x = value;
        try
        {
            try
            {
                ThrowIf(fail);
            }
            finally
            {
                s_observed = x;
            }
        }
        catch (Exception) when ((x = value + 7) == value + 7 && firstAccepts)
        {
        }
        catch (Exception) when ((x = value + 7) == value + 7)
        {
        }

        return s_observed;
    }

    // Exercise normal and exceptional finally entry after an async resumption.
    private static async Task<int> AsyncFinally(int value, bool fail)
    {
        int x = value;
        int observed = 0;
        try
        {
            try
            {
                await Task.Yield();
                x += 3;
                ThrowIf(fail);
                x += 5;
            }
            finally
            {
                observed = x;
            }
        }
        catch
        {
        }

        return observed;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowIf(bool condition)
    {
        if (condition)
            throw new InvalidOperationException();
    }
}
