// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.CompilerServices;

namespace BlazorBasicTestApp.Pages;

public partial class Counter
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int CpuSamplingTarget(int value)
    {
        RunCpuSamplingScenarios(value);
        for (int i = 0; i < 100_000; i++)
        {
            value = unchecked((value * 31) + i);
        }
        return value;
    }

    static partial void RunCpuSamplingScenarios(int value);
}
