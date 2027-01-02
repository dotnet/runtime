// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Runtime_139992;

using System;
using System.Runtime.CompilerServices;
using Xunit;

// Checked 32-bit arithmetic on fields of a struct passed in registers. Where the ABI packs two fields into one register,
// the neighboring field in the upper half must neither cause a spurious OverflowException nor hide a real overflow.
public class Runtime_139992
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

    [MethodImpl(Opts)] private static int Add(S s) => checked(s.A + s.B);
    [MethodImpl(Opts)] private static int Sub(S s) => checked(s.A - s.B);
    [MethodImpl(Opts)] private static int Mul(S s) => checked(s.A * s.B);
    [MethodImpl(Opts)] private static int AddPositiveConst(S s) => checked(s.A + 5);
    [MethodImpl(Opts)] private static int AddNegativeConst(S s) => checked(s.A + -5);
    [MethodImpl(Opts)] private static int SubConst(S s) => checked(s.A - 5);
    [MethodImpl(Opts)] private static uint Add(U s) => checked(s.A + s.B);
    [MethodImpl(Opts)] private static uint Sub(U s) => checked(s.A - s.B);
    [MethodImpl(Opts)] private static uint Mul(U s) => checked(s.A * s.B);
    [MethodImpl(Opts)] private static uint AddConst(U s) => checked(s.A + 5);
    [MethodImpl(Opts)] private static uint SubConst(U s) => checked(s.A - 5);

    [Fact]
    public static void TestEntryPoint()
    {
        int[] highHalves = { 0, -1, 20, int.MinValue };
        int[] values = { 0, 1, -1, 3, -3, 10, -10, 65536, -65536, int.MaxValue, int.MinValue };

        foreach (int highA in highHalves)
        foreach (int highB in highHalves)
        foreach (int a in values)
        foreach (int b in values)
        {
            S s = new S { A = a, HighA = highA, B = b, HighB = highB };
            Check(Add, s, (long)a + b, "Add");
            Check(Sub, s, (long)a - b, "Sub");
            Check(Mul, s, (long)a * b, "Mul");
            Check(AddPositiveConst, s, (long)a + 5, "AddPositiveConst");
            Check(AddNegativeConst, s, (long)a - 5, "AddNegativeConst");
            Check(SubConst, s, (long)a - 5, "SubConst");

            U u = new U { A = (uint)a, HighA = (uint)highA, B = (uint)b, HighB = (uint)highB };
            Check(Add, u, (Int128)u.A + u.B, "Add");
            Check(Sub, u, (Int128)u.A - u.B, "Sub");
            Check(Mul, u, (Int128)u.A * u.B, "Mul");
            Check(AddConst, u, (Int128)u.A + 5, "AddConst");
            Check(SubConst, u, (Int128)u.A - 5, "SubConst");
        }
    }

    private static void Check(Func<S, int> op, S s, long exact, string name)
    {
        long? expected = (exact >= int.MinValue && exact <= int.MaxValue) ? exact : null;
        long? actual;
        try
        {
            actual = op(s);
        }
        catch (OverflowException)
        {
            actual = null;
        }
        Assert.True(expected == actual, $"{name}({s.A} [{s.HighA}], {s.B} [{s.HighB}]): expected {expected}, got {actual}");
    }

    private static void Check(Func<U, uint> op, U s, Int128 exact, string name)
    {
        long? expected = (exact >= 0 && exact <= uint.MaxValue) ? (long)exact : null;
        long? actual;
        try
        {
            actual = op(s);
        }
        catch (OverflowException)
        {
            actual = null;
        }
        Assert.True(expected == actual, $"{name}({s.A}u [{s.HighA}], {s.B}u [{s.HighB}]): expected {expected}, got {actual}");
    }
}
