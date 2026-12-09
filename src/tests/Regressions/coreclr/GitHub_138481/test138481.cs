// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Xunit;

// On x86, the NativeAOT interface dispatch slow path unwinds to the caller with an SP that does not account for the
// callee-popped arguments of the interface method. A GC while resolving the interface call then corrupted the stack
// walk when the caller was a funclet, or misreported pending pushed GC ref arguments in partially interruptible code.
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

            // Reuse the memory of anything that was not reported so that a stale reference is visible.
            for (int i = 0; i < 1000; i++)
                s_junk[i % s_junk.Length] = new long[] { -1, -1, -1, -1 };

            return typeof(IManyArgsImpl).TypeHandle;
        }

        public bool IsInterfaceImplemented(RuntimeTypeHandle interfaceType, bool throwIfNotImplemented) => true;
    }

    private static object[] s_junk = new object[64];

    private sealed class Payload
    {
        public int Magic;
        public Payload(int magic) => Magic = magic;
    }

    private const int ExpectedMagic = 0x12345678;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static IManyArgs Get() => (IManyArgs)(object)new Castable();

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Throw() => throw new InvalidOperationException();

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Payload MakePayload() => new Payload(ExpectedMagic);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Outer(int a, int b, Payload obj, int sum)
    {
        if (obj.GetType() != typeof(Payload) || obj.Magic != ExpectedMagic)
        {
            Console.WriteLine($"Bad payload: magic=0x{obj.Magic:X}");
            return -1;
        }
        return a + b + sum;
    }

    // Partially interruptible, no EH, no loops. `obj` is pushed on the stack for Outer
    // before the nested interface call is made.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Caller()
    {
        return Outer(1, 2, MakePayload(), Get().Sum(1, 2, 3, 4, 5, 6));
    }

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

    [Fact]
    public static void InterfaceCallWithPendingGcArg()
    {
        for (int i = 0; i < 8; i++)
        {
            Assert.Equal(3 + 21, Caller());
        }
    }

    [Fact]
    public static void InterfaceMethodDelegate()
    {
        for (int i = 0; i < 8; i++)
        {
            Func<int, int, int, int, int, int, int> sum = Get().Sum;
            Assert.Equal(21, sum(1, 2, 3, 4, 5, 6));
        }
    }
}
