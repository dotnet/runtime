// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

internal static partial class Interop
{
    internal static partial class Crypto
    {
        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_EvpPkeyCreate")]
        internal static unsafe partial SafeEvpPKeyHandle EvpPkeyCreate();

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_EvpPkeyDestroy")]
        internal static unsafe partial void EvpPkeyDestroy(IntPtr pkey);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_EvpPKeyBits")]
        internal static unsafe partial int EvpPKeyBits(SafeEvpPKeyHandle pkey);

        internal static int GetEvpPKeySizeBytes(SafeEvpPKeyHandle pkey)
        {
            // EVP_PKEY_size returns the maximum suitable size for the output buffers for almost all operations that can be done with the key.
            // For most of the OpenSSL 'default' provider keys it will return the same size as this method,
            // but other providers such as 'tpm2' it may return larger size.
            // Instead we will round up EVP_PKEY_bits result.
            int keySizeBits;
            // SAFETY: To be audited
            unsafe
            {
                keySizeBits = Interop.Crypto.EvpPKeyBits(pkey);
            }

            if (keySizeBits <= 0)
            {
                Debug.Fail($"EVP_PKEY_bits returned non-positive value: {keySizeBits}");
                throw new CryptographicException();
            }

            return (keySizeBits + 7) / 8;
        }

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_UpRefEvpPkey")]
        internal static unsafe partial int UpRefEvpPkey(SafeEvpPKeyHandle handle);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_EvpPKeyType")]
        internal static unsafe partial EvpAlgorithmId EvpPKeyType(SafeEvpPKeyHandle handle);

        [LibraryImport(Libraries.CryptoNative, EntryPoint = "CryptoNative_EvpPKeyFamily")]
        internal static unsafe partial EvpAlgorithmFamilyId EvpPKeyFamily(SafeEvpPKeyHandle handle);

        [LibraryImport(Libraries.CryptoNative)]
        private static unsafe partial SafeEvpPKeyHandle CryptoNative_DecodeSubjectPublicKeyInfo(
            byte* buf,
            int len,
            int algId);

        [LibraryImport(Libraries.CryptoNative)]
        private static unsafe partial SafeEvpPKeyHandle CryptoNative_DecodePkcs8PrivateKey(
            byte* buf,
            int len,
            int algId);

        internal static SafeEvpPKeyHandle DecodeSubjectPublicKeyInfo(
            ReadOnlySpan<byte> source,
            EvpAlgorithmId algorithmId)
        {
            SafeEvpPKeyHandle handle;

            fixed (byte* sourcePtr = source)
            {
                // SAFETY: To be audited
                unsafe
                {
                    handle = CryptoNative_DecodeSubjectPublicKeyInfo(
                        sourcePtr,
                        source.Length,
                        (int)algorithmId);
                }
            }

            if (handle.IsInvalid)
            {
                handle.Dispose();
                throw CreateOpenSslCryptographicException();
            }

            return handle;
        }

        internal static SafeEvpPKeyHandle DecodePkcs8PrivateKey(
            ReadOnlySpan<byte> source,
            EvpAlgorithmId algorithmId)
        {
            SafeEvpPKeyHandle handle;

            fixed (byte* sourcePtr = source)
            {
                // SAFETY: To be audited
                unsafe
                {
                    handle = CryptoNative_DecodePkcs8PrivateKey(
                        sourcePtr,
                        source.Length,
                        (int)algorithmId);
                }
            }

            if (handle.IsInvalid)
            {
                handle.Dispose();
                throw CreateOpenSslCryptographicException();
            }

            return handle;
        }

        [LibraryImport(Libraries.CryptoNative)]
        private static unsafe partial int CryptoNative_GetPkcs8PrivateKeySize(IntPtr pkey, out int p8size);

        private static int GetPkcs8PrivateKeySize(IntPtr pkey)
        {
            const int Success = 1;
            const int Error = -1;
            const int MissingPrivateKey = -2;

            int p8size;
            int ret;
            // SAFETY: To be audited
            unsafe
            {
                ret = CryptoNative_GetPkcs8PrivateKeySize(pkey, out p8size);
            }

            switch (ret)
            {
                case Success:
                    return p8size;
                case Error:
                    throw CreateOpenSslCryptographicException();
                case MissingPrivateKey:
                    throw new CryptographicException(SR.Cryptography_CSP_NoPrivateKey);
                default:
                    Debug.Fail($"Unexpected return '{ret}' value from {nameof(CryptoNative_GetPkcs8PrivateKeySize)}.");
                    throw new CryptographicException();
            }
        }

        [LibraryImport(Libraries.CryptoNative)]
        private static unsafe partial int CryptoNative_EncodePkcs8PrivateKey(IntPtr pkey, byte* buf);

        internal static ArraySegment<byte> RentEncodePkcs8PrivateKey(SafeEvpPKeyHandle pkey)
        {
            bool addedRef = false;

            try
            {
                pkey.DangerousAddRef(ref addedRef);
                IntPtr handle = pkey.DangerousGetHandle();

                int size = GetPkcs8PrivateKeySize(handle);
                byte[] rented = CryptoPool.Rent(size);
                int written;

                // SAFETY: To be audited
                unsafe
                {
                    fixed (byte* buf = rented)
                    {
                        written = CryptoNative_EncodePkcs8PrivateKey(handle, buf);
                    }
                }

                Debug.Assert(written == size);
                return new ArraySegment<byte>(rented, 0, written);
            }
            finally
            {
                if (addedRef)
                {
                    pkey.DangerousRelease();
                }
            }
        }

        [LibraryImport(Libraries.CryptoNative)]
        private static unsafe partial int CryptoNative_GetSubjectPublicKeyInfoSize(IntPtr pkey);

        private static int GetSubjectPublicKeyInfoSize(IntPtr pkey)
        {
            int ret;
            // SAFETY: To be audited
            unsafe
            {
                ret = CryptoNative_GetSubjectPublicKeyInfoSize(pkey);
            }

            if (ret < 0)
            {
                throw CreateOpenSslCryptographicException();
            }

            return ret;
        }

        [LibraryImport(Libraries.CryptoNative)]
        private static unsafe partial int CryptoNative_EncodeSubjectPublicKeyInfo(IntPtr pkey, byte* buf);

        internal static ArraySegment<byte> RentEncodeSubjectPublicKeyInfo(SafeEvpPKeyHandle pkey)
        {
            bool addedRef = false;

            try
            {
                pkey.DangerousAddRef(ref addedRef);
                IntPtr handle = pkey.DangerousGetHandle();

                int size = GetSubjectPublicKeyInfoSize(handle);
                byte[] rented = CryptoPool.Rent(size);
                int written;

                // SAFETY: To be audited
                unsafe
                {
                    fixed (byte* buf = rented)
                    {
                        written = CryptoNative_EncodeSubjectPublicKeyInfo(handle, buf);
                    }
                }

                Debug.Assert(written == size);
                return new ArraySegment<byte>(rented, 0, written);
            }
            finally
            {
                if (addedRef)
                {
                    pkey.DangerousRelease();
                }
            }
        }

        [LibraryImport(Libraries.CryptoNative, StringMarshalling = StringMarshalling.Utf8)]
        private static unsafe partial SafeEvpPKeyHandle CryptoNative_LoadPrivateKeyFromEngine(
            string engineName,
            string keyName,
            [MarshalAs(UnmanagedType.Bool)] out bool haveEngine);

        internal static SafeEvpPKeyHandle LoadPrivateKeyFromEngine(
            string engineName,
            string keyName)
        {
            Debug.Assert(engineName is not null);
            Debug.Assert(keyName is not null);

            bool haveEngine;
            SafeEvpPKeyHandle pkey;
            // SAFETY: To be audited
            unsafe
            {
                pkey = CryptoNative_LoadPrivateKeyFromEngine(engineName, keyName, out haveEngine);
            }

            if (!haveEngine)
            {
                pkey.Dispose();
                throw new CryptographicException(SR.Cryptography_EnginesNotSupported);
            }

            if (pkey.IsInvalid)
            {
                pkey.Dispose();
                throw CreateOpenSslCryptographicException();
            }

            return pkey;
        }

        [LibraryImport(Libraries.CryptoNative, StringMarshalling = StringMarshalling.Utf8)]
        private static unsafe partial SafeEvpPKeyHandle CryptoNative_LoadPublicKeyFromEngine(
            string engineName,
            string keyName,
            [MarshalAs(UnmanagedType.Bool)] out bool haveEngine);

        internal static SafeEvpPKeyHandle LoadPublicKeyFromEngine(
            string engineName,
            string keyName)
        {
            Debug.Assert(engineName is not null);
            Debug.Assert(keyName is not null);

            bool haveEngine;
            SafeEvpPKeyHandle pkey;
            // SAFETY: To be audited
            unsafe
            {
                pkey = CryptoNative_LoadPublicKeyFromEngine(engineName, keyName, out haveEngine);
            }

            if (!haveEngine)
            {
                pkey.Dispose();
                throw new CryptographicException(SR.Cryptography_EnginesNotSupported);
            }

            if (pkey.IsInvalid)
            {
                pkey.Dispose();
                throw CreateOpenSslCryptographicException();
            }

            return pkey;
        }

        [LibraryImport(Libraries.CryptoNative, StringMarshalling = StringMarshalling.Utf8)]
        private static unsafe partial IntPtr CryptoNative_LoadKeyFromProvider(
            [MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.LPUTF8Str, SizeParamIndex = 1)]
            string[] providerNames,
            int providerNameCount,
            string keyUri,
            string? propertyQuery,
            ref IntPtr extraHandle,
            [MarshalAs(UnmanagedType.Bool)] out bool haveProvider);

        internal static SafeEvpPKeyHandle LoadKeyFromProvider(
            string[] providerNames,
            string keyUri,
            string? propertyQuery,
            ref IntPtr extraHandle)
        {
            IntPtr evpPKeyHandle = IntPtr.Zero;

            try
            {
                bool haveProvider;
                // SAFETY: To be audited
                unsafe
                {
                    evpPKeyHandle = CryptoNative_LoadKeyFromProvider(
                        providerNames,
                        providerNames.Length,
                        keyUri,
                        propertyQuery,
                        ref extraHandle,
                        out haveProvider);
                }

                if (!haveProvider)
                {
                    Debug.Assert(evpPKeyHandle == IntPtr.Zero && extraHandle == IntPtr.Zero, "both handles should be null if provider is not supported");
                    throw new PlatformNotSupportedException(SR.PlatformNotSupported_CryptographyOpenSSLProvidersNotSupported);
                }

                // extraHandle should have been set to non-NULL during the key load even if it was NULL when
                // LoadKeyFromProvider was called.
                if (evpPKeyHandle == IntPtr.Zero || extraHandle == IntPtr.Zero)
                {
                    throw CreateOpenSslCryptographicException();
                }

                return new SafeEvpPKeyHandle(evpPKeyHandle, extraHandle: extraHandle);
            }
            catch
            {
                if (evpPKeyHandle != IntPtr.Zero)
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        EvpPkeyDestroy(evpPKeyHandle);
                    }
                }

                throw;
            }
        }

        internal enum EvpAlgorithmId
        {
            Unknown = 0,
            RSA = 6,
            DSA = 116,
            ECC = 408,
        }

        internal enum EvpAlgorithmFamilyId
        {
            Unknown = 0,
            RSA = 1,
            DSA = 2,
            ECC = 3,
            MLKem = 4,
            SlhDsa = 5,
            MLDsa = 6,
        }
    }
}
