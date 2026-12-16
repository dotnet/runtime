// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Runtime.InteropServices;
using System.Security.Authentication;

internal static partial class Interop
{
    internal static partial class AndroidCrypto
    {
        /// <safety>P/Invoke that takes and returns only primitive values; it reads or writes no caller-supplied memory.</safety>
        [LibraryImport(Interop.Libraries.AndroidCryptoNative, EntryPoint = "AndroidCryptoNative_SSLGetSupportedProtocols")]
        internal static safe partial SslProtocols SSLGetSupportedProtocols();

        /// <safety>P/Invoke that takes and returns only primitive values; it reads or writes no caller-supplied memory.</safety>
        [LibraryImport(Libraries.AndroidCryptoNative, EntryPoint = "AndroidCryptoNative_SSLSupportsApplicationProtocolsConfiguration")]
        [return: MarshalAs(UnmanagedType.U1)]
        internal static safe partial bool SSLSupportsApplicationProtocolsConfiguration();
    }
}
