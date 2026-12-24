// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Internal.Cryptography;
using Microsoft.Win32.SafeHandles;

using BCryptAlgPseudoHandle = Interop.BCrypt.BCryptAlgPseudoHandle;
using BCryptBuffer = Interop.BCrypt.BCryptBuffer;
using BCryptBufferDesc = Interop.BCrypt.BCryptBufferDesc;
using BCryptOpenAlgorithmProviderFlags = Interop.BCrypt.BCryptOpenAlgorithmProviderFlags;
using BCRYPT_KEY_DATA_BLOB_HEADER = Interop.BCrypt.BCRYPT_KEY_DATA_BLOB_HEADER;
using CngBufferDescriptors = Interop.BCrypt.CngBufferDescriptors;
using NTSTATUS = Interop.BCrypt.NTSTATUS;

namespace System.Security.Cryptography
{
    public static partial class HKDF
    {
        private static readonly int s_maxCngKeyLengthInBytes = GetMaxCngKeyLengthInBytes();
        private const string BCRYPT_HKDF_SALT_AND_FINALIZE = "HkdfSaltAndFinalize";
        private const string BCRYPT_HKDF_PRK_AND_FINALIZE = "HkdfPrkAndFinalize";
        private const string BCRYPT_HKDF_HASH_ALGORITHM = "HkdfHashAlgorithm";

        private static bool IsCngSupported => s_maxCngKeyLengthInBytes >= 0;

        private static void ExtractCore(
            HashAlgorithmName hashAlgorithmName,
            ReadOnlySpan<byte> ikm,
            ReadOnlySpan<byte> salt,
            Span<byte> prk)
        {
            // Windows does not clearly have a way to perform just the Extract step from HKDF. We'll use managed for now.
            HKDFManagedImplementation.Extract(hashAlgorithmName, ikm, salt, prk);
        }

        private static void Expand(
            HashAlgorithmName hashAlgorithmName,
            int hashLength,
            ReadOnlySpan<byte> prk,
            Span<byte> output,
            ReadOnlySpan<byte> info)
        {
            if (IsCngSupported && !IsAlgorithmRequiringManagedFallback(hashAlgorithmName))
            {
                CngDeriveKey(
                    hashAlgorithmName,
                    prk,
                    info,
                    salt: default,
                    output,
                    secretIsIkm: false);
            }
            else
            {
                HKDFManagedImplementation.Expand(hashAlgorithmName, hashLength, prk, output, info);
            }
        }

        private static void DeriveKeyCore(
            HashAlgorithmName hashAlgorithmName,
            int hashLength,
            ReadOnlySpan<byte> ikm,
            Span<byte> output,
            ReadOnlySpan<byte> salt,
            ReadOnlySpan<byte> info)
        {
            if (IsCngSupported && !IsAlgorithmRequiringManagedFallback(hashAlgorithmName))
            {
                CngDeriveKey(
                    hashAlgorithmName,
                    ikm,
                    info,
                    salt,
                    output,
                    secretIsIkm: true);
            }
            else
            {
                HKDFManagedImplementation.DeriveKey(hashAlgorithmName, hashLength, ikm, output, salt, info);
            }
        }

        private static bool IsAlgorithmRequiringManagedFallback(HashAlgorithmName hashAlgorithmName)
        {
            return hashAlgorithmName == HashAlgorithmName.MD5;
        }

        private static void ThrowIfAlgorithmNotSupported(HashAlgorithmName hashAlgorithmName)
        {
            if ((hashAlgorithmName == HashAlgorithmName.SHA3_256 && !SHA3_256.IsSupported) ||
                (hashAlgorithmName == HashAlgorithmName.SHA3_384 && !SHA3_384.IsSupported) ||
                (hashAlgorithmName == HashAlgorithmName.SHA3_512 && !SHA3_512.IsSupported))
            {
                throw new PlatformNotSupportedException();
            }
        }

        private static int GetMaxCngKeyLengthInBytes()
        {
            SafeBCryptAlgorithmHandle handle;
            NTSTATUS status;
            // SAFETY: To be audited
            unsafe
            {
                status = Interop.BCrypt.BCryptOpenAlgorithmProvider(
                    out handle,
                    Internal.NativeCrypto.BCryptNative.AlgorithmName.HKDF,
                    null,
                    BCryptOpenAlgorithmProviderFlags.None);
            }

            using (handle)
            {
                if (status != NTSTATUS.STATUS_SUCCESS)
                {
                    // HKDF was added in Windows 10 1803.
                    Debug.Assert(!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17134));
                    return -1;
                }

                Interop.BCrypt.BCRYPT_KEY_LENGTHS_STRUCT keyLengths = default;
                int bytesWritten;
                int keyLengthsSize;

                // SAFETY: To be audited
                unsafe
                {
                    keyLengthsSize = sizeof(Interop.BCrypt.BCRYPT_KEY_LENGTHS_STRUCT);
                    status = Interop.BCrypt.BCryptGetProperty(
                        handle,
                        Interop.BCrypt.BCryptPropertyStrings.BCRYPT_KEY_LENGTHS,
                        &keyLengths,
                        keyLengthsSize,
                        out bytesWritten,
                        dwFlags: 0);
                }

                if (status != NTSTATUS.STATUS_SUCCESS || bytesWritten != keyLengthsSize)
                {
                    // We couldn't figure out the length but the algorithm handle opened successfully. Treat the
                    // max length as unknown and let the actual HKDF operation handle it.
                    return int.MaxValue;
                }

                return (int)(keyLengths.dwMaxLength / 8);
            }
        }

        private static void CngDeriveKey(
            HashAlgorithmName hashAlgorithmName,
            ReadOnlySpan<byte> secret,
            ReadOnlySpan<byte> info,
            ReadOnlySpan<byte> salt,
            Span<byte> destination,
            bool secretIsIkm)
        {
            Debug.Assert(Interop.BCrypt.PseudoHandlesSupported);
            Debug.Assert(hashAlgorithmName.Name is not null);

            ThrowIfAlgorithmNotSupported(hashAlgorithmName);

            Debug.Assert(IsCngSupported);

            if (secret.Length > s_maxCngKeyLengthInBytes)
            {
                string message = secretIsIkm ?
                    SR.Cryptography_HkdfIkmTooLong :
                    SR.Cryptography_HkdfPrkTooLong;

                throw new CryptographicException(SR.Format(message, s_maxCngKeyLengthInBytes));
            }

            byte[]? rented;
            ReadOnlySpan<byte> infoBlob;

            if (destination.Overlaps(info))
            {
                rented = CryptoPool.Rent(info.Length);
                info.CopyTo(rented);
                infoBlob = rented.AsSpan(0, info.Length);
            }
            else
            {
                rented = null;
                infoBlob = info;
            }

            SafeBCryptKeyHandle? keyHandle = null;
            NTSTATUS status;

            try
            {
                fixed (byte* pSecret = &Helpers.GetNonNullPinnableReference(secret))
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        status = Interop.BCrypt.BCryptGenerateSymmetricKey(
                            (nuint)BCryptAlgPseudoHandle.BCRYPT_HKDF_ALG_HANDLE,
                            out keyHandle,
                            pbKeyObject: IntPtr.Zero,
                            cbKeyObject: 0,
                            pSecret,
                            secret.Length,
                            dwFlags: 0);
                    }

                    if (status != NTSTATUS.STATUS_SUCCESS)
                    {
                        throw Interop.BCrypt.CreateCryptographicException(status);
                    }

                    Interop.BCrypt.BCryptSetSZProperty(keyHandle, BCRYPT_HKDF_HASH_ALGORITHM, hashAlgorithmName.Name);

                    if (secretIsIkm)
                    {
                        fixed (byte* pSalt = &Helpers.GetNonNullPinnableReference(salt))
                        {
                            // SAFETY: To be audited
                            unsafe
                            {
                                status = Interop.BCrypt.BCryptSetProperty(
                                    keyHandle,
                                    BCRYPT_HKDF_SALT_AND_FINALIZE,
                                    pSalt,
                                    (uint)salt.Length,
                                    dwFlags: 0);
                            }
                        }
                    }
                    else
                    {
                        Debug.Assert(salt.IsEmpty);
                        // SAFETY: To be audited
                        unsafe
                        {
                            status = Interop.BCrypt.BCryptSetProperty(
                                keyHandle,
                                BCRYPT_HKDF_PRK_AND_FINALIZE,
                                null,
                                0U,
                                dwFlags: 0);
                        }
                    }

                    if (status != NTSTATUS.STATUS_SUCCESS)
                    {
                        throw Interop.BCrypt.CreateCryptographicException(status);
                    }
                }

                fixed (byte* pDestination = destination)
                fixed (byte* pInfoBlob = &Helpers.GetNonNullPinnableReference(infoBlob))
                {
                    BCryptBuffer infoBuffer = default;
                    infoBuffer.cbBuffer = infoBlob.Length;
                    infoBuffer.BufferType = CngBufferDescriptors.KDF_HKDF_INFO;
                    infoBuffer.pvBuffer = (IntPtr)pInfoBlob;

                    BCryptBufferDesc bufferDesc = default;
                    bufferDesc.ulVersion = Interop.BCrypt.BCRYPTBUFFER_VERSION;
                    bufferDesc.cBuffers = 1;
                    bufferDesc.pBuffers = (IntPtr)(&infoBuffer);

                    uint resultLength;
                    // SAFETY: To be audited
                    unsafe
                    {
                        status = Interop.BCrypt.BCryptKeyDerivation(
                            keyHandle,
                            &bufferDesc,
                            pDestination,
                            destination.Length,
                            out resultLength,
                            dwFlags: 0);
                    }

                    if (status != NTSTATUS.STATUS_SUCCESS)
                    {
                        throw Interop.BCrypt.CreateCryptographicException(status);
                    }

                    if (destination.Length != resultLength)
                    {
                        Debug.Fail("HKDF resultLength != destination.Length");
                        throw new CryptographicException();
                    }
                }
            }
            finally
            {
                if (rented is not null)
                {
                    CryptoPool.Return(rented, clearSize: 0); // Info is not considered secret.
                }

                keyHandle?.Dispose();
            }
        }
    }
}
