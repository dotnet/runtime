// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using Xunit;

namespace Runtime_137899;

public class Runtime_137899
{
    [ConditionalFact(typeof(Avx512F), nameof(Avx512F.IsSupported))]
    public static void TestEntryPoint()
    {
        Assert.Equal(Vector256.Create(-8), NotLower(Vector512.Create(1), Vector512.Create(2), Vector512.Create(4)));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Vector256<int> NotLower(Vector512<int> a, Vector512<int> b, Vector512<int> c)
    {
        const byte XorAll = 0x96;
        Vector256<int> result = ~Avx512F.TernaryLogic(a, b, c, XorAll).GetLower();
        Consume(result);
        return result;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Consume(Vector256<int> value) { }
}
