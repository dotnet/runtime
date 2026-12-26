// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Internal.Cryptography;

using Microsoft.Win32.SafeHandles;

internal static partial class Interop
{
    internal static partial class BCrypt
    {
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [LibraryImport(Libraries.BCrypt)]
        private static unsafe partial NTSTATUS BCryptSignHash(
            SafeBCryptKeyHandle hKey,
            void* pPaddingInfo,
            byte* pbInput,
            int cbInput,
            byte* pbOutput,
            int cbOutput,
            out int pcbResult,
            BCryptSignVerifyFlags dwFlags);

        internal static NTSTATUS BCryptSignHashPkcs1(
            SafeBCryptKeyHandle key,
            ReadOnlySpan<byte> hash,
            Span<byte> destination,
            string hashAlgorithmName,
            out int bytesWritten)
        {
            // SAFETY: To be audited
            unsafe
            {
                fixed (char* pHashAlgorithmName = hashAlgorithmName)
                fixed (byte* pHash = &MemoryMarshal.GetReference(hash))
                fixed (byte* pDest = &Helpers.GetNonNullPinnableReference(destination))
                {
                    BCRYPT_PKCS1_PADDING_INFO paddingInfo = default;
                    paddingInfo.pszAlgId = (IntPtr)pHashAlgorithmName;

                    return BCryptSignHash(
                        key,
                        &paddingInfo,
                        pHash,
                        hash.Length,
                        pDest,
                        destination.Length,
                        out bytesWritten,
                        BCryptSignVerifyFlags.BCRYPT_PAD_PKCS1);
                }
            }
        }

        internal static NTSTATUS BCryptSignHashPss(
            SafeBCryptKeyHandle key,
            ReadOnlySpan<byte> hash,
            Span<byte> destination,
            string hashAlgorithmName,
            out int bytesWritten)
        {
            // SAFETY: To be audited
            unsafe
            {
                fixed (char* pHashAlgorithmName = hashAlgorithmName)
                fixed (byte* pHash = &MemoryMarshal.GetReference(hash))
                fixed (byte* pDest = &Helpers.GetNonNullPinnableReference(destination))
                {
                    BCRYPT_PSS_PADDING_INFO paddingInfo = default;
                    paddingInfo.pszAlgId = (IntPtr)pHashAlgorithmName;
                    paddingInfo.cbSalt = hash.Length;

                    return BCryptSignHash(
                        key,
                        &paddingInfo,
                        pHash,
                        hash.Length,
                        pDest,
                        destination.Length,
                        out bytesWritten,
                        BCryptSignVerifyFlags.BCRYPT_PAD_PSS);
                }
            }
        }

        internal static int BCryptSignHashPqcPure(
            SafeBCryptKeyHandle key,
            ReadOnlySpan<byte> data,
            ReadOnlySpan<byte> context,
            Span<byte> destination)
        {
            NTSTATUS status;
            int bytesWritten;

            // SAFETY: To be audited
            unsafe
            {
                fixed (byte* pData = &MemoryMarshal.GetReference(data))
                fixed (byte* pDest = &Helpers.GetNonNullPinnableReference(destination))
                fixed (byte* pContext = &MemoryMarshal.GetReference(context))
                {
                    BCRYPT_PQDSA_PADDING_INFO paddingInfo = default;
                    paddingInfo.pbCtx = (IntPtr)pContext;
                    paddingInfo.cbCtx = context.Length;

                    status = BCryptSignHash(
                        key,
                        &paddingInfo,
                        pData,
                        data.Length,
                        pDest,
                        destination.Length,
                        out bytesWritten,
                        BCryptSignVerifyFlags.BCRYPT_PAD_PQDSA);
                }
            }

            if (status != Interop.BCrypt.NTSTATUS.STATUS_SUCCESS)
            {
                throw Interop.BCrypt.CreateCryptographicException(status);
            }

            Debug.Assert(bytesWritten <= destination.Length);

            return bytesWritten;
        }

        internal static void BCryptSignHashPqcPreHash(
            SafeBCryptKeyHandle key,
            ReadOnlySpan<byte> hash,
            string hashAlgorithmIdentifier,
            ReadOnlySpan<byte> context,
            Span<byte> destination)
        {
            NTSTATUS status;
            int bytesWritten;

            // SAFETY: To be audited
            unsafe
            {
                fixed (byte* pHash = &MemoryMarshal.GetReference(hash))
                fixed (byte* pDest = &MemoryMarshal.GetReference(destination))
                fixed (byte* pContext = &MemoryMarshal.GetReference(context))
                fixed (char* pHashAlgorithmIdentifier = hashAlgorithmIdentifier)
                {
                    BCRYPT_PQDSA_PADDING_INFO paddingInfo = default;
                    paddingInfo.pbCtx = (IntPtr)pContext;
                    paddingInfo.cbCtx = context.Length;
                    paddingInfo.pszPreHashAlgId = (IntPtr)pHashAlgorithmIdentifier;

                    status = BCryptSignHash(
                        key,
                        &paddingInfo,
                        pHash,
                        hash.Length,
                        pDest,
                        destination.Length,
                        out bytesWritten,
                        BCryptSignVerifyFlags.BCRYPT_PAD_PQDSA);
                }
            }

            Debug.Assert(bytesWritten == destination.Length);

            if (status != BCrypt.NTSTATUS.STATUS_SUCCESS)
            {
                throw BCrypt.CreateCryptographicException(status);
            }
        }
    }
}
