// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.CompilerServices;

public class TestClass
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static string TargetMethod()
    {
        return "OLD STRING";
    }
}
