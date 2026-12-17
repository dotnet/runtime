// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using Xunit;

public class ReadyToRunDetection
{
    [Theory]
    [InlineData(null, null, false)]
    [InlineData("1", null, false)]
    [InlineData("0", null, true)]
    [InlineData(null, "0", true)]
    [InlineData("1", "0", false)]
    public static void DetectsExplicitReadyToRunOptOut(string? dotnet, string? comPlus, bool disabled)
    {
        foreach (string setting in new[] { "GCStress", "JitStress", "JitStressRegs", "JITMinOpts", "TailcallStress", "HeapVerify" })
        {
            Environment.SetEnvironmentVariable($"DOTNET_{setting}", null);
            Environment.SetEnvironmentVariable($"COMPlus_{setting}", null);
        }

        Environment.SetEnvironmentVariable("DOTNET_ReadyToRun", dotnet);
        Environment.SetEnvironmentVariable("COMPlus_ReadyToRun", comPlus);

        Assert.Equal(disabled, TestLibrary.CoreClrConfigurationDetection.IsDisableR2R);
        Assert.Equal(disabled, TestLibrary.CoreClrConfigurationDetection.IsStressTest);
    }
}
