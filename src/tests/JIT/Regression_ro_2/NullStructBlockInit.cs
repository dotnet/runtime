// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;
using Xunit;

public static class NullStructBlockInit
{
    private struct StructWithRefs
    {
        public object First;
        public object Second;
        public object Third;
    }

    private sealed class Holder
    {
        public StructWithRefs Field;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public static void TestEntryPoint(bool clearByRef)
    {
        if (clearByRef)
        {
            Assert.Throws<NullReferenceException>(() => ClearByRef(ref Unsafe.NullRef<StructWithRefs>()));
        }
        else
        {
            Assert.Throws<NullReferenceException>(() => ClearField(null));
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ClearByRef(ref StructWithRefs value) => value = default;

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void ClearField(Holder holder) => holder.Field = default;
}
