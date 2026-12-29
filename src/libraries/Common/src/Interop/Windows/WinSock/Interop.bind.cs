// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Net.Sockets;
using System.Runtime.InteropServices;

internal static partial class Interop
{
    internal static partial class Winsock
    {
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [LibraryImport(Interop.Libraries.Ws2_32, SetLastError = true)]
        private static unsafe partial SocketError bind(
            SafeSocketHandle socketHandle,
            ReadOnlySpan<byte> socketAddress,
            int socketAddressSize);

        internal static SocketError bind(
            SafeSocketHandle socketHandle,
            ReadOnlySpan<byte> socketAddress)
        {
            // SAFETY: To be audited
            unsafe
            {
                return bind(socketHandle, socketAddress, socketAddress.Length);
            }
        }
    }
}
