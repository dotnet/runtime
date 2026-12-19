// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Buffers;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Security;
using System.Security.Authentication;
using System.Security.Authentication.ExtendedProtection;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;

namespace System.Net.Security
{
    public partial class SslStream
    {


        private SafeFreeCredentials? _credentialsHandle;
        // Keeps a cache hit alive until SSPI has retained its own credential reference.
        private SafeFreeCredentials? _cachedCredentialsHandle;

#if TARGET_APPLE
        // on OSX, we have two implementations of SafeDeleteContext, so store a reference to the base class
        private SafeDeleteContext? _securityContext;
#else
        internal SafeDeleteSslContext? _securityContext;
#endif

        private SslConnectionInfo _connectionInfo;
        private X509Certificate? _selectedClientCertificate;
        private X509Certificate2? _remoteCertificate;
        private bool _remoteCertificateExposed;

        // -1 for uninitialized, 0 for false, 1 for true, should be accessed via IsLocalClientCertificateUsed property
        private int _localClientCertificateUsed = -1;

        // These are the MAX encrypt buffer output sizes, not the actual sizes.
        private int _headerSize = 5; //ATTN must be set to at least 5 by default
        private int _trailerSize = 16;
        private int _maxDataSize = 16354;

        private static readonly Oid s_serverAuthOid = new Oid("1.3.6.1.5.5.7.3.1", "1.3.6.1.5.5.7.3.1");
        private static readonly Oid s_clientAuthOid = new Oid("1.3.6.1.5.5.7.3.2", "1.3.6.1.5.5.7.3.2");

        //
        // Protocol properties
        //
        //   LocalServerCertificate - local certificate for server mode channel
        //   LocalClientCertificate - selected certificated used in the client channel mode otherwise null
        //   IsRemoteCertificateAvailable - true if the remote side has provided a certificate
        //   HeaderSize             - Header & trailer sizes used in the TLS stream
        //   TrailerSize -
        //
        internal X509Certificate? LocalServerCertificate
        {
            get
            {
                return _sslAuthenticationOptions.CertificateContext?.TargetCertificate;
            }
        }

        // IsLocalCertificateUsed is expensive, but it does not change during the lifetime of the SslStream except for renegotiation, so we
        // can cache the value.
        private bool IsLocalClientCertificateUsed
        {
            get
            {
                if (_localClientCertificateUsed == -1)
                {
                    _localClientCertificateUsed = CertificateValidationPal.IsLocalCertificateUsed(_credentialsHandle, _securityContext!)
                        ? 1
                        : 0;
                }

                return _localClientCertificateUsed == 1;
            }
        }

        internal X509Certificate? LocalClientCertificate
        {
            get
            {
                if (_selectedClientCertificate != null && IsLocalClientCertificateUsed)
                {
                    return _selectedClientCertificate;
                }

                return null;
            }
        }

        internal bool IsRemoteCertificateAvailable
        {
            get
            {
                return _remoteCertificate != null;
            }
        }

        internal ChannelBinding? GetChannelBinding(ChannelBindingKind kind)
        {
            ChannelBinding? result = null;
            if (_securityContext != null)
            {
                bool isServer = IsServer;
                X509Certificate2? serverCertificate = isServer ? _sslAuthenticationOptions.CertificateContext?.TargetCertificate : null;
                result = SslStreamPal.QueryContextChannelBinding(_securityContext, kind, isServer, serverCertificate);
            }

            return result;
        }

        internal int MaxDataSize
        {
            get
            {
                return _maxDataSize;
            }
        }

        internal bool IsValidContext
        {
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            get
            {
                return !(_securityContext == null || _securityContext.IsInvalid);
            }
        }

        internal bool RemoteCertRequired
        {
            get
            {
                return _sslAuthenticationOptions.RemoteCertRequired;
            }
        }

        internal void CloseContext()
        {
            if (!_remoteCertificateExposed)
            {
                _remoteCertificate?.Dispose();
                _remoteCertificate = null;
            }

            _securityContext?.Dispose();
            _credentialsHandle?.Dispose();
            ReleaseCachedCredentials();

            _sslAuthenticationOptions.Dispose();
        }

        private void ReleaseCachedCredentials() =>
            Interlocked.Exchange(ref _cachedCredentialsHandle, null)?.DangerousRelease();

        //
        // SECURITY: we open a private key container on behalf of the caller
        // and we require the caller to have permission associated with that operation.
        //
        internal static unsafe X509Certificate2? FindCertificateWithPrivateKey(object instance, bool isServer, X509Certificate certificate)
        {
            if (certificate == null)
            {
                return null;
            }

            if (NetEventSource.Log.IsEnabled())
                NetEventSource.Log.LocatingPrivateKey(certificate, instance);

            try
            {
                // Protecting from X509Certificate2 derived classes.
                X509Certificate2? certEx = MakeEx(certificate);

                if (certEx is null)
                {
                    return null;
                }

                if (certEx.HasPrivateKey)
                {
                    if (NetEventSource.Log.IsEnabled())
                        NetEventSource.Log.CertIsType2(instance);

                    return certEx;
                }

                Span<byte> certHash = stackalloc byte[SHA512.HashSizeInBytes];
                bool ret = certEx.TryGetCertHash(HashAlgorithmName.SHA512, certHash, out int written);
                Debug.Assert(ret && written == certHash.Length);

                if (!object.ReferenceEquals(certificate, certEx))
                {
                    certEx.Dispose();
                }

                // ELSE Try the MY user and machine stores for private key check.
                // For server side mode MY machine store takes priority.
                X509Certificate2? found =
                    FindCertWithPrivateKey(isServer, certHash) ??
                    FindCertWithPrivateKey(!isServer, certHash);
                if (found is not null)
                {
                    return found;
                }

                X509Certificate2? FindCertWithPrivateKey(bool isServer, ReadOnlySpan<byte> certHash)
                {
                    if (CertificateValidationPal.EnsureStoreOpened(isServer) is X509Store store)
                    {
                        X509Certificate2Collection certs = store.Certificates;
                        X509Certificate2Collection found = certs.FindByThumbprint(HashAlgorithmName.SHA512, certHash);
                        X509Certificate2? cert = null;
                        try
                        {
                            if (found.Count > 0)
                            {
                                cert = found[0];
                                if (cert.HasPrivateKey)
                                {
                                    if (NetEventSource.Log.IsEnabled())
                                    {
                                        NetEventSource.Log.FoundCertInStore(isServer, instance);
                                    }

                                    return cert;
                                }
                            }
                        }
                        finally
                        {
                            for (int i = 0; i < certs.Count; i++)
                            {
                                X509Certificate2 toDispose = certs[i];
                                if (!ReferenceEquals(toDispose, cert))
                                {
                                    toDispose.Dispose();
                                }
                            }
                        }
                    }

                    return null;
                }
            }
            catch (CryptographicException)
            {
            }

            if (NetEventSource.Log.IsEnabled())
                NetEventSource.Log.NotFoundCertInStore(instance);
            return null;
        }

        private static X509Certificate2? MakeEx(X509Certificate certificate)
        {
            Debug.Assert(certificate != null);

            if (certificate.GetType() == typeof(X509Certificate2))
            {
                return (X509Certificate2)certificate;
            }

            X509Certificate2? certificateEx = null;
            try
            {
                if (certificate.Handle != IntPtr.Zero)
                {
                    certificateEx = new X509Certificate2(certificate);
                }
            }
            catch (SecurityException) { }
            catch (CryptographicException) { }

            return certificateEx;
        }

        //
        // Get certificate_authorities list, according to RFC 5246, Section 7.4.4.
        // Used only by client SSL code, never returns null.
        //
        private string[] GetRequestCertificateAuthorities()
        {
            string[] issuers = Array.Empty<string>();

            if (IsValidContext)
            {
                issuers = CertificateValidationPal.GetRequestCertificateAuthorities(_securityContext!);
            }
            return issuers;
        }

        internal X509Certificate2? SelectClientCertificate()
        {
            X509Certificate? clientCertificate = null;        // candidate certificate that can come from the user callback or be guessed when targeting a session restart.
            X509Certificate2? selectedCert = null;            // final selected cert (ensured that it does have private key with it).
            List<X509Certificate>? filteredCerts = null;      // This is an intermediate client certs collection that try to use if no selectedCert is available yet.
            string[] issuers;                                 // This is a list of issuers sent by the server, only valid if we do know what the server cert is.

            if (_sslAuthenticationOptions.CertificateContext != null)
            {
                if (NetEventSource.Log.IsEnabled())
                    NetEventSource.Log.CertificateFromCertContext(this);

                //
                // SslStreamCertificateContext can only be constructed with a cert with a
                // private key, so we don't have to do any further processing.
                //

                _selectedClientCertificate = _sslAuthenticationOptions.CertificateContext.TargetCertificate;
                if (NetEventSource.Log.IsEnabled()) NetEventSource.Info(this, $"Selected cert = {_selectedClientCertificate}");
                return _sslAuthenticationOptions.CertificateContext.TargetCertificate;
            }
            else if (_sslAuthenticationOptions.CertSelectionDelegate != null)
            {
                if (NetEventSource.Log.IsEnabled())
                    NetEventSource.Info(this, "Calling CertificateSelectionCallback");

                X509Certificate2? remoteCert = null;
                try
                {
                    issuers = GetRequestCertificateAuthorities();
                    remoteCert = CertificateValidationPal.GetRemoteCertificate(_securityContext);
                    _sslAuthenticationOptions.ClientCertificates ??= new X509CertificateCollection();
                    clientCertificate = _sslAuthenticationOptions.CertSelectionDelegate(this, _sslAuthenticationOptions.TargetHost, _sslAuthenticationOptions.ClientCertificates, remoteCert, issuers);
                }
                finally
                {
                    remoteCert?.Dispose();
                }

                if (clientCertificate != null)
                {
                    EnsureInitialized(ref filteredCerts).Add(clientCertificate);
                    if (NetEventSource.Log.IsEnabled())
                        NetEventSource.Log.CertificateFromDelegate(this);
                }
                else
                {
                    if (_sslAuthenticationOptions.ClientCertificates == null || _sslAuthenticationOptions.ClientCertificates.Count == 0)
                    {
                        if (NetEventSource.Log.IsEnabled())
                            NetEventSource.Log.NoDelegateNoClientCert(this);
                    }
                    else
                    {
                        if (NetEventSource.Log.IsEnabled())
                            NetEventSource.Log.NoDelegateButClientCert(this);
                    }
                }
            }
            else if (_credentialsHandle == null && _sslAuthenticationOptions.ClientCertificates != null && _sslAuthenticationOptions.ClientCertificates.Count > 0)
            {
                // This is where we attempt to restart a session by picking the FIRST cert from the collection.
                // Otherwise it is either server sending a client cert request or the session is renegotiated.
                clientCertificate = _sslAuthenticationOptions.ClientCertificates[0];
                if (clientCertificate != null)
                {
                    EnsureInitialized(ref filteredCerts).Add(clientCertificate);
                }

                if (NetEventSource.Log.IsEnabled())
                    NetEventSource.Log.AttemptingRestartUsingCert(clientCertificate, this);
            }
            else if (_sslAuthenticationOptions.ClientCertificates != null && _sslAuthenticationOptions.ClientCertificates.Count > 0)
            {
                //
                // This should be a server request for the client cert sent over currently anonymous sessions.
                //
                issuers = GetRequestCertificateAuthorities();

                if (NetEventSource.Log.IsEnabled())
                {
                    if (issuers == null || issuers.Length == 0)
                    {
                        NetEventSource.Log.NoIssuersTryAllCerts(this);
                    }
                    else
                    {
                        NetEventSource.Log.LookForMatchingCerts(issuers.Length, this);
                    }
                }

                for (int i = 0; i < _sslAuthenticationOptions.ClientCertificates.Count; ++i)
                {
                    //
                    // Make sure we add only if the cert matches one of the issuers.
                    // If no issuers were sent and then try all client certs starting with the first one.
                    //
                    if (issuers != null && issuers.Length != 0)
                    {
                        X509Certificate2? certificateEx = null;
                        X509Chain? chain = null;
                        try
                        {
                            certificateEx = MakeEx(_sslAuthenticationOptions.ClientCertificates[i]);
                            if (certificateEx == null)
                            {
                                continue;
                            }

                            if (NetEventSource.Log.IsEnabled())
                                NetEventSource.Info(this, $"Root cert: {certificateEx}");

                            chain = new X509Chain();

                            chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
                            chain.ChainPolicy.VerificationFlags = X509VerificationFlags.IgnoreInvalidName;
                            chain.Build(certificateEx);
                            bool found = false;

                            //
                            // We ignore any errors happened with chain.
                            //
                            if (chain.ChainElements.Count > 0)
                            {
                                int elementsCount = chain.ChainElements.Count;
                                for (int ii = 0; ii < elementsCount; ++ii)
                                {
                                    string issuer = chain.ChainElements[ii].Certificate!.Issuer;
                                    found = Array.IndexOf(issuers, issuer) >= 0;
                                    if (found)
                                    {
                                        if (NetEventSource.Log.IsEnabled())
                                            NetEventSource.Info(this, $"Matched {issuer}");
                                        break;
                                    }
                                    if (NetEventSource.Log.IsEnabled())
                                        NetEventSource.Info(this, $"No match: {issuer}");
                                }
                            }

                            if (!found)
                            {
                                continue;
                            }
                        }
                        finally
                        {
                            if (chain != null)
                            {
                                int elementsCount = chain.ChainElements.Count;
                                for (int element = 0; element < elementsCount; element++)
                                {
                                    chain.ChainElements[element].Certificate.Dispose();
                                }

                                chain.Dispose();
                            }

                            if (certificateEx != null && (object)certificateEx != (object)_sslAuthenticationOptions.ClientCertificates[i])
                            {
                                certificateEx.Dispose();
                            }
                        }
                    }

                    if (NetEventSource.Log.IsEnabled())
                        NetEventSource.Log.SelectedCert(_sslAuthenticationOptions.ClientCertificates[i], this);

                    EnsureInitialized(ref filteredCerts).Add(_sslAuthenticationOptions.ClientCertificates[i]);
                }
            }

            clientCertificate = null;

            if (NetEventSource.Log.IsEnabled())
            {
                if (filteredCerts != null && filteredCerts.Count != 0)
                {
                    NetEventSource.Log.CertsAfterFiltering(filteredCerts.Count, this);
                    NetEventSource.Log.FindingMatchingCerts(this);
                }
                else
                {
                    NetEventSource.Log.CertsAfterFiltering(0, this);
                    NetEventSource.Info(this, "No client certificate to choose from");
                }
            }

            //
            // ATTN: When the client cert was returned by the user callback OR it was guessed AND it has no private key,
            //       THEN anonymous (no client cert) credential will be used.
            //
            // SECURITY: Accessing X509 cert Credential is disabled for semitrust.
            // We no longer need to demand for unmanaged code permissions.
            // FindCertificateWithPrivateKey should do the right demand for us.
            if (filteredCerts != null)
            {
                for (int i = 0; i < filteredCerts.Count; ++i)
                {
                    clientCertificate = filteredCerts[i];
                    if ((selectedCert = FindCertificateWithPrivateKey(this, _sslAuthenticationOptions.IsServer, clientCertificate)) != null)
                    {
                        break;
                    }

                    clientCertificate = null;
                    selectedCert = null;
                }
            }

            Debug.Assert((object?)clientCertificate == (object?)selectedCert || clientCertificate!.Equals(selectedCert), "'selectedCert' does not match 'clientCertificate'.");

            if (NetEventSource.Log.IsEnabled()) NetEventSource.Info(this, $"Selected cert = {selectedCert}");

            _selectedClientCertificate = clientCertificate;

            return selectedCert;
        }

        /*++
            AcquireCredentials - Attempts to find Client Credential
            Information, that can be sent to the server.  In our case,
            this is only Client Certificates, that we have Credential Info.

            How it works:
                case 0: Cert Selection delegate is present
                        Always use its result as the client cert answer.
                        Try to use cached credential handle whenever feasible.
                        Do not use cached anonymous creds if the delegate has returned null
                        and the collection is not empty (allow responding with the cert later).

                case 1: Certs collection is empty
                        Always use the same statically acquired anonymous SSL Credential

                case 2: Before our Connection with the Server
                        If we have a cached credential handle keyed by first X509Certificate
                        **content** in the passed collection, then we use that cached
                        credential and hoping to restart a session.

                        Otherwise create a new anonymous (allow responding with the cert later).

                case 3: After our Connection with the Server (i.e. during handshake or re-handshake)
                        The server has requested that we send it a Certificate then
                        we Enumerate a list of server sent Issuers trying to match against
                        our list of Certificates, the first match is sent to the server.

                        Once we got a cert we again try to match cached credential handle if possible.
                        This will not restart a session but helps minimizing the number of handles we create.

                In the case of an error getting a Certificate or checking its private Key we fall back
                to the behavior of having no certs, case 1.

            Returns: True if cached creds were used, false otherwise.

        --*/

        internal bool AcquireClientCredentials(ref byte[]? thumbPrint, bool newCredentialsRequested = false)
        {
            ReleaseCachedCredentials();

            // Acquire possible Client Certificate information and set it on the handle.
            bool cachedCred = false;                   // this is a return result from this method.

            X509Certificate2? selectedCert = SelectClientCertificate();

            if (newCredentialsRequested)
            {
                UpdateCertificateContext(selectedCert);

                if (SslStreamPal.TryUpdateClintCertificate(_credentialsHandle, _securityContext, _sslAuthenticationOptions))
                {
                    // If the certificate was updated we do not need to deal with the credential handle.
                    return false;
                }
            }

            SslStreamCertificateContext? certificateContextToRestore = null;
            try
            {
                // Try to locate cached creds first.
                //
                // SECURITY: selectedCert ref if not null is a safe object that does not depend on possible **user** inherited X509Certificate type.
                //
                byte[]? guessedThumbPrint = selectedCert?.GetCertHash(HashAlgorithmName.SHA512);
                SafeFreeCredentials? cachedCredentialHandle = SslSessionsCache.TryCachedCredential(
                    guessedThumbPrint,
                    _sslAuthenticationOptions.EnabledSslProtocols,
                    _sslAuthenticationOptions.IsServer,
                    _sslAuthenticationOptions.EncryptionPolicy,
                    _sslAuthenticationOptions.CertificateRevocationCheckMode != X509RevocationMode.NoCheck,
                    _sslAuthenticationOptions.AllowTlsResume,
                    sendTrustList: false,
                    _sslAuthenticationOptions.AllowRsaPssPadding,
                    _sslAuthenticationOptions.AllowRsaPkcs1Padding);
                Volatile.Write(ref _cachedCredentialsHandle, cachedCredentialHandle);

                // We can probably do some optimization here. If the selectedCert is returned by the delegate
                // we can always go ahead and use the certificate to create our credential
                // (instead of going anonymous as we do here).
                if (!newCredentialsRequested &&
                    cachedCredentialHandle == null &&
                    selectedCert != null &&
                    SslStreamPal.StartMutualAuthAsAnonymous)
                {
                    if (NetEventSource.Log.IsEnabled())
                        NetEventSource.Info(this, "Reset to anonymous session.");

                    // IIS does not renegotiate a restarted session if client cert is needed.
                    // So we don't want to reuse **anonymous** cached credential for a new SSL connection if the client has passed some certificate.
                    // The following block happens if client did specify a certificate but no cached creds were found in the cache.
                    // Since we don't restart a session the server side can still challenge for a client cert.
                    if ((object?)_selectedClientCertificate != (object?)selectedCert)
                    {
                        selectedCert.Dispose();
                    }

                    guessedThumbPrint = null;
                    selectedCert = null;
                    _selectedClientCertificate = null;
                    certificateContextToRestore = _sslAuthenticationOptions.CertificateContext;
                    _sslAuthenticationOptions.CertificateContext = null;
                }

                if (cachedCredentialHandle != null)
                {
                    if (NetEventSource.Log.IsEnabled())
                        NetEventSource.Log.UsingCachedCredential(this);
                    _credentialsHandle = cachedCredentialHandle;
                    cachedCred = true;
                    UpdateCertificateContext(selectedCert);
                }
                else
                {
                    UpdateCertificateContext(selectedCert);

                    _credentialsHandle = AcquireCredentialsHandle(_sslAuthenticationOptions, newCredentialsRequested);
                    thumbPrint = guessedThumbPrint; // Delay until here in case something above threw.
                }
            }
            finally
            {
                UpdateCertificateContext(selectedCert);
                if (certificateContextToRestore is not null)
                {
                    Debug.Assert(_sslAuthenticationOptions.CertificateContext is null);
                    _sslAuthenticationOptions.CertificateContext = certificateContextToRestore;
                }
            }

            return cachedCred;

            void UpdateCertificateContext(X509Certificate2? cert)
            {
                if (cert != null && _sslAuthenticationOptions.CertificateContext == null)
                {
                    _sslAuthenticationOptions.SetCertificateContextFromCert(cert);
                }
            }
        }

        private static List<T> EnsureInitialized<T>(ref List<T>? list) => list ??= new List<T>();

        //
        // Acquire Server Side Certificate information and set it on the class.
        //
        private bool AcquireServerCredentials(ref byte[]? thumbPrint)
        {
            ReleaseCachedCredentials();

            X509Certificate? localCertificate = null;
            X509Certificate2? selectedCert = null;
            bool cachedCred = false;

            // There are three options for selecting the server certificate. When
            // selecting which to use, we prioritize the new ServerCertSelectionDelegate
            // API. If the new API isn't used we call LocalCertSelectionCallback (for compat
            // with .NET Framework), and if neither is set we fall back to using CertificateContext.
            if (_sslAuthenticationOptions.ServerCertSelectionDelegate != null)
            {
                localCertificate = _sslAuthenticationOptions.ServerCertSelectionDelegate(this, _sslAuthenticationOptions.TargetHost);
                if (localCertificate == null)
                {
                    if (NetEventSource.Log.IsEnabled())
                        NetEventSource.Error(this, $"ServerCertSelectionDelegate returned no certificate for '{_sslAuthenticationOptions.TargetHost}'.");
                    throw new AuthenticationException(SR.net_ssl_io_no_server_cert);
                }

                if (NetEventSource.Log.IsEnabled())
                    NetEventSource.Info(this, "ServerCertSelectionDelegate selected Cert");
            }
            else if (_sslAuthenticationOptions.CertSelectionDelegate != null)
            {
                X509CertificateCollection tempCollection = new X509CertificateCollection();
                tempCollection.Add(_sslAuthenticationOptions.CertificateContext!.TargetCertificate!);
                // We pass string.Empty here to maintain strict compatibility with .NET Framework.
                localCertificate = _sslAuthenticationOptions.CertSelectionDelegate(this, string.Empty, tempCollection, null, Array.Empty<string>());
                if (localCertificate == null)
                {
                    if (NetEventSource.Log.IsEnabled())
                        NetEventSource.Error(this, $"CertSelectionDelegate returned no certificaete for '{_sslAuthenticationOptions.TargetHost}'.");
                    throw new NotSupportedException(SR.net_ssl_io_no_server_cert);
                }

                if (NetEventSource.Log.IsEnabled())
                    NetEventSource.Info(this, "CertSelectionDelegate selected Cert");
            }
            else if (_sslAuthenticationOptions.CertificateContext != null)
            {
                selectedCert = _sslAuthenticationOptions.CertificateContext.TargetCertificate;
            }

            if (selectedCert == null)
            {
                // We will get here if certificate was selected via legacy callback using X509Certificate
                // Fail immediately if no certificate was given.
                if (localCertificate == null)
                {
                    if (NetEventSource.Log.IsEnabled())
                        NetEventSource.Error(this, "Certiticate callback returned no certificaete.");
                    throw new NotSupportedException(SR.net_ssl_io_no_server_cert);
                }

                // SECURITY: Accessing X509 cert Credential is disabled for semitrust.
                // We no longer need to demand for unmanaged code permissions.
                // EnsurePrivateKey should do the right demand for us.
                selectedCert = FindCertificateWithPrivateKey(this, _sslAuthenticationOptions.IsServer, localCertificate);

                if (selectedCert == null)
                {
                    throw new NotSupportedException(SR.net_ssl_io_no_server_cert);
                }

                Debug.Assert(localCertificate.Equals(selectedCert), "'selectedCert' does not match 'localCertificate'.");
                _sslAuthenticationOptions.SetCertificateContextFromCert(selectedCert);
            }

            Debug.Assert(_sslAuthenticationOptions.CertificateContext != null);
            //
            // Note selectedCert is a safe ref possibly cloned from the user passed Cert object
            //
            byte[] guessedThumbPrint = selectedCert.GetCertHash(HashAlgorithmName.SHA512); bool sendTrustedList = _sslAuthenticationOptions.CertificateContext!.Trust?._sendTrustInHandshake ?? false;
            SafeFreeCredentials? cachedCredentialHandle = SslSessionsCache.TryCachedCredential(guessedThumbPrint,
                                                                _sslAuthenticationOptions.EnabledSslProtocols,
                                                                _sslAuthenticationOptions.IsServer,
                                                                _sslAuthenticationOptions.EncryptionPolicy,
                                                                _sslAuthenticationOptions.CertificateRevocationCheckMode != X509RevocationMode.NoCheck,
                                                                _sslAuthenticationOptions.AllowTlsResume,
                                                                sendTrustedList,
                                                                _sslAuthenticationOptions.AllowRsaPssPadding,
                                                                _sslAuthenticationOptions.AllowRsaPkcs1Padding);
            Volatile.Write(ref _cachedCredentialsHandle, cachedCredentialHandle);
            if (cachedCredentialHandle != null)
            {
                _credentialsHandle = cachedCredentialHandle;
                cachedCred = true;
            }
            else
            {
                _credentialsHandle = AcquireCredentialsHandle(_sslAuthenticationOptions);
                thumbPrint = guessedThumbPrint;
            }

            return cachedCred;
        }

        private static SafeFreeCredentials? AcquireCredentialsHandle(SslAuthenticationOptions sslAuthenticationOptions, bool newCredentialsRequested = false)
        {
            SafeFreeCredentials? cred = SslStreamPal.AcquireCredentialsHandle(sslAuthenticationOptions, newCredentialsRequested);

            if (sslAuthenticationOptions.CertificateContext != null && cred != null)
            {
                //
                // Since the SafeFreeCredentials can be cached and reused, it may happen on long running processes that some cert on
                // the chain expires and all subsequent connections would send expired intermediate certificates. Find the earliest
                // NotAfter timestamp on the chain and use it as expiration timestamp for the credentials.
                // This provides an opportunity to recreate the credentials with an alternative (and still valid)
                // certificate chain.
                //
                SslStreamCertificateContext certificateContext = sslAuthenticationOptions.CertificateContext;
                cred._expiry = GetExpiryTimestamp(certificateContext);

                if (cred._expiry < DateTime.UtcNow)
                {
                    //
                    // The CertificateContext from auth options is recreated just before creating the SafeFreeCredentials. However, in case when
                    // it was provided by the user code, it may still contain the (now expired) certificate chain. Such expiration timestamp would
                    // effectively disable caching as it would lead to creating new credentials for each connection. We attempt to recover by creating
                    // a temporary certificate context (which builds a new chain with hopefully more recent chain).
                    //
                    certificateContext = certificateContext.Duplicate();
                    cred._expiry = GetExpiryTimestamp(certificateContext);
                }

                static DateTime GetExpiryTimestamp(SslStreamCertificateContext certificateContext)
                {
                    DateTime expiry = certificateContext.TargetCertificate.NotAfter;

                    foreach (X509Certificate2 cert in certificateContext.IntermediateCertificates)
                    {
                        if (cert.NotAfter < expiry)
                        {
                            expiry = cert.NotAfter;
                        }
                    }

                    return expiry.ToUniversalTime();
                }
            }

            return cred;
        }

        //
        internal ProtocolToken NextMessage(ReadOnlySpan<byte> incomingBuffer, out int consumed)
        {
            if (!LocalAppContextSwitches.UseLegacySslStreamHandshake &&
                TryNextMessageViaTlsSession(incomingBuffer, out ProtocolToken wedged, out consumed))
            {
                if (NetEventSource.Log.IsEnabled() && wedged.Failed)
                {
                    NetEventSource.Error(this, $"Authentication failed. Status: {wedged.Status}, Exception message: {wedged.GetException()!.Message}");
                }
                return wedged;
            }

            ProtocolToken token = GenerateToken(incomingBuffer, out consumed);
            if (NetEventSource.Log.IsEnabled())
            {
                if (token.Failed)
                {
                    NetEventSource.Error(this, $"Authentication failed. Status: {token.Status}, Exception message: {token.GetException()!.Message}");
                }
            }

            return token;
        }

        private partial bool TryNextMessageViaTlsSession(ReadOnlySpan<byte> incomingBuffer, out ProtocolToken token, out int consumed);

        /*++
            GenerateToken - Called after each successive state
            in the Client - Server handshake.  This function
            generates a set of bytes that will be sent next to
            the server.  The server responds, each response,
            is pass then into this function, again, and the cycle
            repeats until successful connection, or failure.

            Input:
                input  - bytes from the wire
            Return:
                token - ProtocolToken with status and optionally buffer.
        --*/
        private ProtocolToken GenerateToken(ReadOnlySpan<byte> inputBuffer, out int consumed)
        {
            bool cachedCreds = false;
            bool sendTrustList = false;
            byte[]? thumbPrint = null;

            ProtocolToken token = default;
            token.RentBuffer = true;

            // We need to try get credentials at the beginning.
            // _credentialsHandle may be always null on some platforms but
            // _securityContext will be allocated on first call.
            bool refreshCredentialNeeded = _securityContext == null;
            try
            {
                do
                {
                    thumbPrint = null;
                    if (refreshCredentialNeeded)
                    {
                        cachedCreds = _sslAuthenticationOptions.IsServer
                                        ? AcquireServerCredentials(ref thumbPrint)
                                        : AcquireClientCredentials(ref thumbPrint);
                    }

                    if (_sslAuthenticationOptions.IsServer)
                    {
                        sendTrustList = _sslAuthenticationOptions.CertificateContext?.Trust?._sendTrustInHandshake ?? false;

                        token = SslStreamPal.AcceptSecurityContext(
                                      ref _credentialsHandle!,
                                      ref _securityContext,
                                      inputBuffer,
                                      out consumed,
                                      _sslAuthenticationOptions);
                        if (token.Status.ErrorCode == SecurityStatusPalErrorCode.HandshakeStarted)
                        {
                            token.Status = SslStreamPal.SelectApplicationProtocol(
                                        _credentialsHandle!,
                                        _securityContext!,
                                        _sslAuthenticationOptions,
                                        _lastFrame.RawApplicationProtocols);

                            if (token.Status.ErrorCode == SecurityStatusPalErrorCode.OK)
                            {
                                token = SslStreamPal.AcceptSecurityContext(
                                        ref _credentialsHandle!,
                                        ref _securityContext,
                                        ReadOnlySpan<byte>.Empty,
                                        out _,
                                        _sslAuthenticationOptions);
                            }
                        }
                    }
                    else
                    {
                        string hostName = TargetHostNameHelper.NormalizeHostName(_sslAuthenticationOptions.TargetHost);
                        token = SslStreamPal.InitializeSecurityContext(
                                       ref _credentialsHandle!,
                                       ref _securityContext,
                                       hostName,
                                       inputBuffer,
                                       out consumed,
                                       _sslAuthenticationOptions);

                        if (token.Status.ErrorCode == SecurityStatusPalErrorCode.CredentialsNeeded)
                        {
                            if (NetEventSource.Log.IsEnabled())
                                NetEventSource.Info(this, "InitializeSecurityContext() returned 'CredentialsNeeded'.");

                            refreshCredentialNeeded = true;
                            cachedCreds = AcquireClientCredentials(ref thumbPrint, newCredentialsRequested: true);

                            token = SslStreamPal.InitializeSecurityContext(
                                       ref _credentialsHandle!,
                                       ref _securityContext,
                                       hostName,
                                       ReadOnlySpan<byte>.Empty,
                                       out _,
                                       _sslAuthenticationOptions);
                        }
                    }

#if TARGET_APPLE
                    if (token.Status.ErrorCode == SecurityStatusPalErrorCode.CertValidationNeeded)
                    {
                        token = VerifyRemoteCertificateAndGenerateNextToken(token);
                    }
#endif
                } while (cachedCreds && _credentialsHandle == null);
            }
            finally
            {
                ReleaseCachedCredentials();
                if (refreshCredentialNeeded)
                {
                    //
                    // Assuming the ISC or ASC has referenced the credential,
                    // we want to call dispose so to decrement the effective ref count.
                    //
                    _credentialsHandle?.Dispose();

                    //
                    // This call may bump up the credential reference count further.
                    // Note that thumbPrint is retrieved from a safe cert object that was possible cloned from the user passed cert.
                    //
                    if (!cachedCreds && _securityContext != null && !_securityContext.IsInvalid && _credentialsHandle != null && !_credentialsHandle.IsInvalid)
                    {
                        SslSessionsCache.CacheCredential(
                            _credentialsHandle,
                            thumbPrint,
                            _sslAuthenticationOptions.EnabledSslProtocols,
                            _sslAuthenticationOptions.IsServer,
                            _sslAuthenticationOptions.EncryptionPolicy,
                            _sslAuthenticationOptions.CertificateRevocationCheckMode != X509RevocationMode.NoCheck,
                            _sslAuthenticationOptions.AllowTlsResume,
                            sendTrustList,
                            _sslAuthenticationOptions.AllowRsaPssPadding,
                            _sslAuthenticationOptions.AllowRsaPkcs1Padding);
                    }
                }
            }

            return token;
        }

#if TARGET_APPLE
        private ProtocolToken VerifyRemoteCertificateAndGenerateNextToken(ProtocolToken token)
        {
            // SecureTransport pauses the handshake (errSSL{Server,Client}AuthCompleted) before
            // any bytes are produced for the next handshake flight, so the pending-writes buffer
            // drained into token should be empty here. Assert to catch any future regression
            // that would silently drop handshake bytes.
            Debug.Assert(token.Size == 0, "Expected empty payload at CertValidationNeeded pause; dropping non-empty payload would lose handshake bytes.");
            token.ReleasePayload();

            ProtocolToken alertToken = default;
            SslPolicyErrors sslPolicyErrors = SslPolicyErrors.None;

            if (!VerifyRemoteCertificate(_sslAuthenticationOptions.CertificateContext?.Trust, ref alertToken, ref sslPolicyErrors, out X509ChainStatusFlags chainStatus))
            {
                alertToken.Status = new SecurityStatusPal(SecurityStatusPalErrorCode.CertValidationFailed, CreateCertificateValidationException(_sslAuthenticationOptions, sslPolicyErrors, chainStatus));
                return alertToken;
            }

            return GenerateToken(ReadOnlySpan<byte>.Empty, out _);
        }
#endif

        internal ProtocolToken Renegotiate()
        {
            Debug.Assert(_securityContext != null);

            return SslStreamPal.Renegotiate(
                                      ref _credentialsHandle!,
                                      ref _securityContext,
                                      _sslAuthenticationOptions);
        }

        /*++
            ProcessHandshakeSuccess -
               Called on successful completion of Handshake -
               used to set header/trailer sizes for encryption use

            Fills in the information about established protocol
        --*/
        internal void ProcessHandshakeSuccess()
        {
            SslStreamPal.QueryContextStreamSizes(_securityContext!, out StreamSizes streamSizes);

            _headerSize = streamSizes.Header;
            _trailerSize = streamSizes.Trailer;
            _maxDataSize = streamSizes.MaximumMessage;
            Debug.Assert(_maxDataSize > 0);

            SslStreamPal.QueryContextConnectionInfo(_securityContext!, ref _connectionInfo);
#if DEBUG
            if (NetEventSource.Log.IsEnabled())
            {
                // This keeps the property alive only for tests via reflection
                // Otherwise it could be optimized out as it is not used by production code.
                NetEventSource.Info(this, $"TLS resumed {_connectionInfo.TlsResumed}");
            }
#endif
        }

        private ProtocolToken EncryptData(ReadOnlyMemory<byte> buffer)
        {
            ThrowIfExceptionalOrNotAuthenticated();

            lock (_handshakeLock)
            {
                if (_handshakeWaiter != null)
                {
                    ProtocolToken waitToken = default;
                    // avoid waiting under lock.
                    waitToken.Status = new SecurityStatusPal(SecurityStatusPalErrorCode.TryAgain);
                    return waitToken;
                }

                if (NetEventSource.Log.IsEnabled()) NetEventSource.DumpBuffer(this, buffer.Span);

                ProtocolToken token = SslStreamPal.EncryptMessage(
                    _securityContext!,
                    buffer,
                    _headerSize,
                    _trailerSize);

                if (token.Status.ErrorCode != SecurityStatusPalErrorCode.OK)
                {
                    if (NetEventSource.Log.IsEnabled()) NetEventSource.Error(this, $"ERROR {token.Status}");
                }

                return token;
            }
        }

        // On some platforms, the platform APIs decrypt in-place via single
        // call (Schannel), while others have separate write-ciphertext +
        // read-plaintext primitives. To allow the most efficient thing (copying
        // plaintext straight to the `destination` buffer provided by the
        // SslStream caller) on platforms that support it, the contract of this
        // method is as follows:
        //  - After the call, first `bytesWritten` bytes of `destination` contain decrypted plaintext
        //  - Rest of the decrypted plaintext, if any, is stored in `_buffer.DecryptedSpan`.
        private SecurityStatusPal DecryptData(int frameSize, Span<byte> destination, out int bytesWritten)
        {
            SecurityStatusPal status;

            lock (_handshakeLock)
            {
                ThrowIfExceptionalOrNotAuthenticated();

                status = SslStreamPal.DecryptMessage(
                    _securityContext!,
                    _buffer.EncryptedSpanSliced(frameSize),
                    destination,
                    out bytesWritten,
                    out int leftoverOffset,
                    out int leftoverLength);

                _buffer.OnDecrypted(leftoverOffset, leftoverLength, frameSize);

                if (NetEventSource.Log.IsEnabled() && status.ErrorCode == SecurityStatusPalErrorCode.OK)
                {
                    if (bytesWritten > 0)
                    {
                        NetEventSource.DumpBuffer(this, destination.Slice(0, bytesWritten));
                    }

                    if (_buffer.DecryptedSpan.Length > 0)
                    {
                        NetEventSource.DumpBuffer(this, _buffer.DecryptedSpan);
                    }
                }

                if (status.ErrorCode == SecurityStatusPalErrorCode.Renegotiate)
                {
                    // The status indicates that the peer or TLS implementation requires additional
                    // handshake/session processing. In practice, there can be other reasons too,
                    // like TLS1.3 session creation or alert handling. We need to pass the data to
                    // the underlying security provider and it is not safe to do parallel write any
                    // more as that can change TLS state and the EncryptData() can fail in strange ways.

                    // To handle this we call DecryptData() under lock and we create TCS waiter.
                    // EncryptData() checks that under same lock and if it exist it will not call low-level crypto.
                    // Instead it will wait synchronously or asynchronously and it will try again after the wait.
                    // The result will be set when ReplyOnReAuthenticationAsync() is finished e.g. lsass business is over.
                    // If that happen before EncryptData() runs, _handshakeWaiter will be set to null
                    // and EncryptData() will work normally e.g. no waiting, just exclusion with DecryptData()

                    if (_sslAuthenticationOptions.AllowRenegotiation || SslProtocol == SslProtocols.Tls13 || _nestedAuth != NestedState.StreamNotInUse)
                    {
                        // create TCS only if we plan to proceed. If not, we will throw later outside of the lock.
                        // Tls1.3 does not have renegotiation. However on Windows this error code is used
                        // for session management e.g. anything lsass needs to see.
                        // We also allow it when explicitly requested using RenegotiateAsync().
                        _handshakeWaiter = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    }
                }
            }

            return status;
        }

        /*++
            VerifyRemoteCertificate - Validates the content of a Remote Certificate

            checkCRL if true, checks the certificate revocation list for validity.
            checkCertName, if true checks the CN field of the certificate
        --*/

        //This method validates a remote certificate.
        internal bool VerifyRemoteCertificate(SslCertificateTrust? trust, ref ProtocolToken alertToken, ref SslPolicyErrors sslPolicyErrors, out X509ChainStatusFlags chainStatus)
        {
            // We need to note the number of certs in ExtraStore that were
            // provided (by the user), we will add more from the received peer
            // chain and we want to dispose only these after we perform the
            // validation.
            // TODO: this forces allocation of X509Certificate2Collection
            int preexistingExtraCertsCount = _sslAuthenticationOptions.CertificateChainPolicy?.ExtraStore?.Count ?? 0;

            X509Chain? chain = null;
            bool certificateValidationSkippedOnResume = false;

            try
            {
                X509Certificate2? certificate = CertificateValidationPal.GetRemoteCertificate(_securityContext, ref chain, _sslAuthenticationOptions.CertificateChainPolicy);

                return VerifyRemoteCertificateCore(
                    this,
                    !_isRenego && !_isReAuthentication,
                    _sslAuthenticationOptions,
                    _securityContext,
                    ref _remoteCertificate,
                    ref _connectionInfo,
                    certificate,
                    chain,
                    trust,
                    ref alertToken,
                    ref sslPolicyErrors,
                    out chainStatus,
                    out certificateValidationSkippedOnResume,
                    peerCertificateChain: null,
                    cloneCertificateChainPolicy: false);
            }
            finally
            {
                // At least on Win2k server the chain is found to have dependencies on the original cert context.
                // So it should be closed first.

                if (chain != null)
                {
                    // Only cleanup certificates if no user callback was provided.
                    // When a callback is provided, users might add their own certificates to ExtraStore
                    // or keep references to certificates from ChainElements.
                    // On a resumed handshake we skip the callback entirely (see the resumption shortcut
                    // in VerifyRemoteCertificateCore), so nothing else adopts the peer-sent intermediates
                    // GetRemoteCertificate appended; dispose them here even when a callback is configured
                    // to avoid leaking X509Certificate2 handles across repeated resumptions.
                    if (_sslAuthenticationOptions.CertValidationDelegate == null || certificateValidationSkippedOnResume)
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
        }

        internal bool VerifyRemoteCertificate(
            X509Certificate2? certificate,
            X509Chain? chain,
            SslCertificateTrust? trust,
            ref ProtocolToken alertToken,
            ref SslPolicyErrors sslPolicyErrors,
            out X509ChainStatusFlags chainStatus)
        {
            return VerifyRemoteCertificateCore(
                this,
                !_isRenego && !_isReAuthentication,
                _sslAuthenticationOptions,
                _securityContext,
                ref _remoteCertificate,
                ref _connectionInfo,
                certificate,
                chain,
                trust,
                ref alertToken,
                ref sslPolicyErrors,
                out chainStatus,
                out _,
                peerCertificateChain: null,
                cloneCertificateChainPolicy: false);
        }

        internal static bool VerifyRemoteCertificateCore(
            object sender,
            bool isInitialHandshake,
            SslAuthenticationOptions sslAuthenticationOptions,
#if TARGET_APPLE
            SafeDeleteContext? securityContext,
#else
            SafeDeleteSslContext? securityContext,
#endif
            ref X509Certificate2? remoteCertificateSlot,
            ref SslConnectionInfo connectionInfo,
            X509Certificate2? certificate,
            X509Chain? chain,
            SslCertificateTrust? trust,
            ref ProtocolToken alertToken,
            ref SslPolicyErrors sslPolicyErrors,
            out X509ChainStatusFlags chainStatus,
            out bool certificateValidationSkippedOnResume,
            X509Certificate2Collection? peerCertificateChain,
            bool cloneCertificateChainPolicy)
        {
            chainStatus = X509ChainStatusFlags.NoError;
            certificateValidationSkippedOnResume = false;

            bool success = false;

            RemoteCertificateValidationCallback? remoteCertValidationCallback = sslAuthenticationOptions.CertValidationDelegate;

            if (remoteCertificateSlot != null &&
                certificate != null &&
                certificate.RawDataMemory.Span.SequenceEqual(remoteCertificateSlot.RawDataMemory.Span))
            {
                // This is renegotiation or TLS 1.3 post-handshake auth and the (remote) certificate did not change.
                // Revalidating the same certificate MAY fail for a couple of reasons (expiration, revocation,
                // change in system trust, ...), but we have already established trust on this particular
                // connection to even get this far.
                certificate.Dispose();
                return true;
            }

            // Identity of "this validation configuration accepted this peer certificate". Computed only
            // for initial handshakes; used below both to decide whether a resumed session may skip
            // validation and to record a successful full validation.
            ValidatedPeerKey? validatedPeerKey = null;
            if (certificate != null &&
                isInitialHandshake &&
                !LocalAppContextSwitches.RevalidateCertificateOnTlsResume)
            {
                validatedPeerKey = ValidatedPeerKey.Create(sslAuthenticationOptions, trust, certificate);
            }

            if (validatedPeerKey is ValidatedPeerKey resumeKey &&
                connectionInfo.TlsResumed &&
                ValidatedPeerCache.Contains(resumeKey))
            {
                // A TLS session (OpenSSL SSL_CTX ticket keys / client session cache, or the SChannel
                // session cache) can be shared by SslStream instances whose validation configuration
                // differs, and on some platforms a session is cached before the managed validation of
                // the full handshake has run (so a session whose certificate was rejected can still be
                // resumed). The resumption therefore says nothing about whether *this* stream's policy
                // accepts the peer. Validation is skipped only when this exact validation configuration
                // has already accepted this exact peer certificate in a full validation in this process;
                // otherwise the certificate is validated below as for a full handshake.
                // The initial TLS handshake was a resumption via an abbreviated handshake. The
                // peer did not send its certificate again; its identity was established and
                // validated during the original full handshake that produced the session ticket
                // / session id. Common TLS stacks (e.g. OpenSSL, SChannel) do not re-run
                // certificate verification on resumption, so by default neither do we: adopt the
                // cached peer certificate for the RemoteCertificate property but skip rebuilding
                // the chain and invoking the user validation callback. Set the
                // System.Net.Security.RevalidateCertificateOnTlsResume switch to opt back into
                // re-validating the peer certificate on every resumption.
                //
                // This shortcut is gated on the initial handshake: during renegotiation or
                // TLS 1.3 post-handshake authentication the peer can present a new certificate,
                // which must always be validated (the identical-certificate case above is handled
                // separately).
                remoteCertificateSlot = certificate;
                certificateValidationSkippedOnResume = true;
                if (NetEventSource.Log.IsEnabled())
                {
                    NetEventSource.Info(sender, "Skipping remote certificate validation on resumed TLS session.");
                }
                return true;
            }

            // don't assign to remoteCertificateSlot yet, this prevents weird exceptions if SslStream is disposed in parallel with X509Chain building

            if (certificate == null)
            {
                if (NetEventSource.Log.IsEnabled() && sslAuthenticationOptions.RemoteCertRequired)
                {
                    NetEventSource.Error(sender, $"Remote certificate required, but no remote certificate received");
                }
                sslPolicyErrors |= SslPolicyErrors.RemoteCertificateNotAvailable;
            }
            else
            {
                chain ??= new X509Chain();

                if (sslAuthenticationOptions.CertificateChainPolicy != null)
                {
                    chain.ChainPolicy = cloneCertificateChainPolicy
                        ? sslAuthenticationOptions.CertificateChainPolicy.Clone()
                        : sslAuthenticationOptions.CertificateChainPolicy;
                }
                else
                {
                    chain.ChainPolicy.RevocationMode = sslAuthenticationOptions.CertificateRevocationCheckMode;
                    chain.ChainPolicy.RevocationFlag = X509RevocationFlag.ExcludeRoot;

                    if (sslAuthenticationOptions.IsServer && !LocalAppContextSwitches.EnableServerAiaDownloads)
                    {
                        chain.ChainPolicy.DisableCertificateDownloads = true;
                    }

                    if (trust != null)
                    {
                        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
                        if (trust._store != null)
                        {
                            chain.ChainPolicy.CustomTrustStore.AddRange(trust._store.Certificates);
                        }
                        if (trust._trustList != null)
                        {
                            chain.ChainPolicy.CustomTrustStore.AddRange(trust._trustList);
                        }
                    }
                }

                if (peerCertificateChain is { Count: > 0 })
                {
                    chain.ChainPolicy.ExtraStore.AddRange(peerCertificateChain);
                }

                // set ApplicationPolicy unless already provided.
                if (chain.ChainPolicy.ApplicationPolicy.Count == 0)
                {
                    // Authenticate the remote party: (e.g. when operating in server mode, authenticate the client).
                    chain.ChainPolicy.ApplicationPolicy.Add(sslAuthenticationOptions.IsServer ? s_clientAuthOid : s_serverAuthOid);
                }

                sslPolicyErrors |= CertificateValidationPal.VerifyCertificateProperties(
                    securityContext!,
                    chain,
                    certificate,
                    sslAuthenticationOptions.CheckCertName,
                    sslAuthenticationOptions.IsServer,
                    TargetHostNameHelper.NormalizeHostName(sslAuthenticationOptions.TargetHost));
            }

            remoteCertificateSlot = certificate;

            if (remoteCertValidationCallback != null)
            {
                // Ensure connection info is populated before calling the user callback,
                // which may access properties like SslProtocol or CipherAlgorithm.
                // During inline cert validation the handshake hasn't completed yet, so
                // connectionInfo may not have been set by ProcessHandshakeSuccess.
                if (connectionInfo.Protocol == 0 && securityContext is not null
#if TARGET_ANDROID
                    && CanQueryConnectionInfoDuringCertificateValidation()
#endif
                    )
                {
                    SslStreamPal.QueryContextConnectionInfo(securityContext, ref connectionInfo);
                }

                success = remoteCertValidationCallback(sender, certificate, chain, sslPolicyErrors);
            }
            else
            {
                if (!sslAuthenticationOptions.RemoteCertRequired)
                {
                    sslPolicyErrors &= ~SslPolicyErrors.RemoteCertificateNotAvailable;
                }

                success = sslPolicyErrors == SslPolicyErrors.None;
            }

            if (NetEventSource.Log.IsEnabled())
            {
                LogCertificateValidation(sender, remoteCertValidationCallback, sslPolicyErrors, success, chain);
                NetEventSource.Info(sender, $"Cert validation, remote cert = {remoteCertificateSlot}");
            }

            if (!success)
            {
#pragma warning disable CS0162 // unreachable code detected (compile time const)
                if (SslStreamPal.CanGenerateCustomAlertsForContext(securityContext) && !SslStreamPal.CertValidationInCallback && sender is SslStream sslStream)
                {
                    sslStream.CreateFatalHandshakeAlertToken(sslPolicyErrors, chain!, ref alertToken);
                }
#pragma warning restore CS0162 // unreachable code detected (compile time const)

                if (chain != null)
                {
                    foreach (X509ChainStatus status in chain.ChainStatus)
                    {
                        chainStatus |= status.Status;
                    }
                }
            }

            if (success && validatedPeerKey is ValidatedPeerKey acceptedKey)
            {
                ValidatedPeerCache.Add(acceptedKey);
            }

            return success;
        }

        // Key for "a validation configuration accepted a peer certificate". The callback is compared
        // with Delegate.Equals (same target and method); everything else that influences the outcome of
        // VerifyRemoteCertificateCore is folded into a SHA-256 fingerprint together with the peer
        // certificate. A configuration that differs in any of these gets its own key and is revalidated.
        private readonly struct ValidatedPeerKey : IEquatable<ValidatedPeerKey>
        {
            private readonly RemoteCertificateValidationCallback? _callback;
            private readonly byte[] _fingerprint;
            private readonly int _hashCode;

            private ValidatedPeerKey(RemoteCertificateValidationCallback? callback, byte[] fingerprint)
            {
                _callback = callback;
                _fingerprint = fingerprint;
                _hashCode = HashCode.Combine(callback, BitConverter.ToInt32(fingerprint, 0));
            }

            public static ValidatedPeerKey Create(SslAuthenticationOptions options, SslCertificateTrust? trust, X509Certificate2 peerCertificate)
            {
                using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                Span<byte> scratch = stackalloc byte[8];

                void AddInt64(IncrementalHash h, Span<byte> s, long value)
                {
                    BitConverter.TryWriteBytes(s, value);
                    h.AppendData(s);
                }

                void AddString(IncrementalHash h, Span<byte> s, string? value)
                {
                    AddInt64(h, s, value is null ? -1 : value.Length);
                    if (value is not null)
                    {
                        h.AppendData(System.Text.Encoding.UTF8.GetBytes(value));
                    }
                }

                void AddCollection(IncrementalHash h, Span<byte> s, X509Certificate2Collection? certs)
                {
                    AddInt64(h, s, certs is null ? -1 : certs.Count);
                    if (certs is not null)
                    {
                        foreach (X509Certificate2 c in certs)
                        {
                            h.AppendData(c.GetCertHash(HashAlgorithmName.SHA256));
                        }
                    }
                }

                AddInt64(hash, scratch, options.IsServer ? 1 : 0);
                AddInt64(hash, scratch, options.CheckCertName ? 1 : 0);
                AddInt64(hash, scratch, options.RemoteCertRequired ? 1 : 0);
                AddInt64(hash, scratch, (long)options.CertificateRevocationCheckMode);
                AddString(hash, scratch, options.IsServer ? null : TargetHostNameHelper.NormalizeHostName(options.TargetHost));

                X509ChainPolicy? policy = options.CertificateChainPolicy;
                AddInt64(hash, scratch, policy is null ? 0 : 1);
                if (policy is not null)
                {
                    AddInt64(hash, scratch, (long)policy.TrustMode);
                    AddInt64(hash, scratch, (long)policy.RevocationMode);
                    AddInt64(hash, scratch, (long)policy.RevocationFlag);
                    AddInt64(hash, scratch, (long)policy.VerificationFlags);
                    AddInt64(hash, scratch, policy.DisableCertificateDownloads ? 1 : 0);
                    AddInt64(hash, scratch, policy.VerificationTimeIgnored ? 1 : policy.VerificationTime.Ticks);
                    AddInt64(hash, scratch, policy.ApplicationPolicy.Count);
                    foreach (Oid oid in policy.ApplicationPolicy)
                    {
                        AddString(hash, scratch, oid.Value);
                    }
                    AddInt64(hash, scratch, policy.CertificatePolicy.Count);
                    foreach (Oid oid in policy.CertificatePolicy)
                    {
                        AddString(hash, scratch, oid.Value);
                    }
                    AddCollection(hash, scratch, policy.CustomTrustStore);
                }

                AddInt64(hash, scratch, trust is null ? 0 : 1);
                if (trust is not null)
                {
                    AddString(hash, scratch, trust._store?.Name);
                    AddInt64(hash, scratch, trust._store is null ? -1 : (long)trust._store.Location);
                    AddCollection(hash, scratch, trust._trustList);
                }

                hash.AppendData(peerCertificate.RawDataMemory.Span);
                return new ValidatedPeerKey(options.CertValidationDelegate, hash.GetHashAndReset());
            }

            public bool Equals(ValidatedPeerKey other) =>
                Equals(_callback, other._callback) &&
                _fingerprint.AsSpan().SequenceEqual(other._fingerprint);

            public override bool Equals(object? obj) => obj is ValidatedPeerKey other && Equals(other);

            public override int GetHashCode() => _hashCode;
        }

        // Process-wide, bounded record of (validation configuration, peer certificate) pairs that passed
        // a full validation. Bounded so that per-connection callback delegates cannot grow it without limit.
        private static class ValidatedPeerCache
        {
            private const int MaxEntries = 4096;
            private static readonly System.Collections.Concurrent.ConcurrentDictionary<ValidatedPeerKey, byte> s_entries = new();
            private static int s_count;

            public static bool Contains(ValidatedPeerKey key) => s_entries.ContainsKey(key);

            public static void Add(ValidatedPeerKey key)
            {
                if (s_entries.TryAdd(key, 0) && Interlocked.Increment(ref s_count) > MaxEntries)
                {
                    s_entries.Clear();
                    Volatile.Write(ref s_count, 0);
                }
            }
        }

        private void CreateFatalHandshakeAlertToken(SslPolicyErrors sslPolicyErrors, X509Chain? chain, ref ProtocolToken alertToken)
        {
            TlsAlertMessage alertMessage;

            switch (sslPolicyErrors)
            {
                case SslPolicyErrors.RemoteCertificateChainErrors:
                    Debug.Assert(chain != null);
                    alertMessage = GetAlertMessageFromChain(chain!);
                    break;
                case SslPolicyErrors.RemoteCertificateNameMismatch:
                    alertMessage = TlsAlertMessage.BadCertificate;
                    break;
                case SslPolicyErrors.RemoteCertificateNotAvailable:
                default:
                    alertMessage = TlsAlertMessage.CertificateUnknown;
                    break;
            }

            if (NetEventSource.Log.IsEnabled())
                NetEventSource.Info(this, $"alertMessage:{alertMessage}");

            SecurityStatusPal status;
            status = SslStreamPal.ApplyAlertToken(_securityContext, TlsAlertType.Fatal, alertMessage);

            if (status.ErrorCode != SecurityStatusPalErrorCode.OK)
            {
                if (NetEventSource.Log.IsEnabled())
                    NetEventSource.Info(this, $"ApplyAlertToken() returned {status.ErrorCode}");

                if (status.Exception != null)
                {
                    ExceptionDispatchInfo.Throw(status.Exception);
                }
            }

#if TARGET_APPLE
            if (_securityContext is not null && !SslStreamPal.IsAsyncSecurityContext(_securityContext))
            {
                byte[] alertFrame = TlsFrameHelper.CreateAlertFrame(_lastFrame.Header.Version, (TlsAlertDescription)alertMessage);
                if (alertFrame.Length != 0)
                {
                    alertToken.SetPayload(alertFrame);
                    return;
                }
            }
#endif
            alertToken = GenerateAlertToken();
        }

        private ProtocolToken CreateShutdownToken()
        {
            SecurityStatusPal status;
            status = SslStreamPal.ApplyShutdownToken(_securityContext!);

            if (status.ErrorCode != SecurityStatusPalErrorCode.OK)
            {
                if (NetEventSource.Log.IsEnabled())
                    NetEventSource.Info(this, $"ApplyAlertToken() returned {status.ErrorCode}");

                if (status.Exception != null)
                {
                    ExceptionDispatchInfo.Throw(status.Exception);
                }

                return default;
            }

            return GenerateToken(default, out _);
        }

        private ProtocolToken GenerateAlertToken()
        {
            return GenerateToken(default, out _);
        }

        internal static TlsAlertMessage GetAlertMessageFromChain(X509Chain chain)
        {
            foreach (X509ChainStatus chainStatus in chain.ChainStatus)
            {
                if (chainStatus.Status == X509ChainStatusFlags.NoError)
                {
                    continue;
                }

                if ((chainStatus.Status &
                    (X509ChainStatusFlags.UntrustedRoot | X509ChainStatusFlags.PartialChain |
                     X509ChainStatusFlags.Cyclic)) != 0)
                {
                    return TlsAlertMessage.UnknownCA;
                }

                if ((chainStatus.Status &
                    (X509ChainStatusFlags.Revoked | X509ChainStatusFlags.OfflineRevocation)) != 0)
                {
                    return TlsAlertMessage.CertificateRevoked;
                }

                if ((chainStatus.Status &
                    (X509ChainStatusFlags.CtlNotTimeValid | X509ChainStatusFlags.NotTimeNested |
                     X509ChainStatusFlags.NotTimeValid)) != 0)
                {
                    return TlsAlertMessage.CertificateExpired;
                }

                if ((chainStatus.Status & X509ChainStatusFlags.CtlNotValidForUsage) != 0)
                {
                    return TlsAlertMessage.UnsupportedCert;
                }

                if ((chainStatus.Status &
                    (X509ChainStatusFlags.CtlNotSignatureValid | X509ChainStatusFlags.InvalidExtension |
                     X509ChainStatusFlags.NotSignatureValid | X509ChainStatusFlags.InvalidPolicyConstraints |
                     X509ChainStatusFlags.NoIssuanceChainPolicy | X509ChainStatusFlags.NotValidForUsage)) != 0)
                {
                    return TlsAlertMessage.BadCertificate;
                }

                // All other errors:
                return TlsAlertMessage.CertificateUnknown;
            }

            return TlsAlertMessage.BadCertificate;
        }

        private static void LogCertificateValidation(object sender, RemoteCertificateValidationCallback? remoteCertValidationCallback, SslPolicyErrors sslPolicyErrors, bool success, X509Chain? chain)
        {
            if (!NetEventSource.Log.IsEnabled())
                return;

            if (sslPolicyErrors != SslPolicyErrors.None)
            {
                NetEventSource.Log.RemoteCertificateError(sender, SR.net_log_remote_cert_has_errors);
                if ((sslPolicyErrors & SslPolicyErrors.RemoteCertificateNotAvailable) != 0)
                {
                    NetEventSource.Log.RemoteCertificateError(sender, SR.net_log_remote_cert_not_available);
                }

                if ((sslPolicyErrors & SslPolicyErrors.RemoteCertificateNameMismatch) != 0)
                {
                    NetEventSource.Log.RemoteCertificateError(sender, SR.net_log_remote_cert_name_mismatch);
                }

                if ((sslPolicyErrors & SslPolicyErrors.RemoteCertificateChainErrors) != 0)
                {
                    Debug.Assert(chain != null);
                    string chainStatusString = "ChainStatus: ";
                    foreach (X509ChainStatus chainStatus in chain!.ChainStatus)
                    {
                        chainStatusString += "\t" + chainStatus.StatusInformation;
                    }
                    NetEventSource.Log.RemoteCertificateError(sender, chainStatusString);
                }
            }

            if (success)
            {
                if (remoteCertValidationCallback != null)
                {
                    NetEventSource.Log.RemoteCertDeclaredValid(sender);
                }
                else
                {
                    NetEventSource.Log.RemoteCertHasNoErrors(sender);
                }
            }
            else
            {
                if (remoteCertValidationCallback != null)
                {
                    NetEventSource.Log.RemoteCertUserDeclaredInvalid(sender);
                }
            }
        }
    }

    // ProtocolToken - used to process and handle the return codes from the SSPI wrapper
    internal struct ProtocolToken
    {
        internal SecurityStatusPal Status;
        internal byte[]? Payload;
        internal int Size;
        internal bool RentBuffer;

        internal bool Failed
        {
            get
            {
                return ((Status.ErrorCode != SecurityStatusPalErrorCode.OK) && (Status.ErrorCode != SecurityStatusPalErrorCode.ContinueNeeded));
            }
        }

        internal bool Done
        {
            get
            {
                return (Status.ErrorCode == SecurityStatusPalErrorCode.OK);
            }
        }

        internal bool Renegotiate
        {
            get
            {
                return (Status.ErrorCode == SecurityStatusPalErrorCode.Renegotiate);
            }
        }

        internal bool CloseConnection
        {
            get
            {
                return (Status.ErrorCode == SecurityStatusPalErrorCode.ContextExpired);
            }
        }
        internal void SetPayload(ReadOnlySpan<byte> payload)
        {
            Debug.Assert(Payload == null);
            Size = payload.Length;

            if (Size > 0)
            {
                Payload = RentBuffer ? ArrayPool<byte>.Shared.Rent(Size) : new byte[Size];
                payload.CopyTo(new Span<byte>(Payload, 0, Size));
            }
        }

        internal void EnsureAvailableSpace(int size)
        {
            if (Available >= size)
            {
                return;
            }

            var oldPayload = Payload;

            Payload = RentBuffer ? ArrayPool<byte>.Shared.Rent(Size + size) : new byte[Size + size];
            if (oldPayload != null)
            {
                oldPayload.AsSpan<byte>().CopyTo(Payload);
                if (RentBuffer)
                {
                    ArrayPool<byte>.Shared.Return(oldPayload);
                }
            }
        }

        internal int Available => Payload == null ? 0 : Payload.Length - Size;
        internal Span<byte> AvailableSpan => Payload == null ? Span<byte>.Empty : new Span<byte>(Payload, Size, Available);

        internal ReadOnlyMemory<byte> AsMemory() => new ReadOnlyMemory<byte>(Payload, 0, Size);

        internal void ReleasePayload()
        {
            Debug.Assert(Payload != null || Size == 0);

            byte[]? toReturn = Payload;
            Payload = null;
            Size = 0;
            if (RentBuffer && toReturn != null)
            {
                ArrayPool<byte>.Shared.Return(toReturn);
            }
        }

        internal Exception? GetException()
        {
            // If it's not done, then there's got to be an error, even if it's
            // a Handshake message up, and we only have a Warning message.
            return Done ? null : SslStreamPal.GetException(Status);
        }
    }
}
