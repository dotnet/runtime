// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Xunit;

// On x86, the NativeAOT interface dispatch slow path could not unwind into funclets since it does not know the size
// of the callee-popped arguments, so a GC while resolving an interface call in a catch corrupted the stack walk.
public class Runtime_138481
{
    private interface IManyArgs
    {
        int Sum(int a, int b, int c, int d, int e, int f);
    }

    [DynamicInterfaceCastableImplementation]
    private interface IManyArgsImpl : IManyArgs
    {
        int IManyArgs.Sum(int a, int b, int c, int d, int e, int f) => a + b + c + d + e + f;
    }

    private sealed class Castable : IDynamicInterfaceCastable
    {
        public RuntimeTypeHandle GetInterfaceImplementation(RuntimeTypeHandle interfaceType)
        {
            GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
            return typeof(IManyArgsImpl).TypeHandle;
        }

        public bool IsInterfaceImplemented(RuntimeTypeHandle interfaceType, bool throwIfNotImplemented) => true;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static IManyArgs Get() => (IManyArgs)(object)new Castable();

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Throw() => throw new InvalidOperationException();

    [Fact]
    public static void InterfaceCallInCatch()
    {
        int sum = 0;
        for (int i = 0; i < 8; i++)
        {
            try
            {
                Throw();
            }
            catch (InvalidOperationException)
            {
                sum += Get().Sum(1, 2, 3, 4, 5, 6);
            }
        }

        Assert.Equal(8 * 21, sum);
    }
}
