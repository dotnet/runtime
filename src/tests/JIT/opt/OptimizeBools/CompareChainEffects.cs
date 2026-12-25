// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;
using Xunit;

public class CompareChainEffects
{
    private static int s_trace;
    private static volatile int s_gate;

    // CSE puts the length definition inside the first comparison. It must not
    // leave a conditional branch between tests that can form one chain.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int LengthOr(int[] array, int lower, int upper)
    {
        // ARM64-NOT: {{^[ \t]*(b(eq|ne|lt|le|gt|ge|lo|ls|hi|hs|mi|pl|vs|vc)|cbn?z|tbn?z)[ \t]}}
        if (array.Length < lower || array.Length > upper)
            return 11;
        return 23;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int LengthAnd(int[] array, int lower, int upper)
    {
        // ARM64-NOT: {{^[ \t]*(b(eq|ne|lt|le|gt|ge|lo|ls|hi|hs|mi|pl|vs|vc)|cbn?z|tbn?z)[ \t]}}
        if (array.Length > lower && array.Length < upper)
            return 11;
        return 23;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int LengthThree(int[] array, int lower, int upper, int excluded)
    {
        // Main can already combine the last two tests, but still branches after
        // the first comparison containing the CSE definition.
        // ARM64-NOT: {{^[ \t]*(b(eq|ne|lt|le|gt|ge|lo|ls|hi|hs|mi|pl|vs|vc)|cbn?z|tbn?z)[ \t]}}
        if (array.Length < lower || array.Length > upper || array.Length == excluded)
            return 11;
        return 23;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Record(int value, int tag)
    {
        s_trace = s_trace * 10 + tag;
        if (value == int.MinValue)
            throw new InvalidOperationException();
        return value;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int FirstOperands(int left, int right, int otherLeft, int otherRight)
    {
        // Splitting must evaluate both operands once, in order, before the chain.
        if (Record(left, 1) < Record(right, 2) || otherLeft > otherRight)
            return 11;
        return 23;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int VolatileRead(int x, int a, int b)
    {
        // Folding the mask leaves the volatile read on the left of a COMMA.
        // Splitting the first comparison must preserve the acquire.
        // ARM64: {{ldar|ldapr|ldapur|dmb[ \t]+ishld}}
        if ((s_gate & 0) < x || a == b)
            return 11;
        return 23;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool SecondCall(bool skip, int value) => skip || Record(value, 2) > 0;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool SecondLoad(bool skip, int[] array, int limit) => skip || array.Length > limit;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool SecondOverflow(bool skip, int value) => skip || checked(value + 1) > 0;

    [Fact]
    public static void CseDefinitionsDoNotBlockChains()
    {
        int[] limits = { int.MinValue, -1, 0, 1, 7, 8, 9, int.MaxValue };
        foreach (int length in new[] { 0, 8 })
        {
            int[] array = new int[length];
            foreach (int lower in limits)
                foreach (int upper in limits)
                {
                    Assert.Equal(length < lower || length > upper ? 11 : 23, LengthOr(array, lower, upper));
                    Assert.Equal(length > lower && length < upper ? 11 : 23, LengthAnd(array, lower, upper));
                    Assert.Equal(11, LengthThree(array, lower, upper, length));
                    Assert.Equal(length < lower || length > upper ? 11 : 23,
                        LengthThree(array, lower, upper, length + 1));
                }
        }
        Assert.Throws<NullReferenceException>(() => LengthOr(null, 0, 0));
        Assert.Throws<NullReferenceException>(() => LengthAnd(null, 0, 0));
        Assert.Throws<NullReferenceException>(() => LengthThree(null, 0, 0, 0));
    }

    [Fact]
    public static void FirstOperandsKeepEvaluationOrder()
    {
        foreach (int left in new[] { -1, 0, 1 })
            foreach (int right in new[] { -1, 0, 1 })
                foreach (int other in new[] { -1, 1 })
                {
                    s_trace = 0;
                    Assert.Equal(left < right || other > 0 ? 11 : 23, FirstOperands(left, right, other, 0));
                    Assert.Equal(12, s_trace);
                }
        s_trace = 0;
        Assert.Throws<InvalidOperationException>(() => FirstOperands(int.MinValue, int.MinValue, 1, 0));
        Assert.Equal(1, s_trace);
        s_trace = 0;
        Assert.Throws<InvalidOperationException>(() => FirstOperands(0, int.MinValue, 1, 0));
        Assert.Equal(12, s_trace);
    }

    [Fact]
    public static void FirstConditionKeepsVolatileRead()
    {
        s_gate = 1;
        Assert.Equal(23, VolatileRead(0, 1, 2));
        Assert.Equal(11, VolatileRead(1, 1, 2));
        Assert.Equal(11, VolatileRead(0, 1, 1));
    }

    [Fact]
    public static void SecondConditionRemainsConditional()
    {
        s_trace = 0;
        Assert.True(SecondCall(true, int.MinValue));
        Assert.Equal(0, s_trace);
        Assert.Throws<InvalidOperationException>(() => SecondCall(false, int.MinValue));
        Assert.Equal(2, s_trace);
        Assert.True(SecondLoad(true, null, 0));
        Assert.Throws<NullReferenceException>(() => SecondLoad(false, null, 0));
        Assert.True(SecondLoad(false, new int[1], 0));
        Assert.False(SecondLoad(false, Array.Empty<int>(), 0));
        Assert.True(SecondOverflow(true, int.MaxValue));
        Assert.Throws<OverflowException>(() => SecondOverflow(false, int.MaxValue));
        Assert.False(SecondOverflow(false, int.MinValue));
    }
}
