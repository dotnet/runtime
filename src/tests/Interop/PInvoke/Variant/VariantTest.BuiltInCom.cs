// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.InteropServices;
using Xunit;
using static VariantNative;

#pragma warning disable CS0612, CS0618
public partial class Test_VariantTest
{
    [Fact]
    [PlatformSpecific(TestPlatforms.Windows)]
    [ActiveIssue("https://github.com/dotnet/runtime/issues/129581", TestRuntimes.Mono)]
    [Xunit.SkipOnCoreClrAttribute("Depends on marshalled calli", RuntimeTestModes.InterpreterActive)]
    public static int TestEntryPoint()
    {
        bool builtInComDisabled = !TestLibrary.PlatformDetection.IsBuiltInComEnabled;

        Console.WriteLine($"Built-in COM Disabled?: {builtInComDisabled}");
        try
        {
            if (builtInComDisabled)
            {
                TestBuiltInComDisabled();
            }
            else
            {
                TestByValue();
                TestByRef();
                TestOut();
                TestFieldByValue();
                TestFieldByRef();
                TestArray();
                TestBSTRWithTrailingByte();
            }
        }
        catch (Exception e)
        {
            Console.WriteLine($"Test failed: {e}");
            return 101;
        }
        return 100;
    }
}
