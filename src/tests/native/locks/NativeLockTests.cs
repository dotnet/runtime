// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using Xunit;

public class NativeLockTests
{
    [Fact]
    public static void InverseLockOwnership()
    {
        (int exitCode, string output, string error) = NativeTestProcess.Run("NativeLockTestsDriver");
        Console.Write(output);
        Console.Error.Write(error);
        Assert.Equal(0, exitCode);
    }
}
