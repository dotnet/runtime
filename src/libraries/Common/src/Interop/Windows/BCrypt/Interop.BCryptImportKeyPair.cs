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
        private static unsafe partial NTSTATUS BCryptImportKeyPair(
            SafeBCryptAlgorithmHandle hAlgorithm,
            IntPtr hImportKey,
            string pszBlobType,
            out SafeBCryptKeyHandle phKey,
            byte* pbInput,
            int cbInput,
            uint dwFlags);

        internal static SafeBCryptKeyHandle BCryptImportKeyPair(
            SafeBCryptAlgorithmHandle algorithm,
            string blobType,
            ReadOnlySpan<byte> keyBlob,
            BCryptImportKeyPairFlags flags = BCryptImportKeyPairFlags.None)
        {
            NTSTATUS status;
            SafeBCryptKeyHandle key;

            fixed (byte* pBlob = keyBlob)
            {
                // SAFETY: To be audited
                unsafe
                {
                    status = BCryptImportKeyPair(
                        algorithm,
                        IntPtr.Zero,
                        blobType,
                        out key,
                        pBlob,
                        keyBlob.Length,
                        (uint)flags);
                }
            }

            if (status != NTSTATUS.STATUS_SUCCESS)
            {
                key.Dispose();
                throw CreateCryptographicException(status);
            }

            return key;
        }

        [Flags]
        internal enum BCryptImportKeyPairFlags : uint
        {
            None = 0x00000000,
            BCRYPT_NO_KEY_VALIDATION = 0x00000008,
        }
    }
}
