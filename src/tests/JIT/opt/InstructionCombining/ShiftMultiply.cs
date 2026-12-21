// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;
using Xunit;

// The JIT folds "(x << C1) * C2" into "x * (C2 << C1)" (https://github.com/dotnet/runtime/issues/138351).
// The checks below cover the shape of the generated code, and the test compares every folded
// method with an unfolded reference (shift and multiplier passed as arguments).

namespace TestShiftMultiply
{
    public class Program
    {
        private static readonly int[] s_intValues =
            { 0, 1, -1, 2, 3, 7, 0x1234, -0x1234, 0x7FFF, 0x10000, 0x3FFFFFFF, int.MaxValue, int.MinValue, int.MinValue + 1 };

        private static readonly long[] s_longValues =
            { 0, 1, -1, 2, 3, 7, 0x1234, -0x1234, 0x7FFFFFFF, 0x100000000, 0x3FFFFFFFFFFFFFFF, long.MaxValue, long.MinValue, long.MinValue + 1 };

        [Fact]
        public static int TestEntryPoint()
        {
            bool fail = false;

            foreach (int x in s_intValues)
            {
                fail |= Check(ShiftMul(x), Reference(x, 3, 7), nameof(ShiftMul), x);
                fail |= Check(ShiftMulNegative(x), Reference(x, 2, -7), nameof(ShiftMulNegative), x);
                fail |= Check(ShiftMulToShift(x), Reference(x, 2, 4), nameof(ShiftMulToShift), x);
                fail |= Check(ShiftMulWrapsToMinValue(x), Reference(x, 31, 3), nameof(ShiftMulWrapsToMinValue), x);
                fail |= Check(ShiftMulWrapsToZero(x), Reference(x, 20, 1 << 12), nameof(ShiftMulWrapsToZero), x);
                fail |= Check(ShiftMulMaskedShift(x), Reference(x, 33, 7), nameof(ShiftMulMaskedShift), x);
                fail |= Check(ShiftMulCommuted(x), Reference(x, 3, 7), nameof(ShiftMulCommuted), x);
                fail |= Check(MulByMinValue(x), Reference(x, 0, int.MinValue), nameof(MulByMinValue), x);
            }

            foreach (long x in s_longValues)
            {
                fail |= Check(ShiftMulLong(x), Reference(x, 4, 7), nameof(ShiftMulLong), x);
                fail |= Check(ShiftMulLongKeepsShift(x), Reference(x, 40, 3), nameof(ShiftMulLongKeepsShift), x);
                fail |= Check(ShiftMulLongToShift(x), Reference(x, 40, 1 << 10), nameof(ShiftMulLongToShift), x);
                fail |= Check(ShiftMulLongWide(x), Reference(x, 4, 0x123456789), nameof(ShiftMulLongWide), x);
            }

            return fail ? 101 : 100;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static int ShiftMul(int x)
        {
            //X64-NOT: shl
            //X64: imul {{[a-z0-9]+}}, {{[a-z0-9]+}}, 56
            return (x << 3) * 7;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static int ShiftMulCommuted(int x)
        {
            //X64-NOT: shl
            //X64: imul {{[a-z0-9]+}}, {{[a-z0-9]+}}, 56
            return 7 * (x << 3);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static int ShiftMulNegative(int x)
        {
            //X64-NOT: shl
            //X64: imul {{[a-z0-9]+}}, {{[a-z0-9]+}}, -28
            return (x << 2) * -7;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static int ShiftMulToShift(int x)
        {
            //X64-NOT: imul
            //X64: shl {{[a-z0-9]+}}, 4
            return (x << 2) * 4;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static int ShiftMulWrapsToMinValue(int x)
        {
            //X64-NOT: imul
            //X64-NOT: neg
            //X64: shl {{[a-z0-9]+}}, 31
            return (x << 31) * 3;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static int MulByMinValue(int x)
        {
            // Multiplying by int.MinValue is a shift by 31; no negation is needed.
            //X64-NOT: neg
            //X64: shl {{[a-z0-9]+}}, 31
            return x * int.MinValue;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static int ShiftMulWrapsToZero(int x)
        {
            //X64-NOT: shl
            //X64-NOT: imul
            //X64: xor {{[a-z0-9]+}}, {{[a-z0-9]+}}
            return (x << 20) * (1 << 12);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static int ShiftMulMaskedShift(int x)
        {
            //X64-NOT: shl
            //X64: imul {{[a-z0-9]+}}, {{[a-z0-9]+}}, 14
            return (x << ShiftOf33()) * 7;
        }

        // The C# compiler masks a literal shift count, so use an inlined constant to reach
        // the JIT with a shift amount of 33.
        private static int ShiftOf33() => 33;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static long ShiftMulLong(long x)
        {
            //X64-NOT: shl
            //X64: imul {{[a-z0-9]+}}, {{[a-z0-9]+}}, 112
            return (x << 4) * 7;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static long ShiftMulLongKeepsShift(long x)
        {
            // 3 << 40 doesn't fit in an imul immediate, so the shift stays.
            //X64: shl {{[a-z0-9]+}}, 40
            //X64: lea {{[a-z0-9]+}}, [{{[a-z0-9]+}}+2*{{[a-z0-9]+}}]
            return (x << 40) * 3;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static long ShiftMulLongToShift(long x)
        {
            //X64-NOT: imul
            //X64: shl {{[a-z0-9]+}}, 50
            return (x << 40) * (1 << 10);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static long ShiftMulLongWide(long x)
        {
            // The multiplier already needs a 64-bit constant, so folding the shift into it is free.
            //X64-NOT: shl
            return (x << 4) * 0x123456789;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static int Reference(int x, int shift, int multiplier) => (x << shift) * multiplier;

        [MethodImpl(MethodImplOptions.NoInlining)]
        static long Reference(long x, int shift, long multiplier) => (x << shift) * multiplier;

        static bool Check(long actual, long expected, string name, long x)
        {
            if (actual != expected)
            {
                Console.WriteLine($"{name}({x}) returned {actual}, expected {expected}");
                return true;
            }

            return false;
        }
    }
}
