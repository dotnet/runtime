// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

internal static partial class Interop
{
    internal static partial class AndroidCrypto
    {
        [LibraryImport(Libraries.AndroidCryptoNative, EntryPoint = "AndroidCryptoNative_X509ChainCreateContext")]
        private static unsafe partial SafeX509ChainContextHandle X509ChainCreateContext(
            SafeX509Handle cert,
            IntPtr[] extraStore,
            int extraStoreLen,
            [MarshalAs(UnmanagedType.U1)] bool useCustomRootTrust);

        internal static SafeX509ChainContextHandle X509ChainCreateContext(SafeX509Handle cert, IntPtr[] extraStore, bool useCustomRootTrust)
        {
            SafeX509ChainContextHandle chainContext;
            // SAFETY: To be audited
            unsafe
            {
                chainContext = X509ChainCreateContext(cert, extraStore, extraStore.Length, useCustomRootTrust);
            }

            if (chainContext.IsInvalid)
            {
                chainContext.Dispose();
                throw new CryptographicException(SR.Cryptography_AndroidX509ChainContextInitializationFailed);
            }

            return chainContext;
        }

        [LibraryImport(Libraries.AndroidCryptoNative, EntryPoint = "AndroidCryptoNative_X509ChainDestroyContext")]
        internal static unsafe partial void X509ChainDestroyContext(IntPtr ctx);

        [LibraryImport(Libraries.AndroidCryptoNative, EntryPoint = "AndroidCryptoNative_X509ChainBuild")]
        private static unsafe partial int X509ChainBuild(
            SafeX509ChainContextHandle ctx,
            long timeInMsFromUnixEpoch,
            [MarshalAs(UnmanagedType.U1)] bool useFullTrustStore,
            out byte usedTargetedTrust);

        internal static bool X509ChainBuild(
            SafeX509ChainContextHandle ctx,
            long timeInMsFromUnixEpoch,
            bool useFullTrustStore,
            out bool usedTargetedTrust)
        {
            byte targetedTrust;
            int result;
            // SAFETY: To be audited
            unsafe
            {
                result = X509ChainBuild(ctx, timeInMsFromUnixEpoch, useFullTrustStore, out targetedTrust);
            }
            usedTargetedTrust = targetedTrust != 0;

            if (result < 0)
            {
                throw new CryptographicException();
            }

            return result == SUCCESS;
        }

        [LibraryImport(Libraries.AndroidCryptoNative, EntryPoint = "AndroidCryptoNative_X509ChainGetCertificateCount")]
        private static unsafe partial int X509ChainGetCertificateCount(SafeX509ChainContextHandle ctx);

        [LibraryImport(Libraries.AndroidCryptoNative, EntryPoint = "AndroidCryptoNative_X509ChainGetCertificates")]
        private static unsafe partial int X509ChainGetCertificates(
            SafeX509ChainContextHandle ctx,
            IntPtr[] certs,
            int certsLen);

        internal static X509Certificate2[] X509ChainGetCertificates(SafeX509ChainContextHandle ctx)
        {
            int count;
            // SAFETY: To be audited
            unsafe
            {
                count = Interop.AndroidCrypto.X509ChainGetCertificateCount(ctx);
            }
            var certPtrs = new IntPtr[count];

            int res;
            // SAFETY: To be audited
            unsafe
            {
                res = Interop.AndroidCrypto.X509ChainGetCertificates(ctx, certPtrs, certPtrs.Length);
            }

            var certs = new X509Certificate2[certPtrs.Length];
            try
            {
                if (res == 0)
                    throw new CryptographicException();

                Debug.Assert(res <= certPtrs.Length);

                for (int i = 0; i < res; i++)
                {
                    // X509Certificate2 duplicates these JNI global refs; the native-returned refs remain caller-owned.
                    certs[i] = new X509Certificate2(certPtrs[i]);
                }
            }
            finally
            {
                // X509Certificate2 above duplicates each global ref, so release the native-returned
                // refs here. On failure the native side already released and cleared its entries, so
                // the surviving non-null entries are the ones we still own.
                for (int i = 0; i < certPtrs.Length; i++)
                {
                    if (certPtrs[i] != IntPtr.Zero)
                    {
                        // SAFETY: To be audited
                        unsafe
                        {
                            Interop.JObjectLifetime.DeleteGlobalReference(certPtrs[i]);
                        }
                    }
                }
            }

            if (res == certPtrs.Length)
            {
                return certs;
            }

            return certs[0..res];
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct ValidationError
        {
            public IntPtr Message; // UTF-16 string
            public int Index;
            public int Status;
        }

        [LibraryImport(Libraries.AndroidCryptoNative, EntryPoint = "AndroidCryptoNative_X509ChainGetErrorCount")]
        private static unsafe partial int X509ChainGetErrorCount(SafeX509ChainContextHandle ctx);

        [LibraryImport(Libraries.AndroidCryptoNative, EntryPoint = "AndroidCryptoNative_X509ChainGetErrors")]
        private static unsafe partial int X509ChainGetErrors(
            SafeX509ChainContextHandle ctx,
            ValidationError[] errors,
            int errorsLen);

        internal static ValidationError[] X509ChainGetErrors(SafeX509ChainContextHandle ctx)
        {
            int count;
            // SAFETY: To be audited
            unsafe
            {
                count = Interop.AndroidCrypto.X509ChainGetErrorCount(ctx);
            }
            if (count < 0)
                throw new CryptographicException();
            if (count == 0)
                return Array.Empty<ValidationError>();

            var errors = new ValidationError[count];
            int res;
            // SAFETY: To be audited
            unsafe
            {
                res = Interop.AndroidCrypto.X509ChainGetErrors(ctx, errors, errors.Length);
            }
            if (res != SUCCESS)
                throw new CryptographicException();

            return errors;
        }

        [LibraryImport(Libraries.AndroidCryptoNative, EntryPoint = "AndroidCryptoNative_X509ChainSetCustomTrustStore")]
        internal static unsafe partial int X509ChainSetCustomTrustStore(
            SafeX509ChainContextHandle ctx,
            IntPtr[] customTrustStore,
            int customTrustStoreLen);

        [LibraryImport(Libraries.AndroidCryptoNative, EntryPoint = "AndroidCryptoNative_X509ChainValidate")]
        internal static unsafe partial int X509ChainValidate(
            SafeX509ChainContextHandle ctx,
            X509RevocationMode revocationMode,
            X509RevocationFlag revocationFlag,
            out byte checkedRevocation);
    }
}

namespace System.Security.Cryptography.X509Certificates
{
    internal sealed class SafeX509ChainContextHandle : SafeHandle
    {
        public SafeX509ChainContextHandle()
            : base(IntPtr.Zero, ownsHandle: true)
        {
        }

        protected override bool ReleaseHandle()
        {
            // SAFETY: To be audited
            unsafe
            {
                Interop.AndroidCrypto.X509ChainDestroyContext(handle);
            }
            SetHandle(IntPtr.Zero);
            return true;
        }

        public override bool IsInvalid => handle == IntPtr.Zero;
    }
}
