// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Xunit;

namespace Runtime_139648;

public class Runtime_139648
{
    public struct Box<T>
    {
        public int Value;
        public T Pad;
    }

    public static class G<T>
    {
        [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
        public static int Test(Box<T>[] a, Box<string>[] b)
        {
            int x = a[0].Value;
            b[0].Value = 2;
            int y = a[0].Value;
            return x * 10 + y;
        }
    }

    public abstract class PBase
    {
        public abstract int M(Box<string>[] b);
    }

    public sealed class PSealed<T> : PBase
    {
        public Box<T>[] Arr;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public override int M(Box<string>[] b)
        {
            Box<T>[] a = Arr;
            int x = a[0].Value;
            b[0].Value = 2;
            int y = a[0].Value;
            return x * 10 + y;
        }
    }

    public class PC<T>
    {
        public PSealed<T> Field;
        public Box<T>[] Arr;
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static int RunInlined(PC<string> c, Box<string>[] b)
    {
        PBase o = c.Field;
        return o.M(b);
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static int RunGetArrayDataRef(PC<string> c, Box<string>[] b)
    {
        ref byte r = ref MemoryMarshal.GetArrayDataReference((Array)c.Arr);
        int x = Unsafe.As<byte, Box<string>>(ref r).Value;
        b[0].Value = 2;
        int y = Unsafe.As<byte, Box<string>>(ref r).Value;
        return x * 10 + y;
    }

    [Fact]
    public static void TestEntryPoint()
    {
        Box<string>[] arr = new Box<string>[1];
        arr[0].Value = 1;
        Assert.Equal(12, G<string>.Test(arr, arr));

        arr[0].Value = 1;
        PC<string> pc = new PC<string> { Field = new PSealed<string> { Arr = arr }, Arr = arr };
        Assert.Equal(12, RunInlined(pc, arr));

        arr[0].Value = 1;
        Assert.Equal(12, RunGetArrayDataRef(pc, arr));
    }
}
