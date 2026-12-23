// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Buffers;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Security.Authentication;
using System.Security.Authentication.ExtendedProtection;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Microsoft.Win32.SafeHandles;

internal static partial class Interop
{
    internal static partial class OpenSsl
    {
        // This cache size affects number of TLS Session Tickets each SslCtx will cache, not the number of SslCtx instances.
        // Special value of 0 means unlimited, -1 means the implementation (OpenSSL) default, which is currently 20 * 1024.
        private const string TlsCacheSizeCtxName = "System.Net.Security.TlsCacheSize";
        private const string TlsCacheSizeEnvironmentVariable = "DOTNET_SYSTEM_NET_SECURITY_TLSCACHESIZE";
        private const int DefaultTlsCacheSizeClient = 500; // bounds the total number of pooled client sessions across all hostnames
        private const int DefaultTlsCacheSizeServer = -1; // use implementation default
        private const SslProtocols FakeAlpnSslProtocol = (SslProtocols)1;   // used to distinguish server sessions with ALPN
        private static readonly Lazy<string[]> s_defaultSigAlgs = new(GetDefaultSignatureAlgorithms);

#if DEBUG
        // Test-only knob: when DOTNET_OPENSSL_FORCE_BIO_SPILL=1 is set, the managed-span
        // BIO is given a zero-length write window, which forces every byte SSL emits
        // to take the spill (heap) path inside the BIO. Reading the environment variable
        // once is safe because the value never changes during the lifetime of the process.
        private static readonly bool s_forceBioSpill =
            Environment.GetEnvironmentVariable("DOTNET_OPENSSL_FORCE_BIO_SPILL") == "1";
#endif

        private sealed class SafeSslContextCache : SafeHandleCache<SslContextCacheKey, SafeSslContextHandle> { }

        private static readonly SafeSslContextCache s_sslContexts = new();

        internal readonly struct SslContextCacheKey : IEquatable<SslContextCacheKey>
        {
            private const int ThumbprintSize = 64; // SHA512 size

            public readonly bool IsClient;
            public readonly ReadOnlyMemory<byte> CertificateThumbprints;
            public readonly SslProtocols SslProtocols;

            public SslContextCacheKey(bool isClient, SslProtocols sslProtocols, SslStreamCertificateContext? certContext)
            {
                IsClient = isClient;
                SslProtocols = sslProtocols;

                CertificateThumbprints = ReadOnlyMemory<byte>.Empty;

                if (certContext != null)
                {
                    int certCount = 1 + certContext.IntermediateCertificates.Count;
                    byte[] certificateThumbprints = new byte[certCount * ThumbprintSize];

                    bool success = certContext.TargetCertificate.TryGetCertHash(HashAlgorithmName.SHA512, certificateThumbprints.AsSpan(0, ThumbprintSize), out _);
                    Debug.Assert(success);

                    certCount = 1;
                    foreach (X509Certificate2 intermediate in certContext.IntermediateCertificates)
                    {
                        success = intermediate.TryGetCertHash(HashAlgorithmName.SHA512, certificateThumbprints.AsSpan(certCount * ThumbprintSize, ThumbprintSize), out _);
                        Debug.Assert(success);
                        certCount++;
                    }

                    CertificateThumbprints = certificateThumbprints;
                }
            }

            public override bool Equals(object? obj) => obj is SslContextCacheKey key && Equals(key);

            public bool Equals(SslContextCacheKey other) =>

                IsClient == other.IsClient &&
                CertificateThumbprints.Span.SequenceEqual(other.CertificateThumbprints.Span) &&
                SslProtocols == other.SslProtocols;

            public override int GetHashCode()
            {
                HashCode hash = default;

                hash.Add(IsClient);
                hash.AddBytes(CertificateThumbprints.Span);
                hash.Add(SslProtocols);

                return hash.ToHashCode();
            }
        }

        #region internal methods
        internal static SafeChannelBindingHandle? QueryChannelBinding(SafeSslHandle context, ChannelBindingKind bindingType)
        {
            Debug.Assert(
                bindingType != ChannelBindingKind.Endpoint,
                "Endpoint binding should be handled by EndpointChannelBindingToken");

            SafeChannelBindingHandle? bindingHandle;
            switch (bindingType)
            {
                case ChannelBindingKind.Unique:
                    bindingHandle = new SafeChannelBindingHandle(bindingType);
                    QueryUniqueChannelBinding(context, bindingHandle);
                    break;

                default:
                    // Keeping parity with windows, we should return null in this case.
                    bindingHandle = null;
                    break;
            }

            return bindingHandle;
        }

        private static readonly int s_cacheSizeOverride = GetCacheSize();

        private static int GetCacheSize()
        {
            string? value = AppContext.GetData(TlsCacheSizeCtxName) as string ?? Environment.GetEnvironmentVariable(TlsCacheSizeEnvironmentVariable);
            if (!int.TryParse(value, CultureInfo.InvariantCulture, out int cacheSize))
            {
                cacheSize = -1;
            }

            return cacheSize;
        }

        // This is helper function to adjust requested protocols based on CipherSuitePolicy and system capability.
        private static SslProtocols CalculateEffectiveProtocols(SslAuthenticationOptions sslAuthenticationOptions)
        {
            // make sure low bit is not set since we use it in context dictionary to distinguish use with ALPN
            Debug.Assert((sslAuthenticationOptions.EnabledSslProtocols & FakeAlpnSslProtocol) == 0);
            SslProtocols protocols = sslAuthenticationOptions.EnabledSslProtocols & ~((SslProtocols)1);

            if (!Interop.Ssl.Capabilities.Tls13Supported)
            {
                if (protocols != SslProtocols.None &&
                    CipherSuitesPolicyPal.WantsTls13(protocols))
                {
                    protocols &= ~SslProtocols.Tls13;
                }
            }
            else if (CipherSuitesPolicyPal.WantsTls13(protocols) &&
                CipherSuitesPolicyPal.ShouldOptOutOfTls13(sslAuthenticationOptions.CipherSuitesPolicy, sslAuthenticationOptions.EncryptionPolicy))
            {
                if (protocols == SslProtocols.None)
                {
                    // we are using default settings but cipher suites policy says that TLS 1.3
                    // is not compatible with our settings (i.e. we requested no encryption or disabled
                    // all TLS 1.3 cipher suites)
#pragma warning disable SYSLIB0039 // TLS 1.0 and 1.1 are obsolete
                    protocols = SslProtocols.Tls | SslProtocols.Tls11 | SslProtocols.Tls12;
#pragma warning restore SYSLIB0039
                }
                else
                {
                    // user explicitly asks for TLS 1.3 but their policy is not compatible with TLS 1.3
                    throw new SslException(
                        SR.Format(SR.net_ssl_encryptionpolicy_notsupported, sslAuthenticationOptions.EncryptionPolicy));
                }
            }

            if (CipherSuitesPolicyPal.ShouldOptOutOfLowerThanTls13(sslAuthenticationOptions.CipherSuitesPolicy))
            {
                if (!CipherSuitesPolicyPal.WantsTls13(protocols))
                {
                    // We cannot provide neither TLS 1.3 or non TLS 1.3, user disabled all cipher suites
                    throw new SslException(
                        SR.Format(SR.net_ssl_encryptionpolicy_notsupported, sslAuthenticationOptions.EncryptionPolicy));
                }

                protocols = SslProtocols.Tls13;
            }

            return protocols;
        }

        internal static SafeSslContextHandle GetOrCreateSslContextHandle(SslAuthenticationOptions sslAuthenticationOptions, bool allowCached, bool enableResume)
        {
            SslProtocols protocols = CalculateEffectiveProtocols(sslAuthenticationOptions);

            if (!allowCached)
            {
                return AllocateSslContext(sslAuthenticationOptions, protocols, enableResume);
            }

            bool hasAlpn = sslAuthenticationOptions.ApplicationProtocols != null && sslAuthenticationOptions.ApplicationProtocols.Count != 0;

            SslProtocols serverProtocolCacheKey = protocols | (hasAlpn ? FakeAlpnSslProtocol : SslProtocols.None);

            var key = new SslContextCacheKey(
                sslAuthenticationOptions.IsClient,
                sslAuthenticationOptions.IsClient ? protocols : serverProtocolCacheKey,
                sslAuthenticationOptions.CertificateContext);
            return s_sslContexts.GetOrCreate(key, static (args) =>
            {
                var (sslAuthOptions, protocols, enableResume) = args;
                return AllocateSslContext(sslAuthOptions, protocols, enableResume);
            }, (sslAuthenticationOptions, protocols, enableResume));
        }

        // This essentially wraps SSL_CTX* aka SSL_CTX_new + setting
        internal static SafeSslContextHandle AllocateSslContext(SslAuthenticationOptions sslAuthenticationOptions, SslProtocols protocols, bool enableResume)
        {
            // Always use SSLv23_method, regardless of protocols.  It supports negotiating to the highest
            // mutually supported version and can thus handle any of the set protocols, and we then use
            // SetProtocolOptions to ensure we only allow the ones requested.
            SafeSslContextHandle sslCtx;
            // SAFETY: To be audited
            unsafe
            {
                sslCtx = Ssl.SslCtxCreate(Ssl.SslMethods.SSLv23_method);
            }
            try
            {
                if (sslCtx.IsInvalid)
                {
                    throw CreateSslException(SR.net_allocate_ssl_context_failed);
                }

                // SAFETY: To be audited
                unsafe
                {
                    Ssl.SslCtxSetCertVerifyCallback(sslCtx, &CertVerifyCallback);

                    Ssl.SslCtxSetProtocolOptions(sslCtx, protocols);
                }

                if (sslAuthenticationOptions.EncryptionPolicy != EncryptionPolicy.RequireEncryption)
                {
                    // Sets policy and security level
                    // SAFETY: To be audited
                    unsafe
                    {
                        if (!Ssl.SetEncryptionPolicy(sslCtx, sslAuthenticationOptions.EncryptionPolicy))
                        {
                            throw new SslException(SR.Format(SR.net_ssl_encryptionpolicy_notsupported, sslAuthenticationOptions.EncryptionPolicy));
                        }
                    }
                }

                ReadOnlySpan<byte> cipherList = CipherSuitesPolicyPal.GetOpenSslCipherList(sslAuthenticationOptions.CipherSuitesPolicy, protocols, sslAuthenticationOptions.EncryptionPolicy);
                Debug.Assert(cipherList.IsEmpty || cipherList[^1] == 0);

                byte[]? cipherSuites = CipherSuitesPolicyPal.GetOpenSslCipherSuites(sslAuthenticationOptions.CipherSuitesPolicy, protocols, sslAuthenticationOptions.EncryptionPolicy);
                Debug.Assert(cipherSuites == null || (cipherSuites.Length >= 1 && cipherSuites[cipherSuites.Length - 1] == 0));

                fixed (byte* cipherListStr = cipherList)
                fixed (byte* cipherSuitesStr = cipherSuites)
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        if (!Ssl.SslCtxSetCiphers(sslCtx, cipherListStr, cipherSuitesStr))
                        {
                            Crypto.ErrClearError();
                            throw new PlatformNotSupportedException(SR.Format(SR.net_ssl_encryptionpolicy_notsupported, sslAuthenticationOptions.EncryptionPolicy));
                        }
                    }
                }

                // The logic in SafeSslHandle.Disconnect is simple because we are doing a quiet
                // shutdown (we aren't negotiating for session close to enable later session
                // restoration).
                //
                // If you find yourself wanting to remove this line to enable bidirectional
                // close-notify, you'll probably need to rewrite SafeSslHandle.Disconnect().
                // https://www.openssl.org/docs/manmaster/ssl/SSL_shutdown.html
                // SAFETY: To be audited
                unsafe
                {
                    Ssl.SslCtxSetQuietShutdown(sslCtx);
                }

                if (enableResume)
                {
                    if (sslAuthenticationOptions.IsServer)
                    {
                        Span<byte> contextId = stackalloc byte[32];
                        RandomNumberGenerator.Fill(contextId);
                        int cacheSize = s_cacheSizeOverride >= 0 ? s_cacheSizeOverride : DefaultTlsCacheSizeServer;
                        // SAFETY: To be audited
                        unsafe
                        {
                            Ssl.SslCtxSetCaching(sslCtx, 1, cacheSize, contextId.Length, contextId, null, null);
                        }
                    }
                    else
                    {
                        int cacheSize = s_cacheSizeOverride >= 0 ? s_cacheSizeOverride : DefaultTlsCacheSizeClient;
                        int result;
                        // SAFETY: To be audited
                        unsafe
                        {
                            result = Ssl.SslCtxSetCaching(sslCtx, 1, cacheSize, 0, null, &NewSessionCallback, &RemoveSessionCallback);
                        }
                        Debug.Assert(result == 1);
                        sslCtx.EnableSessionCache();
                    }
                }
                else
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        Ssl.SslCtxSetCaching(sslCtx, 0, -1, 0, null, null, null);
                    }
                }

                if (sslAuthenticationOptions.IsServer && sslAuthenticationOptions.ApplicationProtocols != null && sslAuthenticationOptions.ApplicationProtocols.Count != 0)
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        Interop.Ssl.SslCtxSetAlpnSelectCb(sslCtx, &AlpnServerSelectCallback, IntPtr.Zero);
                    }
                }

                if (sslAuthenticationOptions.CertificateContext != null && sslAuthenticationOptions.IsServer)
                {
                    SetSslCertificate(sslCtx, sslAuthenticationOptions.CertificateContext.CertificateHandle, sslAuthenticationOptions.CertificateContext.KeyHandle);

                    if (sslAuthenticationOptions.CertificateContext.IntermediateCertificates.Count > 0)
                    {
                        if (!Ssl.AddExtraChainCertificates(sslCtx, sslAuthenticationOptions.CertificateContext.IntermediateCertificates))
                        {
                            throw CreateSslException(SR.net_ssl_use_cert_failed);
                        }
                    }

                    if (sslAuthenticationOptions.CertificateContext.OcspStaplingAvailable)
                    {
                        // SAFETY: To be audited
                        unsafe
                        {
                            Ssl.SslCtxSetDefaultOcspCallback(sslCtx);
                        }
                    }
                }
                if (SslKeyLogger.IsEnabled)
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        Ssl.SslCtxSetKeylogCallback(sslCtx, &KeyLogCallback);
                    }
                }
            }
            catch
            {
                sslCtx.Dispose();
                throw;
            }

            return sslCtx;
        }

        internal static void UpdateClientCertificate(SafeSslHandle ssl, SslAuthenticationOptions sslAuthenticationOptions)
        {
            // Disable certificate selection callback. We either got certificate or we will try to proceed without it.
            // SAFETY: To be audited
            unsafe
            {
                Interop.Ssl.SslSetClientCertCallback(ssl, 0);
            }

            if (sslAuthenticationOptions.CertificateContext == null)
            {
                return;
            }

            Debug.Assert(sslAuthenticationOptions.CertificateContext.CertificateHandle != null);
            Debug.Assert(sslAuthenticationOptions.CertificateContext.KeyHandle != null);

            int retVal;
            // SAFETY: To be audited
            unsafe
            {
                retVal = Ssl.SslUseCertificate(ssl, sslAuthenticationOptions.CertificateContext.CertificateHandle);
                if (1 != retVal)
                {
                    throw CreateSslException(SR.net_ssl_use_cert_failed);
                }

                retVal = Ssl.SslUsePrivateKey(ssl, sslAuthenticationOptions.CertificateContext.KeyHandle);
            }
            if (1 != retVal)
            {
                throw CreateSslException(SR.net_ssl_use_private_key_failed);
            }

            if (sslAuthenticationOptions.CertificateContext.IntermediateCertificates.Count > 0)
            {
                if (!Ssl.AddExtraChainCertificates(ssl, sslAuthenticationOptions.CertificateContext.IntermediateCertificates))
                {
                    throw CreateSslException(SR.net_ssl_use_cert_failed);
                }
            }
        }

        // This essentially wraps SSL* SSL_new()
        internal static SafeSslHandle AllocateSslHandle(SslAuthenticationOptions sslAuthenticationOptions)
        {
            SafeSslHandle? sslHandle = null;
            // When a TlsContext owns a long-lived SSL_CTX (set via PreallocatedSslContext)
            // we bypass the global SslContextCacheKey lookup and the TLS-resume cache hung
            // off it: the TlsContext is the resume scope. The handle is borrowed here, not
            // owned, so the conditional Dispose() in the finally below skips it.
            SafeSslContextHandle? preallocatedSslCtx = sslAuthenticationOptions.PreallocatedSslContext;
            bool cacheSslContext = preallocatedSslCtx is null
                && sslAuthenticationOptions.AllowTlsResume
                && !LocalAppContextSwitches.DisableTlsResume
                && sslAuthenticationOptions.EncryptionPolicy == EncryptionPolicy.RequireEncryption
                && sslAuthenticationOptions.CipherSuitesPolicy == null;

            if (cacheSslContext)
            {
                if (sslAuthenticationOptions.IsClient)
                {
                    // We don't support client resume on old OpenSSL versions.
                    // We don't want to try on empty TargetName or IP Address since hostname is our key.
                    // If we already have CertificateContext, then we know which cert the user wants to use and we can cache.
                    // The only client auth scenario where we can't cache is when user provides a cert callback and we don't know
                    // beforehand which cert will be used. and wan't to avoid resuming session created with different certificate.
                    if (!Interop.Ssl.Capabilities.Tls13Supported ||
                       string.IsNullOrEmpty(sslAuthenticationOptions.TargetHost) ||
                       IPAddress.IsValid(sslAuthenticationOptions.TargetHost) ||
                       (sslAuthenticationOptions.CertificateContext == null && sslAuthenticationOptions.CertSelectionDelegate != null))
                    {
                        cacheSslContext = false;
                    }
                }
                else
                {
                    // Server should always have certificate
                    Debug.Assert(sslAuthenticationOptions.CertificateContext != null);
                    if (sslAuthenticationOptions.CertificateContext == null)
                    {
                        cacheSslContext = false;
                    }
                }
            }

            // We do not touch the SSL_CTX after we create and configure SSL
            // objects, and SSL object created later in this function will keep an
            // outstanding up-ref on SSL_CTX.
            //
            // For uncached SafeSslContextHandles, the handle will be disposed and closed.
            // Cached SafeSslContextHandles are returned with increaset rent count so that
            // Dispose() here will not close the handle.
            // When a preallocated SSL_CTX is provided (TlsContext-owned), we borrow it
            // for the duration of this method without disposing — the TlsContext keeps
            // it alive across every TlsSession it produces.
            SafeSslContextHandle sslCtxHandle = preallocatedSslCtx ?? GetOrCreateSslContextHandle(sslAuthenticationOptions, cacheSslContext, cacheSslContext);
            try
            {
                sslHandle = SafeSslHandle.Create(sslCtxHandle, sslAuthenticationOptions);
                Debug.Assert(sslHandle != null, "Expected non-null return value from SafeSslHandle.Create");
                if (sslHandle.IsInvalid)
                {
                    sslHandle.Dispose();
                    throw CreateSslException(SR.net_allocate_ssl_context_failed);
                }

                if (cacheSslContext)
                {
                    // For non-cached SSL_CTX instances, we free the `sslCtxHandle`
                    // after creating the SSL instance and don't use it again. We don't
                    // access it afterwards and OpenSSL has internal refcount which
                    // keeps it alive until the last SSL using it is freed.
                    //
                    // For cached SSL_CTX instances, we want to keep an outstanding
                    // up-ref to indicate that it is in use and does not get
                    // evicted from the cache.
                    //
                    // This call should always succeed because we already
                    // increased the rent count when getting the context from
                    // the cache.
                    bool success = sslCtxHandle.TryAddRentCount();
                    Debug.Assert(success);
                    sslHandle.SslContextHandle = sslCtxHandle;
                }

                if (!sslAuthenticationOptions.AllowRsaPssPadding || !sslAuthenticationOptions.AllowRsaPkcs1Padding)
                {
                    ConfigureSignatureAlgorithms(sslHandle, sslAuthenticationOptions.AllowRsaPssPadding, sslAuthenticationOptions.AllowRsaPkcs1Padding);
                }

                if (sslAuthenticationOptions.ApplicationProtocols != null && sslAuthenticationOptions.ApplicationProtocols.Count != 0)
                {
                    if (sslAuthenticationOptions.IsClient)
                    {
                        if (Interop.Ssl.SslSetAlpnProtos(sslHandle, sslAuthenticationOptions.ApplicationProtocols) != 0)
                        {
                            throw CreateSslException(SR.net_alpn_config_failed);
                        }
                    }
                }

                if (sslAuthenticationOptions.IsClient)
                {
                    // Client side always verifies the server's certificate.
                    // SAFETY: To be audited
                    unsafe
                    {
                        Ssl.SslSetVerifyPeer(sslHandle, failIfNoPeerCert: false);
                    }

                    if (!string.IsNullOrEmpty(sslAuthenticationOptions.TargetHost) && !IPAddress.IsValid(sslAuthenticationOptions.TargetHost))
                    {
                        // Similar to windows behavior, set SNI on openssl by default for client context, ignore errors.
                        // SAFETY: To be audited
                        unsafe
                        {
                            if (!Ssl.SslSetTlsExtHostName(sslHandle, sslAuthenticationOptions.TargetHost))
                            {
                                Crypto.ErrClearError();
                            }
                        }

                        if (cacheSslContext)
                        {
                            sslCtxHandle.TrySetSession(sslHandle, sslAuthenticationOptions.TargetHost);
                        }
                    }

                    // relevant to TLS 1.3 only: if user supplied a client cert or cert callback,
                    // advertise that we are willing to send the certificate post-handshake.
                    if (sslAuthenticationOptions.CertificateContext != null ||
                        sslAuthenticationOptions.ClientCertificates?.Count > 0 ||
                        sslAuthenticationOptions.CertSelectionDelegate != null)
                    {
                        // SAFETY: To be audited
                        unsafe
                        {
                            Ssl.SslSetPostHandshakeAuth(sslHandle, 1);
                        }
                    }

                    // Set client cert callback, this will interrupt the handshake with SecurityStatusPalErrorCode.CredentialsNeeded
                    // if server actually requests a certificate.
                    // SAFETY: To be audited
                    unsafe
                    {
                        Ssl.SslSetClientCertCallback(sslHandle, 1);
                    }
                }
                else // sslAuthenticationOptions.IsServer
                {
                    if (sslAuthenticationOptions.RemoteCertRequired)
                    {
                        // When no user callback is registered, also set
                        // SSL_VERIFY_FAIL_IF_NO_PEER_CERT so that OpenSSL sends the
                        // appropriate TLS alert when the client doesn't provide a
                        // certificate.  When a callback IS registered, the application
                        // may choose to accept connections without a client certificate,
                        // so we only set SSL_VERIFY_PEER and let managed code handle it.
                        bool failIfNoPeerCert = sslAuthenticationOptions.CertValidationDelegate is null;
                        // SAFETY: To be audited
                        unsafe
                        {
                            Ssl.SslSetVerifyPeer(sslHandle, failIfNoPeerCert);
                        }
                    }

                    if (sslAuthenticationOptions.CertificateContext != null)
                    {
                        if (sslAuthenticationOptions.CertificateContext.Trust?._sendTrustInHandshake == true)
                        {
                            SslCertificateTrust trust = sslAuthenticationOptions.CertificateContext!.Trust!;
                            X509Certificate2Collection certList = (trust._trustList ?? trust._store!.Certificates);

                            Debug.Assert(certList != null);
                            const int StackAllocCertLimit = 32;
                            Span<IntPtr> handles = certList.Count <= StackAllocCertLimit ?
                                stackalloc IntPtr[StackAllocCertLimit] :
                                new IntPtr[certList.Count];

                            for (int i = 0; i < certList.Count; i++)
                            {
                                handles[i] = certList[i].Handle;
                            }

                            if (!Ssl.SslAddClientCAs(sslHandle, handles.Slice(0, certList.Count)))
                            {
                                // The method can fail only when the number of cert names exceeds the maximum capacity
                                // supported by STACK_OF(X509_NAME) structure, which should not happen under normal
                                // operation.
                                Debug.Fail("Failed to add issuer to trusted CA list.");
                            }
                        }

                        byte[]? ocspResponse = sslAuthenticationOptions.CertificateContext.GetOcspResponseNoWaiting();

                        if (ocspResponse != null)
                        {
                            Ssl.SslStapleOcsp(sslHandle, ocspResponse);
                        }
                    }
                }
            }
            finally
            {
                if (preallocatedSslCtx is null)
                {
                    sslCtxHandle.Dispose();
                }
            }

            return sslHandle;
        }

        internal static string[] GetDefaultSignatureAlgorithms()
        {
            ushort[] rawAlgs = Interop.Ssl.GetDefaultSignatureAlgorithms();

            // The mapping below is taken from STRINT_PAIR signature_tls13_scheme_list and other
            // data structures in OpenSSL source code (apps/lib/s_cb.c file).
            static string ConvertAlg(ushort rawAlg) => rawAlg switch
            {
                0x0201 => "rsa_pkcs1_sha1",
                0x0203 => "ecdsa_sha1",
                0x0401 => "rsa_pkcs1_sha256",
                0x0403 => "ecdsa_secp256r1_sha256",
                0x0501 => "rsa_pkcs1_sha384",
                0x0503 => "ecdsa_secp384r1_sha384",
                0x0601 => "rsa_pkcs1_sha512",
                0x0603 => "ecdsa_secp521r1_sha512",
                0x0708 => "sm2sig_sm3",
                0x0804 => "rsa_pss_rsae_sha256",
                0x0805 => "rsa_pss_rsae_sha384",
                0x0806 => "rsa_pss_rsae_sha512",
                0x0807 => "ed25519",
                0x0808 => "ed448",
                0x0809 => "rsa_pss_pss_sha256",
                0x080a => "rsa_pss_pss_sha384",
                0x080b => "rsa_pss_pss_sha512",
                0x081a => "ecdsa_brainpoolP256r1_sha256",
                0x081b => "ecdsa_brainpoolP384r1_sha384",
                0x081c => "ecdsa_brainpoolP512r1_sha512",
                0x0904 => "mldsa44",
                0x0905 => "mldsa65",
                0x0906 => "mldsa87",
                _ =>
                    Tls12HashName((byte)(rawAlg >> 8)) is string hashName &&
                    Tls12SignatureName((byte)rawAlg) is string sigName
                        ? $"{sigName}+{hashName}"
                        : $"0x{rawAlg:x4}" // this will cause the setter to fail, but at least we get a string representation in the log.
            };

            static string? Tls12HashName(byte raw) => raw switch
            {
                0x00 => "none",
                0x01 => "MD5",
                0x02 => "SHA1",
                0x03 => "SHA224",
                0x04 => "SHA256",
                0x05 => "SHA384",
                0x06 => "SHA512",
                _ => null
            };

            static string? Tls12SignatureName(byte raw) => raw switch
            {
                0x00 => "anonymous",
                0x01 => "RSA",
                0x02 => "DSA",
                0x03 => "ECDSA",
                _ => null
            };

            string[] result = Array.ConvertAll(rawAlgs, ConvertAlg);
            if (NetEventSource.Log.IsEnabled())
            {
                NetEventSource.Info(null, $"Default signature algorithms: {string.Join(":", result)}");
            }

            return result;
        }

        internal static void ConfigureSignatureAlgorithms(SafeSslHandle sslHandle, bool enablePss, bool enablePkcs1)
        {
            byte[] buffer = ArrayPool<byte>.Shared.Rent(512);
            try
            {
                int index = 0;

                foreach (string alg in s_defaultSigAlgs.Value)
                {
                    // includes both rsa_pss_pss_* and rsa_pss_rsae_*
                    if (alg.StartsWith("rsa_pss_", StringComparison.Ordinal) && !enablePss)
                    {
                        continue;
                    }

                    if (alg.StartsWith("rsa_pkcs1_", StringComparison.Ordinal) && !enablePkcs1)
                    {
                        continue;
                    }

                    // Ensure we have enough space for the algorithm name, separator and null terminator.
                    EnsureSize(ref buffer, index + alg.Length + 2);

                    if (index > 0)
                    {
                        buffer[index++] = (byte)':';
                    }

                    index += Encoding.UTF8.GetBytes(alg, buffer.AsSpan(index));
                }
                buffer[index] = 0; // null terminator

                int ret;
                fixed (byte* pBuffer = buffer)
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        ret = Interop.Ssl.SslSetSigalgs(sslHandle, pBuffer);
                        if (ret != 1)
                        {
                            throw CreateSslException(SR.Format(SR.net_ssl_set_sigalgs_failed, "server"));
                        }

                        ret = Interop.Ssl.SslSetClientSigalgs(sslHandle, pBuffer);
                    }
                    if (ret != 1)
                    {
                        throw CreateSslException(SR.Format(SR.net_ssl_set_sigalgs_failed, "client"));
                    }
                }
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }

            static void EnsureSize(ref byte[] buffer, int size)
            {
                if (buffer.Length < size)
                {
                    // there are a few dozen algorithms total in existence, so we don't expect the buffer to grow too large.
                    Debug.Assert(size < 10 * 1024, "The buffer should not grow too large.");

                    byte[] oldBuffer = buffer;
                    buffer = ArrayPool<byte>.Shared.Rent(buffer.Length * 2);
                    oldBuffer.AsSpan().CopyTo(buffer);
                    ArrayPool<byte>.Shared.Return(oldBuffer);
                }
            }
        }

        internal static SecurityStatusPal SslRenegotiate(SafeSslHandle sslContext, out byte[]? outputBuffer)
        {
            Ssl.SslErrorCode errorCode;
            int ret;
            // SAFETY: To be audited
            unsafe
            {
                ret = Interop.Ssl.SslRenegotiate(sslContext, out errorCode);
            }

            outputBuffer = Array.Empty<byte>();
            if (ret != 1)
            {
                Exception? ex = GetSslError(ret, errorCode);

                // OpenSSL errors surface as CryptographicException with the packed error code as the HResult;
                // one raised with an empty error queue keeps the default HResult, which decodes to -1.
                int reason = ex is CryptographicException ?
                    GetSslLibraryReason((uint)ex.HResult, isOpenSsl3: OpenSslVersionNumber() >= 0x3_00_00_00_0) :
                    -1;

                SecurityStatusPalErrorCode palErrorCode = reason switch
                {
                    279 /*SSL_R_EXTENSION_NOT_RECEIVED*/ or
                    339 /*SSL_R_NO_RENEGOTIATION*/ => SecurityStatusPalErrorCode.NoRenegotiation,
                    _ => SecurityStatusPalErrorCode.InternalError
                };

                return new SecurityStatusPal(palErrorCode, ex);
            }
            return new SecurityStatusPal(SecurityStatusPalErrorCode.OK);
        }

        internal static SecurityStatusPalErrorCode DoSslHandshake(SafeSslHandle context, ReadOnlySpan<byte> input, out int consumed, ref ProtocolToken token)
        {
            token.Size = 0;
            consumed = 0;
            Exception? handshakeException = null;

            // Drain any bytes accumulated in the OutputBio's spill from a prior call
            // (e.g. SSL_read emitting alerts before this handshake step).
            DrainOutputBioSpill(context, ref token);

            // Reserve a reasonable initial window in the outgoing token; the spill buffer
            // catches anything that doesn't fit.
            const int InitialHandshakeWindow = 4096;
            token.EnsureAvailableSpace(InitialHandshakeWindow);

            int retVal;
            int writtenToWindow;
            int spillLen;
            Ssl.SslErrorCode errorCode;

            Span<byte> outputSpan = token.AvailableSpan;
#if DEBUG
            if (s_forceBioSpill)
            {
                outputSpan = default;
            }
#endif
            fixed (byte* inputPtr = input)
            fixed (byte* outputPtr = outputSpan)
            {
                // SAFETY: To be audited
                unsafe
                {
                    retVal = Ssl.SslHandshake(
                        context,
                        inputPtr,
                        input.Length,
                        out consumed,
                        outputPtr,
                        outputSpan.Length,
                        out writtenToWindow,
                        out spillLen,
                        out errorCode);
                }
            }

            token.Size += writtenToWindow;

            if (retVal != 1)
            {
                if (errorCode == Ssl.SslErrorCode.SSL_ERROR_WANT_X509_LOOKUP)
                {
                    return SecurityStatusPalErrorCode.CredentialsNeeded;
                }

                if (errorCode == Ssl.SslErrorCode.SSL_ERROR_WANT_RETRY_VERIFY)
                {
                    // OpenSSL 3.0+ retry-verify: the certificate verification
                    // callback paused the handshake. The application owns
                    // certificate validation and must resume the handshake
                    // (by calling DoSslHandshake again) once it has a verdict.
                    return SecurityStatusPalErrorCode.CertValidationNeeded;
                }

                if (errorCode == Ssl.SslErrorCode.SSL_ERROR_SSL && context.CertificateValidationException is Exception ex)
                {
                    // Clear the OpenSSL error queue since we are using our own
                    // stored exception instead of the OpenSSL error.
                    Crypto.ErrClearError();
                    handshakeException = ex;
                    context.CertificateValidationException = null;
                }
                else if ((retVal != -1) || (errorCode != Ssl.SslErrorCode.SSL_ERROR_WANT_READ))
                {
                    Exception? innerError = GetSslError(retVal, errorCode);

                    // Handshake failed, but even if the handshake does not need to read, there may be an Alert going out.
                    // To handle that we will fall-through the block below to pull it out, and we will fail after.
                    handshakeException = new SslException(SR.Format(SR.net_ssl_handshake_failed_error, errorCode), innerError);
                }
            }

            if (spillLen > 0)
            {
                token.EnsureAvailableSpace(spillLen);
                Span<byte> spillDst = token.AvailableSpan;
                fixed (byte* spillPtr = spillDst)
                {
                    int drained;
                    // SAFETY: To be audited
                    unsafe
                    {
                        drained = Ssl.BioDrainSpill(context.OutputBio!, spillPtr, spillDst.Length);
                    }
                    token.Size += drained;
                }
            }

            if (handshakeException != null)
            {
                ExceptionDispatchInfo.Throw(handshakeException);
            }

            // in case of TLS 1.3 post-handshake authentication, SslDoHandhaske
            // may return SSL_ERROR_NONE while still expecting more data from
            // the client. Attempts to send app data in this state would result
            // in SSL_ERROR_WANT_READ from SslWrite, override the return status
            // to continue waiting for the rest of the TLS frames

            bool stateOk;
            // SAFETY: To be audited
            unsafe
            {
                if (context.IsServer && token.Size == 0 && errorCode == Ssl.SslErrorCode.SSL_ERROR_NONE && Ssl.IsSslRenegotiatePending(context))
                {
                    return SecurityStatusPalErrorCode.ContinueNeeded;
                }
                stateOk = Ssl.IsSslStateOK(context);
            }
            if (stateOk)
            {
                context.MarkHandshakeCompleted();
            }

            return stateOk ? SecurityStatusPalErrorCode.OK : SecurityStatusPalErrorCode.ContinueNeeded;
        }

        internal static Ssl.SslErrorCode Encrypt(SafeSslHandle context, ReadOnlySpan<byte> input, ref ProtocolToken outToken)
        {
            // Drain any bytes that the OutputBio may have accumulated outside of an explicit
            // write window (e.g. from a prior SSL_read that emitted alerts / KeyUpdate / etc.).
            DrainOutputBioSpill(context, ref outToken);

            // Preserve any bytes already in outToken (including those just drained from a prior SSL_read's
            // alerts / KeyUpdate output). On error we restore Size to this snapshot so those bytes are
            // still sent rather than overwritten with the partial output of a failed SSL_write.
            int preWriteSize = outToken.Size;

            // Worst-case TLS output for the user's plaintext.
            int upperBound = ComputeMaxTlsOutput(input.Length);
            outToken.EnsureAvailableSpace(upperBound);

            int retVal;
            int writtenToWindow;
            int spillLen;
            Ssl.SslErrorCode errorCode;

            Span<byte> windowSpan = outToken.AvailableSpan;
#if DEBUG
            if (s_forceBioSpill)
            {
                windowSpan = default;
            }
#endif
            fixed (byte* plaintextPtr = input)
            fixed (byte* windowPtr = windowSpan)
            {
                // SAFETY: To be audited
                unsafe
                {
                    retVal = Ssl.SslEncrypt(
                        context,
                        plaintextPtr,
                        input.Length,
                        windowPtr,
                        windowSpan.Length,
                        out writtenToWindow,
                        out spillLen,
                        out errorCode);
                }
            }

            if (retVal != input.Length)
            {
                // Drop any partial output written by the failed SSL_write but keep the drained spill bytes.
                outToken.Size = preWriteSize;
                switch (errorCode)
                {
                    // indicate end-of-file
                    case Ssl.SslErrorCode.SSL_ERROR_ZERO_RETURN:
                    case Ssl.SslErrorCode.SSL_ERROR_WANT_READ:
                        break;

                    default:
                        throw new SslException(SR.Format(SR.net_ssl_encrypt_failed, errorCode), GetSslError(retVal, errorCode));
                }

                return errorCode;
            }

            outToken.Size += writtenToWindow;

            if (spillLen > 0)
            {
                outToken.EnsureAvailableSpace(spillLen);
                Span<byte> spillDst = outToken.AvailableSpan;
                fixed (byte* spillPtr = spillDst)
                {
                    int drained;
                    // SAFETY: To be audited
                    unsafe
                    {
                        drained = Ssl.BioDrainSpill(context.OutputBio!, spillPtr, spillDst.Length);
                    }
                    outToken.Size += drained;
                }
            }

            return errorCode;
        }

        private static int ComputeMaxTlsOutput(int inputLength)
        {
            // TLS 1.3 record max plaintext = 16384 bytes. Per-record overhead is bounded by
            // OpenSSL's SSL3_RT_MAX_ENCRYPTED_OVERHEAD (256 bytes, covering record header, AEAD
            // tag, optional MAC, padding, and the inner content-type byte for TLS 1.3).
            // Always add slack for at least one record's overhead even when inputLength == 0,
            // since SSL_write of an empty buffer can still emit handshake/alert bytes.
            //
            // No overflow check is needed: SslStream chunks user writes to MaxDataSize before
            // calling EncryptMessage (see WriteAsyncChunked in SslStream.IO.cs), and on Unix
            // MaxDataSize is at most StreamSizes.Default.MaximumMessage = 32 * 1024. The
            // resulting upper bound (~33 KiB) is several orders of magnitude below int.MaxValue.
            // The assert below guards against accidentally breaking that invariant in the future.
            const int MaxExpectedInput = 32 * 1024;
            Debug.Assert(
                (uint)inputLength <= MaxExpectedInput,
                $"ComputeMaxTlsOutput: inputLength {inputLength} exceeds expected upper bound {MaxExpectedInput}; SslStream chunking invariant broken.");
            const int MaxRecordOverhead = 256;
            int records = (inputLength >> 14) + 2;
            return inputLength + (records * MaxRecordOverhead);
        }

        private static void DrainOutputBioSpill(SafeSslHandle context, ref ProtocolToken outToken)
        {
            int spillLen;
            // SAFETY: To be audited
            unsafe
            {
                Ssl.BioGetWriteResult(context.OutputBio!, out _, out spillLen);
            }
            if (spillLen <= 0)
            {
                return;
            }

            outToken.EnsureAvailableSpace(spillLen);
            Span<byte> dst = outToken.AvailableSpan;
            fixed (byte* dstPtr = dst)
            {
                int drained;
                // SAFETY: To be audited
                unsafe
                {
                    drained = Ssl.BioDrainSpill(context.OutputBio!, dstPtr, dst.Length);
                }
                outToken.Size += drained;
            }
        }

        internal static int Decrypt(
            SafeSslHandle context,
            Span<byte> input,
            Span<byte> output,
            out int leftoverOffset,
            out int leftoverLength,
            out Ssl.SslErrorCode errorCode)
        {
            int retVal;
            int consumed;
            fixed (byte* inputPtr = input)
            fixed (byte* outputPtr = output)
            {
                // SAFETY: To be audited
                unsafe
                {
                    retVal = Ssl.SslDecrypt(
                        context,
                        inputPtr,
                        input.Length,
                        out consumed,
                        outputPtr,
                        output.Length,
                        out leftoverOffset,
                        out leftoverLength,
                        out errorCode);
                }
            }
            if (retVal + leftoverLength > 0)
            {
                // The managed callers always pass exactly one full TLS frame (sized via
                // EnsureFullTlsFrameAsync). OpenSSL's SSL_read consumes whole records on
                // success, so on any successful decrypt the entire frame is consumed - the
                // input span has no residual ciphertext to forward and `consumed` is
                // not plumbed through the managed surface.
                Debug.Assert(consumed == input.Length, "Expected all input to be consumed.");
                return retVal;
            }

            switch (errorCode)
            {
                // indicate end-of-file
                case Ssl.SslErrorCode.SSL_ERROR_ZERO_RETURN:
                    break;

                case Ssl.SslErrorCode.SSL_ERROR_WANT_READ:
                    // update error code to renegotiate if renegotiate is pending, otherwise make it SSL_ERROR_WANT_READ
                    // SAFETY: To be audited
                    unsafe
                    {
                        errorCode = Ssl.IsSslRenegotiatePending(context)
                            ? Ssl.SslErrorCode.SSL_ERROR_RENEGOTIATE
                            : Ssl.SslErrorCode.SSL_ERROR_WANT_READ;
                    }
                    break;

                case Ssl.SslErrorCode.SSL_ERROR_WANT_X509_LOOKUP:
                    // This happens in TLS 1.3 when server requests post-handshake authentication
                    // but no certificate is provided by client. We can process it the same way as
                    // renegotiation on older TLS versions
                    errorCode = Ssl.SslErrorCode.SSL_ERROR_RENEGOTIATE;
                    break;

                default:
                    throw new SslException(SR.Format(SR.net_ssl_decrypt_failed, errorCode), GetSslError(retVal, errorCode));
            }

            return 0;
        }

        internal static IntPtr GetPeerCertificate(SafeSslHandle context)
        {
            // SAFETY: To be audited
            unsafe
            {
                return Ssl.SslGetPeerCertificate(context);
            }
        }

        internal static SafeSharedX509StackHandle GetPeerCertificateChain(SafeSslHandle context)
        {
            return Ssl.SslGetPeerCertChain(context);
        }

        #endregion

        #region private methods

        private static void QueryUniqueChannelBinding(SafeSslHandle context, SafeChannelBindingHandle bindingHandle)
        {
            int certHashLength;
            // SAFETY: To be audited
            unsafe
            {
                bool sessionReused = Ssl.SslSessionReused(context);
                certHashLength = context.IsServer ^ sessionReused ?
                                     Ssl.SslGetPeerFinished(context, bindingHandle.CertHashPtr, bindingHandle.Length) :
                                     Ssl.SslGetFinished(context, bindingHandle.CertHashPtr, bindingHandle.Length);
            }

            if (0 == certHashLength)
            {
                throw CreateSslException(SR.net_ssl_get_channel_binding_token_failed);
            }

            bindingHandle.SetCertHashLength(certHashLength);
        }

        [UnmanagedCallersOnly]
        internal static int CertVerifyCallback(IntPtr storeCtx, IntPtr arg)
        {
            SafeSslHandle? sslHandle = null;

            try
            {
                SslAuthenticationOptions? options;
                // SAFETY: To be audited
                unsafe
                {
                    IntPtr ssl = Ssl.X509StoreCtxGetSslPtr(storeCtx);
                    IntPtr data = Ssl.SslGetData(ssl);
                    Debug.Assert(data != IntPtr.Zero, "Expected non-null data pointer from SslGetData");
                    WeakGCHandle<SslAuthenticationOptions>.FromIntPtr(data)
                        .TryGetTarget(out options);
                }
                Debug.Assert(options != null, "Expected to get SslAuthenticationOptions from GCHandle");

                sslHandle = options!.SafeSslHandle as SafeSslHandle;
                Debug.Assert(sslHandle is not null, "Expected SslAuthenticationOptions.SafeSslHandle to be set by SafeSslHandle.Create");

                // No in-callback validator (TlsSession path): accept the certificate here so
                // the TLS handshake completes, then surface the peer cert to the caller via
                // NeedsCertificateValidation on the next ProcessHandshake. Any subsequent
                // Encrypt/Decrypt blocks until the caller posts a verdict.
                //
                // Ideally we would pause the handshake via SSL_set_retry_verify on OpenSSL 3.0+
                // so a caller's reject can emit a fatal TLS alert to the peer mid-handshake.
                // In practice SSL_set_retry_verify is not honored for peer-cert verification
                // on either client or server SSLs in current upstream OpenSSL (the callback is
                // not re-entered after SSL_do_handshake resumes). The native shim
                // CryptoNative_SslSetRetryVerify, the SafeSslHandle.RetryVerifyAttempted /
                // ExternalValidationAccepted fields, and TlsSession's PushExternalValidation-
                // VerdictToPalIfRetryVerify are kept in place as dormant infrastructure; once
                // upstream OpenSSL honors retry-verify, gate the SSL_set_retry_verify path in
                // this branch behind a version check (or feature probe) to opt into it.
                if (options.RemoteCertificateValidator is null)
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        Ssl.X509StoreCtxSetError(storeCtx, (int)Interop.Crypto.X509VerifyStatusCodeUniversal.X509_V_OK);
                    }
                    return 1;
                }

                // We need to note the number of certs in ExtraStore that were
                // provided (by the user), we will add more from the received peer
                // chain and we want to dispose only these after we perform the
                // validation.
                // TODO: this forces allocation of X509Certificate2Collection
                int preexistingExtraCertsCount = options.CertificateChainPolicy?.ExtraStore?.Count ?? 0;

                (X509Certificate2 certificate, X509Chain chain) = GetPeerCertChainFromStoreCtx(sslHandle, storeCtx, options);

                try
                {
                    ProtocolToken alertToken = default;
                    SslPolicyErrors sslPolicyErrors = SslPolicyErrors.None;
                    SslAuthenticationOptions.VerifyRemoteCertificateCallback? validator = options.RemoteCertificateValidator;
                    Debug.Assert(validator is not null, "Expected SslAuthenticationOptions.RemoteCertificateValidator to be set by SslStream or TlsSession");
                    if (validator!(certificate, chain, options.CertificateContext?.Trust, ref alertToken, ref sslPolicyErrors, out X509ChainStatusFlags chainStatus))
                    {
                        // SAFETY: To be audited
                        unsafe
                        {
                            Ssl.X509StoreCtxSetError(storeCtx, (int)Interop.Crypto.X509VerifyStatusCodeUniversal.X509_V_OK);
                        }
                        return 1;
                    }

                    sslHandle.CertificateValidationException = SslStream.CreateCertificateValidationException(options, sslPolicyErrors, chainStatus);

                    Interop.Crypto.X509VerifyStatusCodeUniversal verifyError;
                    if (options.CertValidationDelegate != null)
                    {
                        verifyError = Interop.Crypto.X509VerifyStatusCodeUniversal.X509_V_ERR_APPLICATION_VERIFICATION;
                    }
                    else
                    {
                        TlsAlertMessage alert;
                        if ((sslPolicyErrors & SslPolicyErrors.RemoteCertificateChainErrors) != SslPolicyErrors.None)
                        {
                            // the chain is disposed at this point, but the ChainStatus property is still available
                            alert = SslStream.GetAlertMessageFromChain(chain);
                        }
                        else if ((sslPolicyErrors & SslPolicyErrors.RemoteCertificateNameMismatch) != SslPolicyErrors.None)
                        {
                            alert = TlsAlertMessage.BadCertificate;
                        }
                        else
                        {
                            alert = TlsAlertMessage.CertificateUnknown;
                        }

                        // since we can't set the alert directly, we pick one of the error verify statuses
                        // which will result in the same alert being sent
                        verifyError = alert switch
                        {
                            TlsAlertMessage.BadCertificate => Interop.Crypto.X509VerifyStatusCodeUniversal.X509_V_ERR_CERT_REJECTED,
                            TlsAlertMessage.UnknownCA => Interop.Crypto.X509VerifyStatusCodeUniversal.X509_V_ERR_DEPTH_ZERO_SELF_SIGNED_CERT,
                            TlsAlertMessage.CertificateRevoked => Interop.Crypto.X509VerifyStatusCodeUniversal.X509_V_ERR_CERT_REVOKED,
                            TlsAlertMessage.CertificateExpired => Interop.Crypto.X509VerifyStatusCodeUniversal.X509_V_ERR_CERT_HAS_EXPIRED,
                            TlsAlertMessage.UnsupportedCert => Interop.Crypto.X509VerifyStatusCodeUniversal.X509_V_ERR_INVALID_PURPOSE,
                            _ => Interop.Crypto.X509VerifyStatusCodeUniversal.X509_V_ERR_CERT_REJECTED,
                        };
                    }

                    // SAFETY: To be audited
                    unsafe
                    {
                        Ssl.X509StoreCtxSetError(storeCtx, (int)verifyError);
                    }
                    return 0;
                }
                finally
                {
                    // Only cleanup certificates if no user callback was provided.
                    // When a callback is provided, users might add their own certificates to ExtraStore
                    // or keep references to certificates from ChainElements.
                    if (options.CertValidationDelegate == null)
                    {
                        // Dispose only the certificates that were added by GetRemoteCertificate
                        for (int i = preexistingExtraCertsCount; i < chain.ChainPolicy.ExtraStore.Count; i++)
                        {
                            chain.ChainPolicy.ExtraStore[i].Dispose();
                        }

                        int elementsCount = chain.ChainElements.Count;
                        for (int i = 0; i < elementsCount; i++)
                        {
                            chain.ChainElements[i].Certificate.Dispose();
                        }
                    }

                    chain.Dispose();
                }
            }
            catch (Exception ex)
            {
                if (sslHandle is not null)
                {
                    sslHandle.CertificateValidationException = ex;
                }

                // SAFETY: To be audited
                unsafe
                {
                    Ssl.X509StoreCtxSetError(storeCtx, (int)Interop.Crypto.X509VerifyStatusCodeUniversal.X509_V_ERR_UNSPECIFIED);
                }
                return 0;
            }

            static (X509Certificate2 certificate, X509Chain chain) GetPeerCertChainFromStoreCtx(SafeSslHandle sslHandle, IntPtr storeCtx, SslAuthenticationOptions options)
            {
                X509Certificate2? certificate = null;
                X509Chain chain = new X509Chain();

                using SafeX509StoreCtxHandle storeHandle = new(storeCtx, ownsHandle: false);
                if (options.CertificateChainPolicy is not null)
                {
                    chain.ChainPolicy = options.CertificateChainPolicy;
                }

                using (SafeSharedX509StackHandle chainStack = Interop.Crypto.X509StoreCtxGetSharedUntrusted(storeHandle))
                {
                    if (!chainStack.IsInvalid)
                    {
                        int count;
                        // SAFETY: To be audited
                        unsafe
                        {
                            count = Interop.Crypto.GetX509StackFieldCount(chainStack);
                        }

                        for (int i = 0; i < count; i++)
                        {
                            IntPtr certPtr;
                            // SAFETY: To be audited
                            unsafe
                            {
                                certPtr = Interop.Crypto.GetX509StackField(chainStack, i);
                            }

                            if (certPtr != IntPtr.Zero)
                            {
                                // X509Certificate2(IntPtr) calls X509_dup, so the reference is appropriately tracked.
                                X509Certificate2 chainCert;
                                // SAFETY: To be audited
                                unsafe
                                {
                                    chainCert = new X509Certificate2(certPtr);
                                }

                                if (certificate is null)
                                {
                                    // First cert in the stack is the leaf cert.
                                    certificate = chainCert;
                                    // SAFETY: To be audited
                                    unsafe
                                    {
                                        Interop.Ssl.SslUpdateOcspStaple(sslHandle, certificate.Handle);
                                    }
                                }
                                else
                                {
                                    chain.ChainPolicy.ExtraStore.Add(chainCert);
                                }
                            }
                        }
                    }
                }

                Debug.Assert(certificate != null, "Remote certificate should not be null here.");

                return (certificate, chain);
            }
        }


        [UnmanagedCallersOnly]
        private static unsafe int AlpnServerSelectCallback(IntPtr ssl, byte** outp, byte* outlen, byte* inp, uint inlen, IntPtr arg)
        {

            SslAuthenticationOptions? options;
            // SAFETY: To be audited
            unsafe
            {
                *outp = null;
                *outlen = 0;
                IntPtr sslData = Ssl.SslGetData(ssl);

                if (sslData == IntPtr.Zero)
                {
                    return Ssl.SSL_TLSEXT_ERR_ALERT_FATAL;
                }
                WeakGCHandle<SslAuthenticationOptions>.FromIntPtr(sslData)
                    .TryGetTarget(out options);
            }
            Debug.Assert(options != null, "Expected to get SslAuthenticationOptions from GCHandle");
            if (!(options?.ApplicationProtocols is List<SslApplicationProtocol> protocolList))
            {
                return Ssl.SSL_TLSEXT_ERR_ALERT_FATAL;
            }

            try
            {
                for (int i = 0; i < protocolList.Count; i++)
                {
                    // SAFETY: To be audited
                    unsafe
                    {
                        var clientList = new Span<byte>(inp, (int)inlen);
                        while (clientList.Length > 0)
                        {
                            byte length = clientList[0];
                            Span<byte> clientProto = clientList.Slice(1, length);
                            if (clientProto.SequenceEqual(protocolList[i].Protocol.Span))
                            {
                                fixed (byte* p = &MemoryMarshal.GetReference(clientProto)) *outp = p;
                                *outlen = length;
                                return Ssl.SSL_TLSEXT_ERR_OK;
                            }

                            clientList = clientList.Slice(1 + length);
                        }
                    }
                }
            }
            catch
            {
            }

            // No common application protocol was negotiated
            return Ssl.SSL_TLSEXT_ERR_ALERT_FATAL;
        }

        [UnmanagedCallersOnly]
        // Invoked from OpenSSL when new session is created.
        // We attached GCHandle to the SSL so we can find back SafeSslContextHandle holding the cache.
        // New session has refCount of 1.
        // If this function returns 0, OpenSSL will drop the refCount and discard the session.
        // If we return 1, the ownership is transferred to us and we will need to call SessionFree().
        private static int NewSessionCallback(IntPtr ssl, IntPtr session)
        {
            Debug.Assert(ssl != IntPtr.Zero);
            Debug.Assert(session != IntPtr.Zero);

            // Remember if the session used a certificate, this information is used after
            // session resumption. The pointer is not being dereferenced and the refcount
            // is not going to be manipulated.
            IntPtr ptr;
            // SAFETY: To be audited
            unsafe
            {
                IntPtr cert = Interop.Ssl.SslGetCertificate(ssl);

                // In TLS 1.3, new session tickets can be issued on resumed connections.
                // When resuming, no certificate is set on the SSL object, so inherit
                // the cert info from the current (resuming) session.
                if (cert == IntPtr.Zero && Interop.Ssl.SslSessionReused(ssl))
                {
                    IntPtr currentSession = Interop.Ssl.SslGetSession(ssl);
                    if (currentSession != IntPtr.Zero)
                    {
                        cert = Interop.Ssl.SslSessionGetData(currentSession);
                    }
                }

                Interop.Ssl.SslSessionSetData(session, cert);

                IntPtr ctx = Ssl.SslGetSslCtx(ssl);
                ptr = Ssl.SslCtxGetData(ctx);
            }
            // while SSL_CTX is kept alive by reference from SSL, the same is not true
            // for the stored GCHandle pointing to SafeSslContextHandle. The managed
            // SafeSslContextHandle may have been disposed and its GCHandle freed, in
            // which case SslCtxGetData returns IntPtr.Zero and no GCHandle should be
            // reconstructed.
            if (ptr != IntPtr.Zero)
            {
                GCHandle gch;
                byte* name;
                // SAFETY: To be audited
                unsafe
                {
                    gch = GCHandle.FromIntPtr(ptr);
                    name = Ssl.SslGetServerName(ssl);
                }
                Debug.Assert(name != null);

                SafeSslContextHandle? ctxHandle = gch.Target as SafeSslContextHandle;

                if (ctxHandle != null)
                {
                    // TLS 1.3 tickets are single-use, TLS 1.2 sessions are not, and the two
                    // need opposite caching policies.
                    // SAFETY: To be audited
                    unsafe
                    {
                        ReadOnlySpan<byte> version = MemoryMarshal.CreateReadOnlySpanFromNullTerminated(Ssl.SslGetVersion(ssl));

                        if (ctxHandle.TryAddSession(name, session, version.SequenceEqual("TLSv1.3"u8)))
                        {
                            // offered session was stored in our cache.
                            return 1;
                        }
                    }
                }
            }

            // OpenSSL will destroy session.
            return 0;
        }

        [UnmanagedCallersOnly]
        private static void RemoveSessionCallback(IntPtr ctx, IntPtr session)
        {
            Debug.Assert(ctx != IntPtr.Zero && session != IntPtr.Zero);


            GCHandle gch;
            // SAFETY: To be audited
            unsafe
            {
                IntPtr ptr = Ssl.SslCtxGetData(ctx);
                if (ptr == IntPtr.Zero)
                {
                    // Same as above, SafeSslContextHandle could be released while OpenSSL still holds reference.
                    return;
                }
                gch = GCHandle.FromIntPtr(ptr);
            }
            SafeSslContextHandle? ctxHandle = gch.Target as SafeSslContextHandle;
            if (ctxHandle == null)
            {
                return;
            }

            // SAFETY: To be audited
            unsafe
            {
                byte* name = Ssl.SessionGetHostname(session);
                Debug.Assert(name != null);
                ctxHandle.RemoveSession(name, session);
            }
        }

        [UnmanagedCallersOnly]
        private static unsafe void KeyLogCallback(IntPtr ssl, char* line)
        {
            // SAFETY: To be audited
            unsafe
            {
                ReadOnlySpan<byte> data = MemoryMarshal.CreateReadOnlySpanFromNullTerminated((byte*)line);
                SslKeyLogger.WriteLineRaw(data);
            }
        }

        private static int BioRead(SafeBioHandle bio, Span<byte> buffer, int count)
        {
            Debug.Assert(count >= 0);
            Debug.Assert(buffer.Length >= count);

            int bytes = Crypto.BioRead(bio, buffer);
            if (bytes != count)
            {
                throw CreateSslException(SR.net_ssl_read_bio_failed_error);
            }
            return bytes;
        }

        private static void BioWrite(SafeBioHandle bio, ReadOnlySpan<byte> buffer)
        {
            int bytes;
            // SAFETY: To be audited
            unsafe
            {
                bytes = Ssl.BioWrite(bio, ref MemoryMarshal.GetReference(buffer), buffer.Length);
            }
            if (bytes != buffer.Length)
            {
                throw CreateSslException(SR.net_ssl_write_bio_failed_error);
            }
        }

        // Builds the most specific inner exception available for a failed SSL_* call:
        // errno / the ERR_LIB_SYS queue entry for SSL_ERROR_SYSCALL, the error queue for
        // SSL_ERROR_SSL.
        internal static Exception? GetSslError(int result, Ssl.SslErrorCode retVal)
        {
            Exception? innerError;
            switch (retVal)
            {
                case Ssl.SslErrorCode.SSL_ERROR_SYSCALL:
                    ErrorInfo lastErrno = Sys.GetLastErrorInfo();
                    // Some I/O error occurred
                    innerError =
                        Crypto.ErrPeekError() != 0 ? Crypto.CreateOpenSslCryptographicException() : // crypto error queue not empty
                        result == 0 ? new EndOfStreamException() : // end of file that violates protocol
                        result == -1 && lastErrno.Error != Error.SUCCESS ? new IOException(lastErrno.GetErrorMessage(), lastErrno.RawErrno) : // underlying I/O error
                        null; // no additional info available
                    break;

                case Ssl.SslErrorCode.SSL_ERROR_SSL:
                    // OpenSSL failure occurred.  The error queue contains more details, when building the exception the queue will be cleared.
                    innerError = Interop.Crypto.CreateOpenSslCryptographicException();
                    break;

                default:
                    // No additional info available.
                    innerError = null;
                    break;
            }

            return innerError;
        }

        // Returns the reason code of an OpenSSL error raised by the SSL library, or -1 for an error from
        // any other library. The packing depends on the loaded OpenSSL, not on the headers the shim was
        // built with: 1.x uses lib << 24 | func << 12 | reason, 3.0 and later use lib << 23 | reason.
        // A 3.0 system (errno) error has the top bit set, so it never matches the library check.
        internal static int GetSslLibraryReason(uint error, bool isOpenSsl3)
        {
            const uint ERR_LIB_SSL = 20;

            return isOpenSsl3 ?
                ((error >> 23) == ERR_LIB_SSL ? (int)(error & 0x7F_FFFF) : -1) :
                ((error >> 24) == ERR_LIB_SSL ? (int)(error & 0xFFF) : -1);
        }

        private static void SetSslCertificate(SafeSslContextHandle contextPtr, SafeX509Handle certPtr, SafeEvpPKeyHandle keyPtr)
        {
            int retVal;
            // SAFETY: To be audited
            unsafe
            {
                retVal = Ssl.SslCtxUseCertificate(contextPtr, certPtr);

                if (1 != retVal)
                {
                    throw CreateSslException(SR.net_ssl_use_cert_failed);
                }

                retVal = Ssl.SslCtxUsePrivateKey(contextPtr, keyPtr);
            }

            if (1 != retVal)
            {
                throw CreateSslException(SR.net_ssl_use_private_key_failed);
            }

            //check private key
            // SAFETY: To be audited
            unsafe
            {
                retVal = Ssl.SslCtxCheckPrivateKey(contextPtr);
            }

            if (1 != retVal)
            {
                throw CreateSslException(SR.net_ssl_check_private_key_failed);
            }
        }

        internal static SslException CreateSslException(string message)
        {
            // Capture last error to be consistent with CreateOpenSslCryptographicException
            ulong errorVal = Crypto.ErrPeekLastError();
            Crypto.ErrClearError();
            string msg;
            // SAFETY: To be audited
            unsafe
            {
                msg = SR.Format(message, Utf8StringMarshaller.ConvertToManaged(Crypto.ErrReasonErrorString(errorVal)));
            }
            return new SslException(msg, (int)errorVal);
        }

        #endregion

        #region Internal class

        internal sealed class SslException : Exception
        {
            public SslException(string? inputMessage)
                : base(inputMessage)
            {
            }

            public SslException(string? inputMessage, Exception? ex)
                : base(inputMessage, ex)
            {
            }

            public SslException(string? inputMessage, int error)
                : this(inputMessage)
            {
                HResult = error;
            }

            public SslException(int error)
                : this(SR.Format(SR.net_generic_operation_failed, error))
            {
                HResult = error;
            }
        }

        #endregion
    }
}
