// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using Xunit;

public class SplitModule
{
    [Fact]
    public static void RunBeforeActivation()
    {
        // This test is compiled with the 'names' section, so the method name should exist
        // in the Auxiliary module.
        byte[] methodName = Encoding.UTF8.GetBytes(nameof(EvaluateColdBody));
        Assert.True(File.ReadAllBytes("split-module-cold.wasm").AsSpan().IndexOf(methodName) >= 0,
            $"{nameof(EvaluateColdBody)} must have a body in the auxiliary module.");

        Assert.Equal(42, EvaluateColdBody(1));
        Assert.Equal(43, EvaluateColdGeneric(43));
        IValue boxed = new ColdValue(44);
        Assert.Equal(44, boxed.Read());
        ColdValue direct = new(47);
        Assert.Equal(47, direct.Read());
        Assert.Equal(47, direct.ReadDirect());
        Assert.Equal(48, ColdBox<int>.Echo(48));
        Assert.Equal(42, ColdGcAndException(41));
        CheckEntryPoints(native: false);

        // Activate while an interpreted auxiliary frame is still on the stack.
        Assert.Equal(79, ActivateFromColdFrame(2));
        Assert.Equal(45, EvaluateColdGeneric(45));
        Assert.Equal(44, boxed.Read());
        Assert.Equal(47, direct.ReadDirect());
        Assert.Equal(47, direct.Read());
        Assert.Equal(49, ColdBox<int>.Echo(49));
        Assert.Equal(43, ColdGcAndException(42));
        Assert.Equal(153, ActivateFromColdFrame(4));
        CheckEntryPoints(native: true);

        Console.WriteLine("ENTRYPOINTS_TEST:activate-repeat");
        Assert.Equal(116, EvaluateColdBody(3));
        Assert.Equal(44, boxed.Read());
        Assert.Equal(50, ColdBox<int>.Echo(50));
        CheckEntryPoints(native: true);
    }

    private interface IValue
    {
        int Read();
    }

    private struct ColdValue(int value) : IValue
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public int Read() => value;

        [MethodImpl(MethodImplOptions.NoInlining)]
        public int ReadDirect() => value;
    }

    private static class ColdBox<T>
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        public static T Echo(T value) => value;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static T EvaluateColdGeneric<T>(T value) => value;

    private static void CheckEntryPoints(bool native)
    {
        Check(typeof(SplitModule).GetMethod(nameof(EvaluateColdBody), BindingFlags.NonPublic | BindingFlags.Static)!);
        Check(typeof(SplitModule).GetMethod(nameof(EvaluateColdGeneric), BindingFlags.NonPublic | BindingFlags.Static)!
            .MakeGenericMethod(typeof(int)));
        // Read is virtual, so reflection returns its unboxing-stub entrypoint; check the direct-only method instead.
        Check(typeof(ColdValue).GetMethod(nameof(ColdValue.ReadDirect))!);
        Check(typeof(ColdBox<int>).GetMethod(nameof(ColdBox<int>.Echo))!);
        Check(typeof(SplitModule).GetMethod(nameof(ColdGcAndException), BindingFlags.NonPublic | BindingFlags.Static)!);
        Check(typeof(SplitModule).GetMethod(nameof(ActivateFromColdFrame), BindingFlags.NonPublic | BindingFlags.Static)!);

        void Check(MethodInfo method)
        {
            Console.WriteLine($"ENTRYPOINTS_TEST:check-{(native ? "native" : "interpreted")}:{method.MethodHandle.GetFunctionPointer().ToInt64()}");
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int EvaluateColdBody(int value) => value * 37 + 5;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int ActivateFromColdFrame(int value)
    {
        int[] values = [value];
        if (value == 2)
            Console.WriteLine("ENTRYPOINTS_TEST:activate");
        GC.Collect();
        return EvaluateColdBody(values[0]);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int ColdGcAndException(int value)
    {
        int[] values = [value];
        try
        {
            ThrowException();
        }
        catch (InvalidOperationException)
        {
            GC.Collect();
            return values[0] + 1;
        }

        return 0;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowException() => throw new InvalidOperationException();
}
