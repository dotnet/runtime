// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics.Arm;

internal static class Program
{
    private static Vector<int> s_intResult;
    private static Vector<float> s_floatResult;

    private static int Main()
    {
        if (!Sve2.IsSupported)
        {
            return 100;
        }

        ReproCallReturnedVector();
        ReproCallReturnedTable();
        ReproSelectedScalarImmediateBound();
        ReproExtractVectorImmediateBound();
        ReproUnknownSizeFmaImmediateBound();

        return 100;
    }

    // The special importer must normalize both call-returned SIMD operands.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ReproCallReturnedVector()
    {
        s_intResult = Sve2.AddSaturate(GetIntVector(1), GetIntVector(2));

        if (s_intResult[0] != 3)
        {
            throw new Exception("AddSaturate returned an unexpected result.");
        }
    }

    // The table is a call-returned ValueTuple<Vector<int>, Vector<int>>. It must
    // be normalized as a struct and then decomposed into two consecutive vectors.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ReproCallReturnedTable()
    {
        s_intResult = Sve2.VectorTableLookup(GetTable(), GetUIntVector(0));

        if (s_intResult[0] != 11)
        {
            throw new Exception("VectorTableLookup returned an unexpected result.");
        }
    }

    // The selected element is restricted to the low 128-bit portion of the
    // source vector. Index 8 is invalid for a Vector<short> source.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ReproSelectedScalarImmediateBound()
    {
        try
        {
            s_intResult = Sve2.MultiplyBySelectedScalarWideningEven(GetShortVector(2), GetShortVector(3), 8);
            throw new Exception("The invalid selected-scalar index was accepted.");
        }
        catch (ArgumentOutOfRangeException)
        {
        }
    }

    // SVE EXT encodes its immediate in bytes. Index 4 for Vector<int> is a
    // legal 16-byte offset even when Vector<T> is represented as 128 bits.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ReproExtractVectorImmediateBound()
    {
        s_intResult = Sve.ExtractVector(GetIntVector(1), GetIntVector(2), 4);
    }

    // With scalable Vector<T>, simdSize is SIZE_UNKNOWN. Importing this call
    // must use the instruction's 128-bit selected-scalar window for its bound.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ReproUnknownSizeFmaImmediateBound()
    {
        s_floatResult = Sve.FusedMultiplyAddBySelectedScalar(
            GetFloatVector(1.0f),
            GetFloatVector(2.0f),
            GetFloatVector(3.0f),
            3);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Vector<int> GetIntVector(int value) => new(value);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Vector<uint> GetUIntVector(uint value) => new(value);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Vector<short> GetShortVector(short value) => new(value);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Vector<float> GetFloatVector(float value) => new(value);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (Vector<int>, Vector<int>) GetTable() => (GetIntVector(11), GetIntVector(22));
}
