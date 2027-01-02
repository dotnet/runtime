// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;

/// <summary>
/// Debuggee for cDAC dump tests — exercises interpreter stack walking with
/// interleaved JIT and interpreter frames.
///
/// DOTNET_Interpreter selects MethodA/B/C/D, so they are interpreted. The call chain
/// routes through JitTrampoline.Bounce (not selected, so JIT'd) to create two distinct
/// InterpreterFrame regions on the stack:
///
///   Main (JIT) -> MethodA (interp) -> MethodB (interp) -> [InterpreterFrame 1]
///     -> JitTrampoline.Bounce (JIT) -> MethodC (interp) -> MethodD (interp) -> [InterpreterFrame 2]
///       -> FailFast (JIT)
/// </summary>
internal static class Program
{
    private static void Main()
    {
        MethodA();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void MethodA()
    {
        MethodB();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void MethodB()
    {
        JitTrampoline.Bounce(MethodC);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void MethodC()
    {
        MethodD();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void MethodD()
    {
        Environment.FailFast("cDAC dump test: InterpreterStack debuggee intentional crash");
    }
}

internal static class JitTrampoline
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void Bounce(Action callback)
    {
        callback();
    }
}
