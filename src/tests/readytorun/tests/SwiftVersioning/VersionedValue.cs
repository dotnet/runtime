// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

[StructLayout(LayoutKind.Sequential)]
public unsafe struct VersionedValue
{
    // Swapping the fields preserves size, alignment, and HFA classification.
#if V2
    private float _value;
    private int _flag;
#else
    private int _flag;
    private float _value;
#endif

    public static int GetVersion()
    {
#if V2
        return 2;
#else
        return 1;
#endif
    }

    public static VersionedValue Create() => new() { _flag = 100, _value = 2.5f };

    public static delegate* unmanaged[Swift]<VersionedValue, int> GetCallback() => &Callback;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvSwift)])]
    private static int Callback(VersionedValue value) => value._flag + (int)(value._value * 10);
}
