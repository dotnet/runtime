// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;

public static class NoCctor
{
    public static int Value;
    public static object Reference;
}

public static class FieldInitializerCctor
{
    public static int Value = 42;
}

public static class PreciseCctor
{
    public static int Value;

    static PreciseCctor()
    {
        Value = 7;
    }
}

public static class NestedCctor
{
    public static int Value = FieldInitializerCctor.Value + 1;
}

public static class FrameworkCallCctor
{
    public static int Value = Math.Max(3, 4);
}

public static class SelfReadingCctor
{
    public static int Other = 5;
    public static int Value = Compute();

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static int Compute() => Other + 1;
}

public static class CovariantStoreCctor
{
    public static int Value = Store("value");

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static int Store(object value)
    {
        object[] array = new string[1];
        array[0] = value;
        return array.Length;
    }
}

public static class CovariantStoreMismatchCctor
{
    public static int Value = Store(new int[1]);

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static int Store(object value)
    {
        object[] array = new string[1];
        array[0] = value;
        return array.Length;
    }
}

public static class Readers
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static int ReadNoCctor() => NoCctor.Value;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static object ReadNoCctorReference() => NoCctor.Reference;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static int ReadFieldInitializerCctor() => FieldInitializerCctor.Value;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static int ReadPreciseCctor() => PreciseCctor.Value;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static int ReadNestedCctor() => NestedCctor.Value;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static int ReadFrameworkCallCctor() => FrameworkCallCctor.Value;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static int ReadSelfReadingCctor() => SelfReadingCctor.Value;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static int ReadCovariantStoreCctor() => CovariantStoreCctor.Value;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static int ReadCovariantStoreMismatchCctor() => CovariantStoreMismatchCctor.Value;
}
