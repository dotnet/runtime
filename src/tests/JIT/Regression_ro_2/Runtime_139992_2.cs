// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Runtime_139992_2;

using System;
using System.Runtime.CompilerServices;
using Xunit;

// 32-bit division on fields of a struct passed in registers. Where the ABI packs two fields into one register, the
// neighboring field in the upper half must neither change the result nor hide a division by zero or an overflow.
public class Runtime_139992_2
{
    private struct S
    {
        public int A, HighA, B, HighB;
    }

    private struct U
    {
        public uint A, HighA, B, HighB;
    }

    private const MethodImplOptions Opts = MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization;

    [MethodImpl(Opts)] private static int Div(S s) => s.A / s.B;
    [MethodImpl(Opts)] private static int Mod(S s) => s.A % s.B;
    [MethodImpl(Opts)] private static int DivBy3(S s) => s.A / 3;
    [MethodImpl(Opts)] private static int DivBy7(S s) => s.A / 7;
    [MethodImpl(Opts)] private static int DivBy10(S s) => s.A / 10;
    [MethodImpl(Opts)] private static int DivByMinus3(S s) => s.A / -3;
    [MethodImpl(Opts)] private static int DivBy16(S s) => s.A / 16;
    [MethodImpl(Opts)] private static int ModBy7(S s) => s.A % 7;
    [MethodImpl(Opts)] private static int ModBy10(S s) => s.A % 10;
    [MethodImpl(Opts)] private static uint Div(U s) => s.A / s.B;
    [MethodImpl(Opts)] private static uint Mod(U s) => s.A % s.B;
    [MethodImpl(Opts)] private static uint DivBy7(U s) => s.A / 7;
    [MethodImpl(Opts)] private static uint ModBy10(U s) => s.A % 10;

    [Fact]
    public static void TestEntryPoint()
    {
        int[] highHalves = { 0, -1, 20, int.MinValue };
        int[] values = { 0, 1, -1, 3, -3, 9, 10, -10, 100, 65536, -65536, int.MaxValue, int.MinValue };

        foreach (int highA in highHalves)
        foreach (int highB in highHalves)
        foreach (int a in values)
        foreach (int b in values)
        {
            S s = new S { A = a, HighA = highA, B = b, HighB = highB };
            Check(Div, s, b, (long x, long y) => x / y, "Div");
            if (a != int.MinValue || b != -1) // may or may not throw
            {
                Check(Mod, s, b, (long x, long y) => x % y, "Mod");
            }
            Check(DivBy3, s, 3, (long x, long y) => x / y, "DivBy3");
            Check(DivBy7, s, 7, (long x, long y) => x / y, "DivBy7");
            Check(DivBy10, s, 10, (long x, long y) => x / y, "DivBy10");
            Check(DivByMinus3, s, -3, (long x, long y) => x / y, "DivByMinus3");
            Check(DivBy16, s, 16, (long x, long y) => x / y, "DivBy16");
            Check(ModBy7, s, 7, (long x, long y) => x % y, "ModBy7");
            Check(ModBy10, s, 10, (long x, long y) => x % y, "ModBy10");

            U u = new U { A = (uint)a, HighA = (uint)highA, B = (uint)b, HighB = (uint)highB };
            Check(Div, u, (uint)b, (long x, long y) => x / y, "Div");
            Check(Mod, u, (uint)b, (long x, long y) => x % y, "Mod");
            Check(DivBy7, u, 7, (long x, long y) => x / y, "DivBy7");
            Check(ModBy10, u, 10, (long x, long y) => x % y, "ModBy10");
        }
    }

    private static void Check(Func<S, int> op, S s, int divisor, Func<long, long, long> exact, string name)
    {
        string expected = divisor == 0 ? nameof(DivideByZeroException) :
                          (s.A == int.MinValue && divisor == -1) ? nameof(OverflowException) :
                          exact(s.A, divisor).ToString();
        Verify(() => op(s), expected, $"{name}({s.A} [{s.HighA}], {s.B} [{s.HighB}])");
    }

    private static void Check(Func<U, uint> op, U s, uint divisor, Func<long, long, long> exact, string name)
    {
        string expected = divisor == 0 ? nameof(DivideByZeroException) : exact(s.A, divisor).ToString();
        Verify(() => op(s), expected, $"{name}({s.A}u [{s.HighA}], {s.B}u [{s.HighB}])");
    }

    private static void Verify(Func<long> op, string expected, string name)
    {
        string actual;
        try
        {
            actual = op().ToString();
        }
        catch (ArithmeticException e)
        {
            actual = e.GetType().Name;
        }
        Assert.True(expected == actual, $"{name}: expected {expected}, got {actual}");
    }
}
