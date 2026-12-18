// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

public static class ThrowGuard
{
    public static int Double(int value)
    {
        if (value < 0)
        {
            throw new System.ArgumentOutOfRangeException(nameof(value));
        }

        return value * 2;
    }
}
