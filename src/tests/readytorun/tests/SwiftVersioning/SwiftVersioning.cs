// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using Xunit;

public static unsafe class SwiftVersioning
{
    [Fact]
    public static void CallSwiftCallbackAfterDependencyUpgrade()
    {
        Assert.Equal(2, VersionedValue.GetVersion());
        Assert.Equal(125, VersionedCaller.Call(VersionedValue.GetCallback(), VersionedValue.Create()));
    }
}
