// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.CompilerServices;
using Xunit;

public class VexFloatTargetReuse
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static float AddSingle(float left, float right) => left + right;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static float SubSingle(float left, float right) => left - right;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static float MulSingle(float left, float right) => left * right;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static float DivSingle(float left, float right) => left / right;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static double AddDouble(double left, double right) => left + right;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static double SubDouble(double left, double right) => left - right;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static double MulDouble(double left, double right) => left * right;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static double DivDouble(double left, double right) => left / right;

    [Fact]
    public static int TestEntryPoint()
    {
        if (AddSingle(1.25f, 2.5f) != 3.75f ||
            SubSingle(7.5f, 2.5f) != 5.0f ||
            MulSingle(1.5f, 4.0f) != 6.0f ||
            DivSingle(12.0f, 3.0f) != 4.0f ||
            AddDouble(1.25, 2.5) != 3.75 ||
            SubDouble(7.5, 2.5) != 5.0 ||
            MulDouble(1.5, 4.0) != 6.0 ||
            DivDouble(12.0, 3.0) != 4.0)
        {
            return -1;
        }

        return 100;
    }
}
