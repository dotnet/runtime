// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;
using Xunit;

public class SharedGenericClassInit
{
    private static Type s_initialized;
    private static int s_trace;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Record(int digit) => s_trace = s_trace * 10 + digit;

    private class Base<T>
    {
        static Base()
        {
            s_initialized = typeof(T);
            Record(2);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Base(int arg) => Record(3);
    }

    private sealed class Derived<T> : Base<T[]>
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public Derived(int arg) : base(arg) { }
    }

    private interface I<T>
    {
        static I()
        {
            s_initialized = typeof(T);
            Record(2);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        sealed int Run(int arg) => Finish(arg);

        int Finish(int arg);
    }

    private sealed class Receiver<T> : I<T>
    {
        public int Finish(int arg) => arg;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Construct<T>() => new Derived<T>(Record(1));

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Invoke<T>(I<T> receiver) => receiver.Run(Record(1));

    [Fact]
    public static void TestEntryPoint()
    {
        Construct<string>();
        Assert.Equal(typeof(string[]), s_initialized);
        Assert.Equal(123, s_trace);

        s_trace = 0;
        Assert.Throws<NullReferenceException>(() => Invoke<string>(null));
        Assert.Equal(1, s_trace);

        s_trace = 0;
        var receiver = new Receiver<string>();
        Assert.Equal(1, Invoke(receiver));
        Assert.Equal(typeof(string), s_initialized);
        Assert.Equal(12, s_trace);
        Assert.Equal(121, Invoke(receiver));
        Assert.Equal(121, s_trace);
    }
}
