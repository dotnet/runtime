// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Internal.Cryptography;
using Internal.NativeCrypto;
using Microsoft.Win32.SafeHandles;

internal static partial class Interop
{
    internal static partial class NCrypt
    {
        /// <summary>
        ///     Generate a key from a secret agreement
        /// </summary>
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [LibraryImport(Interop.Libraries.NCrypt, StringMarshalling = StringMarshalling.Utf16)]
        private static unsafe partial ErrorCode NCryptDeriveKey(
            SafeNCryptSecretHandle hSharedSecret,
            string pwszKDF,
            ref NCryptBufferDesc pParameterList,
            [MarshalAs(UnmanagedType.LPArray)] byte[]? pbDerivedKey,
            int cbDerivedKey,
            out int pcbResult,
            SecretAgreementFlags dwFlags);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [LibraryImport(Interop.Libraries.NCrypt, StringMarshalling = StringMarshalling.Utf16)]
        private static unsafe partial ErrorCode NCryptDeriveKey(
            SafeNCryptSecretHandle hSharedSecret,
            string pwszKDF,
            IntPtr pParameterList,
            byte* pbDerivedKey,
            int cbDerivedKey,
            out int pcbResult,
            SecretAgreementFlags dwFlags);

        /// <summary>
        ///     Derive key material from a hash or HMAC KDF
        /// </summary>
        /// <returns></returns>
        private static byte[] DeriveKeyMaterial(
            SafeNCryptSecretHandle secretAgreement,
            string kdf,
            string hashAlgorithm,
            byte[]? hmacKey,
            byte[]? secretPrepend,
            byte[]? secretAppend,
            SecretAgreementFlags flags)
        {
            // First marshal the hash algoritm
            IntPtr hashAlgorithmString = IntPtr.Zero;

            try
            {
                hashAlgorithmString = Marshal.StringToCoTaskMemUni(hashAlgorithm);

                Span<NCryptBuffer> parameters = stackalloc NCryptBuffer[4];
                int parameterCount = 0;
                // We always need to marshal the hashing function
                NCryptBuffer hashAlgorithmBuffer = default;
                hashAlgorithmBuffer.cbBuffer = (hashAlgorithm.Length + 1) * sizeof(char);
                hashAlgorithmBuffer.BufferType = BufferType.KdfHashAlgorithm;
                hashAlgorithmBuffer.pvBuffer = hashAlgorithmString;

                parameters[parameterCount] = hashAlgorithmBuffer;
                parameterCount++;

                // SAFETY: To be audited
                unsafe
                {
                    fixed (byte* pHmacKey = hmacKey, pSecretPrepend = secretPrepend, pSecretAppend = secretAppend)
                    {
                        //
                        // Now marshal the other parameters
                        //

                        if (pHmacKey != null)
                        {
                            NCryptBuffer hmacKeyBuffer = default;
                            hmacKeyBuffer.cbBuffer = hmacKey!.Length;
                            hmacKeyBuffer.BufferType = BufferType.KdfHmacKey;
                            hmacKeyBuffer.pvBuffer = new IntPtr(pHmacKey);

                            parameters[parameterCount] = hmacKeyBuffer;
                            parameterCount++;
                        }

                        if (pSecretPrepend != null)
                        {
                            NCryptBuffer secretPrependBuffer = default;
                            secretPrependBuffer.cbBuffer = secretPrepend!.Length;
                            secretPrependBuffer.BufferType = BufferType.KdfSecretPrepend;
                            secretPrependBuffer.pvBuffer = new IntPtr(pSecretPrepend);

                            parameters[parameterCount] = secretPrependBuffer;
                            parameterCount++;
                        }

                        if (pSecretAppend != null)
                        {
                            NCryptBuffer secretAppendBuffer = default;
                            secretAppendBuffer.cbBuffer = secretAppend!.Length;
                            secretAppendBuffer.BufferType = BufferType.KdfSecretAppend;
                            secretAppendBuffer.pvBuffer = new IntPtr(pSecretAppend);

                            parameters[parameterCount] = secretAppendBuffer;
                            parameterCount++;
                        }

                        return DeriveKeyMaterial(
                            secretAgreement,
                            kdf,
                            parameters.Slice(0, parameterCount),
                            flags);
                    }
                }
            }
            finally
            {
                if (hashAlgorithmString != IntPtr.Zero)
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        Marshal.FreeCoTaskMem(hashAlgorithmString);
                    }
                }
            }
        }

        /// <summary>
        ///     Derive key material using a given KDF and secret agreement
        /// </summary>
        private static byte[] DeriveKeyMaterial(
            SafeNCryptSecretHandle secretAgreement,
            string kdf,
            ReadOnlySpan<NCryptBuffer> parameters,
            SecretAgreementFlags flags)
        {
            // SAFETY: To be audited
            unsafe
            {
                fixed (NCryptBuffer* pParameters = &MemoryMarshal.GetReference(parameters))
                {
                    NCryptBufferDesc parameterDesc = default;
                    parameterDesc.ulVersion = 0;
                    parameterDesc.cBuffers = parameters.Length;
                    parameterDesc.pBuffers = new IntPtr(pParameters);

                    // Figure out how big the key material is
                    ErrorCode error = NCryptDeriveKey(
                        secretAgreement,
                        kdf,
                        ref parameterDesc,
                        null,
                        0,
                        out int keySize,
                        flags);

                    if (error != ErrorCode.ERROR_SUCCESS && !error.IsBufferTooSmall())
                    {
                        throw error.ToCryptographicException();
                    }

                    // Allocate memory for the key material and generate it
                    byte[] keyMaterial = new byte[keySize];

                    error = NCryptDeriveKey(
                        secretAgreement,
                        kdf,
                        ref parameterDesc,
                        keyMaterial,
                        keyMaterial.Length,
                        out keySize,
                        flags);

                    if (error != ErrorCode.ERROR_SUCCESS)
                    {
                        throw error.ToCryptographicException();
                    }

                    // Just in case it shrank the answer once it had a buffer.
                    Array.Resize(ref keyMaterial, Math.Min(keySize, keyMaterial.Length));
                    return keyMaterial;
                }
            }
        }

        /// <summary>
        ///     Derive key material from a secret agreement using a hash KDF
        /// </summary>
        internal static byte[] DeriveKeyMaterialHash(
            SafeNCryptSecretHandle secretAgreement,
            string hashAlgorithm,
            byte[]? secretPrepend,
            byte[]? secretAppend,
            SecretAgreementFlags flags)
        {
            return DeriveKeyMaterial(
                secretAgreement,
                BCryptNative.KeyDerivationFunction.Hash,
                hashAlgorithm,
                null,
                secretPrepend,
                secretAppend,
                flags);
        }

        /// <summary>
        ///     Derive key material from a secret agreement using a HMAC KDF
        /// </summary>
        internal static byte[] DeriveKeyMaterialHmac(
            SafeNCryptSecretHandle secretAgreement,
            string hashAlgorithm,
            byte[]? hmacKey,
            byte[]? secretPrepend,
            byte[]? secretAppend,
            SecretAgreementFlags flags)
        {
            return DeriveKeyMaterial(
                secretAgreement,
                BCryptNative.KeyDerivationFunction.Hmac,
                hashAlgorithm,
                hmacKey,
                secretPrepend,
                secretAppend,
                flags);
        }

        /// <summary>
        ///     Derive key material from a secret agreement using the TLS KDF
        /// </summary>
        internal static byte[] DeriveKeyMaterialTls(
            SafeNCryptSecretHandle secretAgreement,
            byte[] label,
            byte[] seed,
            SecretAgreementFlags flags)
        {
            fixed (byte* pLabel = label, pSeed = seed)
            {
                NCryptBuffer labelBuffer = default;
                labelBuffer.cbBuffer = label.Length;
                labelBuffer.BufferType = BufferType.KdfTlsLabel;
                // SAFETY: To be audited
                unsafe
                {
                    labelBuffer.pvBuffer = new IntPtr(pLabel);
                }

                NCryptBuffer seedBuffer = default;
                seedBuffer.cbBuffer = seed.Length;
                seedBuffer.BufferType = BufferType.KdfTlsSeed;
                // SAFETY: To be audited
                unsafe
                {
                    seedBuffer.pvBuffer = new IntPtr(pSeed);
                }

                return DeriveKeyMaterial(
                    secretAgreement,
                    BCryptNative.KeyDerivationFunction.Tls,
                    [labelBuffer, seedBuffer],
                    flags);
            }
        }

        internal static byte[] DeriveKeyMaterialTruncate(
            SafeNCryptSecretHandle secretAgreement,
            SecretAgreementFlags flags)
        {
            if (!IsWindows10OrGreater())
            {
                throw new PlatformNotSupportedException();
            }

            byte[] result = DeriveKeyMaterial(
                secretAgreement,
                BCryptNative.KeyDerivationFunction.Raw,
                ReadOnlySpan<NCryptBuffer>.Empty,
                flags);

            // Win32 returns the result as little endian. So we need to flip it to big endian.
            Array.Reverse(result);
            return result;
        }

        private static bool IsWindows10OrGreater()
        {
#if NET
            return OperatingSystem.IsWindowsVersionAtLeast(10);
#elif NETSTANDARD
            return RuntimeInformation.IsOSPlatform(OSPlatform.Windows) && Environment.OSVersion.Version.Major >= 10;
#elif NETFRAMEWORK
            return Environment.OSVersion.Version.Major >= 10;
#else
#error Unhandled platform target
#endif
        }

        internal static bool TryDeriveKeyMaterialTruncate(
            SafeNCryptSecretHandle secretAgreement,
            SecretAgreementFlags flags,
            Span<byte> destination,
            out int bytesWritten)
        {
            ErrorCode error;
            int localWritten;

            // SAFETY: To be audited
            unsafe
            {
                fixed (byte* pDestination = destination)
                {
                    error = NCryptDeriveKey(
                        secretAgreement,
                        BCryptNative.KeyDerivationFunction.Raw,
                        IntPtr.Zero,
                        pDestination,
                        destination.Length,
                        out localWritten,
                        flags);
                }
            }

            switch (error)
            {
                case ErrorCode.ERROR_SUCCESS:
                    destination.Slice(0, localWritten).Reverse();
                    bytesWritten = localWritten;
                    return true;
                case ErrorCode c when c.IsBufferTooSmall():
                    destination.Clear();
                    bytesWritten = 0;
                    return false;
                default:
                    throw error.ToCryptographicException();
            }
        }
    }
}
