// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Xunit;
using static DisabledRuntimeMarshallingNative;
using TestLibrary;

namespace DisabledRuntimeMarshalling;

[ActiveIssue("https://github.com/dotnet/runtime/issues/91388", typeof(TestLibrary.PlatformDetection), nameof(TestLibrary.PlatformDetection.PlatformDoesNotSupportNativeTestAssets))]
[ActiveIssue("https://github.com/dotnet/runtime/issues/64127", TestRuntimes.Mono)]
public unsafe class PInvokes_AutoLayout
{
    public static bool IsCoreClrWasmWithRuntimeMarshallingEnabled =>
        PlatformDetection.IsCoreCLR && PlatformDetection.IsWasm
        && !typeof(DisabledRuntimeMarshallingNative).Assembly.IsDefined(typeof(DisableRuntimeMarshallingAttribute), false);

    [Fact]
    public static void AutoLayoutStruct()
    {
        Assert.Throws<MarshalDirectiveException>(() => DisabledRuntimeMarshallingNative.CallWithAutoLayoutStruct(new AutoLayoutStruct()));
    }

    [Fact]
    [ActiveIssue("https://github.com/dotnet/runtime/issues/131811", typeof(PInvokes_AutoLayout), nameof(IsCoreClrWasmWithRuntimeMarshallingEnabled))]
    public static void StructWithAutoLayoutField()
    {
        AssertThrowsMarshalDirectiveOrTypeLoad(() => DisabledRuntimeMarshallingNative.CallWithAutoLayoutStruct(new SequentialWithAutoLayoutField()));
    }

    [Fact]
    [ActiveIssue("https://github.com/dotnet/runtime/issues/131811", typeof(PInvokes_AutoLayout), nameof(IsCoreClrWasmWithRuntimeMarshallingEnabled))]
    public static void StructWithNestedAutoLayoutField()
    {
        AssertThrowsMarshalDirectiveOrTypeLoad(() => DisabledRuntimeMarshallingNative.CallWithAutoLayoutStruct(new SequentialWithAutoLayoutNestedField()));
    }

    private static void AssertThrowsMarshalDirectiveOrTypeLoad(Action testCode)
    {
        try
        {
             testCode();
             return;
        }
        catch (Exception ex) when (ex is MarshalDirectiveException or TypeLoadException)
        {
            return;
        }
        catch (Exception ex)
        {
            Assert.Fail($"Expected either a MarshalDirectiveException or a TypeLoadException, but received a '{ex.GetType().FullName}' exception: '{ex.ToString()}'");
        }
        Assert.Fail($"Expected either a MarshalDirectiveException or a TypeLoadException, but received no exception.");
    }
}
