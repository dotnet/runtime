// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

public static class McjLoadContextLib
{
    private static int s_initializerThreadId;

    [ModuleInitializer]
    internal static void Initialize()
    {
        s_initializerThreadId = Environment.CurrentManagedThreadId;
        Register();
    }

    // SortedSet<T> is in an assembly that the load context has to resolve
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int Register() => new SortedSet<int> { 1, 2, 3 }.Count;

    public static int GetInitializerThreadId() => s_initializerThreadId;
}
