// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics.Arm;
using System.Runtime.Intrinsics.X86;

public static class McjInstructionSetsLib
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static bool Method1() => Avx2.IsSupported || Dp.IsSupported;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static bool Method2() => Avx2.IsSupported || Dp.IsSupported;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static bool Method3() => Avx2.IsSupported || Dp.IsSupported;
}
