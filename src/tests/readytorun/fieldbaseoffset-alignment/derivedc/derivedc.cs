// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.CompilerServices;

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
