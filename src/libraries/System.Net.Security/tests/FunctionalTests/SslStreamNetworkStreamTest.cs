// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Net.Test.Common;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.DotNet.RemoteExecutor;
using Microsoft.DotNet.XUnitExtensions;
using Xunit;
using Xunit.Abstractions;

namespace System.Net.Security.Tests
{
    using Configuration = System.Net.Test.Common.Configuration;

    public class CertificateSetup : IDisposable
    {
        public X509Certificate2 ServerCert => _pkiHolder.EndEntity;
        public X509Certificate2Collection ServerChain => _pkiHolder.IssuerChain;

        private readonly Configuration.Certificates.PkiHolder _pkiHolder;

        public CertificateSetup()
        {
            _pkiHolder = Configuration.Certificates.GenerateCertificates("localhost", nameof(SslStreamNetworkStreamTest), longChain: true);
        }

        public SslStreamCertificateContext CreateSslStreamCertificateContext() => _pkiHolder.CreateSslStreamCertificateContext();

        public void Dispose()
        {
            _pkiHolder.Dispose();
        }
    }

    public class SslStreamNetworkStreamTest : IClassFixture<CertificateSetup>
    {
        private static bool SupportsRenegotiation => TestConfiguration.SupportsRenegotiation;

        readonly ITestOutputHelper _output;
        readonly CertificateSetup _certificates;

        public SslStreamNetworkStreamTest(ITestOutputHelper output, CertificateSetup setup)
        {
            _output = output;
            _certificates = setup;
        }

        [ConditionalFact]
        [PlatformSpecific(TestPlatforms.Linux)] // This only applies where OpenSsl is used.
        public async Task SslStream_SendReceiveOverNetworkStream_AuthenticationException()
        {
            SslProtocols clientProtocol;
            SslProtocols serverProtocol;

            // Try to find protocol mismatch.
            if (PlatformDetection.SupportsTls12 && (PlatformDetection.SupportsTls10 || PlatformDetection.SupportsTls11))
            {
                // OpenSSL 1.0 where new is Tls12
#pragma warning disable SYSLIB0039 // TLS 1.0 and 1.1 are obsolete
                clientProtocol = SslProtocols.Tls | SslProtocols.Tls11;
#pragma warning restore SYSLIB0039
                serverProtocol = SslProtocols.Tls12;
            }
            else if (PlatformDetection.SupportsTls12 && PlatformDetection.SupportsTls13)
            {
                // OpenSSl 1.1 where new is 1.3 and legacy is 1.2
                clientProtocol = SslProtocols.Tls13;
                serverProtocol = SslProtocols.Tls12;
            }
            else
            {
                throw new SkipTestException("Did not find disjoined sets");
            }

            TcpListener listener = new TcpListener(IPAddress.Loopback, 0);

            using (X509Certificate2 serverCertificate = Configuration.Certificates.GetServerCertificate())
            using (TcpClient client = new TcpClient())
            {
                listener.Start();

                Task clientConnectTask = client.ConnectAsync(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port);
                Task<TcpClient> listenerAcceptTask = listener.AcceptTcpClientAsync();

                await TestConfiguration.WhenAllOrAnyFailedWithTimeout(clientConnectTask, listenerAcceptTask);

                TcpClient server = listenerAcceptTask.Result;
                using (SslStream clientStream = new SslStream(
                    client.GetStream(),
                    false,
                    new RemoteCertificateValidationCallback(ValidateServerCertificate),
                    null,
                    EncryptionPolicy.RequireEncryption))
                using (SslStream serverStream = new SslStream(
                    server.GetStream(),
                    false,
                    null,
                    null,
                    EncryptionPolicy.RequireEncryption))
                {

                    Task clientAuthenticationTask = clientStream.AuthenticateAsClientAsync(
                        serverCertificate.GetNameInfo(X509NameType.SimpleName, false),
                        null,
                        clientProtocol,
                        false);

                    AuthenticationException e = await Assert.ThrowsAsync<AuthenticationException>(() => serverStream.AuthenticateAsServerAsync(
                        serverCertificate,
                        false,
                        serverProtocol,
                        false));

                    Assert.NotNull(e.InnerException);
                    Assert.Contains("SSL_ERROR_SSL", e.InnerException.Message);
                    Assert.NotNull(e.InnerException.InnerException);
                    Assert.Contains("protocol", e.InnerException.InnerException.Message);

                    e = await Assert.ThrowsAsync<AuthenticationException>(() => clientAuthenticationTask);

                    Assert.NotNull(e.InnerException);
                    Assert.Contains("SSL_ERROR_SSL", e.InnerException.Message);
                    Assert.NotNull(e.InnerException.InnerException);
                    Assert.Contains("protocol", e.InnerException.InnerException.Message);
                }
            }

            listener.Stop();
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        [OuterLoop] // Test hits external azure server.
        public async Task SslStream_NetworkStream_Renegotiation_Succeeds(bool useSync)
        {
            int validationCount = 0;

            var validationCallback = new RemoteCertificateValidationCallback((object sender, X509Certificate certificate, X509Chain chain, SslPolicyErrors sslPolicyErrors) =>
            {
                validationCount++;
                return true;
            });

            Socket s = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            await s.ConnectAsync(Configuration.Security.TlsRenegotiationServer, 443);
            using (NetworkStream ns = new NetworkStream(s))
            using (X509Certificate2 clientCert = Configuration.Certificates.GetClientCertificate())
            using (SslStream ssl = new SslStream(ns, true, validationCallback))
            {
                X509CertificateCollection certBundle = new X509CertificateCollection();
                certBundle.Add(clientCert);

                // Perform handshake to establish secure connection.
                await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
                {
                    TargetHost = Configuration.Security.TlsRenegotiationServer,
                    ClientCertificates = certBundle,
                    EnabledSslProtocols = TestConfiguration.RenegotiationClientProtocols,
                    AllowTlsResume = false,
                });
                Assert.True(ssl.IsAuthenticated);
                Assert.True(ssl.IsEncrypted);
                Assert.Equal(SslProtocols.Tls12, ssl.SslProtocol);

                // Issue request that triggers regotiation from server.
                byte[] message = "GET /EchoClientCertificate.ashx HTTP/1.1\r\nHost: corefx-net-tls.azurewebsites.net\r\n\r\n"u8.ToArray();
                if (useSync)
                {
                    ssl.Write(message, 0, message.Length);
                }
                else
                {
                    await ssl.WriteAsync(message, 0, message.Length);
                }

                // Initiate Read operation, that results in starting renegotiation as per server response to the above request.
                int bytesRead = useSync ? ssl.Read(message, 0, message.Length) : await ssl.ReadAsync(message, 0, message.Length);

                Assert.Equal(1, validationCount);
                Assert.InRange(bytesRead, 1, message.Length);
                Assert.Contains("HTTP/1.1 200 OK", Encoding.UTF8.GetString(message));
            }
        }

        [ConditionalTheory(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        [PlatformSpecific(TestPlatforms.OSX)]
        [InlineData(false, SslProtocols.Tls12)]
        [InlineData(true, SslProtocols.Tls12)]
        [InlineData(true, SslProtocols.Tls13)]
        public async Task NegotiateClientCertificateAsync_MacOS_ThrowsPlatformNotSupported(bool useNetworkFramework, SslProtocols protocol)
        {
            await RemoteExecutor.Invoke(static async (useNetworkFrameworkValue, protocolValue) =>
            {
                AppContext.SetSwitch("System.Net.Security.UseNetworkFramework", bool.Parse(useNetworkFrameworkValue));
                SslProtocols protocol = Enum.Parse<SslProtocols>(protocolValue);
                (SslStream client, SslStream server) = TestHelper.GetConnectedSslStreams();
                using (client)
                using (server)
                using (X509Certificate2 certificate = Configuration.Certificates.GetServerCertificate())
                using (CancellationTokenSource cts = new(TestConfiguration.PassingTestTimeout))
                {
                    await TestConfiguration.WhenAllOrAnyFailedWithTimeout(
                        client.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
                        {
                            TargetHost = "localhost",
                            EnabledSslProtocols = protocol,
                            RemoteCertificateValidationCallback = TestHelper.AllowAnyServerCertificate,
                        }, cts.Token),
                        server.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
                        {
                            ServerCertificate = certificate,
                        }, cts.Token));
                    Assert.Equal(protocol, client.SslProtocol);
                    Assert.Equal(protocol, server.SslProtocol);
                    await TestHelper.PingPong(client, server, cts.Token);
                    Assert.Null(server.RemoteCertificate);

                    await Assert.ThrowsAsync<PlatformNotSupportedException>(
                        () => server.NegotiateClientCertificateAsync(cts.Token));
                    await TestHelper.PingPong(client, server, cts.Token);
                }
            }, useNetworkFramework.ToString(), protocol.ToString()).DisposeAsync();
        }

        [ConditionalFact(typeof(PlatformDetection), nameof(PlatformDetection.SupportsTls13))]
        [PlatformSpecific(TestPlatforms.Linux)]
        public async Task SslStream_NegotiateClientCertificateAsync_Tls13PhaNotOffered()
        {
            using CancellationTokenSource cts = new CancellationTokenSource();
            cts.CancelAfter(TestConfiguration.PassingTestTimeout);

            (SslStream client, SslStream server) = TestHelper.GetConnectedSslStreams();
            using (client)
            using (server)
            using (X509Certificate2 serverCertificate = Configuration.Certificates.GetServerCertificate())
            {
                SslClientAuthenticationOptions clientOptions = new SslClientAuthenticationOptions()
                {
                    TargetHost = Guid.NewGuid().ToString("N"),
                    EnabledSslProtocols = SslProtocols.Tls13,
                    RemoteCertificateValidationCallback = delegate { return true; },
                    // don't set client certificate
                };

                SslServerAuthenticationOptions serverOptions = new SslServerAuthenticationOptions() { ServerCertificate = serverCertificate };

                await TestConfiguration.WhenAllOrAnyFailedWithTimeout(
                                client.AuthenticateAsClientAsync(clientOptions, cts.Token),
                                server.AuthenticateAsServerAsync(serverOptions, cts.Token));
                // need this to complete TLS 1.3 handshake
                await TestHelper.PingPong(client, server, cts.Token);

                Assert.Null(server.RemoteCertificate);

                // Client needs to be reading for renegotiation to happen.
                byte[] buffer = new byte[TestHelper.s_ping.Length];
                ValueTask<int> t = client.ReadAsync(buffer, cts.Token);

                await server.NegotiateClientCertificateAsync(cts.Token);

                // Finish the client's read.
                await server.WriteAsync(TestHelper.s_ping, cts.Token);
                await t;

                // no client certificate is offered/sent
                Assert.Null(server.RemoteCertificate);

                // Stream should remain usable when post-handshake auth is not offered.
                await TestHelper.PingPong(client, server, cts.Token);
                await TestHelper.PingPong(server, client, cts.Token);
                Assert.Null(server.RemoteCertificate);
            }
        }

        [ConditionalTheory(typeof(SslStreamNetworkStreamTest), nameof(SupportsRenegotiation))]
        [InlineData(true)]
        [InlineData(false)]
        [PlatformSpecific(TestPlatforms.Windows | TestPlatforms.Linux)]
        public async Task SslStream_NegotiateClientCertificateAsync_Succeeds(bool sendClientCertificate)
        {
            bool negotiateClientCertificateCalled = false;
            using CancellationTokenSource cts = new CancellationTokenSource();
            cts.CancelAfter(TestConfiguration.PassingTestTimeout);

            (SslStream client, SslStream server) = TestHelper.GetConnectedSslStreams();
            using (client)
            using (server)
            using (X509Certificate2 serverCertificate = Configuration.Certificates.GetServerCertificate())
            using (X509Certificate2 clientCertificate = Configuration.Certificates.GetClientCertificate())
            {
                SslClientAuthenticationOptions clientOptions = new SslClientAuthenticationOptions()
                {
                    TargetHost = Guid.NewGuid().ToString("N"),
#pragma warning disable SYSLIB0039 // TLS 1.0 and 1.1 are obsolete
                    EnabledSslProtocols = SslProtocols.Tls | SslProtocols.Tls11 | SslProtocols.Tls12,
#pragma warning restore SYSLIB0039
                };
                clientOptions.RemoteCertificateValidationCallback = (sender, certificate, chain, sslPolicyErrors) => true;
                clientOptions.LocalCertificateSelectionCallback = (sender, targetHost, localCertificates, remoteCertificate, acceptableIssuers) =>
                {
                    return sendClientCertificate ? clientCertificate : null;
                };

                SslServerAuthenticationOptions serverOptions = new SslServerAuthenticationOptions() { ServerCertificate = serverCertificate };
                serverOptions.RemoteCertificateValidationCallback = (sender, certificate, chain, sslPolicyErrors) =>
                {
                    if (negotiateClientCertificateCalled && sendClientCertificate)
                    {
                        Assert.Equal(clientCertificate.GetCertHash(), certificate?.GetCertHash());
                    }
                    else
                    {
                        Assert.Null(certificate);
                    }

                    return true;
                };


                await TestConfiguration.WhenAllOrAnyFailedWithTimeout(
                                client.AuthenticateAsClientAsync(clientOptions, cts.Token),
                                server.AuthenticateAsServerAsync(serverOptions, cts.Token));

                Assert.Null(server.RemoteCertificate);

                // Client needs to be reading for renegotiation to happen.
                byte[] buffer = new byte[TestHelper.s_ping.Length];
                ValueTask<int> t = client.ReadAsync(buffer, cts.Token);

                negotiateClientCertificateCalled = true;
                await server.NegotiateClientCertificateAsync(cts.Token);
                if (sendClientCertificate)
                {
                    Assert.NotNull(server.RemoteCertificate);
                }
                else
                {
                    Assert.Null(server.RemoteCertificate);
                }

                // Finish the client's read
                await server.WriteAsync(TestHelper.s_ping, cts.Token);
                await t;

                // verify that the session is usable with or without client's certificate
                await TestHelper.PingPong(client, server, cts.Token);
                await TestHelper.PingPong(server, client, cts.Token);

                server.RemoteCertificate?.Dispose();
            }
        }

        [ConditionalTheory(typeof(SslStreamNetworkStreamTest), nameof(SupportsRenegotiation))]
        [InlineData(true)]
        [InlineData(false)]
        [PlatformSpecific(TestPlatforms.Windows | TestPlatforms.Linux)]
        public async Task SslStream_NegotiateClientCertificateAsyncNoRenego_Succeeds(bool sendClientCertificate)
        {
            bool negotiateClientCertificateCalled = false;
            using CancellationTokenSource cts = new CancellationTokenSource();
            cts.CancelAfter(TestConfiguration.PassingTestTimeout);

            (SslStream client, SslStream server) = TestHelper.GetConnectedSslStreams();
            using (client)
            using (server)
            using (X509Certificate2 serverCertificate = Configuration.Certificates.GetServerCertificate())
            using (X509Certificate2 clientCertificate = Configuration.Certificates.GetClientCertificate())
            {
                SslClientAuthenticationOptions clientOptions = new SslClientAuthenticationOptions()
                {
                    TargetHost = Guid.NewGuid().ToString("N"),
#pragma warning disable SYSLIB0039 // TLS 1.0 and 1.1 are obsolete
                    EnabledSslProtocols = SslProtocols.Tls | SslProtocols.Tls11 | SslProtocols.Tls12,
#pragma warning restore SYSLIB0039
                };
                clientOptions.RemoteCertificateValidationCallback = (sender, certificate, chain, sslPolicyErrors) => true;
                clientOptions.LocalCertificateSelectionCallback = (sender, targetHost, localCertificates, remoteCertificate, acceptableIssuers) =>
                {
                    return sendClientCertificate ? clientCertificate : null;
                };

                SslServerAuthenticationOptions serverOptions = new SslServerAuthenticationOptions()
                {
                    ServerCertificate = serverCertificate,
                    AllowRenegotiation = false
                };
                serverOptions.RemoteCertificateValidationCallback = (sender, certificate, chain, sslPolicyErrors) =>
                {
                    if (negotiateClientCertificateCalled && sendClientCertificate)
                    {
                        Assert.Equal(clientCertificate.GetCertHash(), certificate?.GetCertHash());
                    }
                    else
                    {
                        Assert.Null(certificate);
                    }

                    return true;
                };

                await TestConfiguration.WhenAllOrAnyFailedWithTimeout(
                                client.AuthenticateAsClientAsync(clientOptions, cts.Token),
                                server.AuthenticateAsServerAsync(serverOptions, cts.Token));

                Assert.Null(server.RemoteCertificate);

                // Client needs to be reading for renegotiation to happen.
                byte[] buffer = new byte[TestHelper.s_ping.Length];
                ValueTask<int> t = client.ReadAsync(buffer, cts.Token);

                negotiateClientCertificateCalled = true;
                await server.NegotiateClientCertificateAsync(cts.Token);
                if (sendClientCertificate)
                {
                    Assert.NotNull(server.RemoteCertificate);
                }
                else
                {
                    Assert.Null(server.RemoteCertificate);
                }
                // Finish the client's read
                await server.WriteAsync(TestHelper.s_ping, cts.Token);
                await t;
                // verify that the session is usable with or without client's certificate
                await TestHelper.PingPong(client, server, cts.Token);
                await TestHelper.PingPong(server, client, cts.Token);

                server.RemoteCertificate?.Dispose();
            }
        }

        [Fact]
        [PlatformSpecific(TestPlatforms.Windows | TestPlatforms.Linux)]
        public async Task SslStream_NegotiateClientCertificateAsync_ClientWriteData()
        {
            using CancellationTokenSource cts = new CancellationTokenSource();
            cts.CancelAfter(TestConfiguration.PassingTestTimeout);

            (SslStream client, SslStream server) = TestHelper.GetConnectedSslStreams();
            using (client)
            using (server)
            {
                using X509Certificate2 serverCertificate = Configuration.Certificates.GetServerCertificate();

                SslClientAuthenticationOptions clientOptions = new SslClientAuthenticationOptions()
                {
                    TargetHost = Guid.NewGuid().ToString("N"),
#pragma warning disable SYSLIB0039 // TLS 1.0 and 1.1 are obsolete
                    EnabledSslProtocols = SslProtocols.Tls | SslProtocols.Tls11 | SslProtocols.Tls12,
#pragma warning restore SYSLIB0039
                };
                clientOptions.RemoteCertificateValidationCallback = (sender, certificate, chain, sslPolicyErrors) => true;

                SslServerAuthenticationOptions serverOptions = new SslServerAuthenticationOptions() { ServerCertificate = serverCertificate };

                await TestConfiguration.WhenAllOrAnyFailedWithTimeout(
                                client.AuthenticateAsClientAsync(clientOptions, cts.Token),
                                server.AuthenticateAsServerAsync(serverOptions, cts.Token));

                Assert.Null(server.RemoteCertificate);

                var t = server.NegotiateClientCertificateAsync(cts.Token);

                // Send application data instead of Client hello.
                await client.WriteAsync(new byte[500], cts.Token);
                // Fail as it is not allowed to receive non handshake frames during handshake.
                await Assert.ThrowsAsync<InvalidOperationException>(() => t);
            }
        }

        [ConditionalFact(typeof(SslStreamNetworkStreamTest), nameof(SupportsRenegotiation))]
        [PlatformSpecific(TestPlatforms.Windows | TestPlatforms.Linux)]
        public async Task SslStream_NegotiateClientCertificateAsync_IncompleteIncomingTlsFrame_Throws()
        {
            using CancellationTokenSource cts = new CancellationTokenSource();
            cts.CancelAfter(TestConfiguration.PassingTestTimeout);

            (Stream clientStream, Stream serverStream) = TestHelper.GetConnectedStreams();

            // use ManualChunkingStream in the middle to enforce partial TLS frame receive later
            ManualChunkingStream clientChunkingStream = new ManualChunkingStream(clientStream, false);

            using (SslStream server = new SslStream(serverStream))
            using (SslStream client = new SslStream(clientChunkingStream))
            {
                using X509Certificate2 serverCertificate = Configuration.Certificates.GetServerCertificate();
                using X509Certificate2 clientCertificate = Configuration.Certificates.GetClientCertificate();

                SslClientAuthenticationOptions clientOptions = new SslClientAuthenticationOptions()
                {
                    TargetHost = Guid.NewGuid().ToString("N"),
#pragma warning disable SYSLIB0039 // TLS 1.0 and 1.1 are obsolete
                    EnabledSslProtocols = SslProtocols.Tls | SslProtocols.Tls11 | SslProtocols.Tls12,
#pragma warning restore SYSLIB0039
                };
                clientOptions.RemoteCertificateValidationCallback = (sender, certificate, chain, sslPolicyErrors) => true;
                clientOptions.LocalCertificateSelectionCallback = (sender, targetHost, localCertificates, remoteCertificate, acceptableIssuers) =>
                {
                    return clientCertificate;
                };
                SslServerAuthenticationOptions serverOptions = new SslServerAuthenticationOptions() { ServerCertificate = serverCertificate };
                serverOptions.RemoteCertificateValidationCallback = (sender, certificate, chain, sslPolicyErrors) => true;
                await TestConfiguration.WhenAllOrAnyFailedWithTimeout(
                                client.AuthenticateAsClientAsync(clientOptions, cts.Token),
                                server.AuthenticateAsServerAsync(serverOptions, cts.Token));
                Assert.Null(server.RemoteCertificate);

                // manually approve all future writes
                clientChunkingStream.SetWriteChunking(true);

                // TLS packets are maximum 16 kB, sending 20 kB of data guarantees at least 2 packets to be sent
                byte[] buffer = new byte[20 * 1024];
                client.Write(buffer);

                // delay receiving last few B so that only an incomplete TLS frame is received
                await clientChunkingStream.CommitWriteAsync(clientChunkingStream.PendingWriteLength - 100);
                int read = await server.ReadAsync(buffer, cts.Token);

                // Fail as there are still some undrained data (incomplete incoming TLS frame)
                await Assert.ThrowsAsync<InvalidOperationException>(() =>
                    server.NegotiateClientCertificateAsync(cts.Token)
                );

                // no more delaying needed, drain client data.
                clientChunkingStream.SetWriteChunking(false);
                while (read < buffer.Length)
                {
                    read += await server.ReadAsync(buffer);
                }

                // Verify that the session is usable even renego request failed.
                await TestHelper.PingPong(client, server, cts.Token);
                await TestHelper.PingPong(server, client, cts.Token);
            }
        }

        [ConditionalFact(typeof(SslStreamNetworkStreamTest), nameof(SupportsRenegotiation))]
        [PlatformSpecific(TestPlatforms.Windows | TestPlatforms.Linux)]
        public async Task SslStream_NegotiateClientCertificateAsync_PendingDecryptedData_Throws()
        {
            using CancellationTokenSource cts = new CancellationTokenSource();
            cts.CancelAfter(TestConfiguration.PassingTestTimeout);

            (SslStream client, SslStream server) = TestHelper.GetConnectedSslStreams();
            using (client)
            using (server)
            {
                using X509Certificate2 serverCertificate = Configuration.Certificates.GetServerCertificate();
                using X509Certificate2 clientCertificate = Configuration.Certificates.GetClientCertificate();

                SslClientAuthenticationOptions clientOptions = new SslClientAuthenticationOptions()
                {
                    TargetHost = Guid.NewGuid().ToString("N"),
                    ClientCertificates = new X509CertificateCollection(new X509Certificate2[] { clientCertificate })
                };
                clientOptions.RemoteCertificateValidationCallback = (sender, certificate, chain, sslPolicyErrors) => true;

                SslServerAuthenticationOptions serverOptions = new SslServerAuthenticationOptions() { ServerCertificate = serverCertificate };
                serverOptions.RemoteCertificateValidationCallback = (sender, certificate, chain, sslPolicyErrors) => true;

                await TestConfiguration.WhenAllOrAnyFailedWithTimeout(
                                client.AuthenticateAsClientAsync(clientOptions, cts.Token),
                                server.AuthenticateAsServerAsync(serverOptions, cts.Token));

                await TestHelper.PingPong(client, server, cts.Token);
                Assert.Null(server.RemoteCertificate);

                // This should go out in single TLS frame
                await client.WriteAsync(new byte[200], cts.Token);
                byte[] readBuffer = new byte[10];
                // when we read part of the frame, remaining part should left decrypted
                int read = await server.ReadAsync(readBuffer, cts.Token);

                await Assert.ThrowsAsync<InvalidOperationException>(() => server.NegotiateClientCertificateAsync(cts.Token));

                while (read < 200)
                {
                    read += await server.ReadAsync(readBuffer, cts.Token);
                }

                // verify that the session is usable with or without client's certificate
                await TestHelper.PingPong(client, server, cts.Token);
                await TestHelper.PingPong(server, client, cts.Token);
            }
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.SupportsTls13))]
        [InlineData(true, false, false)]
        [InlineData(false, false, false)]
        [InlineData(true, true, false)]
        [InlineData(false, true, false)]
        [InlineData(true, false, true)]
        [InlineData(false, false, true)]
        [SkipOnPlatform(TestPlatforms.Android, "SslStream Renegotiate is not supported in SslStream on Android")]
        public async Task SslStream_NegotiateClientCertificateAsyncTls13_Succeeds(bool sendClientCertificate, bool coalesceApplicationData, bool sendKeyUpdate)
        {
            if (sendKeyUpdate && (!OperatingSystem.IsLinux() || PlatformDetection.IsNativeAot))
            {
                throw new SkipTestException("Emitting a KeyUpdate requires the OpenSSL handle and libssl on Linux.");
            }

            bool negotiateClientCertificateCalled = false;
            int validationCalls = 0;
            using CancellationTokenSource cts = new CancellationTokenSource();
            cts.CancelAfter(TestConfiguration.PassingTestTimeout);

            (Stream clientStream, Stream serverStream) = TestHelper.GetConnectedStreams();
            using (clientStream)
            using (serverStream)
            using (ManualChunkingStream chunkingStream = new(clientStream, false))
            using (DelegateDelegatingStream transport = new(chunkingStream))
            using (DelegateDelegatingStream serverTransport = new(serverStream))
            using (SslStream client = new(transport))
            using (SslStream server = new(serverTransport))
            using (X509Certificate2 serverCertificate = Configuration.Certificates.GetServerCertificate())
            using (X509Certificate2 clientCertificate = Configuration.Certificates.GetClientCertificate())
            {
                SslClientAuthenticationOptions clientOptions = new SslClientAuthenticationOptions()
                {
                    TargetHost = Guid.NewGuid().ToString("N"),
                    EnabledSslProtocols = SslProtocols.Tls13,
                };
                clientOptions.RemoteCertificateValidationCallback = (sender, certificate, chain, sslPolicyErrors) => true;
                clientOptions.LocalCertificateSelectionCallback = (sender, targetHost, localCertificates, remoteCertificate, acceptableIssuers) =>
                {
                    return sendClientCertificate ? clientCertificate : null;
                };

                SslServerAuthenticationOptions serverOptions = new SslServerAuthenticationOptions() { ServerCertificate = serverCertificate };
                serverOptions.RemoteCertificateValidationCallback = (sender, certificate, chain, sslPolicyErrors) =>
                {
                    if (negotiateClientCertificateCalled)
                    {
                        validationCalls++;
                    }

                    if (negotiateClientCertificateCalled && sendClientCertificate)
                    {
                        Assert.Equal(clientCertificate.GetCertHash(), certificate?.GetCertHash());
                    }
                    else
                    {
                        Assert.Null(certificate);
                    }

                    return true;
                };

                await TestConfiguration.WhenAllOrAnyFailedWithTimeout(
                                client.AuthenticateAsClientAsync(clientOptions, cts.Token),
                                server.AuthenticateAsServerAsync(serverOptions, cts.Token));
                // need this to complete TLS 1.3 handshake
                await TestHelper.PingPong(client, server);
                Assert.Null(server.RemoteCertificate);

                TaskCompletionSource flightBuffered = new(TaskCreationOptions.RunContinuationsAsynchronously);
                transport.ReadAsyncMemoryFunc = (memory, token) =>
                {
                    if (chunkingStream.PendingWriteLength > 0)
                    {
                        flightBuffered.TrySetResult();
                    }

                    return chunkingStream.ReadAsync(memory, token);
                };
                chunkingStream.SetWriteChunking(coalesceApplicationData);

                byte[]? keyUpdate = null;
                TaskCompletionSource waitingForCertificate = new(TaskCreationOptions.RunContinuationsAsynchronously);
                if (sendKeyUpdate)
                {
                    keyUpdate = TestHelper.CreateKeyUpdate(client);
                    int received = 0;
                    serverTransport.ReadAsyncMemoryFunc = async (memory, token) =>
                    {
                        if (received >= keyUpdate.Length)
                        {
                            waitingForCertificate.TrySetResult();
                        }
                        int count = await serverStream.ReadAsync(memory, token);
                        received += count;
                        return count;
                    };
                }

                negotiateClientCertificateCalled = true;
                Task negotiation = server.NegotiateClientCertificateAsync(cts.Token);
                if (keyUpdate is not null)
                {
                    await clientStream.WriteAsync(keyUpdate, cts.Token);
                    await Task.WhenAny(waitingForCertificate.Task, negotiation).WaitAsync(cts.Token);
                    Assert.False(negotiation.IsCompleted);
                    Assert.Equal(0, validationCalls);
                }

                // Withhold the certificate flight until the KeyUpdate has been processed.
                byte[] buffer = new byte[TestHelper.s_ping.Length];
                ValueTask<int> t = client.ReadAsync(buffer, cts.Token);
                if (coalesceApplicationData)
                {
                    await flightBuffered.Task.WaitAsync(cts.Token);
                    await client.WriteAsync(TestHelper.s_ping, cts.Token);
                    await chunkingStream.CommitWriteAsync(chunkingStream.PendingWriteLength);
                    chunkingStream.SetWriteChunking(false);
                }

                await negotiation;
                Assert.Equal(1, validationCalls);
                if (sendClientCertificate)
                {
                    Assert.NotNull(server.RemoteCertificate);
                }
                else
                {
                    Assert.Null(server.RemoteCertificate);
                }
                if (coalesceApplicationData)
                {
                    byte[] received = new byte[TestHelper.s_ping.Length];
                    await server.ReadExactlyAsync(received, cts.Token);
                    Assert.Equal(TestHelper.s_ping, received);
                }

                // Finish the client's read
                await server.WriteAsync(TestHelper.s_ping, cts.Token);
                await t;
                // verify that the session is usable with or without client's certificate
                await TestHelper.PingPong(client, server, cts.Token);
                await TestHelper.PingPong(server, client, cts.Token);

                server.RemoteCertificate?.Dispose();
            }
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.SupportsTls13))]
        [InlineData(SslProtocols.Tls13, false)]
        [InlineData(SslProtocols.Tls13, true)]
        [InlineData(SslProtocols.Tls12, true)]
        [PlatformSpecific(TestPlatforms.Windows | TestPlatforms.Linux)]
        public async Task SslStream_NegotiateClientCertificateAsync_Interrupted_Throws(SslProtocols protocol, bool closeConnection)
        {
            using CancellationTokenSource cts = new(TestConfiguration.PassingTestTimeout);
            using X509Certificate2 serverCertificate = Configuration.Certificates.GetServerCertificate();
            using X509Certificate2 clientCertificate = Configuration.Certificates.GetClientCertificate();

            (Stream clientStream, Stream serverStream) = TestHelper.GetConnectedStreams();
            using (DelegateDelegatingStream clientTransport = new(clientStream))
            using (DelegateDelegatingStream serverTransport = new(serverStream))
            using (SslStream client = new(clientTransport))
            using (SslStream server = new(serverTransport))
            {
                await TestConfiguration.WhenAllOrAnyFailedWithTimeout(
                    client.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
                    {
                        TargetHost = Guid.NewGuid().ToString("N"),
                        EnabledSslProtocols = protocol,
                        LocalCertificateSelectionCallback = (sender, host, certificates, remote, issuers) => clientCertificate,
                        RemoteCertificateValidationCallback = TestHelper.AllowAnyServerCertificate
                    }, cts.Token),
                    server.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
                    {
                        ServerCertificate = serverCertificate,
                        EnabledSslProtocols = protocol,
                        RemoteCertificateValidationCallback = (sender, certificate, chain, errors) => true
                    }, cts.Token));
                await TestHelper.PingPong(client, server, cts.Token);
                Assert.Null(server.RemoteCertificate);

                TaskCompletionSource waitingForCertificate = new(TaskCreationOptions.RunContinuationsAsynchronously);
                if (OperatingSystem.IsWindows() && !closeConnection)
                {
                    int sent = 0;
                    int received = 0;
                    clientTransport.WriteAsyncMemoryFunc = (memory, token) =>
                    {
                        Interlocked.Add(ref sent, memory.Length);
                        return clientStream.WriteAsync(memory, token);
                    };
                    serverTransport.ReadAsyncMemoryFunc = async (memory, token) =>
                    {
                        if (received > 0 && received >= Volatile.Read(ref sent))
                        {
                            waitingForCertificate.TrySetResult();
                        }
                        int count = await serverStream.ReadAsync(memory, token);
                        received += count;
                        return count;
                    };
                }

                Task negotiation = server.NegotiateClientCertificateAsync(cts.Token);
                if (closeConnection)
                {
                    await client.ShutdownAsync().WaitAsync(cts.Token);
                }
                else
                {
                    await client.WriteAsync(new byte[] { 42 }, cts.Token);
                    if (OperatingSystem.IsWindows())
                    {
                        // Schannel leaves authentication pending on application data.
                        // Interrupt it with shutdown after it has consumed the record.
                        await Task.WhenAny(waitingForCertificate.Task, negotiation).WaitAsync(cts.Token);
                        Assert.False(negotiation.IsCompleted);
                        await client.ShutdownAsync().WaitAsync(cts.Token);
                    }
                }

                await Assert.ThrowsAsync<AuthenticationException>(() => negotiation);
                Assert.False(server.IsAuthenticated);
                await Assert.ThrowsAsync<AuthenticationException>(() => server.ReadAsync(new byte[1], cts.Token).AsTask());
                await Assert.ThrowsAsync<AuthenticationException>(() => server.WriteAsync(new byte[1], cts.Token).AsTask());
            }
        }

        public static TheoryData<SslProtocols, bool, bool, bool> NegotiateClientCertificateValidationData()
        {
            TheoryData<SslProtocols, bool, bool, bool> data = new();
            foreach (SslProtocols protocol in SslProtocolSupport.EnumerateSupportedProtocols(SslProtocols.Tls12 | SslProtocols.Tls13))
            {
                data.Add(protocol, true, true, false);
                data.Add(protocol, true, true, true);
                data.Add(protocol, true, false, false);
                data.Add(protocol, false, true, false);
            }

            return data;
        }

        [ConditionalTheory(typeof(SslStreamNetworkStreamTest), nameof(SupportsRenegotiation))]
        [MemberData(nameof(NegotiateClientCertificateValidationData))]
        [PlatformSpecific(TestPlatforms.Windows | TestPlatforms.Linux)]
        public async Task SslStream_NegotiateClientCertificateAsync_ValidatesCertificate(
            SslProtocols protocol, bool sendClientCertificate, bool trustClientCertificate, bool rejectInCallback)
        {
            using CancellationTokenSource cts = new(TestConfiguration.PassingTestTimeout);
            // The default generator can select signature algorithms that require TLS 1.3.
            using Configuration.Certificates.PkiHolder clientPki = Configuration.Certificates.GenerateCertificates(
                nameof(SslStream_NegotiateClientCertificateAsync_ValidatesCertificate), serverCertificate: false, forceRsaCertificate: true);

            SslClientAuthenticationOptions clientOptions = new()
            {
                TargetHost = "localhost",
                EnabledSslProtocols = protocol,
                AllowTlsResume = false,
                CertificateChainPolicy = new X509ChainPolicy
                {
                    RevocationMode = X509RevocationMode.NoCheck,
                    TrustMode = X509ChainTrustMode.CustomRootTrust,
                    CustomTrustStore = { _certificates.ServerChain[^1] }
                },
                // A selection callback also enables TLS 1.3 post-handshake authentication when it returns null.
                LocalCertificateSelectionCallback = (sender, targetHost, localCertificates, remoteCertificate, acceptableIssuers) =>
                    sendClientCertificate ? clientPki.EndEntity : null
            };
            SslServerAuthenticationOptions serverOptions = new()
            {
                ServerCertificateContext = _certificates.CreateSslStreamCertificateContext(),
                EnabledSslProtocols = protocol,
                AllowTlsResume = false,
                ClientCertificateRequired = false,
                CertificateChainPolicy = new X509ChainPolicy
                {
                    RevocationMode = X509RevocationMode.NoCheck,
                    DisableCertificateDownloads = true,
                    TrustMode = X509ChainTrustMode.CustomRootTrust,
                    CustomTrustStore = { trustClientCertificate ? clientPki.IssuerChain[^1] : _certificates.ServerChain[^1] }
                }
            };
            serverOptions.CertificateChainPolicy.ExtraStore.AddRange(clientPki.IssuerChain);

            int validationCount = 0;
            if (rejectInCallback)
            {
                serverOptions.RemoteCertificateValidationCallback = (sender, certificate, chain, sslPolicyErrors) =>
                {
                    if (certificate is null)
                    {
                        Assert.Equal(SslPolicyErrors.RemoteCertificateNotAvailable, sslPolicyErrors);
                        return true;
                    }

                    Assert.Equal(clientPki.EndEntity, certificate);
                    Assert.Equal(SslPolicyErrors.None, sslPolicyErrors);
                    Interlocked.Increment(ref validationCount);
                    return false;
                };
            }

            (SslStream client, SslStream server) = TestHelper.GetConnectedSslStreams();
            using (client)
            using (server)
            {
                await TestConfiguration.WhenAllOrAnyFailedWithTimeout(
                    client.AuthenticateAsClientAsync(clientOptions, cts.Token),
                    server.AuthenticateAsServerAsync(serverOptions, cts.Token));
                await TestHelper.PingPong(client, server, cts.Token);
                Assert.False(server.IsMutuallyAuthenticated);

                byte[] buffer = new byte[TestHelper.s_ping.Length];
                Task clientRead = client.ReadExactlyAsync(buffer, cts.Token).AsTask();
                Task negotiation = server.NegotiateClientCertificateAsync(cts.Token);

                if (sendClientCertificate && trustClientCertificate && !rejectInCallback)
                {
                    await negotiation.WaitAsync(cts.Token);
                    using X509Certificate remoteCertificate = server.RemoteCertificate;
                    Assert.Equal(clientPki.EndEntity, remoteCertificate);
                    Assert.True(server.IsMutuallyAuthenticated);
                    await server.WriteAsync(TestHelper.s_ping, cts.Token);
                    await clientRead;
                    Assert.Equal(TestHelper.s_ping, buffer);
                    Assert.True(client.IsMutuallyAuthenticated);
                    await TestHelper.PingPong(client, server, cts.Token);
                    await TestHelper.PingPong(server, client, cts.Token);
                }
                else
                {
                    Exception exception = await Record.ExceptionAsync(() => negotiation.WaitAsync(cts.Token));
                    Assert.Equal(rejectInCallback ? 1 : 0, validationCount);
                    Assert.IsType<AuthenticationException>(exception);
                    if (sendClientCertificate && !trustClientCertificate)
                    {
                        Assert.Contains(nameof(X509ChainStatusFlags.UntrustedRoot), exception.Message);
                    }

                    Assert.False(server.IsAuthenticated);
                    Assert.False(server.IsMutuallyAuthenticated);
                    await Assert.ThrowsAsync<AuthenticationException>(() => server.ReadAsync(buffer, cts.Token).AsTask());
                    await Assert.ThrowsAsync<AuthenticationException>(() => server.WriteAsync(TestHelper.s_ping, cts.Token).AsTask());
                    await Assert.ThrowsAsync<IOException>(() => clientRead.WaitAsync(cts.Token));
                }
            }
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        [PlatformSpecific(TestPlatforms.Windows)]
        public async Task SslStream_SecondNegotiateClientCertificateAsync_Throws(bool sendClientCertificate)
        {
            using CancellationTokenSource cts = new CancellationTokenSource();
            cts.CancelAfter(TestConfiguration.PassingTestTimeout);

            (SslStream client, SslStream server) = TestHelper.GetConnectedSslStreams();
            using (client)
            using (server)
            using (X509Certificate2 serverCertificate = Configuration.Certificates.GetServerCertificate())
            using (X509Certificate2 clientCertificate = Configuration.Certificates.GetClientCertificate())
            {
                SslClientAuthenticationOptions clientOptions = new SslClientAuthenticationOptions()
                {
                    TargetHost = Guid.NewGuid().ToString("N"),
#pragma warning disable SYSLIB0039 // TLS 1.0 and 1.1 are obsolete
                    EnabledSslProtocols = SslProtocols.Tls | SslProtocols.Tls11 | SslProtocols.Tls12,
#pragma warning restore SYSLIB0039
                };
                clientOptions.RemoteCertificateValidationCallback = (sender, certificate, chain, sslPolicyErrors) => true;
                clientOptions.LocalCertificateSelectionCallback = (sender, targetHost, localCertificates, remoteCertificate, acceptableIssuers) =>
                {
                    return sendClientCertificate ? clientCertificate : null;
                };

                SslServerAuthenticationOptions serverOptions = new SslServerAuthenticationOptions() { ServerCertificate = serverCertificate };
                serverOptions.RemoteCertificateValidationCallback = (sender, certificate, chain, sslPolicyErrors) => true;

                await TestConfiguration.WhenAllOrAnyFailedWithTimeout(
                                client.AuthenticateAsClientAsync(clientOptions, cts.Token),
                                server.AuthenticateAsServerAsync(serverOptions, cts.Token));

                await TestHelper.PingPong(client, server, cts.Token);
                Assert.Null(server.RemoteCertificate);

                // Client needs to be reading for renegotiation to happen.
                byte[] buffer = new byte[TestHelper.s_ping.Length];
                ValueTask<int> t = client.ReadAsync(buffer, cts.Token);

                await server.NegotiateClientCertificateAsync(cts.Token);
                if (sendClientCertificate)
                {
                    Assert.NotNull(server.RemoteCertificate);
                }
                else
                {
                    Assert.Null(server.RemoteCertificate);
                }
                // Finish the client's read
                await server.WriteAsync(TestHelper.s_ping, cts.Token);
                await t;

                await Assert.ThrowsAsync<InvalidOperationException>(() => server.NegotiateClientCertificateAsync());

                server.RemoteCertificate?.Dispose();
            }
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        [PlatformSpecific(TestPlatforms.Windows)]
        public async Task SslStream_NegotiateClientCertificateAsyncConcurrentIO_Throws(bool doRead)
        {
            using CancellationTokenSource cts = new CancellationTokenSource();
            cts.CancelAfter(TestConfiguration.PassingTestTimeout);

            (SslStream client, SslStream server) = TestHelper.GetConnectedSslStreams();
            using (client)
            using (server)
            using (X509Certificate2 serverCertificate = Configuration.Certificates.GetServerCertificate())
            using (X509Certificate2 clientCertificate = Configuration.Certificates.GetClientCertificate())
            {
                SslClientAuthenticationOptions clientOptions = new SslClientAuthenticationOptions()
                {
                    TargetHost = Guid.NewGuid().ToString("N"),
                    ClientCertificates = new X509CertificateCollection(new X509Certificate2[] { clientCertificate })
                };
                clientOptions.RemoteCertificateValidationCallback = (sender, certificate, chain, sslPolicyErrors) => true;

                SslServerAuthenticationOptions serverOptions = new SslServerAuthenticationOptions() { ServerCertificate = serverCertificate };
                serverOptions.RemoteCertificateValidationCallback = (sender, certificate, chain, sslPolicyErrors) => true;

                await TestConfiguration.WhenAllOrAnyFailedWithTimeout(
                                client.AuthenticateAsClientAsync(clientOptions, cts.Token),
                                server.AuthenticateAsServerAsync(serverOptions, cts.Token));

                await TestHelper.PingPong(client, server, cts.Token);
                Assert.Null(server.RemoteCertificate);

                Task t = server.NegotiateClientCertificateAsync(cts.Token);
                if (doRead)
                {
                    byte[] buffer = new byte[TestHelper.s_ping.Length];
                    await Assert.ThrowsAsync<NotSupportedException>(() => server.ReadAsync(buffer).AsTask());
                }
                else
                {
                    await Assert.ThrowsAsync<NotSupportedException>(() => server.WriteAsync(TestHelper.s_ping).AsTask());
                }
            }
        }

        [Fact]
        public async Task SslStream_NestedAuth_Throws()
        {
            (Stream stream1, Stream stream2) = TestHelper.GetConnectedStreams();
            using (var ssl = new SslStream(stream1))
            using (stream2)
            {
                // Start handshake.
                Task task = ssl.AuthenticateAsClientAsync("foo.com", null, SslProtocols.Tls12, false);
                // Do it again without waiting for previous one to finish.
                await Assert.ThrowsAsync<InvalidOperationException>(() => ssl.AuthenticateAsClientAsync("foo.com", null, SslProtocols.Tls12, false));
            }
        }

        [Theory]
        [InlineData(false, true)]
        [InlineData(false, false)]
        [InlineData(true, true)]
        public async Task SslStream_TargetHostName_Succeeds(bool useEmptyName, bool useCallback)
        {
            string targetName = useEmptyName ? string.Empty : $"{Guid.NewGuid().ToString("N")}.dot.net";
            int count = 0;

            (Stream clientStream, Stream serverStream) = TestHelper.GetConnectedStreams();
            using (clientStream)
            using (serverStream)
            using (var client = new SslStream(clientStream))
            using (var server = new SslStream(serverStream))
            using (X509Certificate2 certificate = Configuration.Certificates.GetServerCertificate())
            {
                // It should be empty before handshake.
                Assert.Equal(string.Empty, client.TargetHostName);
                Assert.Equal(string.Empty, server.TargetHostName);

                // A resumed handshake skips the certificate validation callback.
                SslClientAuthenticationOptions clientOptions = new SslClientAuthenticationOptions() { TargetHost = targetName, AllowTlsResume = false };
                clientOptions.RemoteCertificateValidationCallback =
                    (sender, certificate, chain, sslPolicyErrors) =>
                    {
                        SslStream stream = (SslStream)sender;
                        Assert.Equal(targetName, stream.TargetHostName);
                        count++;
                        return true;
                    };

                SslServerAuthenticationOptions serverOptions = new SslServerAuthenticationOptions();
                if (useCallback)
                {
                    serverOptions.ServerCertificateSelectionCallback =
                        (sender, name) =>
                        {
                            SslStream stream = (SslStream)sender;
                            Assert.Equal(targetName, stream.TargetHostName);

                            return certificate;
                        };
                }
                else
                {
                    serverOptions.ServerCertificate = certificate;
                }

                await TestConfiguration.WhenAllOrAnyFailedWithTimeout(
                                client.AuthenticateAsClientAsync(clientOptions),
                                server.AuthenticateAsServerAsync(serverOptions));

                await TestHelper.PingPong(client, server);

                Assert.Equal(targetName, client.TargetHostName);
                Assert.Equal(targetName, server.TargetHostName);
                Assert.Equal(1, count);
            }
        }

        [ConditionalTheory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task SslStream_ServerUntrustedCaWithCustomTrust_OK(bool usePartialChain)
        {
            if (usePartialChain && OperatingSystem.IsAndroid())
            {
                throw new SkipTestException("Android does not support partial chain validation.");
            }

            int split = Random.Shared.Next(0, _certificates.ServerChain.Count - 1);

            var clientOptions = new SslClientAuthenticationOptions() { TargetHost = "localhost", AllowTlsResume = false };
            clientOptions.CertificateChainPolicy = new X509ChainPolicy()
            {
                RevocationMode = X509RevocationMode.NoCheck,
                TrustMode = X509ChainTrustMode.CustomRootTrust
            };
            clientOptions.CertificateChainPolicy.CustomTrustStore.Add(_certificates.ServerChain[_certificates.ServerChain.Count - 1]);
            // Add only one CA to verify that peer did send intermediate CA cert.
            // In case of partial chain, we need to make missing certs available.
            if (usePartialChain)
            {
                for (int i = split; i < _certificates.ServerChain.Count - 1; i++)
                {
                    clientOptions.CertificateChainPolicy.ExtraStore.Add(_certificates.ServerChain[i]);
                }
            }

            var serverOptions = new SslServerAuthenticationOptions();
            X509Certificate2Collection serverChain;
            if (usePartialChain)
            {
                // give first few certificates without root CA
                serverChain = new X509Certificate2Collection();
                for (int i = 0; i < split; i++)
                {
                    serverChain.Add(_certificates.ServerChain[i]);
                }
            }
            else
            {
                serverChain = _certificates.ServerChain;
            }

            serverOptions.ServerCertificateContext = SslStreamCertificateContext.Create(_certificates.ServerCert, serverChain);

            (Stream clientStream, Stream serverStream) = TestHelper.GetConnectedStreams();
            using (clientStream)
            using (serverStream)
            using (SslStream client = new SslStream(clientStream))
            using (SslStream server = new SslStream(serverStream))
            {
                Task t1 = client.AuthenticateAsClientAsync(clientOptions, CancellationToken.None);
                Task t2 = server.AuthenticateAsServerAsync(serverOptions, CancellationToken.None);

                await TestConfiguration.WhenAllOrAnyFailedWithTimeout(t1, t2);
            }

            // the ownership of the ExtraStore cert is not transferred to the
            // SslStream, so we need to verify that the certs are still valid.
            foreach (X509Certificate2 cert in clientOptions.CertificateChainPolicy.ExtraStore)
            {
                Assert.NotEqual(cert.Handle, IntPtr.Zero);
            }

            foreach (X509Certificate2 cert in clientOptions.CertificateChainPolicy.CustomTrustStore)
            {
                Assert.NotEqual(cert.Handle, IntPtr.Zero);
            }
        }

        private async Task SslStream_ClientSendsChain_Core(SslClientAuthenticationOptions clientOptions, X509Certificate2Collection clientChain)
        {
            List<SslStream> streams = new List<SslStream>();

            int validationCount = 0;
            // Exercise credential caching, but require the client to send its chain on every connection.
            var serverOptions = new SslServerAuthenticationOptions() { ClientCertificateRequired = true, AllowTlsResume = false };
            serverOptions.ServerCertificateContext = SslStreamCertificateContext.Create(Configuration.Certificates.GetServerCertificate(), null);
            serverOptions.RemoteCertificateValidationCallback = (sender, certificate, chain, sslPolicyErrors) =>
            {
                validationCount++;
                // Client should send chain without root CA. There is no good way how to know if the chain was built from certificates
                // from wire or from system store. However, SslStream adds certificates from wire to ExtraStore in RemoteCertificateValidationCallback.
                // So we verify the operation by checking the ExtraStore. On Windows, that includes leaf itself.
                _output.WriteLine("RemoteCertificateValidationCallback called with {0} and {1} extra certificates", sslPolicyErrors, chain.ChainPolicy.ExtraStore.Count);
                foreach (X509Certificate c in chain.ChainPolicy.ExtraStore)
                {
                    _output.WriteLine("received {0}", c.Subject);
                }

                // We may get completed chain from OS even if client sent less.
                // As minimum, it should send more than the leaf cert
                Assert.True(chain.ChainPolicy.ExtraStore.Count >= clientChain.Count - 1);
                Assert.Contains(clientChain[0], chain.ChainPolicy.ExtraStore);
                return true;
            };

            // run the test multiple times while holding established SSL so we could hit credential cache.
            for (int i = 0; i < 3; i++)
            {
                (Stream clientStream, Stream serverStream) = TestHelper.GetConnectedStreams();
                SslStream client = new SslStream(clientStream);
                SslStream server = new SslStream(serverStream);

                Task t1 = client.AuthenticateAsClientAsync(clientOptions, CancellationToken.None);
                Task t2 = server.AuthenticateAsServerAsync(serverOptions, CancellationToken.None);
                await TestConfiguration.WhenAllOrAnyFailedWithTimeout(t1, t2);

                Assert.Equal(i + 1, validationCount);

                // hold to the streams so they stay in credential cache
                streams.Add(client);
                streams.Add(server);
            }

            foreach (SslStream s in streams)
            {
                s.Dispose();
            }
        }

        [Fact]
        [ActiveIssue("https://github.com/dotnet/runtime/issues/73862", TestPlatforms.OSX)]
        [SkipOnPlatform(TestPlatforms.Android, "It is not possible to add the intermediate certificates to the trust store on Android at runtime.")]
        public async Task SslStream_ClientCertificate_SendsChain()
        {
            // macOS ignores CertificateAuthority
            // https://github.com/dotnet/runtime/issues/48207
            StoreName storeName = OperatingSystem.IsMacOS() ? StoreName.My : StoreName.CertificateAuthority;
            List<SslStream> streams = new List<SslStream>();
            TestHelper.CleanupCertificates(nameof(SslStream_ClientCertificate_SendsChain), storeName);
            using Configuration.Certificates.PkiHolder pkiHolder = Configuration.Certificates.GenerateCertificates(nameof(SslStream_ClientCertificate_SendsChain), serverCertificate: false);
            X509Certificate2 clientCertificate = pkiHolder.EndEntity;
            X509Certificate2Collection clientChain = pkiHolder.IssuerChain;

            using (X509Store store = new X509Store(storeName, StoreLocation.CurrentUser))
            {
                // add chain certificate so we can construct chain since there is no way how to pass intermediates directly.
                store.Open(OpenFlags.ReadWrite);
                store.AddRange(pkiHolder.IssuerChain);
                store.Close();
            }

            // make sure we can build chain. There may be some race conditions after certs being added to the store.
            int retries = 10;
            int delay = 100;
            while (retries > 0)
            {
                using (var chain = new X509Chain())
                {
                    chain.ChainPolicy.VerificationFlags = X509VerificationFlags.AllFlags;
                    chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
                    chain.ChainPolicy.DisableCertificateDownloads = true;
                    bool chainStatus = chain.Build(clientCertificate);
                    if (chainStatus && chain.ChainElements.Count >= clientChain.Count)
                    {
                        break;
                    }
                }

                Thread.Sleep(delay);
                delay *= 2;
                retries--;
            }

            Assert.NotEqual(0, retries);

            var clientOptions = new SslClientAuthenticationOptions()
            {
                TargetHost = "localhost",
            };
            clientOptions.RemoteCertificateValidationCallback = (sender, certificate, chain, sslPolicyErrors) => true;
            clientOptions.LocalCertificateSelectionCallback = (sender, target, certificates, remoteCertificate, issuers) => clientCertificate;

            await SslStream_ClientSendsChain_Core(clientOptions, clientChain);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task SslStream_ClientCertificateContext_SendsChain(bool useTrust)
        {
            using Configuration.Certificates.PkiHolder pkiHolder = Configuration.Certificates.GenerateCertificates(nameof(SslStream_ClientCertificateContext_SendsChain), serverCertificate: false);
            TestHelper.CleanupCertificates(nameof(SslStream_ClientCertificateContext_SendsChain));

            SslCertificateTrust? trust = null;
            if (useTrust)
            {
                // This is simplification. We make all the intermediates trusted,
                // normally just the root would go here.
                trust = SslCertificateTrust.CreateForX509Collection(pkiHolder.IssuerChain, false);
            }

            var clientOptions = new SslClientAuthenticationOptions()
            {
                TargetHost = "localhost",
                RemoteCertificateValidationCallback = (sender, certificate, chain, sslPolicyErrors) => true,
                ClientCertificateContext = SslStreamCertificateContext.Create(pkiHolder.EndEntity, useTrust ? null : pkiHolder.IssuerChain, offline: true, trust),
            };

            await SslStream_ClientSendsChain_Core(clientOptions, pkiHolder.IssuerChain);
        }

        [ConditionalTheory(typeof(RemoteExecutor), nameof(RemoteExecutor.IsSupported))]
        [PlatformSpecific(TestPlatforms.OSX)]
        [InlineData(SslProtocols.Tls12)]
        [InlineData(SslProtocols.Tls13)]
        public async Task NetworkFrameworkClient_CertificateContexts_SendChains(SslProtocols protocol)
        {
            using Configuration.Certificates.PkiHolder serverPki = Configuration.Certificates.GenerateCertificates(
                "server.example", nameof(NetworkFrameworkClient_CertificateContexts_SendChains));
            using Configuration.Certificates.PkiHolder clientPki = Configuration.Certificates.GenerateCertificates(
                "client.example", nameof(NetworkFrameworkClient_CertificateContexts_SendChains), serverCertificate: false);
            X509Certificate2Collection serverCertificates = new(serverPki.IssuerChain) { serverPki.EndEntity };
            X509Certificate2Collection clientCertificates = new(clientPki.IssuerChain) { clientPki.EndEntity };
            string serverPkcs12 = Convert.ToBase64String(serverCertificates.Export(X509ContentType.Pkcs12)!);
            string clientPkcs12 = Convert.ToBase64String(clientCertificates.Export(X509ContentType.Pkcs12)!);

            var psi = new ProcessStartInfo();
            psi.Environment.Add("DOTNET_SYSTEM_NET_SECURITY_USENETWORKFRAMEWORK", "1");
            await RemoteExecutor.Invoke(static async (protocolValue, serverPkcs12Value, clientPkcs12Value) =>
            {
                SslProtocols expectedProtocol = Enum.Parse<SslProtocols>(protocolValue);
                // Keep the shared fixed-port revocation responders in the parent process.
                X509Certificate2Collection serverCertificates = X509CertificateLoader.LoadPkcs12Collection(
                    Convert.FromBase64String(serverPkcs12Value), null);
                X509Certificate2Collection clientCertificates = X509CertificateLoader.LoadPkcs12Collection(
                    Convert.FromBase64String(clientPkcs12Value), null);
                (SslStream client, SslStream server) = TestHelper.GetConnectedSslStreams();
                try
                {
                    using SslStream clientSsl = client;
                    using SslStream serverSsl = server;
                    X509Certificate2 serverCertificate = serverCertificates.Single(certificate => certificate.HasPrivateKey);
                    X509Certificate2 clientCertificate = clientCertificates.Single(certificate => certificate.HasPrivateKey);
                    X509Certificate2 serverRoot = serverCertificates.Single(certificate => certificate.Subject == certificate.Issuer);
                    X509Certificate2 clientRoot = clientCertificates.Single(certificate => certificate.Subject == certificate.Issuer);
                    X509Certificate2 serverIntermediate = serverCertificates.Single(certificate =>
                        !certificate.HasPrivateKey && certificate.Subject != certificate.Issuer);
                    X509Certificate2 clientIntermediate = clientCertificates.Single(certificate =>
                        !certificate.HasPrivateKey && certificate.Subject != certificate.Issuer);
                    bool clientValidated = false;
                    bool serverValidated = false;
                    var clientOptions = new SslClientAuthenticationOptions
                    {
                        TargetHost = "server.example",
                        EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                        ClientCertificateContext = SslStreamCertificateContext.Create(clientCertificate, clientCertificates, offline: true),
                        CertificateChainPolicy = new X509ChainPolicy
                        {
                            RevocationMode = X509RevocationMode.NoCheck,
                            TrustMode = X509ChainTrustMode.CustomRootTrust,
                            CustomTrustStore = { serverRoot },
                        },
                        RemoteCertificateValidationCallback = (_, certificate, chain, errors) =>
                        {
                            Assert.NotNull(certificate);
                            Assert.NotNull(chain);
                            Assert.Contains(serverIntermediate, chain.ChainPolicy.ExtraStore);
                            Assert.Equal(SslPolicyErrors.None, errors);
                            clientValidated = true;
                            return true;
                        },
                    };
                    var serverOptions = new SslServerAuthenticationOptions
                    {
                        ServerCertificateContext = SslStreamCertificateContext.Create(serverCertificate, serverCertificates, offline: true),
                        EnabledSslProtocols = expectedProtocol,
                        ClientCertificateRequired = true,
                        CertificateChainPolicy = new X509ChainPolicy
                        {
                            RevocationMode = X509RevocationMode.NoCheck,
                            TrustMode = X509ChainTrustMode.CustomRootTrust,
                            CustomTrustStore = { clientRoot },
                        },
                        RemoteCertificateValidationCallback = (_, certificate, chain, errors) =>
                        {
                            Assert.NotNull(certificate);
                            Assert.NotNull(chain);
                            Assert.Contains(clientIntermediate, chain.ChainPolicy.ExtraStore);
                            Assert.Equal(SslPolicyErrors.None, errors);
                            serverValidated = true;
                            return true;
                        },
                    };

                    await TestConfiguration.WhenAllOrAnyFailedWithTimeout(
                        client.AuthenticateAsClientAsync(clientOptions),
                        server.AuthenticateAsServerAsync(serverOptions));
                    Assert.Equal(expectedProtocol, client.SslProtocol);
                    Assert.Equal(expectedProtocol, server.SslProtocol);
                    Assert.True(clientValidated);
                    Assert.True(serverValidated);
                    await TestHelper.PingPong(client, server);
                }
                finally
                {
                    foreach (X509Certificate2 certificate in serverCertificates)
                    {
                        certificate.Dispose();
                    }
                    foreach (X509Certificate2 certificate in clientCertificates)
                    {
                        certificate.Dispose();
                    }
                }
            }, protocol.ToString(), serverPkcs12, clientPkcs12, new RemoteInvokeOptions { StartInfo = psi }).DisposeAsync();
        }

        [Fact]
        [PlatformSpecific(TestPlatforms.Windows)]
        public async Task SslStream_EphemeralKey_Throws()
        {
            using Configuration.Certificates.PkiHolder pkiHolder = Configuration.Certificates.GenerateCertificates(nameof(SslStream_EphemeralKey_Throws), ephemeralKey: true);

            var clientOptions = new SslClientAuthenticationOptions()
            {
                TargetHost = "localhost",
                RemoteCertificateValidationCallback = (sender, certificate, chain, sslPolicyErrors) => true
            };

            var serverOptions = new SslServerAuthenticationOptions()
            {
                ServerCertificate = pkiHolder.EndEntity
            };

            (SslStream client, SslStream server) = TestHelper.GetConnectedSslStreams();

            Task t1 = client.AuthenticateAsClientAsync(clientOptions, CancellationToken.None);
            Task t2 = server.AuthenticateAsServerAsync(serverOptions, CancellationToken.None);

            AuthenticationException e = await Assert.ThrowsAsync<AuthenticationException>(() => t2);
            Assert.Contains("ephemeral", e.Message);
            server.Dispose();
            await Assert.ThrowsAsync<IOException>(() => t1);
            client.Dispose();
        }

        [Theory]
        [InlineData(16384 * 100, 4096, 1024, false)]
        [InlineData(16384 * 100, 4096, 1024, true)]
        [InlineData(16384 * 100, 1024 * 20, 1024, true)]
        [InlineData(16384, 3, 3, true)]
        public async Task SslStream_RandomSizeWrites_OK(int bufferSize, int readBufferSize, int writeBufferSize, bool useAsync)
        {
            byte[] dataToCopy = RandomNumberGenerator.GetBytes(bufferSize);
            byte[] dataReceived = new byte[dataToCopy.Length + readBufferSize]; // make the buffer bigger to have chance to read more

            var clientOptions = new SslClientAuthenticationOptions() { TargetHost = "localhost" };
            clientOptions.RemoteCertificateValidationCallback = (sender, certificate, chain, sslPolicyErrors) => true;

            var serverOptions = new SslServerAuthenticationOptions();
            serverOptions.ServerCertificateContext = SslStreamCertificateContext.Create(Configuration.Certificates.GetServerCertificate(), null);

            (Stream clientStream, Stream serverStream) = TestHelper.GetConnectedTcpStreams();
            using (clientStream)
            using (serverStream)
            using (SslStream client = new SslStream(new RandomReadWriteSizeStream(clientStream, readBufferSize)))
            using (SslStream server = new SslStream(new RandomReadWriteSizeStream(serverStream)))
            {
                Task t1 = client.AuthenticateAsClientAsync(clientOptions, CancellationToken.None);
                Task t2 = server.AuthenticateAsServerAsync(serverOptions, CancellationToken.None);

                await TestConfiguration.WhenAllOrAnyFailedWithTimeout(t1, t2);

                Task writer = Task.Run(async () =>
                {
                    Memory<byte> data = new Memory<byte>(dataToCopy);
                    while (data.Length > 0)
                    {
                        int writeLength = Math.Min(data.Length, writeBufferSize);
                        if (useAsync)
                        {
                            await server.WriteAsync(data.Slice(0, writeLength));
                        }
                        else
                        {
                            server.Write(data.Span.Slice(0, writeLength));
                            await Task.CompletedTask;
                        }

                        data = data.Slice(Math.Min(writeBufferSize, data.Length));
                    }

                    server.ShutdownAsync().GetAwaiter().GetResult();
                });

                Task reader = Task.Run(async () =>
                {
                    Memory<byte> readBuffer = new Memory<byte>(dataReceived);
                    int totalLength = 0;
                    int readLength;

                    while (true)
                    {
                        if (useAsync)
                        {
                            readLength = await client.ReadAsync(readBuffer.Slice(totalLength, readBufferSize));
                        }
                        else
                        {
                            readLength = client.Read(readBuffer.Span.Slice(totalLength, readBufferSize));
                            await Task.CompletedTask;
                        }

                        if (readLength == 0)
                        {
                            break;
                        }

                        totalLength += readLength;
                        Assert.True(totalLength <= bufferSize);
                    }

                    Assert.Equal(bufferSize, totalLength);
                    AssertExtensions.SequenceEqual(dataToCopy.AsSpan(), dataReceived.AsSpan(0, totalLength));
                });

                await TestConfiguration.WhenAllOrAnyFailedWithTimeout(writer, reader);
            }

        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.SupportsTls10))]
        [InlineData(true)]
        [InlineData(false)]
        [PlatformSpecific(TestPlatforms.Windows)]
        public async Task SslStream_UnifiedHello_Ok(bool useOptionCallback)
        {
            (Stream client, Stream server) = TestHelper.GetConnectedTcpStreams();
            SslStream ssl = new SslStream(server);

            var cts = new CancellationTokenSource();
            cts.CancelAfter(TestConfiguration.PassingTestTimeout);
            bool callbackCalled = false;
            Task serverTask;

            var options = new SslServerAuthenticationOptions();
            if (useOptionCallback)
            {
                serverTask = ssl.AuthenticateAsServerAsync((ssl, info, o, ct) =>
                {
                    callbackCalled = true;
                    options.ServerCertificate = Configuration.Certificates.GetServerCertificate();
                    return new ValueTask<SslServerAuthenticationOptions>(options);
                }, null, cts.Token);

            }
            else
            {
                options.ServerCertificateSelectionCallback = (o, name) =>
                {
                    callbackCalled = true;
                    return Configuration.Certificates.GetServerCertificate();
                };

                serverTask = ssl.AuthenticateAsServerAsync(options, cts.Token);
            }

            Task.WaitAny(client.WriteAsync(TlsFrameHelperTests.s_UnifiedHello).AsTask(), serverTask);
            if (serverTask.IsCompleted)
            {
                // Something failed. Raise exception.
                await serverTask;
            }

            byte[] buffer = new byte[1024];
            Task<int> readTask = client.ReadAsync(buffer, cts.Token).AsTask();
            Task.WaitAny(readTask, serverTask);
            if (serverTask.IsCompleted)
            {
                // Something failed. Raise exception.
                await serverTask;
            }

            int readLength = await readTask;
            // We should get back ServerHello
            Assert.True(readLength > 0);
            Assert.True(callbackCalled);
            Assert.Equal(22, buffer[0]); // Handshake Protocol
            Assert.Equal(2, buffer[5]);  // ServerHello

            // Handshake should not be finished at this point.
            Assert.False(serverTask.IsCompleted);
            cts.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => serverTask);
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.SupportsTls13))]
        [InlineData(true, true)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [PlatformSpecific(TestPlatforms.Windows | TestPlatforms.Linux)]
        public async Task DisableUnusedRsaPadding_Connects(bool clientDisable, bool serverDisable)
        {
            if (PlatformDetection.IsOpenSslSupported && !PlatformDetection.IsOpenSsl3)
            {
                throw new SkipTestException("OpenSSL 3.0 or later is required.");
            }

            (Stream client, Stream server) = TestHelper.GetConnectedTcpStreams();

            using SslStream clientSslStream = new SslStream(client);
            using SslStream serverSslStream = new SslStream(server);

            using X509Certificate2 serverCertificate = Configuration.Certificates.GetServerCertificate();
            using X509Certificate2 clientCertificate = Configuration.Certificates.GetClientCertificate();

            // the test certificates use PSS padding, so we disable PKCS1 padding
            Task t1 = clientSslStream.AuthenticateAsClientAsync(new SslClientAuthenticationOptions()
            {
                ClientCertificates = new X509CertificateCollection(new X509Certificate2[] { clientCertificate }),
                RemoteCertificateValidationCallback = delegate { return true; },
                CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
                AllowRsaPkcs1Padding = !clientDisable
            }, CancellationToken.None);
            Task t2 = serverSslStream.AuthenticateAsServerAsync(new SslServerAuthenticationOptions()
            {
                ServerCertificate = serverCertificate,
                RemoteCertificateValidationCallback = delegate { return true; },
                ClientCertificateRequired = true,
                CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
                AllowRsaPkcs1Padding = !serverDisable
            }, CancellationToken.None);

            await t1.WaitAsync(TestConfiguration.PassingTestTimeout);
            await t2.WaitAsync(TestConfiguration.PassingTestTimeout);
        }

        [ConditionalTheory(typeof(PlatformDetection), nameof(PlatformDetection.SupportsTls13))]
        [InlineData(true, true)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [PlatformSpecific(TestPlatforms.Windows | TestPlatforms.Linux)]
        public async Task DisableUsedRsaPadding_Throws(bool clientDisable, bool serverDisable)
        {
            if (PlatformDetection.IsOpenSslSupported && !PlatformDetection.IsOpenSsl3)
            {
                throw new SkipTestException("OpenSSL 3.0 or later is required.");
            }

            (Stream client, Stream server) = TestHelper.GetConnectedTcpStreams();

            using SslStream clientSslStream = new SslStream(client);
            using SslStream serverSslStream = new SslStream(server);

            using X509Certificate2 serverCertificate = Configuration.Certificates.GetServerCertificate();
            using X509Certificate2 clientCertificate = Configuration.Certificates.GetClientCertificate();

            // the test certificates use PSS padding
            Task t1 = clientSslStream.AuthenticateAsClientAsync(new SslClientAuthenticationOptions()
            {
                ClientCertificates = new X509CertificateCollection(new X509Certificate2[] { clientCertificate }),
                RemoteCertificateValidationCallback = delegate { return true; },
                CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
                AllowRsaPssPadding = !clientDisable,
            }, CancellationToken.None);
            Task t2 = serverSslStream.AuthenticateAsServerAsync(new SslServerAuthenticationOptions()
            {
                ServerCertificate = serverCertificate,
                RemoteCertificateValidationCallback = delegate { return true; },
                ClientCertificateRequired = true,
                CertificateRevocationCheckMode = X509RevocationMode.NoCheck,
                AllowRsaPssPadding = !serverDisable,
            }, CancellationToken.None);

            await Assert.ThrowsAsync<AuthenticationException>(() => t1.WaitAsync(TestConfiguration.PassingTestTimeout));
            await Assert.ThrowsAsync<AuthenticationException>(() => t2.WaitAsync(TestConfiguration.PassingTestTimeout));
        }

        [Theory]
        [InlineData(true, true)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [PlatformSpecific(~(TestPlatforms.Windows | TestPlatforms.Linux))]
        public void DisallowPkcsOrPss_UnsupportedPlatforms_Throws(bool disablePkcs1Padding, bool disablePssPadding)
        {
            using X509Certificate2 serverCertificate = Configuration.Certificates.GetServerCertificate();
            (Stream stream1, Stream stream2) = TestHelper.GetConnectedStreams();
            using SslStream client = new SslStream(stream1);
            using SslStream server = new SslStream(stream2);

            Assert.Throws<PlatformNotSupportedException>(() =>
            {
                server.AuthenticateAsServer(new SslServerAuthenticationOptions()
                {
                    ServerCertificate = serverCertificate,
                    RemoteCertificateValidationCallback = (sender, certificate, chain, sslPolicyErrors) => true,
                    AllowRsaPkcs1Padding = !disablePkcs1Padding,
                    AllowRsaPssPadding = !disablePssPadding
                });
            });

            Assert.Throws<PlatformNotSupportedException>(() =>
            {
                client.AuthenticateAsClient(new SslClientAuthenticationOptions()
                {
                    RemoteCertificateValidationCallback = (sender, certificate, chain, sslPolicyErrors) => true,
                    AllowRsaPkcs1Padding = !disablePkcs1Padding,
                    AllowRsaPssPadding = !disablePssPadding
                });
            });
        }

        private static bool ValidateServerCertificate(
            object sender,
            X509Certificate retrievedServerPublicCertificate,
            X509Chain chain,
            SslPolicyErrors sslPolicyErrors)
        {
            // Accept any certificate.
            return true;
        }
    }
}
