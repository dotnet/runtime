// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;

public static class DefaultInterfaceInitializer
{
    [ModuleInitializer]
    public static void Initialize() => AppContext.SetSwitch("DefaultInterfaceLibrary.Initialized", true);
}

public interface IDefaultInterface<T>
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    bool IsInitialized() => AppContext.TryGetSwitch("DefaultInterfaceLibrary.Initialized", out bool initialized) && initialized;
}
