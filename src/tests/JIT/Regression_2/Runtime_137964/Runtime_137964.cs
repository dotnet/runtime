// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Numerics;
using System.Runtime.CompilerServices;
using Xunit;

public class Runtime_137964
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Vector3 VolatileLoad(ref Vector3 source)
    {
        // ARM64:      ldr {{d[0-9]+}}, [x0]
        // ARM64-NEXT: ldr {{w[0-9]+}}, [x0, #0x08]
        // ARM64-FULL-LINE: dmb ishld
        return Vector3VolatileHelpers.Load(ref source);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void VolatileStore(ref Vector3 destination, Vector3 value)
    {
        // ARM64-FULL-LINE: dmb ish
        // ARM64-NEXT: str {{d[0-9]+}}, [x0]
        // ARM64:      str {{w[0-9]+}}, [x0, #0x08]
        Vector3VolatileHelpers.Store(ref destination, value);
    }

    [Theory]
    [InlineData(0.0f, 0.0f, 0.0f)]
    [InlineData(1.25f, -2.5f, 3.75f)]
    public static void TestEntryPoint(float x, float y, float z)
    {
        Vector3 source = new Vector3(x, y, z);
        Assert.Equal(source, VolatileLoad(ref source));

        Vector3 destination = new Vector3(-1.0f);
        VolatileStore(ref destination, source);
        Assert.Equal(source, destination);
    }
}
