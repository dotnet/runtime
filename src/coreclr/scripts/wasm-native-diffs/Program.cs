// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;

internal static class Program
{
    private static int Main(string[] args)
    {
        int value = int.Parse(args[0]);
        Console.WriteLine("WASM_NATIVE_DIFFS_BEGIN");
        int result = Target(value);
        Console.WriteLine($"WASM_NATIVE_DIFFS_RESULT={result}");
        return result == unchecked(value * 2) ? 0 : 1;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Target(int value) => Double(value);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int Double(int value) => unchecked(value + value);
}
