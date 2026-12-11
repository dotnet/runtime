// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;
using Xunit;

namespace Runtime_138604;

public static class Runtime_138604
{
    private static bool s_simpleInitialized;
    private static bool s_dereferenceInitialized;
    private static bool s_dimInitialized;
    private static bool s_dimDereferenceInitialized;
    private static bool s_boxedValueInitialized;
    private static bool s_boxedValueDereferenceInitialized;

    private interface ISimple
    {
        static ISimple() => s_simpleInitialized = true;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        sealed int Get() => 42;
    }

    private interface IDereference
    {
        static IDereference() => s_dereferenceInitialized = true;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        sealed int Get() => Count();

        int Count();
    }

    private interface IDim
    {
        static IDim() => s_dimInitialized = true;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        int Get() => 42;
    }

    private interface IDimDereference
    {
        static IDimDereference() => s_dimDereferenceInitialized = true;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        int Get() => Count();

        int Count();
    }

    private interface IBoxedValue
    {
        int Get();
    }

    private sealed class Implementation : ISimple, IDereference, IDim, IDimDereference
    {
        public int Count() => 42;
    }

    private struct SimpleBoxedValue : IBoxedValue
    {
        static SimpleBoxedValue() => s_boxedValueInitialized = true;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int Get() => 42;
    }

    private struct DereferenceBoxedValue : IBoxedValue
    {
        public int Field;

        static DereferenceBoxedValue() => s_boxedValueDereferenceInitialized = true;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int Get() => Field;
    }

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static int InvokeSimple(ISimple receiver) => receiver.Get();

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static int InvokeDereference(IDereference receiver) => receiver.Get();

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static int InvokeDim(Implementation receiver) => ((IDim)receiver).Get();

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static int InvokeDimDereference(Implementation receiver) => ((IDimDereference)receiver).Get();

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static int InvokeBoxedValue(SimpleBoxedValue? value) => ((IBoxedValue)value).Get();

    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    private static int InvokeBoxedValueDereference(DereferenceBoxedValue? value) => ((IBoxedValue)value).Get();

    [Fact]
    public static void TestEntryPoint()
    {
        Assert.Throws<NullReferenceException>(() => InvokeSimple(null));
        Assert.False(s_simpleInitialized);

        Assert.Throws<NullReferenceException>(() => InvokeDereference(null));
        Assert.False(s_dereferenceInitialized);

        Assert.Throws<NullReferenceException>(() => InvokeDim(null));
        Assert.False(s_dimInitialized);

        Assert.Throws<NullReferenceException>(() => InvokeDimDereference(null));
        Assert.False(s_dimDereferenceInitialized);

        Assert.Throws<NullReferenceException>(() => InvokeBoxedValue(null));
        Assert.False(s_boxedValueInitialized);

        Assert.Throws<NullReferenceException>(() => InvokeBoxedValueDereference(null));
        Assert.False(s_boxedValueDereferenceInitialized);

        Implementation implementation = new();

        Assert.Equal(42, InvokeSimple(implementation));
        Assert.True(s_simpleInitialized);

        Assert.Equal(42, InvokeDereference(implementation));
        Assert.True(s_dereferenceInitialized);

        Assert.Equal(42, InvokeDim(implementation));
        Assert.True(s_dimInitialized);

        Assert.Equal(42, InvokeDimDereference(implementation));
        Assert.True(s_dimDereferenceInitialized);

        Assert.Equal(42, InvokeBoxedValue(new SimpleBoxedValue()));
        Assert.True(s_boxedValueInitialized);

        Assert.Equal(42, InvokeBoxedValueDereference(new DereferenceBoxedValue { Field = 42 }));
        Assert.True(s_boxedValueDereferenceInitialized);
    }
}
