// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;
using Xunit;

public class Runtime_139318
{
    private int _result;

    [Fact]
    public static void TestEntryPoint()
    {
        var r = new Runtime_139318();
        r.Execute(0, "abcd");
        Assert.Equal(1, r._result);
        r.Execute(1, "abcd");
        Assert.Equal(2, r._result);
        r.Execute(1, "ab");
        Assert.Equal(3, r._result);
    }

    // Expanding the GT_QMARK from SequenceEqual in the catch handler entry splits
    // the block; jump threading then bypasses the remainder block, which must not
    // retain BBF_DONT_REMOVE from the handler entry.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void Execute(int mode, ReadOnlySpan<char> span)
    {
        try
        {
            MayThrow(mode);
            _result = 1;
        }
        catch (Exception)
        {
            _ = span.SequenceEqual("abcd");
            if (span.Length == 4)
            {
                _result = 2;
            }
            else
            {
                _result = 3;
            }
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void MayThrow(int mode)
    {
        if (mode != 0)
        {
            throw new InvalidOperationException();
        }
    }
}
