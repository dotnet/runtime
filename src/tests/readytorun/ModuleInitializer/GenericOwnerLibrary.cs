// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;

public static class GenericOwnerInitializer
{
    [ModuleInitializer]
    public static void Initialize() => AppContext.SetSwitch("GenericOwnerLibrary.Initialized", true);
}

public static class GenericOwnerLibrary<T>
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void Target() { }
}
