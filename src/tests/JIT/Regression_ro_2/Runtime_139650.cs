// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;
using Xunit;

namespace Runtime_139650;

public class Runtime_139650
{
    public sealed class ArrayOverlay
    {
        public nint Length;
        public int First;
    }

    public static class Holder
    {
        public static readonly int[] s_arr = new int[8];
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    public static int Read() => Unsafe.Add(ref Unsafe.As<ArrayOverlay>(Holder.s_arr).First, 3);

    [Fact]
    public static void TestEntryPoint()
    {
        Holder.s_arr[3] = 42;
        int r1 = Read();
        Holder.s_arr[3] = 7;
        int r2 = Read();
        Assert.Equal(42, r1);
        Assert.Equal(7, r2);
    }
}
