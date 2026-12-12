// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;

public static class FailingType<T>
{
    static FailingType()
    {
        throw new InvalidOperationException(
            "The static constructor failed.",
            new ArgumentException("Original inner exception."));
    }

    public static void Touch()
    {
    }
}
