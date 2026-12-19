// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

public interface IAuxiliaryRuntimeFunctionsProfile
{
    void ProfileOnly();
}

public static class AuxiliaryRuntimeFunctionsSmallRanges
{
    public static int First(int value) => value + 1;
    public static int Second(int value) => value + 2;
    public static int Third(int value) => value + 3;
}
