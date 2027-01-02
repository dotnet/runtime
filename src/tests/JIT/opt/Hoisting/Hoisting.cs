// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using System.Runtime.Intrinsics.Arm;
using Xunit;

public unsafe class Hoisting
{
    [Fact]
    public static int TestEntryPoint()
    {
        var p = stackalloc int[4];
        p[0] = 1;
        try
        {
            ProblemWithHwiStore(p, -1);
            return 101;
        }
        catch (OverflowException)
        {
            if (p[0] != 0)
            {
                return 102;
            }
        }

        try
        {
            ProblemWithNormalStore(p, -1);
            return 103;
        }
        catch (OverflowException)
        {
            if (p[0] != -1)
            {
                return 104;
            }
        }

        return 100;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ProblemWithHwiStore(int* p, int b)
    {
        // Make sure we don't hoist the checked cast.
        for (int i = 0; i < 10; i++)
        {
            Vector128.Store(Vector128<int>.Zero, p);
            *p = (int)checked((uint)b);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ProblemWithNormalStore(int* p, int b)
    {
        // Make sure we don't hoist the checked cast.
        for (int i = 0; i < 10; i++)
        {
            *p = b;
            *p = (int)checked((uint)b);
        }
    }

    [Fact]
    public static void MethodLookupStaysAfterCheck()
    {
        Assert.Throws<InvalidOperationException>(() => GuardedByCall(new int[3], 3));
    }

    [Fact]
    public static void ReferenceLoadStaysInGuard()
    {
        NonReferenceHolder obj = new() { X = 3, NotAReference = 0x123456789 };
        Assert.Equal(200_000, GuardedByType(obj, references: 0, 200_000, out int[] last));
        Assert.Equal(256, last.Length);
    }

    // Make sure we don't hoist the method lookup above the check that rejects "array".
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int GuardedByCall(int[] array, int n)
    {
        int sum = 0;
        for (int i = 0; i < n; i++)
        {
            sum += array.Length / 3;
            ThrowIfNotGenericMethod(array);
            sum += Unsafe.As<IGenericMethod>(array).Method<string>();
        }

        return sum;
    }

    // Make sure we don't hoist the load of "Reference" out of its guard: it would make a non-reference a live GC ref.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int GuardedByType(NonReferenceHolder obj, int references, int n, out int[] last)
    {
        int sum = 0;
        int[] allocated = null;
        for (; n > 0; n--)
        {
            sum += obj.X / 3;
            allocated = new int[256];
            for (int i = references; i > 0; i--)
            {
                sum += Unsafe.As<ReferenceHolder>(obj).Reference.Length;
            }
        }

        last = allocated;
        return sum;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowIfNotGenericMethod(object obj)
    {
        if (obj is not IGenericMethod)
        {
            throw new InvalidOperationException();
        }
    }

    private interface IGenericMethod
    {
        int Method<T>();
    }

    private class NonReferenceHolder
    {
        public int X;
        public long NotAReference;
    }

    private class ReferenceHolder
    {
        public int X;
        public int[] Reference = new int[4];
    }
}
