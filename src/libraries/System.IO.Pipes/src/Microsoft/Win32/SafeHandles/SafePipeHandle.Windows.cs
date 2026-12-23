// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.InteropServices;
using System.Security;

namespace Microsoft.Win32.SafeHandles
{
    public sealed partial class SafePipeHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        private const int DefaultInvalidHandle = 0;

        protected override bool ReleaseHandle()
        {
            // SAFETY: To be audited
            unsafe
            {
                return Interop.Kernel32.CloseHandle(handle);
            }
        }
    }
}
