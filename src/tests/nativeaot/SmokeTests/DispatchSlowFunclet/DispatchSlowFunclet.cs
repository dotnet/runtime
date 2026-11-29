// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

interface IManyArgs { int Sum(int a, int b, int c, int d, int e, int f); }

[DynamicInterfaceCastableImplementation]
interface IManyArgsImpl : IManyArgs
{
    int IManyArgs.Sum(int a, int b, int c, int d, int e, int f) => a + b + c + d + e + f;
}

sealed class Castable : IDynamicInterfaceCastable
{
    public static int Resolutions;

    // Called from the dispatch slow path (RhpInterfaceDispatchSlow -> RhpCidResolve).
    public RuntimeTypeHandle GetInterfaceImplementation(RuntimeTypeHandle t)
    {
        Resolutions++;
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        return typeof(IManyArgsImpl).TypeHandle;
    }

    public bool IsInterfaceImplemented(RuntimeTypeHandle t, bool throwIfNotImplemented) => true;
}

static class Program
{
    [MethodImpl(MethodImplOptions.NoInlining)] static IManyArgs Get() => (IManyArgs)(object)new Castable();
    [MethodImpl(MethodImplOptions.NoInlining)] static void Throw() => throw new InvalidOperationException();

    static int Main(string[] args)
    {
        int sum = 0;
        for (int i = 0; i < 8; i++)
        {
            try { Throw(); }
            catch (InvalidOperationException) { sum += Get().Sum(1, 2, 3, 4, 5, 6); }
        }
        Console.WriteLine($"sum={sum} resolutions={Castable.Resolutions}");
        return sum == 8 * 21 ? 100 : 1;
    }
}
