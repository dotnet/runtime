// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

// An exception thrown by a catch handler was caught by the next catch of the same try when it ran on the interpreter.

using System;
using System.Runtime.CompilerServices;
using Xunit;

public class Runtime_139854
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Throw() => throw new NullReferenceException();

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int ThrowInCatchBeforeNestedTry()
    {
        int x = 0;
        try
        {
            try
            {
                throw new InvalidOperationException();
            }
            catch (InvalidOperationException)
            {
                x = 1;
                throw new Exception();
            }
            catch (Exception)
            {
                // Must not run. The nested try is needed to show the problem.
                x = 2;
                try
                {
                    Throw();
                }
                catch (NullReferenceException)
                {
                }
            }
        }
        catch (Exception)
        {
            x += 10;
        }
        return x;
    }

    [Fact]
    public static void TestEntryPoint()
    {
        Assert.Equal(11, ThrowInCatchBeforeNestedTry());
    }
}
