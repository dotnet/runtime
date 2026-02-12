// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Numerics;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
using Xunit;

public class ConstanVectors
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    [Fact]
    public static int TestConstanVectors()
    {
        bool fail = false;

        if (Sve.IsSupported)
        {
            var r1 = SaturatingDecrementByActiveElementCountConst();
            Console.WriteLine(r1);
            if (r1 != 18446744073709551615)
            {
                fail = true;
            }

            Vector<float> broadcastResult = DivideByBroadcastConstant();
            Vector<float> sequenceResult = DivideBySequenceConstant();
            Vector<int> associativeSequenceResult = AddSequenceAndBroadcastConstants(Vector<int>.One);

            if (!ReinterpretBroadcastConstant() || !ShiftReinterpretedBroadcastConstant() ||
                !ReinterpretBroadcastConstantWithNarrowerElements())
            {
                fail = true;
            }

            if (!Vector.EqualsAll(AddThreeOnes<byte>(), new Vector<byte>(3)) ||
                !Vector.EqualsAll(AddThreeOnes<ushort>(), new Vector<ushort>(3)) ||
                !Vector.EqualsAll(AddThreeOnes<int>(), new Vector<int>(3)) ||
                !Vector.EqualsAll(AddThreeOnes<ulong>(), new Vector<ulong>(3)))
            {
                fail = true;
            }

            for (int i = 0; i < Vector<float>.Count; i++)
            {
                if ((broadcastResult[i] != 3.0f) || (sequenceResult[i] != (64.0f / (i + 1))))
                {
                    fail = true;
                }
            }

            for (int i = 0; i < Vector<int>.Count; i++)
            {
                if (associativeSequenceResult[i] != (i + 2))
                {
                    fail = true;
                }
            }
        }

        if (fail)
        {
            return 101;
        }
        return 100;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static ulong SaturatingDecrementByActiveElementCountConst()
    {
        var vr5 = Vector128.CreateScalar(14610804860246336108UL).AsVector();
        return Sve.SaturatingDecrementByActiveElementCount(0UL, vr5);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static Vector<float> DivideByBroadcastConstant()
    {
        return Vector.Create(6.0f) / Vector.Create(2.0f);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static Vector<float> DivideBySequenceConstant()
    {
        return Vector.Create(64.0f) / Vector.CreateSequence(1.0f, 1.0f);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static Vector<T> AddThreeOnes<T>() where T : struct
    {
        return (Vector<T>.One + Vector<T>.One) + Vector<T>.One;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static Vector<int> AddSequenceAndBroadcastConstants(Vector<int> value)
    {
        return (value + Vector<int>.Indices) + Vector<int>.One;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static bool ReinterpretBroadcastConstant()
    {
        return ((Vector<uint>)new Vector<int>(3))[0] == 3;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static bool ShiftReinterpretedBroadcastConstant()
    {
        return (((Vector<uint>)new Vector<int>(3)) >>> 1)[0] == 1;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static bool ReinterpretBroadcastConstantWithNarrowerElements()
    {
        Vector<byte> result = (Vector<byte>)new Vector<int>(3);
        return (result[0] == 3) && (result[1] == 0) && (result[4] == 3);
    }
}
