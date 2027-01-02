// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

public static unsafe class VersionBubble
{
    public struct Local
    {
        public int Flag;
        public float Value;
    }

    public struct Wrapper
    {
        public External Inner;
    }

    public static int CallLocal(delegate* unmanaged[Swift]<Local, int> target, Local value) => target(value);
    public static int CallExternal(delegate* unmanaged[Swift]<External, int> target, External value) => target(value);
    public static int CallWrapper(delegate* unmanaged[Swift]<Wrapper, int> target, Wrapper value) => target(value);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvSwift)])]
    public static int CallbackLocal(Local value) => 1;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvSwift)])]
    public static int CallbackExternal(External value) => 2;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvSwift)])]
    public static int CallbackWrapper(Wrapper value) => 3;
}
