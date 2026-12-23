// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Net.Security;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

internal static partial class Interop
{
    internal static partial class SspiCli
    {
        internal const uint SECQOP_WRAP_NO_ENCRYPT = 0x80000001;

        internal const int SEC_I_RENEGOTIATE = 0x90321;

        internal const int SECPKG_NEGOTIATION_COMPLETE = 0;
        internal const int SECPKG_NEGOTIATION_OPTIMISTIC = 1;

        [StructLayout(LayoutKind.Sequential, Pack = 1)]
        internal struct CredHandle
        {
            private unsafe IntPtr dwLower;
            private unsafe IntPtr dwUpper;

            public bool IsZero
            {
                [MethodImpl(MethodImplOptions.AggressiveInlining)]
                get
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        return dwLower == IntPtr.Zero && dwUpper == IntPtr.Zero;
                    }
                }
            }

            internal void SetToInvalid()
            {
                // SAFETY: To be audited
                unsafe
                {
                    dwLower = IntPtr.Zero;
                    dwUpper = IntPtr.Zero;
                }
            }

            public override string ToString()
            {
                // SAFETY: To be audited
                unsafe
                {
                    return $"{dwLower:x}:{dwUpper:x}";
                }
            }
        }

        internal enum ContextAttribute
        {
            // sspi.h
            SECPKG_ATTR_SIZES = 0,
            SECPKG_ATTR_NAMES = 1,
            SECPKG_ATTR_LIFESPAN = 2,
            SECPKG_ATTR_DCE_INFO = 3,
            SECPKG_ATTR_STREAM_SIZES = 4,
            SECPKG_ATTR_AUTHORITY = 6,
            SECPKG_ATTR_PACKAGE_INFO = 10,
            SECPKG_ATTR_NEGOTIATION_INFO = 12,
            SECPKG_ATTR_UNIQUE_BINDINGS = 25,
            SECPKG_ATTR_ENDPOINT_BINDINGS = 26,
            SECPKG_ATTR_CLIENT_SPECIFIED_TARGET = 27,
            SECPKG_ATTR_APPLICATION_PROTOCOL = 35,

            // minschannel.h
            SECPKG_ATTR_REMOTE_CERT_CONTEXT = 0x53,    // returns PCCERT_CONTEXT
            SECPKG_ATTR_LOCAL_CERT_CONTEXT = 0x54,     // returns PCCERT_CONTEXT
            SECPKG_ATTR_ROOT_STORE = 0x55,             // returns HCERTCONTEXT to the root store
            SECPKG_ATTR_ISSUER_LIST_EX = 0x59,         // returns SecPkgContext_IssuerListInfoEx
            SECPKG_ATTR_CLIENT_CERT_POLICY = 0x60,     // sets    SecPkgCred_ClientCertCtlPolicy
            SECPKG_ATTR_CONNECTION_INFO = 0x5A,        // returns SecPkgContext_ConnectionInfo
            SECPKG_ATTR_SESSION_INFO = 0x5D,           // sets    SecPkgContext_SessionInfo
            SECPKG_ATTR_CIPHER_INFO = 0x64,            // returns SecPkgContext_CipherInfo
            SECPKG_ATTR_REMOTE_CERT_CHAIN = 0x67,      // returns PCCERT_CONTEXT
            SECPKG_ATTR_UI_INFO = 0x68,                // sets    SEcPkgContext_UiInfo
        }

        // These values are defined within sspi.h as ISC_REQ_*, ISC_RET_*, ASC_REQ_* and ASC_RET_*.
        [Flags]
        internal enum ContextFlags
        {
            Zero = 0,
            // The server in the transport application can
            // build new security contexts impersonating the
            // client that will be accepted by other servers
            // as the client's contexts.
            Delegate = 0x00000001,
            // The communicating parties must authenticate
            // their identities to each other. Without MutualAuth,
            // the client authenticates its identity to the server.
            // With MutualAuth, the server also must authenticate
            // its identity to the client.
            MutualAuth = 0x00000002,
            // The security package detects replayed packets and
            // notifies the caller if a packet has been replayed.
            // The use of this flag implies all of the conditions
            // specified by the Integrity flag.
            ReplayDetect = 0x00000004,
            // The context must be allowed to detect out-of-order
            // delivery of packets later through the message support
            // functions. Use of this flag implies all of the
            // conditions specified by the Integrity flag.
            SequenceDetect = 0x00000008,
            // The context must protect data while in transit.
            // Confidentiality is supported for NTLM with Microsoft
            // Windows NT version 4.0, SP4 and later and with the
            // Kerberos protocol in Microsoft Windows 2000 and later.
            Confidentiality = 0x00000010,
            UseSessionKey = 0x00000020,
            AllocateMemory = 0x00000100,

            // Connection semantics must be used.
            Connection = 0x00000800,

            // Client applications requiring extended error messages specify the
            // ISC_REQ_EXTENDED_ERROR flag when calling the InitializeSecurityContext
            // Server applications requiring extended error messages set
            // the ASC_REQ_EXTENDED_ERROR flag when calling AcceptSecurityContext.
            InitExtendedError = 0x00004000,
            AcceptExtendedError = 0x00008000,
            // A transport application requests stream semantics
            // by setting the ISC_REQ_STREAM and ASC_REQ_STREAM
            // flags in the calls to the InitializeSecurityContext
            // and AcceptSecurityContext functions
            InitStream = 0x00008000,
            AcceptStream = 0x00010000,
            // Buffer integrity can be verified; however, replayed
            // and out-of-sequence messages will not be detected
            InitIntegrity = 0x00010000,       // ISC_REQ_INTEGRITY
            AcceptIntegrity = 0x00020000,       // ASC_REQ_INTEGRITY

            InitManualCredValidation = 0x00080000,   // ISC_REQ_MANUAL_CRED_VALIDATION
            InitUseSuppliedCreds = 0x00000080,   // ISC_REQ_USE_SUPPLIED_CREDS
            InitIdentify = 0x00020000,   // ISC_REQ_IDENTIFY
            AcceptIdentify = 0x00080000,   // ASC_REQ_IDENTIFY

            ProxyBindings = 0x04000000,   // ASC_REQ_PROXY_BINDINGS
            AllowMissingBindings = 0x10000000,   // ASC_REQ_ALLOW_MISSING_BINDINGS

            UnverifiedTargetName = 0x20000000,   // ISC_REQ_UNVERIFIED_TARGET_NAME
        }

        internal enum Endianness
        {
            SECURITY_NETWORK_DREP = 0x00,
            SECURITY_NATIVE_DREP = 0x10,
        }

        internal enum CredentialUse
        {
            SECPKG_CRED_INBOUND = 0x1,
            SECPKG_CRED_OUTBOUND = 0x2,
            SECPKG_CRED_BOTH = 0x3,
        }

        // wincrypt.h
        [StructLayout(LayoutKind.Sequential)]
        internal struct CERT_CHAIN_ELEMENT
        {
            public uint cbSize;
            public IntPtr pCertContext;
            // Since this structure is allocated by unmanaged code, we can
            // omit the fields below since we don't need to access them
            // CERT_TRUST_STATUS   TrustStatus;
            // IntPtr                pRevocationInfo;
            // IntPtr                pIssuanceUsage;
            // IntPtr                pApplicationUsage;
        }

        // schannel.h
        [StructLayout(LayoutKind.Sequential)]
        internal struct SecPkgContext_IssuerListInfoEx
        {
            public IntPtr aIssuers;
            public uint cIssuers;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct SCHANNEL_CRED
        {
            public const int CurrentVersion = 0x4;

            public int dwVersion;
            public int cCreds;

            public unsafe Crypt32.CERT_CONTEXT** paCred;

            public IntPtr hRootStore;               // == always null, OTHERWISE NOT RELIABLE
            public int cMappers;
            public IntPtr aphMappers;               // == always null, OTHERWISE NOT RELIABLE
            public int cSupportedAlgs;
            public IntPtr palgSupportedAlgs;       // == always null, OTHERWISE NOT RELIABLE
            public int grbitEnabledProtocols;
            public int dwMinimumCipherStrength;
            public int dwMaximumCipherStrength;
            public int dwSessionLifespan;
            public SCHANNEL_CRED.Flags dwFlags;
            public int reserved;

            [Flags]
            public enum Flags
            {
                Zero = 0,
                SCH_CRED_NO_SYSTEM_MAPPER = 0x02,
                SCH_CRED_NO_SERVERNAME_CHECK = 0x04,
                SCH_CRED_MANUAL_CRED_VALIDATION = 0x08,
                SCH_CRED_NO_DEFAULT_CREDS = 0x10,
                SCH_CRED_AUTO_CRED_VALIDATION = 0x20,
                SCH_CRED_DISABLE_RECONNECTS = 0x80,
                SCH_CRED_REVOCATION_CHECK_END_CERT = 0x100,
                SCH_CRED_IGNORE_NO_REVOCATION_CHECK = 0x800,
                SCH_CRED_IGNORE_REVOCATION_OFFLINE = 0x1000,
                SCH_CRED_CACHE_ONLY_URL_RETRIEVAL = 0x8000,
                SCH_CRED_CACHE_ONLY_URL_RETRIEVAL_ON_CREATE = 0x20000,
                SCH_SEND_AUX_RECORD = 0x00200000,
                SCH_USE_STRONG_CRYPTO = 0x00400000,
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct SCH_CREDENTIALS
        {
            public const int CurrentVersion = 0x5;

            public int dwVersion;
            public int dwCredformat;
            public int cCreds;

            public unsafe Crypt32.CERT_CONTEXT** paCred;

            public IntPtr hRootStore;               // == always null, OTHERWISE NOT RELIABLE
            public int cMappers;
            public IntPtr aphMappers;               // == always null, OTHERWISE NOT RELIABLE

            public int dwSessionLifespan;
            public SCH_CREDENTIALS.Flags dwFlags;
            public int cTlsParameters;
            public unsafe TLS_PARAMETERS* pTlsParameters;

            [Flags]
            public enum Flags
            {
                Zero = 0,
                SCH_CRED_NO_SYSTEM_MAPPER = 0x02,
                SCH_CRED_NO_SERVERNAME_CHECK = 0x04,
                SCH_CRED_MANUAL_CRED_VALIDATION = 0x08,
                SCH_CRED_NO_DEFAULT_CREDS = 0x10,
                SCH_CRED_AUTO_CRED_VALIDATION = 0x20,
                SCH_CRED_USE_DEFAULT_CREDS = 0x40,
                SCH_CRED_DISABLE_RECONNECTS = 0x80,
                SCH_CRED_REVOCATION_CHECK_END_CERT = 0x100,
                SCH_CRED_REVOCATION_CHECK_CHAIN = 0x200,
                SCH_CRED_REVOCATION_CHECK_CHAIN_EXCLUDE_ROOT = 0x400,
                SCH_CRED_IGNORE_NO_REVOCATION_CHECK = 0x800,
                SCH_CRED_IGNORE_REVOCATION_OFFLINE = 0x1000,
                SCH_CRED_CACHE_ONLY_URL_RETRIEVAL = 0x8000,
                SCH_CRED_CACHE_ONLY_URL_RETRIEVAL_ON_CREATE = 0x20000,
                SCH_SEND_ROOT_CERT = 0x40000,
                SCH_SEND_AUX_RECORD = 0x00200000,
                SCH_USE_STRONG_CRYPTO = 0x00400000,
                SCH_USE_PRESHAREDKEY_ONLY = 0x800000,
                SCH_ALLOW_NULL_ENCRYPTION = 0x02000000,
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct TLS_PARAMETERS
        {
            public int cAlpnIds;                        // Valid for server applications only. Must be zero otherwise. Number of ALPN IDs in rgstrAlpnIds; set to 0 if applies to all.
            public unsafe UNICODE_STRING* rgstrAlpnIds;                 // Valid for server applications only. Must be NULL otherwise. Array of ALPN IDs that the following settings apply to; set to NULL if applies to all.
            public uint grbitDisabledProtocols;         // List protocols you DO NOT want negotiated.
            public int cDisabledCrypto;                 // Number of CRYPTO_SETTINGS structures; set to 0 if there are none.
            public unsafe CRYPTO_SETTINGS* pDisabledCrypto;    // Array of CRYPTO_SETTINGS structures; set to NULL if there are none;
            public TLS_PARAMETERS.Flags dwFlags;        // Optional flags to pass; set to 0 if there are none.

            [Flags]
            public enum Flags
            {
                Zero = 0,
                TLS_PARAMS_OPTIONAL = 0x01,     // Valid for server applications only. Must be zero otherwise.
                                                // TLS_PARAMETERS that will only be honored if they do not cause this server to terminate the handshake.
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct CRYPTO_SETTINGS
        {
            public TlsAlgorithmUsage eAlgorithmUsage;   // How this algorithm is being used.
            public UNICODE_STRING strCngAlgId;          // CNG algorithm identifier.
            public int cChainingModes;                  // Set to 0 if CNG algorithm does not have a chaining mode.
            public unsafe UNICODE_STRING* rgstrChainingModes;  // Set to NULL if CNG algorithm does not have a chaining mode.
            public int dwMinBitLength;                  // Minimum bit length for the specified CNG algorithm. Set to 0 if not defined or CNG algorithm implies bit length.
            public int dwMaxBitLength;                  // Maximum bit length for the specified CNG algorithm. Set to 0 if not defined or CNG algorithm implies bit length.

            public enum TlsAlgorithmUsage
            {
                TlsParametersCngAlgUsageKeyExchange,    // Key exchange algorithm. RSA, ECHDE, DHE, etc.
                TlsParametersCngAlgUsageSignature,      // Signature algorithm. RSA, DSA, ECDSA, etc.
                TlsParametersCngAlgUsageCipher,         // Encryption algorithm. AES, DES, RC4, etc.
                TlsParametersCngAlgUsageDigest,         // Digest of cipher suite. SHA1, SHA256, SHA384, etc.
                TlsParametersCngAlgUsageCertSig         // Signature and/or hash used to sign certificate. RSA, DSA, ECDSA, SHA1, SHA256, etc.
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct SecBuffer
        {
            public int cbBuffer;
            public SecurityBufferType BufferType;
            public IntPtr pvBuffer;

            public static readonly int Size = sizeof(SecBuffer);
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct SecBufferDesc
        {
            public readonly int ulVersion;
            public readonly int cBuffers;
            public unsafe void* pBuffers;

            public SecBufferDesc(int count)
            {
                ulVersion = 0;
                cBuffers = count;
                // SAFETY: To be audited
                unsafe
                {
                    pBuffers = null;
                }
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct SecPkgCred_ClientCertPolicy
        {
            public uint dwFlags;
            public Guid guidPolicyId;
            public uint dwCertFlags;
            public uint dwUrlRetrievalTimeout;
            public BOOL fCheckRevocationFreshnessTime;
            public uint dwRevocationFreshnessTime;
            public BOOL fOmitUsageCheck;
            public unsafe char* pwszSslCtlStoreName;
            public unsafe char* pwszSslCtlIdentifier;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct SecPkgContext_SessionInfo
        {
            public uint dwFlags;
            public uint cbSessionId;
            public SessionIdBuffer rgbSessionId;

            [InlineArray(32)]
            internal struct SessionIdBuffer
            {
                private byte _element0;
            }

            [Flags]
            public enum Flags
            {
                Zero = 0,
                SSL_SESSION_RECONNECT = 0x01,
            };
        }

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [LibraryImport(Interop.Libraries.SspiCli, SetLastError = true)]
        internal static unsafe partial int EncryptMessage(
            ref CredHandle contextHandle,
            uint qualityOfProtection,
            ref SecBufferDesc inputOutput,
            uint sequenceNumber);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [LibraryImport(Interop.Libraries.SspiCli, SetLastError = true)]
        internal static unsafe partial int DecryptMessage(
            ref CredHandle contextHandle,
            ref SecBufferDesc inputOutput,
            uint sequenceNumber,
            uint* qualityOfProtection);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [LibraryImport(Interop.Libraries.SspiCli, SetLastError = true)]
        internal static unsafe partial int MakeSignature(
            ref CredHandle contextHandle,
            uint qualityOfProtection,
            ref SecBufferDesc inputOutput,
            uint sequenceNumber);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [LibraryImport(Interop.Libraries.SspiCli, SetLastError = true)]
        internal static unsafe partial int VerifySignature(
            ref CredHandle contextHandle,
            in SecBufferDesc input,
            uint sequenceNumber,
            uint* qualityOfProtection);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [LibraryImport(Interop.Libraries.SspiCli, SetLastError = true)]
        internal static unsafe partial int QuerySecurityContextToken(
            ref CredHandle phContext,
            out SecurityContextTokenHandle handle);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [LibraryImport(Interop.Libraries.SspiCli, SetLastError = true)]
        internal static unsafe partial int FreeContextBuffer(
            IntPtr contextBuffer);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [LibraryImport(Interop.Libraries.SspiCli, SetLastError = true)]
        internal static unsafe partial int FreeCredentialsHandle(
            ref CredHandle handlePtr);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [LibraryImport(Interop.Libraries.SspiCli, SetLastError = true)]
        internal static unsafe partial int DeleteSecurityContext(
            ref CredHandle handlePtr);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [LibraryImport(Interop.Libraries.SspiCli, SetLastError = true)]
        internal static unsafe partial int AcceptSecurityContext(
            ref CredHandle credentialHandle,
            void* inContextPtr,
            SecBufferDesc* inputBuffer,
            ContextFlags inFlags,
            Endianness endianness,
            ref CredHandle outContextPtr,
            ref SecBufferDesc outputBuffer,
            ref ContextFlags attributes,
            out long timeStamp);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [LibraryImport(Interop.Libraries.SspiCli, SetLastError = true)]
        internal static unsafe partial int QueryContextAttributesW(
            ref CredHandle contextHandle,
            ContextAttribute attribute,
            void* buffer);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [LibraryImport(Interop.Libraries.SspiCli, SetLastError = true)]
        internal static unsafe partial int SetContextAttributesW(
            ref CredHandle contextHandle,
            ContextAttribute attribute,
            byte[] buffer,
            int bufferSize);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [LibraryImport(Interop.Libraries.SspiCli, SetLastError = true)]
        internal static unsafe partial int EnumerateSecurityPackagesW(
            out int pkgnum,
            out SafeFreeContextBuffer_SECURITY handle);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [LibraryImport(Interop.Libraries.SspiCli, SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
        internal static unsafe partial int AcquireCredentialsHandleW(
            string? principal,
            string moduleName,
            int usage,
            void* logonID,
            IntPtr zero,
            void* keyCallback,
            void* keyArgument,
            ref CredHandle handlePtr,
            out long timeStamp);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [LibraryImport(Interop.Libraries.SspiCli, SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
        internal static unsafe partial int AcquireCredentialsHandleW(
            string? principal,
            string moduleName,
            int usage,
            void* logonID,
            SafeSspiAuthDataHandle authdata,
            void* keyCallback,
            void* keyArgument,
            ref CredHandle handlePtr,
            out long timeStamp);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [LibraryImport(Interop.Libraries.SspiCli, SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
        internal static unsafe partial int AcquireCredentialsHandleW(
            string? principal,
            string moduleName,
            int usage,
            void* logonID,
            SCHANNEL_CRED* authData,
            void* keyCallback,
            void* keyArgument,
            ref CredHandle handlePtr,
            out long timeStamp);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [LibraryImport(Interop.Libraries.SspiCli, SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
        internal static unsafe partial int AcquireCredentialsHandleW(
            string? principal,
            string moduleName,
            int usage,
            void* logonID,
            SCH_CREDENTIALS* authData,
            void* keyCallback,
            void* keyArgument,
            ref CredHandle handlePtr,
            out long timeStamp);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [LibraryImport(Interop.Libraries.SspiCli, SetLastError = true)]
        internal static unsafe partial int InitializeSecurityContextW(
            ref CredHandle credentialHandle,
            void* inContextPtr,
            byte* targetName,
            ContextFlags inFlags,
            int reservedI,
            Endianness endianness,
            SecBufferDesc* inputBuffer,
            int reservedII,
            ref CredHandle outContextPtr,
            ref SecBufferDesc outputBuffer,
            ref ContextFlags attributes,
            out long timeStamp);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [LibraryImport(Interop.Libraries.SspiCli, SetLastError = true)]
        internal static unsafe partial int CompleteAuthToken(
            void* inContextPtr,
            ref SecBufferDesc inputBuffers);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [LibraryImport(Interop.Libraries.SspiCli, SetLastError = true)]
        internal static unsafe partial int ApplyControlToken(
            void* inContextPtr,
            ref SecBufferDesc inputBuffers);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [LibraryImport(Interop.Libraries.SspiCli, SetLastError = true)]
        internal static unsafe partial SECURITY_STATUS SspiFreeAuthIdentity(
            IntPtr authData);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [LibraryImport(Interop.Libraries.SspiCli, SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
        internal static unsafe partial SECURITY_STATUS SspiEncodeStringsAsAuthIdentity(
            string userName,
            string domainName,
            string password,
            out SafeSspiAuthDataHandle authData);

        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [LibraryImport(Interop.Libraries.SspiCli, SetLastError = true)]
        internal static unsafe partial SECURITY_STATUS SetCredentialsAttributesW(
            in CredHandle handlePtr,
            uint ulAttribute,
            in SecPkgCred_ClientCertPolicy pBuffer,
            uint cbBuffer);
    }
}
