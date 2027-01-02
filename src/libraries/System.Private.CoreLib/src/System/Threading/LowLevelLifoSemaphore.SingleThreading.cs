// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace System.Threading;

internal sealed partial class LowLevelLifoSemaphore
{
    private static bool WaitSlow(int timeoutMs, out int claimCapStep)
    {
        claimCapStep = 0;
        TimeoutHelper.WaitForTimeout(timeoutMs, default);
        return false;
    }
}
