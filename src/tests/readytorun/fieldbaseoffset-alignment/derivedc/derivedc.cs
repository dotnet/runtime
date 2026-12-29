// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;

// The accessors are not inlined so that the test executes their ReadyToRun code from this assembly.
public class DerivedDouble : MiddleB
{
    public double Value;
    public object Tag;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public double GetValue() => Value;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public void SetValue(double value) => Value = value;
}

public class DerivedLong : MiddleB
{
    public long Value;
    public object Tag;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public long GetValue() => Value;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public void SetValue(long value) => Value = value;
}

public enum LongEnum : long
{
    Expected = 0x1122334455667788,
}

public class DerivedLongEnum : BaseA
{
    public LongEnum Value;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public LongEnum GetValue() => Value;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public void SetValue(LongEnum value) => Value = value;
}

public struct Aligned16
{
    public Vector128<long> Inner;
}

public class DerivedAligned16 : MiddleB
{
    public Aligned16 Value;
    public object Tag;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public Aligned16 GetValue() => Value;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public void SetValue(Aligned16 value) => Value = value;
}
