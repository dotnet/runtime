// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;
using Xunit;

public class MainApp
{
    private static int s_s = 0;

    internal static void MethodThatAlwaysThrows_NoInline()
    {
        Console.WriteLine("In method that always throws");
        throw new Exception("methodthatalwaysthrows");
    }

    internal static void MethodThatMightThrow_Inline()
    {
        if (s_s == 1)
        {
            throw new Exception();
        }
    }

    [Fact]
    public static int TestEntryPoint()
    {
        try
        {
            MethodThatMightThrow_Inline();
            MethodThatAlwaysThrows_NoInline();
            return 99;
        }
        catch (Exception ex)
        {
            Console.WriteLine(ex.ToString());

            return 100;
        }
    }

    [Theory]
    [InlineData(0, 10)]
    [InlineData(1, 20)]
    [InlineData(2, 30)]
    [InlineData(3, 40)]
    public static void InlineCrossModuleCatch(int input, int expected)
    {
        Assert.Equal(expected, CallWithOuterCatch(input));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int CallWithOuterCatch(int input)
    {
        // CHECK-NOT: InlineCatchLibrary:CatchFromOtherModule(
        // CHECK: InlineCatchLibrary:ThrowForInput(
        try
        {
            return InlineCatchLibrary.CatchFromOtherModule(input);
        }
        catch (InvalidOperationException)
        {
            return 40;
        }
    }

    [Fact]
    public static void NullReceiverIsNotCaughtByInlinee()
    {
        Assert.Throws<NullReferenceException>(() => CallWithNullReceiver(null!));
        Assert.Throws<NullReferenceException>(() => CallFilterWithNullReceiver(null!));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int CallWithNullReceiver(InlineCatchLibrary receiver)
    {
        return receiver.CatchNullReference();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int CallFilterWithNullReceiver(InlineCatchLibrary receiver)
    {
        return receiver.FilterNullReference();
    }

    [Fact]
    public static void SharedGenericCatchUsesExactType()
    {
        Assert.True(CallSharedGenericCatch<string, string>());
        Assert.False(CallSharedGenericCatch<string, object>());
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static bool CallSharedGenericCatch<T, U>()
    {
        return InlineCatchLibrary.SharedGenericCatch<T, U>();
    }
}


