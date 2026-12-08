// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Xunit;

// Crossgen2 resolves these constrained calls at compile time and imports the resolved method without the
// constrained type. Check that the shared targets still run with the exact generic context.

public sealed class Marker { }

public struct Enumerator<T> : IDisposable
{
    public T Current => default!;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public bool MoveNext() => false;

    public void Dispose() => ResolvedConstrainedCall.Record(typeof(T));
}

public struct NoInliningEnumerator<T> : IDisposable
{
    public T Current => default!;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public bool MoveNext() => false;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public void Dispose() => ResolvedConstrainedCall.Record(typeof(T));
}

public sealed class Sequence
{
    public Enumerator<Marker> GetEnumerator() => default;
}

public sealed class NoInliningSequence
{
    public NoInliningEnumerator<Marker> GetEnumerator() => default;
}

public interface IGenericMethod
{
    void Invoke<U>();
}

public struct GenericMethodStruct : IGenericMethod
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    public void Invoke<U>() => ResolvedConstrainedCall.Record(typeof(U));
}

public static class ResolvedConstrainedCall
{
    private static Type s_lastType;
    private static int s_count;

    public static void Record(Type type)
    {
        s_lastType = type;
        s_count++;
    }

    private static void Check(Type expected, Action action)
    {
        s_lastType = null;
        int count = s_count;
        action();
        Assert.Equal(count + 1, s_count);
        Assert.Equal(expected, s_lastType);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Iterate()
    {
        foreach (Marker item in new Sequence()) { }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void IterateNoInlining()
    {
        foreach (Marker item in new NoInliningSequence()) { }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void InvokeConstrained<T>(T value) where T : IGenericMethod => value.Invoke<Marker>();

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void InvokeGenericMethod() => InvokeConstrained(new GenericMethodStruct());

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int IterateCoreLibQueue(Queue<Marker> queue)
    {
        int count = 0;
        foreach (Marker item in queue)
        {
            count++;
        }
        return count;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static string FormatCoreLibKeyValuePair(KeyValuePair<Marker, int> pair) => pair.ToString();

    [Fact]
    public static void TestEntryPoint()
    {
        Check(typeof(Marker), Iterate);
        Check(typeof(Marker), IterateNoInlining);
        Check(typeof(Marker), InvokeGenericMethod);

        Queue<Marker> queue = new();
        queue.Enqueue(new Marker());
        Assert.Equal(1, IterateCoreLibQueue(queue));

        Assert.Equal("[, 42]", FormatCoreLibKeyValuePair(new KeyValuePair<Marker, int>(null, 42)));
    }
}
