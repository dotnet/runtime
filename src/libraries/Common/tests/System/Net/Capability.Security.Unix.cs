// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.InteropServices;

namespace System.Net.Test.Common
{
    public static partial class Capability
    {
        public static bool IsNtlmInstalled()
        {
            if (OperatingSystem.IsBrowser() || OperatingSystem.IsWasi() )
            {
                return false;
            }
            return
                // Linux bionic uses managed NTLM implementation
                (OperatingSystem.IsLinux() && RuntimeInformation.RuntimeIdentifier.StartsWith("linux-bionic-", StringComparison.Ordinal)) ||
                // GSS on Linux does not work with OpenSSL 3.0. Fix was submitted to gss-ntlm but it will take a while to make to
                // all supported distributions. The second part of the check should be removed when it does.
                CheckHasSystemNetSecurityNative() && (!PlatformDetection.IsOpenSslSupported || PlatformDetection.OpenSslVersion.Major < 3);
        }

        // Initial server challenges do not require the NTLM response generation affected by OpenSSL 3.
        public static bool IsNtlmServerAvailable()
        {
            // SAFETY: To be audited
            unsafe
            {
                return !OperatingSystem.IsBrowser() &&
                !OperatingSystem.IsWasi() &&
                // Apple platforms advertise NTLM but do not support default NTLM acceptor credentials.
                !OperatingSystem.IsMacOS() &&
                !OperatingSystem.IsMacCatalyst() &&
                !OperatingSystem.IsIOS() &&
                CheckHasSystemNetSecurityNative() &&
                Interop.NetSecurityNative.IsNtlmInstalled();
            }
        }

        private static bool CheckHasSystemNetSecurityNative()
        {
            try
            {
                // SAFETY: To be audited
                unsafe
                {
                    _ = Interop.NetSecurityNative.IsNtlmInstalled();
                }
                return true;
            }
            catch (Exception e) when (e is EntryPointNotFoundException || e is DllNotFoundException || e is TypeInitializationException)
            {
                // libSystem.Net.Security.Native is not available
                return false;
            }
        }

        public static bool IsGssGetNameAttributeSupported()
        {
            // SAFETY: To be audited
            unsafe
            {
                return !OperatingSystem.IsBrowser() &&
                !OperatingSystem.IsWasi() &&
                Interop.NetSecurityNative.IsGetNameAttributeSupported();
            }
        }
    }
}
