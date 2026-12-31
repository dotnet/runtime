// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Net.Sockets;
using System.Runtime.InteropServices;

namespace System.Net
{
    internal static partial class SocketProtocolSupportPal
    {
        private const int DgramSocketType = 2;

        private static bool IsSupported(AddressFamily af)
        {
            if (af == AddressFamily.Unix && OperatingSystem.IsWasi())
            {
                return false;
            }
            IntPtr invalid = (IntPtr)(-1);
            IntPtr socket = invalid;
            try
            {
                Interop.Error result;
                // SAFETY: To be audited
                unsafe
                {
                    result = Interop.Sys.Socket((int)af, DgramSocketType, 0, &socket);
                }
                // we get EAFNOSUPPORT when family is not supported by Kernel, EPROTONOSUPPORT may come from policy enforcement like FreeBSD jail()
                return result != Interop.Error.EAFNOSUPPORT && result != Interop.Error.EPROTONOSUPPORT;
            }
            finally
            {
                if (socket != invalid)
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        Interop.Sys.Close(socket);
                    }
                }
            }
        }
    }
}
