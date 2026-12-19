// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;
using System.Text.Unicode;
using Xunit;

public class ConditionalResult
{
    // The UTF-8 byte count differs from the string length. Expansion
    // produces a failure value and a successful count at the same join.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Write(Span<byte> destination) =>
        Utf8.TryWrite(destination, $"M\u00fcnchen", out int written) ? written : -1;

    // The second expansion consumes state from the first join.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int AppendTwice(Span<byte> destination)
    {
        var handler = new Utf8.TryWriteInterpolatedStringHandler(0, 0, destination, out _);
        if (!handler.AppendLiteral("hi"))
            return 0;
        return handler.AppendLiteral("\u4e16\u754c") ? 2 : 1;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int WithChecks(int[] values, int index, Span<byte> destination)
    {
        int sum = values[index] + values[index + 1] + values[index + 2] + values[index + 3];
        return Utf8.TryWrite(destination, $"abc", out int written) ? sum + written : sum;
    }

    [Fact]
    public static int TestEntryPoint()
    {
        byte[] buffer = new byte[9];
        buffer[8] = 42;
        if (Write(buffer.AsSpan(0, 7)) != -1 || Write(buffer.AsSpan(0, 8)) != 8 ||
            !buffer.AsSpan(0, 8).SequenceEqual("M\u00fcnchen"u8))
            return 1;

        if (AppendTwice(buffer.AsSpan(0, 1)) != 0 || AppendTwice(buffer.AsSpan(0, 7)) != 1 ||
            AppendTwice(buffer.AsSpan(0, 8)) != 2 || !buffer.AsSpan(0, 8).SequenceEqual("hi\u4e16\u754c"u8))
            return 2;

        int[] values = { 1, 2, 3, 4, 5 };
        if (WithChecks(values, 0, buffer.AsSpan(0, 2)) != 10 || WithChecks(values, 1, buffer) != 17)
            return 3;

        buffer[0] = 99;
        Assert.Throws<IndexOutOfRangeException>(() => WithChecks(values, 2, buffer));
        return buffer[0] == 99 && buffer[8] == 42 ? 100 : 4;
    }
}
