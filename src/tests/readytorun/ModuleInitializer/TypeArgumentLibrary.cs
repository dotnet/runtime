// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;

public sealed class TypeArgument
{
    [ModuleInitializer]
    public static void Initialize()
    {
        ((Action)AppContext.GetData("TypeArgumentLibrary.Capture"))();
        throw new InvalidOperationException("TypeArgumentLibrary failed");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void Touch() { }
}
