// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.InteropServices;

namespace System.Security.Cryptography.EcDsa.Tests
{
    public partial class DefaultECDsaProvider : ECDsaProvider
    {
        public override bool IsCurveValid(Oid oid)
        {
            if (!string.IsNullOrEmpty(oid.Value))
            {
                // Value is passed before FriendlyName
                return IsValueOrFriendlyNameValid(oid.Value);
            }
            return IsValueOrFriendlyNameValid(oid.FriendlyName);
        }

        public override bool ExplicitCurvesSupported
        {
            get
            {
                if (PlatformDetection.IsApplePlatform)
                {
                    return false;
                }

                return true;
            }
        }

        private static bool IsValueOrFriendlyNameValid(string friendlyNameOrValue)
        {
            if (string.IsNullOrEmpty(friendlyNameOrValue))
            {
                return false;
            }

            IntPtr key;
            // SAFETY: To be audited
            unsafe
            {
                key = Interop.AndroidCrypto.EcKeyCreateByOid(friendlyNameOrValue);
            }
            if (key != IntPtr.Zero)
            {
                // SAFETY: To be audited
                unsafe
                {
                    Interop.AndroidCrypto.EcKeyDestroy(key);
                }
                return true;
            }
            return false;
        }
    }
}

internal static partial class Interop
{
    internal static partial class AndroidCrypto
    {
        [LibraryImport(Libraries.AndroidCryptoNative, EntryPoint = "AndroidCryptoNative_EcKeyCreateByOid", StringMarshalling = StringMarshalling.Utf8)]
        internal static unsafe partial System.IntPtr EcKeyCreateByOid(string oid);

        [DllImport(Libraries.AndroidCryptoNative, EntryPoint = "AndroidCryptoNative_EcKeyDestroy")]
        internal static extern unsafe void EcKeyDestroy(System.IntPtr r);
    }
}
