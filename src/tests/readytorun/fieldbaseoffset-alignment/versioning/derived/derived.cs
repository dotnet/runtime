// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.CompilerServices;

// The accessors are not inlined so that the test executes their ReadyToRun code from this assembly.
public class GainsDoubleSmallFields : BaseGainsDouble
{
    public int Value;
    public byte Small;
    public object Tag;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public int GetValue() => Value;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public void SetValue(int value) => Value = value;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public byte GetSmall() => Small;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public void SetSmall(byte value) => Small = value;
}

public class GainsDoubleLongField : BaseGainsDouble
{
    public long Value;
    public object Tag;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public long GetValue() => Value;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public void SetValue(long value) => Value = value;
}

public class LosesDoubleSmallFields : BaseLosesDouble
{
    public int Value;
    public byte Small;
    public object Tag;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public int GetValue() => Value;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public void SetValue(int value) => Value = value;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public byte GetSmall() => Small;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public void SetSmall(byte value) => Small = value;
}

public class LosesDoubleLongField : BaseLosesDouble
{
    public long Value;
    public object Tag;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public long GetValue() => Value;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public void SetValue(long value) => Value = value;
}
