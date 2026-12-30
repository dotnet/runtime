// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Xunit;

// A compiled method awaits an interpreted one that suspends and then throws. The result variable has to keep its old value.
// The interpreter cleared the return buffer when it suspended.
public class ThrowAfterSuspend
{
    private struct Large { public long A, B, C, D; }

    private struct LargeWithReferences { public string A, B, C; }

    // Smaller than a stack slot of the interpreter. Returned through a buffer on Windows x64
    private struct ThreeBytes { public byte A, B, C; }

    // Returned through a buffer on Unix x64, because a field is not aligned
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct Unaligned { public byte A; public int B; }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<T> InterpretedSuspendAndThrow<T>()
    {
        await Task.Yield();
        throw new InvalidOperationException();
    }

    // This method has to be compiled. All cases are in it, because it is prepared before the first interpreted method.
    [Fact]
    public static async Task TestEntryPoint()
    {
        Large large = new Large { A = 1, B = 2, C = 3, D = 4 };
        LargeWithReferences references = new LargeWithReferences { A = "a", B = "b", C = "c" };
        ThreeBytes threeBytes = new ThreeBytes { A = 5, B = 6, C = 7 };
        Unaligned unaligned = new Unaligned { A = 8, B = 9 };
        int caught = 0;

        try
        {
            large = await InterpretedSuspendAndThrow<Large>();
        }
        catch (InvalidOperationException)
        {
            caught++;
        }

        try
        {
            references = await InterpretedSuspendAndThrow<LargeWithReferences>();
        }
        catch (InvalidOperationException)
        {
            caught++;
        }

        try
        {
            threeBytes = await InterpretedSuspendAndThrow<ThreeBytes>();
        }
        catch (InvalidOperationException)
        {
            caught++;
        }

        try
        {
            unaligned = await InterpretedSuspendAndThrow<Unaligned>();
        }
        catch (InvalidOperationException)
        {
            caught++;
        }

        Assert.Equal(4, caught);
        Assert.Equal((1L, 2L, 3L, 4L), Read(ref large));
        Assert.Equal(("a", "b", "c"), Read(ref references));
        Assert.Equal(((byte)5, (byte)6, (byte)7), Read(ref threeBytes));
        Assert.Equal(((byte)8, 9), Read(ref unaligned));
    }

    // By reference, so that the variables are also in memory in optimized code. Only then are they the return buffers.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (long, long, long, long) Read(ref Large value) => (value.A, value.B, value.C, value.D);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (string, string, string) Read(ref LargeWithReferences value) => (value.A, value.B, value.C);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (byte, byte, byte) Read(ref ThreeBytes value) => (value.A, value.B, value.C);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (byte, int) Read(ref Unaligned value) => (value.A, value.B);
}
