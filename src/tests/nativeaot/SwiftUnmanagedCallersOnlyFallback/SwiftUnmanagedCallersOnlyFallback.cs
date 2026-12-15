// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

// A Swift UnmanagedCallersOnly method whose signature can't be lowered gets a
// fallback body that only throws. Compiling that fallback body must not try to
// lower the Swift signature again, or the compiler crashes.
internal unsafe class Program
{
    private static nint s_callback;

    [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvSwift) })]
    private static void TakesVector4(Vector4 value)
    {
    }

    private static int Main()
    {
        delegate* unmanaged[Swift]<Vector4, void> callback = &TakesVector4;
        s_callback = (nint)callback;
        return s_callback != 0 ? 100 : 1;
    }
}
