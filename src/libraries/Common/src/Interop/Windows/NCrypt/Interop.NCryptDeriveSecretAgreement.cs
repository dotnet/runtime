// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Internal.Cryptography;
using Microsoft.Win32.SafeHandles;

internal static partial class Interop
{
    internal static partial class NCrypt
    {
        [Flags]
        internal enum SecretAgreementFlags
        {
            None = 0x00000000,
            UseSecretAsHmacKey = 0x00000001             // KDF_USE_SECRET_AS_HMAC_KEY_FLAG
        }

        /// <summary>
        ///     Generate a secret agreement for generating shared key material
        /// </summary>
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [LibraryImport(Interop.Libraries.NCrypt)]
        private static unsafe partial ErrorCode NCryptSecretAgreement(
            SafeNCryptKeyHandle hPrivKey,
            SafeNCryptKeyHandle hPubKey,
            out SafeNCryptSecretHandle phSecret,
            int dwFlags);


        /// <summary>
        /// Generate a secret agreement value for between two parties
        /// </summary>
        internal static SafeNCryptSecretHandle DeriveSecretAgreement(
            SafeNCryptKeyHandle privateKey,
            SafeNCryptKeyHandle otherPartyPublicKey)
        {
            SafeNCryptSecretHandle secretAgreement;
            ErrorCode error;
            // SAFETY: To be audited
            unsafe
            {
                error = NCryptSecretAgreement(
                    privateKey,
                    otherPartyPublicKey,
                    out secretAgreement,
                    0);
            }

            if (error != ErrorCode.ERROR_SUCCESS)
            {
                secretAgreement.Dispose();
                throw error.ToCryptographicException();
            }

            return secretAgreement;
        }
    }
}
