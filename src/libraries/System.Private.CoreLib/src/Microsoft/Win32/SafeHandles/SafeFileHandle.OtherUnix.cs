// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

namespace Microsoft.Win32.SafeHandles
{
    public sealed partial class SafeFileHandle
    {
#pragma warning disable CA1822
        private bool IsMacOSFifo => false;
#pragma warning restore CA1822
    }
}
