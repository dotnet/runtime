// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.CompilerServices;
using Xunit;

public class UnusedBox
{
    private interface INumber
    {
        int GetNumber() => 1;
    }

    private struct Number : INumber { }

    private static INumber Create() => new Number();

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int CallDefaultMethod()
    {
        // Inlining the default interface method leaves the boxed receiver unused.
        // X64-NOT: ptr [
        // ARM64-NOT: str
        return Create().GetNumber();
    }

    [Fact]
    public static void TestEntryPoint()
    {
        Assert.Equal(1, CallDefaultMethod());
    }
}
