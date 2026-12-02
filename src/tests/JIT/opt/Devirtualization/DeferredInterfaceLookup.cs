// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;
using Xunit;

public class DeferredInterfaceLookup
{
    private interface IChoice<T>
    {
        int Choose();
    }

    private sealed class Choice<T> : IChoice<T>
    {
        public int Choose() => typeof(T) == typeof(string) ? 17 : 19;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Dispatch<T>(IChoice<T> receiver) => receiver.Choose();

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Devirtualize<T>()
    {
        IChoice<T> receiver = new Choice<T>();
        return receiver.Choose();
    }

    private interface ICounter
    {
        int Increment();

        [MethodImpl(MethodImplOptions.NoInlining)]
        int IncrementCopy() => Increment();

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        ICounter IncrementAndReturnThis()
        {
            Increment();
            return this;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        Type MethodArgument<T>() => typeof(T);
    }

    private struct Counter : ICounter
    {
        public int Value;
        public int Increment() => ++Value;
    }

    private interface ITypedCounter<T> : ICounter
    {
        Type ICounter.MethodArgument<U>() => typeof((T, U));
    }

    private struct TypedCounter : ITypedCounter<long>
    {
        public int Increment() => 0;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int CallIncrementCopy<T>(ref T counter) where T : struct, ICounter => counter.IncrementCopy();

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ICounter CallEscaping<T>(ref T counter) where T : struct, ICounter => counter.IncrementAndReturnThis();

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Type CallMethodArgument<T>(ref T counter) where T : struct, ICounter => counter.MethodArgument<int>();

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Type CallSharedMethodArgument<T, U>(ref T counter) where T : struct, ICounter => counter.MethodArgument<U>();

    [Fact]
    public static void TestEntryPoint()
    {
        Counter counter = new Counter { Value = 41 };
        Assert.Equal(42, CallIncrementCopy(ref counter));
        Assert.Equal(41, counter.Value);
        Assert.Equal(typeof(int), CallMethodArgument(ref counter));
        Assert.Equal(typeof(string), CallSharedMethodArgument<Counter, string>(ref counter));
        Assert.Equal(typeof(object), CallSharedMethodArgument<Counter, object>(ref counter));

        ICounter first = CallEscaping(ref counter);
        ICounter second = CallEscaping(ref counter);
        Assert.NotSame(first, second);
        Assert.Equal(43, first.Increment());
        Assert.Equal(43, second.Increment());
        Assert.Equal(41, counter.Value);

        TypedCounter typed = default;
        Assert.Equal(typeof((long, int)), CallMethodArgument(ref typed));
        Assert.Equal(typeof((long, string)), CallSharedMethodArgument<TypedCounter, string>(ref typed));
        Assert.Equal(typeof((long, object)), CallSharedMethodArgument<TypedCounter, object>(ref typed));

        for (int i = 0; i < 2; i++)
        {
            Assert.Equal(17, Dispatch<string>(new Choice<string>()));
            Assert.Equal(19, Dispatch<object>(new Choice<object>()));
            Assert.Equal(17, Devirtualize<string>());
            Assert.Equal(19, Devirtualize<object>());
        }
    }
}
