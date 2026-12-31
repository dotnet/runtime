// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace System.IO.Pipes.Tests
{
    /// <summary>
    /// The class contains interop declarations and helpers methods for them.
    /// </summary>
    internal static partial class InteropTest
    {
        [DllImport("libc", SetLastError = true)]
        private static extern unsafe int gethostname(byte* name, int len);

        internal static bool TryGetHostName(out string hostName)
        {
            const int HOST_NAME_MAX = 255; // man gethostname
            const int ArrLength = HOST_NAME_MAX + 1;

            byte* name = stackalloc byte[ArrLength];
            int result;
            // SAFETY: To be audited
            unsafe
            {
                result = gethostname(name, ArrLength);
            }

            if (result == 0)
            {
                // SAFETY: To be audited
                unsafe
                {
                    hostName = Marshal.PtrToStringUTF8((IntPtr)name);
                }
                return true;
            }

            hostName = "";
            return false;
        }

        // @todo: These are called by some Windows-specific tests. Those tests should really be split out into
        // partial classes and included only in Windows builds.
        internal static bool CancelIoEx(SafeHandle handle) { throw new Exception("Should not call on Unix."); }
        internal static bool TryGetImpersonationUserName(SafePipeHandle handle, out string impersonationUserName) { throw new Exception("Should not call on Unix."); }
        internal static bool TryGetNumberOfServerInstances(SafePipeHandle handle, out uint numberOfServerInstances) { throw new Exception("Should not call on Unix."); }
    }
}
