// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Reflection;
using System.Runtime;
using System.Runtime.CompilerServices;
using Xunit;

public class StaticGvmClassResolution
{
    private sealed class Seed : IOperation { }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void Call<TReceiver, TArg>() where TReceiver : class, IOperation where TArg : class
        => TReceiver.M<TArg>();

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void CallDelegate<TReceiver, TArg>() where TReceiver : class, IOperation where TArg : class
        => ((Action)TReceiver.M<TArg>)();

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Type Hide(Type type) => type;

    [Fact]
    public static void TestEntryPoint()
    {
        // Root the shared callers and resolve the two class receivers at runtime.
        Call<Seed, object>();
        CallDelegate<Seed, object>();
        Check(typeof(StaticGvmClassResolution).GetMethod(nameof(Call)));
        Check(typeof(StaticGvmClassResolution).GetMethod(nameof(CallDelegate)));
    }

    private static void Check(MethodInfo method)
    {
        void Invoke(Type receiver) => method.MakeGenericMethod(Hide(receiver), Hide(typeof(string)))
            .Invoke(null, BindingFlags.DoNotWrapExceptions, null, null, null);

        Assert.Throws<AmbiguousImplementationException>(() => Invoke(typeof(DiamondClass)));
        Assert.Throws<EntryPointNotFoundException>(() => Invoke(typeof(ReabstractClass)));
    }
}
