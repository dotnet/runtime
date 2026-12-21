// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Xunit;

public class RedundantStores
{
    // Overlapping fields let us write part of the local and read it as a whole.
    [StructLayout(LayoutKind.Explicit, Size = 16)]
    private struct Pair
    {
        [FieldOffset(0)] public int A;
        [FieldOffset(4)] public int B;
        [FieldOffset(0)] public long Both;
    }

    private static int s_observed;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Read(Pair p) => p.A + 3 * p.B;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Take(int x) => x;

    // The last reads must skip both redundant definitions.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Full(int x)
    {
        int p = x + 3;
        int a = Take(p) + Take(p);
        p = 3 + x;
        int b = Take(p) + Take(p);
        p = x + 3;
        return a + b + Take(p) + Take(p);
    }

    // The store to B implicitly reads the previous value of the struct.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Partial(int x, int y)
    {
        Pair p = default;
        p.A = x;
        int a = Read(p);
        p.A = x;
        int b = Read(p);
        p.A = x;
        p.B = y;
        return a + b + Read(p);
    }

    // Only the first incoming edge needs a different SSA name.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Join(bool first, int x)
    {
        Pair p = default;
        p.A = x;
        Read(p);
        if (first)
        {
            p.A = x;
            Take(x);
        }
        else
        {
            p.Both = 0;
        }
        return Read(p);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Check(bool fail)
    {
        if (fail)
            throw new InvalidOperationException();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ObserveFinally(int x, bool fail)
    {
        Pair p = default;
        p.A = x;
        try
        {
            Read(p);
            p.A = x;
            Check(fail);
        }
        finally
        {
            s_observed = Read(p);
        }
    }

    [Fact]
    public static int TestEntryPoint()
    {
        if (Full(5) != 48 || Partial(2, 7) != 27)
            return 1;
        if (Join(true, 2) != 2 || Join(false, 2) != 0)
            return 2;

        ObserveFinally(3, false);
        if (s_observed != 3)
            return 3;
        try
        {
            ObserveFinally(4, true);
            return 4;
        }
        catch (InvalidOperationException)
        {
            return s_observed == 4 ? 100 : 5;
        }
    }
}
