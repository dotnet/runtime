// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace BlazorBasicTestApp;

public static partial class WasmPgoScenarios
{
    private static bool s_ran;
    private static int s_result;
    private static int s_backedgeRemaining = 7;

    public static int RunOnce()
    {
        if (s_ran)
            return s_result;
        s_ran = true;
        int result = DirectCalls();
        var helper = typeof(WasmPgoScenarios).GetMethod(nameof(Helper))!;
        for (int i = 0; i < 5; i++)
            result += (int)helper.Invoke(null, new object[] { i })!;
        result += EntryAndBackedge(0) + EntryAndBackedge(7) + GenericCalls();
        IlZeroBackedge();
        if (s_backedgeRemaining != 0)
            throw new Exception("The IL-zero backedge did not complete");
        if (FoldedCalls() != 8)
            throw new Exception("Constant-folded inlinee returned an unexpected result");
        int switchResult = 0;
        for (int i = 0; i < 10; i++)
            switchResult += SwitchEdges(i % 5);
        if (switchResult != 24 || ExceptionEdges(false) + ExceptionEdges(true) != 18)
            throw new Exception("Switch or exception profiling changed execution");
        sbyte[] left = new sbyte[8];
        sbyte[] right = new sbyte[8];
        right[7] = 1;
        for (int i = 0; i < 5; i++)
        {
            int length = i < 3 ? 4 : 8;
            if (CompareBytes(left, right, length) != (length == 4))
                throw new Exception("Value profiling changed the comparison");
        }
        IntrinsicPgoCalls.ValidateCalls();
        IntrinsicPgoCalls.DeferredFillCalls();
        if (result != 159)
            throw new Exception($"Unexpected PGO scenario result: {result}");
        s_result = result;

        return result;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static async Task<int> RuntimeAsyncProbe(int value) => (await Task.FromResult(value)) + 1;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static int DirectCalls()
    {
        int result = 0;
        for (int i = 0; i < 10; i++)
            result += Helper(i);

        return result;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int Helper(int value) => NestedInlinee(value) + 1;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int NestedInlinee(int value) => value * 2;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int GenericEntries<T>(T value) => value is not null ? 1 : 0;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static int GenericCalls()
    {
        int result = 0;
        for (int i = 0; i < 3; i++)
            result += GenericEntries<string>("value");
        for (int i = 0; i < 4; i++)
            result += GenericEntries<object>("value");
        for (int i = 0; i < 6; i++)
            result += GenericEntries<int>(i);

        return result;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static int FoldedCalls() => ConstantInlinee(7);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int ConstantInlinee(int value) => value + 1;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static int EntryAndBackedge(int iterations)
    {
        int result = 0;
        for (int i = 0; i < iterations; i++)
            result += i;

        return result;
    }

    public static int NeverCalled(int value) => value + 1;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static bool CompareBytes(sbyte[] left, sbyte[] right, int length) =>
        ((ReadOnlySpan<sbyte>)left.AsSpan(0, length)).SequenceEqual(right.AsSpan(0, length));

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static int SwitchEdges(int value)
    {
        switch (value)
        {
            case 0:
                return 1;
            case 1:
            case 2:
                return 2;
            case 3:
                return 3;
            default:
                return 4;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static int ExceptionEdges(bool fail)
    {
        try
        {
            if (fail)
                throw new InvalidOperationException();
            return 7;
        }
        catch (InvalidOperationException)
        {
            return 11;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void IlZeroBackedge()
    {
    Repeat:
        s_backedgeRemaining--;
        if (s_backedgeRemaining > 0)
            goto Repeat;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static int CpuSamplingTarget(int value)
    {
        for (int i = 0; i < 100_000; i++)
            value = unchecked(value * 31 + i);

        return value;
    }
}

public static class IntrinsicPgoCalls
{
    public enum DeferredFillValue : int { First = 11, Last = 29 }
    public struct IntrinsicElement { public object? Reference; }
    public struct ExceptionalElement { public object? Reference; }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void ValidateCalls()
    {
        var values = new IntrinsicElement[1];
        ref IntrinsicElement first = ref MemoryMarshal.GetArrayDataReference(values);
        first.Reference = values;
        if (!ReferenceEquals(values[0].Reference, values))
            throw new Exception("Expanded intrinsic returned an unexpected reference");
        if (!RuntimeHelpers.IsReferenceOrContainsReferences<IntrinsicElement>())
            throw new Exception("Constant-folded intrinsic did not detect a reference field");
        try
        {
            BodyThrow();
            throw new Exception("The intrinsic body did not throw");
        }
        catch (NullReferenceException)
        {
        }
        try
        {
            FailedArgument();
            throw new Exception("Argument evaluation did not throw");
        }
        catch (InvalidOperationException)
        {
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void DeferredFillCalls()
    {
        Span<DeferredFillValue> values = stackalloc DeferredFillValue[1];
        values.Fill(DeferredFillValue.First);
        values.Fill(DeferredFillValue.Last);
        if (values[0] != DeferredFillValue.Last)
            throw new Exception("Deferred Fill produced an unexpected value");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static ref ExceptionalElement BodyThrow()
        => ref MemoryMarshal.GetArrayDataReference<ExceptionalElement>(null!);

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static ref ExceptionalElement FailedArgument()
        => ref MemoryMarshal.GetArrayDataReference(ThrowArrayArgument());

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static ExceptionalElement[] ThrowArrayArgument()
        => throw new InvalidOperationException();
}
