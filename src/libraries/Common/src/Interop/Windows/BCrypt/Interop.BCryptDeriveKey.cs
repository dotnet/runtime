// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.InteropServices;

using Microsoft.Win32.SafeHandles;

internal static partial class Interop
{
    internal static partial class BCrypt
    {
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [LibraryImport(Libraries.BCrypt, StringMarshalling = StringMarshalling.Utf16)]
        private static unsafe partial NTSTATUS BCryptDeriveKey(
            SafeBCryptSecretHandle hSharedSecret,
            string pwszKDF,
            ref readonly BCryptBufferDesc pParameterList,
            byte* pbDerivedKey,
            uint cbDerivedKey,
            out uint pcbResult,
            uint dwFlags);

        internal static void BCryptDeriveKey(
            SafeBCryptSecretHandle hSharedSecret,
            string pwszKDF,
            ref readonly BCryptBufferDesc parameterList,
            Span<byte> destination,
            out int written)
        {
            fixed (byte* pDestination = destination)
            {
                uint pcbResult;
                NTSTATUS status;
                // SAFETY: To be audited
                unsafe
                {
                    status = BCryptDeriveKey(
                        hSharedSecret,
                        pwszKDF,
                        in parameterList,
                        pDestination,
                        (uint)destination.Length,
                        out pcbResult,
                        0);
                }

                if (status != NTSTATUS.STATUS_SUCCESS)
                {
                    throw CreateCryptographicException(status);
                }

                written = checked((int)pcbResult);
            }
        }
    }
}
