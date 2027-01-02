// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;
using Xunit;

public class WasmRegalloc
{
    private sealed class Box
    {
        public Box Next;
        public int A;
        public int B;
    }

    private struct SingleInt
    {
        public int Value;
    }

    private struct SingleLong
    {
        public long Value;
    }

    private struct SingleFloat
    {
        public float Value;
    }

    private struct SingleDouble
    {
        public double Value;
    }

    [InlineArray(1)]
    private struct InlineFloat
    {
        public float Value;
    }

    [InlineArray(1)]
    private struct InlineDouble
    {
        public double Value;
    }

    [Theory]
    [InlineData(int.MinValue, long.MinValue)]
    [InlineData(0x7FC12345, 0x7FF8123456789ABC)]
    public static void BitCastLoads(int bits32, long bits64)
    {
        float single = BitConverter.Int32BitsToSingle(bits32);
        double @double = BitConverter.Int64BitsToDouble(bits64);

        Assert.Equal(bits32, BitConverter.SingleToInt32Bits(BitCastStackToSingle(bits32)));
        Assert.Equal(bits32, BitCastStackFromSingle(single));
        Assert.Equal(bits64, BitConverter.DoubleToInt64Bits(BitCastStackToDouble(bits64)));
        Assert.Equal(bits64, BitCastStackFromDouble(@double));
        Assert.Equal(bits32, BitConverter.SingleToInt32Bits(BitCastHandlerToSingle(bits32)));
        Assert.Equal(bits32, BitConverter.SingleToInt32Bits(BitCastIndirectToSingle(new Box { A = bits32 })));
        Assert.Equal(bits32, BitConverter.SingleToInt32Bits(BitCastParamToSingle(bits32)));
        Assert.Equal(0xFF, BitConverter.SingleToInt32Bits(BitCastByteToSingle([0xFF, 0xAA, 0xBB, 0xCC])));
        Assert.Throws<NullReferenceException>(() => BitCastIndirectToSingle(null));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void StoreBitCastLocal<T>(ref T dst, T value) => dst = value;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static float BitCastStackToSingle(int input)
    {
        int value = 0;
        StoreBitCastLocal(ref value, input);
        return BitConverter.Int32BitsToSingle(value);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int BitCastStackFromSingle(float input)
    {
        float value = 0;
        StoreBitCastLocal(ref value, input);
        return BitConverter.SingleToInt32Bits(value);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static double BitCastStackToDouble(long input)
    {
        long value = 0;
        StoreBitCastLocal(ref value, input);
        return BitConverter.Int64BitsToDouble(value);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long BitCastStackFromDouble(double input)
    {
        double value = 0;
        StoreBitCastLocal(ref value, input);
        return BitConverter.DoubleToInt64Bits(value);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static float BitCastHandlerToSingle(int input)
    {
        try
        {
            ThrowForBitCast();
            return 0;
        }
        catch (InvalidOperationException)
        {
            return BitConverter.Int32BitsToSingle(input);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowForBitCast() => throw new InvalidOperationException();

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static float BitCastIndirectToSingle(Box box) => BitConverter.Int32BitsToSingle(box.A);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static float BitCastParamToSingle(int value) => BitConverter.Int32BitsToSingle(value);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static float BitCastByteToSingle(byte[] values) => BitConverter.Int32BitsToSingle(values[0]);

    [Theory]
    [InlineData(1, 0)]
    [InlineData(5, 4)]
    [InlineData(10, 8)]
    [InlineData(-3, 0)]
    [InlineData(0, 0)]
    public static void ConditionalBackedge(int n, int expected)
    {
        if (n == 0)
        {
            Assert.Throws<DivideByZeroException>(() => ConditionalBackedgeMultiUse(n));
        }
        else
        {
            Assert.Equal(expected, ConditionalBackedgeMultiUse(n));
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int ConditionalBackedgeMultiUse(int n)
    {
        int sum = 0;
        for (int i = 0; i < n; i++)
        {
            sum += i;
        }

        int result = sum / n;
        return result + result;
    }

    [Theory]
    [InlineData(4, 7, 28)]
    [InlineData(-4, -7, 28)]
    [InlineData(-4, 7, int.MaxValue)]
    [InlineData(int.MaxValue, 1, int.MaxValue)]
    [InlineData(46341, 46341, int.MaxValue)]
    [InlineData(int.MinValue, -1, int.MaxValue)]
    public static void CheckedConversion(int a, int b, int expected)
    {
        Assert.Equal(expected, EHNonEH(a, b));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int EHNonEH(int a, int b)
    {
        uint value;
        try
        {
            value = checked((uint)(a * b));
        }
        catch (OverflowException)
        {
            return int.MaxValue;
        }

        return (int)value;
    }

    [Theory]
    [InlineData(0, false, 23)]
    [InlineData(1, false, 40)]
    [InlineData(2, false, 57)]
    [InlineData(1, true, 34)]
    public static void ContainedTree(int index, bool alias, int expected)
    {
        Box first = new Box { A = 17, B = -1 };
        Box second = alias ? first : new Box { A = 23, B = -2 };
        first.Next = second;
        Box[] boxes = { first, first, first };
        Assert.Equal(expected, CandidateInContainedTree(boxes, index));
        Assert.Equal(expected, second.B);
        Assert.Equal(17, first.A);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int CandidateInContainedTree(Box[] boxes, int k)
    {
        Box p = boxes[k];
        Box q = p.Next;
        int a = p.A;
        q.B = a * k + q.A;
        return q.B;
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(5, 50)]
    [InlineData(-7, 98)]
    public static void ContainedStore(int seed, int expected)
    {
        Box sentinel = new Box { B = -1 };
        Box destination = new Box { B = -2 };
        StoreCandidate(new Box[] { sentinel, destination }, 1, seed);
        Assert.Equal(expected, destination.B);
        Assert.Equal(-1, sentinel.B);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void StoreCandidate(Box[] boxes, int index, int seed)
    {
        Box destination = boxes[index];
        // The CSE definition on the RHS must not reuse the still-needed store base.
        destination.B = checked(seed * seed + seed * seed);
    }

    [Theory]
    [InlineData(41, 5, 8)]
    [InlineData(-41, 5, -8)]
    [InlineData(int.MinValue, 1, int.MinValue)]
    [InlineData(int.MinValue, -1, 0)]
    [InlineData(1, 0, 0)]
    public static void SignedDivision(int numerator, int denominator, int quotient)
    {
        if (denominator == 0)
        {
            Assert.Throws<DivideByZeroException>(() => DivideCandidate(numerator, denominator));
        }
        else if (denominator == -1 && numerator == int.MinValue)
        {
            Assert.Throws<OverflowException>(() => DivideCandidate(numerator, denominator));
        }
        else
        {
            Assert.Equal(quotient, DivideCandidate(numerator, denominator));
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int DivideCandidate(int numerator, int denominator)
    {
        int divisor = Opaque(denominator);
        int dividend = Opaque(numerator);
        return dividend / divisor;
    }

    [Theory]
    [InlineData(11, 101L, 1.5f, 2.25, 262.75)]
    [InlineData(-5, -11L, -1.5f, 0.25, 1.75)]
    public static void ABIHomeRetention(int i, long l, float f, double d, double expected)
    {
        int home = 7;
        Box box = new Box { A = 3, B = 5 };
        Assert.Equal(expected, RetainABIHomes(i, l, f, d, box, ref home));
        Assert.Equal(12, home);
        Assert.Equal(f + i, RetainPromotedHome(new SingleFloat { Value = f }, i));
        Assert.Equal(2 * (i + 13), AddressExposedHome(i));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static double RetainABIHomes(int i, long l, float f, double d, Box box, ref int home)
    {
        i += box.A;
        l += home;
        f += i;
        d += l;
        home += box.B;
        return Opaque(i) + l + f + d + home + box.A;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static float RetainPromotedHome(SingleFloat value, int delta)
    {
        return value.Value + Opaque(delta);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int AddressExposedHome(int argument)
    {
        Mutate(ref argument);
        return argument + Opaque(argument);
    }

    [Theory]
    [InlineData(0, 25004)]
    [InlineData(1, 134124)]
    [InlineData(2, 29145)]
    [InlineData(3, 53034)]
    public static void FuncletHomes(int scenario, int expected)
    {
        Assert.Equal(expected, MultipleFunclets(scenario));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int MultipleFunclets(int scenario)
    {
        int shared = Opaque(17);
        int trace = 0;
        try
        {
            try
            {
                ThrowForScenario(scenario);
                shared += Opaque(3);
            }
            catch (DivideByZeroException) when (CheckFilter(scenario, ref trace))
            {
                int a = Opaque(11);
                long b = Opaque(101L);
                shared += a + (int)b;
                trace = trace * 10 + 2;
            }
            catch (OverflowException)
            {
                float c = Opaque(13.5f);
                double d = Opaque(17.5);
                shared += (int)(c + d);
                trace = trace * 10 + 3;
            }
            finally
            {
                shared += Opaque(5);
                trace = trace * 10 + 4;
            }
        }
        catch (DivideByZeroException)
        {
            shared += Opaque(7);
            trace = trace * 10 + 5;
        }

        return shared * 1000 + trace;
    }

    [Fact]
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void NoCandidates()
    {
    }

    [Theory]
    [InlineData(3, 2, 45, 69)]
    [InlineData(-5, 7, 29, 34)]
    [InlineData(11, 32, 61, 139)]
    public static void FrameHomes(int seed, int length, int fixedExpected, int dynamicExpected)
    {
        Assert.Equal(fixedExpected, FixedFrame(seed));
        Assert.Equal(dynamicExpected, DynamicFrame(seed, length));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int FixedFrame(int seed)
    {
        int home = seed;
        Mutate(ref home);
        int saved = Opaque(home);
        Mutate(ref home);
        return saved + home;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int DynamicFrame(int seed, int length)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(length, 2);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(length, 32);
        int home = seed;
        Mutate(ref home);
        Span<int> buffer = stackalloc int[length];
        for (int i = 0; i < buffer.Length; i++)
        {
            buffer[i] = home + i;
        }

        int saved = Opaque(home);
        buffer[0] += Opaque(seed + 1);
        return saved + buffer[0] + buffer[length - 1] + home;
    }

    [Theory]
    [InlineData(0, 2, 69364)]
    [InlineData(0, 32, 69364)]
    [InlineData(1, 2, 190484)]
    [InlineData(1, 7, 190484)]
    [InlineData(2, 7, 215584)]
    [InlineData(3, 2, 91705)]
    [InlineData(3, 32, 91705)]
    public static void DynamicFuncletHomes(int scenario, int length, int expected)
    {
        Assert.Equal(expected, MultipleFuncletsLocalloc(scenario, length));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int MultipleFuncletsLocalloc(int scenario, int length)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(length, 2);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(length, 32);
        Span<int> buffer = stackalloc int[length];
        buffer[0] = 11;
        buffer[length - 1] = 23;
        int shared = Opaque(19);
        int trace = 0;
        try
        {
            try
            {
                buffer[0] += Opaque(scenario);
                ThrowForScenario(scenario);
                shared += buffer[length - 1];
            }
            catch (DivideByZeroException)
            {
                int a = Opaque(buffer[0]);
                int b = Opaque(shared);
                shared = a * a + b;
                trace = 2;
            }
            finally
            {
                buffer[length - 1] += Opaque(3);
                shared += buffer[length - 1];
                trace = trace * 10 + 4;
            }
        }
        catch (OverflowException)
        {
            long value = Opaque((long)shared);
            shared = (int)(value * 2);
            trace = trace * 10 + 5;
        }

        return shared * 1000 + buffer[0] * 100 + buffer[length - 1] * 10 + trace;
    }

    [Theory]
    [InlineData(3, 103, 72, 115, -53, 261.5)]
    [InlineData(-5, 671, -72, -5, -77, 197.5)]
    public static void IntervalBoundaries(
        int seed, int disjointExpected, int overlapExpected, int firstExpected, int secondExpected, double banksExpected)
    {
        Assert.Equal(disjointExpected, DisjointIntervals(seed));
        Assert.Equal(overlapExpected, OverlappingIntervals(seed));
        Assert.Equal(firstExpected, BranchIntervals(seed, true));
        Assert.Equal(secondExpected, BranchIntervals(seed, false));
        Assert.Equal(banksExpected, TypedIntervals(seed));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int DisjointIntervals(int seed)
    {
        int a = Opaque(seed);
        int b = a * a + 1;
        return b * b + Opaque(seed);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int OverlappingIntervals(int seed)
    {
        int a = Opaque(seed);
        int b = Opaque(seed + 1);
        int c = a * a + b;
        int d = Opaque(seed + 2);
        return c * d + a + b;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int BranchIntervals(int seed, bool first)
    {
        int a = Opaque(seed);
        int b = first ? Opaque(a + 5) : Opaque(a - 7);
        int c = Opaque(seed + 11);
        return a + b * c;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static double TypedIntervals(int seed)
    {
        int a = Opaque(seed);
        long b = Opaque(seed + 101L);
        float c = Opaque(seed + 0.5f);
        double d = Opaque(seed + 0.25);
        int a2 = Opaque(a + 7);
        long b2 = Opaque(b + 11);
        float c2 = Opaque(c + 3);
        double d2 = Opaque(d + 13);
        return a + a2 + b + b2 + c + c2 + d + d2;
    }

    [Theory]
    [InlineData(0, 58)]
    [InlineData(1, 173)]
    [InlineData(2, 248)]
    [InlineData(3, 456)]
    [InlineData(4, 757)]
    public static void BackedgeIntervals(int count, int expected)
    {
        Assert.Equal(expected, LoopIntervals(count));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int LoopIntervals(int count)
    {
        int left = Opaque(3);
        int right = Opaque(7);
        for (int i = 0; i < count; i++)
        {
            int next = Opaque(left + i);
            left = right + next;
            right = next - i;
        }

        return left * 17 + right;
    }

    [Theory]
    [InlineData(5, 100L, 1.5f, 2.25, 3, true)]
    [InlineData(-7, -250L, -3.25f, 4.5, 4, false)]
    [InlineData(0, 0L, 0.0f, 0.0, 0, true)]
    public static void ParamRegReuse(int i, long l, float f, double d, int count, bool takeFirst)
    {
        // Exercise parameter local reuse when body locals are non-interfering, interfering across a loop,
        // or partially live across conditional branches.
        Box box = new Box { A = i + 11, B = i - 3 };

        double nonInterferingExpected = (i * 3 + 7) + (l * 2 + 13) + (f * 2.0f + 0.5f) + (d * 2.0 + 0.25);
        Assert.Equal(nonInterferingExpected, ParamReuseNonInterfering(i, l, f, d));

        int loopAccI = 0;
        long loopAccL = 0;
        float loopAccF = 0.0f;
        double loopAccD = 0.0;
        for (int iter = 0; iter < count; iter++)
        {
            int tI = iter + 19;
            long tL = iter + 1009L;
            float tF = iter + 0.25f;
            double tD = iter + 0.125;
            loopAccI += tI + i;
            loopAccL += tL + l;
            loopAccF += tF + f;
            loopAccD += tD + d;
        }

        double interferingExpected = loopAccI + loopAccL + loopAccF + loopAccD + i * 5 + l * 3 + f * 4.0f + d * 2.0 + box.A + box.B;
        Assert.Equal(interferingExpected, ParamReuseInterfering(i, l, f, d, box, count));

        int condExpected = takeFirst
            ? (i + 17) * 3 + (count + 5)
            : (i * 7) + (count + 5);
        Assert.Equal(condExpected, ParamReuseConditional(i, count, takeFirst));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static double ParamReuseNonInterfering(int i, long l, float f, double d)
    {
        int sumI = Opaque(i * 3);
        long sumL = Opaque(l * 2);
        float sumF = Opaque(f * 2.0f);
        double sumD = Opaque(d * 2.0);

        // Parameters i, l, f, d are dead here and their wasm locals may be reused.
        int bodyI = Opaque(7);
        long bodyL = Opaque(13L);
        float bodyF = Opaque(0.5f);
        double bodyD = Opaque(0.25);

        return (sumI + bodyI) + (sumL + bodyL) + (sumF + bodyF) + (sumD + bodyD);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static double ParamReuseInterfering(int i, long l, float f, double d, Box box, int count)
    {
        int accI = 0;
        long accL = 0;
        float accF = 0.0f;
        double accD = 0.0;

        for (int iter = 0; iter < count; iter++)
        {
            // Body locals interfere with live parameters i, l, f, d, box, count across the loop.
            int tI = Opaque(iter + 19);
            long tL = Opaque(iter + 1009L);
            float tF = Opaque(iter + 0.25f);
            double tD = Opaque(iter + 0.125);

            accI += tI + i;
            accL += tL + l;
            accF += tF + f;
            accD += tD + d;
        }

        // Reuse parameters after the loop; none may have been clobbered by body locals.
        return accI + accL + accF + accD + i * 5 + l * 3 + f * 4.0f + d * 2.0 + box.A + box.B;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int ParamReuseConditional(int p, int q, bool takeFirst)
    {
        // p is live into both branches and dies inside each branch, while q stays live
        // across both branches until after the join and must not be clobbered by branch locals.
        int branchResult;
        if (takeFirst)
        {
            int first = Opaque(p + 17);
            int scratch = Opaque(first * 3);
            branchResult = scratch;
        }
        else
        {
            branchResult = Opaque(p * 7);
        }

        int tail = Opaque(q + 5);
        return branchResult + tail;
    }

    [Theory]
    [InlineData(42, 999L, 7.5f, 12.25, false, 0.0)]
    [InlineData(-17, -500L, -3.5f, -8.75, false, 0.0)]
    [InlineData(42, 999L, 7.5f, 12.25, true, 1084.75)]
    public static void ParamZeroInitLiveOnEntry(int i, long l, float f, double d, bool initialize, double expected)
    {
        // Verify non-parameter locals live on entry (relying on wasm zero-init) never alias parameter locals.
        Assert.Equal(expected, ParamZeroInitLocals(i, l, f, d, initialize));
        Assert.Equal(
            expected,
            PromotedStructZeroInitLocals(
                new SingleInt { Value = i },
                new SingleLong { Value = l },
                new SingleFloat { Value = f },
                new SingleDouble { Value = d },
                initialize));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static double ParamZeroInitLocals(int i, long l, float f, double d, bool initialize)
    {
        // These locals are live on entry and rely on wasm zero-initialization when initialize is false;
        // they must interfere with all parameter locals so they do not observe incoming argument values.
        Unsafe.SkipInit(out int zI);
        Unsafe.SkipInit(out long zL);
        Unsafe.SkipInit(out float zF);
        Unsafe.SkipInit(out double zD);

        if (initialize)
        {
            zI = Opaque(i + 1);
            zL = Opaque(l + 2);
            zF = Opaque(f + 1.0f);
            zD = Opaque(d + 20.0);
        }

        return zI + zL + zF + zD;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static double PromotedStructZeroInitLocals(
        SingleInt si, SingleLong sl, SingleFloat sf, SingleDouble sd, bool initialize)
    {
        // Same zero-init live-on-entry invariant against promoted struct field parameters.
        Unsafe.SkipInit(out int zI);
        Unsafe.SkipInit(out long zL);
        Unsafe.SkipInit(out float zF);
        Unsafe.SkipInit(out double zD);

        if (initialize)
        {
            zI = Opaque(si.Value + 1);
            zL = Opaque(sl.Value + 2);
            zF = Opaque(sf.Value + 1.0f);
            zD = Opaque(sd.Value + 20.0);
        }

        return zI + zL + zF + zD;
    }

    [Theory]
    [InlineData(9, 200L, 2.5f, 3.75, 3)]
    [InlineData(-4, -120L, -1.25f, -6.5, 4)]
    [InlineData(0, 0L, 0.0f, 0.0, 1)]
    public static void PromotedStructParamRegReuse(int i, long l, float f, double d, int count)
    {
        // Exercise parameter register reuse for promoted single-field struct parameters across all wasm types.
        SingleInt si = new SingleInt { Value = i };
        SingleLong sl = new SingleLong { Value = l };
        SingleFloat sf = new SingleFloat { Value = f };
        SingleDouble sd = new SingleDouble { Value = d };

        double nonInterferingExpected = (i * 2 + 11) + (l * 3 + 23) + (f * 2.0f + 0.75f) + (d * 2.0 + 0.125);
        Assert.Equal(nonInterferingExpected, PromotedStructReuseNonInterfering(si, sl, sf, sd));

        int accI = 0;
        long accL = 0;
        float accF = 0.0f;
        double accD = 0.0;
        for (int iter = 0; iter < count; iter++)
        {
            accI += (iter + 31) + i;
            accL += (iter + 503L) + l;
            accF += (iter + 0.5f) + f;
            accD += (iter + 0.25) + d;
        }

        double interferingExpected = accI + accL + accF + accD + i * 3 + l * 2 + f * 4.0f + d * 2.0;
        Assert.Equal(interferingExpected, PromotedStructReuseInterfering(si, sl, sf, sd, count));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static double PromotedStructReuseNonInterfering(
        SingleInt si, SingleLong sl, SingleFloat sf, SingleDouble sd)
    {
        int a = Opaque(si.Value * 2);
        long b = Opaque(sl.Value * 3);
        float c = Opaque(sf.Value * 2.0f);
        double e = Opaque(sd.Value * 2.0);

        // Promoted struct field parameter locals are dead here and may be reused.
        int bodyI = Opaque(11);
        long bodyL = Opaque(23L);
        float bodyF = Opaque(0.75f);
        double bodyD = Opaque(0.125);

        return (a + bodyI) + (b + bodyL) + (c + bodyF) + (e + bodyD);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static double PromotedStructReuseInterfering(
        SingleInt si, SingleLong sl, SingleFloat sf, SingleDouble sd, int count)
    {
        int accI = 0;
        long accL = 0;
        float accF = 0.0f;
        double accD = 0.0;

        for (int iter = 0; iter < count; iter++)
        {
            // Body locals interfere with promoted struct field parameters across the loop and after it.
            int bodyI = Opaque(iter + 31);
            long bodyL = Opaque(iter + 503L);
            float bodyF = Opaque(iter + 0.5f);
            double bodyD = Opaque(iter + 0.25);

            accI += bodyI + si.Value;
            accL += bodyL + sl.Value;
            accF += bodyF + sf.Value;
            accD += bodyD + sd.Value;
        }

        return accI + accL + accF + accD + si.Value * 3 + sl.Value * 2 + sf.Value * 4.0f + sd.Value * 2.0;
    }

    [Theory]
    [InlineData(1.5f, 2.25, 13, 200L, 3)]
    [InlineData(-12.75f, -34.125, -7, -900L, 4)]
    [InlineData(0.0f, -0.0, 5, 17L, 2)]
    public static void ReinterpretedParamRegReuse(float f, double d, int extraI, long extraL, int count)
    {
        // Exercise unpromoted InlineFloat (f32 ABI -> i32 home) and InlineDouble (f64 ABI -> i64 home)
        // parameters that receive prolog reinterpret bitcasts into newly allocated homes.
        InlineFloat sf = new InlineFloat { Value = f };
        InlineDouble sd = new InlineDouble { Value = d };
        int fBits = BitConverter.SingleToInt32Bits(f);
        long dBits = BitConverter.DoubleToInt64Bits(d);

        long nonInterferingExpected = (long)extraI + extraL + 29 + 53L
            + BitConverter.SingleToInt32Bits(3.5f) + BitConverter.DoubleToInt64Bits(4.25);
        Assert.Equal(
            nonInterferingExpected,
            ReinterpretedHomeNonInterfering(sf, sd, extraI, extraL, out InlineFloat outSf1, out InlineDouble outSd1));
        Assert.Equal(fBits, BitConverter.SingleToInt32Bits(outSf1.Value));
        Assert.Equal(dBits, BitConverter.DoubleToInt64Bits(outSd1.Value));

        long acc = 0;
        for (int iter = 0; iter < count; iter++)
        {
            int bodyI = iter + 41;
            long bodyL = iter + 701L;
            float bodyF = iter + 1.5f;
            double bodyD = iter + 2.5;
            acc += bodyI + bodyL + (long)bodyF + (long)bodyD;
        }

        long interferingExpected = acc + extraI + extraL;
        Assert.Equal(
            interferingExpected,
            ReinterpretedHomeInterfering(sf, sd, extraI, extraL, count, out InlineFloat outSf2, out InlineDouble outSd2));
        Assert.Equal(fBits, BitConverter.SingleToInt32Bits(outSf2.Value));
        Assert.Equal(dBits, BitConverter.DoubleToInt64Bits(outSd2.Value));

        Assert.Equal(
            0.0,
            ReinterpretedHomeZeroInit(sf, sd, extraI, extraL, false, out InlineFloat outSf3, out InlineDouble outSd3));
        Assert.Equal(fBits, BitConverter.SingleToInt32Bits(outSf3.Value));
        Assert.Equal(dBits, BitConverter.DoubleToInt64Bits(outSd3.Value));

        double initExpected = (extraI + 1) + (extraL + 2) + 1.5f + 2.25;
        Assert.Equal(
            initExpected,
            ReinterpretedHomeZeroInit(sf, sd, extraI, extraL, true, out InlineFloat outSf4, out InlineDouble outSd4));
        Assert.Equal(fBits, BitConverter.SingleToInt32Bits(outSf4.Value));
        Assert.Equal(dBits, BitConverter.DoubleToInt64Bits(outSd4.Value));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long ReinterpretedHomeNonInterfering(
        InlineFloat sf, InlineDouble sd, int extraI, long extraL, out InlineFloat outSf, out InlineDouble outSd)
    {
        // Whole-struct stores keep sf (f32 ABI -> i32 home) and sd (f64 ABI -> i64 home) enregistered,
        // requiring prolog bitcasts. Consuming them early allows subsequent locals to reuse dead registers.
        outSf = sf;
        outSd = sd;

        int sumI = Opaque(extraI);
        long sumL = Opaque(extraL);
        int bodyI = Opaque(29);
        long bodyL = Opaque(53L);
        float bodyF = Opaque(3.5f);
        double bodyD = Opaque(4.25);

        return (long)sumI + sumL + bodyI + bodyL + BitConverter.SingleToInt32Bits(bodyF) + BitConverter.DoubleToInt64Bits(bodyD);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long ReinterpretedHomeInterfering(
        InlineFloat sf, InlineDouble sd, int extraI, long extraL, int count, out InlineFloat outSf, out InlineDouble outSd)
    {
        // Keep prolog-reinterpreted homes sf and sd live across a loop with interfering locals of both
        // home (i32/i64) and ABI (f32/f64) types, then store them after the loop to verify intact bit patterns.
        long acc = 0;
        for (int iter = 0; iter < count; iter++)
        {
            int bodyI = Opaque(iter + 41);
            long bodyL = Opaque(iter + 701L);
            float bodyF = Opaque(iter + 1.5f);
            double bodyD = Opaque(iter + 2.5);

            acc += bodyI + bodyL + (long)bodyF + (long)bodyD;
        }

        outSf = sf;
        outSd = sd;
        return acc + extraI + extraL;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static double ReinterpretedHomeZeroInit(
        InlineFloat sf, InlineDouble sd, int extraI, long extraL, bool initialize, out InlineFloat outSf, out InlineDouble outSd)
    {
        // Zero-initialized locals live on entry must interfere with both the incoming ABI registers
        // and the newly allocated prolog-reinterpreted homes for sf and sd.
        Unsafe.SkipInit(out int zI);
        Unsafe.SkipInit(out long zL);
        Unsafe.SkipInit(out float zF);
        Unsafe.SkipInit(out double zD);

        if (initialize)
        {
            zI = Opaque(extraI + 1);
            zL = Opaque(extraL + 2);
            zF = Opaque(1.5f);
            zD = Opaque(2.25);
        }

        outSf = sf;
        outSd = sd;
        return zI + zL + zF + zD;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool CheckFilter(int scenario, ref int trace)
    {
        trace = trace * 10 + 1;
        return (scenario & 1) != 0;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ThrowForScenario(int scenario)
    {
        if (scenario is 1 or 2)
        {
            throw new DivideByZeroException();
        }

        if (scenario == 3)
        {
            throw new OverflowException();
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Mutate(ref int value)
    {
        value += 13;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Opaque(int value)
    {
        return value;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long Opaque(long value)
    {
        return value;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static float Opaque(float value)
    {
        return value;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static double Opaque(double value)
    {
        return value;
    }
}
