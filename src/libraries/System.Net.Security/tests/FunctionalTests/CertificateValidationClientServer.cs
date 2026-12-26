// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.Diagnostics;
using System.Net.Sockets;
using System.Net.Test.Common;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;

using Microsoft.DotNet.RemoteExecutor;
using Microsoft.DotNet.XUnitExtensions;
using Xunit;
using Xunit.Abstractions;

namespace System.Net.Security.Tests
{
    using Configuration = System.Net.Test.Common.Configuration;

    public class CertificateValidationClientServer : IDisposable
    {
        private readonly ITestOutputHelper _output;
        private readonly X509Certificate2 _clientCertificate;
        private readonly X509Certificate2 _serverCertificate;
        private bool _clientCertificateRemovedByFilter;

        public CertificateValidationClientServer(ITestOutputHelper output)
        {
            _output = output;

            _serverCertificate = Configuration.Certificates.GetServerCertificate();
            _clientCertificate = Configuration.Certificates.GetClientCertificate();
        }

        public void Dispose()
        {
            _serverCertificate.Dispose();
            _clientCertificate.Dispose();
        }

        [ConditionalTheory]
        [InlineData(true, true)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(false, false)]
        public async Task CertificateSelectionCallback_DelayedCertificate_OK(bool delayCertificate, bool sendClientCertificate)
        {
            if (delayCertificate && OperatingSystem.IsAndroid())
            {
                throw new SkipTestException("Android does not support delayed certificate selection.");
            }

            if (PlatformDetection.IsNetworkFrameworkEnabled() && !sendClientCertificate)
            {
                // Network.framework enforces ClientCertificateRequired itself and fails the handshake
                // when the client presents no certificate, so RemoteCertificateValidationCallback never
                // gets the chance to accept the absence that this case relies on. The resulting
                // behavior is asserted by NetworkFramework_MissingClientCertificate_FailsHandshake.
                throw new SkipTestException("Network.framework cannot request an optional client certificate.");
            }

            X509Certificate? remoteCertificate = null;

            (SslStream client, SslStream server) = TestHelper.GetConnectedSslStreams();
            using (client)
            using (server)
            {
                int count = 0;
                bool validationCallbackCalled = false;
                SslClientAuthenticationOptions clientOptions = new SslClientAuthenticationOptions();
                clientOptions.TargetHost = "localhost";
                clientOptions.AllowTlsResume = false;
                // Force Tls 1.2 to avoid issues with certain OpenSSL versions and Tls 1.3
                // https://github.com/openssl/openssl/issues/7384
                clientOptions.EnabledSslProtocols = SslProtocols.Tls12;
                clientOptions.RemoteCertificateValidationCallback = (sender, certificate, chain, sslPolicyErrors) => true;
                clientOptions.LocalCertificateSelectionCallback = (sender, targetHost, localCertificates, certificate, acceptableIssuers) =>
                {
                    count++;
                    remoteCertificate = certificate;
                    if (delayCertificate && count == 1)
                    {
                        // wait until we get remote certificate from peer e.g. handshake started.
                        return null;
                    }

                    return sendClientCertificate ? _clientCertificate : null;
                };

                SslServerAuthenticationOptions serverOptions = new SslServerAuthenticationOptions();
                serverOptions.ServerCertificate = _serverCertificate;
                serverOptions.ClientCertificateRequired = true;
                serverOptions.RemoteCertificateValidationCallback = (sender, certificate, chain, sslPolicyErrors) =>
                {
                    validationCallbackCalled = true;
                    if (sendClientCertificate)
                    {
                        Assert.NotNull(certificate);
                        // The client chain may be incomplete.
                        Assert.True(sslPolicyErrors == SslPolicyErrors.None || sslPolicyErrors == SslPolicyErrors.RemoteCertificateChainErrors);
                    }
                    else
                    {
                        Assert.Equal(SslPolicyErrors.RemoteCertificateNotAvailable, sslPolicyErrors);
                    }

                    return true;
                };


                Task clientTask = client.AuthenticateAsClientAsync(clientOptions);

                await TestConfiguration.WhenAllOrAnyFailedWithTimeout(
                    clientTask,
                    server.AuthenticateAsServerAsync(serverOptions));

                Assert.True(validationCallbackCalled);

                // verify that the session is usable with or without client's certificate
                await TestHelper.PingPong(client, server);
                await TestHelper.PingPong(server, client);

                if (delayCertificate)
                {
                    // LocalCertificateSelectionCallback should be called with real remote certificate.
                    Assert.NotNull(remoteCertificate);
                }
            }
        }

        // Network.framework requires a client certificate once ClientCertificateRequired is set: it
        // fails the handshake itself rather than surfacing SslPolicyErrors.RemoteCertificateNotAvailable
        // to RemoteCertificateValidationCallback, because the API that would request a certificate
        // optionally (sec_protocol_options_set_peer_authentication_optional) is unavailable on macOS.
        // This documents that divergence: the handshake fails even when the callback accepts.
        [ConditionalTheory(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        [PlatformSpecific(TestPlatforms.OSX)]
        [InlineData(SslProtocols.Tls12, true)]
        [InlineData(SslProtocols.Tls12, false)]
        [InlineData(SslProtocols.Tls13, true)]
        [InlineData(SslProtocols.Tls13, false)]
        public async Task NetworkFramework_MissingClientCertificate_FailsHandshake(SslProtocols protocol, bool acceptMissingCertificate)
        {
            var psi = new ProcessStartInfo
            {
                Environment = { { "DOTNET_SYSTEM_NET_SECURITY_USENETWORKFRAMEWORK", "1" } }
            };

            await RemoteExecutor.Invoke(static async (string protocolString, string acceptMissingCertificateString) =>
            {
                bool acceptMissingCertificate = bool.Parse(acceptMissingCertificateString);
                bool validationCallbackInvoked = false;
                (SslStream client, SslStream server) = TestHelper.GetConnectedSslStreams();
                using (client)
                using (server)
                using (X509Certificate2 serverCertificate = Configuration.Certificates.GetServerCertificate())
                using (CancellationTokenSource cts = new(TestConfiguration.PassingTestTimeout))
                {
                    var clientOptions = new SslClientAuthenticationOptions
                    {
                        TargetHost = "localhost",
                        // Pin only the client: explicitly selecting TLS 1.2 on the server would use SecureTransport.
                        EnabledSslProtocols = Enum.Parse<SslProtocols>(protocolString),
                        RemoteCertificateValidationCallback = TestHelper.AllowAnyServerCertificate,
                    };
                    var serverOptions = new SslServerAuthenticationOptions
                    {
                        ServerCertificate = serverCertificate,
                        ClientCertificateRequired = true,
                        RemoteCertificateValidationCallback = (_, _, _, _) =>
                        {
                            validationCallbackInvoked = true;
                            return acceptMissingCertificate;
                        },
                    };

                    Task clientTask = client.AuthenticateAsClientAsync(clientOptions, cts.Token);

                    // The verdict of the callback is irrelevant here - Network.framework has already
                    // aborted the handshake by the time managed validation would run.
                    await Assert.ThrowsAsync<AuthenticationException>(
                        () => server.AuthenticateAsServerAsync(serverOptions, cts.Token));
                    Assert.False(validationCallbackInvoked);

                    await clientTask.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                }
            }, protocol.ToString(), acceptMissingCertificate.ToString(), new RemoteInvokeOptions { StartInfo = psi }).DisposeAsync();
        }

        public enum ClientCertSource
        {
            ClientCertificate,
            SelectionCallback,
            CertificateContext
        }

        [Theory]
        [InlineData(ClientCertSource.ClientCertificate)]
        [InlineData(ClientCertSource.SelectionCallback)]
        [InlineData(ClientCertSource.CertificateContext)]
        public async Task CertificateValidationClientServer_EndToEnd_Ok(ClientCertSource clientCertSource)
        {
            IPEndPoint endPoint = new IPEndPoint(IPAddress.Loopback, 0);
            var server = new TcpListener(endPoint);
            server.Start();

            _clientCertificateRemovedByFilter = false;

            using (var clientConnection = new TcpClient())
            {
                IPEndPoint serverEndPoint = (IPEndPoint)server.LocalEndpoint;

                Task clientConnect = clientConnection.ConnectAsync(serverEndPoint.Address, serverEndPoint.Port);
                Task<TcpClient> serverAccept = server.AcceptTcpClientAsync();

                await TestConfiguration.WhenAllOrAnyFailedWithTimeout(clientConnect, serverAccept);

                LocalCertificateSelectionCallback clientCertCallback = null;

                if (clientCertSource == ClientCertSource.SelectionCallback)
                {
                    clientCertCallback = ClientCertSelectionCallback;
                }

                using (TcpClient serverConnection = await serverAccept)
                using (SslStream sslClientStream = new SslStream(
                    clientConnection.GetStream(),
                    false,
                    ClientSideRemoteServerCertificateValidation,
                    clientCertCallback))
                using (SslStream sslServerStream = new SslStream(
                    serverConnection.GetStream(),
                    false,
                    ServerSideRemoteClientCertificateValidation))
                {
                    string serverName = _serverCertificate.GetNameInfo(X509NameType.SimpleName, false);
                    var clientCerts = new X509CertificateCollection();

                    if (clientCertSource == ClientCertSource.ClientCertificate)
                    {
                        clientCerts.Add(_clientCertificate);
                    }

                    // Connect to GUID to prevent TLS resume
                    var options = new SslClientAuthenticationOptions()
                    {
                        TargetHost = Guid.NewGuid().ToString("N"),
                        ClientCertificates = clientCerts,
                        EnabledSslProtocols = SslProtocolSupport.DefaultSslProtocols,
                        CertificateChainPolicy = new X509ChainPolicy()
                        {
                            RevocationMode = X509RevocationMode.NoCheck,
                        }
                    };

                    if (clientCertSource == ClientCertSource.CertificateContext)
                    {
                        options.ClientCertificateContext = SslStreamCertificateContext.Create(_clientCertificate, new());
                    }

                    options.CertificateChainPolicy.VerificationFlags = X509VerificationFlags.IgnoreInvalidName;
                    Task clientAuthentication = sslClientStream.AuthenticateAsClientAsync(options, default);

                    Task serverAuthentication = sslServerStream.AuthenticateAsServerAsync(
                        _serverCertificate,
                        true,
                        SslProtocolSupport.DefaultSslProtocols,
                        false);

                    await TestConfiguration.WhenAllOrAnyFailedWithTimeout(clientAuthentication, serverAuthentication);

                    using (sslServerStream.RemoteCertificate)
                    {
                        if (!_clientCertificateRemovedByFilter)
                        {
                            Assert.True(sslClientStream.IsMutuallyAuthenticated, "sslClientStream.IsMutuallyAuthenticated");
                            Assert.True(sslServerStream.IsMutuallyAuthenticated, "sslServerStream.IsMutuallyAuthenticated");

                            Assert.Equal(sslServerStream.RemoteCertificate.Subject, _clientCertificate.Subject);
                        }
                        else
                        {
                            Assert.False(sslClientStream.IsMutuallyAuthenticated, "sslClientStream.IsMutuallyAuthenticated");
                            Assert.False(sslServerStream.IsMutuallyAuthenticated, "sslServerStream.IsMutuallyAuthenticated");

                            Assert.Null(sslServerStream.RemoteCertificate);
                        }

                        Assert.Equal(sslClientStream.RemoteCertificate.Subject, _serverCertificate.Subject);
                    }
                }
            }
        }

        private X509Certificate ClientCertSelectionCallback(
            object sender,
            string targetHost,
            X509CertificateCollection localCertificates,
            X509Certificate remoteCertificate,
            string[] acceptableIssuers)
        {
            return _clientCertificate;
        }

        private bool ServerSideRemoteClientCertificateValidation(object sender, X509Certificate certificate, X509Chain chain, SslPolicyErrors sslPolicyErrors)
        {
            SslPolicyErrors expectedSslPolicyErrors = SslPolicyErrors.None;

            if (!Capability.IsTrustedRootCertificateInstalled())
            {
                if (!_clientCertificateRemovedByFilter)
                {
                    expectedSslPolicyErrors = SslPolicyErrors.RemoteCertificateChainErrors;
                }
                else
                {
                    expectedSslPolicyErrors = SslPolicyErrors.RemoteCertificateNotAvailable;
                }
            }
            else
            {
                // Validate only if we're able to build a trusted chain.
                ValidateCertificateAndChain(_clientCertificate, chain);
            }

            Assert.Equal(expectedSslPolicyErrors, sslPolicyErrors);
            if (!_clientCertificateRemovedByFilter)
            {
                Assert.Equal(_clientCertificate, certificate);
            }

            return true;
        }

        private bool ClientSideRemoteServerCertificateValidation(object sender, X509Certificate certificate, X509Chain chain, SslPolicyErrors sslPolicyErrors)
        {
            SslPolicyErrors expectedSslPolicyErrors = SslPolicyErrors.None;

            if (!Capability.IsTrustedRootCertificateInstalled())
            {
                expectedSslPolicyErrors = SslPolicyErrors.RemoteCertificateChainErrors;
            }
            else
            {
                // Validate only if we're able to build a trusted chain.
                ValidateCertificateAndChain(_serverCertificate, chain);
            }

            Assert.Equal(expectedSslPolicyErrors, sslPolicyErrors);
            Assert.Equal(_serverCertificate, certificate);
            return true;
        }

        private void ValidateCertificateAndChain(X509Certificate2 cert, X509Chain trustedChain)
        {
            _output.WriteLine("ValidateCertificateAndChain()");

            // Verify that the certificate is in the trustedChain.
            _output.WriteLine($"cert: subject={cert.Subject}, issuer={cert.Issuer}, thumbprint={cert.Thumbprint}");
            Assert.Equal(cert.Thumbprint, trustedChain.ChainElements[0].Certificate.Thumbprint);

            // Verify that the root certificate in the chain is the one that issued the received certificate.
            foreach (X509ChainElement element in trustedChain.ChainElements)
            {
                _output.WriteLine(
                    $"chain cert: subject={element.Certificate.Subject}, issuer={element.Certificate.Issuer}, thumbprint={element.Certificate.Thumbprint}");
            }
            Assert.Equal(cert.Issuer, trustedChain.ChainElements[1].Certificate.Subject);
        }

        [Fact]
        public async Task RemoteCertificateValidationCallback_ExtraStoreCertificates_NotDisposed()
        {
            // Test that certificates added to ExtraStore during RemoteCertificateValidationCallback
            // are not disposed by SslStream, avoiding NullReferenceException on subsequent uses.
            // Also verify that certificates from ChainElements are not disposed.

            // Create a shared certificate that will be reused across multiple connections
            using X509Certificate2 sharedCertificate = Configuration.Certificates.GetServerCertificate();

            int connectionCount = 0;
            List<X509Certificate2> chainElementCertificates = new List<X509Certificate2>();

            // Perform multiple connections to ensure the certificate can be reused
            for (int i = 0; i < 2; i++)
            {
                (SslStream client, SslStream server) = TestHelper.GetConnectedSslStreams();
                using (client)
                using (server)
                {
                    bool shouldRebuildChain = i == 1;
                    
                    SslClientAuthenticationOptions clientOptions = new SslClientAuthenticationOptions
                    {
                        TargetHost = "localhost",
                        AllowTlsResume = false,
                        RemoteCertificateValidationCallback = (sender, cert, chain, errors) =>
                        {
                            connectionCount++;
                            // Add a shared certificate to ExtraStore, simulating user code that
                            // adds custom CA certificates for validation
                            chain!.ChainPolicy.ExtraStore.Add(sharedCertificate);

                            // The certificate should remain valid for subsequent uses
                            Assert.NotEqual(IntPtr.Zero, sharedCertificate.Handle);

                            // On second iteration, rebuild the chain to ensure no NullReferenceException
                            if (shouldRebuildChain)
                            {
                                chain.Reset();
                                _ = chain.Build((X509Certificate2)cert!);
                            }

                            // Save certificates from ChainElements to verify they're not disposed later
                            if (i == 0)
                            {
                                foreach (X509ChainElement element in chain.ChainElements)
                                {
                                    chainElementCertificates.Add(element.Certificate);
                                }
                            }

                            return true;
                        }
                    };

                    SslServerAuthenticationOptions serverOptions = new SslServerAuthenticationOptions
                    {
                        ServerCertificate = _serverCertificate
                    };

                    await TestConfiguration.WhenAllOrAnyFailedWithTimeout(
                        client.AuthenticateAsClientAsync(clientOptions, CancellationToken.None),
                        server.AuthenticateAsServerAsync(serverOptions, CancellationToken.None));
                }

                // Verify the certificate was not disposed after the connection closed
                Assert.Equal(i + 1, connectionCount);
                Assert.NotEqual(IntPtr.Zero, sharedCertificate.Handle);

                // On first iteration, verify ChainElements certificates are not disposed
                if (i == 0)
                {
                    foreach (X509Certificate2 chainCert in chainElementCertificates)
                    {
                        Assert.NotEqual(IntPtr.Zero, chainCert.Handle);
                    }
                }
            }

            // After all connections, verify ChainElements certificates are still valid
            foreach (X509Certificate2 chainCert in chainElementCertificates)
            {
                Assert.NotEqual(IntPtr.Zero, chainCert.Handle);
            }
        }
    }
}
